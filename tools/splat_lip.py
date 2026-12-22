"""ネコの足が、塀の手前のふちにどれだけ隠れるかを x ごとに調べ、足を置く高さの直しを lane.json に足す。

    python tools/splat_lip.py <名前>            # Assets/DevData/<名前>.lane.json に "lip" を足す
    python tools/splat_lip.py <名前> --look     # 書かずに、1m ごとの値を出すだけ

ネコの絵は、塀の線より少し奥に差し込む（CatDirector.FootBack）。それより手前の粒は、ネコの上に描かれる。当たり判定の上端は
横 1.6m でならしてあるが、見た目の塀の上端（手前のふちの粒）は場所ごとに数cm 上下するので、足先が見える所と、ふちに沈んで
見えない所ができる。カメラは水平にしか動かないので、足のどの高さまで隠れるかは x だけで決まる。カメラから足元を見る線の上に
ある粒の不透明度を重ね、半分を超えるいちばん高い所を「見た目の上端」とする。足を、そこから SHOW だけ下に置く。
葉の粒（緑が勝っている物）は数えない。葉は塀の上端ではないので、足を葉の上まで持ち上げると、塀から浮く。
入力は Assets/DevData/<名前>.bytes、.terrain.bytes、.lane.json。
"""
import json
import struct
import sys
from pathlib import Path

import numpy as np

ROOT = Path(__file__).resolve().parent.parent
SPLAT = np.dtype([("pos", "<f4", 3), ("cov_a", "<f4", 3), ("cov_b", "<f4", 3), ("color", "u1", 4)])
FOOT_BACK, FOOT_SINK = 0.05, 0.012      # CatDirector と同じ値
STEP = 0.05                             # x の刻み（m）
SHOW = 0.004                            # 足先を、見た目の上端よりこれだけ下に置く（m）。接点が浮いて見えない程度
LIMIT = 0.04                            # 直す量の上限（m）。これを超える所は、ふちでなく手前の物に隠れている
BODY = 0.45                             # 体の当たり判定の幅（m）。CatBody.Width と同じ
STEP_UP = 0.12                          # またいで上がれる段差（m）。CatBody.StepUp と同じ
DOWN = 0.01                             # 足を下げる量の上限（m）
# 計算した量に掛ける割合。計算どおりに上げると、撮った画面では足が 0.7〜1.3cm 浮いた（x=-1.1 と x=2.8 で確かめた）。
# 塀の上面の粒は、横から見ると厚さ数mm の薄い膜で、計算ほどには足を隠さない。浮くより、少し沈むほうへ寄せる
GAIN = 0.6


