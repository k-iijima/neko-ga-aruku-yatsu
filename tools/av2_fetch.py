"""Argoverse 2 の記録1本から、学習に使う物だけを落とす。

    python tools/av2_fetch.py val <log> ring_side_left ring_front_left ring_rear_left

落とす物: 校正、位置、LiDAR、指定したカメラの画像。置き場は data/av2/<log>/（追跡しない）。
利用条件は CC BY-NC-SA 4.0。開発中の確認にだけ使い、配布物には入れない。
"""
import re
import sys
import urllib.request
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent))
from av2_scan import BUCKET, ROOT, fetch


def list_keys(prefix: str) -> list[str]:
    keys, token = [], None
    while True:
        url = f"{BUCKET}?list-type=2&prefix={prefix}"
        if token:
            url += "&continuation-token=" + urllib.request.quote(token, safe="")
        xml = fetch(url).decode()
        keys += re.findall(r"<Key>([^<]+)</Key>", xml)
        m = re.search(r"<NextContinuationToken>([^<]+)</NextContinuationToken>", xml)
        if not m:
            return keys
        token = m.group(1)


def main() -> None:
    split, log, cams = sys.argv[1], sys.argv[2], sys.argv[3:]
    base = f"datasets/av2/sensor/{split}/{log}/"
    keys = list_keys(base + "calibration/") + list_keys(base + "sensors/lidar/")
    keys += [base + "city_SE3_egovehicle.feather"]
    for cam in cams:
        keys += list_keys(base + f"sensors/cameras/{cam}/")

    def get(key: str) -> int:
        out = ROOT / log / key[len(base):]
        if out.exists() and out.stat().st_size > 0:
            return 0
        out.parent.mkdir(parents=True, exist_ok=True)
        data = fetch(f"{BUCKET}/{key}")
        out.write_bytes(data)
        return len(data)

    with ThreadPoolExecutor(16) as pool:
        total = sum(pool.map(get, keys))
    print(f"{len(keys)} 個、今回落としたのは {total / 1e6:.0f} MB")


if __name__ == "__main__":
    main()
