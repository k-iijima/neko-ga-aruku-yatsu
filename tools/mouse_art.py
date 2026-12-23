"""試作用のネズミの絵を描く（生成サービスは使わない）。

楕円体を重ねて高さの面を作り、その傾きに上からの光を当て、毛並みのむらを足す。実写ではないので、遊びが決まったら差し替える。
大きさはクマネズミ（頭から尻まで約16cm、尾 約18cm。成獣は 15〜24cm。塀や電線の上を歩く種類）。
出力: Assets/DevData/Resources/Mouse/<種類>/<動き>_<番号>.png と meta.json（足元の点と、1画素の長さ）、木の実、得点の数字。
種類ごとの大きさは、描く側（MouseArt）が決める。
使い方: python tools/mouse_art.py [確認用の一覧の出力先]
"""
import json
import multiprocessing
import pathlib
import sys

import cv2
import numpy as np

OUT = pathlib.Path(__file__).parent.parent / "Assets/DevData/Resources/Mouse"
SCALE = 1.25                 # 下の寸法（cm）を、実際の大きさにする倍率
PPC = 18                     # 1cm あたりの画素（画面では約11画素）
FINE = 2                     # この倍率で描いて縮める
W, H = 36.0, 14.0            # 絵の範囲（cm）
CX, FLOOR = 21.0, 1.0        # 足元の点（左端から、下端から。cm）
FUR, BELLY = np.array([0.66, 0.53, 0.40]), np.array([0.90, 0.86, 0.78])
SKIN, EAR = np.array([0.86, 0.64, 0.58]), np.array([0.74, 0.55, 0.48])

# 種類ごとの、毛、腹、肌、耳、目の色
COATS = {
    "roof": (FUR, BELLY, SKIN, EAR, (0.05, 0.04, 0.04)),
    "house": (np.array([0.84, 0.79, 0.73]), np.array([0.86, 0.84, 0.80]), np.array([0.90, 0.68, 0.64]), np.array([0.78, 0.60, 0.56]), (0.05, 0.04, 0.04)),
    "white": (np.array([1.02, 1.00, 0.96]), np.array([1.05, 1.03, 1.00]), np.array([0.98, 0.74, 0.72]), np.array([0.94, 0.72, 0.70]), (0.55, 0.06, 0.10)),
    # アカネズミは、橙がかった茶で腹が白く、目と耳が大きい。ドブネズミは、灰がかった茶で、耳が小さい
    "wood": (np.array([0.80, 0.56, 0.36]), np.array([1.02, 1.00, 0.95]), np.array([0.92, 0.70, 0.64]), np.array([0.80, 0.56, 0.46]), (0.04, 0.03, 0.03)),
    "brown": (np.array([0.50, 0.42, 0.34]), np.array([0.72, 0.68, 0.61]), np.array([0.80, 0.60, 0.54]), np.array([0.62, 0.47, 0.41]), (0.04, 0.03, 0.03)),
}
EYE = COATS["roof"][4]
SHAPES = {"wood": (1.22, 1.30), "brown": (0.72, 0.85)}      # 耳と目の大きさ（クマネズミを 1 として）
EARS, EYES = 1.0, 1.0

n = PPC * FINE
gy, gx = np.mgrid[0:int(H * n), 0:int(W * n)].astype(np.float32)
X, Y = (gx + 0.5) / n - CX, H - (gy + 0.5) / n - FLOOR
rng = np.random.default_rng(4)


def noise(sx, sy):
    a = cv2.GaussianBlur(rng.standard_normal(X.shape).astype(np.float32), (0, 0), sx * n, sigmaY=sy * n)
    return a / a.std()


HAIR = 0.65 * noise(0.16, 0.035) + 0.35 * noise(0.5, 0.25)      # 体に沿って寝た毛
EDGE = noise(0.05, 0.05)                                        # 輪郭の毛羽


def ball(x, y, rx, ry, turn=0.0, depth=None, z=0.0):
    c, s = np.cos(np.radians(turn)), np.sin(np.radians(turn))
    u, v = ((X - x) * c + (Y - y) * s) / rx, (-(X - x) * s + (Y - y) * c) / ry
    q = u * u + v * v
    return q, z + (depth or min(rx, ry)) * np.sqrt(np.clip(1 - q, 0, 1))


