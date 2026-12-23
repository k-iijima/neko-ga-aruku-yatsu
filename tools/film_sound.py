"""撮った動画に、ゲームで鳴る音を付ける。tools/unity.py film が最後に呼ぶ。

    python tools/film_sound.py 動画 始めの秒 出力       # 直前の撮影の記録（Logs/shot.log）から付け直す

いつ、どの音を、どの大きさで鳴らすかは、撮影の記録に残した SoundPlan の決めたとおり。ここでは決めない。
"""
import re
import subprocess
import sys
from functools import lru_cache
from pathlib import Path

import numpy as np

ROOT = Path(__file__).resolve().parent.parent
RATE = 44100


@lru_cache(None)
def load(name: str) -> np.ndarray:
    raw = subprocess.run(["ffmpeg", "-v", "error", "-i", str(ROOT / f"Assets/Art/Audio/{name}.ogg"), "-f", "f32le", "-ac", "2", "-ar", str(RATE), "-"],
                         capture_output=True, check=True).stdout
    return np.frombuffer(raw, np.float32).reshape(-1, 2)


def mix(shots: list[list[str]], start: float, seconds: float) -> np.ndarray:
    plan = (ROOT / "Assets/Game/View/SoundPlan.cs").read_text(encoding="utf-8")
    town = load("amb_town") * float(re.search(r"TownVolume = ([\d.]+)f", plan)[1])
    out = town[np.arange(round(seconds * RATE)) % len(town)].astype(np.float64)
    for at, name, *rest in shots:
        volume, pitch, pan, pan_to = map(float, rest)
        x = load(name)
        n = int(len(x) / pitch)
        pos = np.arange(n) * pitch
        x = np.stack([np.interp(pos, np.arange(len(x)), x[:, c]) for c in (0, 1)], 1) * volume
        side = np.linspace(pan, pan_to, n)
        x *= np.stack([np.minimum(1, 1 - side), np.minimum(1, 1 + side)], 1)
        i = round((float(at) - start) * RATE)
        a, b = max(0, i), min(len(out), i + n)
        if a < b:
            out[a:b] += x[a - i:b - i]
    return out


def add_music(out: np.ndarray, lines: list[str], start: float) -> None:
    """曲を重ねる。記録は、コマごとの「コマ/名前/頭から鳴らした回数/大きさ」。音が消えている間は止まり、続きから鳴る（MusicPlayer と同じ）。"""
    fps, *cells = lines[-1].split(":", 1)[1].split()
    step = RATE / float(fps)
    playing: dict[str, tuple[str, int, float, int]] = {}      # 曲の種類 → 鳴らし始めの印、使った長さ、直前の大きさ、直前のコマ
    for frame, name, starts, volume in (c.split("/") for c in cells):
        frame, volume = int(frame), float(volume)
        x = load(name)
        mark, used, last, before = playing.get(name, ("", 0, 0.0, -9))
        if mark != starts:
            used, last = 0, 0.0 if volume < 0.5 else volume
        elif frame != before + 1:
            last = 0.0
        a, b = round(frame * step), round((frame + 1) * step)
        pos = used + np.arange(b - a)
        loop = any(k in name for k in ("sneak", "face"))
        part = x[pos % len(x)] if loop else np.where((pos < len(x))[:, None], x[np.minimum(pos, len(x) - 1)], 0)
        i = a - round(start * RATE)
        gain = np.linspace(last, volume, b - a)[:, None]
        lo, hi = max(0, -i), min(b - a, len(out) - i)
        if lo < hi:
            out[i + lo:i + hi] += (part * gain)[lo:hi]
        playing[name] = (starts, used + b - a, volume, frame)


def attach(film: Path, start: float, out: Path) -> bool:
    log = (ROOT / "Logs/shot.log").read_text(encoding="utf-8", errors="replace").splitlines()
    lines = [s for s in log if s.startswith("[Shot] 音:")]
    if not lines:
        return False
    shots = [s.split("/") for s in lines[-1].split(":", 1)[1].split()]
    seconds = float(subprocess.run(["ffprobe", "-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", str(film)],
                                   capture_output=True, check=True, text=True).stdout)
    x = mix(shots, start, seconds)
    music = [s for s in log if s.startswith("[Shot] 曲:")]
    if music:
        add_music(x, music, start)
    if np.abs(x).max() > 1:
        print(f"film_sound: 音が割れる所がある（最大 {np.abs(x).max():.2f}）")
    subprocess.run(["ffmpeg", "-v", "error", "-y", "-i", str(film), "-f", "f32le", "-ar", str(RATE), "-ac", "2", "-i", "-", "-c:v", "copy", "-c:a", "aac", "-b:a", "192k",
                    "-movflags", "+faststart", str(out)], input=np.clip(x, -1, 1).astype(np.float32).tobytes(), check=True)
    return True


if __name__ == "__main__":
    print(attach(Path(sys.argv[1]), float(sys.argv[2]), Path(sys.argv[3])))
