"""Firebase App Distribution に、書き出した APK を上げる。

    python tools/deploy.py "変更点の一言"                   上げるだけ（誰にも通知しない）
    python tools/deploy.py "変更点の一言" --groups debug    グループに配る（テスターにメールが届く）

先に python tools/unity.py android <名前> で書き出しておく。上げる前に、毎回ユーザーに確かめること（AGENTS.md）。
鍵はリポジトリに置かない。環境変数 GOOGLE_APPLICATION_CREDENTIALS か FIREBASE_KEY で、鍵のファイルの場所を渡す。
アプリは、InfiniteWalker の Firebase プロジェクトに「ネコ試作 Android」（dev.window.prototype）として登録してある
（2026-12-21、ユーザー）。題名が決まったら、新しい id で登録し直す。
"""
import os
import shutil
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
PROJECT = "infinitewalker-f3a00"
APP = "1:631970548044:android:a47c5d48cae5461206a7e9"
APK = ROOT / "Builds/window-dev.apk"

key = os.environ.get("GOOGLE_APPLICATION_CREDENTIALS") or os.environ.get("FIREBASE_KEY")
if not key or not Path(key).is_file():
    sys.exit("鍵のファイルの場所を、環境変数 GOOGLE_APPLICATION_CREDENTIALS か FIREBASE_KEY で渡す")
if len(sys.argv) < 2 or sys.argv[1].startswith("--"):
    sys.exit(__doc__)
if not APK.is_file():
    sys.exit("先に python tools/unity.py android <名前> で書き出す")

args = ["appdistribution:distribute", str(APK), "--app", APP, "--project", PROJECT,
        "--release-notes", sys.argv[1], "--non-interactive", *sys.argv[2:]]
env = {**os.environ, "GOOGLE_APPLICATION_CREDENTIALS": key}
p = subprocess.run([shutil.which("npx") or "npx", "--yes", "firebase-tools@latest", *args], env=env,
                   stdout=subprocess.PIPE, stderr=subprocess.STDOUT, encoding="utf-8", errors="replace", timeout=900)
# 一時的なダウンロード用のリンクは、合言葉を含むので出さない。
for line in p.stdout.splitlines():
    if "token=" not in line and not line.startswith("npm "):
        print(line)
sys.exit(p.returncode)