class Canvas:
    def __init__(self):
        self.rgb = np.zeros((*X.shape, 3), np.float32)
        self.a = np.zeros(X.shape, np.float32)

    def put(self, colour, alpha):
        alpha = np.clip(alpha, 0, 1)
        out = alpha + self.a * (1 - alpha)
        self.rgb = (colour * alpha[..., None] + self.rgb * (self.a * (1 - alpha))[..., None]) / np.maximum(out, 1e-4)[..., None]
        self.a = out

    @staticmethod
    def shade(h):
        gyy, gxx = np.gradient(cv2.GaussianBlur(h, (0, 0), 0.12 * n), 1 / n)
        k = np.sqrt(gxx * gxx + gyy * gyy + 1)
        up, front = gyy / k, 1 / k              # 画像の行は下向きなので、傾きの符号はそのまま上向きの法線
        return 0.42 + 0.62 * np.clip(0.80 * up + 0.42 * front - 0.10 * gxx / k * -1, -0.3, 1)

    def fur(self, parts, dim=1.0, belly=True):
        """毛の生えた塊。parts は ball の引数の並び。"""
        k, total, inside = 0.35, 0.0, np.full(X.shape, 9.0, np.float32)
        for p in parts:
            q, h = ball(*p)
            total = total + np.exp(np.where(q < 1, h, -3) / k)
            inside = np.minimum(inside, (np.sqrt(q) - 1) * min(p[2], p[3]))
        h = k * np.log(total)
        lit = self.shade(h)
        base = FUR[None, None] * np.ones((*X.shape, 1))
        if belly:
            under = np.clip((1.9 - Y) / 1.6, 0, 1)[..., None] * 0.55
            base = base * (1 - under) + BELLY * under
        colour = base * (lit * (1 + 0.13 * HAIR) * dim)[..., None]
        self.put(colour, 0.5 - (inside + 0.045 * EDGE) * n / 2.5)

    def skin(self, x, y, rx, ry, turn=0.0, colour=SKIN, dim=1.0):
        q, h = ball(x, y, rx, ry, turn)
        self.put(colour * (self.shade(h) * dim)[..., None], (1 - np.sqrt(q)) * min(rx, ry) * n / 1.5 + 0.5)

    def line(self, points, r0, r1, colour=SKIN, dim=0.85):
        """尾や脚。points をなめらかにつないだ、先細りの線。"""
        p = np.array(points, np.float32)
        t = np.linspace(0, 1, 90)
        if len(p) > 2:
            fit = np.polyfit(np.linspace(0, 1, len(p)), p, min(3, len(p) - 1))
            c = np.stack([np.polyval(fit[:, 0], t), np.polyval(fit[:, 1], t)], 1)
        else:
            c = p[0] + (p[1] - p[0]) * t[:, None]
        best, across = np.full(X.shape, -9.0, np.float32), np.zeros(X.shape, np.float32)
        for (x, y), k in zip(c, t):
            r = r0 + (r1 - r0) * k
            # 線のまわりだけを計算する（絵の全体で計算すると、1枚に何秒もかかる）
            i0, i1 = [int(np.clip((H - FLOOR - y + s * (r + 0.3)) * n, 0, X.shape[0])) for s in (-1, 1)]
            j0, j1 = [int(np.clip((CX + x + s * (r + 0.3)) * n, 0, X.shape[1])) for s in (-1, 1)]
            w = np.s_[i0:i1, j0:j1]
            d = r - np.hypot(X[w] - x, Y[w] - y)
            across[w] = np.where(d > best[w], (Y[w] - y) / r, across[w])
            best[w] = np.maximum(best[w], d)
        self.put(np.asarray(colour) * ((0.72 + 0.30 * np.clip(across, -1, 1)) * dim)[..., None], best * n / 1.5 + 0.5)

    def eye(self, x, y, r=0.44):
        dark, r = np.array(EYE), r * EYES
        self.put(dark[None, None] * np.ones((*X.shape, 1)), (r - np.hypot((X - x) / 1.05, Y - y)) * n / 1.5 + 0.5)
        self.put(np.ones((*X.shape, 3)) * 0.92, (r * 0.28 - np.hypot(X - x - r * 0.15, Y - y - r * 0.42)) * n / 1.5 + 0.5)

    def head(self, x, y, turn, ear=0.0, wide=1.0):
        """横を向いた頭。(x, y) は頭の真ん中、turn は鼻先の上げ下げ（度）。"""
        c, s = np.cos(np.radians(turn)), np.sin(np.radians(turn))
        wide, tall = wide * EARS, EARS
        at = lambda u, v: (x + u * c - v * s, y + u * s + v * c)
        self.skin(*at(-1.0, 1.75 + ear), 0.95 * wide, 1.20 * tall, turn + 18, EAR, 0.72)
        self.fur([(*at(0, 0), 2.15, 1.62, turn), (*at(1.75, -0.42), 1.55, 0.92, turn - 12)])
        self.skin(*at(-0.75, 1.45 + ear), 1.02 * wide, 1.22 * tall, turn + 12, EAR, 1.05)
        self.skin(*at(-0.62, 1.32 + ear), 0.66 * wide, 0.86 * tall, turn + 12, SKIN, 1.12)
        self.eye(*at(1.05, 0.42))
        self.skin(*at(3.22, -0.62), 0.24, 0.20, 0, SKIN, 0.95)
        for v in (0.55, 0.0, -0.6):
            a, b = at(2.5, -0.65), at(3.9, -0.75 + v * 1.7)
            self.line([a, b], 0.035, 0.012, (0.85, 0.83, 0.80), 0.9)

    def image(self):
        # 縁の外にも毛の色を入れておく（縮めて描くとき、縁が黒ずまない）
        rgb = np.where(self.a[..., None] > 0.02, self.rgb, FUR * 0.8)
        px = np.dstack([np.clip(rgb, 0, 1)[..., ::-1], self.a]).astype(np.float32)
        out = cv2.resize(px, None, fx=1 / FINE, fy=1 / FINE, interpolation=cv2.INTER_AREA)
        return (np.clip(out, 0, 1) * 255 + 0.5).astype(np.uint8)


