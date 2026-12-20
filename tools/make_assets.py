"""asset_catalog.json の素材を game-asset-tools で作り、Assets/Generated/ に置く。

    python tools/make_assets.py ID [ID ...]             何が送られるかを見るだけ
    python tools/make_assets.py ID [ID ...] --execute   生成する（有料。依頼された物だけ）

.env からは生成に使う2つの鍵だけを取り出し、生成の道具にだけ渡す。すでにある素材は作り直さない。
失敗したら、同じ物をすぐ流し直さず、サービス側の履歴を確かめる（二重に課金しない）。
"""
import os
import subprocess
import sys
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
TOOL = Path(os.environ.get("GAME_ASSET_TOOLS", ROOT.parent / "game-asset-tools")) / "assets.py"
KEYS = ("PIXELAB_KEY", "ESE_APIKEY")

env = dict(os.environ)
for line in (ROOT / ".env").read_text(encoding="utf-8").splitlines():
    name, _, value = line.partition("=")
    if name.strip() in KEYS:
        env[name.strip()] = value.strip().strip("\"'")
ids = [a for a in sys.argv[1:] if not a.startswith("--")]
extra = ["--execute"] if "--execute" in sys.argv else []


def make(name):
    p = subprocess.run([sys.executable, str(TOOL), "--catalog", str(ROOT / "tools/asset_catalog.json"),
                        "--root", str(ROOT), "--target", "unity", "--id", name, *extra],
                       env=env, capture_output=True, encoding="utf-8", errors="replace")
    return f"{name}: {p.returncode} {(p.stdout + p.stderr).strip()[-300:]}"


with ThreadPoolExecutor(3) as pool:
    for line in pool.map(make, ids):
        print(line)
