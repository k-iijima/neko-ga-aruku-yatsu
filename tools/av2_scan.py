"""Argoverse 2 の公開バケットから、まっすぐ走っている記録を探す。

    python tools/av2_scan.py            # val の全記録の走り方を表にする

位置の記録だけを落とす（1件 数十KB）。画像は落とさない。
"""
import io
import re
import sys
import urllib.request
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

import numpy as np
import pandas as pd

BUCKET = "https://s3.amazonaws.com/argoverse"
ROOT = Path(__file__).resolve().parent.parent / "data" / "av2"


def fetch(url: str) -> bytes:
    req = urllib.request.Request(url, headers={"User-Agent": "roadside-prototype/0.1"})
    with urllib.request.urlopen(req, timeout=120) as r:
        return r.read()


def list_logs(split: str) -> list[str]:
    logs, token = [], None
    while True:
        url = f"{BUCKET}?list-type=2&prefix=datasets/av2/sensor/{split}/&delimiter=/"
        if token:
            url += "&continuation-token=" + urllib.request.quote(token, safe="")
        xml = fetch(url).decode()
        logs += re.findall(rf"<Prefix>datasets/av2/sensor/{split}/([^/<]+)/</Prefix>", xml)
        m = re.search(r"<NextContinuationToken>([^<]+)</NextContinuationToken>", xml)
        if not m:
            return logs
        token = m.group(1)


def poses(split: str, log: str) -> pd.DataFrame:
    path = ROOT / log / "city_SE3_egovehicle.feather"
    if not path.exists():
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(fetch(f"{BUCKET}/datasets/av2/sensor/{split}/{log}/city_SE3_egovehicle.feather"))
    return pd.read_feather(path)


def describe(split: str, log: str) -> dict:
    df = poses(split, log)
    xy = df[["tx_m", "ty_m"]].to_numpy()
    t = (df["timestamp_ns"].to_numpy() - df["timestamp_ns"].iloc[0]) * 1e-9
    step = np.linalg.norm(np.diff(xy, axis=0), axis=1)
    centered = xy - xy.mean(0)
    _, _, vt = np.linalg.svd(centered, full_matrices=False)
    side = np.abs(centered @ vt[1])
    speed = step.sum() / max(t[-1], 1e-6)
    seg = np.linalg.norm(xy[20:] - xy[:-20], axis=1) / np.maximum(t[20:] - t[:-20], 1e-6)
    return {"log": log, "sec": t[-1], "dist": step.sum(), "kmh": speed * 3.6,
            "min_kmh": seg.min() * 3.6, "side_max": side.max(), "dz": np.ptp(df["tz_m"].to_numpy())}


if __name__ == "__main__":
    split = sys.argv[1] if len(sys.argv) > 1 else "val"
    logs = list_logs(split)
    with ThreadPoolExecutor(16) as pool:
        rows = list(pool.map(lambda l: describe(split, l), logs))
    df = pd.DataFrame(rows)
    df = df[(df.dist > 100) & (df.side_max < 1.5)].sort_values("dist", ascending=False)
    pd.set_option("display.width", 200)
    print(f"{len(logs)} 件中、まっすぐで100m以上は {len(df)} 件")
    print(df.head(25).to_string(index=False, float_format=lambda v: f"{v:.1f}"))
