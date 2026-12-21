"""高い面に前足を掛ける動き（よじ登る、届かずに落ちる）の連番を作る。

    python tools/climb_clip.py scramble      # data/video/cat_5_scramble.mp4 → Assets/Generated/animation/cat_5p_scramble
    python tools/climb_clip.py slip          # data/video/cat_5_slip.mp4     → Assets/Generated/animation/cat_5p_slip

跳び乗る・降りるの絵（tools/video_frames.py --path）は、動画の中で体が通った道ごと使う。この2本の動画では、それができない。
動画の中の段は約27cm しかなく（使いたいのは 1.2〜1.9m）、跳ぶ間にネコが 1.2〜2倍に拡大され、登った後の床が登る前と
同じ高さに描かれている。そこで、動画は姿勢の見本としてだけ使い、絵を置く位置は、体の決まった点を場面の決まった点に
固定して決める。

    踏み切る前      後ろ足の先   →  踏み切る面の、ネコの立っていた所
    前足を掛けた間  前足の先     →  登る面の角
    登った後        後ろ足の先   →  登った面の、着地する所

その間（跳んでいる間、体を引き上げる間）は、2つの置き方をなめらかに混ぜる。面の高さが動画と違っても、足と前足は
面からずれない。meta.json には、コマごとに3つの点の位置（anchor_px）と混ぜる割合（anchor_w）を書く。

ネコの大きさは、跳ぶ前と、前足を掛けた後で、それぞれ一定とみなす（その間、前足の先は画面の同じ所に止まっていて、
カメラは動いていない）。跳んでいる間の拡大は、体の面積の増え方に沿わせる。
"""
import json
import sys
from pathlib import Path

import cv2
import numpy as np

from frame_morph import between, premultiply, unpremultiply
from video_frames import back_height, key_green

ROOT = Path(__file__).resolve().parent.parent
ANIM = ROOT / "Assets" / "Generated" / "animation"
BASE_MPP = 0.00065
FPS = 24

# 動画のコマ番号で決める区切り。ground: 踏み切るまで。flight: 前足が面に届くまで。hang: 前足を掛けている間。
# rise: 体を引き上げて（落ちる動きでは、落ちて）足が着くまで。そのあとは立っている。
# zoom: ネコが拡大される区間。speed: 区間ごとの早回し（生成した動画はゆっくりなので）
# skip: 使わないコマ。よじ登る動画は、前足を掛けたあと約1秒、後ろ足を床に着いたまま体を斜めに伸ばしている（段が低いため）。
# 高い面では、体が壁から斜めに突き出たまま止まって見えるので、体が縦になる所まで飛ばす
CLIPS = {
    "scramble": dict(video="cat_5_scramble", first=12, ground=22, flight=36, hang=80, rise=98, last=108, zoom=(20, 36),
                     speed=dict(ground=1.0, flight=1.0, hang=1.5, rise=1.3, stand=1.5), lands_on_top=True, skip=(37, 64)),
    "slip": dict(video="cat_5_slip", first=6, ground=14, flight=34, hang=52, rise=72, last=96, zoom=(12, 28),
                 speed=dict(ground=1.0, flight=1.4, hang=1.2, rise=1.6, stand=1.6), lands_on_top=False),
}
HANG_U, HANG_V = 0.5, 0.72      # 前足を掛けている間の、体（足元の真ん中）の位置。始点から終点までの割合
REACH = 1.4                      # 通り道の目安にする、登る高さ（m）
SLIP_LIFT = 0.9                  # 届かずに落ちる動きで、体がいちばん上がる高さ（m）


def smooth(k: float) -> float:
    k = min(1.0, max(0.0, k))
    return k * k * (3 - 2 * k)


def weights(c: dict, t: float) -> tuple:
    """動画の時刻（コマ）t での、3つの点（踏み切る足、前足、着地する足）の割合。"""
    if t <= c["ground"]:
        return 1.0, 0.0, 0.0
    if t <= c["flight"]:
        k = smooth((t - c["ground"]) / (c["flight"] - c["ground"]))
        return 1.0 - k, k, 0.0
    if t <= c["hang"]:
        return 0.0, 1.0, 0.0
    if t <= c["rise"]:
        k = smooth((t - c["hang"]) / (c["rise"] - c["hang"]))
        return (0.0, 1.0 - k, k) if c["lands_on_top"] else (k, 1.0 - k, 0.0)
    return (0.0, 0.0, 1.0) if c["lands_on_top"] else (1.0, 0.0, 0.0)


def rear_foot(a: np.ndarray) -> tuple:
    """後ろ足の先（いちばん下の画素のうち、体の真ん中より後ろ）。x は左から、y は下端からの画素。"""
    ys, xs = np.nonzero(a)
    low = ys > ys.max() - 8
    back = low & (xs < xs.mean())
    pick = back if back.any() else low
    return float(xs[pick].mean()), float(a.shape[0] - 1 - ys.max())


