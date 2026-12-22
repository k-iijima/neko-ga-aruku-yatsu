"""1回きりの動き（跳び乗る、降りる、跳び越す、着地）と歩きを、姿勢の合う所でつなぐ。

    python tools/clip_links.py Assets/Generated/animation/cat_5p          各動きの meta.json に、つなぐ歩きの位置を書く
    python tools/clip_links.py Assets/Generated/animation/cat_5p --scan cat_5t_scan   その連番の全コマについて、歩きとの近さを出す

動きを切り替えるとき、歩きを決まったコマから始めると、脚の位置が合わずに絵が跳ぶ。動きの最初と最後のコマに
いちばん近い歩きのコマを探しておき、ゲームでは、歩きがそのコマに来たときに動きを始め、動きが終わったらそのコマから
歩きを続ける。meta.json には、歩きの1周を 0〜1 とした位置を enter_phase、exit_phase として書く。
--scan は、動画のどこからどこまでを動きとして切り出すかを決めるのに使う（歩きに近いコマで始めて、近いコマで終える）。
"""
import json
import sys
from pathlib import Path

import cv2
import numpy as np

ROOT = Path(__file__).resolve().parent.parent
ONCE = ("air", "land", "jumpup", "jumpdown", "turn", "idle", "jumpover", "hiss", "meow", "scramble", "slip", "sitdown", "sit", "wash", "poke", "rise", "liedown", "lie", "lierise", "curl", "sleep", "stretch")
LOOPS = ("idle",)     # くり返す動き。どのコマで抜けても、最初のコマに近い歩きの姿勢から歩き出す
TURNS = ("turn",)      # 終わりで向きが反対になる動き。最後のコマは、左右反転してから歩きと比べる
W, H, GROUND = 560, 320, 300


def load(folder: Path) -> tuple:
    meta = json.loads((folder / "meta.json").read_text(encoding="utf-8"))
    return [cv2.imread(str(f), cv2.IMREAD_UNCHANGED) for f in sorted(folder.glob("*.png"))], meta


def pose(frame: np.ndarray, scale: float) -> np.ndarray:
    """重心を横の真ん中、いちばん下の足を地面の高さにそろえた、比べるための絵（明るさと不透明度）。"""
    if abs(scale - 1.0) > 1e-3:
        frame = cv2.resize(frame, None, fx=scale, fy=scale, interpolation=cv2.INTER_AREA if scale < 1 else cv2.INTER_LINEAR)
    a = frame[..., 3] > 128
    ys, xs = np.nonzero(a)
    m = np.float32([[1, 0, W / 2 - xs.mean()], [0, 1, GROUND - ys.max()]])
    f = cv2.warpAffine(frame, m, (W, H), flags=cv2.INTER_LINEAR, borderValue=0).astype(np.float32)
    alpha = f[..., 3] / 255.0
    gray = (f[..., 0] * 0.114 + f[..., 1] * 0.587 + f[..., 2] * 0.299) * alpha
    out = np.dstack([gray, f[..., 3]])
    out[GROUND - 110:] *= 2.0      # 脚の位置が合うことを重く見る
    return cv2.resize(out, (W // 2, H // 2), interpolation=cv2.INTER_AREA)


def nearest(target: np.ndarray, walk: np.ndarray) -> tuple:
    d = np.abs(walk - target[None]).mean(axis=(1, 2, 3))
    k = int(np.argmin(d))
    return k, float(d[k])


def main() -> None:
    prefix = sys.argv[1]
    walk_frames, walk_meta = load(ROOT / f"{prefix}_walk")
    walk = np.stack([pose(f, 1.0) for f in walk_frames])
    n = len(walk_frames)
    if "--scan" in sys.argv:
        folder = ROOT / "Assets" / "Generated" / "animation" / sys.argv[sys.argv.index("--scan") + 1]
        frames, meta = load(folder)
        scale = meta.get("mpp_scale", 1.0) / walk_meta["mpp_scale"]
        for i, f in enumerate(frames):
            k, d = nearest(pose(f, scale), walk)
            print(f"{i:3d}  歩きの {k / n:.2f}  差 {d:.2f}")
        return
    for name in ONCE:
        folder = ROOT / f"{prefix}_{name}"
        frames, meta = load(folder)
        scale = meta.get("mpp_scale", 1.0) / walk_meta["mpp_scale"]
        end = frames[-1][:, ::-1] if name in TURNS else frames[-1]
        (first, d0), (last, d1) = nearest(pose(frames[0], scale), walk), nearest(pose(np.ascontiguousarray(end), scale), walk)
        if name in LOOPS:
            last, d1 = first, d0
        meta["enter_phase"], meta["exit_phase"] = first / n, last / n
        (folder / "meta.json").write_text(json.dumps(meta), encoding="utf-8")
        print(f"{name:9s} 始め: 歩きの {first / n:.2f}（差 {d0:.2f}）  終わり: 歩きの {last / n:.2f}（差 {d1:.2f}）")


if __name__ == "__main__":
    main()
