"""奥の屋根から来る別のネコの絵をそろえる。

    python tools/pack_visitor.py      # → Assets/DevData/Resources/Visitor/<wait|drop|climb|sit|rise|leave>/

    wait    屋根の上で座って待つ                      cat_5v_sit
    drop    下をのぞき、前足を伸ばし、頭から降りる    動画 cat_5_sitjump の頭 → cat_5_roofjump の空中
    climb   前足を塀に掛けて、体を引き上げ、座る      cat_5p_scramble の後ろ半分 → cat_5p_rise を逆に
    sit     塀の上で座っている                        cat_5p_sit
    rise    座った所から腰を上げる                    cat_5p_rise の頭
    leave   立って一歩出て、頭から塀の裏へ降りる      climb の立ち終わり → cat_5p_rise → cat_5p_jumpdown（rise の後は、頭のつなぎを飛ばす）

- どの絵も、足の着く点（ref）を枠の決まった所に置く。meta.json の cx, cy がその点で、ゲームは、その点を場面の点
  （屋根の縁、塀の角、塀の上）に当てるだけでよい。コマごとの補正はしない。
- 2つの動きのつなぎ目は、姿勢のいちばん近いコマどうしで、足の着く点をそろえてから、間の絵を作る（bridge）。
- 毛の色を変えて、主役とは別のネコにする（橙の毛の所だけを、こげ茶の縞に置き換える。白い毛はそのまま）。
- 主役と同じ光を焼き込む（tools/cat_light.py）。
"""
import json
from pathlib import Path

import cv2
import numpy as np

from cat_light import relight
from frame_morph import between, premultiply, unpremultiply
from video_frames import key_green

ROOT = Path(__file__).resolve().parent.parent
SRC = ROOT / "Assets" / "Generated" / "animation"
PACKED = ROOT / "Assets" / "DevData" / "Resources" / "Visitor"
BASE_MPP = 0.00065
NEAR_MPP = 0.0011        # 塀の上で使う絵の1画素（tools/pack_cat.py と同じ）
FAR_MPP = 0.0022         # 屋根の上で使う絵の1画素。屋根までは塀までの約2.7倍あるので、画面の1画素は約3mm
SIT_TALL = 1.35          # 座ったネコの高さ（足の裏から耳の先）は、立って歩くときの約1.35倍（実物のネコの目安）

# 動画 cat_5_sitjump: 座っている（0）→ 下をのぞく（12）→ 片方の前足を下へ伸ばす（22）。24 より後は拡大されるので使わない
LOOK = (2, 22)
LOOK_FOOT = (290, 305)              # 屋根に着いている後ろ足の先（動画の画面の画素）
# 動画 cat_5_roofjump: 後ろ足で踏み切る（34）→ 空中（36〜45）
FLY = (34, 45)
FLY_FOOT = (394, 278)
FLY_SCALE = ((34, 0.52), (45, 0.43))   # 近づいて大きくなる分を戻す倍率。両耳の間の長さが、上の動画の 47画素になるように測った
BRIDGE = 1                          # 2つの動画の間に作るコマ

# cat_5p_scramble（1秒48コマ）の、使うコマと早回し。ぶら下がっている間（72〜100）は短くする
CLIMB = ((58, 1.3), (72, 3.5), (100, 1.9), (166, 0.0))
# 座らずに去るときのつなぎ。輪郭と色の差がいちばん小さい組を、全部の組から選んだ
CLIMB_TO = 152            # よじ登る絵の、立ち終わったコマ（この後は、しっぽを上げて止まる）
LEAVE_RISE = (13, 23)     # 立ち上がる絵の、上のコマに近いコマと、立ち終わるコマ
LEAVE_DOWN = (4, 58)      # 降りる絵の、使う範囲
LEAVE_SHIFT = 37          # 降りる絵を、足がそろうまで進む向きへずらす（NEAR_MPP の画素）