def nibble(i):
    """背を丸めて、前足に持った実をかじる。頭が細かく上下する。"""
    c, d = Canvas(), (0.0, -0.16, 0.05, -0.10)[i]
    c.line([(-4.6, 1.0), (-8, 0.35), (-12, 0.7), (-16.5, 0.35)], 0.42, 0.13)
    c.fur([(-2.2, 3.0, 3.5, 2.95, 12), (1.0, 3.35, 2.9, 2.5, -8), (2.6, 3.5, 1.9, 1.8)])
    c.head(4.0, 3.85 + d, -24, ear=-0.12)
    c.fur([(-0.9, 1.7, 2.1, 1.75, 20, 1.6, 1.2)], 0.98)
    c.skin(0.9, 0.36, 1.75, 0.36, 2)
    c.line([(3.0, 2.3), (4.4, 1.55), (5.4, 1.95 + d)], 0.42, 0.24, FUR, 1.0)
    c.skin(5.45, 1.98 + d, 0.34, 0.26)
    return c


def listen(i):
    """食べるのをやめて、頭を上げ、耳を立てる。もうすぐ振り返るという予兆。"""
    c, d = Canvas(), (0.0, 0.08)[i]
    c.line([(-4.4, 1.0), (-8, 0.35), (-12, 0.7), (-16.5, 0.35)], 0.42, 0.13)
    c.fur([(-1.9, 2.95, 3.3, 2.9, 18), (1.0, 4.2, 2.6, 2.6, 30), (2.3, 5.5, 1.8, 1.9)])
    c.head(3.4, 7.0 + d, 6, ear=0.28)
    c.fur([(-0.7, 1.7, 2.1, 1.75, 20, 1.6, 1.2)], 0.98)
    c.skin(1.0, 0.36, 1.75, 0.36, 2)
    c.line([(2.4, 3.9), (3.6, 3.1), (4.3, 3.3)], 0.42, 0.24, FUR, 1.0)
    c.skin(4.4, 3.34, 0.34, 0.26)
    return c


