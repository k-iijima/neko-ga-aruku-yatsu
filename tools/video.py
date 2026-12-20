"""止め絵のキャラクターから、走る動画を Gemini Omni Flash（gemini-omni-1.2-flash）で作る。

    python tools/video.py cat_5_run             送る内容を見るだけ
    python tools/video.py cat_5_run --execute   生成する（有料。720p で1秒あたり約0.07ドル）

何を元に、どう動かすかは tools/video_catalog.json に書く。キャラクターの絵は緑の背景に置いて送る（動画は背景を
透明にできないので、あとで緑を抜く。抜くのは tools/video_frames.py）。景色は "green": false にして、絵をそのまま
最初の1コマにする。出力は data/video/<ID>.mp4（追跡しない）。
鍵は .env の GEMINI_API_KEY。すでに出力があれば作り直さない。失敗したら、すぐ流し直さず原因を確かめる。
仕様は 2026-12-20 に公式ページで確かめた: https://aistudio.google.com/docs/video-generation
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
API = "https://generativelanguage.googleapis.com/v1beta/"
MODEL = "gemini-omni-1.2-flash"
GREEN = (0, 200, 0)
PRICE_PER_SECOND = {"360p": 0.023, "720p": 0.07, "1080p": 0.104, "4k": 0.209}


def find(node, kind):
    if isinstance(node, dict):
        if node.get("type") == kind and (isinstance(node.get("data"), str) or isinstance(node.get("uri"), str)):
            return node
        node = list(node.values())
    if isinstance(node, list):
        for child in node:
            found = find(child, kind)
            if found:
                return found
    return None


def main() -> int:
    name = [a for a in sys.argv[1:] if not a.startswith("--")][0]
    entry = json.loads((ROOT / "tools" / "video_catalog.json").read_text(encoding="utf-8"))[name]
    dst = ROOT / "data" / "video" / f"{name}.mp4"
    if dst.exists():
        print("SKIP", dst)
        return 0

    art = Image.open(ROOT / entry["reference"]).convert("RGBA")
    if entry.get("green", True):
        # キャラクター: 緑の背景の真ん中に置く
        art = art.crop(art.split()[3].point(lambda v: 255 if v > 16 else 0).getbbox())
        canvas = Image.new("RGBA", (1280, 720), GREEN + (255,))
        # "scale" は画面に対する大きさ、"place" は絵の真ん中を置く位置（左上から 0〜1）。
        # カメラを固定して跳ぶ・降りる動きを作るときは、小さめにして、動く先を空けておく
        size, place = entry.get("scale", 0.6), entry.get("place", [0.5, 0.5])
        scale = min(1280 * size / art.width, 720 * size / art.height)
        art = art.resize((round(art.width * scale), round(art.height * scale)), Image.LANCZOS)
        canvas.alpha_composite(art, (round(1280 * place[0] - art.width / 2), round(720 * place[1] - art.height / 2)))
        print(f"元の絵を {scale:.3f} 倍で置く（tools/video_frames.py の --size に渡す値）")
    else:
        # 景色: 絵をそのまま最初の1コマにする。縦長（"aspect": "9:16"）にもできる
        canvas = art.resize((720, 1280) if entry.get("aspect") == "9:16" else (1280, 720), Image.LANCZOS)
    buf = io.BytesIO()
    canvas.convert("RGB").save(buf, "PNG")
    (ROOT / "data" / "video").mkdir(parents=True, exist_ok=True)
    (ROOT / "data" / "video" / f"{name}_first.png").write_bytes(buf.getvalue())

    seconds = int(entry["duration"].rstrip("s"))
    cost = seconds * PRICE_PER_SECOND[entry["resolution"]]
    body = {
        "model": MODEL,
        "input": [
            {"type": "image", "data": base64.b64encode(buf.getvalue()).decode(), "mime_type": "image/png"},
            {"type": "text", "text": entry["prompt"]},
        ],
        "generation_config": {"video_config": {"task": "image_to_video"}},
        "response_format": {"type": "video", "aspect_ratio": entry.get("aspect", "16:9"), "resolution": entry["resolution"],
                            "duration": entry["duration"]},
    }
    execute = "--execute" in sys.argv
    print("GENERATE" if execute else "PLAN", dst, MODEL, entry["resolution"], entry["duration"], f"約 {cost:.2f} ドル")
    if not execute:
        return 0

    key = ""
    for line in (ROOT / ".env").read_text(encoding="utf-8").splitlines():
        k, _, v = line.partition("=")
        if k.strip() == "GEMINI_API_KEY":
            key = v.strip().strip("\"'")
    if not key:
        print(".env に GEMINI_API_KEY がない")
        return 2
    headers = {"Content-Type": "application/json", "x-goog-api-key": key}
    try:
        with urllib.request.urlopen(urllib.request.Request(API + "interactions", json.dumps(body).encode(), headers), timeout=900) as r:
            result = json.loads(r.read())
    except urllib.error.HTTPError as e:
        print("HTTP", e.code, e.read().decode(errors="replace")[:800])
        return 1
    video = find(result, "video")
    if video and video.get("data"):
        dst.write_bytes(base64.b64decode(video["data"]))
    elif video and video.get("uri"):
        with urllib.request.urlopen(urllib.request.Request(video["uri"], headers={"x-goog-api-key": key}), timeout=900) as r:
            dst.write_bytes(r.read())
    else:
        # 返事の形が想定と違うときに、課金済みの結果を失わないよう、動画を除いた返事を残す
        (dst.with_suffix(".response.json")).write_text(json.dumps(result)[:200000], encoding="utf-8")
        print("返事に動画がない。", dst.with_suffix(".response.json"), "を見る。status =", result.get("status"))
        return 1
    print("OK", dst, f"{dst.stat().st_size / 1e6:.1f} MB")
    return 0


if __name__ == "__main__":
    sys.exit(main())
