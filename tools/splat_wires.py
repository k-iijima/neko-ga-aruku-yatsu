"""描き足す電線の位置を決める。電柱から、家の軒先へ引き込む線。

    python tools/splat_wires.py <名前> --pole x,奥行き,高さ [--pole ...]

入力は Assets/DevData/<名前>.roofs.json（tools/splat_roofs.py が拾った軒先）。出力は Assets/DevData/<名前>.wires.json。

景色の粒では、電線はにじんで何重にも見える（奥行きが決まらないため）。粒の電線は tools/splat_clean.py で消し、
代わりに、位置の決まった細い線を描く。引き込み線は、電柱の上（--pole の高さ）から、家ごとの軒先へ張る。
線の太さとたるみは、実物の引き込み線の目安（太さ 約1cm、たるみは長さの 3〜4%）。
"""
import json
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
THICK = 0.008            # 線の太さ（m）
SAG = 0.035              # たるみ（長さに対する割合）
GAP = 1.5                # 軒先どうしがこれ以上離れていれば、別の家とみなす（m）


def main() -> None:
    name = sys.argv[1]
    poles = [[float(v) for v in sys.argv[i + 1].split(",")] for i, a in enumerate(sys.argv) if a == "--pole"]
    data = ROOT / "Assets" / "DevData"
    edges = sorted(json.loads((data / f"{name}.roofs.json").read_text(encoding="utf-8"))["edges"], key=lambda e: e["x"])
    houses, group = [], []
    for e in edges:
        if group and e["x"] - group[-1]["x"] > GAP:
            houses.append(group)
            group = []
        group.append(e)
    if group:
        houses.append(group)
    wires = []
    for house in houses:
        x = sum(e["x"] for e in house) / len(house)
        px, pz, ph = min(poles, key=lambda p: abs(p[0] - x))
        # 軒先のうち、電柱に近いほうの端へ張る。受け口は軒のすぐ下
        end = min(house, key=lambda e: abs(e["x"] - px))
        wires.append({"from": [px, ph, pz], "to": [end["x"], end["y"] - 0.05, end["z"] + 0.05], "sag": SAG, "thick": THICK})
        # 電話線は、少し下から、もう1本
        wires.append({"from": [px, ph - 0.6, pz], "to": [end["x"] + 0.25, end["y"] - 0.12, end["z"] + 0.05], "sag": SAG * 1.3, "thick": THICK * 0.8})
    (data / f"{name}.wires.json").write_text(json.dumps({"wires": wires}), encoding="utf-8")
    print(f"家 {len(houses)} 軒へ、線 {len(wires)} 本")
    for w in wires:
        print("  ", [round(v, 2) for v in w["from"]], "->", [round(v, 2) for v in w["to"]])


if __name__ == "__main__":
    main()