def watch(i):
    """後ろ足で立って、こちらを見る。背が高くなるので、小さくても分かる。"""
    c, d = Canvas(), (0.0, 0.10)[i]
    c.line([(-2.6, 0.9), (-6, 0.35), (-10, 0.6), (-14.5, 0.35)], 0.42, 0.13)
    c.fur([(-0.6, 2.7, 2.9, 2.65, 30), (0.3, 5.2, 2.15, 2.9, -6), (0.9, 7.4, 1.65, 1.9)])
    # 白っぽい腹が見える
    q, h = ball(1.35, 4.9, 1.15, 2.9, -6)
    c.put(BELLY * (c.shade(h) * (1 + 0.10 * HAIR))[..., None], np.clip((1 - q) * 1.6, 0, 0.85) * (c.a > 0.5))
    c.head(1.6, 9.35 + d, -2, ear=0.35, wide=1.1)
    c.fur([(0.1, 1.6, 1.95, 1.6, 20, 1.6, 1.2)], 0.98)
    c.skin(1.5, 0.36, 1.75, 0.36, 2)
    for x, y in ((2.0, 5.6), (1.7, 5.9)):
        c.line([(x - 0.9, y + 0.5), (x + 0.3, y - 0.35), (x + 0.95, y - 0.55)], 0.42, 0.24, FUR, 1.0)
        c.skin(x + 1.0, y - 0.62, 0.32, 0.25)
    return c


def run(i):
    """体を低く伸ばして走る。6コマで1周。"""
    c, a = Canvas(), 2 * np.pi * i / 6
    bob, stretch = 0.25 * np.sin(a), 0.55 * np.cos(a)
    y = 2.75 + bob
    c.line([(-5.6 - stretch, y - 0.3), (-9, y + 0.5), (-13, y + 0.2), (-17, y - 0.9 + 0.5 * np.sin(a))], 0.42, 0.13)
    for far in (True, False):
        k, dim = (0.5 if far else 0.0), (0.62 if far else 1.0)
        fore, hind = np.sin(a + k), np.sin(a + np.pi * 0.75 + k)
        lift = lambda s: 0.35 + 0.75 * max(0.0, s)
        fx, hx = 3.0 + 2.4 * fore, -3.0 + 2.8 * hind
        c.line([(-3.2, y - 0.3), (-3.6 + 1.2 * hind, 1.5), (hx, lift(np.cos(a + np.pi * 0.75 + k)))], 0.75, 0.30, FUR, 0.9 * dim)
        c.skin(hx + 0.6, lift(np.cos(a + np.pi * 0.75 + k)) - 0.05, 0.95, 0.27, 8 * hind, SKIN, dim)
        c.line([(2.5, y - 0.6), (2.7 + 1.0 * fore, 1.3), (fx, lift(np.cos(a + k)))], 0.50, 0.22, FUR, 0.9 * dim)
        c.skin(fx + 0.3, lift(np.cos(a + k)) - 0.05, 0.50, 0.22, 0, SKIN, dim)
        if far:
            c.fur([(-2.9 - stretch * 0.6, y + 0.1, 3.0, 2.25, 5), (0.3, y + 0.35, 3.1, 2.05), (3.2 + stretch * 0.4, y + 0.3, 2.0, 1.6)])
    c.head(5.3 + stretch * 0.5, y + 0.55, -6, ear=-0.25, wide=0.9)
    return c


def held(i):
    """前足の下で、平たく伏せる。尾だけがうねる。"""
    c, w = Canvas(), (0.0, 1.0, 0.0, -1.0)[i]
    c.line([(-4.6, 1.0), (-8, 1.0 + 1.1 * w), (-11.5, 1.0 - 0.9 * w), (-15.5, 0.9 + 1.2 * w)], 0.42, 0.13)
    c.fur([(-2.4, 1.75, 3.2, 1.75, 4), (0.8, 1.7, 3.0, 1.6), (3.0, 1.6, 1.8, 1.35)])
    c.head(4.7, 1.75 + 0.08 * w, -4, ear=-0.45, wide=0.95)
    c.skin(-1.2 - 0.25 * w, 0.34, 1.5, 0.32, 0)
    c.skin(3.9 + 0.25 * w, 0.30, 0.75, 0.24, 0)
    return c


POSES = {"nibble": (nibble, 4), "listen": (listen, 2), "watch": (watch, 2), "run": (run, 6), "held": (held, 4)}


