"""起きて立つ絵（tools/lie_clip.py の upright の出力）の、奥の脚を塀に着ける。

動画（cat_5_wake）のネコは、立つときに手前の脚を塀の手前の青い面へ踏み出す。体をその脚に合わせて持ち上げると、塀の上に
残っている奥の脚が、体と一緒に宙へ浮く。奥の脚だけを切り分けて直す。

    前足    付け根から曲げて、足先を塀の上端まで下ろす。足先は寝かせる。離して引き寄せる間だけ、わずかに浮かせる
    後ろ足  動画では、寝ていた所に着いたまま動かない足。浮いた絵を消し、着いている脚を同じ所に置く（歩きの絵の脚。tools/wake_walk.py）

表の番号は cat_5_wake のコマ、座標は upright の出力の画素。1コマずつ拡大して拾った。動画を作り直したら拾い直す。
"""
import cv2
import numpy as np

from frame_morph import premultiply, unpremultiply

GROUND = 428              # 足の下端を着ける高さ（塀の上端は 430。足先の数画素は塀のふちに隠れる）
# 奥の前足: コマ → 付け根、足先、足を浮かせる高さ
FORE = {92: ((805, 388), (937, 402), 19), 94: ((800, 386), (935, 402), 10), 96: ((795, 385), (930, 396), 3), 98: ((785, 380), (925, 383), 0),
        100: ((775, 354), (925, 367), 0), 102: ((765, 329), (922, 349), 0), 104: ((760, 311), (918, 338), 0), 108: ((755, 306), (905, 335), 2),
        112: ((750, 309), (880, 340), 6), 114: ((735, 322), (845, 350), 12), 116: ((722, 327), (797, 375), 20), 118: ((712, 335), (765, 405), 23)}
FORE_WIDE = (19.0, 12.0)  # 脚の太さの半分（付け根、足先）
PAW = 24.0                # 足先の長さ
PAW_FLAT = 38.0           # 足先を、脚の向きからどれだけ寝かせるか（度）
# 奥の後ろ足: 消す範囲（コマ → 多角形）と、着いている脚の絵を取るコマ、その範囲
HIND_ERASE = {
    105: ((545, 384), (556, 366), (572, 364), (614, 378), (614, 406), (574, 412)),
    106: ((526, 377), (546, 360), (562, 356), (615, 358), (615, 405), (546, 402)),
    107: ((516, 366), (536, 348), (554, 343), (615, 345), (615, 386), (540, 388)),
    108: ((526, 353), (537, 335), (553, 330), (615, 334), (615, 374), (540, 374)),
    110: ((522, 344), (538, 320), (553, 318), (615, 321), (615, 354), (528, 354)),
    112: ((522, 345), (537, 325), (553, 321), (615, 322), (615, 350), (524, 350)),
    114: ((526, 345), (541, 326), (554, 323), (615, 324), (615, 352), (526, 352)),
    116: ((528, 345), (546, 328), (562, 324), (615, 324), (615, 354), (530, 353)),
    118: ((522, 352), (543, 337), (556, 333), (602, 338), (602, 372), (532, 366)),
    119: ((518, 359), (536, 344), (552, 344), (592, 358), (592, 392), (556, 390)),
    120: ((514, 368), (532, 353), (545, 358), (582, 384), (582, 410), (550, 408)),
    121: ((508, 376), (532, 358), (546, 372), (580, 402), (580, 430), (548, 428)),
    122: ((500, 378), (528, 352), (572, 324), (580, 400), (580, 432), (540, 430)),
    123: ((500, 378), (528, 352), (572, 324), (580, 400), (580, 432), (540, 430)),
}
HIND_KEEP = 129           # これより後は、奥の後ろ足を消さない


def _table(table: dict, i: int) -> np.ndarray:
    """表にないコマは、前後のコマの間を取る。"""
    keys = sorted(table)
    a = max(k for k in keys if k <= i)
    b = min(k for k in keys if k >= i)
    t = 0.0 if a == b else (i - a) / float(b - a)
    flat = lambda row: np.array([v for part in row for v in (part if isinstance(part, tuple) else (part,))], np.float32)
    return flat(table[a]) * (1 - t) + flat(table[b]) * t


def _area(shape: tuple, points: np.ndarray) -> np.ndarray:
    m = np.zeros(shape[:2], np.uint8)
    cv2.fillPoly(m, [np.round(np.float32(points).reshape(-1, 2) * 8).astype(np.int32)], 255, cv2.LINE_AA, 3)
    return m.astype(np.float32) / 255.0


def _over(front: np.ndarray, back: np.ndarray) -> np.ndarray:
    return front + back * (1.0 - front[..., 3:4] / 255.0)


