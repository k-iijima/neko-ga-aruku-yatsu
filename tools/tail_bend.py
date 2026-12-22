"""しっぽを、中心線に沿って曲げ直す。

立つ動きのしっぽは、垂れた形から後ろへ伸びた形へ大きく曲がる。点の対応だけで絵を変形すると、曲がった先が扇形に崩れ、歩きの絵の
しっぽと二重に写る。ここでは、しっぽを付け根から先までの帯とみなし、中心線の向きと長さを2つの絵の間で混ぜて、その線の上に
絵を貼り直す。模様も帯の上で溶かし替えるので、しっぽは1本のまま形が移る。
"""
import cv2
import numpy as np

STATIONS = 48             # 帯を区切る数


def split(frame: np.ndarray, root_x: float) -> tuple:
    """しっぽ（root_x より左の、いちばん左まで届いているかたまり）を切り離す。色に不透明度を掛けた絵を渡す。

    返すのは、しっぽを除いた体の絵と、しっぽの範囲（真偽）。付け根は、体の側になだらかに残す。
    """
    xs = np.arange(frame.shape[1], dtype=np.float32)[None, :]
    a = (frame[..., 3] > 100) & (xs < root_x)
    n, label, stats, _ = cv2.connectedComponentsWithStats(a.astype(np.uint8))
    # 脚も root_x より左に出ることがある（しっぽとは離れている）
    tail = label == min((k for k in range(1, n) if stats[k, cv2.CC_STAT_AREA] > 500), key=lambda k: stats[k, cv2.CC_STAT_LEFT])
    near = cv2.dilate(tail.astype(np.uint8), np.ones((9, 9), np.uint8)) > 0
    keep = np.where(near & (xs < root_x + 1), np.clip((xs - (root_x - 9)) / 8.0, 0, 1), 1.0).astype(np.float32)
    return frame * keep[..., None], tail


def spine(tail: np.ndarray, root_x: float) -> tuple:
    """しっぽの中心線（付け根から先まで、等間隔に STATIONS 点）と、各点の太さの半分。"""
    ys, xs = np.nonzero(tail)
    # 付け根の縁から、しっぽの中だけを通って行った距離
    far = np.full(tail.shape, -1.0, np.float32)
    front = np.zeros_like(tail)
    front[:, int(root_x) - 3:int(root_x)] = tail[:, int(root_x) - 3:int(root_x)]
    seen, step = front.copy(), 0
    far[front] = 0.0
    kernels = (cv2.getStructuringElement(cv2.MORPH_CROSS, (3, 3)), np.ones((3, 3), np.uint8))
    while front.any():
        step += 1
        grown = (cv2.dilate(front.astype(np.uint8), kernels[step % 2]) > 0) & tail & ~seen
        far[grown], front = step, grown
        seen |= grown
    d = far[ys, xs]
    last = np.percentile(d, 99.7)
    bins = np.arange(0, last, 6.0)
    line = np.array([(xs[(d >= b) & (d < b + 6)].mean(), ys[(d >= b) & (d < b + 6)].mean()) for b in bins])
    pad = lambda v: np.convolve(np.pad(v, 2, mode="reflect", reflect_type="odd"), np.ones(5) / 5.0, mode="valid")
    line = np.stack([pad(line[:, 0]), pad(line[:, 1])], axis=1)
    tip = np.array([xs[d >= last - 1].mean(), ys[d >= last - 1].mean()])
    line = np.vstack([line, tip])
    s = np.concatenate([[0], np.cumsum(np.hypot(*np.diff(line, axis=0).T))])
    at = np.linspace(0, s[-1], STATIONS)
    line = np.stack([np.interp(at, s, line[:, 0]), np.interp(at, s, line[:, 1])], axis=1).astype(np.float32)
    dist = cv2.distanceTransform(tail.astype(np.uint8), cv2.DIST_L2, 5)
    half = np.array([dist[int(y), int(x)] for x, y in line], np.float32)
    half[:4], half[-4:] = half[4], np.maximum(half[-4:], half[-6] * 0.8)
    return line, np.convolve(np.pad(half, 3, mode="edge"), np.ones(7) / 7.0, mode="valid").astype(np.float32)


def mix(a: tuple, b: tuple, t: float, root: np.ndarray) -> tuple:
    """2本の中心線の間の線。向きと長さを混ぜ、root から先へ積み上げる。"""
    def parts(line):
        d = np.diff(line, axis=0)
        return np.unwrap(np.arctan2(d[:, 1], d[:, 0]) % (2 * np.pi)), np.hypot(d[:, 0], d[:, 1])
    (wa, la), (wb, lb) = parts(a[0]), parts(b[0])
    w, l = wa * (1 - t) + wb * t, la * (1 - t) + lb * t
    line = np.vstack([root, root + np.cumsum(np.stack([np.cos(w) * l, np.sin(w) * l], axis=1), axis=0)])
    return line.astype(np.float32), a[1] * (1 - t) + b[1] * t


def _reach(line: np.ndarray, inward: float) -> np.ndarray:
    """付け根を体の中へ、先を外へ、少し延ばした線（帯の端で絵が切れないように）。"""
    head, end = line[0] - line[3], line[-1] - line[-4]
    return np.vstack([line[0] + head / np.hypot(*head) * inward, line, line[-1] + end / np.hypot(*end) * 14.0]).astype(np.float32)


def lay(sources: list, target: tuple, shape: tuple) -> np.ndarray:
    """sources（絵、中心線、重み）のしっぽを、target の中心線の上へ貼った絵。色に不透明度を掛けた float。"""
    line, half = _reach(target[0], 16.0), np.concatenate([target[1][:1], target[1], target[1][-1:]])
    xs, ys = np.meshgrid(np.arange(shape[1], dtype=np.float32), np.arange(shape[0], dtype=np.float32))
    best = np.full(shape[:2], 1e9, np.float32)
    seg, along, side = np.zeros(shape[:2], np.int32), np.zeros(shape[:2], np.float32), np.zeros(shape[:2], np.float32)
    for k in range(len(line) - 1):
        p, d = line[k], line[k + 1] - line[k]
        n2 = float(d @ d) + 1e-6
        u = np.clip(((xs - p[0]) * d[0] + (ys - p[1]) * d[1]) / n2, 0, 1)
        ex, ey = xs - p[0] - d[0] * u, ys - p[1] - d[1] * u
        r = ex * ex + ey * ey
        new = r < best
        best[new], seg[new], along[new] = r[new], k, u[new]
        side[new] = (np.sqrt(r) * np.sign(d[0] * ey - d[1] * ex))[new]
    pos = seg + along
    grid = np.arange(len(line), dtype=np.float32)
    wide = np.interp(pos, grid, half)
    out = np.zeros(shape[:2] + (4,), np.float32)
    for frame, own, weight in sources:
        if weight <= 0:
            continue
        src, src_half = _reach(own[0], 16.0), np.concatenate([own[1][:1], own[1], own[1][-1:]])
        d = np.gradient(src, axis=0)
        d /= np.hypot(d[:, 0], d[:, 1])[:, None]
        off = side * np.interp(pos, grid, src_half) / wide
        mx = np.interp(pos, grid, src[:, 0]) - np.interp(pos, grid, d[:, 1]) * off
        my = np.interp(pos, grid, src[:, 1]) + np.interp(pos, grid, d[:, 0]) * off
        out += cv2.remap(frame, mx.astype(np.float32), my.astype(np.float32), cv2.INTER_LINEAR) * weight
    # 帯の外（体の側）は使わない
    return out * (np.sqrt(best) < wide * 1.6 + 3)[..., None]
