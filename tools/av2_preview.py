"""候補の記録から、左横向きカメラの真ん中あたりの1枚を落として並べる。"""
import re
import sys
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

import cv2
import numpy as np

sys.path.insert(0, str(Path(__file__).parent))
from av2_scan import BUCKET, ROOT, fetch


def list_images(split: str, log: str, cam: str) -> list[str]:
    keys, token = [], None
    while True:
        url = f"{BUCKET}?list-type=2&prefix=datasets/av2/sensor/{split}/{log}/sensors/cameras/{cam}/"
        if token:
            import urllib.request
            url += "&continuation-token=" + urllib.request.quote(token, safe="")
        xml = fetch(url).decode()
        keys += re.findall(r"<Key>([^<]+\.jpg)</Key>", xml)
        m = re.search(r"<NextContinuationToken>([^<]+)</NextContinuationToken>", xml)
        if not m:
            return sorted(keys)
        token = m.group(1)


def preview(split: str, log: str, cam: str) -> np.ndarray:
    keys = list_images(split, log, cam)
    tiles = []
    for frac in (0.15, 0.5, 0.85):
        key = keys[int(len(keys) * frac)]
        out = ROOT / log / "preview" / f"{cam}_{Path(key).name}"
        if not out.exists():
            out.parent.mkdir(parents=True, exist_ok=True)
            out.write_bytes(fetch(f"{BUCKET}/{key}"))
        img = cv2.imread(str(out))
        h = 300
        tiles.append(cv2.resize(img, (int(img.shape[1] * h / img.shape[0]), h)))
    row = np.hstack(tiles)
    cv2.putText(row, log[:8], (8, 28), cv2.FONT_HERSHEY_SIMPLEX, 0.9, (0, 255, 255), 2)
    return row


if __name__ == "__main__":
    split, cam, out = sys.argv[1], sys.argv[2], sys.argv[3]
    logs = sys.argv[4:]
    with ThreadPoolExecutor(8) as pool:
        rows = list(pool.map(lambda l: preview(split, l, cam), logs))
    w = min(r.shape[1] for r in rows)
    cv2.imwrite(out, np.vstack([r[:, :w] for r in rows]))
    print("wrote", out)
