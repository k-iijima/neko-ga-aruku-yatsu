"""よじ登る動画の、最初の1コマを作る。緑の背景に、青い床と青い塀を描き、その前にネコを立たせる。

    python tools/climb_stage.py            # → tools/refs/cat_5_climb_first.png（720x1280、縦長）

床も塀もない緑の背景でよじ登らせると、動画生成は塀の高さを覚えていられない（段が約27cm になり、後ろ足は床に着いたまま
だった）。塀を絵の中に描いておくと、前足を掛ける角と、後ろ足でかく面が動画の中にでき、高さも実寸で決まる。
青は、ネコ（橙と白）にも背景の緑にもない色で、あとで緑と一緒に抜く（tools/climb_clip.py）。
寸法は tools/climb_clip.py と同じ値を使う。
"""
from pathlib import Path

from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parent.parent
SIZE = (720, 1280)
PX_PER_M = 533.0          # 1080x1920 で書き出すと 1m が 800画素（1画素 1.25mm）
FLOOR_Y = 1220            # 床の上端（画素、上から）
WALL_X = 362              # 塀の手前の面（画素、左から）
WALL_M = 1.5              # 塀の高さ（m）
CAT_M = 0.51              # 立ったネコの、鼻先からしっぽの先までの幅（m）。今までの動画での実寸
GREEN, BLUE = (0, 200, 0), (30, 60, 220)


def main() -> None:
    img = Image.new("RGBA", SIZE, GREEN + (255,))
    draw = ImageDraw.Draw(img)
    draw.rectangle([0, FLOOR_Y, SIZE[0], SIZE[1]], fill=BLUE)
    draw.rectangle([WALL_X, FLOOR_Y - round(WALL_M * PX_PER_M), SIZE[0], SIZE[1]], fill=BLUE)
    cat = Image.open(ROOT / "tools" / "refs" / "cat_5_stand.png").convert("RGBA")
    cat = cat.crop(cat.split()[3].point(lambda v: 255 if v > 16 else 0).getbbox())
    k = CAT_M * PX_PER_M / cat.width
    cat = cat.resize((round(cat.width * k), round(cat.height * k)), Image.LANCZOS)
    img.alpha_composite(cat, (WALL_X - 50 - cat.width, FLOOR_Y - cat.height + 2))
    out = ROOT / "tools" / "refs" / "cat_5_climb_first.png"
    img.convert("RGB").save(out)
    print(out, f"塀の上端 y={FLOOR_Y - round(WALL_M * PX_PER_M)}、ネコ {cat.width}x{cat.height}")


if __name__ == "__main__":
    main()
