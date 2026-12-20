"""塀のコンクリートの肌（細かい凹凸）の模様を、4K の画像から作る。景色の塀に重ねて、ぼけを減らすのに使う。

    python tools/wall_detail.py <4Kの画像> <名前> [塀までの距離m 画像の横の画角(度)]

景色の 3DGS は動画から作るので、動画にない細部は出ない。4K の動画でも、ブロックの肌は出なかった（決定ログ 2026-12-21）。
画像生成で作った最初の1コマには肌が出ているので、そこからブロックの面の中だけを切り出し、大きな明暗（汚れ、影）を
引いて細かい凹凸だけを残し、継ぎ目なく繰り返せる模様にする。描くときは、この模様を塀の面の位置に固定して、
塀の粒の明るさに掛ける（Splat.shader）。

出力は Assets/DevData/<名前>.detail.png（灰色。0.5 が「変えない」）と、1回の繰り返しの実寸（m）。
"""
import json
import sys
from pathlib import Path

import cv2
import numpy as np

ROOT = Path(__file__).resolve().parent.parent
COLS, ROWS = 6, 4
BLEND = 24               # 切り出した面どうしをなじませる幅（画素）
SOFT = 10.0              # これより大きな明暗は、汚れや影として引く（画素）
CONTRAST = 0.5           # 灰色の値で、凹凸の標準偏差をこの割合にそろえる（0.5 ± 0.5×これ）


def interiors(gray: np.ndarray) -> list:
    """ブロックの面の中（目地を含まない四角）を探す。目地は、長く続く暗い線。"""
    h, w = gray.shape
    flat = gray - cv2.GaussianBlur(gray, (0, 0), 40)
    rows = cv2.blur(flat, (301, 1)).mean(axis=1)       # 横に長い暗い線が通る行
    cols_all = []
    joint_rows = [y for y in range(h) if rows[y] < rows.mean() - 1.5 * rows.std()]
    bands, start = [], 0
    for y in joint_rows + [h]:
        if y - start > 120:
            bands.append((start + 14, y - 14))
        start = y + 1
    out = []
    for y0, y1 in bands:
        cols = cv2.blur(flat[y0:y1], (1, y1 - y0 - 1)).mean(axis=0)
        joint_cols = [x for x in range(w) if cols[x] < cols.mean() - 1.5 * cols.std()]
        start = 0
        for x in joint_cols + [w]:
            if x - start > 300:
                out.append((start + 14, y0, x - 14, y1))
            start = x + 1
    return out


def main() -> None:
    image, name = sys.argv[1], sys.argv[2]
    distance = float(sys.argv[3]) if len(sys.argv) > 3 else 3.05
    fov = float(sys.argv[4]) if len(sys.argv) > 4 else 42.0
    img = cv2.imread(image)
    h, w = img.shape[:2]
    gray = cv2.cvtColor(img, cv2.COLOR_BGR2GRAY).astype(np.float32)
    # 塀は画面の下半分にある。そこからブロックの面を集める
    region = gray[int(h * 0.42):int(h * 0.62)]
    boxes = interiors(region)
    if len(boxes) < 4:
        raise SystemExit(f"ブロックの面が見つからない（{len(boxes)} 個）")
    bw = min(b[2] - b[0] for b in boxes)
    bh = min(b[3] - b[1] for b in boxes)
    patches = []
    for x0, y0, x1, y1 in boxes:
        p = region[y0:y0 + bh, x0:x0 + bw]
        p = p - cv2.GaussianBlur(p, (0, 0), SOFT)
        patches.append(p / max(1e-3, p.std()))
    # 面を横 COLS × 縦 ROWS に並べ、境目をなじませ、端どうしもなじませて、継ぎ目なく繰り返せるようにする。
    # 並べる数が少ないと、同じ模様が短い間隔でくり返して見える
    step_x, step_y = bw - BLEND, bh - BLEND
    tile = np.zeros((ROWS * step_y, COLS * step_x), np.float32)
    weight = np.zeros_like(tile)
    ramp_x = np.minimum(1.0, np.minimum(np.arange(bw) + 1, bw - np.arange(bw)) / BLEND)
    ramp_y = np.minimum(1.0, np.minimum(np.arange(bh) + 1, bh - np.arange(bh)) / BLEND)
    mask = np.outer(ramp_y, ramp_x).astype(np.float32)
    for k in range(ROWS * COLS):
        p = patches[k % len(patches)]
        oy, ox = (k // COLS) * step_y, (k % COLS) * step_x
        ys = (oy + np.arange(bh)) % tile.shape[0]
        xs = (ox + np.arange(bw)) % tile.shape[1]
        tile[np.ix_(ys, xs)] += p * mask
        weight[np.ix_(ys, xs)] += mask
    tile /= np.maximum(weight, 1e-3)
    tile = tile / max(1e-3, tile.std())
    out = np.clip(0.5 + 0.5 * CONTRAST * tile * 0.5, 0, 1)
    per_m = w / (2 * distance * np.tan(np.radians(fov / 2)))       # 塀の面での、1m あたりの画素数
    size = (tile.shape[1] / per_m, tile.shape[0] / per_m)
    dst = ROOT / "Assets" / "DevData" / f"{name}.detail.png"
    cv2.imwrite(str(dst), (out * 255 + 0.5).astype(np.uint8))
    (ROOT / "Assets" / "DevData" / f"{name}.detail.json").write_text(json.dumps({"width_m": size[0], "height_m": size[1]}), encoding="utf-8")
    print(f"面 {len(boxes)} 個から {tile.shape[1]}x{tile.shape[0]} の模様。1回の繰り返しは {size[0]:.2f}m x {size[1]:.2f}m -> {dst}")


if __name__ == "__main__":
    main()
