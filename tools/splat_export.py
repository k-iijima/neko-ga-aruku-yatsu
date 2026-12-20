"""学習した 3DGS（gaussians.ply）を、Unity の向き固定の表示が読む形に書き出す。

    python tools/splat_export.py data/out/<名前>/gaussians.ply data/scenes/<名前>/scene.json <名前> [線の奥行き ...]

出力は Assets/DevData/<名前>.bytes と <名前>.views.json。

- 座標を Unity（左手系、X = 進む向き、Y = 上、Z = 窓の外）に直す。
- 色は、ガウシアンが画面の横の真ん中に来たときの見え方で固定する（視点で変わる成分を焼く）。
- 奥行きで薄い層に分け、層は奥から手前の順、層の中は x の順に並べる。カメラの見る範囲が +Z の側に収まるかぎり、
  層の順は視点が動いても変わらないので、実行時に並べ替えない。層の中が x の順なので、画面に入る範囲だけを
  二分探索で取り出して描ける。層の中の前後は入れ替わりうるので、層は薄くする（厚さは奥行きの約1%）。
- 忍者が走る線の奥行き（Unity の z）を渡すと、そこをちょうど層の境目にする。線の上の板が、手前の物に正しく隠れる。
"""
import json
import struct
import sys
from pathlib import Path

import numpy as np
from plyfile import PlyData

ROOT = Path(__file__).resolve().parent.parent
MAGIC, VERSION, HEADER_SIZE = b"WSPL", 2, 64
SLAB = np.dtype([("z_near", "<f4"), ("z_far", "<f4"), ("start", "<u4"), ("count", "<u4")])
SLAB_NEAREST, SLAB_RATIO = 0.5, 1.01      # いちばん手前の境目（カメラの線からの距離、m）と、隣の境目との比
SPLAT = np.dtype([("pos", "<f4", 3), ("cov_a", "<f4", 3), ("cov_b", "<f4", 3), ("color", "u1", 4)])
P = np.array([[1, 0, 0], [0, 0, 1], [0, 1, 0]], np.float64)      # 場面 (x,y,z) -> Unity (x,z,y)

C0 = 0.28209479177387814
C1 = 0.4886025119029199
C2 = [1.0925484305920792, -1.0925484305920792, 0.31539156525252005, -1.0925484305920792, 0.5462742152960396]
C3 = [-0.5900435899266435, 2.890611442640554, -0.4570457994644658, 0.3731763325901154,
      -0.4570457994644658, 1.445305721320277, -0.5900435899266435]


def eval_sh(sh: np.ndarray, d: np.ndarray) -> np.ndarray:
    """sh は [N, K, 3]、d は [N, 3] の単位ベクトル。INRIA の実装と同じ式。"""
    x, y, z = d[:, 0:1], d[:, 1:2], d[:, 2:3]
    c = C0 * sh[:, 0]
    k = sh.shape[1]
    if k > 1:
        c = c - C1 * y * sh[:, 1] + C1 * z * sh[:, 2] - C1 * x * sh[:, 3]
    if k > 4:
        xx, yy, zz, xy, yz, xz = x * x, y * y, z * z, x * y, y * z, x * z
        c = (c + C2[0] * xy * sh[:, 4] + C2[1] * yz * sh[:, 5] + C2[2] * (2 * zz - xx - yy) * sh[:, 6]
             + C2[3] * xz * sh[:, 7] + C2[4] * (xx - yy) * sh[:, 8])
    if k > 9:
        c = (c + C3[0] * y * (3 * xx - yy) * sh[:, 9] + C3[1] * xy * z * sh[:, 10]
             + C3[2] * y * (4 * zz - xx - yy) * sh[:, 11] + C3[3] * z * (2 * zz - 3 * xx - 3 * yy) * sh[:, 12]
             + C3[4] * x * (4 * zz - xx - yy) * sh[:, 13] + C3[5] * z * (xx - yy) * sh[:, 14]
             + C3[6] * x * (xx - 3 * yy) * sh[:, 15])
    return np.clip(c + 0.5, 0, 1)


