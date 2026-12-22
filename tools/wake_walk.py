"""起きて立つ絵（cat_5_wake）の終わりを、歩きの絵の1コマへ形ごと移す。

生成した動画ごとに、背中の高さ、しっぽの置き方、毛の模様（伸びの間は斑点、歩きは縞）が違う。そのまま切り替えると、
背中が下がり、しっぽが二重に写り、模様が入れ替わる。ここでは、2枚の絵の同じ所（耳、鼻、背中、しっぽ、足先など）を
対応させ、立ち上がる間に形を歩きの絵へ寄せながら、模様を溶かし替える。最後のコマは歩きの絵そのものになるので、
ゲームでは重ねずに切り替えられる。

相手は歩きの WALK コマ目。手前の後ろ足が後ろ、奥の後ろ足が前、前足がそろう姿勢が、立った姿と同じ。
表の座標は、立った絵は upright の出力（コマ END）、歩きは on_canvas で置いた絵の画素。拡大して拾った。
"""
import cv2
import numpy as np

from frame_morph import _flow, premultiply, unpremultiply

WALK = 64                 # 歩きの絵のコマ
END = 126                 # cat_5_wake のコマ。ここで、歩きの絵になる
CENTRE = 622              # 歩きの絵の体の真ん中（meta の cx）を置く所。手前の前足が、立った絵と同じ所に来る
SHAPE = (109, 125)        # 形を寄せる範囲（コマ）
PATTERN = (112, 126)      # 模様を溶かし替える範囲（コマ）
HIND = (103, 110)         # 手前の後ろ足を踏み下ろす間。ここで着地点を歩きの絵に合わせ、着いた後にすべらせない
BASE = 640                # 下の表の歩きの座標は、真ん中を BASE に置いて拾った

# 立った絵の点 → 歩きの絵の点
MARKS = [
    ((780, 151), (812, 170)), ((790, 154), (831, 172)), ((812, 198), (855, 212)), ((803, 209), (851, 226)), ((822, 231), (870, 247)),   # 耳、額、目、鼻
    ((803, 250), (852, 265)), ((770, 250), (812, 267)), ((740, 178), (780, 203)), ((755, 284), (780, 285)), ((738, 310), (765, 310)),   # あご、首、胸
    ((720, 330), (742, 335)), ((690, 219), (707, 229)), ((640, 215), (662, 226)), ((590, 210), (615, 224)), ((520, 219), (545, 233)),   # 胸の下、背中
    ((475, 237), (500, 257)), ((457, 280), (484, 302)), ((470, 325), (478, 325)), ((600, 327), (620, 338)), ((660, 332), (688, 339)),   # 腰、尻、腹
    ((425, 277), (452, 288)), ((430, 297), (472, 302)), ((395, 293), (438, 310)), ((398, 314), (456, 326)), ((365, 299), (418, 330)),   # しっぽ（上と下の縁）
    ((365, 319), (432, 347)), ((335, 301), (398, 351)), ((314, 285), (372, 349)), ((302, 264), (350, 341)),
    ((668, 335), (690, 338)), ((680, 370), (703, 375)), ((711, 370), (733, 370)), ((693, 405), (712, 405)), ((702, 428), (720, 428)), ((735, 426), (752, 424)),  # 手前の前足
    ((463, 370), (452, 357)), ((492, 385), (472, 383)), ((485, 426), (455, 426)), ((519, 428), (484, 424)),                             # 手前の後ろ足（かかとの上、すね、かかと、つま先）
]
LEG = 4                   # 表の終わりの、手前の後ろ足の点の数
# 手前の後ろ足は速く動くので、踏み下ろす間の位置は手で拾った（コマ → 上の4点）
LEG_AT = {103: ((512, 392), (552, 392), (560, 418), (603, 424)), 105: ((495, 375), (535, 385), (535, 412), (572, 424)),
          107: ((478, 365), (511, 375), (512, 418), (533, 428)), 109: ((468, 362), (503, 378), (495, 420), (520, 432)),
          111: ((463, 368), (495, 382), (486, 424), (518, 430))}
# 歩きの絵の、奥の後ろ足（腿の上は広めに取る。体の後ろに置くので隠れる）
FAR_LEG = ((548, 300), (602, 300), (602, 335), (591, 368), (592, 390), (628, 412), (630, 434), (588, 434), (540, 388), (540, 340))
FAR_OUT = ((546, 342), (602, 336), (597, 368), (597, 390), (634, 410), (634, 438), (584, 438), (534, 388))     # そのうち、体の外に見えている所
FAR_FROM = 105            # 手前の後ろ足が上がって、奥の後ろ足が見え始めるコマ
# 奥の前足は、引き寄せ終わるまで立った絵の物を使う（早く溶かし替えると、脚が半透明に二重に写る）。範囲は手前の前足より右
FORE_PATTERN = (119, 124)
FORE_FROM = (708, 330)


