"""ネコが歩く塀の上の明るさを、x ごとに景色の粒から測る。木陰に入ったネコを、その分だけ暗くするのに使う。

    python tools/splat_light.py <名前>

入力は Assets/DevData/<名前>.bytes、.lane.json、.terrain.bytes。出力は .lane.json に "light" を足す（塀の奥行きと同じ刻み）。
値は、舞台全体の塀の上の明るさ（中央値）を 1 とした倍率。

塀の笠（上のブロック）はどこも同じコンクリートなので、明るさの違いは、ほぼ光の当たり方の違いとみなせる。
粒のむらと汚れを拾いすぎないように、横 1.5m でならし、0.88〜1.12 に収める。光は舞台ごとに固定なので、
実行時は表を引くだけで済む。
"""
import json
import struct
import sys
from pathlib import Path

import numpy as np

ROOT = Path(__file__).resolve().parent.parent
SPLAT = np.dtype([("pos", "<f4", 3), ("cov_a", "<f4", 3), ("cov_b", "<f4", 3), ("color", "u1", 4)])
SMOOTH = 1.5             # ならす幅（m）
RANGE = (0.88, 1.12)   # 控えめにする。明るさは、ユーザーが見て決めた値（2026-12-20）から大きく動かさない


def main() -> None:
    name = sys.argv[1]
    data = ROOT / "Assets" / "DevData"
    raw = (data / f"{name}.bytes").read_bytes()
    _, count, _, _, _, _, slabs = struct.unpack_from("<IIffffI", raw, 4)
    s = np.frombuffer(raw, SPLAT, count, 64 + 16 * slabs)
    p, c = s["pos"], s["color"].astype(np.float32)
    lane_path = data / f"{name}.lane.json"
    lane = json.loads(lane_path.read_text(encoding="utf-8"))
    xs = lane["x0"] + lane["step"] * np.arange(len(lane["z"]))
    grid = (data / f"{name}.terrain.bytes").read_bytes()
    cols, rows, ox, oy, cell = struct.unpack_from("<IIfff", grid, 4)
    solid = np.frombuffer(grid, np.uint8, cols * rows, 24).reshape(rows, cols)
    top = oy + (rows - np.argmax(solid[::-1], axis=0)) * cell
    wall_z = np.interp(p[:, 0], xs, lane["z"])
    wall_y = np.interp(p[:, 0], ox + cell * (np.arange(cols) + 0.5), top)
    # 塀の上端から 10cm 下までの、塀の線の近くにある粒（笠の手前の面と上の面）
    band = (np.abs(p[:, 2] - wall_z) < 0.12) & (p[:, 1] > wall_y - 0.10) & (p[:, 1] < wall_y + 0.02) & (c[:, 3] > 60)
    lum = c[:, :3].mean(axis=1)
    half = lane["step"] * 1.5
    raw_light = np.full(len(xs), np.nan)
    for i, x in enumerate(xs):
        m = band & (np.abs(p[:, 0] - x) < half)
        if m.sum() > 30:
            raw_light[i] = np.median(lum[m])
    whole = np.nanmedian(raw_light)
    light = np.where(np.isnan(raw_light), whole, raw_light) / whole
    n = max(1, int(round(SMOOTH / lane["step"])) | 1)
    light = np.convolve(np.pad(light, n // 2, mode="edge"), np.ones(n) / n, mode="valid")
    light = np.clip(light, *RANGE)
    lane["light"] = [round(float(v), 3) for v in light]
    lane_path.write_text(json.dumps(lane), encoding="utf-8")
    print(f"塀の上の明るさ: {light.min():.2f} 〜 {light.max():.2f} 倍（中央値を 1 として）-> {lane_path}")


if __name__ == "__main__":
    main()
