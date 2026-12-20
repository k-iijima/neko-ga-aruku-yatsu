"""ドット絵のキャラクターを、Nano Banana 3（gemini-nano-banana-3）で実写の姿に描き直す。

    python tools/photoreal.py cat_5             送る内容を見るだけ
    python tools/photoreal.py cat_5 --execute   生成する（有料）

何を元に、どう描き直すかは tools/photoreal_catalog.json に書く。出力は Assets/Generated/icon/<ID>.png（背景が透明）。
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
    src, dst = ROOT / entry["reference"], ROOT / "Assets" / "Generated" / "icon" / f"{name}.png"
    if dst.exists():
        print("SKIP", dst)
        return 0
    # 小さなドット絵のままだと形が読み取りにくいので、ぼかさずに拡大して送る
    img = Image.open(src).convert("RGBA")
    scale = max(1, 768 // max(img.width, img.height))
    img = img.resize((img.width * scale, img.height * scale), Image.NEAREST)
    buf = io.BytesIO()
    img.save(buf, "PNG")
    body = {
        "model": MODEL,
        "input": [
            {"type": "text", "text": entry["prompt"]},
            {"type": "image", "mime_type": "image/png", "data": base64.b64encode(buf.getvalue()).decode()},
        ],
        "response_format": {"type": "image", "background": "transparent", "mime_type": "image/png",
                            "aspect_ratio": entry["aspect"], "image_size": "1K"},
    }
    print("PLAN" if "--execute" not in sys.argv else "GENERATE", dst, MODEL, f"入力 {img.width}x{img.height}", f"出力 1K {entry['aspect']} 透明")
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
