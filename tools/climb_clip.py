"""段や塀を使う動き（跳び乗る、降りる、跳ぶ、よじ登る、届かずに落ちる）の連番を作る。

    python tools/climb_clip.py jumpup|jumpdown|jumpover|scramble|slip     # → Assets/Generated/animation/cat_5p_<名前>

元の動画は、青い床と青い段を写し込んで生成した物（tools/climb_stage.py）。段が絵の中にあるので、前足を掛ける角と、足を
着く面が動画の中にあり、足と面の関係を動画が作る。ただし、体が通った道をそのまま使うことはできない。生成した動画は、
跳ぶ間にネコを 1.2〜1.9倍に拡大する（「大きさを変えない」と指示しても変わる）。そこで、絵を置く位置は、動画の決まった点を
場面の決まった点に固定して決め、ネコの拡大は、その点を中心に打ち消す（点を通る面との接点は、そこを中心に縮めてもずれない）。

    形      踏み切る前に固定する点          着いた後に固定する点
    up      床の上の、ネコの立っていた所    段の角（上端と縦の面の交わる所）         跳び乗る、よじ登る
    down    段の上の、ネコの立っていた所    段の足元（縦の面と床の交わる所）         降りる
    flat    床の上の、ネコの立っていた所    床の上の、ネコが着いて立った所           跳ぶ、跳び越す、高い所から降りる
    slip    床の上の、ネコの立っていた所    段の角。落ちた後は、床の立っていた所     届かずに落ちる

その間（跳んでいる間）は、2つの置き方をなめらかに混ぜる。段の高さや跳ぶ距離が動画と違っても、足は面からずれない。
meta.json には、コマごとに2つの点の位置（anchor_px）と混ぜる割合（anchor_w）を書く。

点は、コマごとに絵から拾わない。足を踏み替えるたびに「いちばん下の足」が入れ替わり、絵が 15〜24cm とぶ。
カメラが止まっている動画なので、点は動画の画面の上の決まった所とし、コマごとの絵の切り出し位置から、絵の中の位置を求める。
着いている足は、動画の中で止まっているとおりに、場面でも止まる。

動画は頭の近くから使う。最初のコマは渡した止め絵（歩く姿勢）なので、歩きの絵からつながりやすい。
"""
import json
import sys
from pathlib import Path

import cv2
import numpy as np

from frame_morph import between, premultiply, unpremultiply
from climb_stage import PX_PER_M, STAGES
from video_frames import back_height

ROOT = Path(__file__).resolve().parent.parent
ANIM = ROOT / "Assets" / "Generated" / "animation"
BASE_MPP = 0.00065
FPS = 24

# 動画のコマ番号で決める区切り。
#   first, last  使う範囲
#   ground       踏み切るまで（ここまでは、踏み切る前の点に固定する）
#   flight       着くまで（ここからは、着いた後の点に固定する。間は混ぜる）
#   hang, rise   届かずに落ちる動きだけ。hang まで角に固定し、rise までに床の点へ戻す
#   pull         up の形だけ。体（当たり判定の位置）を、ぶら下がる高さから面の上へ上げる区間
#   air_to       足が着き終わる所
#   speed        (このコマまで, 早回し) の並び。生成した動画はゆっくりなので、区間ごとに速める
#   reach        通り道の目安にする、段の高さ（m）
#   touch        段に重なってよい面積（平方m）。跳び乗る動きは、前足を段の上に置いたまま後ろ足で踏み切る。重なりを
#                きびしく取ると、前足が段の上から外れるので、前脚が段の角に少し隠れるのを許す
CLIPS = {
    "jumpup": dict(video="cat_5_stepup", stage="stepup", shape="up", first=30, ground=56, flight=66, last=116, pull=(56, 67), air_to=68,
                    speed=[(46, 2.0), (74, 1.4), (116, 5.0)], reach=0.3, touch=30e-4),
    "jumpdown": dict(video="cat_5_stepdown3", stage="stepdown2", shape="down", first=4, ground=44, flight=72, last=98, air_to=78,
                     speed=[(12, 1.8), (24, 2.4), (46, 2.2), (70, 3.0), (86, 2.2), (98, 3.0)], reach=-0.26, plain=(30, 48)),
    "jumpover": dict(video="cat_5_pounce", stage="flat", shape="flat", first=42, ground=51, flight=68, last=79, air_to=70,
                    speed=[(50, 1.5), (68, 1.0), (79, 1.2)], reach=0.0),
    "scramble": dict(video="cat_5_climb", stage="wall", shape="up", first=2, ground=49, flight=60, last=134, pull=(99, 124), air_to=124,
                    speed=[(28, 3.0), (38, 2.0), (60, 1.0), (99, 1.7), (124, 1.3), (134, 1.5)], reach=1.4),
    "slip": dict(video="cat_5_slipwall", stage="wall", shape="slip", first=2, ground=53, flight=66, hang=80, rise=104, last=132, air_to=104,
                    speed=[(28, 3.0), (40, 2.0), (66, 1.0), (80, 1.2), (104, 2.0), (132, 1.6)], reach=1.4),
}
# plain（出力のコマの範囲）では、間を埋めたコマを使わず、前のコマをそのまま使う。降りるときはしっぽが速く振れて、
# 間の絵ではしっぽがちぎれる
TOUCH = 6e-4                     # 段に重なってよい面積（平方m）。足先やしっぽの先が面に触れる分
SLIP_SHORT = 0.12                # 届かずに落ちる動きで、前足が面の上端に足りない高さ（m）。CatDirector の PawShort と同じにする
FLAT_LENGTH = 0.9                # 平らな所で跳ぶ動きの、通り道の目安にする距離（m）。CatPilot.BoundLength と同じにする
HANG_U, HANG_V = 0.5, 0.72      # up の形で、前足を掛けている間の、体（足元の真ん中）の位置。始点から終点までの割合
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