def brown_tabby(img: np.ndarray) -> np.ndarray:
    """橙の毛を、キジトラ（灰みの茶に、こげ茶の縞）にする。"""
    f = img.astype(np.float32)
    b, g, r = f[..., 0], f[..., 1], f[..., 2]
    lum = 0.114 * b + 0.587 * g + 0.299 * r
    orange = np.clip((r - b) / np.maximum(r, 1) / 0.5, 0, 1)       # 橙の毛は 1、白い毛は 0
    orange = orange * orange * (3 - 2 * orange)
    k = np.clip((lum - 75) / 110, 0, 1.15)[..., None]              # 縞の濃い所 0、地の毛 1
    dark, light = np.array([30, 37, 46], np.float32), np.array([120, 144, 164], np.float32)
    fur = dark + (light - dark) * k
    out = f[..., :3] * (1 - orange[..., None]) + fur * orange[..., None]
    return np.dstack([np.clip(out, 0, 255), f[..., 3]]).astype(np.uint8)


def clip(name: str) -> tuple:
    files = sorted((SRC / name).glob("*.png"))
    return [cv2.imread(str(f), cv2.IMREAD_UNCHANGED) for f in files], json.loads((SRC / name / "meta.json").read_text(encoding="utf-8"))


def video(name: str) -> list:
    cap, out = cv2.VideoCapture(str(ROOT / "data" / "video" / f"{name}.mp4")), []
    while True:
        ok, f = cap.read()
        if not ok:
            return out
        out.append(f)


def place(img: np.ndarray, ref: tuple, scale: float, size: tuple, at: tuple) -> np.ndarray:
    """img の点 ref（左上からの画素）が、大きさ size の枠の点 at に来るように、scale 倍で置く。"""
    pre = premultiply(img)
    if scale < 0.95:
        pre = cv2.GaussianBlur(pre, (0, 0), 0.45 / scale)
    m = np.array([[scale, 0, at[0] - ref[0] * scale], [0, scale, at[1] - ref[1] * scale]], np.float32)
    return unpremultiply(cv2.warpAffine(pre, m, size, flags=cv2.INTER_LINEAR))


def box(img: np.ndarray) -> tuple:
    ys, xs = np.nonzero(img[..., 3] > 128)
    return xs.min(), ys.min(), xs.max(), ys.max()


def front_paw(img: np.ndarray, floor: float) -> float:
    """床に着いている、いちばん前の足の先の横位置。"""
    band = img[max(0, int(floor) - 10):int(floor) + 1, :, 3] > 128
    return float(np.nonzero(band.any(axis=0))[0].max())


def bridge(a: np.ndarray, b: np.ndarray, count: int) -> list:
    """a と b の間の絵を count 枚。

    2枚は別の動画の絵で、毛の模様が合わない。模様で動きを探す frame_morph.morph では対応が取れず、途中で絵が入れ替わる。
    ここでは体の形（ぼかした不透明度と明るさ）だけで動きを探し、形を寄せながら、模様は溶かす。
    """
    pa, pb = premultiply(a), premultiply(b)

    def shape(f):
        gray = f[..., 0] * 0.114 + f[..., 1] * 0.587 + f[..., 2] * 0.299
        return cv2.GaussianBlur(f[..., 3] * 0.7 + gray * 0.3, (0, 0), 5.0).astype(np.uint8)

    dis = cv2.DISOpticalFlow_create(cv2.DISOPTICAL_FLOW_PRESET_MEDIUM)
    ab = cv2.GaussianBlur(dis.calc(shape(pa), shape(pb), None), (0, 0), 6.0)
    ba = cv2.GaussianBlur(dis.calc(shape(pb), shape(pa), None), (0, 0), 6.0)
    ys, xs = np.mgrid[0:a.shape[0], 0:a.shape[1]].astype(np.float32)
    out = []
    for i in range(1, count + 1):
        t = i / (count + 1)
        wa = cv2.remap(pa, xs - ab[..., 0] * t, ys - ab[..., 1] * t, cv2.INTER_LINEAR, borderValue=0)
        wb = cv2.remap(pb, xs - ba[..., 0] * (1 - t), ys - ba[..., 1] * (1 - t), cv2.INTER_LINEAR, borderValue=0)
        k = t * t * (3 - 2 * t)
        out.append(unpremultiply(wa * (1 - k) + wb * k))
    return out


