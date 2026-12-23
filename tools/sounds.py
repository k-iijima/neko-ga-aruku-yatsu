"""生成した音（Assets/Generated/sfx/ と music/、tools/make_assets.py）から使う所を切り出し、大きさをそろえて Assets/Art/Audio/ に置く。

    python tools/sounds.py        # 全部作り直す（課金なし）

- 切り出す秒は、波形と周波数の図を見て拾った物。元の音を作り直したら、拾い直す。
- ファイルの中では大きめにそろえる。鳴らす大きさは、ゲームの側（Assets/Game/View/SoundPlan.cs）が決める。
- 鳴き声と威嚇（cat_meow、cat_hiss）は、ユーザーが聞いて決めた物なので、ここでは触らない。
"""
import subprocess
from pathlib import Path
from typing import NamedTuple

import numpy as np
from scipy.ndimage import uniform_filter1d
from scipy.signal import butter, sosfiltfilt

ROOT = Path(__file__).resolve().parent.parent
SOURCE, OUT = ROOT / "Assets/Generated", ROOT / "Assets/Art/Audio"
RATE = 44100
PEAK = 0.70          # 短い音の、いちばん大きい所
LOOP_FADE = 2.0      # くり返す音の、終わりと始めを重ねる秒数


class Cut(NamedTuple):
    source: str
    start: float
    end: float
    low: float = 0.0         # これより低い音を落とす（Hz）
    high: float = 0.0        # これより高い音を落とす（Hz）
    fade_in: float = 0.003
    fade_out: float = 0.05
    rms: float = 0.0         # 0 なら PEAK にそろえる。0 より大きければ、音のある間の平均の大きさをこれにそろえる（息、車）


CUTS = {
    # 寝息。胸の上下（約1.25秒ずつ）に合わせて、吸う息と吐く息を分けておく
    "cat_breath_in": Cut("cat_breath_a", 0.300, 1.640, 250, 9000, fade_in=0.35, fade_out=0.40, rms=0.10),
    "cat_breath_out": Cut("cat_breath_a", 2.240, 3.500, 250, 7000, fade_in=0.12, fade_out=0.80, rms=0.08),
    # 鳥。一声ずつ。離れた所で鳴いているので、高い音を少し落とす
    **{f"amb_sparrow_{i}": Cut("amb_sparrow", t, t + 0.42, 1500, 8000, fade_out=0.2)
       for i, t in enumerate((0.08, 1.02, 2.00, 3.12, 4.40, 5.05), 1)},
    "amb_bulbul_1": Cut("amb_bulbul", 0.70, 1.90, 1200, 6000, fade_out=0.4),
    "amb_bulbul_2": Cut("amb_bulbul", 1.92, 3.10, 1200, 6000, fade_out=0.4),
    "amb_crow": Cut("amb_crow", 0.00, 4.60, 500, 4500, fade_in=0.05, fade_out=1.5),
    "amb_car": Cut("amb_car", 0.10, 9.80, 90, 5000, fade_in=1.0, fade_out=2.0, rms=0.12),
}


def load(name: str) -> np.ndarray:
    kind = "music" if name.startswith("music_") else "sfx"
    raw = subprocess.run(["ffmpeg", "-v", "error", "-i", str(SOURCE / kind / f"{name}.mp3"), "-f", "f32le", "-ac", "2", "-ar", str(RATE), "-"],
                         capture_output=True, check=True).stdout
    return np.frombuffer(raw, np.float32).reshape(-1, 2).astype(np.float64)


def band(x: np.ndarray, low: float, high: float) -> np.ndarray:
    if low:
        x = sosfiltfilt(butter(2, low, "highpass", fs=RATE, output="sos"), x, axis=0)
    if high:
        x = sosfiltfilt(butter(2, high, "lowpass", fs=RATE, output="sos"), x, axis=0)
    return x


def save(name: str, x: np.ndarray) -> None:
    peak = np.abs(x).max()
    if peak > 0.95:
        raise SystemExit(f"{name}: 音が割れる（{peak:.2f}）。rms を下げる")
    # ビットごとに同じ物ができるように、書き込んだ日時や通し番号を入れない
    subprocess.run(["ffmpeg", "-v", "error", "-y", "-f", "f32le", "-ar", str(RATE), "-ac", str(x.shape[1]), "-i", "-", "-map_metadata", "-1",
                    "-fflags", "+bitexact", "-flags:a", "+bitexact", "-serial_offset", "1", "-c:a", "libvorbis", "-q:a", "6", str(OUT / f"{name}.ogg")],
                   input=x.astype(np.float32).tobytes(), check=True)
    print(f"{name}: {len(x) / RATE:.2f} 秒、最大 {20 * np.log10(peak):.1f} dB、平均 {20 * np.log10(np.sqrt((x ** 2).mean())):.1f} dB")


