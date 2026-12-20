"""Unity をバッチで動かす。エディタを閉じてから使う。

    python tools/unity.py setup   # プロジェクトの設定をやり直す
    python tools/unity.py test    # EditMode のテスト
"""
import subprocess
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
VERSION = (ROOT / "ProjectSettings" / "ProjectVersion.txt").read_text().split()[1]
UNITY = Path("D:/unity") / VERSION / "Editor" / "Unity.exe"
LOGS = ROOT / "Logs"


def run(name: str, *args: str) -> int:
    LOGS.mkdir(exist_ok=True)
    log = LOGS / f"{name}.log"
    cmd = [str(UNITY), "-batchmode", "-projectPath", str(ROOT), "-logFile", str(log), *args]
    code = subprocess.run(cmd).returncode
    errors = [line for line in log.read_text(encoding="utf-8", errors="replace").splitlines()
              if "error CS" in line or "Exception:" in line]
    for line in dict.fromkeys(errors):
        print(line)
    return code


def setup() -> int:
    code = run("setup", "-quit", "-executeMethod", "Window.EditorTools.Setup.Run")
    print("setup:", "ok" if code == 0 else f"失敗 ({code})。Logs/setup.log を見る")
    return code


def test() -> int:
    result = LOGS / "editmode.xml"
    result.unlink(missing_ok=True)
    code = run("test", "-runTests", "-testPlatform", "EditMode", "-testResults", str(result))
    if not result.exists():
        print(f"test: 結果がない ({code})。Logs/test.log を見る")
        return code or 1
    root = ET.parse(result).getroot()
    print(f"test: 合格 {root.get('passed')} / 失敗 {root.get('failed')} / 全 {root.get('total')}")
    for case in root.iter("test-case"):
        if case.get("result") == "Failed":
            print("  失敗:", case.get("fullname"))
            print("   ", (case.findtext("failure/message") or "").strip())
    return 0 if root.get("failed") == "0" and code == 0 else 1


COMMANDS = {"setup": setup, "test": test}

if __name__ == "__main__":
    if len(sys.argv) != 2 or sys.argv[1] not in COMMANDS:
        print(__doc__)
        sys.exit(2)
    sys.exit(COMMANDS[sys.argv[1]]())