def front_paw(a: np.ndarray) -> tuple:
    """前足の先（いちばん前に出ている所）。"""
    ys, xs = np.nonzero(a)
    tip = xs > xs.max() - 6
    return float(xs.max()), float(a.shape[0] - 1 - ys[tip].mean())


def main() -> None:
    kind = sys.argv[1]
    c = CLIPS[kind]
    cap = cv2.VideoCapture(str(ROOT / "data" / "video" / f"{c['video']}.mp4"))
    raw = []
    while True:
        ok, f = cap.read()
        if not ok:
            break
        raw.append(key_green(f))
    area = np.array([float((f[..., 3] > 128).sum()) ** 0.5 for f in raw])

    # 大きさ。跳ぶ前は 1、前足を掛けた後は、終わりの立った姿勢の背中の高さから決める
    start_back = float(np.median([back_height(f) for f in raw[c["first"] - 4:c["first"] + 1]]))
    end_back = float(np.median([back_height(f) for f in raw[c["last"] - 4:c["last"] + 1]]))
    grown = end_back / start_back
    z0, z1 = c["zoom"]

    def zoom(t: float) -> float:
        if t <= z0:
            return 1.0
        if t >= z1:
            return grown
        a = np.interp(t, np.arange(len(area)), area)
        return 1.0 + (grown - 1.0) * float(np.clip((a - area[z0]) / (area[z1] - area[z0]), 0, 1))

    # 使うコマ。区間ごとの早回しで、動画の時刻を飛ばしながら選ぶ
    times, t = [], float(c["first"])
    while t <= c["last"]:
        times.append(t)
        if "skip" in c and c["skip"][0] <= t < c["skip"][1]:
            t = float(c["skip"][1])
            continue
        seg = "ground" if t < c["ground"] else "flight" if t < c["flight"] else "hang" if t < c["hang"] else "rise" if t < c["rise"] else "stand"
        t += c["speed"][seg]
    size = (900, 900)
    picked = []
    for t in times:
        f = raw[int(round(t))]
        s = 1.0 / zoom(t)
        f = cv2.resize(f, None, fx=s, fy=s, interpolation=cv2.INTER_AREA)
        ys, xs = np.nonzero(f[..., 3] > 128)
        f = f[ys.min():ys.max() + 1, max(0, xs.min() - 4):xs.max() + 5]
        canvas = np.zeros((size[1], size[0], 4), np.uint8)
        # 置き場所は仮（後で3つの点で決め直す）。コマの間を埋めるときに体が大きく動かないよう、体の重心をそろえておく
        ys, xs = np.nonzero(f[..., 3] > 128)
        ox, oy = int(size[0] / 2 - xs.mean()), int(size[1] / 2 - ys.mean())
        canvas[oy:oy + f.shape[0], ox:ox + f.shape[1]] = f
        picked.append(canvas)
    # コマの間を埋めて 2倍にする（画面は 1秒60回描く。1秒24コマのままだと、がたつく）
    frames = [unpremultiply(f) for f in between([premultiply(f) for f in picked], 2, False)]
    stamps = np.interp(np.arange(len(frames)) / 2.0, np.arange(len(times)), times)

    # 3つの点を拾い、枠を体の範囲まで切り詰める
    boxes = [cv2.boundingRect((f[..., 3] > 128).astype(np.uint8)) for f in frames]
    x0, y0 = min(b[0] for b in boxes) - 2, min(b[1] for b in boxes) - 2
    x1, y1 = max(b[0] + b[2] for b in boxes) + 2, max(b[1] + b[3] for b in boxes) + 2
    frames = [f[y0:y1, x0:x1] for f in frames]
    feet = np.array([rear_foot(f[..., 3] > 128) for f in frames])
    paws = np.array([front_paw(f[..., 3] > 128) for f in frames])
    w = np.array([weights(c, t) for t in stamps])
    cx0 = float(np.nonzero(frames[0][..., 3] > 128)[1].mean())
    cxn = float(np.nonzero(frames[-1][..., 3] > 128)[1].mean())
    # 踏み切る足は、最初のコマで体の真ん中が「立っていた所」に来るように、着地する足は、最後のコマで体の真ん中が
    # 「着地する所」に来るように、ずらして書く
    start = feet.copy()
    start[:, 0] -= feet[0, 0] - cx0
    end = feet.copy()
    end[:, 0] -= feet[-1, 0] - cxn

    ref = ANIM / "cat_5p_walk"
    ref_scale = json.loads((ref / "meta.json").read_text(encoding="utf-8"))["mpp_scale"]
    ref_back = np.median([back_height(cv2.imread(str(f), cv2.IMREAD_UNCHANGED)) for f in sorted(ref.glob("*.png"))[::4]])
    mpp_scale = float(ref_scale * ref_back / start_back)
    mpp = BASE_MPP * mpp_scale

    out = ANIM / f"cat_5p_{kind}"
    out.mkdir(parents=True, exist_ok=True)
    for old in out.glob("*.png"):
        old.unlink()
    for i, f in enumerate(frames, 1):
        cv2.imwrite(str(out / f"cat_5p_{kind}_{i:03d}.png"), f)
    n = len(frames)
    progress = lambda t: float(np.searchsorted(stamps, t)) / (n - 1)
    ys0 = np.nonzero(frames[0][..., 3] > 128)[0]
    meta = {
        "cx": cx0, "cy": float(frames[0].shape[0] - 1 - ys0.mean()), "fps": FPS * 2, "ground_px_per_frame": 0.0, "mpp_scale": mpp_scale,
        "duration": n / (FPS * 2.0), "air_accel_px": 0.0, "air_from": progress(c["ground"]), "air_to": progress(c["rise"]),
        "anchor_px": [float(v) for row in np.hstack([start, paws, end]) for v in row],
        "anchor_w": [float(v) for row in w for v in row],
    }
    if c["lands_on_top"]:
        meta.update(dx_px=0.3 / mpp, dy_px=REACH / mpp,
                    path_u=[float(v) for v in w[:, 1] * HANG_U + w[:, 2]], path_v=[float(v) for v in w[:, 1] * HANG_V + w[:, 2]])
    else:
        meta.update(dx_px=0.0, dy_px=0.0, path_u=[0.0] * n, path_v=[0.0] * n, lift_px=[float(v) for v in w[:, 1] * SLIP_LIFT / mpp])
    (out / "meta.json").write_text(json.dumps(meta), encoding="utf-8")
    print(f"{kind}: {n} 枚、{meta['duration']:.2f} 秒、拡大 {grown:.2f} 倍、1画素は基準の {mpp_scale:.3f} 倍（{mpp * 1000:.2f}mm）、枠 {frames[0].shape[1]}x{frames[0].shape[0]}")

    # 確かめ用: 高さ REACH の段に置いた絵を並べる（shots/climb_<名前>.jpg）
    step, pick = max(1, n // 20), []
    W, H = 520, 520       # 1m を 260画素に
    for i in range(0, n, step):
        k = mpp * 260
        f = cv2.resize(frames[i], None, fx=k, fy=k, interpolation=cv2.INTER_AREA)
        gx, gy, edge, top = 150, 470, 330, 470 - int(REACH * 260)
        img = np.full((H, W, 3), (150, 170, 150), np.uint8)
        cv2.rectangle(img, (edge, top), (W, H), (120, 120, 120), -1)
        cv2.rectangle(img, (0, gy), (W, H), (120, 120, 120), -1)
        wf, we, wt = w[i]
        land = (edge + int(0.3 * 260), top)
        hook = (edge + 13, top - 4) if c["lands_on_top"] else (edge - 3, top + 31)
        px = wf * (gx - start[i, 0] * k) + we * (hook[0] - paws[i, 0] * k) + wt * (land[0] - end[i, 0] * k)
        py = wf * (gy + start[i, 1] * k) + we * (hook[1] + paws[i, 1] * k) + wt * (land[1] + end[i, 1] * k)
        left, bottom = int(round(px)), int(round(py))
        y_top = bottom - f.shape[0]
        xa, ya = max(0, left), max(0, y_top)
        xb, yb = min(W, left + f.shape[1]), min(H, bottom)
        if xb > xa and yb > ya:
            part = f[ya - y_top:yb - y_top, xa - left:xb - left]
            al = part[..., 3:4] / 255.0
            img[ya:yb, xa:xb] = (part[..., :3] * al + img[ya:yb, xa:xb] * (1 - al)).astype(np.uint8)
        cv2.putText(img, f"{i} t{stamps[i]:.0f}", (6, 20), cv2.FONT_HERSHEY_SIMPLEX, 0.55, (255, 255, 255), 2)
        pick.append(cv2.resize(img, (347, 347)))
    while len(pick) % 7:
        pick.append(np.zeros_like(pick[0]))
    (ROOT / "shots").mkdir(exist_ok=True)
    cv2.imwrite(str(ROOT / "shots" / f"climb_{kind}.jpg"), np.vstack([np.hstack(pick[r:r + 7]) for r in range(0, len(pick), 7)]), [cv2.IMWRITE_JPEG_QUALITY, 88])


if __name__ == "__main__":
    main()
