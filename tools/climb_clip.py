"""高い面に前足を掛ける動き（よじ登る、届かずに落ちる）の連番を作る。

    python tools/climb_clip.py scramble      # data/video/cat_5_climb.mp4 → Assets/Generated/animation/cat_5p_scramble
    python tools/climb_clip.py slip          # data/video/cat_5_slip.mp4  → Assets/Generated/animation/cat_5p_slip

跳び乗る・降りるの絵（tools/video_frames.py --path）は、動画の中で体が通った道ごと使う。この動きでは、それができない。
生成した動画は、跳ぶ間にネコを 1.2〜1.8倍に拡大する（面の高さを、ネコが登れる高さに合わせてしまう）。そこで、動画は
姿勢の見本として使い、絵を置く位置は、動画の決まった点を場面の決まった点に固定して決める。

    踏み切る前      床の上の、ネコの立っていた所  →  踏み切る面の、ネコの立っていた所
    前足を掛けた後  面の角                        →  登る面の角
    （落ちる動きでは、着地の後も「立っていた所」）

その間（跳んでいる間、落ちている間）は、2つの置き方をなめらかに混ぜる。面の高さが動画と違っても、足は床から、
前足と後ろ足は面からずれない。meta.json には、コマごとに点の位置（anchor_px）と混ぜる割合（anchor_w）を書く。

点は、コマごとに絵から拾わない。足を踏み替えるたびに「いちばん下の足」が入れ替わり、絵が 15〜24cm とぶ。
カメラが止まっている動画なので、点は動画の画面の上の決まった所とし、コマごとの絵の切り出し位置から、絵の中の位置を求める。
着いている足は、動画の中で止まっているとおりに、場面でも止まる。

よじ登る動画（cat_5_climb）は、青い床と青い塀を写し込んで作った（tools/climb_stage.py）。塀が絵の中にあるので、
ぶら下がる間に腹が面に付き、後ろ足が面を押す。面の角は画面の決まった所にあり、ネコの拡大は角を中心に打ち消す
（角を通る2つの面との接点は、角を中心に縮めてもずれない）。
届かずに落ちる動画（cat_5_slip）は、塀のない緑の背景で作った物で、面の角の代わりに、前足の先が止まった所を使う。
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
# rise: 落ちて足が着くまで（落ちる動きだけ）。zoom: ネコが拡大される区間。
# speed: (このコマまで, 早回し) の並び。生成した動画はゆっくりなので、区間ごとに速める。
# よじ登る動画は頭から使う。最初のコマは渡した止め絵（歩く姿勢）なので、歩きの絵からつながりやすい。そこから面を
# 見上げるまでは、早回しにする
CLIPS = {
    "scramble": dict(video="cat_5_climb", wall=True, first=2, ground=49, flight=60, hang=134, rise=134, last=134, zoom=(40, 60),
                     speed=[(28, 3.0), (38, 2.0), (60, 1.0), (99, 1.7), (124, 1.3), (134, 1.5)]),
    "slip": dict(video="cat_5_slip", wall=False, first=6, ground=14, flight=34, hang=52, rise=72, last=96, zoom=(12, 28),
                 speed=[(14, 1.0), (34, 1.4), (52, 1.2), (96, 1.6)]),
}
HANG_U, HANG_V = 0.5, 0.72      # 前足を掛けている間の、体（足元の真ん中）の位置。始点から終点までの割合
REACH = 1.4                      # 通り道の目安にする、登る高さ（m）
SLIP_LIFT = 0.9                  # 届かずに落ちる動きで、体がいちばん上がる高さ（m）


def key_wall(bgr: np.ndarray) -> np.ndarray:
    """緑の背景と、青い床と塀を抜く。塀に落ちた影（暗い青）も、青が勝っているので抜ける。"""
    f = bgr.astype(np.float32)
    b, g, r = f[..., 0], f[..., 1], f[..., 2]
    spill = np.maximum(g - np.maximum(r, b), b - np.maximum(r, g))
    alpha = 1.0 - np.clip((spill - 8.0) / 40.0, 0, 1)
    alpha = cv2.erode(alpha, np.ones((3, 3), np.uint8))
    alpha = cv2.GaussianBlur(alpha, (3, 3), 0)
    # 輪郭に残る緑かぶり、青かぶりを抑える
    g2 = np.minimum(g, np.maximum(r, b))
    b2 = np.minimum(b, np.maximum(r, g2))
    return np.clip(np.dstack([b2, g2, r, alpha * 255.0]), 0, 255).astype(np.uint8)


def wall_lines(bgr: np.ndarray) -> tuple:
    """青い塀の手前の面（x）、上端（y）、床の上端（y）。画面の画素。ネコが掛からない所で測る。"""
    f = bgr.astype(np.int32)
    blue = (f[..., 0] - np.maximum(f[..., 1], f[..., 2])) > 40
    h, w = blue.shape
    top = int(np.nonzero(blue[:, w - 80:w - 20].mean(axis=1) > 0.5)[0].min())
    floor = int(np.nonzero(blue[:, 5:40].mean(axis=1) > 0.5)[0].min())
    face = int(np.nonzero(blue[(top + floor) // 2 - 20:(top + floor) // 2 + 20].mean(axis=0) > 0.5)[0].min())
    return float(face), float(top), float(floor)


def smooth(k: float) -> float:
    k = min(1.0, max(0.0, k))
    return k * k * (3 - 2 * k)


def weights(c: dict, t: float) -> tuple:
    """動画の時刻（コマ）t での、2つの点（立っていた所、面の角）の割合。3つめは使わない（0）。"""
    if t <= c["ground"]:
        return 1.0, 0.0, 0.0
    if t <= c["flight"]:
        k = smooth((t - c["ground"]) / (c["flight"] - c["ground"]))
        return 1.0 - k, k, 0.0
    if t <= c["hang"]:
        return 0.0, 1.0, 0.0
    k = smooth((t - c["hang"]) / max(1e-3, c["rise"] - c["hang"]))
    return k, 1.0 - k, 0.0


def tip(a: np.ndarray) -> tuple:
    """いちばん前に出ている所（前足の先）。画面の画素。"""
    ys, xs = np.nonzero(a)
    return float(xs.max()), float(ys[xs > xs.max() - 6].mean())


def main() -> None:
    kind = sys.argv[1]
    c = CLIPS[kind]
    cap = cv2.VideoCapture(str(ROOT / "data" / "video" / f"{c['video']}.mp4"))
    source = []
    while True:
        ok, f = cap.read()
        if not ok:
            break
        source.append(f)
    raw = [(key_wall if c["wall"] else key_green)(f) for f in source]
    alpha = lambda i: raw[i][..., 3] > 128
    area = np.array([float(alpha(i).sum()) ** 0.5 for i in range(len(raw))])
    area = cv2.GaussianBlur(area.reshape(-1, 1).astype(np.float32), (1, 9), 0).ravel()

    # 大きさ。基準は動画の頭（渡した止め絵と同じ大きさ）。立っている間のゆっくりした拡大は面積で追い、跳ぶ間は時間で
    # なめらかにつなぎ、前足を掛けた後は一定とみなす。終わりの倍率は、立った姿勢の背中の高さの比と、面積の比の間を取る
    # （生成した動画は、始めと終わりで体つきが少し違う）
    base = range(0, 4)
    start_back = float(np.median([back_height(raw[i]) for i in base]))
    end_back = float(np.median([back_height(raw[i]) for i in range(c["last"] - 4, c["last"] + 1)]))
    by_area = float(np.median(area[c["last"] - 4:c["last"] + 1]) / np.median(area[:4]))
    grown = float(np.sqrt(end_back / start_back * by_area))
    z0, z1 = c["zoom"]
    print(f"拡大: 背中の高さで {end_back / start_back:.2f} 倍、面積で {by_area:.2f} 倍 → {grown:.2f} 倍")

    def zoom(t: float) -> float:
        early = float(np.interp(min(t, z0), np.arange(len(area)), area) / np.median(area[:4]))
        if t <= z0:
            return early
        return early + (grown - early) * smooth((t - z0) / (z1 - z0))

    # 使うコマ。区間ごとの早回しで、動画の時刻を飛ばしながら選ぶ
    times, t = [], float(c["first"])
    while t <= c["last"]:
        times.append(t)
        t += next(s for until, s in c["speed"] if t < until or until == c["speed"][-1][0])

    # 固定する点（動画の画面の画素）
    centre0 = float(np.nonzero(alpha(c["first"]))[1].mean())
    centre1 = float(np.nonzero(alpha(c["last"]))[1].mean())
    if c["wall"]:
        face, top, floor0 = wall_lines(source[0])
        corner, floor1 = np.array([face, top]), top
        print(f"塀: 手前の面 x={face:.0f}、上端 y={top:.0f}、床 y={floor0:.0f}（高さ {floor0 - top:.0f} 画素）")
    else:
        floor0 = float(np.median([np.nonzero(alpha(i))[0].max() for i in range(c["first"], c["ground"])]))
        floor1 = float(np.median([np.nonzero(alpha(i))[0].max() for i in range(c["last"] - 6, c["last"] + 1)]))
        corner = np.median([tip(alpha(i)) for i in range(c["flight"], c["hang"] + 1)], axis=0)
    middle = (c["flight"] + c["hang"]) * 0.5

    def points(t: float) -> np.ndarray:
        """その時刻の、立っていた所、面の角（または前足の先）、予備の点（動画の画面の画素）。"""
        stand = (centre0, floor0) if c["wall"] or t < middle else (centre1, floor1)
        return np.array([stand, corner, corner], np.float32)

    size = (1400, 1400)
    picked, marks = [], []
    for t in times:
        f = raw[int(round(t))]
        s = 1.0 / zoom(t)
        f = cv2.resize(f, None, fx=s, fy=s, interpolation=cv2.INTER_AREA)
        ys, xs = np.nonzero(f[..., 3] > 128)
        crop = np.array([max(0, xs.min() - 4), ys.min()], np.float32)
        f = f[ys.min():ys.max() + 1, max(0, xs.min() - 4):xs.max() + 5]
        canvas = np.zeros((size[1], size[0], 4), np.uint8)
        # 置き場所は仮（後で点から決め直す）。コマの間を埋めるときに体が大きく動かないよう、体の重心をそろえておく
        ys, xs = np.nonzero(f[..., 3] > 128)
        ox, oy = int(size[0] / 2 - xs.mean()), int(size[1] / 2 - ys.mean())
        canvas[oy:oy + f.shape[0], ox:ox + f.shape[1]] = f
        picked.append(canvas)
        marks.append(points(t) * s - crop + (ox, oy))
    # コマの間を埋めて 2倍にする（画面は 1秒60回描く。1秒24コマのままだと、がたつく）
    frames = [unpremultiply(f) for f in between([premultiply(f) for f in picked], 2, False)]
    stamps = np.interp(np.arange(len(frames)) / 2.0, np.arange(len(times)), times)

    # 枠を体の範囲まで切り詰める
    boxes = [cv2.boundingRect((f[..., 3] > 128).astype(np.uint8)) for f in frames]
    x0, y0 = min(b[0] for b in boxes) - 2, min(b[1] for b in boxes) - 2
    x1, y1 = max(b[0] + b[2] for b in boxes) + 2, max(b[1] + b[3] for b in boxes) + 2
    frames = [f[y0:y1, x0:x1] for f in frames]
    w = np.array([weights(c, t) for t in stamps])
    # 間を埋めたコマの点は、前後のコマの点の間を取る。絵の左下からの画素に直す（x は左から、y は下から）
    marks = np.array(marks)
    at = np.arange(len(frames)) / 2.0
    marks = np.stack([[np.interp(at, np.arange(len(times)), marks[:, k, j]) for j in range(2)] for k in range(3)])   # 点, 軸, コマ
    height = frames[0].shape[0]
    anchors = [np.stack([marks[k, 0] - x0, height - 1 - (marks[k, 1] - y0)], axis=1) for k in range(3)]
    centre = lambda f: float(np.nonzero(f[..., 3] > 128)[1].mean())
    cx0 = centre(frames[0])

    # 始めの立った姿勢の背中の高さを、歩きの絵と同じ実寸にする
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
    progress = lambda t: float(np.searchsorted(stamps, t, side="right")) / (n - 1)
    ys0 = np.nonzero(frames[0][..., 3] > 128)[0]
    meta = {
        "cx": cx0, "cy": float(height - 1 - ys0.mean()), "fps": FPS * 2, "ground_px_per_frame": 0.0, "mpp_scale": mpp_scale,
        "duration": n / (FPS * 2.0), "air_accel_px": 0.0, "air_from": progress(c["ground"]), "air_to": progress(c["rise"]),
        "anchor_px": [float(v) for row in np.hstack(anchors) for v in row],
        "anchor_w": [float(v) for row in w for v in row],
        # いちばん前に出ている所（絵の左からの画素）。踏み切る前に、鼻先が面の中へ入らないようにするのに使う
        "front_px": [float(np.nonzero((f[..., 3] > 128).any(axis=0))[0].max()) for f in frames],
    }
    if c["wall"]:
        # 動画のネコは、塀の手前の角にしがみつく（前脚と後ろ足が、塀の面に重なって写る）。重なるコマは、場面でも
        # 塀の面より手前に描く。重なりは、面の角から先で、上端より下にある画素で測る
        over = np.zeros(n)
        for i, f in enumerate(frames):
            ys, xs = np.nonzero(f[..., 3] > 128)
            x = (xs - anchors[1][i, 0]) * mpp
            y = (height - 1 - ys - anchors[1][i, 1]) * mpp
            over[i] = float(((x > 0.005) & (y < -0.005)).sum()) * mpp * mpp * w[i, 1]
        near = (over > 2e-4).astype(np.float32).reshape(-1, 1)             # 2cm² より多く重なる
        near = cv2.GaussianBlur(cv2.dilate(near, np.ones((13, 1), np.uint8)), (1, 13), 0).ravel()
        meta["near"] = [float(v) for v in near]
        print(f"塀の面に重なるコマ: {int((over > 2e-4).sum())} 枚（最大 {over.max() * 1e4:.0f} 平方cm）、最後に重なるのは {int(np.nonzero(over > 2e-4)[0].max())} コマ目")
        # 登った後に立つ所は、面の角から、最後のコマの体の真ん中まで。歩きの絵は、ここに体の真ん中を置いて続ける
        land = (centre(frames[-1]) - anchors[1][-1, 0]) * mpp
        meta.update(dx_px=0.3 / mpp, dy_px=REACH / mpp, land_px=land / mpp, air_to=progress(c["speed"][-2][0]),
                    path_u=[float(v) for v in w[:, 1] * HANG_U], path_v=[float(v) for v in w[:, 1] * HANG_V])
        # 体の通り道は、ぶら下がる高さから、最後の区間で面の上まで上げる
        up = np.array([smooth((t - c["speed"][1][0]) / (c["speed"][2][0] - c["speed"][1][0])) for t in stamps])
        meta["path_u"] = [float(v) for v in w[:, 1] * (HANG_U + (1 - HANG_U) * up)]
        meta["path_v"] = [float(v) for v in w[:, 1] * (HANG_V + (1 - HANG_V) * up)]
        print(f"登った後に立つ所: 角から {land * 100:.1f}cm")
    else:
        meta.update(dx_px=0.0, dy_px=0.0, path_u=[0.0] * n, path_v=[0.0] * n, lift_px=[float(v) for v in w[:, 1] * SLIP_LIFT / mpp])
    (out / "meta.json").write_text(json.dumps(meta), encoding="utf-8")
    print(f"{kind}: {n} 枚、{meta['duration']:.2f} 秒、1画素は基準の {mpp_scale:.3f} 倍（{mpp * 1000:.2f}mm）、枠 {frames[0].shape[1]}x{height}")

    # 確かめ用: 高さ REACH の段に置いた絵を並べる（shots/climb_<名前>.jpg）。1m を 260画素に
    step, pick, k = max(1, n // 27), [], mpp * 260
    W, H = 520, 560
    for i in range(0, n, step):
        f = cv2.resize(frames[i], None, fx=k, fy=k, interpolation=cv2.INTER_AREA)
        gx, gy, edge, top = 170, 510, 240, 510 - int(REACH * 260)
        img = np.full((H, W, 3), (150, 170, 150), np.uint8)
        cv2.rectangle(img, (edge, top), (W, H), (120, 120, 120), -1)
        cv2.rectangle(img, (0, gy), (W, H), (120, 120, 120), -1)
        hook = (edge, top) if c["wall"] else (edge - 3, top + 31)
        px = w[i, 0] * (gx - anchors[0][i, 0] * k) + w[i, 1] * (hook[0] - anchors[1][i, 0] * k)
        py = w[i, 0] * (gy + anchors[0][i, 1] * k) + w[i, 1] * (hook[1] + anchors[1][i, 1] * k)
        left, bottom = int(round(px)), int(round(py))
        y_top = bottom - f.shape[0]
        xa, ya = max(0, left), max(0, y_top)
        xb, yb = min(W, left + f.shape[1]), min(H, bottom)
        if xb > xa and yb > ya:
            part = f[ya - y_top:yb - y_top, xa - left:xb - left]
            al = part[..., 3:4] / 255.0
            img[ya:yb, xa:xb] = (part[..., :3] * al + img[ya:yb, xa:xb] * (1 - al)).astype(np.uint8)
        cv2.putText(img, f"{i} t{stamps[i]:.0f}", (6, 20), cv2.FONT_HERSHEY_SIMPLEX, 0.55, (255, 255, 255), 2)
        pick.append(cv2.resize(img, (347, 374)))
    while len(pick) % 7:
        pick.append(np.zeros_like(pick[0]))
    (ROOT / "shots").mkdir(exist_ok=True)
    cv2.imwrite(str(ROOT / "shots" / f"climb_{kind}.jpg"), np.vstack([np.hstack(pick[r:r + 7]) for r in range(0, len(pick), 7)]), [cv2.IMWRITE_JPEG_QUALITY, 88])


if __name__ == "__main__":
    main()
