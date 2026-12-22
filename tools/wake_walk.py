"""立つ絵（伸びをして立つ cat_5_wake と、寝そべった姿から立つ cat_5_lierise）の終わりを、歩きの絵の1コマへ形ごと移す。

生成した動画ごとに、背中の高さ、しっぽの置き方、毛の模様（伸びの間は斑点、歩きは縞）が違う。そのまま切り替えると、
背中が下がり、しっぽが二重に写り、模様が入れ替わる。ここでは、2枚の絵の同じ所（耳、鼻、背中、しっぽ、足先など）を
対応させ、立ち上がる間に形を歩きの絵へ寄せながら、模様を溶かし替える。最後のコマは歩きの絵そのものになるので、
ゲームでは重ねずに切り替えられる。

相手は歩きの WALK コマ目。手前の後ろ足が後ろ、奥の後ろ足が前、前足がそろう姿勢が、立った姿と同じ。
表の座標は、立った絵は大きさと位置を直した後の、最後のコマ（end）、歩きは on_canvas で置いた絵の画素。拡大して拾った。
"""
from typing import NamedTuple

import cv2
import numpy as np

import tail_bend
from frame_morph import _flow, premultiply, unpremultiply

WALK = 64                 # 歩きの絵のコマ
BASE = 640                # 下の表の歩きの座標は、真ん中を BASE に置いて拾った
LEG = 4                   # 表の終わりの、手前の後ろ足の点の数
TAIL = slice(22, 29)      # 表のうち、しっぽの付け根より先の点

# 歩きの絵の点
GOAL = (
    (812, 170), (831, 172), (855, 212), (851, 226), (870, 247), (852, 265), (812, 267), (780, 203), (780, 285), (765, 310),   # 耳、額、目、鼻、あご、首、胸
    (742, 335), (707, 229), (662, 226), (615, 224), (545, 233), (500, 257), (484, 302), (478, 325), (620, 338), (688, 339),   # 胸の下、背中、腰、尻、腹
    (452, 288), (472, 302), (438, 310), (456, 326), (418, 330), (432, 347), (398, 351), (372, 349), (350, 341),               # しっぽ（上と下の縁）
    (690, 338), (703, 375), (733, 370), (712, 405), (720, 428), (752, 424),                                                   # 手前の前足
    (452, 357), (472, 383), (455, 426), (484, 424),                                                                           # 手前の後ろ足（かかとの上、すね、かかと、つま先）
)


class Link(NamedTuple):
    """1本の立つ絵の、歩きへのつなぎ方。範囲はコマ番号（join に渡す並びの中の）。"""
    end: int                  # ここで、歩きの絵になる
    centre: float             # 歩きの絵の体の真ん中（meta の cx）を置く所
    shape: tuple              # 形を寄せる範囲
    pattern: tuple            # 模様を溶かし替える範囲
    hind: tuple               # 手前の後ろ足を踏み下ろす間。ここで着地点を歩きの絵に合わせ、着いた後にすべらせない
    fore_pattern: tuple       # 奥の前足を溶かし替える範囲。引き寄せ終わるまで立った絵の物を使う（早いと、脚が半透明に二重に写る）
    far_from: int             # 奥の後ろ足が見え始めるコマ
    stand: tuple              # end コマ目の、GOAL と同じ所の点
    leg_at: dict              # 手前の後ろ足が速く動く間の位置。手で拾った（コマ → 終わりの LEG 点）
    step: float               # 踏み直す間に、手前の後ろ足を持ち上げる高さ（画素）
    more: tuple = ()          # この絵だけで使う点の組（end コマ目の点、歩きの絵の点）
    more_leg: tuple = ()      # 同じく、手前の後ろ足の点の組（leg_at では、表の点の後に並べる）
    back: slice = slice(0)    # 背中の輪郭の点。前のコマへ戻した後、輪郭の上に置き直す（ずれると、溶かし替える間に腰がにじむ）
    tail: float = 0.0         # しっぽの付け根（画素、左から）。0 でなければ、しっぽは中心線に沿って曲げる（tail_bend）
    paw: tuple = ()           # 奥の後ろ足の先が、手前の足の右に少しだけ見えている所。手前の足の右端（コマ → 画素）より右を消す


