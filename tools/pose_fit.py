"""止まっている間の動きの姿勢を、歩きの「足をそろえた姿勢」に合わせる。

    python tools/pose_fit.py cat_5p_idle cat_5p_walk

歩きと、止まっている間の動きは、別々に生成した動画から作る。同じ「立った姿勢」でも、頭の高さや脚の位置が 1〜3cm 違い、
切り替えるときに絵がぶれて見える。ここでは、止まっている動きの最初のコマから、歩きの切り替え先のコマへの画素ごとの
ずれ（オプティカルフロー）を求め、同じずれを全部のコマに掛ける。体がほとんど動かない動きなので、最初のコマで
求めたずれを、ほかのコマにも使える。しっぽ、耳、呼吸の動きは残る。

脚の並びが歩きと大きく違う動き（鳴く、威嚇）には使えない。試すと、脚が溶けた。

tools/clip_links.py（切り替え先を決める）の後、tools/pack_cat.py の前に流す。元の絵は <動き>_src に残し、
流し直すときはそこから作る。
"""
import json
import shutil
import sys
from pathlib import Path

import cv2
import numpy as np

from frame_morph import _flow, premultiply, unpremultiply

ROOT = Path(__file__).resolve().parent.parent
ANIM = ROOT / "Assets" / "Generated" / "animation"
PAD = 32
SOFT = 9.0       # ずれをならす幅（画素）。細かく合わせすぎると、毛の模様がちぎれる


def target_on(canvas_shape, meta: dict, walk_dir: Path, phase: float) -> np.ndarray:
    """歩きの、その位置のコマを、動きの絵の大きさと位置に合わせて置く。足元（絵の下端）と体の中心（cx）をそろえる。"""
    wmeta = json.loads((walk_dir / "meta.json").read_text(encoding="utf-8"))
    files = sorted(walk_dir.glob("*.png"))
    frame = cv2.imread(str(files[int(round(phase * len(files))) % len(files)]), cv2.IMREAD_UNCHANGED)
    s = wmeta["mpp_scale"] / meta["mpp_scale"]
    frame = cv2.resize(frame, None, fx=s, fy=s, interpolation=cv2.INTER_AREA if s < 1 else cv2.INTER_CUBIC)
    h, w = canvas_shape[:2]
    out = np.zeros((h, w, 4), np.uint8)
    x = int(round(meta["cx"] - wmeta["cx"] * s))
    y = h - frame.shape[0]
    x0, y0 = max(0, x), max(0, y)
    x1, y1 = min(w, x + frame.shape[1]), min(h, y + frame.shape[0])
    out[y0:y1, x0:x1] = frame[y0 - y:y1 - y, x0 - x:x1 - x]
    return out


def shift_to(src: np.ndarray, target: np.ndarray) -> np.ndarray:
    """target の各画素が、src のどこに当たるか（画素のずれ）。ならしてある。"""
    flow = _flow(premultiply(target), premultiply(src))
    return cv2.GaussianBlur(flow, (0, 0), SOFT)


def warp(frame: np.ndarray, flow: np.ndarray, amount: float) -> np.ndarray:
    h, w = frame.shape[:2]
    xs, ys = np.meshgrid(np.arange(w, dtype=np.float32), np.arange(h, dtype=np.float32))
    out = cv2.remap(premultiply(frame), xs + flow[..., 0] * amount, ys + flow[..., 1] * amount, cv2.INTER_LINEAR, borderValue=0)
    return unpremultiply(out)


def main() -> None:
    name, walk = sys.argv[1], sys.argv[2]
    folder, source = ANIM / name, ANIM / (name + "_src")
    if not source.exists():
        source.mkdir()
        for f in list(folder.glob("*.png")) + [folder / "meta.json"]:
            shutil.copyfile(f, source / f.name)
    files = sorted(source.glob("*.png"))
    # 合わせると体が少し伸びる。絵の端で切れないように、左右と上に余白を足す（下端は足元なので動かさない）
    frames = [cv2.copyMakeBorder(cv2.imread(str(f), cv2.IMREAD_UNCHANGED), PAD, 0, PAD, PAD, cv2.BORDER_CONSTANT, value=(0, 0, 0, 0)) for f in files]
    meta = json.loads((source / "meta.json").read_text(encoding="utf-8"))
    meta["cx"] += PAD
    # 切り替え先は、tools/clip_links.py が今の絵で決めた物を使う
    now = json.loads((folder / "meta.json").read_text(encoding="utf-8"))
    meta["enter_phase"], meta["exit_phase"] = now["enter_phase"], now["exit_phase"]
    shift = shift_to(frames[0], target_on(frames[0].shape, meta, ANIM / walk, meta["enter_phase"]))
    body = frames[0][..., 3] > 128
    size = np.linalg.norm(shift, axis=2)[body]
    print(f"{name}: 最初のコマのずれ 平均 {size.mean():.1f} 画素、最大 {size.max():.1f} 画素")
    for f, frame in zip(files, frames):
        cv2.imwrite(str(folder / f.name), warp(frame, shift, 1.0))
    (folder / "meta.json").write_text(json.dumps(meta), encoding="utf-8")


if __name__ == "__main__":
    main()
