"""3DGS の粒から、当たり判定の升目を作る。

    python tools/splat_terrain.py <名前> <帯の手前> <帯の奥> [--cell 0.05] [--ground -1.2] [--level x始,x終,高さ ...]

ネコが走る面は、横位置 x と高さ y の縦の面。奥行きが 帯の手前〜帯の奥 に入る粒を、その面に投影して、
升目の真ん中での不透明度（描くときと同じガウスの重なり）が半分を超える升目を「固い」とする。
見た目のふちと当たり判定のふちをそろえるため。粒の広がりを箱で数えると、ふちが10cmほど太る。掘る跡の升目（DigMask）と同じ考え方なので、掘れば当たり判定も消える。
--level は、上端が見た目の塀と合わない区間（塀のすぐ裏の太い幹が、塀の厚みに入り込む所など）の高さを、手で決める。
入力は Assets/DevData/<名前>.bytes（tools/splat_export.py の出力）、出力は Assets/DevData/<名前>.terrain.bytes と、
目で確かめるための shots/<名前>_terrain.png。
あわせて、足場の上端にある粒の奥行きを x ごとに調べ、Assets/DevData/<名前>.lane.json に書く。塀は道と完全には
平行でないので、ネコを立たせる奥行きは x で変わる。
"""
import struct
import sys
from pathlib import Path

import cv2
import numpy as np

ROOT = Path(__file__).resolve().parent.parent
SPLAT = np.dtype([("pos", "<f4", 3), ("cov_a", "<f4", 3), ("cov_b", "<f4", 3), ("color", "u1", 4)])
MAGIC = b"WTER"
SOLID_AT = 0.5          # 不透明度がこれ以上なら固い
REACH = 2.5             # 粒の影響を数える範囲（σ の何倍か）
# 塀の手前の面から、手前と奥へこの距離までの粒を固いとみなす（m）。ブロック塀の厚みは 0.1〜0.15m
WALL_FRONT, WALL_BACK = 0.10, 0.16
# 上端の高さだけは、手前のふち（奥へ EDGE_BACK まで）の粒で決め直す。画面に見える塀の上端は手前のふちで、
# すぐ裏の植え込みや奥のふちの粒まで数えると、上端が見た目より数cm高く出て、ネコが浮いて見える
EDGE_BACK = 0.05
LEVEL = 0.16            # 上端のでこぼこのうち、粒のむらとみなしてならす深さ（m）。ブロック1段（0.2m）より小さくする
TALL = 0.12             # 塀のふつうの高さより、これ以上高い物は足場にしない（m）


def opacity_grid(p, a, cxx, cxy, cyy, ox, oy, cols, rows, cell):
    """粒を面に投影して、升目の真ん中での不透明度を出す。大きすぎる粒（霞のような物）は形を持たないので使わない。"""
    sx, sy = np.sqrt(np.maximum(cxx, 1e-8)), np.sqrt(np.maximum(cyy, 1e-8))
    log_t = np.zeros((rows, cols), np.float64)
    det = cxx * cyy - cxy * cxy
    ok = (sx < 0.4) & (sy < 0.4) & (det > 1e-12)
    for x, y, rx, ry, w, a11, a12, a22, d in zip(p[ok, 0], p[ok, 1], sx[ok], sy[ok], a[ok], cxx[ok], cxy[ok], cyy[ok], det[ok]):
        c0, c1 = max(0, int((x - REACH * rx - ox) / cell)), min(cols - 1, int((x + REACH * rx - ox) / cell))
        r0, r1 = max(0, int((y - REACH * ry - oy) / cell)), min(rows - 1, int((y + REACH * ry - oy) / cell))
        if c1 < c0 or r1 < r0:
            continue
        gx = ox + (np.arange(c0, c1 + 1) + 0.5) * cell - x
        gy = oy + (np.arange(r0, r1 + 1) + 0.5) * cell - y
        dx, dy = np.meshgrid(gx, gy)
        power = -0.5 * (a22 * dx * dx - 2 * a12 * dx * dy + a11 * dy * dy) / d
        log_t[r0:r1 + 1, c0:c1 + 1] += np.log1p(-np.minimum(0.99, w * np.exp(power)))
    return 1.0 - np.exp(log_t)