# 伸びをして立つ。centre は、手前の前足が立った絵と同じ所に来るように決めた
WAKE = Link(
    end=126, centre=622, shape=(109, 125), pattern=(112, 126), hind=(103, 110), fore_pattern=(119, 124),
    far_from=105,             # 手前の後ろ足が上がるコマ
    stand=((780, 151), (790, 154), (812, 198), (803, 209), (822, 231), (803, 250), (770, 250), (740, 178), (755, 284), (738, 310),
           (720, 330), (690, 219), (640, 215), (590, 210), (520, 219), (475, 237), (457, 280), (470, 325), (600, 327), (660, 332),
           (425, 277), (430, 297), (395, 293), (398, 314), (365, 299), (365, 319), (335, 301), (314, 285), (302, 264),
           (668, 335), (680, 370), (711, 370), (693, 405), (702, 428), (735, 426),
           (463, 370), (492, 385), (485, 426), (519, 428)),
    leg_at={103: ((512, 392), (552, 392), (560, 418), (603, 424)), 105: ((495, 375), (535, 385), (535, 412), (572, 424)),
            107: ((478, 365), (511, 375), (512, 418), (533, 428)), 109: ((468, 362), (503, 378), (495, 420), (520, 432)),
            111: ((463, 368), (495, 382), (486, 424), (518, 430))},
    step=0.0)

# 寝そべった姿から立つ。生成した絵は後ろ足を畳んだ所に置いたまま立つので、腰が上がる間に、手前の後ろ足を一歩 後ろへ踏み直す。
# 奥の後ろ足は初めから歩きの絵の所に置く（寝そべっている間は体に隠れていて、腹が上がるにつれて見えてくる）
RISE = Link(
    end=36, centre=596.04, shape=(24, 35), pattern=(26, 36), hind=(24, 32), fore_pattern=(29, 34), far_from=0,
    stand=((778, 140), (793, 146), (813, 192), (805, 202), (825, 224), (806, 243), (765, 243), (728, 178), (738, 283), (727, 305),
           (710, 328), (663, 221), (620, 226), (575, 231), (505, 239), (462, 252), (431, 283), (433, 318), (580, 342), (646, 335),
           (415, 255), (422, 279), (385, 250), (385, 276), (345, 247), (345, 270), (300, 268), (262, 270), (247, 305),
           (655, 342), (666, 378), (695, 372), (678, 408), (692, 428), (717, 424),
           (434, 380), (476, 392), (474, 424), (510, 430)),
    leg_at={24: ((434, 404), (500, 413), (487, 427), (519, 430), (505, 412), (515, 416)),
            26: ((434, 398), (498, 410), (485, 427), (516, 431), (503, 411), (512, 416)),
            28: ((433, 392), (494, 404), (482, 427), (513, 431), (500, 410), (510, 416)),
            30: ((434, 389), (487, 398), (480, 426), (511, 431), (497, 411), (508, 416)),
            32: ((434, 385), (481, 394), (478, 425), (510, 431), (494, 411), (507, 417)),
            36: ((434, 380), (476, 392), (474, 424), (510, 430), (492, 412), (506, 417))},
    step=10.0, more_leg=(((492, 412), (468, 407)), ((506, 417), (481, 419))), back=slice(11, 16),
    more=(((712, 372), (760, 383)), ((738, 424), (758, 423))),       # 奥の前足（前の縁、つま先）
    tail=424.0, paw=((0, 540), (20, 530), (24, 519), (28, 514), (32, 510), (36, 510)))

# 歩きの絵の、奥の後ろ足（腿の上は広めに取る。体の後ろに置くので隠れる）
FAR_LEG = ((548, 300), (602, 300), (602, 335), (591, 368), (592, 390), (628, 412), (630, 434), (588, 434), (540, 388), (540, 340))
FAR_OUT = ((546, 342), (602, 336), (597, 368), (597, 390), (634, 410), (634, 438), (584, 438), (534, 388))     # そのうち、体の外に見えている所
FORE_FROM = (86, 330)     # 奥の前足の範囲の、左の端（体の真ん中から）と上の端。手前の前足より右


def smooth(k: float) -> float:
    k = min(1.0, max(0.0, k))
    return k * k * (3 - 2 * k)


def on_canvas(walk: np.ndarray, cx: float, scale: float, top: int, shape: tuple, centre: float) -> np.ndarray:
    """歩きの絵を、起きる絵と同じ大きさ、同じ足の高さの画面に置く。体の真ん中は centre。色に不透明度を掛けた float。"""
    m = np.float32([[scale, 0, centre - cx * scale], [0, scale, top - (walk.shape[0] - 1) * scale]])
    return cv2.warpAffine(premultiply(walk), m, (shape[1], shape[0]), flags=cv2.INTER_LINEAR)


def _offset(points: tuple, centre: float) -> np.ndarray:
    """表の歩きの座標を、on_canvas の座標に直す（拾ったときは、足の高さが 3画素 低い所に置いていた）。"""
    return np.float32(points) + np.float32([centre - BASE, -3.0])