def torso_size(a: np.ndarray) -> float:
    """胴の大きさ（面積の平方根、画素）。輪郭から、しっぽと脚のような細い所を削った、いちばん大きい塊。"""
    r = max(3, int(0.11 * float(a.sum()) ** 0.5))
    kernel = cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (2 * r + 1, 2 * r + 1))
    n, _, stats, _ = cv2.connectedComponentsWithStats(cv2.morphologyEx(a.astype(np.uint8), cv2.MORPH_OPEN, kernel))
    return float(stats[1:, 4].max()) ** 0.5 if n > 1 else float(a.sum()) ** 0.5


def smooth(k: float) -> float:
    k = min(1.0, max(0.0, k))
    return k * k * (3 - 2 * k)


def weights(c: dict, t: float) -> tuple:
    """動画の時刻（コマ）t での、2つの点（踏み切る前の点、着いた後の点）の割合。3つめは使わない（0）。"""
    if t <= c["ground"]:
        return 1.0, 0.0, 0.0
    if t <= c["flight"]:
        k = smooth((t - c["ground"]) / (c["flight"] - c["ground"]))
        return 1.0 - k, k, 0.0
    if c["shape"] != "slip" or t <= c["hang"]:
        return 0.0, 1.0, 0.0
    k = smooth((t - c["hang"]) / max(1e-3, c["rise"] - c["hang"]))
    return k, 1.0 - k, 0.0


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
    raw = [key_wall(f) for f in source]
    alpha = lambda i: raw[i][..., 3] > 128
    area = np.array([float(alpha(i).sum()) ** 0.5 for i in range(len(raw))])
    area = cv2.GaussianBlur(area.reshape(-1, 1).astype(np.float32), (1, 9), 0).ravel()

    # 大きさ。基準は動画の頭（渡した止め絵と同じ大きさ）。ネコは、歩いている間から少しずつ、跳ぶ間には大きく拡大される。
    # コマごとの倍率は、胴（しっぽと脚を削った塊）の面積から取る。体を伸ばしたり立ち上がったりしても、胴の大きさは
    # ほとんど変わらない。終わりの倍率だけは、立った姿勢の背中の高さの比と、輪郭の面積の比の間に合わせる（歩きの絵と
    # 大きさをそろえるため。胴から取った値との差は 5% 以内）
    torso = np.array([torso_size(alpha(i)) for i in range(len(raw))], np.float32)
    torso = cv2.GaussianBlur(torso.reshape(-1, 1), (1, 9), 0).ravel() / float(np.median(torso[:4]))
    start_back = float(np.median([back_height(raw[i]) for i in range(0, 4)]))
    end_back = float(np.median([back_height(raw[i]) for i in range(c["last"] - 4, c["last"] + 1)]))
    by_area = float(np.median(area[c["last"] - 4:c["last"] + 1]) / np.median(area[:4]))
    grown = float(np.sqrt(end_back / start_back * by_area))
    fix = grown / float(torso[c["last"]])
    print(f"拡大: 終わりは、背中の高さで {end_back / start_back:.2f} 倍、面積で {by_area:.2f} 倍、胴で {torso[c['last']]:.2f} 倍 → {grown:.2f} 倍")

    def zoom(t: float) -> float:
        k = min(1.0, max(0.0, (t - c["first"]) / (c["last"] - c["first"])))
        return float(np.interp(t, np.arange(len(torso)), torso)) * (1.0 + (fix - 1.0) * k)

    # 使うコマ。区間ごとの早回しで、動画の時刻を飛ばしながら選ぶ
    times, t = [], float(c["first"])
    while t <= c["last"]:
        times.append(t)
        t += next(s for until, s in c["speed"] if t < until or until == c["speed"][-1][0])

    # 固定する点（動画の画面の画素）。段の形は、最初の1コマを描いた寸法から分かる（動画は、その絵の何倍かの画素数）
    stage = STAGES[c["stage"]]
    k = source[0].shape[1] / stage["size"][0]
    px_per_m = PX_PER_M * k
    floor, face, top = stage["floor"] * k, stage["face"] * k, (stage["floor"] - stage["step"] * PX_PER_M) * k
    centre0 = float(np.nonzero(alpha(c["first"]))[1].mean())
    centre1 = float(np.nonzero(alpha(c["last"]))[1].mean())
    shape = c["shape"]
    # 降りる動きは、前も後も段の面を横の基準にする（前足が床に着いたとき、後ろ足はまだ段の上にある。横の基準を
    # 途中で替えると、どちらかの足がすべる）。縦だけ、段の上から床へ替える
    # 足の高さは、描いた線でなく、立っている間のいちばん下の画素から取る（動画のネコは、足先が青い面に 1〜2cm 重なって
    # 立つことがある。描いた線に合わせると、その分だけ足が面に沈む）
    feet = lambda frames_: float(np.median([np.nonzero(alpha(i))[0].max() for i in frames_]))
    before = (face, feet(range(c["first"], c["first"] + 6))) if shape == "down" else (centre0, floor)
    after = (face, feet(range(c["last"] - 8, c["last"] + 1))) if shape == "down" else (centre1, floor) if shape == "flat" else (face, top)
    middle = (c["flight"] + c.get("hang", c["last"])) * 0.5

    def points(t: float) -> np.ndarray:
        """その時刻の、踏み切る前の点、着いた後の点、予備の点（動画の画面の画素）。"""
        stand = (centre1, floor) if shape == "slip" and t >= middle else before
        return np.array([stand, after, after], np.float32)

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
    at = np.arange(len(frames)) / 2.0
    if "plain" in c:
        lo, hi = c["plain"]
        at[lo:hi + 1] = np.floor(at[lo:hi + 1])
        frames = [frames[int(t * 2)] for t in at]
    stamps = np.interp(at, np.arange(len(times)), times)

    # 枠を体の範囲まで切り詰める
    boxes = [cv2.boundingRect((f[..., 3] > 128).astype(np.uint8)) for f in frames]
    x0, y0 = min(b[0] for b in boxes) - 2, min(b[1] for b in boxes) - 2
    x1, y1 = max(b[0] + b[2] for b in boxes) + 2, max(b[1] + b[3] for b in boxes) + 2
    frames = [f[y0:y1, x0:x1] for f in frames]
    w = np.array([weights(c, t) for t in stamps])
    # 間を埋めたコマの点は、前後のコマの点の間を取る。絵の左下からの画素に直す（x は左から、y は下から）
    marks = np.array(marks)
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
        "duration": n / (FPS * 2.0), "air_accel_px": 0.0, "air_from": progress(c["ground"]), "air_to": progress(c["air_to"]),
        "anchor_px": [float(v) for row in np.hstack(anchors) for v in row],
        "anchor_w": [float(v) for row in w for v in row],
        # 前足が面の角に掛かる所。空中で角をつかんだときは、動きをここから始める（CatBody.BeginHanging）
        "catch_at": progress(c["flight"]),
    }
    b1 = w[:, 1]
    standoff = (anchors[1][0, 0] - anchors[0][0, 0]) * mpp      # 動きを始める所。段の面から、体の真ん中まで
    if shape == "down":
        # 始める所は、段の端から、最初のコマの体の真ん中まで。踏み切る前の点は、場面では「ネコの立っていた所」に当てるので、
        # その分だけ手前へずらしておく（端からちょうどこの距離で始めれば、絵は動画と同じ所に来る）
        standoff = (anchors[1][0, 0] - cx0) * mpp
        anchors[0][:, 0] = anchors[1][:, 0] - standoff / mpp
    if shape in ("up", "slip"):
        # 動画のネコは、段の手前の角にしがみついて、体が段に重なって写る。場面のネコは塀の線の上にいるので、段に重なった
        # 所は段に隠れてしまう（手前に描くと、塀の前に出て見える）。コマごとに、段に重なる面積が TOUCH 以下になるまで、
        # 絵を段から離す。段の角が原点で、段は x>0、y<0
        step_h, short = stage["step"], (SLIP_SHORT if shape == "slip" else 0.0)
        allowed = int(c.get("touch", TOUCH) / (mpp * mpp))
        need = np.zeros(n, np.float32)
        for i, f in enumerate(frames):
            ys, xs = np.nonzero(f[..., 3] > 128)
            x = w[i, 0] * ((xs - anchors[0][i, 0]) * mpp - standoff) + w[i, 1] * (xs - anchors[1][i, 0]) * mpp
            up_a, up_b = (height - 1 - ys - anchors[0][i, 1]) * mpp, (height - 1 - ys - anchors[1][i, 1]) * mpp
            deep = x[(w[i, 0] * (up_a - step_h) + w[i, 1] * (up_b - short)) < -0.005]
            deep = np.sort(deep[deep > 0])[::-1]
            need[i] = deep[allowed] if len(deep) > allowed else 0.0
        shift = cv2.GaussianBlur(cv2.dilate(need.reshape(-1, 1), np.ones((9, 1), np.uint8)), (1, 13), 0).ravel()
        for a in anchors:
            a[:, 0] += shift / mpp
        print(f"段に重ならないように、絵を最大 {shift.max() * 100:.1f}cm 離す（終わりは {shift[-1] * 100:.1f}cm）")
    meta["anchor_px"] = [float(v) for row in np.hstack(anchors) for v in row]

    # 体（当たり判定の位置。カメラもこれを追う）の通り道。横は、絵の体の真ん中が実際に通る所をそのまま使う。
    # 終点（面の角から LandIn 先、跳ぶ動きでは跳ぶ距離だけ先）は、最後のコマの体の真ん中。歩きの絵は、そこに体の真ん中を置いて続ける
    middle_x = np.array([centre(f) for f in frames])
    reach_x = FLAT_LENGTH if shape == "flat" else 0.0
    across = b1 * ((middle_x - anchors[1][:, 0]) * mpp + reach_x) + w[:, 0] * ((middle_x - anchors[0][:, 0]) * mpp - (standoff if shape != "flat" else 0.0))
    across = cv2.GaussianBlur(across.reshape(-1, 1).astype(np.float32), (1, 7), 0).ravel()
    span = float(across[-1] - across[0])
    meta["path_u"] = [float(v) for v in ((across - across[0]) / span if abs(span) > 0.02 else np.zeros(n))]
    if shape == "up":
        # 縦は、ぶら下がる高さから、pull の区間で面の上まで上げる
        up = np.array([smooth((t - c["pull"][0]) / (c["pull"][1] - c["pull"][0])) for t in stamps])
        meta.update(path_v=[float(v) for v in b1 * (HANG_V + (1 - HANG_V) * up)], dy_px=c["reach"] / mpp)
        land = (middle_x[-1] - anchors[1][-1, 0]) * mpp
        meta.update(land_px=land / mpp, standoff_px=standoff / mpp)
        print(f"始める所: 面から {standoff * 100:.1f}cm 手前。着いた後に立つ所: 面から {land * 100:.1f}cm 先")
    elif shape == "down":
        land = (middle_x[-1] - anchors[1][-1, 0]) * mpp
        meta.update(path_v=[float(v) for v in b1], dy_px=c["reach"] / mpp, land_px=land / mpp, standoff_px=standoff / mpp)
        print(f"始める所: 端から {standoff * 100:.1f}cm 手前。降りた後に立つ所: 面から {land * 100:.1f}cm 先")
    elif shape == "slip":
        meta.update(path_v=[0.0] * n, lift_px=[float(v) for v in b1 * SLIP_LIFT / mpp], dy_px=0.0, standoff_px=standoff / mpp)
        print(f"始める所: 面から {standoff * 100:.1f}cm 手前")
    else:
        # 平らな所で跳ぶ。体の高さは、いちばん下の足が床からどれだけ離れているか
        low = np.array([max(0.0, floor - np.nonzero(alpha(int(round(t))))[0].max()) / zoom(t) for t in stamps])
        low = cv2.GaussianBlur(low.reshape(-1, 1).astype(np.float32), (1, 9), 0).ravel()
        meta.update(path_v=[0.0] * n, lift_px=[float(v) for v in low], dy_px=0.0)
        print(f"跳ぶ高さ: 足の下 最大 {low.max() * mpp * 100:.0f}cm")
    meta["dx_px"] = 0.0
    (out / "meta.json").write_text(json.dumps(meta), encoding="utf-8")
    print(f"{kind}: {n} 枚、{meta['duration']:.2f} 秒、1画素は基準の {mpp_scale:.3f} 倍（{mpp * 1000:.2f}mm）、枠 {frames[0].shape[1]}x{height}")

    # 確かめ用: 動画と同じ形の段に置いた絵を並べる（shots/climb_<名前>.jpg）。1m を 260画素に
    step, pick, k = max(1, n // 27), [], mpp * 260
    W, H = 620, 560
    for i in range(0, n, step):
        f = cv2.resize(frames[i], None, fx=k, fy=k, interpolation=cv2.INTER_AREA)
        img = np.full((H, W, 3), (150, 170, 150), np.uint8)
        gy, edge = 510, 240
        if shape == "down":
            top_y = gy - int(stage["step"] / (zoom(c["flight"])) * 260)
            cv2.rectangle(img, (0, top_y), (edge, H), (120, 120, 120), -1)
            cv2.rectangle(img, (0, gy), (W, H), (120, 120, 120), -1)
            a_at, b_at = (edge - int(standoff * 260), top_y), (edge, gy)
        elif shape == "flat":
            cv2.rectangle(img, (0, gy), (W, H), (120, 120, 120), -1)
            a_at, b_at = (120, gy), (120 + int(FLAT_LENGTH * 260), gy)
        else:
            top_y = gy - int(stage["step"] * 260)
            cv2.rectangle(img, (edge, top_y), (W, H), (120, 120, 120), -1)
            cv2.rectangle(img, (0, gy), (W, H), (120, 120, 120), -1)
            a_at = (edge - int(standoff * 260), gy)
            b_at = (edge, top_y) if shape == "up" else (edge - 3, top_y + 31)
        px = w[i, 0] * (a_at[0] - anchors[0][i, 0] * k) + w[i, 1] * (b_at[0] - anchors[1][i, 0] * k)
        py = w[i, 0] * (a_at[1] + anchors[0][i, 1] * k) + w[i, 1] * (b_at[1] + anchors[1][i, 1] * k)
        left, bottom = int(round(px)), int(round(py))
        y_top = bottom - f.shape[0]
        xa, ya = max(0, left), max(0, y_top)
        xb, yb = min(W, left + f.shape[1]), min(H, bottom)
        if xb > xa and yb > ya:
            part = f[ya - y_top:yb - y_top, xa - left:xb - left]
            al = part[..., 3:4] / 255.0
            img[ya:yb, xa:xb] = (part[..., :3] * al + img[ya:yb, xa:xb] * (1 - al)).astype(np.uint8)
        cv2.putText(img, f"{i} t{stamps[i]:.0f}", (6, 20), cv2.FONT_HERSHEY_SIMPLEX, 0.55, (255, 255, 255), 2)
        pick.append(cv2.resize(img, (372, 336)))
    while len(pick) % 7:
        pick.append(np.zeros_like(pick[0]))
    (ROOT / "shots").mkdir(exist_ok=True)
    cv2.imwrite(str(ROOT / "shots" / f"climb_{kind}.jpg"), np.vstack([np.hstack(pick[r:r + 7]) for r in range(0, len(pick), 7)]), [cv2.IMWRITE_JPEG_QUALITY, 88])


if __name__ == "__main__":
    main()