def main() -> None:
    name, z0, z1 = sys.argv[1], float(sys.argv[2]), float(sys.argv[3])
    cell = float(sys.argv[sys.argv.index("--cell") + 1]) if "--cell" in sys.argv else 0.02
    ground = float(sys.argv[sys.argv.index("--ground") + 1]) if "--ground" in sys.argv else None
    raw = (ROOT / "Assets" / "DevData" / f"{name}.bytes").read_bytes()
    count = struct.unpack_from("<I", raw, 8)[0]
    track_h, track_d, min_x, max_x = struct.unpack_from("<ffff", raw, 12)
    slabs = struct.unpack_from("<I", raw, 28)[0]
    s = np.frombuffer(raw, SPLAT, count, 64 + 16 * slabs)
    pos, alpha = s["pos"], s["color"][:, 3] / 255.0
    band = (pos[:, 2] >= z0) & (pos[:, 2] <= z1) & (alpha > 0.1)
    p, a = pos[band], alpha[band]
    cxx, cxy, cyy = (s["cov_a"][band, 0].astype(np.float64), s["cov_a"][band, 1].astype(np.float64),
                     s["cov_b"][band, 0].astype(np.float64))
    ox, oy = min_x - 8.0, track_h - 2.0
    cols, rows = int(np.ceil((max_x + 8.0 - ox) / cell)), int(np.ceil(4.5 / cell))
    base = ground if ground is not None else float(np.percentile(p[:, 1], 2))

    # 塀の奥行きを x ごとに調べる。塀の面（地面の少し上から 1.2m まで）にある粒の奥行きの中央値。
    # 塀は道と完全には平行でないので、ネコを立たせる奥行きも、固いとみなす粒の範囲も、x で変える
    import json
    step = 0.5
    xs_lane = np.arange(ox, ox + cols * cell, step)
    lane = np.full(len(xs_lane), np.nan)
    face = (p[:, 1] > base + 0.2) & (p[:, 1] < base + 1.2)
    for i, x in enumerate(xs_lane):
        near = face & (p[:, 0] >= x) & (p[:, 0] < x + step)
        if near.sum() >= 150:
            lane[i] = np.median(p[near, 2])
    good = ~np.isnan(lane)
    lane = np.interp(np.arange(len(lane)), np.flatnonzero(good), lane[good])
    lane = np.convolve(np.pad(lane, 2, mode="edge"), np.ones(5) / 5, mode="valid")
    (ROOT / "Assets" / "DevData" / f"{name}.lane.json").write_text(
        json.dumps({"x0": float(ox + step / 2), "step": step, "z": [round(float(v), 3) for v in lane]}), encoding="utf-8")
    print(f"塀の奥行き: {lane.min():.2f} 〜 {lane.max():.2f} m")

    # 塀の厚みのぶんだけを固いとする。塀の裏の庭木や、塀にかぶさる枝葉まで足場にしないため
    lane_at = np.interp(p[:, 0], xs_lane + step / 2, lane)
    thin = (p[:, 2] > lane_at - WALL_FRONT) & (p[:, 2] < lane_at + WALL_BACK)
    # 葉は足場にしない。緑が勝っている粒は固さに数えない（ネコは枝葉の中を通り抜ける）
    rgb = s["color"][band, :3].astype(np.float32)
    leafy = rgb[:, 1] > 1.06 * np.maximum(rgb[:, 0], rgb[:, 2])
    print(f"葉とみなして外した粒: {int((thin & leafy).sum()):,} 個")
    thin &= ~leafy
    acc = opacity_grid(p[thin], a[thin], cxx[thin], cxy[thin], cyy[thin], ox, oy, cols, rows, cell)
    solid = acc >= SOLID_AT
    edge = thin & (p[:, 2] < lane_at + EDGE_BACK)
    front = opacity_grid(p[edge], a[edge], cxx[edge], cxy[edge], cyy[edge], ox, oy, cols, rows, cell) >= SOLID_AT
    # ごま粒のような孤立した升目と、小さな穴をならす
    k = max(2, int(round(0.05 / cell)))
    solid = cv2.morphologyEx(solid.astype(np.uint8), cv2.MORPH_OPEN, np.ones((k, k), np.uint8))
    solid = cv2.morphologyEx(solid, cv2.MORPH_CLOSE, np.ones((2 * k + 1, 2 * k + 1), np.uint8))
    # 固い物の下は、地面まで固い（塀の中や地面の下は粒がないので、空洞に見えてしまう）
    solid = np.maximum.accumulate(solid[::-1], axis=0)[::-1]
    # 幅 0.4m より細く突き出た物（塀のすぐ裏の木の幹、電柱、支柱）は足場にしない。ネコはその手前を通る
    narrow = int(round(0.4 / cell)) | 1
    solid = cv2.morphologyEx(solid, cv2.MORPH_OPEN, np.ones((1, narrow), np.uint8))
    # 手前のふちの上端が、全体の上端より少しだけ（LEVEL 未満）低い列は、手前のふちの高さまで削る
    top_row = np.where(solid.any(0), rows - np.argmax(solid[::-1], axis=0), 0)
    front_row = np.where(front.any(0), rows - np.argmax(front[::-1], axis=0), 0)
    for c in np.flatnonzero((front_row < top_row) & ((top_row - front_row) * cell < LEVEL)):
        solid[front_row[c]:, c] = 0
    # 塀の上端は本来まっすぐ。粒のむらで数cm上下するので、上端の高さを横 1.6m の中央値でならす。
    # 葉がかぶさる所は、葉の粒を外したぶん上端が欠けて、10cm ほど低く出ることがある。
    # 中央値なので、一段低い塀や通路のような段差はそのまま残り、高いほうへも低いほうへも偏らない
    top_row = np.where(solid.any(0), rows - np.argmax(solid[::-1], axis=0), 0)
    wide = int(round(1.6 / cell)) | 1
    pad = np.pad(top_row, wide // 2, mode="edge")
    level = np.median(np.lib.stride_tricks.sliding_window_view(pad, wide), axis=1).astype(int)
    for c in np.flatnonzero((level != top_row) & (np.abs(level - top_row) * cell < LEVEL)):
        solid[:level[c], c] = 1
        solid[level[c]:, c] = 0
    # 塀のふつうの高さより TALL 以上高い物は足場にしない。塀のすぐ裏の太い幹や建物の角が、塀の厚みの中に
    # 入り込んで塔のように残るため。ふつうより高い塀が実際にある場面では、この上限を見直す
    top_row = np.where(solid.any(0), rows - np.argmax(solid[::-1], axis=0), 0)
    walls = top_row[top_row * cell + oy > base + 0.5]
    if len(walls):
        limit = int(np.median(walls) + TALL / cell)
        solid[limit:, :] = 0
    # 幅 12cm より細い縦の割れ目は埋める。粒のむらで升目1〜2列ぶんの穴が残ると、足場の切れ目と見て跳び越してしまう。
    # ネコが通れる通路は数十cm あるので、埋まらない
    crack = int(round(0.12 / cell)) | 1
    solid = cv2.morphologyEx(solid, cv2.MORPH_CLOSE, np.ones((1, crack), np.uint8))
    for x0, x1, height in ([float(v) for v in sys.argv[i + 1].split(",")] for i, arg in enumerate(sys.argv) if arg == "--level"):
        c0, c1, top = int((x0 - ox) / cell), int((x1 - ox) / cell), int(round((height - oy) / cell))
        solid[:top, c0:c1], solid[top:, c0:c1] = 1, 0
    # 地面より下は固い。路面は目印が少なく粒が粗いので、粒だけでは穴が開く
    if ground is not None:
        solid[:max(0, int(round((ground - oy) / cell))), :] = 1

    out = ROOT / "Assets" / "DevData" / f"{name}.terrain.bytes"
    out.write_bytes(MAGIC + struct.pack("<IIfff", cols, rows, ox, oy, cell) + solid.astype(np.uint8).tobytes())
    preview = (solid[::-1] * 255).astype(np.uint8)
    (ROOT / "shots").mkdir(exist_ok=True)
    cv2.imwrite(str(ROOT / "shots" / f"{name}_terrain.png"), preview)
    top_of = lambda c: (oy + (np.flatnonzero(solid[:, c]).max() + 1) * cell) if solid[:, c].any() else float("nan")   # noqa: E731
    print(f"帯の粒 {band.sum():,} 個（うち塀の厚みの中 {thin.sum():,} 個）、升目 {cols}x{rows}（{cell * 100:.0f}cm）")
    print("1m ごとの上端の高さ:", " ".join(f"{top_of(c):5.2f}" for c in range(0, cols, int(1 / cell))))
    print("->", out)


if __name__ == "__main__":
    main()
