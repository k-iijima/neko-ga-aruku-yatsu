"""止まっている間の仕草（座る、座っている、顔を洗う、つつく、立つ）の連番を作る。

    python tools/sit_clip.py        # → Assets/Generated/animation/cat_5p_{sitdown,sit,wash,poke,rise}

元の動画は4本（tools/video_catalog.json）。cat_5_sit は、立った絵から始めて、腰を下ろし、座ったまま まわりを見る。
cat_5_wash、cat_5_poke、cat_5_rise は、cat_5_sit の座ったコマ（SEAT）を最初の1コマにして作ったので、座った姿勢がつながる。

    sitdown  cat_5_sit の、立っている所から座り終わるまで
    sit      cat_5_sit の、座っている間。ゲームでは、端まで行ったら逆向きに戻してくり返す
    wash     cat_5_wash の全部（前足をなめ、耳の後ろから鼻へ拭う。2回）
    poke     cat_5_poke の全部（前の小さな物を、前足で2回つつき、間を置いてもう1回）
    rise     cat_5_rise の、座っている所から四つ足で立つまで

生成した動画は、途中でネコを拡大する（座る間に 1.36倍、立つ間に 1.36 → 1.51倍）。コマごとの倍率は、胴（輪郭からしっぽと
脚を削った塊）の面積から取る（tools/climb_clip.py と同じ）。座った姿勢でも、立った高さに対する座高が 1.24倍になり、
実物の比（1.25〜1.35）と合う。位置は、地面に着いたままの前足を基準にそろえる。つつく動画は、
大きさも後ろ足の位置も変わらない（測って1画素以内）ので、最初の1コマに合わせて置くだけ。5つの動きは同じ枠に置くので、切り替えても
絵が動かない。座った腰としっぽは、前足の着く線より約1.7cm 下に写る（meta の floor_px。ゲームでは、その分だけ絵を下げる）。
"""
import json
from pathlib import Path

import cv2
import numpy as np

from climb_clip import torso_size
from pose_fit import shift_to, warp
from video_frames import back_height, key_green
import clip_links

ROOT = Path(__file__).resolve().parent.parent
ANIM = ROOT / "Assets" / "Generated" / "animation"
BASE_MPP = 0.00065
FPS = 24
SEAT = 62                 # cat_5_sit のこのコマを、cat_5_wash と cat_5_rise の最初の1コマにした
SIT_FROM, SIT_TO = 18, 60 # sitdown に使う範囲。動画の頭の1歩（コマ 0〜17）は使わない。始めは、歩きの姿勢に近いコマを SIT_FROM から 6コマの中で選ぶ
TAPS = (58, 68, 109)      # つつく動画で、前足の先が塀に着くコマ
SPOT = (984, 648)         # つつく動画の画面で、つつかれる物がいる所（前足の先が届く、すぐ先の塀の上）
SETTLE = 12               # つつく動画の終わりを、座っている絵の頭へ寄せるコマ数
RISE_FROM = 14            # rise の始め（座ったまま動かない頭の所は使わない）
RISE_TO = (40, 80)        # rise の終わりは、歩きの姿勢にいちばん近いコマをこの範囲から選ぶ
CANVAS = (940, 560)       # 枠（幅、高さ）。立った姿勢の頭は、前足より 20cm ほど前に出る
AX, AY = 620, 520         # 枠の中で、前足の着く点を置く所


def load(name: str) -> list:
    cap = cv2.VideoCapture(str(ROOT / "data" / "video" / f"{name}.mp4"))
    frames = []
    while True:
        ok, f = cap.read()
        if not ok:
            break
        frames.append(key_green(f))
    return frames


def smooth(v: np.ndarray, k: int = 9) -> np.ndarray:
    return cv2.GaussianBlur(np.asarray(v, np.float32).reshape(-1, 1), (1, k), 0).ravel()


def front_paw(a: np.ndarray) -> tuple:
    """地面に着いている前足の先（体の真ん中より前で、いちばん下にある所の、いちばん前）。"""
    ys, xs = np.nonzero(a)
    right = xs > xs.mean()
    bottom = ys[right].max()
    low = xs[right & (ys > bottom - 6)]
    return float(low.max()), float(bottom)


