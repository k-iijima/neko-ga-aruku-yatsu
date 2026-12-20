"""Argoverse 2 の記録を、real3d の学習が読める場面（scene.json）に変える。

    python tools/av2_prepare.py <log> <場面の名前> ring_side_left ring_front_left ring_rear_left

場面の座標は右手系で、x = 進む向き、y = 左、z = 上、原点 = 走った道の真ん中。単位はメートル。
出力は data/scenes/<名前>/ の scene.json、points_init.ply、images/、depth/。
"""
import json
import sys
from pathlib import Path

import cv2
import numpy as np
import pandas as pd

ROOT = Path(__file__).resolve().parent.parent
DEPTH_UNIT = 0.005          # 16ビットで327mまで
TEST_EVERY = 10
VOXEL = 0.08


def quat_to_mat(qw, qx, qy, qz) -> np.ndarray:
    n = np.sqrt(qw * qw + qx * qx + qy * qy + qz * qz)
    qw, qx, qy, qz = qw / n, qx / n, qy / n, qz / n
    return np.array([
        [1 - 2 * (qy * qy + qz * qz), 2 * (qx * qy - qz * qw), 2 * (qx * qz + qy * qw)],
        [2 * (qx * qy + qz * qw), 1 - 2 * (qx * qx + qz * qz), 2 * (qy * qz - qx * qw)],
        [2 * (qx * qz - qy * qw), 2 * (qy * qz + qx * qw), 1 - 2 * (qx * qx + qy * qy)]])


def se3(row) -> np.ndarray:
    m = np.eye(4)
    m[:3, :3] = quat_to_mat(row.qw, row.qx, row.qy, row.qz)
    m[:3, 3] = [row.tx_m, row.ty_m, row.tz_m]
    return m


class Poses:
    """時刻ごとの車の位置。間の時刻は、前後の記録を直線でつなぐ。"""

    def __init__(self, df: pd.DataFrame):
        df = df.sort_values("timestamp_ns").reset_index(drop=True)
        self.ts = df["timestamp_ns"].to_numpy()
        self.mats = np.stack([se3(r) for r in df.itertuples()])

    def at(self, ts: int) -> np.ndarray:
        i = int(np.clip(np.searchsorted(self.ts, ts), 1, len(self.ts) - 1))
        t0, t1 = self.ts[i - 1], self.ts[i]
        a = float(np.clip((ts - t0) / max(t1 - t0, 1), 0, 1))
        m0, m1 = self.mats[i - 1], self.mats[i]
        out = np.eye(4)
        out[:3, 3] = (1 - a) * m0[:3, 3] + a * m1[:3, 3]
        # 記録の間隔は数十ミリ秒で回転はごく小さいので、行列を混ぜて直交に戻す
        u, _, vt = np.linalg.svd((1 - a) * m0[:3, :3] + a * m1[:3, :3])
        out[:3, :3] = u @ vt
        return out


def scene_from_city(poses: Poses) -> np.ndarray:
    pos = poses.mats[:, :3, 3]
    origin = pos.mean(0)
    x = pos[-1] - pos[0]
    x[2] = 0
    x /= np.linalg.norm(x)
    z = np.array([0.0, 0.0, 1.0])
    y = np.cross(z, x)
    m = np.eye(4)
    m[:3, :3] = np.stack([x, y, z])
    m[:3, 3] = -m[:3, :3] @ origin
    return m


def project(pts_cam: np.ndarray, k: np.ndarray, w: int, h: int):
    z = pts_cam[:, 2]
    ok = z > 0.5
    u = np.full(len(z), -1.0)
    v = np.full(len(z), -1.0)
    u[ok] = k[0, 0] * pts_cam[ok, 0] / z[ok] + k[0, 2]
    v[ok] = k[1, 1] * pts_cam[ok, 1] / z[ok] + k[1, 2]
    ok &= (u >= 0) & (u < w - 1) & (v >= 0) & (v < h - 1)
    return u, v, ok


