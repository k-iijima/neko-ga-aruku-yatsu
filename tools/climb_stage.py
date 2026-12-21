"""跳ぶ動画の、最初の1コマを作る。緑の背景に、青い床と青い段を描き、その上にネコを立たせる。

    python tools/climb_stage.py            # → tools/refs/cat_5_<wall|stepup|stepdown|stepdown2|flat>_first.png

床も段もない緑の背景で跳ばせると、動画生成は段の高さを覚えていられない（よじ登る動画で、段が約27cm になり、後ろ足は
床に着いたままだった）。段を絵の中に描いておくと、前足を掛ける角と、足を着く面が動画の中にでき、高さも実寸で決まる。
青は、ネコ（橙と白）にも背景の緑にもない色で、あとで緑と一緒に抜く（tools/climb_clip.py）。

    wall      高さ 1.5m の塀の手前（よじ登る、届かずに落ちる）。縦長
    stepup    高さ 0.3m の段の手前（跳び乗る）
    stepdown  高さ 0.3m の段の上（降りる）。段は左にある
    stepdown2 高さ 0.42m の段の上（降りる）。動画生成はネコを約1.6倍に拡大するので、その分だけ段を高く描く
    flat      平らな床（跳ぶ、跳び越す）

寸法（STAGES）は tools/climb_clip.py も読む。絵は 1m が PX_PER_M 画素で、動画はその 1.5倍の画素数で書き出す。
"""
from pathlib import Path

from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parent.parent
PX_PER_M = 533.0          # 動画（1.5倍）では 1m が 800画素（1画素 1.25mm）
CAT_M = 0.51              # 立ったネコの、鼻先からしっぽの先までの幅（m）。今までの動画での実寸
GREEN, BLUE = (0, 200, 0), (30, 60, 220)
# size: 絵の大きさ。floor: 床の上端（画素、上から）。face: 段の縦の面（画素、左から。段はその右）。step: 段の高さ（m。0 なら段なし）。
# cat: ネコの鼻先を置く所（画素、左から）。left: 段が面の左にある（なければ右）
STAGES = {
    "wall": dict(size=(720, 1280), floor=1220, face=362, step=1.5, cat=312),
    "stepup": dict(size=(1280, 720), floor=660, face=640, step=0.3, cat=560),
    "stepdown": dict(size=(1280, 720), floor=660, face=560, step=0.3, cat=440, left=True),
    "stepdown2": dict(size=(1280, 720), floor=660, face=480, step=0.42, cat=410, left=True),
    "flat": dict(size=(1280, 720), floor=660, face=0, step=0.0, cat=330),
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
            draw.rectangle([0, top, s["face"], h] if s.get("left") else [s["face"], top, w, h], fill=BLUE)
        # ネコは、段が左にあるときは段の上に、そうでなければ床に立つ
        img.alpha_composite(cat, (s["cat"] - cat.width, (top if s.get("left") else s["floor"]) - cat.height + 2))
        out = ROOT / "tools" / "refs" / f"cat_5_{name}_first.png"
        img.convert("RGB").save(out)
        print(out.name, f"{w}x{h}、床 y={s['floor']}、段の上端 y={top}")


if __name__ == "__main__":
    main()