def write(name: str, frames: list, at: tuple, mpp: float, fps: float, air: int = 0, stood: int = 0) -> None:
    """air は足が面を離れるコマ、stood は立っている姿勢のコマ（よじ登る絵では立ち終わる所、去る絵では、座った所から立つ絵が続く所）。"""
    boxes = np.array([box(f) for f in frames])
    x0, y0 = np.maximum(boxes[:, :2].min(axis=0) - 3, 0)
    x1, y1 = boxes[:, 2:].max(axis=0) + 4
    out = PACKED / name
    out.mkdir(parents=True, exist_ok=True)
    keep = {f"{i:03d}.png" for i in range(1, len(frames) + 1)}
    for old in out.glob("*.png"):                 # Unity の .meta を残すため、フォルダは消さずに中身を入れ替える
        if old.name not in keep:
            old.unlink()
            Path(str(old) + ".meta").unlink(missing_ok=True)
    for i, f in enumerate(frames, 1):
        cv2.imwrite(str(out / f"{i:03d}.png"), relight(brown_tabby(f[y0:y1, x0:x1])))
    meta = {"cx": float(at[0] - x0), "cy": float(y1 - at[1]), "fps": fps, "mpp_scale": mpp / BASE_MPP, "duration": len(frames) / fps,
            "air_from": air / max(1, len(frames) - 1), "air_to": stood / max(1, len(frames) - 1)}
    (out / "meta.json").write_text(json.dumps(meta), encoding="utf-8")
    print(f"{name:6s} {len(frames):3d} 枚  {meta['duration']:.2f} 秒  枠 {x1 - x0}x{y1 - y0}")


def on_roof() -> None:
    walk, walk_meta = clip("cat_5p_walk")
    tall = lambda f: box(f)[3] - box(f)[1]
    height = SIT_TALL * float(np.mean([tall(f) for f in walk[::8]])) * walk_meta["mpp_scale"] * BASE_MPP     # 座った高さ（m）
    sits, _ = clip("cat_5v_sit")
    look = [key_green(f) for f in video("cat_5_sitjump")[:LOOK[1] + 1]]
    fly = [key_green(f) for f in video("cat_5_roofjump")[:FLY[1] + 1]]
    size, at = (420, 420), (170, 230)

    k_look = height / tall(look[0]) / FAR_MPP
    # 待つ絵は、降りる絵の最初のコマと同じ姿勢。輪郭の左下をそろえる
    k_sit = height / float(np.mean([tall(f) for f in sits[::8]])) / FAR_MPP
    b0, s0 = box(look[LOOK[0]]), box(sits[0])
    off = ((LOOK_FOOT[0] - b0[0]) * k_look / k_sit, (b0[3] - LOOK_FOOT[1]) * k_look / k_sit)
    write("wait", [place(f, (s0[0] + off[0], s0[3] - off[1]), k_sit, size, at) for f in sits], at, FAR_MPP, 24)

    frames = [place(look[i], LOOK_FOOT, k_look, size, at) for i in range(LOOK[0], LOOK[1] + 1)]
    flying, base = [], None
    for i in range(FLY[0], FLY[1] + 1):
        k = float(np.interp(i, *zip(*FLY_SCALE))) * k_look
        ys, xs = np.nonzero(fly[i][..., 3] > 128)
        centre = np.array([xs.mean(), ys.mean()]) * k
        if base is None:
            base = centre - np.array(FLY_FOOT) * k
        # 空中の道すじはゲームが重力で決める。絵の中では、体の重心を踏み切ったときの所に止めておく
        flying.append(place(fly[i], tuple((centre - base) / k), k, size, at))
    frames += bridge(frames[-1], flying[0], BRIDGE) + flying
    air = (LOOK[1] - LOOK[0] + 1 + BRIDGE) * 2
    frames = [unpremultiply(f) for f in between([premultiply(f) for f in frames], 2, False)]
    write("drop", frames, at, FAR_MPP, 48, air)