def smooth(k: float) -> float:
    k = min(1.0, max(0.0, k))
    return k * k * (3 - 2 * k)


def on_canvas(walk: np.ndarray, cx: float, scale: float, top: int, shape: tuple) -> np.ndarray:
    """歩きの絵を、起きる絵と同じ大きさ、同じ足の高さの画面に置く。体の真ん中は CENTRE。色に不透明度を掛けた float。"""
    m = np.float32([[scale, 0, CENTRE - cx * scale], [0, scale, top - (walk.shape[0] - 1) * scale]])
    return cv2.warpAffine(premultiply(walk), m, (shape[1], shape[0]), flags=cv2.INTER_LINEAR)


def _offset(points: np.ndarray) -> np.ndarray:
    """表の歩きの座標を、on_canvas の座標に直す（拾ったときは、足の高さが 3画素 低い所に置いていた）。"""
    return np.float32(points) + np.float32([CENTRE - BASE, -3.0])


def _inside(shape: tuple, points: tuple) -> np.ndarray:
    m = np.zeros(shape[:2], np.uint8)
    cv2.fillPoly(m, [np.round(_offset(points) * 8).astype(np.int32)], 255, cv2.LINE_AA, 3)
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


def join(frames: list, walk: np.ndarray) -> list:
    """frames は cat_5_wake の 0 コマ目から。END コマ目が歩きの絵（walk、on_canvas の出力）になるようにして、そこまでを返す。"""
    out = list(frames[:END + 1])
    far_leg = walk * _inside(walk.shape, FAR_LEG)              # 着いたまま動かないので、変形に巻き込まず、体の後ろに重ねる
    # 腿の上のほうは、体がまだ高い間だけ腹の下に見える。腹の毛が続いているので、内腿の陰の暗さにする
    far_leg[..., :3] *= (0.62 + 0.38 * np.clip((np.arange(walk.shape[0], dtype=np.float32) - 333.0) / 14.0, 0, 1))[:, None, None]
    body = walk * (1.0 - _inside(walk.shape, FAR_OUT))
    xs, ys = np.meshgrid(np.arange(walk.shape[1], dtype=np.float32), np.arange(walk.shape[0], dtype=np.float32))
    fore = (np.clip((xs - FORE_FROM[0]) / 10.0, 0, 1) * np.clip((ys - FORE_FROM[1]) / 14.0, 0, 1))[..., None]
    stand = np.float32([m[0] for m in MARKS])
    goal = _offset([m[1] for m in MARKS])
    # 立った絵の点を、体の動きに沿って前のコマへ戻していく
    marks = {END: stand}
    for i in range(END, HIND[0], -1):
        flow = cv2.blur(_flow(premultiply(frames[i]), premultiply(frames[i - 1])), (9, 9))
        at = marks[i]
        xi, yi = np.clip(at[:, 0], 0, flow.shape[1] - 1).astype(int), np.clip(at[:, 1], 0, flow.shape[0] - 1).astype(int)
        marks[i - 1] = at + flow[yi, xi]
    keys = sorted(LEG_AT)
    for i in range(HIND[0], END + 1):
        at = marks[i].copy()
        if i <= keys[-1]:
            at[-LEG:] = [[np.interp(i, keys, [LEG_AT[k][j][c] for k in keys]) for c in range(2)] for j in range(LEG)]
        t = np.full(len(at), smooth((i - SHAPE[0]) / float(SHAPE[1] - SHAPE[0])), np.float32)
        t[-LEG:] = smooth((i - HIND[0]) / float(HIND[1] - HIND[0]))
        # 踏み下ろす間は、着く所の差だけを足す（足が上がっている高さは変えない）
        move = goal - at
        if i < keys[-1]:
            move[-LEG:] = goal[-LEG:] - stand[-LEG:]
        to = at + move * t[:, None]
        if i == END:
            out[i] = unpremultiply(walk)
            continue
        f = _warp(premultiply(frames[i]), at, to)
        k = smooth((i - PATTERN[0]) / float(PATTERN[1] - PATTERN[0]))
        if k > 0:
            k = k * (1 - fore) + smooth((i - FORE_PATTERN[0]) / float(FORE_PATTERN[1] - FORE_PATTERN[0])) * fore
            f = f * (1 - k) + _warp(body, goal, to) * k
        if i >= FAR_FROM:
            f = f + far_leg * (1.0 - f[..., 3:4] / 255.0)
        out[i] = unpremultiply(f)
    return out
