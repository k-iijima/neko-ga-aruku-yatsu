"""2枚の絵（背景が透明）の間のコマを、物の動きに沿って作る。

連番の絵は 1秒24コマで、ゲームの画面は 1秒60回描く。絵を2倍の速さで回すと、5回に1回は同じ絵が続いて見え、
着いている足が 1cm ほど前後にがたつく。間のコマを作って絵の刻みを細かくすると、このがたつきが刻みの分だけ小さくなる。

2枚をただ重ねて混ぜると、速く動く脚が二重に見える。ここでは画素ごとの動き（オプティカルフロー）を求め、
両方の絵を間の時刻まで動かしてから混ぜる。
"""
import cv2
import numpy as np

_dis = None
LOST = 3.5         # 両方の向きでこれだけ食い違う所は、間の絵を作らない
DOUBT = 1.0        # 行きと帰りの動きがこれだけ（画素）食い違ったら、その画素の動きは当てにしない


def premultiply(bgra: np.ndarray) -> np.ndarray:
    f = bgra.astype(np.float32)
    f[..., :3] *= f[..., 3:4] / 255.0
    return f


def unpremultiply(f: np.ndarray) -> np.ndarray:
    out = f.copy()
    a = np.clip(out[..., 3:4], 0, 255)
    out[..., :3] = np.where(a > 0.5, out[..., :3] * 255.0 / np.maximum(a, 0.5), 0)
    out[..., 3:4] = a
    return np.clip(out + 0.5, 0, 255).astype(np.uint8)


def _guide(f: np.ndarray) -> np.ndarray:
    """動きを探す手がかり。毛の模様（明るさ）と、体の輪郭（不透明度）の両方を使う。"""
    gray = f[..., 0] * 0.114 + f[..., 1] * 0.587 + f[..., 2] * 0.299
    return np.clip(gray * 0.6 + f[..., 3] * 0.4, 0, 255).astype(np.uint8)


def _flow(a: np.ndarray, b: np.ndarray) -> np.ndarray:
    global _dis
    if _dis is None:
        _dis = cv2.DISOpticalFlow_create(cv2.DISOPTICAL_FLOW_PRESET_MEDIUM)
        _dis.setFinestScale(0)
        _dis.setGradientDescentIterations(40)
        _dis.setVariationalRefinementIterations(10)
    return _dis.calc(_guide(a), _guide(b), None)


def _carry(flow: np.ndarray, doubt: np.ndarray, t: float) -> tuple:
    """a から b への動きと、その当てにならなさを、間の時刻 t の絵の画素へ運ぶ。運ばれた先のない画素は、まわりの値で埋める。"""
    h, w = flow.shape[:2]
    ys, xs = np.mgrid[0:h, 0:w]
    tx = np.rint(xs + flow[..., 0] * t).astype(np.int32)
    ty = np.rint(ys + flow[..., 1] * t).astype(np.int32)
    ok = (tx >= 0) & (tx < w) & (ty >= 0) & (ty < h)
    idx = ty[ok] * w + tx[ok]
    total = np.zeros((h * w, 3), np.float32)
    count = np.zeros(h * w, np.float32)
    np.add.at(total, idx, np.dstack([flow, doubt])[ok])
    np.add.at(count, idx, 1.0)
    total = total.reshape(h, w, 3)
    count = count.reshape(h, w)
    hit = count > 0
    hole = ~hit
    for size in (3, 7, 15, 31):
        if hit.all():
            break
        s = cv2.blur(total, (size, size))
        c = cv2.blur(count, (size, size))
        fill = ~hit & (c > 1e-6)
        total[fill] = s[fill] / c[fill][:, None]
        count[fill] = 1.0
        hit = hit | fill
    out = total / np.maximum(count, 1.0)[..., None]
    # 運ばれた先のなかった画素は、物の陰から出てきた所。動きが分からないので、当てにしない
    out[..., 2] = np.where(hole, np.maximum(out[..., 2], 4.0), out[..., 2])
    return out, xs.astype(np.float32), ys.astype(np.float32)


