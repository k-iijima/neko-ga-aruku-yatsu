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
    lierise  cat_5_lierise の、動き始めから四つ足で立つまで。終わりは tools/wake_walk.py で歩きの絵へつなぐ
    curl     cat_5_curl の、丸まり終わるまで。最初のコマは lie の最初のコマと同じ姿
    sleep    cat_5_curl の、寝ている間（1コマおき）。ゲームでは、端まで行ったら逆向きに戻してくり返す
    stretch  cat_5_wake の、目を開けてから立つまで。ネコの大きさと足の高さが途中で変わるので、コマごとに直す（upright）。
             奥の脚は tools/wake_legs.py で塀に着け、終わりは tools/wake_walk.py で歩きの絵へつなぐ

座った姿から寝そべる動画（cat_5_lie）は、途中でカットが入ってネコが約1.57倍に拡大したので、動きには使っていない
（最後のコマを、上の2本の最初の1コマにした）。上の2本は、塀の上端（青い面の上のへり）が1画素も動かず、ネコの大きさも
ほとんど変わらない。cat_5_lietail は、コマごとの位置合わせも拡大の打ち消しもせず、動画の画素をそのまま使う。
cat_5_lierise は、立つ間にネコが約6% 大きくなるので、立った背中の高さが歩きの絵と同じになるように縮める。

立ち終わった位置は、座る前に立っていた所より約8cm 前になる（寝そべるときに前足を前へ出し、その前足の上へ体を起こすため）。
ゲームでは、体の位置は仕草の間 動かさない。ずれは、寝そべる間と立つ間に半分ずつ、絵を少しずつ後ろへずらして消す
（立つ間だけでずらすと、着いている後ろ足が 8cm すべって見えた）。

この4本のネコは、胴に対する頭の大きさが、歩きや座った絵と違う（寝そべった姿は 0.85倍、寝た姿は約1.08倍、起きて立った姿は
約0.75倍）。頭は、そのまわりだけを拡大して歩きの絵にそろえる（track で頭を追い、swell で拡大する）。寝た姿は、体ごと縮めて
頭をそろえる（shrink）。橙の毛の明るさ・赤み・黄みも、歩きの絵にそろえる（tone）。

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
from pose_fit import shift_to, warp
from sit_clip import front_paw
from video_frames import back_height
import clip_links
import wake_legs
import wake_walk

