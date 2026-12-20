"""カメラを固定して作った動き（跳び乗る、降りる）の動画から、体の重心が通った道を、着いている足を基準に求める。

生成した動画は、カメラを固定するよう指示しても、ネコが少しずつ大きくなる。そのとき、着いている足は画像の中で
止まったままで、ネコだけが大きくなる。大きさの変化を画面の真ん中を中心に打ち消すと、足が着いているのに地面が
動いたことになり（跳び乗る動画で 25cm ぶん）、ゲームで足がすべったり、段の高さが実際と合わなくなる。

ここでは、足先の白い毛を塊として追い、画像の中で止まっている塊を「着いている足」とする。
- 着いている足があるコマの間は、その足が動かないように重心を進める。高さは、足の裏から重心までの高さで決める。
- 着いている足がないコマの間（空中）は、重心の動きをそのまま足していく。
前足だけが高い面に着いている間も、その前足を基準にできるので、面ごとの高さが自然に決まる。
"""
import cv2
import numpy as np


def _blobs(f: np.ndarray) -> list:
    a = f[..., 3] > 128
    b, g, r = [f[..., k].astype(np.int32) for k in range(3)]
    white = a & (b > 150) & (g > 160) & (r > 170) & (np.abs(r - b) < 70)
    white = cv2.morphologyEx(white.astype(np.uint8), cv2.MORPH_OPEN, np.ones((3, 3), np.uint8))
    n, _, stats, cent = cv2.connectedComponentsWithStats(white)
    # 足先の大きさは、映る大きさで変わる。胸の白い毛のような大きな塊は外す
    most = 0.03 * float(a.sum())
    return [(float(cent[k][0]), float(stats[k][1] + stats[k][3])) for k in range(1, n) if 25 < stats[k][4] < most]


def body_path(frames: list, zoom: np.ndarray, numbers: list) -> tuple:
    """
    frames は緑を抜いただけの絵、zoom は各コマを同じ大きさに直す倍率、numbers は元の動画でのコマ番号（間引いた所は飛ぶ）。
    返すのは、重心の位置（横、縦。直した後の画素で、上が正）と、いちばん下の足が着いているかどうか。
    """
    n = len(frames)
    centre, low, blobs = [], [], []
    for f in frames:
        ys, xs = np.nonzero(f[..., 3] > 128)
        centre.append((xs.mean(), ys.mean()))
        low.append(ys.max())
        blobs.append(_blobs(f))

    # 画像の中で止まっている塊を、コマの組ごとに探す。1組だけ止まって見えた物は、たまたまなので使わない
    still = []
    for i in range(n - 1):
        gap = numbers[i + 1] - numbers[i]
        pairs = []
        # 動画の終わりでは、ネコが画面の同じ所で足踏みをすることがある（歩き出すと画面から出てしまうので）。そのときは、
        # 体が画像の中で止まっていて、いちばん下の足が同じ高さのまま後ろへ動く。この足も「着いている足」として扱う
        hover = abs(centre[i + 1][0] - centre[i][0]) < 3.0 * gap and abs(centre[i + 1][1] - centre[i][1]) < 3.0 * gap
        for p in blobs[i]:
            q = min(blobs[i + 1], key=lambda c: abs(c[0] - p[0]) + abs(c[1] - p[1]), default=None)
            if q is None or abs(q[1] - p[1]) >= 2.0 + 1.5 * gap:
                continue
            on_ground = (low[i] - p[1]) * zoom[i] < 8 and (low[i + 1] - q[1]) * zoom[i + 1] < 8
            if abs(q[0] - p[0]) < 3.0 or (hover and on_ground and abs(q[0] - p[0]) < 12.0 * gap):
                pairs.append((p, q))
        still.append(pairs)

    def lasting(i: int, p: tuple, q: tuple) -> bool:
        before = i > 0 and any(abs(b[0] - p[0]) + abs(b[1] - p[1]) < 1e-3 for _, b in still[i - 1])
        after = i + 1 < n - 1 and any(abs(a[0] - q[0]) + abs(a[1] - q[1]) < 1e-3 for a, _ in still[i + 1])
        return before or after or i in (0, n - 2)

    x, y = np.zeros(n), np.zeros(n)
    planted = np.zeros(n, bool)
    # 最初のコマは、いちばん下の足が面（高さ 0）に着いているとする
    y[0] = (low[0] - centre[0][1]) * zoom[0]
    for i in range(n - 1):
        (cx0, cy0), (cx1, cy1) = centre[i], centre[i + 1]
        z0, z1 = zoom[i], zoom[i + 1]
        pairs = [(p, q) for p, q in still[i] if lasting(i, p, q)]
        if pairs:
            x[i + 1] = x[i] - float(np.median([(q[0] - cx1) * z1 - (p[0] - cx0) * z0 for p, q in pairs]))
            # 足の裏から重心までの高さの変化が、そのまま重心の高さの変化
            y[i + 1] = y[i] + float(np.median([(q[1] - cy1) * z1 - (p[1] - cy0) * z0 for p, q in pairs]))
            if any((low[i] - p[1]) * z0 < 8 for p, _ in pairs):
                planted[i] = True
            if any((low[i + 1] - q[1]) * z1 < 8 for _, q in pairs):
                planted[i + 1] = True
        else:
            z = (z0 + z1) / 2
            x[i + 1] = x[i] + (cx1 - cx0) * z
            y[i + 1] = y[i] - (cy1 - cy0) * z
    return x, y, planted