def _inside(shape: tuple, points: tuple, centre: float) -> np.ndarray:
    m = np.zeros(shape[:2], np.uint8)
    cv2.fillPoly(m, [np.round(_offset(points, centre) * 8).astype(np.int32)], 255, cv2.LINE_AA, 3)
    return (m.astype(np.float32) / 255.0)[..., None]


def _warp(frame: np.ndarray, at: np.ndarray, to: np.ndarray) -> np.ndarray:
    """at の点が to に来るように、なめらかに変形する（薄板スプライン）。"""
    h, w = frame.shape[:2]
    edge = np.float32([(x, y) for x in (0, w // 2, w) for y in (0, h)])
    p, q = np.vstack([to, edge]) / 100.0, np.vstack([at, edge]) / 100.0
    kernel = lambda d2: 0.5 * d2 * np.log(np.maximum(d2, 1e-12))
    n = len(p)
    a = np.zeros((n + 3, n + 3))
    a[:n, :n] = kernel(((p[:, None] - p[None]) ** 2).sum(-1)) + np.eye(n) * 1e-3
    a[:n, n], a[:n, n + 1:] = 1.0, p
    a[n, :n], a[n + 1:, :n] = 1.0, p.T
    k = np.linalg.solve(a, np.vstack([q - p, np.zeros((3, 2))]))
    gx, gy = np.meshgrid(np.linspace(0, w - 1, w // 6), np.linspace(0, h - 1, h // 6))
    g = np.stack([gx.ravel(), gy.ravel()], axis=1) / 100.0
    d = (kernel(((g[:, None] - p[None]) ** 2).sum(-1)) @ k[:n] + k[n] + g @ k[n + 1:]) * 100.0
    d = d.reshape(gx.shape + (2,)).astype(np.float32)
    # 粗い格子で求めて、画素ごとの値へ伸ばす（格子の端が絵の端に合うように引く）
    xs, ys = np.meshgrid(np.arange(w, dtype=np.float32), np.arange(h, dtype=np.float32))
    full = cv2.remap(d, xs * (gx.shape[1] - 1) / (w - 1), ys * (gx.shape[0] - 1) / (h - 1), cv2.INTER_LINEAR)
    return cv2.remap(frame, xs + full[..., 0], ys + full[..., 1], cv2.INTER_LINEAR)


def _melt(a: np.ndarray, b: np.ndarray, k: np.ndarray) -> np.ndarray:
    """a から b へ溶かし替える。輪郭は、2つの輪郭の間に1本だけ引く（不透明度を混ぜると、ずれた所が薄くにじんで二重に見える）。"""
    def inside(f):
        m = (f[..., 3] > 128).astype(np.uint8)
        return cv2.distanceTransform(m, cv2.DIST_L2, 5) - cv2.distanceTransform(1 - m, cv2.DIST_L2, 5)
    f = a * (1 - k) + b * k
    edge = inside(a) * (1 - k[..., 0]) + inside(b) * k[..., 0]
    alpha = np.clip(cv2.GaussianBlur(edge, (0, 0), 0.8) / 3.0 + 0.5, 0, 1) * 255.0
    return f * (alpha / np.maximum(f[..., 3], 12.0))[..., None]


def _behind(f: np.ndarray, leg: np.ndarray) -> np.ndarray:
    """奥の後ろ足を、体の後ろに重ねる。体がまだ低い間は、腿の上が背中より高い所に来るので、背中より下だけを使う。"""
    solid = f[..., 3] > 128
    under = np.cumsum(solid, axis=0) > 3
    return f + leg * under[..., None] * (1.0 - f[..., 3:4] / 255.0)


def _top(frame: np.ndarray, x: float) -> float:
    """絵の、横の位置 x での輪郭の上端。"""
    return float(np.argmax(frame[:, int(round(x)), 3] > 128))


def join(frames: list, walk: np.ndarray, link: Link) -> list:
    """link.end コマ目が歩きの絵（walk、on_canvas の出力）になるようにして、そこまでを返す。"""
    out = list(frames[:link.end + 1])
    far_leg = walk * _inside(walk.shape, FAR_LEG, link.centre)              # 着いたまま動かないので、変形に巻き込まず、体の後ろに重ねる
    # 腿の上のほうは、体がまだ高い間だけ腹の下に見える。腹の毛が続いているので、内腿の陰の暗さにする
    far_leg[..., :3] *= (0.62 + 0.38 * np.clip((np.arange(walk.shape[0], dtype=np.float32) - 333.0) / 14.0, 0, 1))[:, None, None]
    body = walk * (1.0 - _inside(walk.shape, FAR_OUT, link.centre))
    xs, ys = np.meshgrid(np.arange(walk.shape[1], dtype=np.float32), np.arange(walk.shape[0], dtype=np.float32))
    fore = (np.clip((xs - link.centre - FORE_FROM[0]) / 10.0, 0, 1) * np.clip((ys - FORE_FROM[1]) / 14.0, 0, 1))[..., None]
    stand = np.float32([m[0] for m in link.more] + list(link.stand) + [m[0] for m in link.more_leg])
    goal = _offset([m[1] for m in link.more] + list(GOAL) + [m[1] for m in link.more_leg], link.centre)
    legs = LEG + len(link.more_leg)
    if link.tail:
        drop = np.arange(TAIL.start, TAIL.stop) + len(link.more)
        stand, goal = np.delete(stand, drop, axis=0), np.delete(goal, drop, axis=0)
        body, walk_tail = tail_bend.split(body, link.tail)
        walk_tail = tail_bend.spine(walk_tail, link.tail)
    # 立った絵の点を、体の動きに沿って前のコマへ戻していく
    marks = {link.end: stand}
    for i in range(link.end, link.hind[0], -1):
        flow = cv2.blur(_flow(premultiply(frames[i]), premultiply(frames[i - 1])), (9, 9))
        at = marks[i]
        xi, yi = np.clip(at[:, 0], 0, flow.shape[1] - 1).astype(int), np.clip(at[:, 1], 0, flow.shape[0] - 1).astype(int)
        marks[i - 1] = at + flow[yi, xi]
    if link.paw:
        for i in range(link.hind[0], link.end):
            edge = np.interp(i, [p[0] for p in link.paw], [p[1] for p in link.paw])
            gone = np.clip((xs - edge) / 3.0, 0, 1) * np.clip((ys - 404.0) / 6.0, 0, 1) * (xs < edge + 30)
            frames[i] = unpremultiply(premultiply(frames[i]) * (1.0 - gone)[..., None])
    for i in range(link.far_from, link.hind[0]):
        f = premultiply(frames[i])
        out[i] = unpremultiply(_behind(f, far_leg))
    keys = sorted(link.leg_at)
    for i in range(link.hind[0], link.end + 1):
        at = marks[i].copy()
        for j in range(len(link.stand))[link.back]:
            j += len(link.more)
            at[j, 1] = _top(frames[i], at[j, 0]) + stand[j, 1] - _top(frames[link.end], stand[j, 0])
        if keys and i <= keys[-1]:
            at[-legs:] = [[np.interp(i, keys, [link.leg_at[k][j][c] for k in keys]) for c in range(2)] for j in range(legs)]
        t = np.full(len(at), smooth((i - link.shape[0]) / float(link.shape[1] - link.shape[0])), np.float32)
        t[-legs:] = smooth((i - link.hind[0]) / float(link.hind[1] - link.hind[0]))
        # 踏み下ろす間は、着く所の差だけを足す（足が上がっている高さは変えない）
        move = goal - at
        if keys and i < keys[-1]:
            move[-legs:] = goal[-legs:] - stand[-legs:]
        to = at + move * t[:, None]
        to[-legs:, 1] -= link.step * np.sin(np.pi * np.clip((i - link.hind[0]) / float(link.hind[1] - link.hind[0]), 0, 1))
        if i == link.end:
            out[i] = unpremultiply(walk)
            continue
        f = premultiply(frames[i])
        if link.tail:
            whole = f
            f, tail = tail_bend.split(whole, link.tail)
            tail = tail_bend.spine(tail, link.tail)
        f = _warp(f, at, to)
        k = smooth((i - link.pattern[0]) / float(link.pattern[1] - link.pattern[0]))
        if k > 0:
            k = k * (1 - fore) + smooth((i - link.fore_pattern[0]) / float(link.fore_pattern[1] - link.fore_pattern[0])) * fore
            other = _warp(body, goal, to)
            f = _melt(f, other, k) if link.tail else f * (1 - k) + other * k
        if link.tail:
            s, p = float(t[0]), smooth((i - link.pattern[0]) / float(link.pattern[1] - link.pattern[0]))
            target = tail_bend.mix(tail, walk_tail, s, tail[0][0] * (1 - s) + walk_tail[0][0] * s)
            f = f + tail_bend.lay([(whole, tail, 1 - p), (walk, walk_tail, p)], target, walk.shape) * (1.0 - f[..., 3:4] / 255.0)
        if i >= link.far_from:
            f = _behind(f, far_leg)
        out[i] = unpremultiply(f)
    return out