ROOT = Path(__file__).resolve().parent.parent
ANIM = ROOT / "Assets" / "Generated" / "animation"
BASE_MPP = 0.00065
FPS = 24
RISE_GATES = (0, 45, 90)  # lie で、しっぽを垂らして前を向いているコマ。ゲームでは、押されたらここまで動かしてから立つ絵に替える
GATE_REACH = 6            # その前後の何コマで、姿勢を立つ絵の最初のコマへ寄せるか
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
WAKE_STEP = (93, 114)     # 伸びを終えて、前足、後ろ足の順に踏み出す範囲（コマ）。この間に、体が大きくなる
# 伸びを終えるまでの体の大きさ。コマ番号と、何分の1に縮めるか。頭の大きさが、どのコマでも歩きの絵と同じになるように決めた
WAKE_BODY = ((0, 1.08), (36, 1.08), (60, 1.16), (93, 1.16))
WAKE_PIVOT = 590          # 縮めるときに動かさない点（後ろ足の着いている所。画素、左から）
STAND_WIDE = 1.07         # 立った姿を、縦に対して横へ広げる割合。このネコは、歩きの絵より胴が短く脚が長い
LAST = 129                # cat_5_wake は、このコマまで使う（立ち終わって動かなくなる）
WAKE_SINK = 3             # 足の下端を、塀の上端よりこれだけ下に置く（画素。ほかの絵と同じく、足先の数画素が線の下に出る）
WAKE_HANG = 8             # 起きる絵の、腰を上げる前で、塀の上端よりこれ（画素）以上 下まで写っているコマは、巻いたしっぽが塀の手前に掛かっている
# この4本の動画のネコは、胴に対する頭の大きさが、歩きや座った絵と違う（歩きの絵の横顔を型にして測った）。胴の大きさで
# 合わせた後、頭のまわりだけを拡大して、歩きの絵の頭にそろえる（swell）。そろえないと、座る → 寝そべるで頭が縮み、
# 起きて立つ → 歩くで頭が 1.3倍に膨らんで見える
LIE_HEAD = 0.85           # 寝そべった姿（3本の最初の1コマ）の頭。歩きの絵の頭を 1 として
HEAD0 = (800, 312)        # その1コマの、頭の真ん中（画素）
HEAD_RADIUS = 48          # 頭を覆う半径（画素）。ここまでは一様に拡大する
ASLEEP_HEAD = (815, 372)  # 丸まって寝た姿の、頭の真ん中。顔がこちらを向く間に、追った位置が顔の左へずれるので、ここへ寄せる
CURL_TURN = (24, 72)      # cat_5_curl で、顔がこちらを向いて下がる範囲（コマ）。この間に頭が大きくなるので、拡大をやめていく
WAKE_RADIUS = 62          # cat_5_wake の頭を覆う半径（寝た姿の頭は、寝そべった姿の約1.27倍に写っている）
# cat_5_wake の頭の大きさ（寝そべった姿の頭を 1 として）。コマ番号と値。立った姿の横顔を型にして測った
WAKE_HEAD = ((0, 1.27), (90, 1.27), (102, 1.30), (114, 1.38), (191, 1.38))
SWELL_REACH = 2.6         # 頭の半径の何倍の所で、拡大を 0 に戻すか（首と肩の中で、なだらかに元の大きさへつなぐ）
FUR = (58.0, 14.8, 33.8)  # 橙の毛の色（Lab の明るさ、赤み、黄み）。歩きの絵の平均。4本とも赤みが約2割 足りず、黄緑がかって見えた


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


def track(frames: list, start: tuple, half: int = 40, reach: int = 28) -> np.ndarray:
    """頭の真ん中を、コマからコマへ型合わせで追う。start は最初のコマでの頭の真ん中（画素）。"""
    gray = lambda f: np.where(f[..., 3] > 128, cv2.cvtColor(f[..., :3], cv2.COLOR_BGR2GRAY), 160).astype(np.uint8)
    x, y = int(start[0]), int(start[1])
    pts, before = [(x, y)], gray(frames[0])
    for f in frames[1:]:
        now = gray(f)
        x0, y0 = max(0, x - half - reach), max(0, y - half - reach)
        found = cv2.matchTemplate(now[y0:y + half + reach, x0:x + half + reach], before[y - half:y + half, x - half:x + half], cv2.TM_CCOEFF_NORMED)
        at = cv2.minMaxLoc(found)[3]
        x, y = x0 + at[0] + half, y0 + at[1] + half
        pts.append((x, y))
        before = now
    return np.array(pts, np.float32)


def swell(frame: np.ndarray, centre: tuple, radius: float, gain: float) -> np.ndarray:
    """頭のまわりだけを gain 倍に拡大する。centre から radius までは一様に拡大し、その外は SWELL_REACH 倍の所までで元へ戻す。"""
    if gain <= 1.005:
        return frame
    far = radius * SWELL_REACH
    # 元の距離 → 拡大後の距離（単調に増える）。これを逆に引いて、出力の各画素が元のどこから来るかを決める
    src = np.linspace(0.0, far, 256)
    out = src * (1.0 + (gain - 1.0) * np.array([smooth((far - s) / (far - radius)) for s in src]))
    h, w = frame.shape[:2]
    x0, y0 = int(max(0, centre[0] - far)), int(max(0, centre[1] - far))
    x1, y1 = int(min(w, centre[0] + far + 1)), int(min(h, centre[1] + far + 1))
    gx, gy = np.meshgrid(np.arange(x0, x1, dtype=np.float32), np.arange(y0, y1, dtype=np.float32))
    dx, dy = gx - centre[0], gy - centre[1]
    r = np.sqrt(dx * dx + dy * dy)
    k = np.where(r < far, np.interp(r, out, src) / np.maximum(r, 1e-3), 1.0).astype(np.float32)
    patch = cv2.remap(premultiply(frame), centre[0] + dx * k, centre[1] + dy * k, cv2.INTER_LINEAR)
    result = frame.copy()
    result[y0:y1, x0:x1] = unpremultiply(patch)
    return result