def nut():
    """どんぐり。食べるほど小さく描くので、別の絵にする。"""
    m = 96
    y, x = np.mgrid[0:m, 0:m].astype(np.float32)
    x, y = (x + 0.5) / m * 2 - 1, 1 - (y + 0.5) / m * 2
    body = np.sqrt((x / 0.62) ** 2 + ((y + 0.12) / 0.78) ** 2)
    cap = np.maximum(np.sqrt((x / 0.72) ** 2 + ((y - 0.42) / 0.42) ** 2), (0.30 - y) * 4 + 1)
    light = 0.62 + 0.5 * np.clip(0.5 * y - 0.35 * x + 0.35, 0, 1)
    rgb = np.where((cap < 1)[..., None], np.array([0.46, 0.34, 0.22]) * (1 + 0.15 * np.sin(x * 34) * np.sin(y * 34))[..., None], np.array([0.78, 0.50, 0.22]))
    a = np.clip((1 - np.minimum(body, cap)) * 14, 0, 1)
    return (np.clip(np.dstack([(rgb * light[..., None])[..., ::-1], a]), 0, 1) * 255).astype(np.uint8)


def digit(text):
    """得点の数字。金色に、濃いふち。書体のファイルは使わない（OpenCV の線の字を太くする）。"""
    h, w, face, scale = 256, 200, cv2.FONT_HERSHEY_DUPLEX, 7.0
    (tw, th), _ = cv2.getTextSize(text, face, scale, 26)
    at = ((w - tw) // 2, (h + th) // 2)
    edge, core = np.zeros((h, w), np.uint8), np.zeros((h, w), np.uint8)
    cv2.putText(edge, text, at, face, scale, 255, 58, cv2.LINE_AA)
    cv2.putText(core, text, at, face, scale, 255, 30, cv2.LINE_AA)
    t = np.linspace(0, 1, h)[:, None, None]
    gold = np.array([1.0, 0.95, 0.55]) * (1 - t) + np.array([1.0, 0.62, 0.10]) * t
    k = core[..., None] / 255.0
    rgb = gold * k + np.array([0.28, 0.08, 0.02]) * (1 - k)
    return (np.clip(np.dstack([rgb[..., ::-1], edge / 255.0]), 0, 1) * 255).astype(np.uint8)


def job(args):
    global FUR, BELLY, SKIN, EAR, EYE, EARS, EYES
    kind, name, i = args
    FUR, BELLY, SKIN, EAR, EYE = COATS[kind]
    EARS, EYES = SHAPES.get(kind, (1.0, 1.0))
    Canvas.skin.__defaults__ = (0.0, SKIN, 1.0)
    Canvas.line.__defaults__ = (SKIN, 0.85)
    px = POSES[name][0](i).image()
    cv2.imwrite(str(OUT / kind / f"{name}_{i}.png"), px)
    return px


def main():
    for kind in COATS:
        (OUT / kind).mkdir(parents=True, exist_ok=True)
    jobs = [(kind, name, i) for kind in COATS for name, (_, count) in POSES.items() for i in range(count)]
    with multiprocessing.Pool() as pool:
        images = dict(zip(jobs, pool.map(job, jobs)))
    cv2.imwrite(str(OUT / "nut.png"), nut())
    for i in range(10):
        cv2.imwrite(str(OUT / f"digit_{i}.png"), digit(str(i)))
    cv2.imwrite(str(OUT / "digit_plus.png"), digit("+"))
    (OUT / "meta.json").write_text(json.dumps({"mpp": 0.01 * SCALE / PPC, "cx": CX / W, "floor": FLOOR / H}))
    if len(sys.argv) > 1:
        back = np.array([150, 165, 170], np.float32)
        flat = lambda p: p[..., :3] * (p[..., 3:] / 255.0) + back * (1 - p[..., 3:] / 255.0)
        rows = [np.hstack([flat(images[kind, name, 0]) for name in POSES]) for kind in COATS]
        cv2.imwrite(sys.argv[1], np.vstack(rows).astype(np.uint8))
    print(f"{OUT}: ネズミ {len(jobs)} 枚、木の実、数字")


if __name__ == "__main__":
    main()
