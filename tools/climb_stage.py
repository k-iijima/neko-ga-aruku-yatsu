"""跳ぶ動画の、最初の1コマを作る。緑の背景に、青い床と青い段を描き、その上にネコを立たせる。

    python tools/climb_stage.py            # → tools/refs/cat_5_<wall|stepup|stepdown|flat>_first.png

床も段もない緑の背景で跳ばせると、動画生成は段の高さを覚えていられない（よじ登る動画で、段が約27cm になり、後ろ足は
床に着いたままだった）。段を絵の中に描いておくと、前足を掛ける角と、足を着く面が動画の中にでき、高さも実寸で決まる。
青は、ネコ（橙と白）にも背景の緑にもない色で、あとで緑と一緒に抜く（tools/climb_clip.py）。

    wall      高さ 1.5m の塀の手前（よじ登る、届かずに落ちる）。縦長
    stepup    高さ 0.3m の段の手前（跳び乗る）
    stepdown  高さ 0.3m の段の上（降りる）
    flat      平らな床（跳ぶ）

寸法（STAGES）は tools/climb_clip.py も読む。絵は 1m が PX_PER_M 画素で、動画はその 1.5倍の画素数で書き出す。
"""
from pathlib import Path

from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parent.parent
PX_PER_M = 533.0          # 動画（1.5倍）では 1m が 800画素（1画素 1.25mm）
CAT_M = 0.51              # 立ったネコの、鼻先からしっぽの先までの幅（m）。今までの動画での実寸
GREEN, BLUE = (0, 200, 0), (30, 60, 220)
# size: 絵の大きさ。floor: 床の上端（画素、上から）。face: 段の縦の面（画素、左から）。step: 段の高さ（m。0 なら段なし）。
# side: 段が面のどちら側にあるか（右が 1、左が -1）。cat: ネコの鼻先を置く所（画素、左から）
STAGES = {
    "wall": dict(size=(720, 1280), floor=1220, face=362, step=1.5, side=1, cat=312),
    "stepup": dict(size=(1280, 720), floor=660, face=640, step=0.3, side=1, cat=560),
    "stepdown": dict(size=(1280, 720), floor=660, face=560, step=0.3, side=-1, cat=440),
    "flat": dict(size=(1280, 720), floor=660, face=0, step=0.0, side=1, cat=330),
}


def main() -> None:
    art = Image.open(ROOT / "tools" / "refs" / "cat_5_stand.png").convert("RGBA")
    art = art.crop(art.split()[3].point(lambda v: 255 if v > 16 else 0).getbbox())
    k = CAT_M * PX_PER_M / art.width
    cat = art.resize((round(art.width * k), round(art.height * k)), Image.LANCZOS)
    for name, s in STAGES.items():
        w, h = s["size"]
        img = Image.new("RGBA", (w, h), GREEN + (255,))
        draw = ImageDraw.Draw(img)
        draw.rectangle([0, s["floor"], w, h], fill=BLUE)
        top = s["floor"] - round(s["step"] * PX_PER_M)
        if s["step"] > 0:
            draw.rectangle([s["face"], top, w, h] if s["side"] > 0 else [0, top, s["face"], h], fill=BLUE)
        # ネコは、段の上（段が左にあるとき）か、床の上に立つ
        ground = top if s["side"] < 0 else s["floor"]
        img.alpha_composite(cat, (s["cat"] - cat.width, ground - cat.height + 2))
        out = ROOT / "tools" / "refs" / f"cat_5_{name}_first.png"
        img.convert("RGB").save(out)
        print(out.name, f"{w}x{h}、床 y={s['floor']}、段の上端 y={top}")


if __name__ == "__main__":
    main()