def tone(frames: list) -> list:
    """橙の毛の明るさ、赤み、黄み（Lab）を、コマごとに歩きの絵の値（FUR）へそろえる。白い毛は色味が小さいので、ほとんど変わらない。"""
    labs = [cv2.cvtColor(f[..., :3].astype(np.float32) / 255.0, cv2.COLOR_BGR2LAB) for f in frames]
    fur = []
    for lab, f in zip(labs, frames):
        inside = lab[f[..., 3] > 240]
        fur.append(inside[np.hypot(inside[:, 1], inside[:, 2]) > 22.0].mean(axis=0))
    fur = np.pad(np.array(fur), ((4, 4), (0, 0)), mode="edge")
    fur = np.stack([np.convolve(fur[:, c], np.ones(9) / 9.0, mode="valid") for c in range(3)], axis=1)
    out = []
    for lab, f, own in zip(labs, frames, fur):
        g = f.copy()
        bgr = cv2.cvtColor((lab * np.clip(np.float32(FUR) / own, 0.85, 1.3)).astype(np.float32), cv2.COLOR_LAB2BGR)
        g[..., :3] = np.clip(bgr * 255.0 + 0.5, 0, 255).astype(np.uint8)
        out.append(g)
    return out


def shrink(frame: np.ndarray, top: int, z: float) -> np.ndarray:
    """塀の上端の上の決まった点（WAKE_PIVOT）を中心に、z 分の1に縮める。体は塀に着いたまま小さくなる。"""
    if abs(z - 1.0) < 1e-3:
        return frame
    m = np.float32([[1 / z, 0, WAKE_PIVOT * (1 - 1 / z)], [0, 1 / z, top * (1 - 1 / z)]])
    return unpremultiply(cv2.warpAffine(premultiply(frame), m, frame.shape[1::-1], flags=cv2.INTER_LINEAR))


