"""実写の絵を Nano Banana 3（gemini-nano-banana-3）で作る。ドット絵のキャラクターを実写に描き直す、
または文だけから景色の1コマを作る。

    python tools/photoreal.py cat_5             送る内容を見るだけ
    python tools/photoreal.py cat_5 --execute   生成する（有料）

何を元に、どう描くかは tools/photoreal_catalog.json に書く（reference を省くと文だけから作る）。
出力は、既定で Assets/Generated/icon/<ID>.png（背景が透明）。out と background で変えられる。
鍵は .env の GEMINI_API_KEY（有料枠の物。このモデルに無料枠はない）。
すでに出力があれば作り直さない。失敗したら、同じ物をすぐ流し直さず原因を確かめる（二重に課金しない）。
仕様は 2026-12-20 に公式ページで確かめた: https://aistudio.google.com/docs/image-generation
"""
import base64
import io
import json
import sys
import urllib.error
import urllib.request
from pathlib import Path

from PIL import Image

ROOT = Path(__file__).resolve().parent.parent
URL = "https://generativelanguage.googleapis.com/v1beta/interactions"
MODEL = "gemini-nano-banana-3"
CATALOG = ROOT / "tools" / "photoreal_catalog.json"


def find_image(node):
    if isinstance(node, dict):
        if node.get("type") == "image" and isinstance(node.get("data"), str):
            return node["data"]
        node = list(node.values())
    if isinstance(node, list):
        for child in node:
            found = find_image(child)
            if found:
                return found
    return None


def main() -> int:
    name = [a for a in sys.argv[1:] if not a.startswith("--")][0]
    entry = json.loads(CATALOG.read_text(encoding="utf-8"))[name]
    dst = ROOT / entry.get("out", f"Assets/Generated/icon/{name}.png")
    background = entry.get("background", "transparent")
    if dst.exists():
        print("SKIP", dst)
        return 0
    parts = [{"type": "text", "text": entry["prompt"]}]
    note = "文だけ"
    if "reference" in entry:
        # 小さなドット絵のままだと形が読み取りにくいので、ぼかさずに拡大して送る
        img = Image.open(ROOT / entry["reference"]).convert("RGBA")
        scale = max(1, 768 // max(img.width, img.height))
        img = img.resize((img.width * scale, img.height * scale), Image.NEAREST)
        buf = io.BytesIO()
        img.save(buf, "PNG")
        parts.append({"type": "image", "mime_type": "image/png", "data": base64.b64encode(buf.getvalue()).decode()})
        note = f"入力 {img.width}x{img.height}"
    body = {
        "model": MODEL,
        "input": parts,
        "response_format": {"type": "image", "background": background, "mime_type": "image/png",
                            "aspect_ratio": entry["aspect"], "image_size": entry.get("size", "1K")},
    }
    print("PLAN" if "--execute" not in sys.argv else "GENERATE", dst, MODEL, note, f"出力 {entry.get('size', '1K')} {entry['aspect']} {background}")
    if "--execute" not in sys.argv:
        return 0

    key = ""
    for line in (ROOT / ".env").read_text(encoding="utf-8").splitlines():
        name, _, value = line.partition("=")
        if name.strip() == "GEMINI_API_KEY":
            key = value.strip().strip("\"'")
    if not key:
        print(".env に GEMINI_API_KEY がない")
        return 2
    req = urllib.request.Request(URL, json.dumps(body).encode(),
                                 {"Content-Type": "application/json", "x-goog-api-key": key})
    try:
        with urllib.request.urlopen(req, timeout=600) as r:
            result = json.loads(r.read())
    except urllib.error.HTTPError as e:
        print("HTTP", e.code, e.read().decode(errors="replace")[:600])
        return 1
    data = find_image(result)
    if not data:
        print("返事に画像がない:", json.dumps(result)[:600])
        return 1
    dst.parent.mkdir(parents=True, exist_ok=True)
    dst.write_bytes(base64.b64decode(data))
    print("OK", dst, Image.open(dst).size, Image.open(dst).mode)
    return 0


if __name__ == "__main__":
    sys.exit(main())