def place(frames: list, zoom: np.ndarray, paw: np.ndarray) -> list:
    """コマを倍率で割り、前足の点を枠の決まった所に置く。"""
    out = []
    for f, z, (px, py) in zip(frames, zoom, paw):
        s = 1.0 / float(z)
        g = cv2.resize(f, None, fx=s, fy=s, interpolation=cv2.INTER_AREA)
        ox, oy = int(round(AX - px * s)), int(round(AY - py * s))
        canvas = np.zeros((CANVAS[1], CANVAS[0], 4), np.uint8)
        x0, y0 = max(0, ox), max(0, oy)
        x1, y1 = min(CANVAS[0], ox + g.shape[1]), min(CANVAS[1], oy + g.shape[0])
        canvas[y0:y1, x0:x1] = g[y0 - oy:y1 - oy, x0 - ox:x1 - ox]
        out.append(canvas)
    return out


def alone(frame: np.ndarray) -> np.ndarray:
    """ネコだけを残す。つつく動画には、頼んでいない小さな虫が描かれた（コマ 113〜146）。ゲームでは、別に作ったチョウを置く。"""
    n, label, stat, _ = cv2.connectedComponentsWithStats((frame[..., 3] > 40).astype(np.uint8))
    out = frame.copy()
    out[label != 1 + int(np.argmax(stat[1:, cv2.CC_STAT_AREA]))] = 0
    return out


