"""強化の画面に使う日本語の書体を、ゲームに同梱する大きさまで切り出す。

    python tools/font.py

ブラウザ版は OS の書体を借りられないので、字をゲームに入れておく。元は Noto Sans JP（OFL）。
元の書体は data/fonts/noto に置く（追跡しない）。なければ Google Fonts の公開リポジトリから取る。
入れる字は、英数字、記号、かな、JIS 第1水準の漢字。
"""
import urllib.request
from pathlib import Path

from fontTools import subset
from fontTools.ttLib import TTFont
from fontTools.varLib.instancer import instantiateVariableFont

ROOT = Path(__file__).resolve().parent.parent
SRC = ROOT / "data/fonts/noto"
OUT = ROOT / "Assets/Art/Fonts/Resources/Fonts"
URL = "https://github.com/google/fonts/raw/main/ofl/notosansjp/"
FILES = {"NotoSansJP.ttf": "NotoSansJP%5Bwght%5D.ttf", "OFL.txt": "OFL.txt"}
WEIGHTS = {"Regular": 400, "Bold": 700}


def letters() -> set:
    keep = set(range(0x20, 0x7F))
    for row in range(1, 48):            # 1〜8区が記号とかな、16〜47区が第1水準
        for cell in range(1, 95):
            try:
                keep.add(ord(bytes((row + 0xA0, cell + 0xA0)).decode("euc_jp")))
            except UnicodeDecodeError:
                pass
    return keep


def main() -> None:
    SRC.mkdir(parents=True, exist_ok=True)
    OUT.mkdir(parents=True, exist_ok=True)
    for name, remote in FILES.items():
        if not (SRC / name).exists():
            urllib.request.urlretrieve(URL + remote, SRC / name)
    for name, weight in WEIGHTS.items():
        font = instantiateVariableFont(TTFont(SRC / "NotoSansJP.ttf"), {"wght": weight}, updateFontNames=True)
        options = subset.Options()
        options.layout_features = []    # Unity の Text は字の並びの機能を使わない
        options.hinting = False
        options.name_IDs = ["*"]        # 著作権と利用条件の欄を残す
        cut = subset.Subsetter(options)
        cut.populate(unicodes=letters())
        cut.subset(font)
        to = OUT / f"NotoSansJP-{name}.ttf"
        font.save(to)
        print(f"[font] {to.name}: {len(font.getBestCmap())} 字、{to.stat().st_size / 1e6:.2f} MB")
    (OUT.parent.parent / "OFL.txt").write_bytes((SRC / "OFL.txt").read_bytes())


if __name__ == "__main__":
    main()
