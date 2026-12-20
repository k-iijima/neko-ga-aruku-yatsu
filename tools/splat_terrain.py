"""3DGS の粒から、当たり判定の升目を作る。

    python tools/splat_terrain.py <名前> <帯の手前> <帯の奥> [--cell 0.05] [--ground -1.2]

ネコが走る面は、横位置 x と高さ y の縦の面。奥行きが 帯の手前〜帯の奥 に入る粒を、その面に投影して、
升目の真ん中での不透明度（描くときと同じガウスの重なり）が半分を超える升目を「固い」とする。
見た目のふちと当たり判定のふちをそろえるため。粒の広がりを箱で数えると、ふちが10cmほど太る。掘る跡の升目（DigMask）と同じ考え方なので、掘れば当たり判定も消える。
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
    cxx, cxy, cyy = s["cov_a"][band, 0].astype(np.float64), s["cov_a"][band, 1].astype(np.float64), s["cov_b"][band, 0].astype(np.float64)
    sx, sy = np.sqrt(np.maximum(cxx, 1e-8)), np.sqrt(np.maximum(cyy, 1e-8))

    ox, oy = min_x - 8.0, track_h - 2.0
    cols, rows = int(np.ceil((max_x + 8.0 - ox) / cell)), int(np.ceil(4.5 / cell))
    # 透過率の対数を足していく。大きすぎる粒（霞のような物）は形を持たないので使わない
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
    acc = 1.0 - np.exp(log_t)
    solid = acc >= SOLID_AT
    # ごま粒のような孤立した升目と、小さな穴をならす
    k = max(2, int(round(0.05 / cell)))
    solid = cv2.morphologyEx(solid.astype(np.uint8), cv2.MORPH_OPEN, np.ones((k, k), np.uint8))
    solid = cv2.morphologyEx(solid, cv2.MORPH_CLOSE, np.ones((2 * k + 1, 2 * k + 1), np.uint8))
    # 塀の上端は本来まっすぐ。粒のむらで数cm上下するので、幅 1.5m より狭いへこみは埋める（路地の切れ目は残る）
    wide = int(round(1.5 / cell)) | 1
    solid = cv2.morphologyEx(solid, cv2.MORPH_CLOSE, np.ones((1, wide), np.uint8))
    # 固い物の下は、地面まで固い（塀の中や地面の下は粒がないので、空洞に見えてしまう）
    below = np.maximum.accumulate(solid[::-1], axis=0)[::-1]
    solid = below
    # 地面より下は固い。路面は目印が少なく粒が粗いので、粒だけでは穴が開く
    if ground is not None:
        solid[:max(0, int(round((ground - oy) / cell))), :] = 1

    out = ROOT / "Assets" / "DevData" / f"{name}.terrain.bytes"
    out.write_bytes(MAGIC + struct.pack("<IIfff", cols, rows, ox, oy, cell) + solid.astype(np.uint8).tobytes())
    preview = np.repeat(np.repeat((solid[::-1] * 255).astype(np.uint8), 2, axis=0), 2, axis=1)
    (ROOT / "shots").mkdir(exist_ok=True)
    cv2.imwrite(str(ROOT / "shots" / f"{name}_terrain.png"), preview)
    top_of = lambda c: (oy + (np.flatnonzero(solid[:, c]).max() + 1) * cell) if solid[:, c].any() else float("nan")   # noqa: E731
    tops = [top_of(c) for c in range(0, cols, int(2 / cell))]

    # 足場の上端のすぐ下にある粒の奥行き（中央値）を、0.5m ごとに取る。粒のない所は前後から補う
    import json
    step = 0.5
    xs_lane = np.arange(ox, ox + cols * cell, step)
    lane = np.full(len(xs_lane), np.nan)
    for i, x in enumerate(xs_lane):
        top = top_of(min(cols - 1, int((x + step / 2 - ox) / cell)))
        near = (p[:, 0] >= x) & (p[:, 0] < x + step) & (p[:, 1] > top - 0.25) & (p[:, 1] < top + 0.02)
        if near.sum() >= 20:
            lane[i] = np.median(p[near, 2])
    good = ~np.isnan(lane)
    lane = np.interp(np.arange(len(lane)), np.flatnonzero(good), lane[good])
    lane = np.convolve(np.pad(lane, 2, mode="edge"), np.ones(5) / 5, mode="valid")
    (ROOT / "Assets" / "DevData" / f"{name}.lane.json").write_text(
        json.dumps({"x0": float(ox + step / 2), "step": step, "z": [round(float(v), 3) for v in lane]}), encoding="utf-8")
    print(f"立たせる奥行き: {np.nanmin(lane):.2f} 〜 {np.nanmax(lane):.2f} m")
    print(f"帯の粒 {band.sum():,} 個、升目 {cols}x{rows}（{cell * 100:.0f}cm）、固い升目 {solid.mean() * 100:.0f}%")
    print("2m ごとの上端の高さ:", " ".join("  ---" if np.isnan(t) else f"{t:5.2f}" for t in tops))
    print("->", out)


if __name__ == "__main__":
    main()