def main() -> None:
    sit, wash, rise = load("cat_5_sit"), load("cat_5_wash"), load("cat_5_rise")
    alpha = lambda f: f[..., 3] > 128
    torso = lambda fr: smooth([torso_size(alpha(f)) for f in fr])
    ts, tw, tr = torso(sit), torso(wash), torso(rise)
    zs = ts / float(np.median(ts[:4]))
    zs = np.maximum.accumulate(zs)                      # 拡大は戻らない。姿勢で胴が小さく測れた所を、前の値で埋める
    zw = np.full(len(wash), zs[SEAT]) * (tw / tw[0])
    zr = zs[SEAT] * tr / float(np.median(tr[:6]))
    print(f"倍率: 座る 1.00 → {zs[-1]:.2f}、顔を洗う {zw.min():.2f}〜{zw.max():.2f}、立つ {zr[0]:.2f} → {zr[-1]:.2f}")

    # 前足は着いたまま（座る動画の頭の1歩を除く）。コマごとに拾った点を、時間でならす
    def paws(fr: list) -> np.ndarray:
        p = np.array([front_paw(alpha(f)) for f in fr], np.float32)
        return np.stack([smooth(p[:, 0], 7), smooth(p[:, 1], 7)], axis=1)
    ps, pw, pr = paws(sit), paws(wash), paws(rise)
    placed_sit, placed_wash, placed_rise = place(sit, zs, ps), place(wash, zw, pw), place(rise, zr, pr)

    # つつく: 倍率も位置も、最初の1コマ（座っている絵の頭と同じ姿）のまま
    poke = [alone(f) for f in load("cat_5_poke")]
    px, py = pw[0]
    placed_poke = place(poke, np.full(len(poke), zs[SEAT]), [(px, py)] * len(poke))
    flow = shift_to(placed_poke[-1], placed_sit[SEAT])
    for i in range(SETTLE):
        placed_poke[i - SETTLE] = warp(placed_poke[i - SETTLE], flow, (i + 1) / SETTLE)
    spot = AX + (SPOT[0] - px) / zs[SEAT], AY + (SPOT[1] - py) / zs[SEAT]

    # 歩きの絵と大きさを合わせる。座る動画の頭（立った姿勢）の背中の高さを、歩きと同じ実寸にする
    walk_frames, walk_meta = clip_links.load(ANIM / "cat_5p_walk")
    ref_back = np.median([back_height(f) for f in walk_frames[::4]])
    start_back = float(np.median([back_height(f) for f in placed_sit[:4]]))
    mpp_scale = float(walk_meta["mpp_scale"] * ref_back / start_back)
    mpp = BASE_MPP * mpp_scale
    # 始めと終わりは、歩きの姿勢にいちばん近いコマにする
    walk = np.stack([clip_links.pose(f, 1.0) for f in walk_frames])
    scale = mpp_scale / walk_meta["mpp_scale"]
    def nearest(fr: list, lo: int, hi: int) -> int:
        d = [clip_links.nearest(clip_links.pose(fr[i], scale), walk)[1] for i in range(lo, hi)]
        return lo + int(np.argmin(d))
    first = nearest(placed_sit, SIT_FROM, SIT_FROM + 6)
    last = nearest(placed_rise, *RISE_TO)
    print(f"座る: コマ {first}〜{SIT_TO}。立つ: コマ {RISE_FROM}〜{last}。1画素は基準の {mpp_scale:.3f} 倍（{mpp * 1000:.2f}mm）")

    # 腰を下ろす・上げるはゆっくりした動きなので、コマの間は埋めない（絵の量を増やさない）。座っている絵は、まわりを見る
    # 小さな動きなので、1つおきに使う
    clips = {
        "sitdown": (placed_sit[first:SIT_TO + 1], FPS),
        "sit": (placed_sit[SEAT::2], FPS // 2),
        "wash": (placed_wash, FPS),
        "poke": (placed_poke, FPS),
        "rise": (placed_rise[RISE_FROM:last + 1], FPS),
    }
    # 立った姿勢の体の真ん中（枠の中の位置）は、座り始めのコマから取り、どれも同じ所にする。絵は動きごとに切り詰める
    # （座っている絵に、立った姿勢の幅は要らない）
    ys, xs = np.nonzero(clips["sitdown"][0][0][..., 3] > 128)
    centre_x, centre_y = float(xs.mean()), float(ys.mean())
    floor_px = 0.0
    for name, (frames, fps) in clips.items():
        boxes = [cv2.boundingRect((f[..., 3] > 128).astype(np.uint8)) for f in frames]
        x0, y0 = max(0, min(b[0] for b in boxes) - 2), max(0, min(b[1] for b in boxes) - 2)
        x1, y1 = min(CANVAS[0], max(b[0] + b[2] for b in boxes) + 2), min(CANVAS[1], max(b[1] + b[3] for b in boxes) + 2)
        floor_px = float(y1 - 1 - AY)          # 枠の下端から、前足の着く線まで
        out = ANIM / f"cat_5p_{name}"
        out.mkdir(parents=True, exist_ok=True)
        for old in out.glob("*.png"):
            old.unlink()
        for i, f in enumerate(frames, 1):
            cv2.imwrite(str(out / f"cat_5p_{name}_{i:03d}.png"), f[y0:y1, x0:x1])
        meta = {"cx": centre_x - x0, "cy": float(y1 - 1 - centre_y), "fps": fps, "ground_px_per_frame": 0.0, "mpp_scale": mpp_scale,
                "duration": len(frames) / float(fps), "floor_px": floor_px}
        if name == "poke":
            meta["taps"], meta["spot_px"] = list(TAPS), float(spot[0]) - x0
        (out / "meta.json").write_text(json.dumps(meta), encoding="utf-8")
        print(f"{name}: {len(frames)} 枚、{meta['duration']:.2f} 秒、枠 {x1 - x0}x{y1 - y0}、前足の線は下端から {floor_px:.0f} 画素")
    x0, y0, x1, y1 = 0, 0, CANVAS[0], CANVAS[1]
    print(f"前足の着く線は、枠の下端から {floor_px:.0f} 画素（{floor_px * mpp * 100:.1f}cm）上")

    # 確かめ用: 5つの動きを並べる（shots/sit_clips.jpg）
    pick = []
    for name, (frames, _) in clips.items():
        for i in np.linspace(0, len(frames) - 1, 8).astype(int):
            img = np.full((y1 - y0, x1 - x0, 3), (150, 170, 150), np.uint8)
            f = frames[i][y0:y1, x0:x1]
            al = f[..., 3:4] / 255.0
            img = (f[..., :3] * al + img * (1 - al)).astype(np.uint8)
            cv2.line(img, (0, AY - y0), (x1 - x0, AY - y0), (90, 90, 90), 1)
            cv2.putText(img, f"{name} {i}", (6, 22), cv2.FONT_HERSHEY_SIMPLEX, 0.6, (255, 255, 255), 2)
            pick.append(cv2.resize(img, None, fx=0.5, fy=0.5, interpolation=cv2.INTER_AREA))
    (ROOT / "shots").mkdir(exist_ok=True)
    cv2.imwrite(str(ROOT / "shots" / "sit_clips.jpg"), np.vstack([np.hstack(pick[r:r + 8]) for r in range(0, len(pick), 8)]),
                [cv2.IMWRITE_JPEG_QUALITY, 88])


if __name__ == "__main__":
    main()
