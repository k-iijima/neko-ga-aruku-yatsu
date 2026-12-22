"""寝そべる動画の、最初の1コマを作る。緑の背景に青い塀の面を描き、その上端にネコを置く。

    python tools/lie_stage.py            # → tools/refs/cat_5_lie_first.png（座った姿）
    python tools/lie_stage.py lying      # → tools/refs/cat_5_lying_first.png（寝そべった姿。cat_5_lie.mp4 が要る）
    python tools/lie_stage.py asleep     # → tools/refs/cat_5_asleep_first.png（丸まって寝た姿。cat_5_curl.mp4 が要る）

寝そべったネコは、しっぽを塀の手前の面に垂らす。床の見えない緑の背景では、垂らす先がない。塀の手前の面を青で描いて
おくと、上端が「塀の上」、青い面が「しっぽの垂れる所」になる。青は緑と一緒に抜く（tools/lie_clip.py）。
座った姿は cat_5_sit のコマ（tools/refs/cat_5_sit_first.png）で、垂れたしっぽ（約25cm）が画面に入るように縮めて置く。

寝そべった姿は cat_5_lie の最後のコマ。この動画は、寝そべる途中でカットが入り、ネコが約1.57倍に拡大した（頭の大きさで
測った）。そのままでは、起き上がったときに頭が画面から出るので、縮めて、塀の上端を下げて置き直す。

丸まって寝た姿は cat_5_curl の最後のコマ。塀の上端も大きさも動いていないので、抜いて、同じ所に置き直すだけ
（動画の圧縮で付いた色むらを、平らな緑と青に戻す）。
"""
from pathlib import Path

import cv2
import numpy as np

import sys

from climb_clip import key_wall
from sit_clip import front_paw
from video_frames import key_green

ROOT = Path(__file__).resolve().parent.parent
SCALE = 0.55              # 座った絵を縮める割合（1画素が約1.3mm になる）
TOP = 360                 # 塀の上端（画素、上から）。前足の着く線をここに置く
PAW_X = 760               # 前足の先を置く所（画素、左から）。右に、前足を伸ばす分を空ける
GREEN, BLUE = (0, 200, 0), (30, 60, 220)      # RGB。tools/climb_stage.py と同じ色
LYING_SCALE = 0.75        # 寝そべった絵を縮める割合（1画素が約1.1mm になる）
LYING_TOP = 430           # 寝そべった絵の、塀の上端
LYING_SHIFT = 190         # 寝そべった絵を右へずらす量（縮めた後の画素）。左に、しっぽの振れる分を空ける


def stage(top: int) -> np.ndarray:
    img = np.empty((720, 1280, 3), np.float32)
    img[:] = GREEN[::-1]
    img[top:] = BLUE[::-1]
    return img


def lying() -> None:
    cap = cv2.VideoCapture(str(ROOT / "data" / "video" / "cat_5_lie.mp4"))
    cap.set(cv2.CAP_PROP_POS_FRAMES, cap.get(cv2.CAP_PROP_FRAME_COUNT) - 1)
    ok, frame = cap.read()
    assert ok, "cat_5_lie.mp4 の最後のコマが読めない"
    cat = cv2.resize(key_wall(frame), None, fx=LYING_SCALE, fy=LYING_SCALE, interpolation=cv2.INTER_AREA)
    img = stage(LYING_TOP)
    oy = int(round(LYING_TOP - TOP * LYING_SCALE))
    h, w = cat.shape[:2]
    a = cat[..., 3:4].astype(np.float32) / 255.0
    view = img[oy:oy + h, LYING_SHIFT:LYING_SHIFT + w]
    view[:] = (cat[..., :3] * a + view * (1 - a[:view.shape[0], :view.shape[1]]))[:view.shape[0], :view.shape[1]]
    out = ROOT / "tools" / "refs" / "cat_5_lying_first.png"
    cv2.imwrite(str(out), img.astype(np.uint8))
    print(out.name, f"塀の上端 y={LYING_TOP}")


def asleep() -> None:
    cap = cv2.VideoCapture(str(ROOT / "data" / "video" / "cat_5_curl.mp4"))
    cap.set(cv2.CAP_PROP_POS_FRAMES, cap.get(cv2.CAP_PROP_FRAME_COUNT) - 1)
    ok, frame = cap.read()
    assert ok, "cat_5_curl.mp4 の最後のコマが読めない"
    cat = key_wall(frame)
    a = cat[..., 3:4].astype(np.float32) / 255.0
    out = ROOT / "tools" / "refs" / "cat_5_asleep_first.png"
    cv2.imwrite(str(out), (cat[..., :3] * a + stage(LYING_TOP) * (1 - a)).astype(np.uint8))
    print(out.name, f"塀の上端 y={LYING_TOP}")


def main() -> None:
    if "lying" in sys.argv[1:]:
        lying()
        return
    if "asleep" in sys.argv[1:]:
        asleep()
        return
    cat = key_green(cv2.imread(str(ROOT / "tools" / "refs" / "cat_5_sit_first.png")))
    px, py = front_paw(cat[..., 3] > 128)
    cat = cv2.resize(cat, None, fx=SCALE, fy=SCALE, interpolation=cv2.INTER_AREA)
    img = stage(TOP)
    ox, oy = int(round(PAW_X - px * SCALE)), int(round(TOP - py * SCALE))
    h, w = cat.shape[:2]
    a = cat[..., 3:4].astype(np.float32) / 255.0
    img[oy:oy + h, ox:ox + w] = cat[..., :3] * a + img[oy:oy + h, ox:ox + w] * (1 - a)
    out = ROOT / "tools" / "refs" / "cat_5_lie_first.png"
    cv2.imwrite(str(out), img.astype(np.uint8))
    print(out.name, f"塀の上端 y={TOP}、前足の先 x={PAW_X}、1画素 約{0.00065 * 1.519 / 1.37 / SCALE * 1000:.2f}mm")


if __name__ == "__main__":
    main()