def cut(c: Cut) -> np.ndarray:
    x = band(load(c.source).mean(1, keepdims=True), c.low, c.high)[round(c.start * RATE):round(c.end * RATE)]
    n, a, b = len(x), round(c.fade_in * RATE), round(c.fade_out * RATE)
    x = x * np.minimum(1, np.minimum(np.arange(n) / a, (n - 1 - np.arange(n)) / b))[:, None]
    if not c.rms:
        return x * PEAK / np.abs(x).max()
    level = np.sqrt(uniform_filter1d((x ** 2).mean(1), round(0.1 * RATE)))
    return x * c.rms / level[level > level.max() * 0.3].mean()


def town() -> np.ndarray:
    """遠くの街の音。途中の盛り上がり（19秒）が、くり返すたびに聞こえないように均し、終わりと始めを重ねて切れ目をなくす。"""
    x = band(load("amb_town"), 90, 6000)[round(0.8 * RATE):round(29.0 * RATE)]
    level = np.sqrt(uniform_filter1d((x ** 2).mean(1), RATE))
    x = x * (0.08 / level)[:, None]
    n = round(LOOP_FADE * RATE)
    k = np.linspace(0, np.pi / 2, n)[:, None]
    body = x[n:].copy()
    body[-n:] = body[-n:] * np.cos(k) + x[:n] * np.sin(k)      # 最後が x[n] の直前の音になるので、頭（x[n]）へ続く
    return body


class Tune(NamedTuple):
    level: float              # 350Hz より上の、平均の大きさ（dB）。スマホのスピーカーで聞こえるのは、ほぼここだけ
    start: float = 0.0        # くり返す曲の、使い始めの小節の頭（秒）
    length: float = 0.0       # くり返す長さ（秒）。小節の整数倍。0 なら、くり返さない
    end: float = 0.0          # くり返さない曲の、終わり（秒）
    seam: float = 0.03        # 継ぎ目で重ねる秒数
    warm: float = 0.0         # 太鼓の低い音の倍音を足す量。小さなスピーカーでも、打った所が分かるようにする


BAR_SNEAK, BAR_FACE = 240 / 90, 240 / 70      # 1小節の秒数（90拍、70拍）
TUNES = {
    # a は初めの4小節が太鼓だけなので、弦が入る所から使う。b は終わりの2小節で消えていくので、その前まで
    "music_sneak_a": Tune(-27, 4 * BAR_SNEAK, 6 * BAR_SNEAK, warm=0.5),
    "music_sneak_b": Tune(-25, 1 * BAR_SNEAK, 8 * BAR_SNEAK, warm=0.2),
    # 和音が A A B B と並び、5小節目で A に戻る
    "music_face_a": Tune(-23, 0.4, 4 * BAR_FACE, seam=0.35),
    "music_face_b": Tune(-22, 0.4, 4 * BAR_FACE, seam=0.35),
    "music_pounce_a": Tune(-17, end=3.2),
    "music_pounce_b": Tune(-17, end=2.6),
    "music_catch_a": Tune(-15.5, end=5.5),
    "music_catch_b": Tune(-16, end=5.0),
}


def tune(name: str, t: Tune) -> np.ndarray:
    x = load(name)
    if t.warm:
        low = band(x, 0, 250)
        x = band(x, 120, 0) + t.warm * band(np.tanh(low * 5 / np.abs(low).max()), 300, 2500)
    high = band(x, 350, 0)
    loud = high if t.length else high[:round(1.5 * RATE)]
    x = x * 10 ** (t.level / 20) / np.sqrt((loud ** 2).mean())
    over = np.abs(x) > 0.6                                     # 飛び出した所だけ、0.92 までに丸める
    x[over] = np.sign(x[over]) * (0.6 + 0.32 * np.tanh((np.abs(x[over]) - 0.6) / 0.32))
    if not t.length:
        x = x[:round(t.end * RATE)].copy()
        n = round(0.6 * RATE)
        x[-n:] *= np.linspace(1, 0, n)[:, None]
        return x
    a, n = round(t.start * RATE), round(t.seam * RATE)
    body = x[a:a + round(t.length * RATE)].copy()
    k = np.linspace(0, np.pi / 2, n)[:, None]
    body[-n:] = body[-n:] * np.cos(k) + x[a - n:a] * np.sin(k)
    return body


OUT.mkdir(parents=True, exist_ok=True)
for name, c in CUTS.items():
    save(name, cut(c))
save("amb_town", town())
for name, t in TUNES.items():
    save(name, tune(name, t))