def main() -> None:
    ply, scene_json, name = Path(sys.argv[1]), Path(sys.argv[2]), sys.argv[3]
    lines = [float(a) for a in sys.argv[4:]]
    v = PlyData.read(str(ply))["vertex"].data
    n = len(v)
    means = np.stack([v["x"], v["y"], v["z"]], -1).astype(np.float64)
    opacity = 1 / (1 + np.exp(-v["opacity"].astype(np.float64)))
    scales = np.exp(np.stack([v[f"scale_{i}"] for i in range(3)], -1).astype(np.float64))
    q = np.stack([v[f"rot_{i}"] for i in range(4)], -1).astype(np.float64)
    q /= np.linalg.norm(q, axis=1, keepdims=True)
    rest = sorted((p for p in v.dtype.names if p.startswith("f_rest_")), key=lambda s: int(s[7:]))
    sh = np.zeros((n, 1 + len(rest) // 3, 3))
    sh[:, 0] = np.stack([v[f"f_dc_{i}"] for i in range(3)], -1)
    if rest:
        sh[:, 1:] = np.stack([v[p] for p in rest], -1).reshape(n, 3, -1).transpose(0, 2, 1)

    meta = json.loads(scene_json.read_text(encoding="utf-8"))
    side_cam = meta["frames"][0].get("camera")
    side = [f for f in meta["frames"] if f.get("camera") == side_cam]
    centers = np.array([np.array(f["c2w"])[:3, 3] for f in side])
    cam_y, cam_z = centers[:, 1].mean(), centers[:, 2].mean()

    d = np.stack([np.zeros(n), means[:, 1] - cam_y, means[:, 2] - cam_z], -1)
    d /= np.maximum(np.linalg.norm(d, axis=1, keepdims=True), 1e-9)
    rgb = eval_sh(sh, d)

    w, x, y, z = q.T
    rot = np.stack([1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w),
                    2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w),
                    2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)], -1).reshape(n, 3, 3)
    m = rot * scales[:, None, :]
    cov = P @ (m @ m.transpose(0, 2, 1)) @ P.T
    pos = means @ P.T

    keep = (opacity > 0.02) & np.isfinite(cov).all((1, 2)) & np.isfinite(pos).all(1)
    order = np.flatnonzero(keep)
    z = pos[order, 2]
    steps = int(np.ceil(np.log(max(z.max() - cam_y, 1.0) / SLAB_NEAREST) / np.log(SLAB_RATIO))) + 1
    edges = np.unique(np.concatenate([cam_y + SLAB_NEAREST * SLAB_RATIO ** np.arange(steps + 1), lines]))
    layer = np.searchsorted(edges, z, side="right")        # 0 = いちばん手前（境目より手前の物もここ）
    order = order[np.lexsort((pos[order, 0], -layer))]      # 層は奥から、層の中は x の小さい順
    layer = np.searchsorted(edges, pos[order, 2], side="right")
    ids, starts, counts = np.unique(-layer, return_index=True, return_counts=True)
    slabs = np.zeros(len(ids), SLAB)
    for i, (neg, start, count) in enumerate(zip(ids, starts, counts)):
        k = -neg
        slabs[i] = (edges[k - 1] if k > 0 else -1e9, edges[k] if k < len(edges) else 1e9, start, count)

    out = np.zeros(len(order), SPLAT)
    out["pos"] = pos[order]
    c = cov[order]
    out["cov_a"] = np.stack([c[:, 0, 0], c[:, 0, 1], c[:, 0, 2]], -1)
    out["cov_b"] = np.stack([c[:, 1, 1], c[:, 1, 2], c[:, 2, 2]], -1)
    out["color"][:, :3] = np.round(rgb[order] * 255)
    out["color"][:, 3] = np.round(opacity[order] * 255)

    dst = ROOT / "Assets" / "DevData"
    dst.mkdir(parents=True, exist_ok=True)
    header = MAGIC + struct.pack("<IIffffI", VERSION, len(out), cam_z, cam_y, centers[:, 0].min(), centers[:, 0].max(), len(slabs))
    (dst / f"{name}.bytes").write_bytes(header.ljust(HEADER_SIZE, b"\0") + slabs.tobytes() + out.tobytes())

    views = []
    for f in meta["frames"]:
        if f["split"] != "test":
            continue
        c2w = np.array(f["c2w"])
        r = c2w[:3, :3]
        world_to_view = np.stack([P @ r[:, 0], -(P @ r[:, 1]), P @ r[:, 2]])
        views.append({"image": f["image"], "w": f["w"], "h": f["h"], "fx": f["fx"], "fy": f["fy"],
                      "cx": f["cx"], "cyUp": f["h"] - f["cy"], "pos": (P @ c2w[:3, 3]).tolist(),
                      "worldToView": world_to_view.reshape(-1).tolist()})
    (dst / f"{name}.views.json").write_text(json.dumps({"views": views}), encoding="utf-8")
    print(f"層 {len(slabs)}。", end="")
    print(f"{len(out):,} 個（元は {n:,} 個）、{(HEADER_SIZE + out.nbytes) / 1e6:.0f} MB、確認用の視点 {len(views)}。"
          f"カメラの線は 高さ {cam_z:.2f} m、奥行き {cam_y:.2f} m")


if __name__ == "__main__":
    main()
