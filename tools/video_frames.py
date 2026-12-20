"""緑の背景で作った走る動画（tools/video.py）から、くり返して回せる連番の絵を作る。

    python tools/video_frames.py cat_5_run                 くり返す動き（走る、落ち続ける）。1周期を自動で探す
    python tools/video_frames.py cat_5_jump --range 30,80  1回きりの動き（跳ぶ、着地、すり抜ける）。使うコマの範囲を指定する
    python tools/video_frames.py cat_5_jump --range 40,68 --as cat_5_air --center
        --as で出力の名前を変える。--center は、コマごとに体の重心をそろえる（位置を物理で動かすときに、絵の中の
        上下の動きと二重にならないようにする）。--centerx は横だけそろえる（足が地面に着いている動き用。
        縦までそろえると、しゃがんだときに足が浮く）。重心が絵のどこにあるかは meta.json に書く
        --plant は、コマごとに足の下端を同じ高さにそろえる（歩きのように、いつもどれかの足が着いている動き用）

くり返す動きでは、着いている足が1コマに何画素うしろへ動くか（ground_px_per_frame）も測って meta.json に書く。
これが「この絵を1コマ進めたら、体は地面の上をどれだけ進むべきか」で、ゲームでは進んだ距離に合わせて絵を進める。
時間で絵を進めると、足がすべる。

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
    alpha = 1.0 - np.clip((spill - 8.0) / 40.0, 0, 1)
    # 輪郭に緑の縁が残るので、不透明な範囲を1画素ぶん内側に削ってから、ふちをなめらかにする
    alpha = cv2.erode(alpha, np.ones((3, 3), np.uint8))
    alpha = cv2.GaussianBlur(alpha, (3, 3), 0)
    g = np.minimum(g, np.maximum(r, b))              # 残る緑かぶりを抑える
    out = np.dstack([b, g, r, alpha * 255.0])
    return np.clip(out, 0, 255).astype(np.uint8)


def main() -> None:
    name = sys.argv[1]
    out_name = sys.argv[sys.argv.index("--as") + 1] if "--as" in sys.argv else name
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
        write(out_name, frames[a:b])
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
    write(out_name, frames[a:b])


def ground_speed(loop: list) -> float:
    """着いている足が、1コマに何画素うしろへ動くか。足の裏のあたりの横の並びを、次のコマと重ねて測る。"""
    h, w = loop[0].shape[:2]
    profiles = []
    for f in loop:
        a = f[..., 3].astype(np.float32) / 255
        low = np.nonzero(a > 0.5)[0].max()
        profiles.append(a[max(0, low - int(h * 0.05)):low + 1].sum(0))
    shifts = []
    for i, p in enumerate(profiles):
        q = profiles[(i + 1) % len(profiles)]
        best = (-1.0, 0)
        for d in range(-80, 21):
            a, b = p[max(0, -d):w - max(0, d)], q[max(0, d):w - max(0, -d)]
            c = float((a * b).sum()) / (float(np.linalg.norm(a) * np.linalg.norm(b)) + 1e-6)
            if c > best[0]:
                best = (c, d)
        shifts.append(best[1])
    back = [-d for d in shifts if d < 0]
    return float(np.median(back)) if back else 0.0


def write(name: str, loop: list) -> None:
    h, w = loop[0].shape[:2]
    both, only_x = "--center" in sys.argv, "--centerx" in sys.argv
    centre_y = float(np.mean([np.nonzero(f[..., 3] > 128)[0].mean() for f in loop]))
    if both or only_x:
        moved = []
        for f in loop:
            ys, xs = np.nonzero(f[..., 3] > 128)
            m = np.float32([[1, 0, w / 2 - xs.mean()], [0, 1, (h / 2 - ys.mean()) if both else 0]])
            moved.append(cv2.warpAffine(f, m, (w, h), flags=cv2.INTER_LINEAR, borderValue=(0, 0, 0, 0)))
        loop = moved
        if both:
            centre_y = h / 2
    if "--plant" in sys.argv:
        lows = [int(np.nonzero(f[..., 3] > 128)[0].max()) for f in loop]
        base = max(lows)
        loop = [cv2.warpAffine(f, np.float32([[1, 0, 0], [0, 1, base - lo]]), (w, h), flags=cv2.INTER_NEAREST,
                               borderValue=(0, 0, 0, 0)) for f, lo in zip(loop, lows)]
        centre_y = float(np.mean([np.nonzero(f[..., 3] > 128)[0].mean() for f in loop]))
    speed = ground_speed(loop) if "--range" not in sys.argv else 0.0
    mask = np.max(np.stack([f[..., 3] for f in loop]), axis=0) > 24
    ys, xs = np.nonzero(mask)
    x0, x1, y0, y1 = xs.min(), xs.max() + 1, ys.min(), ys.max() + 1
    out = ROOT / "Assets" / "Generated" / "animation" / name
    out.mkdir(parents=True, exist_ok=True)
    for old in out.glob("*.png"):
        old.unlink()
    for i, f in enumerate(loop, 1):
        cv2.imwrite(str(out / f"{name}_{i:02d}.png"), f[y0:y1, x0:x1])
    # 重心の位置（切り出した絵の左下から、画素）。横をそろえていなければ、横は絵の真ん中とみなす
    import json
    cx = (w / 2 - x0) if (both or only_x) else (x1 - x0) / 2
    (out / "meta.json").write_text(json.dumps({"cx": float(cx), "cy": float(y1 - centre_y), "fps": 24,
                                               "ground_px_per_frame": speed}), encoding="utf-8")
    if speed:
        print(f"着いている足は1コマに {speed:.1f} 画素うしろへ動く")
    print(f"{len(loop)} 枚、{x1 - x0}x{y1 - y0} -> {out}")


if __name__ == "__main__":
    main()
