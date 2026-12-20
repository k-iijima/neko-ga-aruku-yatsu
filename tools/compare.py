"""Unity で撮った 3DGS と、同じ視点の写真（学習に使っていない）を左右に並べる。

    python tools/compare.py <名前> 0,8,16 [写真の基準フォルダ]     # 左 = 写真、右 = Unity。shots/<名前>_compare.jpg
"""
import json
import sys
from pathlib import Path

import cv2
import numpy as np

ROOT = Path(__file__).resolve().parent.parent


def main() -> None:
    name, indices = sys.argv[1], [int(s) for s in sys.argv[2].split(",")]
    base = Path(sys.argv[3]) if len(sys.argv) > 3 else ROOT
    views = json.loads((ROOT / "Assets" / "DevData" / f"{name}.views.json").read_text(encoding="utf-8"))["views"]
    rows = []
    for i in indices:
        photo = cv2.imread(str(base / views[i]["image"]))
        shot = cv2.imread(str(ROOT / "shots" / f"{name}_view{i}.png"))
        shot = cv2.resize(shot, (photo.shape[1], photo.shape[0]))
        diff = photo.astype(np.float64) - shot.astype(np.float64)
        psnr = 10 * np.log10(255 ** 2 / max((diff ** 2).mean(), 1e-9))
        row = np.hstack([photo, shot])
        cv2.putText(row, f"view {i}  photo | unity   PSNR {psnr:.1f} dB", (20, 50), cv2.FONT_HERSHEY_SIMPLEX, 1.4, (0, 255, 255), 3)
        h = 520
        rows.append(cv2.resize(row, (int(row.shape[1] * h / row.shape[0]), h), interpolation=cv2.INTER_AREA))
        print(f"view {i}: PSNR {psnr:.2f} dB")
    w = min(r.shape[1] for r in rows)
    out = ROOT / "shots" / f"{name}_compare.jpg"
    cv2.imwrite(str(out), np.vstack([r[:, :w] for r in rows]), [cv2.IMWRITE_JPEG_QUALITY, 90])
    print("->", out)


if __name__ == "__main__":
    main()