def upright(wake: list, top: int, stand_area: float, heads: np.ndarray) -> list:
    """cat_5_wake のコマを、ネコの大きさと足の高さが変わらないように直す。

    この動画のネコは、伸びを終えて立つ所で、前足、後ろ足の順に、塀の手前の青い面へ踏み出す。足は塀の上端より 130画素 下に
    着き、体は約1.4倍に大きくなる。コマごとに次のように直す。
    - 大きさ: 伸びを終えるまでは、頭の大きさから決めた割合（WAKE_BODY）で縮める。立つ間は、体の面積が、伸びた姿から歩きの絵の
      面積（stand_area、画素）へなめらかに移るように縮める。背中の高さだけで合わせると、このネコは脚が長く胴が短いので、
      立つ間に体が約25% 縮んで見えた。
    - 足の高さ: 後ろ足から前足までの間で、列ごとに絵を持ち上げて、どちらの足も塀の上端に着ける。絵を回してそろえると、
      腰がいったん沈んで、縮んだように見えた。
    - 頭: まわりだけを拡大して、歩きの絵の大きさに保つ。
    heads は、コマごとの頭の真ん中。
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
    box = lambda v, r=2: np.convolve(np.pad(v, r, mode="edge"), np.ones(2 * r + 1) / (2 * r + 1), mode="valid")
    hx, hy, fx, fy = box(hind[:, 0]), box(hind[:, 1]) * blend, box(fore[:, 0]), box(fore[:, 1]) * blend
    head = np.interp(np.arange(n), [k[0] for k in WAKE_HEAD], [k[1] for k in WAKE_HEAD])
    area = box(np.array([float(a.sum()) for a in alpha]), 3)
    body = np.interp(np.arange(n), [k[0] for k in WAKE_BODY], [k[1] for k in WAKE_BODY])
    begin = WAKE_STEP[0]
    out = []
    for i in range(n):
        z, wide = float(body[i]), 1.0
        if i > begin:
            t = smooth((i - begin) / float(WAKE_STEP[1] - begin))
            z = float((area[i] / (area[begin] / body[begin] ** 2 * (1 - t) + stand_area * t)) ** 0.5)
            wide = 1.0 + (STAND_WIDE - 1.0) * t
        zx, zy = z / wide ** 0.5, z * wide ** 0.5
        h, w = wake[i].shape[:2]
        grown = premultiply(swell(wake[i], heads[min(i, len(heads) - 1)], WAKE_RADIUS, z / (LIE_HEAD * head[i])))
        x0, x1 = hx[i] + 25.0, max(fx[i], hx[i] + 85.0)      # 後ろ足のつま先までは、同じ高さで持ち上げる
        xs, ys = np.meshgrid(np.arange(w, dtype=np.float32), np.arange(h, dtype=np.float32))
        sx = hx[i] + (xs - (WAKE_PIVOT + (hx[i] - WAKE_PIVOT) / zx)) * zx
        lift = hy[i] + (fy[i] - hy[i]) * np.clip((sx - x0) / (x1 - x0), 0.0, 1.0)
        sy = top + lift + (ys - top - WAKE_SINK * blend[i]) * zy
        # 縮めるときにちらつかないように、先に少しぼかす
        if z > 1.15:
            grown = cv2.GaussianBlur(grown, (0, 0), 0.35 * z)
        out.append(unpremultiply(cv2.remap(grown, sx.astype(np.float32), sy.astype(np.float32), cv2.INTER_LINEAR)))
    return out


def at_gates(lie: list, first: np.ndarray) -> list:
    """RISE_GATES のコマが、立つ絵の最初のコマ（first）とぴったり重なるように、前後のコマを少しずつ変形する。

    しっぽと頭が約1cm ずれていて、そのまま替えると二重に見える。0 コマ目は元から重なっている（丸まる絵ともつながるので触らない）。
    """
    out = list(lie)
    for gate in RISE_GATES[1:]:
        shift = shift_to(lie[gate], first)
        for i in range(gate - GATE_REACH, gate + GATE_REACH + 1):
            out[i] = warp(lie[i], shift, smooth(1.0 - abs(i - gate) / float(GATE_REACH + 1)))
    return out


def main() -> None:
    tail, top = load("cat_5_lietail")
    rise, top_rise = load("cat_5_lierise")
    assert top == top_rise
    whole = ()      # 全部のコマを塀の手前に描く動き
    tail = [swell(f, at, HEAD_RADIUS, 1.0 / LIE_HEAD) for f, at in zip(tail[:SIT_TO + 1], track(tail[:SIT_TO + 1], HEAD0))]
    rise_heads = track(rise[:RISE_TO[1]], HEAD0)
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
        big = swell(rise[i], rise_heads[i], HEAD_RADIUS, z / LIE_HEAD)
        return unpremultiply(cv2.warpAffine(premultiply(big), m, (w, h), flags=cv2.INTER_LINEAR))

    def back(frame: np.ndarray, px: int) -> np.ndarray:
        """絵を px 画素だけ左（後ろ）へずらす。画素の単位でずらすので、絵はぼけない。"""
        return move_x(frame, -px)

    down = tail[sit_at:LIE_TO - 1:-1]
    clips = {
        "liedown": [tail[sit_at]] * STILL + [back(f, int(round(half * smooth(j / float(len(down) - 1))))) for j, f in enumerate(down)],
        "lie": [back(f, half) for f in tail[:LIE_TO + 1]],
    }
    # 腰が上がる間に、後ろ足を踏み直し、形と模様を歩きの絵へ移す
    fit = BASE_MPP * walk_meta["mpp_scale"] / mpp
    link = wake_walk.RISE
    assert last - RISE_FROM == link.end and abs(centre_x - link.centre) < 0.5, "立つ絵か歩きの絵が変わった。wake_walk.RISE の表を拾い直す"
    walk_on = lambda centre: wake_walk.on_canvas(walk_frames[wake_walk.WALK], walk_meta["cx"], fit, top, rise[0].shape, centre)
    clips["lierise"] = wake_walk.join(tone([settle(i) for i in range(RISE_FROM, last + 1)]), walk_on(link.centre), link)
    rate = {}
    if (ROOT / "data" / "video" / "cat_5_curl.mp4").exists():
        curl, top_curl = load("cat_5_curl")
        assert top == top_curl
        # 丸まる間に、頭が約1.27倍に大きくなる（体は変わらない）。頭の拡大を、顔がこちらを向く間にやめていく
        turn = [smooth((i - CURL_TURN[0]) / float(CURL_TURN[1] - CURL_TURN[0])) for i in range(len(curl))]
        curl_heads = track(curl[:CURL_TURN[1] + 1], HEAD0)
        curl = [swell(f, at + (np.float32(ASLEEP_HEAD) - curl_heads[-1]) * t, HEAD_RADIUS + (WAKE_RADIUS - HEAD_RADIUS) * t,
                      1.0 + (1.0 / LIE_HEAD - 1.0) * (1.0 - t)) for f, at, t in zip(curl, curl_heads, turn)] + curl[CURL_TURN[1] + 1:]
        curl = [shrink(f, top, 1.0 + (WAKE_BODY[0][1] - 1.0) * t) for f, t in zip(curl, turn)]
        clips["curl"] = [back(f, half) for f in curl[:ASLEEP + 1]]
        clips["sleep"] = [back(f, half) for f in curl[ASLEEP::SLEEP_STEP]]
        rate["sleep"] = FPS / float(SLEEP_STEP)
        whole = ("curl", "sleep")

        # 起きて、伸びをして、立つ。立ち上がる間に、奥の脚を塀に着け、形と模様を歩きの絵へ移す
        wake, top_wake = load("cat_5_wake")
        assert top == top_wake
        wake_heads = track(wake[:LAST + 1], ASLEEP_HEAD, half=52, reach=34)
        walk_area = float(np.median([alpha(f).sum() for f in walk_frames[::4]])) * (BASE_MPP * walk_meta["mpp_scale"] / mpp) ** 2
        stood = tone(upright(wake[:LAST + 1], top, walk_area, wake_heads))
        link = wake_walk.WAKE
        stood = wake_walk.join(wake_legs.plant(stood), walk_on(link.centre), link)
        # 歩きの絵の体の真ん中が、ゲームでの体の位置に来るようにずらす。寝ている間の分（half）から、踏み出す間に少しずつ変える
        end_dx = int(round(centre_x - link.centre))
        print(f"起きる: コマ {WAKE_FROM}〜{link.end}（終わりは、歩きの絵の {wake_walk.WALK} コマ目）。"
              f"ずらす量は、寝ている間 {-half * mpp * 100:+.1f}cm → 終わり {end_dx * mpp * 100:+.1f}cm")
        clips["stretch"] = [move_x(stood[i], int(round(-half + (end_dx + half) * smooth((i - WAKE_STEP[0]) / float(WAKE_STEP[1] - WAKE_STEP[0])))))
                            for i in range(WAKE_FROM, link.end + 1)]
    for name in clips:
        if name not in ("lierise", "stretch"):      # 歩きの絵へつなぐ前に合わせてある
            clips[name] = tone(clips[name])
    clips["lie"] = at_gates(clips["lie"], clips["lierise"][0])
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
        if name == "lie":
            meta["rise_from"] = list(RISE_GATES)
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