def _doubt(forward: np.ndarray, backward: np.ndarray) -> np.ndarray:
    """行きの動きで運んだ先から、帰りの動きで戻ってきた点のずれ（画素）。脚が交差して陰に入る所では大きくなる。"""
    h, w = forward.shape[:2]
    ys, xs = np.mgrid[0:h, 0:w].astype(np.float32)
    back = cv2.remap(backward, xs + forward[..., 0], ys + forward[..., 1], cv2.INTER_LINEAR, borderValue=0)
    return np.linalg.norm(forward + back, axis=2)


def _torn(f: np.ndarray) -> bool:
    """体から離れた小さなかけらがあるか。"""
    n, _, stats, _ = cv2.connectedComponentsWithStats((f[..., 3] > 128).astype(np.uint8))
    return n > 2 and sorted(int(s[4]) for s in stats[1:])[-2] > 3


def morph(a: np.ndarray, b: np.ndarray, t: float, lost: float = 0.0) -> np.ndarray:
    """a（t=0）と b（t=1）の間の絵。どちらも、色に不透明度を掛けた float の BGRA。"""
    if t <= 0:
        return a.copy()
    if t >= 1:
        return b.copy()
    lost = lost or LOST
    ab, ba = _flow(a, b), _flow(b, a)
    fa, xs, ys = _carry(ab, _doubt(ab, ba), t)
    fb, _, _ = _carry(ba, _doubt(ba, ab), 1.0 - t)
    wa = cv2.remap(a, xs - fa[..., 0] * t, ys - fa[..., 1] * t, cv2.INTER_LINEAR, borderValue=0)
    wb = cv2.remap(b, xs - fb[..., 0] * (1.0 - t), ys - fb[..., 1] * (1.0 - t), cv2.INTER_LINEAR, borderValue=0)
    # 2枚を時刻の近さで混ぜる。動きが片方だけ当てにならない画素では、当てになるほうを使う
    ka = (1.0 - t) * np.exp(-(fa[..., 2] / DOUBT) ** 2) + 1e-4
    kb = t * np.exp(-(fb[..., 2] / DOUBT) ** 2) + 1e-4
    k = cv2.GaussianBlur((kb / (ka + kb)).astype(np.float32), (5, 5), 0)[..., None]
    out = wa * (1.0 - k) + wb * k
    # 脚が交差して、どちらの動きも当てにならない所は、動かして作ると絵がちぎれる。そこだけは間の絵を作らず、
    # 時刻の近いほうのコマをそのまま使う（その脚だけ、元の 1秒24コマの刻みで動く）
    gone = (np.minimum(fa[..., 2], fb[..., 2]) > lost).astype(np.uint8)
    gone = cv2.morphologyEx(gone, cv2.MORPH_OPEN, np.ones((3, 3), np.uint8))
    if gone.any():
        gone = cv2.dilate(gone, cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (17, 17)))
        m = cv2.GaussianBlur(gone.astype(np.float32), (11, 11), 0)[..., None]
        out = out * (1.0 - m) + (a if t < 0.5 else b) * m
    # それでもかけらが離れたら、もっと厳しく見てやり直す。だめなら、間の絵をあきらめて近いほうのコマを使う
    if _torn(out) and not (_torn(a) or _torn(b)):
        return morph(a, b, t, lost * 0.5) if lost > 0.5 else (a if t < 0.5 else b).copy()
    return out


def between(frames: list, times: int, loop: bool) -> list:
    """各コマの間に times-1 枚を足す。loop なら、最後と最初の間にも足す。"""
    if times <= 1:
        return list(frames)
    out = []
    n = len(frames)
    for i in range(n if loop else n - 1):
        a, b = frames[i], frames[(i + 1) % n]
        out.append(a)
        out.extend(morph(a, b, k / times) for k in range(1, times))
    if not loop:
        out.append(frames[-1])
    return out
