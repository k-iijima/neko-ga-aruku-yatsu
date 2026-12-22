"""寝そべる仕草（座った姿から寝そべる、寝そべってしっぽを揺らす、寝そべった姿から立つ）と、寝る仕草（丸まって寝る、
寝ている、起きて伸びをして立つ）の連番を作る。

    python tools/lie_clip.py        # → Assets/Generated/animation/cat_5p_{liedown,lie,lierise,curl,sleep,stretch}

元の動画は4本（tools/video_catalog.json）。初めの3本は、青い塀の上に寝そべった同じ1コマ（tools/lie_stage.py lying）から始まる。

    cat_5_lietail  寝そべったまま、塀の手前の面に垂らしたしっぽを揺らし（約4.5秒）、そのあと起き上がって座る
    cat_5_lierise  寝そべった姿から、四つ足で立つ
    cat_5_curl     寝そべった姿から、しっぽを塀の上へ引き上げて体に巻き、横向きに丸まって寝る（約4秒）。そのあと寝ている
    cat_5_wake     丸まって寝た姿（cat_5_curl の最後のコマ。tools/lie_stage.py asleep）から、目を開け、あくびをしながら
                   前足を伸ばして腰を上げ、立つ

    lie      cat_5_lietail の、寝そべっている間。ゲームでは、端まで行ったら逆向きに戻してくり返す
    liedown  cat_5_lietail の、起き上がって座る所を逆に回した物（座った姿 → 寝そべった姿）。終わりは lie の最後のコマに
             つながるので、ゲームでは lie を最後のコマから逆向きに始める
    lierise  cat_5_lierise の、動き始めから四つ足で立つまで
    curl     cat_5_curl の、丸まり終わるまで。最初のコマは lie の最初のコマと同じ姿
    sleep    cat_5_curl の、寝ている間（1コマおき）。ゲームでは、端まで行ったら逆向きに戻してくり返す
    stretch  cat_5_wake の、目を開けてから立つまで。ネコの大きさと足の高さが途中で変わるので、コマごとに直す（upright）

座った姿から寝そべる動画（cat_5_lie）は、途中でカットが入ってネコが約1.57倍に拡大したので、動きには使っていない
（最後のコマを、上の2本の最初の1コマにした）。上の2本は、塀の上端（青い面の上のへり）が1画素も動かず、ネコの大きさも
ほとんど変わらない。cat_5_lietail は、コマごとの位置合わせも拡大の打ち消しもせず、動画の画素をそのまま使う。
cat_5_lierise は、立つ間にネコが約6% 大きくなるので、立った背中の高さが歩きの絵と同じになるように縮める。

立ち終わった位置は、座る前に立っていた所より約8cm 前になる（寝そべるときに前足を前へ出し、その前足の上へ体を起こすため）。
ゲームでは、体の位置は仕草の間 動かさない。ずれは、寝そべる間と立つ間に半分ずつ、絵を少しずつ後ろへずらして消す
（立つ間だけでずらすと、着いている後ろ足が 8cm すべって見えた）。

大きさと位置は、座った姿を「座っている」絵（cat_5p_sit、tools/sit_clip.py）の最初のコマに合わせて決める: 胴の大きさの比で
1画素の長さを、輪郭の重なりで横の位置を合わせる。塀の上端が、前足の着く線になる。垂れたしっぽは、その線より下に写る
（meta の floor_px）。ゲームでは、しっぽが線より下に出ているコマ（front_from から front_count 枚）を、塀の手前に描く。
"""
import json
from pathlib import Path

import cv2
import numpy as np

from climb_clip import key_wall, smooth, torso_size
from frame_morph import premultiply, unpremultiply
from sit_clip import front_paw
from video_frames import back_height
import clip_links