def on_wall() -> None:
    size, at = (1250, 1020), (550, 520)       # 塀の上端より 55cm 以上下は、塀に隠れるので切る

    def lay(frame, meta, ref):
        """ref は絵の左下からの画素。"""
        return place(frame, (ref[0], frame.shape[0] - 1 - ref[1]), meta["mpp_scale"] * BASE_MPP / NEAR_MPP, size, at)

    # よじ登る。塀の角を at に置く
    up, meta = clip("cat_5p_scramble")
    corner = np.array(meta["anchor_px"]).reshape(-1, 6)[:, 2:4]
    picks, t = [], float(CLIMB[0][0])
    while t < CLIMB[-1][0]:
        picks.append(int(round(t)))
        t += next(s for (a, s), (b, _) in zip(CLIMB, CLIMB[1:]) if a <= t < b)
    climb = [lay(up[i], meta, corner[i]) for i in picks]

    # 座っている絵は、よじ登った最後のコマと、前足の先をそろえて置く
    sits, meta = clip("cat_5p_sit")
    floor = meta["floor_px"]
    paw = front_paw(sits[0], sits[0].shape[0] - 1 - floor)
    land = front_paw(climb[-1], at[1]) - at[0]
    k = meta["mpp_scale"] * BASE_MPP / NEAR_MPP
    ref = (paw - land / k, floor)
    sits = [lay(f, meta, ref) for f in sits]
    up_to = min(range(len(picks)), key=lambda n: abs(picks[n] - CLIMB_TO))
    rise, meta = clip("cat_5p_rise")
    paw = front_paw(rise[0], rise[0].shape[0] - 1 - meta["floor_px"])
    rise = [lay(f, meta, (paw - land / k, meta["floor_px"])) for f in rise[:LEAVE_RISE[1] + 1]]
    stand = bridge(climb[up_to], rise[LEAVE_RISE[0]], 4)
    # 座るのは、立ち上がる絵を逆にたどる（その最初のコマは、座っている絵の最初のコマと同じ）
    seat = between([premultiply(f) for f in rise[LEAVE_RISE[0]::-1]], 2, False)
    write("climb", climb[:up_to + 1] + stand + [unpremultiply(f) for f in seat], at, NEAR_MPP, 48, 0, up_to)
    write("sit", sits, at, NEAR_MPP, 12)

    # 去る。立ち上がり、一歩出て頭を下げ、塀の裏へ頭から降りる。頭が大きく動く所は、間の絵を作れない（ちぎれる）ので、
    # 動画にある動きを通り、間の絵は姿勢の近いコマの間だけに作る
    down, meta = clip("cat_5p_jumpdown")
    marks = np.array(meta["anchor_px"]).reshape(-1, 6)[:, :2]
    a, b = LEAVE_DOWN
    shift = LEAVE_SHIFT / (meta["mpp_scale"] * BASE_MPP / NEAR_MPP)
    down = [lay(down[i], meta, (marks[i][0] - shift, marks[i][1])) for i in range(a, b + 1)]
    write("rise", rise[:LEAVE_RISE[0]], at, NEAR_MPP, 48)
    onward = rise[LEAVE_RISE[0]:] + bridge(rise[-1], down[0], 4) + down
    write("leave", stand + onward, at, NEAR_MPP, 48, len(stand) + len(onward) - len(down) + (38 - a), len(stand))


if __name__ == "__main__":
    on_roof()
    on_wall()
