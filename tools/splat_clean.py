"""空に伸びた、針のように細長い粒を消す。電線のまわりの放射状の筋や、線の横に出る薄い影の線を減らす。

    python tools/splat_clean.py <名前>

入力は Assets/DevData/<名前>.bytes と .views.json（学習に使った視点と、そのコマの場所）。
最初に流したときに、元のファイルを <名前>.orig.bytes として残し、以後はそれを元に作り直す。

電線のような細い物は、横へ動くだけの映像からは奥行きが決まらない。学習は、細長い粒を何本も少しずつずらして
置いて帳尻を合わせるので、見る位置が少し変わると、放射状の筋や二重の線になって見える。
ここでは、画面の中で長く伸びる細長い粒のうち、学習に使ったコマの上で「まわりが空」の所にある物だけを消す。
屋根の縁や雨どいも細長い粒でできているが、まわりが空でないので残る。電線そのものも消える。
"""
import json
import shutil
import struct
import sys
from pathlib import Path

import cv2
import numpy as np

ROOT = Path(__file__).resolve().parent.parent
SPLAT = np.dtype([("pos", "<f4", 3), ("cov_a", "<f4", 3), ("cov_b", "<f4", 3), ("color", "u1", 4)])
LONG = 0.05              # 3σ の長さ ÷ 奥行き。これ以上なら、画面の中で長く伸びる（画角40度、幅1920で約130画素）
THIN = 8.0               # 長さ ÷ 太さ。これ以上なら細長い
SKY = 0.5                # まわり（25画素角）のうち、空の画素がこの割合を超えていれば「空にある」


def main() -> None:
    name = sys.argv[1]
    data = ROOT / "Assets" / "DevData"
    path, orig = data / f"{name}.bytes", data / f"{name}.orig.bytes"
    if not orig.exists():
        shutil.copy(path, orig)
    raw = bytearray(orig.read_bytes())
    _, count, _, _, _, _, slabs = struct.unpack_from("<IIffffI", raw, 4)
    start = 64 + 16 * slabs
    s = np.frombuffer(bytes(raw), SPLAT, count, start)
    p = s["pos"]
    cov = np.zeros((count, 3, 3), np.float32)
    cov[:, 0, 0], cov[:, 0, 1], cov[:, 0, 2] = s["cov_a"][:, 0], s["cov_a"][:, 1], s["cov_a"][:, 2]
    cov[:, 1, 1], cov[:, 1, 2], cov[:, 2, 2] = s["cov_b"][:, 0], s["cov_b"][:, 1], s["cov_b"][:, 2]
    cov[:, 1, 0], cov[:, 2, 0], cov[:, 2, 1] = cov[:, 0, 1], cov[:, 0, 2], cov[:, 1, 2]
    w = np.linalg.eigvalsh(cov)
    long_, mid = np.sqrt(np.maximum(w[:, 2], 0)), np.sqrt(np.maximum(w[:, 1], 1e-12))
    needle = np.nonzero((3 * long_ / np.maximum(p[:, 2], 0.5) > LONG) & (long_ / mid > THIN))[0]

    votes, seen = np.zeros(len(needle)), np.zeros(len(needle))
    for v in json.loads((data / f"{name}.views.json").read_text(encoding="utf-8"))["views"]:
        img = cv2.imread(v["image"])
        if img is None:
            continue
        h, wd = img.shape[:2]
        b, r = img[..., 0].astype(np.int32), img[..., 2].astype(np.int32)
        around = cv2.blur(((b > r + 18) & (b > 150)).astype(np.float32), (25, 25))
        rot = np.array(v["worldToView"], np.float32).reshape(-1)
        rot = rot.reshape(4, 4)[:3, :3] if rot.size == 16 else rot.reshape(3, 3)
        t = (p[needle] - np.array(v["pos"], np.float32)) @ rot.T
        z = np.maximum(t[:, 2], 0.5)
        px, py = v["fx"] * t[:, 0] / z + v["cx"], h - (v["fy"] * t[:, 1] / z + v["cyUp"])
        ok = (t[:, 2] > 0.5) & (px >= 0) & (px < wd) & (py >= 0) & (py < h)
        xi, yi = np.clip(px.astype(int), 0, wd - 1), np.clip(py.astype(int), 0, h - 1)
        votes[ok] += around[yi[ok], xi[ok]] > SKY
        seen[ok] += 1
    gone = needle[(seen >= 2) & (votes / np.maximum(seen, 1) > 0.5)]
    for i in gone:
        raw[start + 40 * int(i) + 39] = 0       # 不透明度を 0 にする（並びは変えない）
    path.write_bytes(raw)
    print(f"細長い粒 {len(needle):,} 個のうち、空にある {len(gone):,} 個を消した（全体 {count:,} 個）-> {path}")


if __name__ == "__main__":
    main()