def _bend(frame: np.ndarray, root: np.ndarray, paw: np.ndarray, turn: float, wide_up: float, corner: float) -> tuple:
    """脚を付け根から turn 度 下へ曲げた絵と、元の絵の中で脚が占める所。"""
    along = paw - root
    length = float(np.hypot(*along)) + 12.0                    # 足先の丸みの分だけ先まで
    along = along / np.hypot(*along)
    side = np.float32([-along[1], along[0]])                   # 下向き
    s = np.arange(-16.0, length, 0.5, dtype=np.float32)
    ease = lambda v: np.clip(v, 0, 1) ** 2 * (3 - 2 * np.clip(v, 0, 1))
    heading = np.radians(turn * ease((s + 4.0) / 34.0) - min(PAW_FLAT, max(0.0, turn)) * ease((s - (length - PAW - 10.0)) / 16.0))
    base = np.arctan2(along[1], along[0]) + heading
    step = np.stack([np.cos(base), np.sin(base)], axis=1) * 0.5
    line = root + along * s[0] + np.cumsum(step, axis=0) - step[0]
    normal = np.stack([-np.sin(base), np.cos(base)], axis=1)

    h, w = frame.shape[:2]
    x0, y0, x1, y1 = 640, 250, min(w, 980), min(h, 450)
    xs, ys = np.meshgrid(np.arange(x0, x1, dtype=np.float32), np.arange(y0, y1, dtype=np.float32))
    best, at = np.full(xs.shape, 1e9, np.float32), np.zeros(xs.shape, np.int32)
    for k in range(0, len(s), 2):
        d = (xs - line[k, 0]) ** 2 + (ys - line[k, 1]) ** 2
        near = d < best
        best[near], at[near] = d[near], k
    v = (xs - line[at, 0]) * normal[at, 0] + (ys - line[at, 1]) * normal[at, 1]
    u = s[at] + (xs - line[at, 0]) * np.cos(base[at]) + (ys - line[at, 1]) * np.sin(base[at])

    def strip(u: np.ndarray, v: np.ndarray) -> np.ndarray:
        t = np.clip(u / length, 0, 1)
        half = FORE_WIDE[0] * (1 - t) + FORE_WIDE[1] * t
        return np.clip(half + wide_up * np.sin(np.pi * t) - np.maximum(-v, 0), 0, 1) * np.clip(half + 3.0 - np.maximum(v, 0), 0, 1)

    sx, sy = root[0] + along[0] * u + side[0] * v, root[1] + along[1] * u + side[1] * v
    leg = cv2.remap(frame, sx.astype(np.float32), sy.astype(np.float32), cv2.INTER_LINEAR)
    leg *= (strip(u, v) * np.clip(u + 14.0, 0, 1) * np.clip(length - u, 0, 1))[..., None]
    layer = np.zeros_like(frame)
    layer[y0:y1, x0:x1] = leg
    fx, fy = np.meshgrid(np.arange(w, dtype=np.float32) - root[0], np.arange(h, dtype=np.float32) - root[1])
    fu, fv = fx * along[0] + fy * along[1], fx * side[0] + fy * side[1]
    # 消すほうは、付け根の上側を corner だけ広めに取る（脚の上の角が、胸の下にとげのように残る）
    held = strip(fu, fv)
    held = np.maximum(held, np.clip(FORE_WIDE[0] + corner * np.clip(fu / 22.0, 0, 1) + fv, 0, 1) * (fv < 0) * np.clip((44.0 - fu) / 4.0, 0, 1))
    return layer, held * np.clip(fu - 2.0, 0, 1) * np.clip(length + 6.0 - fu, 0, 1)


def _tidy(frame: np.ndarray) -> np.ndarray:
    """体から離れた細いかけら（脚を消した縁の残り）を消す。"""
    n, label, stats, _ = cv2.connectedComponentsWithStats((frame[..., 3] > 24).astype(np.uint8))
    if n <= 2:
        return frame
    main = 1 + int(np.argmax(stats[1:, 4]))
    return frame * ((label == main) | (label == 0))[..., None]


def _lowest(layer: np.ndarray) -> float:
    return float(np.nonzero((layer[..., 3] > 128).any(axis=1))[0].max())


def _fore(frame: np.ndarray, i: int) -> np.ndarray:
    rx, ry, px, py, lift = _table(FORE, i)
    root, paw = np.float32([rx, ry]), np.float32([px, py])
    corner = 13.0 if 99 <= i <= 112 else 0.0                   # その前はあごに、その後は胸に掛かる
    wide_up = 10.0 if i >= 113 else 0.0                        # 引き寄せる間は、脚が上へ弓なりになる
    low, high = 0.0, 62.0                                      # 足先が、決めた高さに来る曲げ方を探す
    if _lowest(_bend(frame, root, paw, 0.0, wide_up, corner)[0]) >= GROUND - lift - 1:
        return frame
    for _ in range(7):
        mid = (low + high) / 2
        if _lowest(_bend(frame, root, paw, mid, wide_up, corner)[0]) < GROUND - lift:
            low = mid
        else:
            high = mid
    layer, held = _bend(frame, root, paw, (low + high) / 2, wide_up, corner)
    return _over(_tidy(frame * (1.0 - held[..., None])), layer)


def plant(frames: list) -> list:
    """upright の出力（cat_5_wake の 0 コマ目から）の、奥の前足を塀に着け、奥の後ろ足を消した物。
    消した所には、wake_walk.join が、着いている脚を置く。"""
    out = list(frames)
    for i in range(min(FORE), min(len(frames), HIND_KEEP + 1)):
        f = premultiply(frames[i])
        if min(HIND_ERASE) <= i:
            f = f * (1.0 - _area(f.shape, _table(HIND_ERASE, min(i, max(HIND_ERASE))))[..., None])
        if i <= max(FORE):
            f = _fore(f, i)
        out[i] = unpremultiply(f)
    return out
