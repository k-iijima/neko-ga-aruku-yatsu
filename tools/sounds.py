"""生成した音（Assets/Generated/sfx/、tools/make_assets.py）から使う所を切り出し、大きさをそろえて Assets/Art/Audio/ に置く。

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
SOURCE, OUT = ROOT / "Assets/Generated/sfx", ROOT / "Assets/Art/Audio"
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
    rms: float = 0.0         # 0 なら PEAK にそろえる。0 より大きければ、音のある間の平均の大きさをこれにそろえる（息、擦れる音）


CUTS = {
    # 着地。前足と後ろ足の2拍。スマホのスピーカーは低い音が出ないので、ごく低い所は落として、出る所を大きくする
    "cat_land_1": Cut("cat_land_a", 0.285, 0.70, 280, 5000, fade_out=0.2),
    "cat_land_2": Cut("cat_land_b", 0.000, 0.42, 110, 4000, fade_out=0.2),
    # 爪が角に掛かる音、後ろ足が壁を掻く音、すべり落ちる音
    "cat_claw_hook": Cut("cat_claw_b", 0.270, 0.520, 500, fade_out=0.06),
    "cat_claw_scrape_1": Cut("cat_claw_b", 0.555, 0.720, 500, fade_in=0.01, fade_out=0.05),
    "cat_claw_scrape_2": Cut("cat_claw_b", 0.700, 0.870, 500, fade_in=0.01, fade_out=0.03),
    "cat_claw_scrape_3": Cut("cat_claw_a", 0.460, 0.660, 700, fade_in=0.01, fade_out=0.08),
    "cat_claw_slide": Cut("cat_claw_c", 0.300, 0.880, 900, fade_in=0.05, fade_out=0.25, rms=0.09),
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
    raw = subprocess.run(["ffmpeg", "-v", "error", "-i", str(SOURCE / f"{name}.mp3"), "-f", "f32le", "-ac", "2", "-ar", str(RATE), "-"],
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


def pats() -> np.ndarray:
    """着地の3つ目。離れて鳴る3回の「ぽん」から2つ取り、前足、後ろ足の間合いに詰める。高い音が強いので、大きく落とす。"""
    x = band(load("cat_land_c").mean(1, keepdims=True), 110, 1800)
    front, hind = x[round(0.33 * RATE):round(0.60 * RATE)], x[round(0.655 * RATE):round(0.95 * RATE)]
    gap = round(0.085 * RATE)
    y = np.zeros((gap + len(hind), 1))
    y[:len(front)] += front * 0.8 / np.abs(front).max()
    y[gap:] += hind / np.abs(hind).max()
    y *= np.minimum(1, (len(y) - 1 - np.arange(len(y))) / (0.12 * RATE))[:, None]
    return y * PEAK / np.abs(y).max()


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


OUT.mkdir(parents=True, exist_ok=True)
for name, c in CUTS.items():
    save(name, cut(c))
save("cat_land_3", pats())
save("amb_town", town())
