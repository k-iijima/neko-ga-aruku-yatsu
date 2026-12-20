"""3DGS の粒から、当たり判定の升目を作る。

    python tools/splat_terrain.py <名前> <帯の手前> <帯の奥> [--cell 0.05] [--ground -1.2]

ネコが走る面は、横位置 x と高さ y の縦の面。奥行きが 帯の手前〜帯の奥 に入る粒を、その面に投影して、
粒の濃さが十分な升目を「固い」とする。掘る跡の升目（DigMask）と同じ考え方なので、掘れば当たり判定も消える。
入力は Assets/DevData/<名前>.bytes（tools/splat_export.py の出力）、出力は Assets/DevData/<名前>.terrain.bytes と、
目で確かめるための shots/<名前>_terrain.png。
"""
import struct
import sys
from pathlib import Path

import cv2
import numpy as np

ROOT = Path(__file__).resolve().parent.parent
SPLAT = np.dtype([("pos", "<f4", 3), ("cov_a", "<f4", 3), ("cov_b", "<f4", 3), ("color", "u1", 4)])
MAGIC = b"WTER"
SOLID_AT = 0.6          # 重ねた濃さがこれ以上なら固い
EXTENT = 0.6            # 粒の広がりのうち、形とみなす範囲（σ の何倍か）。大きいと形が太る


def main() -> None:
    name, z0, z1 = sys.argv[1], float(sys.argv[2]), float(sys.argv[3])
    cell = float(sys.argv[sys.argv.index("--cell") + 1]) if "--cell" in sys.argv else 0.05
    ground = float(sys.argv[sys.argv.index("--ground") + 1]) if "--ground" in sys.argv else None
    raw = (ROOT / "Assets" / "DevData" / f"{name}.bytes").read_bytes()
    count = struct.unpack_from("<I", raw, 8)[0]
    track_h, track_d, min_x, max_x = struct.unpack_from("<ffff", raw, 12)
    slabs = struct.unpack_from("<I", raw, 28)[0]
    s = np.frombuffer(raw, SPLAT, count, 64 + 16 * slabs)
    pos, alpha = s["pos"], s["color"][:, 3] / 255.0
    band = (pos[:, 2] >= z0) & (pos[:, 2] <= z1) & (alpha > 0.1)
    p, a = pos[band], alpha[band]
    sx = np.sqrt(np.maximum(s["cov_a"][band, 0], 1e-8)) * EXTENT      # x と y の広がり
    sy = np.sqrt(np.maximum(s["cov_b"][band, 0], 1e-8)) * EXTENT

    ox, oy = min_x - 8.0, track_h - 2.0
    cols, rows = int(np.ceil((max_x + 8.0 - ox) / cell)), int(np.ceil(4.5 / cell))
    acc = np.zeros((rows, cols), np.float32)
    # 粒ごとに、広がりの中の升目へ濃さを足す。大きすぎる粒（霞のような物）は形を持たないので使わない
    ok = (sx < 0.4 * EXTENT) & (sy < 0.4 * EXTENT)
    for x, y, rx, ry, w in zip(p[ok, 0], p[ok, 1], sx[ok], sy[ok], a[ok]):
        c0, c1 = int((x - rx - ox) / cell), int((x + rx - ox) / cell)
        r0, r1 = int((y - ry - oy) / cell), int((y + ry - oy) / cell)
        if c1 < 0 or r1 < 0 or c0 >= cols or r0 >= rows:
            continue
        acc[max(r0, 0):r1 + 1, max(c0, 0):c1 + 1] += w
    solid = acc >= SOLID_AT
    # ごま粒のような孤立した升目と、小さな穴をならす
    solid = cv2.morphologyEx(solid.astype(np.uint8), cv2.MORPH_OPEN, np.ones((2, 2), np.uint8))
    solid = cv2.morphologyEx(solid, cv2.MORPH_CLOSE, np.ones((3, 3), np.uint8))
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
    tops = [(oy + (np.flatnonzero(solid[:, c]).max() + 1) * cell) if solid[:, c].any() else float("nan") for c in range(0, cols, int(2 / cell))]
    print(f"帯の粒 {band.sum():,} 個、升目 {cols}x{rows}（{cell * 100:.0f}cm）、固い升目 {solid.mean() * 100:.0f}%")
    print("2m ごとの上端の高さ:", " ".join("  ---" if np.isnan(t) else f"{t:5.2f}" for t in tops))
    print("->", out)


if __name__ == "__main__":
    main()
