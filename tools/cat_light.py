"""ネコの絵に、舞台の光を焼き込む。

生成したネコの動画は、正面からむらなく照らした絵になっている。景色は晴れた昼で、太陽は高く、手前の上から当たる。
そのまま置くと、ネコだけが光って見える（stage_tall で測ると、ネコの白い毛は明るさ 231、景色でいちばん明るい白は 169）。
太陽の向きは舞台ごとに固定なので、実行時には計算せず、絵を実機用に詰めるとき（tools/pack_cat.py）に焼き込む。

1. 明るさと色: ネコの白い毛が、景色の日なたの白と同じ明るさ、同じ色になるように、色ごとに倍率を掛ける。
2. 陰影: 体を、縦に切った断面が丸い物とみなす。各画素が、その列の体の上端から下端までのどこにあるかで面の向きを決め、
   上から手前に当たる太陽で明るさを付ける。背中は明るく、わき腹は中くらい、腹と脚の内側は暗くなる。
3. 鋭さ: 景色は 720p の動画から作った粒で、輪郭がネコの半分ほどしか立っていない。ネコを少しぼかしてそろえる。

数字は stage_tall の画面で測った。舞台を変えたら測り直す。
"""
import cv2
import numpy as np

GAIN = np.array([0.98, 0.93, 0.86], np.float32)   # 青、緑、赤。ネコの白（203,217,236）を、赤寄りを直しつつ約200に。景色の白は約168。
                                                  # ぴったり合わせると暗すぎた（ユーザー、2026-12-20）。白い毛は塀より光をよく返す
SUN = (0.80, 0.60)        # 太陽の向き（上、手前）。高さ約58度で、手前の上から
AMBIENT = 0.70            # 日陰の明るさ（日なたを 1 として）。空と、塀からの照り返し
UNDER = -0.35             # 面の下向きの限度。脚は縦の円柱に近く、真下は向かない
SOFT = 0.8                # ぼかしの幅（画素）
SATURATION = 1.0


def relight(bgra: np.ndarray) -> np.ndarray:
    f = bgra.astype(np.float32)
    alpha = f[..., 3] / 255.0
    solid = alpha > 0.5
    h, w = solid.shape

    # 各画素の、その列で続いている体の上端と下端までの距離
    rows = np.arange(h, dtype=np.float32)[:, None]
    top = np.maximum.accumulate(np.where(solid, -1.0, rows), axis=0)                 # 上にある、いちばん近い透明な行
    bottom = np.minimum.accumulate(np.where(solid, float(h), rows)[::-1], axis=0)[::-1]   # 下にある、いちばん近い透明な行
    along = np.where(solid, (rows - top) / np.maximum(bottom - top, 1.0), 0.5)       # 0 が上端、1 が下端
    up = np.clip(1.0 - 2.0 * along, UNDER, 1.0)
    front = np.sqrt(np.maximum(0.0, 1.0 - up * up))
    lit = np.clip(up * SUN[0] + front * SUN[1], 0.0, 1.0)
    shade = AMBIENT + (1.0 - AMBIENT) * lit
    # 列ごとに決めた値なので、横にむらが出る。体の輪郭の中でならす
    weight = cv2.GaussianBlur(solid.astype(np.float32), (0, 0), 4.0)
    shade = cv2.GaussianBlur(shade * solid, (0, 0), 4.0) / np.maximum(weight, 1e-3)

    rgb = f[..., :3] * GAIN * shade[..., None]
    gray = rgb @ np.array([0.114, 0.587, 0.299], np.float32)
    rgb = gray[..., None] + (rgb - gray[..., None]) * SATURATION

    # 色に不透明度を掛けてからぼかす（透明な所の色が、ふちに混ざらないように）
    pre = np.dstack([rgb * alpha[..., None], alpha])
    pre = cv2.GaussianBlur(pre, (0, 0), SOFT)
    a = pre[..., 3:4]
    out = np.dstack([np.where(a > 1e-3, pre[..., :3] / np.maximum(a, 1e-3), 0.0), a * 255.0])
    return np.clip(out + 0.5, 0, 255).astype(np.uint8)