ROOT = Path(__file__).resolve().parent.parent
ANIM = ROOT / "Assets" / "Generated" / "animation"
BASE_MPP = 0.00065
FPS = 24
LIE_TO = 108              # cat_5_lietail で、寝そべっている間の最後のコマ（このあと起き上がる）
SIT_FROM, SIT_TO = 156, 166   # 起き上がって座り終わった範囲。「座っている」絵の最初のコマにいちばん近いコマを、ここから選ぶ
STILL = 8                 # liedown の頭に付ける、座ったまま動かないコマの数。「座っている」絵と重ねて入れ替える間に使う
RISE_FROM = 6             # cat_5_lierise の動き始め（寝そべったまま動かない頭の所は使わない）。頭が上がり始める前から使う
RISE_TO = (40, 80)        # 立つ動きの終わりは、歩きの姿勢にいちばん近いコマをこの範囲から選ぶ
GROW = (14, 36)           # cat_5_lierise で、ネコが大きくなっていく範囲（コマ。頭の大きさを測って決めた）
HANG = 30                 # 塀の上端より、これ（画素）以上 下まで写っているコマは、しっぽが垂れているとみなす
ASLEEP = 96               # cat_5_curl で、丸まり終わって寝入ったコマ（輪郭の変化が、呼吸だけになる所）
SLEEP_STEP = 2            # 寝ている絵は、1コマおきに使う（呼吸はゆっくりなので、毎秒12コマで足りる。絵の枚数を半分にする）
WAKE_FROM = 8             # cat_5_wake の動き始め（目を開ける前の、寝たまま動かない所は使わない）
WAKE_UP = 54              # 腰を上げて、後ろ足で立ったコマ（ここから、足の着いている所を測る）
WAKE_SPLIT = 650          # これより左の下端を後ろ足、右の下端を前足とみなす（画素、左から）
WAKE_STEP = (90, 114)     # 伸びを終えて、前足、後ろ足の順に踏み出す範囲（コマ）
WAKE_GROW = (40, 114)     # 前足を伸ばし始めてから、立つまで。頭で測った大きさと、背中の高さで決めた大きさの違いを、この間に寄せる
WAKE_TO = (118, 150)      # 立ち終わりは、歩きの姿勢にいちばん近いコマをこの範囲から選ぶ
WAKE_SINK = 3             # 足の下端を、塀の上端よりこれだけ下に置く（画素。ほかの絵と同じく、足先の数画素が線の下に出る）
WAKE_HANG = 8             # 起きる絵の、腰を上げる前で、塀の上端よりこれ（画素）以上 下まで写っているコマは、巻いたしっぽが塀の手前に掛かっている
# 頭の大きさ（最後のコマの頭を 1 として）。コマ番号と値。寝ている間は 0.71、前足を伸ばす間に大きくなる
WAKE_HEAD = ((0, 0.71), (14, 0.71), (36, 0.83), (42, 0.91), (90, 0.92), (100, 0.94), (114, 1.0), (191, 1.0))


def load(name: str) -> tuple:
    """動画のコマ（緑と青を抜いた物）と、塀の上端の高さ（画素、上から）。"""
    cap = cv2.VideoCapture(str(ROOT / "data" / "video" / f"{name}.mp4"))
    frames, tops = [], []
    while True:
        ok, f = cap.read()
        if not ok:
            break
        col = f[:, 10].astype(int)
        tops.append(int(np.argmax(col[:, 0] - np.maximum(col[:, 1], col[:, 2]) > 40)))
        frames.append(key_wall(f))
    assert min(tops) == max(tops), f"{name}: 塀の上端が動いている（{min(tops)}〜{max(tops)}）"
    return frames, tops[0]


def move_x(frame: np.ndarray, dx: int) -> np.ndarray:
    """絵を dx 画素だけ右へずらす（負なら左）。画素の単位でずらすので、絵はぼけない。"""
    out = np.zeros_like(frame)
    w = frame.shape[1]
    if dx >= 0:
        out[:, dx:] = frame[:, :w - dx]
    else:
        out[:, :w + dx] = frame[:, -dx:]
    return out