def main() -> None:
    name = sys.argv[1]
    data = ROOT / "Assets" / "DevData"
    raw = (data / f"{name}.bytes").read_bytes()
    count = struct.unpack_from("<I", raw, 8)[0]
    eye_y, eye_z, min_x, max_x = struct.unpack_from("<ffff", raw, 12)
    slabs = struct.unpack_from("<I", raw, 28)[0]
    s = np.frombuffer(raw, SPLAT, count, 64 + 16 * slabs)
    lane = json.loads((data / f"{name}.lane.json").read_text(encoding="utf-8"))
    t = (data / f"{name}.terrain.bytes").read_bytes()
    cols, rows, ox, oy, cell = struct.unpack_from("<IIfff", t, 4)
    solid = np.frombuffer(t, np.uint8, cols * rows, 24).reshape(rows, cols)
    top_of = np.where(solid.any(0), oy + (rows - np.argmax(solid[::-1], axis=0)) * cell, np.nan)

    pos, alpha = s["pos"].astype(np.float64), s["color"][:, 3] / 255.0
    rgb = s["color"][:, :3].astype(np.float32)
    leafy = rgb[:, 1] > 1.06 * np.maximum(rgb[:, 0], rgb[:, 2])
    cxx, cxy, cyy = s["cov_a"][:, 0].astype(np.float64), s["cov_a"][:, 1].astype(np.float64), s["cov_b"][:, 0].astype(np.float64)
    det = cxx * cyy - cxy * cxy
    lane_x = lane["x0"] + lane["step"] * np.arange(len(lane["z"]))
    xs = np.arange(min_x - 1.0, max_x + 1.0, STEP)
    lip = np.full(len(xs), np.nan)
    ys = np.arange(-0.08, 0.0801, 0.0025)
    order = np.argsort(pos[:, 0])
    px = pos[order, 0]
    for i, x in enumerate(xs):
        c = int((x - ox) / cell)
        if c < 0 or c >= cols or np.isnan(top_of[c]):
            continue
        top = float(top_of[c])
        zc = float(np.interp(x, lane_x, lane["z"])) + FOOT_BACK
        near = order[np.searchsorted(px, x - 0.5):np.searchsorted(px, x + 0.5)]
        k = near[(pos[near, 2] < zc) & (pos[near, 2] > eye_z + 0.3) & (alpha[near] > 0.05) & (det[near] > 1e-12) & ~leafy[near]
                 & (cxx[near] < 0.16) & (cyy[near] < 0.16)]
        if len(k) == 0:
            continue
        # 足元 (x, top + y, zc) を見る線が、粒の奥行きで通る所
        scale = (pos[k, 2] - eye_z) / (zc - eye_z)
        ray_y = eye_y + (top + ys[:, None] - eye_y) * scale[None, :]
        dx, dy = x - pos[k, 0][None, :], ray_y - pos[k, 1][None, :]
        power = -0.5 * (cyy[k] * dx * dx - 2 * cxy[k] * dx * dy + cxx[k] * dy * dy) / det[k]
        seen = 1.0 - np.exp(np.log1p(-np.minimum(0.99, alpha[k] * np.exp(power))).sum(axis=1))
        hidden = np.flatnonzero(seen >= 0.5)
        if len(hidden) == 0 or hidden.max() == len(ys) - 1:
            continue                       # 何にも隠れていないか、ふちでない物（手前の柱など）に隠れている
        lip[i] = ys[hidden.max()]
    # 体の高さは、その列でなく、体の幅（BODY）の中のいちばん高い所で決まる（CatBody.MoveY）。足はそこから FOOT_SINK 下に
    # ある。見た目の上端（列の上端 + lip）から SHOW だけ下へ動かす量を求める
    col_of = np.clip(((xs - ox) / cell).astype(int), 0, cols - 1)
    half = int(round(BODY / 2 / cell))
    filled = np.where(np.isnan(top_of), -np.inf, top_of)
    # またげない高さ（STEP_UP）より高い列は、体がその上に載ることはないので数えない（段のすぐ下に立っているとき）
    def support(c: int) -> float:
        near = filled[max(0, c - half):c + half + 1]
        return float(near[near <= filled[c] + STEP_UP].max())
    body_top = np.array([support(c) for c in col_of])
    # 下げるほうは DOWN まで。目より低い面（切れ目の底）は上から見えていて、ふちに隠れない。下げすぎると足が面に沈む
    fix = np.clip((top_of[col_of] + lip - (body_top - FOOT_SINK) - SHOW) * GAIN, -DOWN, LIMIT)
    good = ~np.isnan(fix)
    fix = np.interp(np.arange(len(fix)), np.flatnonzero(good), fix[good])
    # 足が上下に震えないよう、横 0.3m の中央値を取ってから、0.2m でなめらかにする
    w = int(round(0.3 / STEP)) | 1
    fix = np.median(np.lib.stride_tricks.sliding_window_view(np.pad(fix, w // 2, mode="edge"), w), axis=1)
    fix = np.convolve(np.pad(fix, 2, mode="edge"), np.ones(5) / 5, mode="valid")
    per_m = int(round(1 / STEP))
    print("カメラの高さ %.2f、奥行き %.2f。x %.1f から 1m ごとの、足を動かす量（cm）:" % (eye_y, eye_z, xs[0]))
    print(" ".join("%+.1f" % (v * 100) for v in fix[::per_m]))
    print("範囲 %+.1f 〜 %+.1f cm、中央 %+.1f cm" % (fix.min() * 100, fix.max() * 100, np.median(fix) * 100))
    if "--look" in sys.argv:
        for x in (-6.0, -5.5, -5.0, -4.5, -4.0, -3.5, -2.5, -2.0, -1.0, 1.0, 2.0, 3.0, 4.0, 5.0, 6.0):
            j = int(round((x - xs[0]) / STEP))
            if 0 <= j < len(xs):
                print("  x %+.1f: 上端 %.2f、見た目の上端との差 %s cm、直し %+.1f cm" % (
                    x, top_of[int((x - ox) / cell)], "なし" if np.isnan(lip[j]) else "%+.1f" % (lip[j] * 100), fix[j] * 100))
        return
    lane.update(lip_x0=float(xs[0]), lip_step=STEP, lip=[round(float(v), 4) for v in fix])
    (data / f"{name}.lane.json").write_text(json.dumps(lane), encoding="utf-8")
    print("->", data / f"{name}.lane.json")


if __name__ == "__main__":
    main()
