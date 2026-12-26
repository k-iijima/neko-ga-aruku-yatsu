"""ブラウザ版を作るための、軽くした写しのプロジェクトを data/web_project に作る。元のプロジェクトは変えない。

    python tools/web_project.py stage_tall stage_lane

- ネコの絵は SCALE 倍に縮める。横1920の画面で1画素は約1.1mm、元の絵は1画素0.65mmなので、画面での細かさはほぼ落ちない。
  縮めた割合は meta.json の tex_scale に書き、ゲームは元の大きさとして扱う。圧縮（DXT）は縦横4の倍数が要るので、右と上に余白を足す。
- 景色の粒は、小数の下の桁を落として、圧縮で小さくなるようにする（GitHub Pages は1ファイル100MBまで）。
絵を縮め直すのは、元の絵が新しいときだけ。
"""
import json
import shutil
import struct
import sys
from concurrent.futures import ProcessPoolExecutor
from pathlib import Path

import numpy as np
from PIL import Image

from splat_export import HEADER_SIZE

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / "data" / "web_project"
SCALE = 0.6
STEP = 20                       # 元の絵をこの倍数にすると、SCALE 倍で4の倍数の整数になる
DROP_POS, DROP_COV = 8, 10      # 落とす仮数の桁（ビット）。位置は 10m 先で 0.1mm 未満のずれ


def mirror(rel: str, skip=()) -> None:
    src, dst = ROOT / rel, OUT / rel
    if src.is_file():
        dst.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(src, dst)
        return
    if dst.exists():
        shutil.rmtree(dst)
    shutil.copytree(src, dst, ignore=shutil.ignore_patterns(*skip))


def shrink(job) -> None:
    src, dst = job
    image = Image.open(src).convert("RGBA")
    w, h = (-(-v // STEP) * STEP for v in image.size)
    pad = Image.new("RGBA", (w, h))
    pad.paste(image, (0, h - image.height))
    # 透明な所の色が縁ににじまないように、色に不透明度を掛けてから縮め、割り戻す
    a = np.asarray(pad).astype(np.float32) / 255
    a[..., :3] *= a[..., 3:]
    size = (round(w * SCALE), round(h * SCALE))
    c = np.stack([np.asarray(Image.fromarray(a[..., i]).resize(size, Image.LANCZOS)) for i in range(4)], -1).clip(0, 1)
    c[..., :3] = np.where(c[..., 3:] > 1 / 512, c[..., :3] / np.maximum(c[..., 3:], 1 / 512), 0)
    dst.parent.mkdir(parents=True, exist_ok=True)
    Image.fromarray((c.clip(0, 1) * 255 + 0.5).astype(np.uint8), "RGBA").save(dst)


def pictures(root: str) -> None:
    src, dst = ROOT / "Assets/DevData/Resources" / root, OUT / "Assets/DevData/Resources" / root
    keep, jobs = set(), []
    for f in src.rglob("*"):
        if f.is_dir():
            continue
        to = dst / f.relative_to(src)
        keep.add(to)
        to.parent.mkdir(parents=True, exist_ok=True)
        if f.suffix == ".png":
            if not to.exists() or to.stat().st_mtime < f.stat().st_mtime:
                jobs.append((f, to))
        elif f.name == "meta.json":
            meta = json.loads(f.read_text(encoding="utf-8"))
            meta["tex_scale"] = SCALE
            to.write_text(json.dumps(meta), encoding="utf-8")
        else:
            shutil.copy2(f, to)
    for f in list(dst.rglob("*")):
        if f.is_file() and f not in keep:
            f.unlink()
    with ProcessPoolExecutor() as pool:
        list(pool.map(shrink, jobs, chunksize=8))
    print(f"[web] {root}: {len(jobs)} 枚を縮めた")


def cloud(name: str) -> None:
    data = bytearray((ROOT / f"Assets/DevData/{name}.bytes").read_bytes())
    count = struct.unpack_from("<i", data, 8)[0]
    slabs = struct.unpack_from("<i", data, 28)[0]
    words = np.frombuffer(data, np.uint32, count * 10, HEADER_SIZE + slabs * 16).reshape(count, 10)

    def round_off(col: slice, bits: int) -> None:
        v = words[:, col]
        words[:, col] = (v + (1 << (bits - 1))) & np.uint32(0xFFFFFFFF ^ ((1 << bits) - 1))

    round_off(slice(0, 3), DROP_POS)
    round_off(slice(3, 9), DROP_COV)
    (OUT / f"Assets/DevData/{name}.bytes").write_bytes(data)


def main(names) -> None:
    for rel in ("Assets/Game", "Assets/Editor", "Assets/Settings", "Assets/Art/Audio", "Assets/Art/Fonts", "Assets/WebGLTemplates", "Packages", "ProjectSettings"):
        mirror(rel)
    for f in [*(ROOT / "Assets").glob("*.*"), ROOT / "Assets/Art/Audio.meta", ROOT / "Assets/Art/Fonts.meta"]:
        if f.is_file():
            mirror(str(f.relative_to(ROOT)))
    dev = OUT / "Assets/DevData"
    dev.mkdir(parents=True, exist_ok=True)
    for f in dev.glob("*.*"):
        if f.is_file():
            f.unlink()
    for name in names:
        for f in (ROOT / "Assets/DevData").glob(f"{name}.*"):
            if ".orig." not in f.name and ".views." not in f.name:
                mirror(str(f.relative_to(ROOT)))
        cloud(name)
    for f in (ROOT / "Assets/DevData").glob("Resources.meta"):
        mirror(str(f.relative_to(ROOT)))
    for root in ("Cat", "Visitor"):
        pictures(root)
    mirror("Assets/DevData/Resources/Mouse")


if __name__ == "__main__":
    main(sys.argv[1:] or ["stage_tall", "stage_lane"])