def upright(wake: list, top: int, z_end: float) -> list:
    """cat_5_wake のコマを、ネコの大きさと足の高さが変わらないように直す。

    この動画は、塀の上端は動かないが、ネコが起きてから立つまでに約1.4倍へ少しずつ大きくなる（頭の大きさを、最後のコマの
    頭と型合わせして測った。WAKE_HEAD）。立つ所では、前足、後ろ足の順に、塀の手前の青い面へ踏み出して、足が塀の上端より
    130画素 下に着く。コマごとに、後ろ足と前足の着いている所を結ぶ線が塀の上端に重なるように、回して、縮めて、置き直す。
    z_end は、立ち終わった姿を何分の1に縮めるか（頭の大きさから決めた値と違えるときは、伸びから立つまでの間に少しずつ寄せる）。
    """
    alpha = [f[..., 3] > 128 for f in wake]
    n = len(wake)

    def lowest(a: np.ndarray, x0: int, x1: int) -> tuple:
        ys = np.nonzero(a[:, x0:x1].any(axis=1))[0]
        if len(ys) == 0:
            return float(x0), 0.0
        return x0 + float(np.nonzero(a[ys.max(), x0:x1])[0].mean()), float(ys.max() - top)

    hind = np.array([lowest(alpha[i], 0, WAKE_SPLIT) for i in range(n)])
    fore = np.array([lowest(alpha[i], WAKE_SPLIT, alpha[i].shape[1]) for i in range(n)])
    # 腰を上げる前は、体が塀の上に載っている（垂れたしっぽの先を、足と取り違えない）。足の着く所は、腰を上げた所の値を使う
    blend = np.array([smooth((i - (WAKE_UP - 12)) / 12.0) for i in range(n)])
    hind[:WAKE_UP], fore[:WAKE_UP] = hind[WAKE_UP], fore[WAKE_UP]
    box = lambda v: np.convolve(np.pad(v, 2, mode="edge"), np.ones(5) / 5.0, mode="valid")
    hx, hy, fx, fy = box(hind[:, 0]), box(hind[:, 1]) * blend, box(fore[:, 0]), box(fore[:, 1]) * blend
    head = np.interp(np.arange(n), [k[0] for k in WAKE_HEAD], [k[1] for k in WAKE_HEAD])
    out = []
    for i in range(n):
        z = head[i] / head[0] * (1.0 + (z_end * head[0] - 1.0) * smooth((i - WAKE_GROW[0]) / float(WAKE_GROW[1] - WAKE_GROW[0])))
        angle = float(np.degrees(np.arctan2(fy[i] - hy[i], fx[i] - hx[i])))
        m = cv2.getRotationMatrix2D((float(hx[i]), float(top + hy[i])), angle, 1.0 / z)
        m[0, 2] += (hx[WAKE_UP] + (hx[i] - hx[WAKE_UP]) / z) - hx[i]
        m[1, 2] += top + WAKE_SINK * blend[i] - (top + hy[i])
        h, w = wake[i].shape[:2]
        out.append(unpremultiply(cv2.warpAffine(premultiply(wake[i]), m, (w, h), flags=cv2.INTER_AREA if z > 1.15 else cv2.INTER_LINEAR)))
    return out


