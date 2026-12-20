"""景色の粒から、屋根の手前の縁（軒先）を拾う。別のネコが屋根の上で待つ位置に使う。

    python tools/splat_roofs.py <名前>

入力は Assets/DevData/<名前>.bytes、出力は Assets/DevData/<名前>.roofs.json（x ごとの縁の位置。足元の高さと奥行き）と、
目で確かめるための表示。

屋根は、奥へ行くほど高くなる斜めの面。横位置 50cm ごとに、塀より奥で目より高い粒（葉の緑は除く）を、
奥行きと高さの面に並べ、勾配が屋根らしい直線（約10〜45度）を探す。直線に乗る粒が十分あれば屋根とし、
その手前の端を縁とする。家の壁（垂直）や、ばらばらな枝は直線に乗らないので外れる。
最後に、隣の位置と高さのそろった縁だけを残す（軒先は水平に続く）。
"""
import json
import struct
import sys
from pathlib import Path

import numpy as np

ROOT = Path(__file__).resolve().parent.parent
SPLAT = np.dtype([("pos", "<f4", 3), ("cov_a", "<f4", 3), ("cov_b", "<f4", 3), ("color", "u1", 4)])
STEP = 0.5               # 横の刻み（m）
NEAR, FAR = 4.0, 14.0    # 探す奥行き（m）
LOW, HIGH = 1.5, 6.0     # 探す高さ（m）
SLOPE = (0.18, 1.0)      # 屋根の勾配（高さ÷奥行き）
FIT = 0.12               # 直線からこの距離までを、同じ面の粒とみなす（m）
LEVEL = 0.08            # 隣の縁と高さがこれ以内なら、同じ軒先とみなす（m）
ENOUGH = 60              # 面とみなす粒の数


def main() -> None:
    name = sys.argv[1]
    raw = (ROOT / "Assets" / "DevData" / f"{name}.bytes").read_bytes()
    _, count, _, _, min_x, max_x, slabs = struct.unpack_from("<IIffffI", raw, 4)
    s = np.frombuffer(raw, SPLAT, count, 64 + 16 * slabs)
    p, c = s["pos"], s["color"].astype(np.float32)
    leafy = c[:, 1] > 1.06 * np.maximum(c[:, 0], c[:, 2])
    keep = (c[:, 3] > 25) & ~leafy & (p[:, 2] > NEAR) & (p[:, 2] < FAR) & (p[:, 1] > LOW) & (p[:, 1] < HIGH)
    p = p[keep]
    rng = np.random.default_rng(0)
    found = []
    for x0 in np.arange(min_x, max_x, STEP):
        q = p[(p[:, 0] >= x0) & (p[:, 0] < x0 + STEP)]
        if len(q) < ENOUGH:
            continue
        z, y = q[:, 2], q[:, 1]
        best = (0, None, 0.0)
        for _ in range(200):
            i, j = rng.integers(0, len(q), 2)
            if abs(z[i] - z[j]) < 0.3:
                continue
            slope = (y[j] - y[i]) / (z[j] - z[i])
            if not SLOPE[0] <= slope <= SLOPE[1]:
                continue
            on = np.abs(y - (y[i] + slope * (z - z[i]))) / np.hypot(1.0, slope) < FIT
            if on.sum() > best[0]:
                best = (int(on.sum()), on, float(slope))
        if best[0] < ENOUGH:
            continue
        on = best[1]
        # 面に乗る粒が奥行き 0.6m 以上続いていること（ひさしや窓枠の小さな面を外す）
        if np.ptp(z[on]) < 0.6:
            continue
        front = np.percentile(z[on], 3)
        edge = on & (z < front + 0.15)
        # 探す範囲の端で切れた面は、縁ではない（面の途中を縁と見てしまう）
        if front < NEAR + 0.25 or np.median(y[edge]) < LOW + 0.2:
            continue
        found.append({"x": round(float(x0 + STEP / 2), 3), "y": round(float(np.median(y[edge])), 3),
                      "z": round(float(front + 0.08), 3), "slope": round(best[2], 3), "count": best[0]})
    # 軒先は水平に続く。隣の位置に、同じ高さ、同じ奥行きの縁がある物だけを残す。斜めに伸びた枝や、家の壁の一部を
    # 屋根と見まちがえた物は、隣と高さがそろわないので外れる
    def level(a: dict, b: dict) -> bool:
        return abs(a["x"] - b["x"]) < STEP * 1.5 and abs(a["y"] - b["y"]) < LEVEL and abs(a["z"] - b["z"]) < 0.25
    found = [e for e in found if any(o is not e and level(e, o) for o in found)]
    out = ROOT / "Assets" / "DevData" / f"{name}.roofs.json"
    out.write_text(json.dumps({"step": STEP, "edges": found}), encoding="utf-8")
    print(f"屋根の縁 {len(found)} か所 -> {out}")
    for e in found:
        print(f"  x {e['x']:6.2f}  高さ {e['y']:5.2f}  奥行き {e['z']:5.2f}  粒 {e['count']}")


if __name__ == "__main__":
    main()
