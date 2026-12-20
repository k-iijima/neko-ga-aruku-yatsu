"""カメラを固定して画面を横切らせた歩きの動画から、なめらかにくり返す足踏みの連番を作る。

    python tools/walk_loop.py cat_5_walk3 --as cat_5p_walk --match cat_5p_run

以前はコマごとに、体の重心を絵の真ん中へ、いちばん下の足を同じ高さへそろえていた。重心と足の下端は、脚としっぽの
振りでコマごとに 1〜2画素ずつ不規則に動くので、そろえた結果、胴のほうが毎コマ体長の 1% ほど揺れていた。
元の動画の胴は、その 1/3 しか揺れていない。実物のネコの歩きを高速度カメラで横から撮った動画でも、前へ進む速さの
むらは体長の 0.7% 以下で、腰の高さはほとんど変わらない。

ここでは、コマごとの値でなく、動画全体になめらかな線を当てはめた値でそろえる。

1. 体が画面の端に掛からないコマだけを使う。
2. ネコの映る大きさ（面積の平方根）、体の横の位置（重心）、地面の高さ（いちばん下の足）に、2〜3次の線を当てはめる。
3. 各コマを、その線の値で同じ大きさ、同じ位置、同じ地面の高さに直す。脚の振りに合わせた胴の小さな上下と前後は、
   動画にあるとおりに残る。
4. 姿勢が元に戻るまでを1周として選ぶ。生成した動画は1周ごとに少しずつ違うので、終わりの数コマを、1周前の同じ姿勢へ
   少しずつ寄せて、つなぎ目で絵が跳ばないようにする。
5. コマの間を埋めて、絵の刻みを細かくする（tools/frame_morph.py）。

meta.json の fps と ground_px_per_frame は、埋めた後のコマで数える。
"""
import json
import sys
from pathlib import Path

import cv2
import numpy as np

from frame_morph import between, morph, premultiply, unpremultiply
from video_frames import key_green

ROOT = Path(__file__).resolve().parent.parent
SEAM = 6          # つなぎ目で、1周前の姿勢へ寄せるコマ数
TIMES = 4         # 絵の刻みを何倍に細かくするか
SOURCE_FPS = 24.0


def arg(name: str, default=None):
    return sys.argv[sys.argv.index(name) + 1] if name in sys.argv else default


def paw_speed(seq: list) -> tuple:
    """
    着いている足が、1コマに何画素うしろへ動くか。足先の白い毛を、地面の近くで塊として追い、6コマ以上続けて
    ほぼ同じ高さにあった塊を「着いていた足」とする。ゲームでは、この速さで体を前へ進める（足が地面の上で止まって見える）。
    体の重心の進みから決めると、生成した動画ではネコの大きさが変わり続けるので、足の動きと合わない。
    """
    tracks, prev, next_id = {}, [], 0
    for i, f in enumerate(seq):
        a = f[..., 3] > 128
        ys = np.nonzero(a)[0]
        low, height = ys.max(), ys.max() - ys.min()
        alpha = np.maximum(f[..., 3:4], 1.0) / 255.0
        b, g, r = [f[..., k] / alpha[..., 0] for k in range(3)]
        white = a & (b > 150) & (g > 160) & (r > 170) & (np.abs(r - b) < 70)
        white[:low - int(height * 0.22)] = False
        white = cv2.morphologyEx(white.astype(np.uint8), cv2.MORPH_OPEN, np.ones((3, 3), np.uint8))
        n, _, stats, cent = cv2.connectedComponentsWithStats(white)
        now = []
        for k in range(1, n):
            if stats[k][4] <= 25:
                continue
            p = (float(cent[k][0]), float(stats[k][1] + stats[k][3]))
            near = [(abs(p[0] - q[0]), pid) for pid, q in prev if abs(p[1] - q[1]) < 2.5 and -3 < q[0] - p[0] < 22]
            pid = min(near)[1] if near else next_id
            next_id += 0 if near else 1
            now.append((pid, p))
            tracks.setdefault(pid, []).append((i, p[0]))
        prev = now
    speeds = [-float(np.polyfit([p[0] for p in tr], [p[1] for p in tr], 1)[0]) for tr in tracks.values() if len(tr) >= 6]
    # 生成した動画はネコが少しずつ大きくなるので、同じ大きさに直すと、前足は速く、後ろ足は遅く動く（差は1割ほど）。
    # 平均を取り、ずれを前足と後ろ足に半分ずつ割り振る
    return (float(np.mean(speeds)) if speeds else 0.0), speeds


