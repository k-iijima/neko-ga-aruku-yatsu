"""ネコの動きの連番を、実機に入れる形に詰める。

    python tools/pack_cat.py Assets/Generated/animation/cat_5p

入力は <接頭辞>_walk、_run、_air、_fall、_land、_squeeze、_jumpup、_jumpdown、_turn、_idle のフォルダ（tools/video_frames.py の出力）。
出力は Assets/DevData/Resources/Cat/<名前>/ の絵と meta.json。

絵には、舞台の光を焼き込む（tools/cat_light.py）。
絵は、画面に映る大きさに合わせて縮める。動きによって元の絵の細かさが違い（1画素 0.65〜1.6mm）、細かい物は
そのまま入れると実機の記憶域を大きく使う（264枚をそのまま入れると約400MB）。TARGET_MPP より細かい絵だけを縮め、
meta.json の長さ（画素）と倍率を合わせて直す。
"""
import json
import shutil
import sys
from pathlib import Path

import cv2

from cat_light import relight

ROOT = Path(__file__).resolve().parent.parent
BASE_MPP = 0.00065
TARGET_MPP = 0.0011      # 塀まで約3m、横の画角40度、幅1920画素で、1画素は約1.15mm
NAMES = ("walk", "run", "air", "fall", "land", "squeeze", "jumpup", "jumpdown", "turn", "idle", "jumpover", "hiss", "meow", "scramble", "slip", "sitdown", "sit", "wash", "poke", "rise", "liedown", "lie", "lierise", "curl", "sleep", "stretch")
LENGTHS = ("cx", "cy", "ground_px_per_frame", "dx_px", "dy_px", "air_accel_px", "land_px", "standoff_px", "floor_px", "spot_px")


def main() -> None:
    prefix = Path(sys.argv[1])
    light = "--flat" not in sys.argv      # --flat を付けると、光を焼き込まない（比べるため）
    out_root = ROOT / "Assets" / "DevData" / "Resources" / "Cat"
    total = 0
    for name in NAMES:
        src = Path(f"{prefix}_{name}")
        meta = json.loads((src / "meta.json").read_text(encoding="utf-8"))
        mpp = BASE_MPP * meta.get("mpp_scale", 1.0)
        k = min(1.0, mpp / TARGET_MPP)
        dst = out_root / name
        shutil.rmtree(dst, ignore_errors=True)
        dst.mkdir(parents=True)
        files = sorted(src.glob("*.png"))
        for i, f in enumerate(files, 1):
            img = cv2.imread(str(f), cv2.IMREAD_UNCHANGED)
            if k < 1.0:
                img = cv2.resize(img, (max(1, round(img.shape[1] * k)), max(1, round(img.shape[0] * k))), interpolation=cv2.INTER_AREA)
            if light:
                img = relight(img)
            cv2.imwrite(str(dst / f"{i:03d}.png"), img)
            total += img.shape[0] * img.shape[1]
        for key in LENGTHS:
            if key in meta:
                meta[key] *= k
        for key in ("foot_px", "lift_px", "anchor_px"):
            if key in meta:
                meta[key] = [v * k for v in meta[key]]
        meta["mpp_scale"] = meta.get("mpp_scale", 1.0) / k
        (dst / "meta.json").write_text(json.dumps(meta), encoding="utf-8")
        print(f"{name:9s} {len(files):3d} 枚  {k:.2f} 倍  {img.shape[1]}x{img.shape[0]}")
    print(f"合計 {total / 1e6:.1f} 百万画素（圧縮なしで {total * 4 / 1e6:.0f} MB、ASTC 4x4 で約 {total / 1e6:.0f} MB）")


if __name__ == "__main__":
    main()