def main() -> None:
    log, name, cams = sys.argv[1], sys.argv[2], sys.argv[3:]
    src = ROOT / "data" / "av2" / log
    out = ROOT / "data" / "scenes" / name
    (out / "images").mkdir(parents=True, exist_ok=True)
    (out / "depth").mkdir(parents=True, exist_ok=True)

    poses = Poses(pd.read_feather(src / "city_SE3_egovehicle.feather"))
    s_from_c = scene_from_city(poses)
    ext = {r.sensor_name: se3(r) for r in pd.read_feather(src / "calibration" / "egovehicle_SE3_sensor.feather").itertuples()}
    intr = {r.sensor_name: r for r in pd.read_feather(src / "calibration" / "intrinsics.feather").itertuples()}

    # LiDAR を場面の座標に集める
    sweeps = []
    for f in sorted((src / "sensors" / "lidar").glob("*.feather")):
        df = pd.read_feather(f, columns=["x", "y", "z"])
        p = df.to_numpy(np.float64)
        p = p[~((np.abs(p[:, 0]) < 3.0) & (np.abs(p[:, 1]) < 1.6))]      # 自分の車
        m = s_from_c @ poses.at(int(f.stem))
        sweeps.append((int(f.stem), (p @ m[:3, :3].T + m[:3, 3]).astype(np.float32)))
    sweep_ts = np.array([t for t, _ in sweeps])
    print(f"LiDAR {len(sweeps)} 回")

    frames = []
    cloud_xyz, cloud_rgb = [], []
    for cam in cams:
        c = intr[cam]
        w, h = int(c.width_px), int(c.height_px)
        k = np.array([[c.fx_px, 0, c.cx_px], [0, c.fy_px, c.cy_px], [0, 0, 1]])
        dist = np.array([c.k1, c.k2, 0, 0, c.k3])
        files = sorted((src / "sensors" / "cameras" / cam).glob("*.jpg"))
        for n, f in enumerate(files):
            ts = int(f.stem)
            c2w = s_from_c @ poses.at(ts) @ ext[cam]
            w2c = np.linalg.inv(c2w)
            img_path = out / "images" / f"{cam}_{ts}.jpg"
            img = cv2.undistort(cv2.imread(str(f)), k, dist)
            if not img_path.exists():
                cv2.imwrite(str(img_path), img, [cv2.IMWRITE_JPEG_QUALITY, 96])

            # 時刻の近い2回の LiDAR を画像に写して、まばらな深度にする
            near = np.argsort(np.abs(sweep_ts - ts))[:2]
            pts = np.concatenate([sweeps[i][1] for i in near])
            pc = pts @ w2c[:3, :3].T + w2c[:3, 3]
            u, v, ok = project(pc, k, w, h)
            ui, vi, z = u[ok].astype(int), v[ok].astype(int), pc[ok, 2]
            # LiDAR は屋根の上にあるので、カメラからは隠れた点も届く。粗い升目で手前の点より3割以上遠い点は捨てる
            cell = 16
            gw, gh = w // cell + 1, h // cell + 1
            zmin = np.full(gw * gh, np.inf)
            np.minimum.at(zmin, (vi // cell) * gw + ui // cell, z)
            keep = z < zmin[(vi // cell) * gw + ui // cell] * 1.3
            ui, vi, z = ui[keep], vi[keep], z[keep]
            depth = np.zeros((h, w), np.float32)
            order = np.argsort(-z)
            depth[vi[order], ui[order]] = z[order]
            depth_path = out / "depth" / f"{cam}_{ts}.png"
            cv2.imwrite(str(depth_path), np.clip(depth / DEPTH_UNIT, 0, 65535).astype(np.uint16))

            if n % 4 == 0:      # 点群の色は画像から取る
                idx = np.flatnonzero(ok)[keep]
                cloud_xyz.append(pts[idx])
                cloud_rgb.append(img[vi, ui, ::-1].astype(np.float32) / 255)

            split = "test" if (cam == cams[0] and n % TEST_EVERY == TEST_EVERY // 2) else "train"
            frames.append({"image": str(img_path), "depth": str(depth_path), "w": w, "h": h,
                           "fx": float(c.fx_px), "fy": float(c.fy_px), "cx": float(c.cx_px), "cy": float(c.cy_px),
                           "c2w": c2w.tolist(), "split": split, "camera": cam, "timestamp_ns": ts})
        print(f"{cam}: {len(files)} 枚 {w}x{h} fx={c.fx_px:.0f}")

    xyz = np.concatenate(cloud_xyz)
    rgb = np.concatenate(cloud_rgb)
    _, first = np.unique(np.floor(xyz / VOXEL).astype(np.int64), axis=0, return_index=True)
    xyz, rgb = xyz[first], rgb[first]
    from plyfile import PlyData, PlyElement
    arr = np.empty(len(xyz), dtype=[("x", "f4"), ("y", "f4"), ("z", "f4"), ("red", "u1"), ("green", "u1"), ("blue", "u1")])
    arr["x"], arr["y"], arr["z"] = xyz.T
    arr["red"], arr["green"], arr["blue"] = (np.clip(rgb, 0, 1) * 255).astype(np.uint8).T
    PlyData([PlyElement.describe(arr, "vertex")]).write(str(out / "points_init.ply"))

    meta = {"source": str(src), "depth_unit": DEPTH_UNIT, "init_points": "points_init.ply", "frames": frames,
            "frame": "x=進む向き, y=左, z=上, 単位m"}
    (out / "scene.json").write_text(json.dumps(meta), encoding="utf-8")
    n_test = sum(f["split"] == "test" for f in frames)
    print(f"点群 {len(xyz):,} 点。学習 {len(frames) - n_test} 枚、確認用 {n_test} 枚 -> {out}")


if __name__ == "__main__":
    main()