def main() -> None:
    name = sys.argv[1]
    out_name = arg("--as", name)
    cap = cv2.VideoCapture(str(ROOT / "data" / "video" / f"{name}.mp4"))
    frames = []
    while True:
        ok, frame = cap.read()
        if not ok:
            break
        frames.append(key_green(frame))
    h, w = frames[0].shape[:2]

    inside, size, cx, low = [], [], [], []
    for i, f in enumerate(frames):
        ys, xs = np.nonzero(f[..., 3] > 128)
        if i < 4 or len(xs) < 500 or xs.min() <= 4 or xs.max() >= w - 5:
            if inside and i > inside[-1] + 1:
                break
            continue
        inside.append(i)
        size.append(np.sqrt(len(xs)))
        cx.append(xs.mean())
        low.append(ys.max())
    t = np.array(inside, np.float64)
    size_fit = np.polyfit(t, size, 2)
    x_fit = np.polyfit(t, cx, 3)
    low_fit = np.polyfit(t, low, 2)
    print(f"{len(frames)} コマのうち、体が全部映っている {inside[0]}〜{inside[-1]} を使う。"
          f"映る大きさは {np.polyval(size_fit, t[-1]) / np.polyval(size_fit, t[0]):.2f} 倍に変わる")

    # 体の真下の地面の点を中心に、同じ大きさ、同じ位置、同じ地面の高さに直す。コマごとの値は使わず、線の値を使う
    ref = np.polyval(size_fit, t[len(t) // 2])
    cw, ch, ground = 720, 420, 380
    steady = []
    for i in inside:
        z = ref / np.polyval(size_fit, i)
        m = np.float32([[z, 0, cw / 2 - z * np.polyval(x_fit, i)], [0, z, ground - z * np.polyval(low_fit, i)]])
        steady.append(cv2.warpAffine(premultiply(frames[i]), m, (cw, ch), flags=cv2.INTER_AREA if z < 1 else cv2.INTER_CUBIC, borderValue=0))

    # 1周を選ぶ。終わりの SEAM コマを1周前の同じ姿勢へ寄せるので、その組どうしがいちばん似ている所にする
    small = np.stack([cv2.resize(f, (cw // 4, ch // 4), interpolation=cv2.INTER_AREA) for f in steady])
    # 動画の後ろのほうが、ネコが大きく映っていて絵が細かく、大きさの変わり方もゆるやか（足のすべりが小さい）。
    # --after で、1周を探し始めるコマを指定できる
    first = max(SEAM, inside.index(int(arg("--after"))) if arg("--after") else 0)
    best = (1e9, 0, 0)
    for period in range(int(SOURCE_FPS * 0.9), int(SOURCE_FPS * 1.6)):
        for a in range(first, len(steady) - period):
            d = float(np.mean([np.abs(small[a - SEAM + j] - small[a + period - SEAM + j]).mean() for j in range(SEAM + 1)]))
            if d < best[0]:
                best = (d, a, period)
    _, a, period = best
    loop = [steady[a + j] for j in range(period)]
    v, stances = paw_speed([steady[a + j] for j in range(-SEAM, period)])
    for j in range(period - SEAM, period):
        k = (j - (period - SEAM) + 1) / (SEAM + 1)
        loop[j] = morph(steady[a + j], steady[a + j - period], k)
    print(f"1周: {inside[a]}〜{inside[a + period - 1]}（{period} コマ、{period / SOURCE_FPS:.2f} 秒）、つなぎ目の差 {best[0]:.2f}。"
          f"着いている足は1コマに {v:.2f} 画素うしろへ動く（足ごとに {' '.join(f'{s:.1f}' for s in stances)}）")

    loop = between(loop, TIMES, loop=True)
    out_frames = [unpremultiply(f) for f in loop]

    # 足がいちばん下がるコマで、足の裏が絵の下端に来るように切り出す。絵の下端が地面になる
    solid = np.max(np.stack([f[..., 3] for f in out_frames]), axis=0)
    ys, xs = np.nonzero(solid > 24)
    x0, x1, y0 = xs.min(), xs.max() + 1, ys.min()
    lows = [int(np.nonzero(f[..., 3] > 128)[0].max()) for f in out_frames]
    y1 = int(np.percentile(lows, 90)) + 1
    centre_y = float(np.mean([np.nonzero(f[..., 3] > 128)[0].mean() for f in out_frames]))
    area = float(np.mean([(f[..., 3] > 128).sum() for f in out_frames]))

    meta = {"cx": float(cw / 2 - x0), "cy": float(y1 - centre_y), "fps": SOURCE_FPS * TIMES,
            "ground_px_per_frame": v / TIMES, "mpp_scale": 1.0}
    match = arg("--match")
    if match:
        ref_dir = ROOT / "Assets" / "Generated" / "animation" / match
        ref_scale = json.loads((ref_dir / "meta.json").read_text(encoding="utf-8")).get("mpp_scale", 1.0)
        ref_area = np.mean([float((cv2.imread(str(f), cv2.IMREAD_UNCHANGED)[..., 3] > 128).sum()) for f in sorted(ref_dir.glob("*.png"))])
        meta["mpp_scale"] = float(ref_scale * np.sqrt(ref_area / area))
    scale = arg("--mpp-scale")
    if scale:
        meta["mpp_scale"] = float(scale)

    out = Path(arg("--out", str(ROOT / "Assets" / "Generated" / "animation" / out_name)))
    out.mkdir(parents=True, exist_ok=True)
    for old in out.glob("*.png"):
        old.unlink()
    for i, f in enumerate(out_frames, 1):
        cv2.imwrite(str(out / f"{out_name}_{i:03d}.png"), f[y0:y1, x0:x1])
    (out / "meta.json").write_text(json.dumps(meta), encoding="utf-8")
    stride = v * period * meta["mpp_scale"]
    print(f"{len(out_frames)} 枚、{x1 - x0}x{y1 - y0}、1画素は基準の {meta['mpp_scale']:.3f} 倍、1周で {stride:.0f} 基準画素進む -> {out}")


if __name__ == "__main__":
    main()
