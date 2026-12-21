"""奥から跳び乗ってくる別のネコ（試作）の絵をそろえる。

    python tools/pack_visitor.py

入力は Assets/Generated/animation/cat_5v_sit（屋根の上で座って待つ）、cat_5v_roofjump（屋根から手前へ跳び降りる）、
cat_5p_jumpup_v（塀の裏から跳び乗る。主役の跳び乗る絵の、通り道を持つ古い版）、cat_5p_idle（着地のあと立っている）。出力は data/visitor/<sit|drop|up|stand>/。

- 毛の色を変えて、主役とは別のネコにする（橙の毛の所だけを灰色の縞に置き換える。白い毛はそのまま）。
- 主役と同じ光を焼き込む（tools/cat_light.py）。
- 座った絵は、面積では大きさを合わせられない。座った高さが、歩くときの高さの約1.35倍になるように決める。
"""
import json
import shutil
from pathlib import Path

import cv2
import numpy as np

from cat_light import relight

ROOT = Path(__file__).resolve().parent.parent
SRC = ROOT / "Assets" / "Generated" / "animation"
OUT = ROOT / "data" / "visitor"
PACKED = ROOT / "Assets" / "DevData" / "Resources" / "Visitor"
SIT_TALL = 1.35


def grey_tabby(img: np.ndarray) -> np.ndarray:
    f = img.astype(np.float32)
    b, g, r = f[..., 0], f[..., 1], f[..., 2]
    lum = 0.114 * b + 0.587 * g + 0.299 * r
    orange = np.clip((r - b) / np.maximum(r, 1) / 0.55, 0, 1)       # 橙の毛は 1、白い毛は 0
    v = np.clip((lum - 110) * 1.25 + 105, 0, 255)                   # 縞の濃淡を少し強める
    tint = np.stack([v * 1.02, v, v * 0.97], -1)
    out = f[..., :3] * (1 - orange[..., None]) + tint * orange[..., None]
    return np.dstack([np.clip(out, 0, 255), f[..., 3]]).astype(np.uint8)


def main() -> None:
    # 座った絵は、面積では立った絵と大きさを比べられない。座ったネコの高さ（足の裏から耳の先）は、立って歩くときの
    # 約1.35倍になる（実物のネコの目安）。歩きの絵の高さから、座った絵の1画素の長さを決める
    walk = json.loads((SRC / "cat_5p_walk" / "meta.json").read_text(encoding="utf-8"))
    def tall(folder: str) -> float:
        files = sorted((SRC / folder).glob("*.png"))[::8]
        return float(np.mean([np.ptp(np.nonzero(cv2.imread(str(f), cv2.IMREAD_UNCHANGED)[..., 3] > 128)[0]) for f in files]))
    sit_scale = SIT_TALL * tall("cat_5p_walk") * walk["mpp_scale"] / tall("cat_5v_sit")
    for name, src in (("sit", "cat_5v_sit"), ("drop", "cat_5v_roofjump"), ("up", "cat_5p_jumpup_v"), ("stand", "cat_5p_idle")):
        dst = OUT / name
        shutil.rmtree(dst, ignore_errors=True)
        dst.mkdir(parents=True)
        meta = json.loads((SRC / src / "meta.json").read_text(encoding="utf-8"))
        if name == "sit":
            meta["mpp_scale"] = float(sit_scale)
        files = sorted((SRC / src).glob("*.png"))
        for i, f in enumerate(files, 1):
            cv2.imwrite(str(dst / f"{i:03d}.png"), relight(grey_tabby(cv2.imread(str(f), cv2.IMREAD_UNCHANGED))))
        (dst / "meta.json").write_text(json.dumps(meta), encoding="utf-8")
        # 実機用にも置く（CatStage が Resources/Visitor から読む）。Unity の .meta を残すため、フォルダは消さずに中身を入れ替える
        packed = PACKED / name
        packed.mkdir(parents=True, exist_ok=True)
        for old in packed.glob("*.png"):
            if not (dst / old.name).exists():
                old.unlink()
                Path(str(old) + ".meta").unlink(missing_ok=True)
        for f in dst.iterdir():
            shutil.copyfile(f, packed / f.name)
        print(f"{name:6s} {len(files):3d} 枚  1画素は基準の {meta['mpp_scale']:.3f} 倍")


if __name__ == "__main__":
    main()
