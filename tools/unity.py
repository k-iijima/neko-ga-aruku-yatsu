"""Unity をバッチで動かす。エディタを閉じてから使う。

    python tools/unity.py setup   # プロジェクトの設定をやり直す
    python tools/unity.py test    # EditMode のテスト
    python tools/unity.py shot <名前> [-views 0,8,16] [-game x,高さ,奥行き] [-stage]   # 3DGS を shots/ に撮る
    python tools/unity.py stage <名前> -line 高さ,奥行き -eye 高さ,奥行き             # 再生できる場面を組み立てる
    python tools/unity.py stage <名前> -cat -startX -6.3                               # ネコの場面を組み立てる（先に tools/pack_cat.py）
    python tools/unity.py film <名前> -game x,高さ,奥行き -kmh 40 -film 秒,fps [-ninja ...]   # 動画（shots/<名前>_film.mp4）
    python tools/unity.py android <名前>                                             # 開発用の Android 版（Builds/window-dev.apk）
    python tools/unity.py web <名前> [ほかの塀の名前 ...]                             # ブラウザ版（Builds/web）。Web Build Support が要る
"""
import subprocess
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
VERSION = (ROOT / "ProjectSettings" / "ProjectVersion.txt").read_text().split()[1]
UNITY = Path("D:/unity") / VERSION / "Editor" / "Unity.exe"
LOGS = ROOT / "Logs"


def run(name: str, *args: str, project: Path = ROOT) -> int:
    LOGS.mkdir(exist_ok=True)
    log = LOGS / f"{name}.log"
    cmd = [str(UNITY), "-batchmode", "-projectPath", str(project), "-logFile", str(log), *args]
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


def shot(name: str, *rest: str) -> int:
    code = run("shot", "-quit", "-executeMethod", "Window.EditorTools.Shot.Run", "-splat", name, *rest)
    for line in (LOGS / "shot.log").read_text(encoding="utf-8", errors="replace").splitlines():
        if line.startswith("[Shot]"):
            print(line)
    return code


def film(name: str, *rest: str) -> int:
    import shutil
    frames = ROOT / "shots" / f"{name}_film"
    shutil.rmtree(frames, ignore_errors=True)
    code = shot(name, *rest)
    if code != 0:
        return code
    fps = rest[rest.index("-film") + 1].split(",")[1]
    out = ROOT / "shots" / f"{name}_film.mp4"
    # -from を付けると、その秒より前のコマは書き出されない。連番は途中の番号から始まる
    first = min((int(f.stem) for f in frames.glob("*.png")), default=0)
    code = subprocess.run(["ffmpeg", "-y", "-loglevel", "error", "-framerate", fps, "-start_number", str(first), "-i", str(frames / "%04d.png"),
                           "-c:v", "libx264", "-pix_fmt", "yuv420p", "-crf", "18", str(out)]).returncode
    if code == 0:
        import film_sound
        silent = out.with_name(f"{name}_silent.mp4")
        out.replace(silent)
        if not film_sound.attach(silent, first / float(fps), out):
            silent.replace(out)
    print("film:", out if code == 0 else "ffmpeg が失敗")
    return code


def stage(name: str, *rest: str) -> int:
    code = run("stage", "-quit", "-executeMethod", "Window.EditorTools.StageBuilder.Run", "-splat", name, *rest)
    print("stage:", f"Assets/DevData/{name}.unity" if code == 0 else f"失敗 ({code})。Logs/stage.log を見る")
    return code


def android(name: str) -> int:
    code = run("android", "-quit", "-buildTarget", "Android", "-executeMethod", "Window.EditorTools.AndroidBuild.Run", "-splat", name)
    for line in (LOGS / "android.log").read_text(encoding="utf-8", errors="replace").splitlines():
        if line.startswith("[Build]"):
            print(line)
    return code


def web(name: str, *others: str) -> int:
    import shutil
    import web_project
    if not (UNITY.parent / "Data/PlaybackEngines/WebGLSupport").exists():
        print("web: Unity Hub で Web Build Support を入れてから流す")
        return 1
    web_project.main([name, *others])
    out = {tex: ROOT / "Builds" / f"web_{tex.lower()}" / "web" for tex in ("DXT", "ASTC")}
    for tex, folder in out.items():
        shutil.rmtree(folder, ignore_errors=True)
        code = run("web", "-quit", "-buildTarget", "WebGL", "-executeMethod", "Window.EditorTools.WebBuild.Run", "-splat", name,
                   "-tex", tex, "-out", str(folder), project=web_project.OUT)
        for line in (LOGS / "web.log").read_text(encoding="utf-8", errors="replace").splitlines():
            if line.startswith("[Build]"):
                print(tex, line)
        if code != 0:
            return code
    # プログラムは同じなので、スマホ向けは絵の入ったデータだけを足す（index.html が選ぶ）
    site = ROOT / "Builds" / "web"
    shutil.rmtree(site, ignore_errors=True)
    shutil.copytree(out["DXT"], site)
    (site / ".nojekyll").touch()
    for data in (out["ASTC"] / "Build").glob("*.data*"):
        shutil.copy2(data, site / "Build" / f"astc-{data.name}")
    for f in sorted(site.rglob("*")):
        if f.is_file() and f.stat().st_size > 1e6:
            print(f"  {f.relative_to(site)} {f.stat().st_size / 1e6:.1f} MB", "★100MBを超えて置けない" if f.stat().st_size > 100 * 2**20 else "")
    return 0


COMMANDS = {"setup": setup, "test": test, "shot": shot, "film": film, "stage": stage, "android": android, "web": web}

if __name__ == "__main__":
    if len(sys.argv) < 2 or sys.argv[1] not in COMMANDS:
        print(__doc__)
        sys.exit(2)
    sys.exit(COMMANDS[sys.argv[1]](*sys.argv[2:]))