def main() -> None:
    tail, top = load("cat_5_lietail")
    rise, top_rise = load("cat_5_lierise")
    assert top == top_rise
    whole = ()      # 全部のコマを塀の手前に描く動き
    alpha = lambda f: f[..., 3] > 128

    # 大きさと位置を、「座っている」絵の最初のコマに合わせる
    sit_frames, sit_meta = clip_links.load(ANIM / "cat_5p_sit")
    seat = sit_frames[0]
    seat_mpp = BASE_MPP * sit_meta["mpp_scale"]
    seat_line = seat.shape[0] - 1 - sit_meta["floor_px"]           # 前足の着く線（画素、上から）
    seat_torso = torso_size(alpha(seat))
    seat_paw = front_paw(alpha(seat)[:int(seat_line) + 4])[0]
    # 座り終わったコマの中で、輪郭がいちばん近い物を選ぶ。大きさは胴でそろえ、横の位置は、輪郭がいちばん重なる所にする
    # （前足の先でそろえると、前足の置き方の違いで、頭と胴が約4cm ずれた）。しっぽは置き方が違うので、胴の左端より左は比べない
    best = None
    seat_a = alpha(seat)
    seat_body = seat_a.copy()
    seat_body[:, :int(np.nonzero(cv2.erode(seat_a.astype(np.uint8), np.ones((25, 25), np.uint8)).any(axis=0))[0][0])] = False
    for i in range(SIT_FROM, SIT_TO + 1):
        a = alpha(tail[i])
        k = torso_size(a) / seat_torso                             # このコマの画素 ÷ 座っている絵の画素
        paw = front_paw(a[:top + 4])[0]
        for shift in range(-60, 61, 2):
            m = np.float32([[1 / k, 0, seat_paw - (paw + shift) / k], [0, 1 / k, seat_line - top / k]])
            moved = cv2.warpAffine(a.astype(np.uint8), m, (seat.shape[1], seat.shape[0])) > 0
            moved[:, ~seat_body.any(axis=0)] = False
            iou = (moved & seat_body).sum() / float((moved | seat_body).sum())
            if best is None or iou > best[0]:
                best = (iou, i, k, paw + shift, shift)
    iou, sit_at, k, paw, shift = best
    mpp = seat_mpp / k
    mpp_scale = mpp / BASE_MPP
    centre_x = paw - (seat_paw - sit_meta["cx"]) * seat_mpp / mpp   # 体の真ん中（立った姿勢のとき）の、動画の中の位置
    print(f"前足の先でそろえた所から {shift * mpp * 100:+.1f}cm ずらすと、輪郭がいちばん重なる")
    ears = lambda a: float(np.nonzero(a.any(axis=1))[0][0])
    seat_height = (seat_line - ears(alpha(seat))) * seat_mpp
    print(f"座った姿: コマ {sit_at}（重なり {iou:.2f}）。1画素は基準の {mpp_scale:.3f} 倍（{mpp * 1000:.2f}mm）。"
          f"座高 {(top - ears(alpha(tail[sit_at]))) * mpp * 100:.1f}cm（座っている絵は {seat_height * 100:.1f}cm）")

    # 立つ動きの終わりは、歩きの姿勢にいちばん近いコマ。塀の上端より下（足先の数画素）は、比べる前に切る
    walk_frames, walk_meta = clip_links.load(ANIM / "cat_5p_walk")
    walk = np.stack([clip_links.pose(f, 1.0) for f in walk_frames])
    scale = mpp_scale / walk_meta["mpp_scale"]
    d = [clip_links.nearest(clip_links.pose(np.ascontiguousarray(rise[i][:top + 5]), scale), walk)[1] for i in range(*RISE_TO)]
    last = RISE_TO[0] + int(np.argmin(d))
    walk_back = float(np.median([back_height(f) for f in walk_frames[::4]])) * BASE_MPP * walk_meta["mpp_scale"]
    grown = back_height(rise[last][:top + 5]) * mpp / walk_back
    # 大きくなった分を、後ろ足（塀の上端の、体の後ろ寄り）を中心に縮める。そのうえで、立った前足が座った前足の所へ来るまでずらす
    ys, xs = np.nonzero(alpha(rise[last])[top - 6:top + 5])
    pivot = float(xs[xs < xs.mean()].mean())
    stand_x = pivot + (front_paw(alpha(rise[last])[:top + 5])[0] - pivot) / grown
    slide = stand_x - paw
    half = int(round(slide / 2))
    print(f"立つ: コマ {RISE_FROM}〜{last}。立った背中の高さは歩きの絵の {grown:.3f} 倍（{walk_back * 100:.1f}cm に縮める）。"
          f"立った前足は、座った前足より {slide * mpp * 100:+.1f}cm 前（寝そべる間と立つ間に、半分ずつ後ろへずらす）")

    def settle(i: int) -> np.ndarray:
        z = 1.0 + (grown - 1.0) * smooth((i - GROW[0]) / float(GROW[1] - GROW[0]))
        dx = -half - (slide - half) * smooth((i - RISE_FROM) / float(last - RISE_FROM))
        m = np.float32([[1 / z, 0, pivot - pivot / z + dx], [0, 1 / z, top - top / z]])
        h, w = rise[i].shape[:2]
        return unpremultiply(cv2.warpAffine(premultiply(rise[i]), m, (w, h), flags=cv2.INTER_LINEAR))

    def back(frame: np.ndarray, px: int) -> np.ndarray:
        """絵を px 画素だけ左（後ろ）へずらす。画素の単位でずらすので、絵はぼけない。"""
        return move_x(frame, -px)

    down = tail[sit_at:LIE_TO - 1:-1]
    clips = {
        "liedown": [tail[sit_at]] * STILL + [back(f, int(round(half * smooth(j / float(len(down) - 1))))) for j, f in enumerate(down)],
        "lie": [back(f, half) for f in tail[:LIE_TO + 1]],
        "lierise": [settle(i) for i in range(RISE_FROM, last + 1)],
    }
    rate = {}
    if (ROOT / "data" / "video" / "cat_5_curl.mp4").exists():
        curl, top_curl = load("cat_5_curl")
        assert top == top_curl
        clips["curl"] = [back(f, half) for f in curl[:ASLEEP + 1]]
        clips["sleep"] = [back(f, half) for f in curl[ASLEEP::SLEEP_STEP]]
        rate["sleep"] = FPS / float(SLEEP_STEP)
        whole = ("curl", "sleep")

        # 起きて、伸びをして、立つ。この動画のネコは、立つと、歩きの絵より脚が長く頭が小さい。頭の大きさで縮めると、背中が
        # 歩きの絵より約3cm 高くなり、背中の高さで縮めると、頭が約1割 小さくなる（どちらも、歩きに替わる時に目に付いた）。
        # 間（掛け合わせた値の平方根）を取る。立ち終わりは、歩きの姿勢にいちばん近いコマ
        wake, top_wake = load("cat_5_wake")
        assert top == top_wake
        z_head = 1.0 / WAKE_HEAD[0][1]
        z_back = z_head * back_height(upright(wake, top, z_head)[WAKE_TO[1]][:top + 5]) * mpp / walk_back
        z_end = (z_head * z_back) ** 0.5
        stood = upright(wake, top, z_end)
        d = [clip_links.nearest(clip_links.pose(np.ascontiguousarray(stood[i][:top + 5]), scale), walk) for i in range(*WAKE_TO)]
        woke = WAKE_TO[0] + int(np.argmin([x[1] for x in d]))
        # 立ち終わった絵を、その姿勢にいちばん近い歩きの絵と、輪郭がいちばん重なる所へずらす（体の真ん中が、歩きの絵と合う）。
        # ずれは、寝ている間の分（half）から、踏み出す間に少しずつ変える
        near = walk_frames[int(d[woke - WAKE_TO[0]][0])]
        fit = BASE_MPP * walk_meta["mpp_scale"] / mpp
        near = cv2.resize(near, None, fx=fit, fy=fit, interpolation=cv2.INTER_AREA)[..., 3] > 128
        target = np.zeros(alpha(stood[woke]).shape, bool)
        ox, oy = int(round(centre_x - walk_meta["cx"] * fit)), top + 3 - near.shape[0]
        target[oy:oy + near.shape[0], ox:ox + near.shape[1]] = near
        fits = {}
        for dx in range(-200, 201, 2):
            moved = move_x(alpha(stood[woke]), dx)
            fits[dx] = (moved & target).sum() / float((moved | target).sum())
        end_dx = max(fits, key=fits.get)
        print(f"起きる: コマ {WAKE_FROM}〜{woke}。立った姿を {z_end:.3f} 分の1に縮める（頭の大きさからは {z_head:.3f}、背中の高さからは {z_back:.3f}）。"
              f"立ち終わりは、歩きの絵と重なる所まで {end_dx * mpp * 100:+.1f}cm ずらす（重なり {fits[end_dx]:.2f}。寝ている間は {-half * mpp * 100:+.1f}cm）")
        clips["stretch"] = [move_x(stood[i], int(round(-half + (end_dx + half) * smooth((i - WAKE_STEP[0]) / float(WAKE_STEP[1] - WAKE_STEP[0])))))
                            for i in range(WAKE_FROM, woke + 1)]
    for name, frames in clips.items():
        boxes = [cv2.boundingRect(alpha(f).astype(np.uint8)) for f in frames]
        h, w = frames[0].shape[:2]
        x0, y0 = max(0, min(b[0] for b in boxes) - 2), max(0, min(b[1] for b in boxes) - 2)
        x1, y1 = min(w, max(b[0] + b[2] for b in boxes) + 2), min(h, max(b[1] + b[3] for b in boxes) + 2)
        # 起きる絵の頭は、寝ている絵（全部 手前に描く）から続く。巻いたしっぽが上がるまでを、手前に描く
        hang = [name in whole or b[1] + b[3] - top >= HANG or (name == "stretch" and j < WAKE_UP - WAKE_FROM and b[1] + b[3] - top >= WAKE_HANG)
                for j, b in enumerate(boxes)]
        first = hang.index(True) if True in hang else 0
        count = (len(hang) - hang[::-1].index(True) - first) if True in hang else 0
        out = ANIM / f"cat_5p_{name}"
        out.mkdir(parents=True, exist_ok=True)
        for old in out.glob("*.png"):
            old.unlink()
        for i, f in enumerate(frames, 1):
            cv2.imwrite(str(out / f"cat_5p_{name}_{i:03d}.png"), f[y0:y1, x0:x1])
        floor_px = float(y1 - 1 - top)
        fps = rate.get(name, FPS)
        meta = {"cx": centre_x - x0, "cy": floor_px + sit_meta["cy"] * seat_mpp / mpp, "fps": fps, "ground_px_per_frame": 0.0, "mpp_scale": mpp_scale,
                "duration": len(frames) / float(fps), "floor_px": floor_px, "front_from": first, "front_count": count}
        (out / "meta.json").write_text(json.dumps(meta), encoding="utf-8")
        print(f"{name}: {len(frames)} 枚、{meta['duration']:.2f} 秒、枠 {x1 - x0}x{y1 - y0}、塀の上端は下端から {floor_px:.0f} 画素（{floor_px * mpp * 100:.1f}cm）、"
              f"手前に描くコマ {first}〜{first + count - 1}")

    # 確かめ用: 3つの動きを並べる（shots/lie_clips.jpg）。灰色の線が塀の上端、白い線が体の真ん中
    x0, x1 = int(centre_x) - 330, int(centre_x) + 290
    y0, y1 = top - 330, top + 190
    pick = []
    for name, frames in clips.items():
        for i in np.linspace(0, len(frames) - 1, 8).astype(int):
            img = np.full((y1 - y0, x1 - x0, 3), (150, 170, 150), np.uint8)
            f = frames[i][y0:y1, x0:x1]
            al = f[..., 3:4] / 255.0
            img = (f[..., :3] * al + img * (1 - al)).astype(np.uint8)
            cv2.line(img, (0, top - y0), (x1 - x0, top - y0), (90, 90, 90), 1)
            cv2.line(img, (int(centre_x) - x0, top - y0 - 12), (int(centre_x) - x0, top - y0 + 12), (255, 255, 255), 1)
            cv2.putText(img, f"{name} {i}", (6, 22), cv2.FONT_HERSHEY_SIMPLEX, 0.6, (255, 255, 255), 2)
            pick.append(cv2.resize(img, None, fx=0.5, fy=0.5, interpolation=cv2.INTER_AREA))
    (ROOT / "shots").mkdir(exist_ok=True)
    cv2.imwrite(str(ROOT / "shots" / "lie_clips.jpg"), np.vstack([np.hstack(pick[r:r + 8]) for r in range(0, len(pick), 8)]),
                [cv2.IMWRITE_JPEG_QUALITY, 88])


if __name__ == "__main__":
    main()
