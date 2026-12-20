"""緑の背景で作った走る動画（tools/video.py）から、くり返して回せる連番の絵を作る。

    python tools/video_frames.py cat_5_run                 くり返す動き（走る、落ち続ける）。1周期を自動で探す
    python tools/video_frames.py cat_5_jump --range 30,80  1回きりの動き（跳ぶ、着地、すり抜ける）。使うコマの範囲を指定する

1. 緑を抜いて背景を透明にする。
2. くり返す動きなら、1周期を探す（似た姿勢に戻る2コマの間）。頭の1秒は止め絵からの動き出しなので使わない。
3. 全コマを同じ枠で切り出し、Assets/Generated/animation/<ID>/<ID>_01.png から書く。
"""
import subprocess
import sys
from pathlib import Path

import cv2
import numpy as np

ROOT = Path(__file__).resolve().parent.parent


def key_green(bgr: np.ndarray) -> np.ndarray:
    f = bgr.astype(np.float32)
    b, g, r = f[..., 0], f[..., 1], f[..., 2]
    spill = g - np.maximum(r, b)                     # 緑がどれだけ勝っているか
    alpha = 1.0 - np.clip((spill - 25.0) / 55.0, 0, 1)
    g = np.minimum(g, np.maximum(r, b) + 8.0)        # ふちに残る緑かぶりを抑える
    out = np.dstack([b, g, r, alpha * 255.0])
    return np.clip(out, 0, 255).astype(np.uint8)


def main() -> None:
    name = sys.argv[1]
    video = ROOT / "data" / "video" / f"{name}.mp4"
    cap = cv2.VideoCapture(str(video))
    fps = cap.get(cv2.CAP_PROP_FPS)
    frames = []
    while True:
        ok, frame = cap.read()
        if not ok:
            break
        frames.append(key_green(frame))
    print(f"{len(frames)} コマ、{fps:.0f} fps")

    if "--range" in sys.argv:
        a, b = (int(v) for v in sys.argv[sys.argv.index("--range") + 1].split(","))
        write(name, frames[a:b])
        return

    small = np.stack([cv2.resize(f, (160, 90), interpolation=cv2.INTER_AREA).astype(np.float32) for f in frames])
    start = int(fps)
    best = (1e9, 0, 0)
    for a in range(start, len(frames) - 6):
        for b in range(a + 6, min(len(frames), a + int(fps * 1.2))):
            d = float(np.abs(small[a] - small[b]).mean())
            # 1コマ先どうしも似ていれば、同じ向きに動いている（行きと帰りの取り違えを避ける）
            if b + 1 < len(frames):
                d += float(np.abs(small[a + 1] - small[b + 1]).mean())
            if d < best[0]:
                best = (d, a, b)
    _, a, b = best
    print(f"周期: {a} 〜 {b}（{b - a} コマ、{(b - a) / fps:.2f} 秒）、つなぎ目の差 {best[0]:.2f}")
    write(name, frames[a:b])


def write(name: str, loop: list) -> None:
    mask = np.max(np.stack([f[..., 3] for f in loop]), axis=0) > 24
    ys, xs = np.nonzero(mask)
    x0, x1, y0, y1 = xs.min(), xs.max() + 1, ys.min(), ys.max() + 1
    out = ROOT / "Assets" / "Generated" / "animation" / name
    out.mkdir(parents=True, exist_ok=True)
    for old in out.glob("*.png"):
        old.unlink()
    for i, f in enumerate(loop, 1):
        cv2.imwrite(str(out / f"{name}_{i:02d}.png"), f[y0:y1, x0:x1])
    print(f"{len(loop)} 枚、{x1 - x0}x{y1 - y0} -> {out}")


if __name__ == "__main__":
    main()
