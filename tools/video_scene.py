"""横に流れる動画（生成した物でも、撮った物でも）から、3DGS の学習が読める場面を作る。

    python tools/video_scene.py data/video/stage_wall.mp4 stage_wall [--every 2] [--fov 69] [--eye 1.2]

1. コマを抜く（--every コマごと）。
2. COLMAP（pycolmap）でカメラの位置と、目印になる点の位置を求める。
3. 座標を 場面の決まり（x = 進む向き、y = 左、z = 上、単位 m）に直して scene.json を書く。

決め打ちにしている物:
- レンズの画角（--fov、横の度数）。向きを変えずに横へ動くだけの映像からは、画角は原理的に求まらない。
  違っていても、同じ道筋を同じ画角で見るかぎり絵は変わらず、奥行きの縮尺だけがずれる。
- 大きさ（--eye、目の高さ m）。映像だけでは実寸が分からないので、地面からカメラまでの高さで決める。
"""
import json
import shutil
import subprocess
import sys
from pathlib import Path

import numpy as np
import pycolmap

ROOT = Path(__file__).resolve().parent.parent
TEST_EVERY = 10


def opt(name: str, default: float) -> float:
    return float(sys.argv[sys.argv.index(name) + 1]) if name in sys.argv else default


def call(x):
    return x() if callable(x) else x


def main() -> None:
    video, name = Path(sys.argv[1]), sys.argv[2]
    every, fov, eye = int(opt("--every", 2)), opt("--fov", 69.0), opt("--eye", 1.2)
    out = ROOT / "data" / "scenes" / name
    images = out / "images"
    if images.exists():
        shutil.rmtree(images)
    images.mkdir(parents=True)
    subprocess.run(["ffmpeg", "-loglevel", "error", "-i", str(video), "-vf", f"select=not(mod(n\\,{every}))",
                    "-fps_mode", "vfr", "-q:v", "1", str(images / "%04d.jpg")], check=True)
    files = sorted(images.glob("*.jpg"))
    from PIL import Image
    w, h = Image.open(files[0]).size
    f = w * 0.5 / np.tan(np.radians(fov) * 0.5)
    print(f"{len(files)} コマ {w}x{h}、焦点距離 {f:.0f} 画素（画角 {fov:.0f} 度と仮定）")

    db = out / "colmap.db"
    sparse = out / "sparse"
    for p in (db,):
        p.unlink(missing_ok=True)
    shutil.rmtree(sparse, ignore_errors=True)
    sparse.mkdir()
    reader = pycolmap.ImageReaderOptions()
    reader.camera_model = "SIMPLE_PINHOLE"
    reader.camera_params = f"{f},{w / 2},{h / 2}"
    # 4K のコマをそのまま全スレッドで読むと、メモリが足りずに落ちる。目印を探すのは長辺 2400 画素までにし、
    # 同時に動かす数も抑える（カメラの位置を求めるには十分。学習には元の解像度のコマを使う）
    extraction = pycolmap.FeatureExtractionOptions()
    extraction.max_image_size = 2400
    extraction.num_threads = 4
    pycolmap.extract_features(db, images, camera_mode=pycolmap.CameraMode.SINGLE, reader_options=reader,
                              extraction_options=extraction)
    pairing = pycolmap.SequentialPairingOptions()
    pairing.overlap = 12
    pycolmap.match_sequential(db, pairing_options=pairing)
    mapper = pycolmap.IncrementalPipelineOptions()
    mapper.ba_refine_focal_length = False
    mapper.ba_refine_principal_point = False
    mapper.ba_refine_extra_params = False
    recs = pycolmap.incremental_mapping(db, images, sparse, options=mapper)
    rec = max(recs.values(), key=lambda r: r.num_reg_images())
    print(f"位置が求まったコマ {rec.num_reg_images()} / {len(files)}、点 {rec.num_points3D()}")

    poses = {}
    for image in rec.images.values():
        cfw = call(image.cam_from_world)
        r = np.asarray(cfw.rotation.matrix())
        t = np.asarray(cfw.translation)
        c2w = np.eye(4)
        c2w[:3, :3] = r.T
        c2w[:3, 3] = -r.T @ t
        poses[image.name] = c2w
    names = sorted(poses)
    centers = np.array([poses[n][:3, 3] for n in names])
    downs = np.array([poses[n][:3, 1] for n in names])
    fwds = np.array([poses[n][:3, 2] for n in names])

    # 場面の軸: x = 進む向き、z = 上（カメラの下向きの逆）、y = 左
    x = centers[-1] - centers[0]
    x /= np.linalg.norm(x)
    z = -downs.mean(0)
    z -= x * (z @ x)
    z /= np.linalg.norm(z)
    y = np.cross(z, x)
    rot = np.stack([x, y, z])
    looking_left = float(fwds.mean(0) @ y)
    side = np.abs((centers - centers.mean(0)) @ y).max(), np.abs((centers - centers.mean(0)) @ z).max()
    length = np.linalg.norm(centers[-1] - centers[0])
    print(f"道筋: 長さ {length:.2f}、横ぶれ {side[0]:.3f}、縦ぶれ {side[1]:.3f}（まだ縮尺なし）。左を向いている度合い {looking_left:.2f}")

    pts = np.array([p.xyz for p in rec.points3D.values()])
    cols = np.array([p.color for p in rec.points3D.values()], np.float32) / 255
    err = np.array([p.error for p in rec.points3D.values()])
    keep = err < 2.0
    pts, cols = pts[keep], cols[keep]
    origin = centers.mean(0)
    p_s = (pts - origin) @ rot.T
    # 大きさ: カメラより下にある点のうち、いちばん低いあたりを地面とみなし、そこから目までを --eye にする
    ahead = (p_s[:, 1] > 0) & (p_s[:, 2] < 0)
    ground = np.percentile(p_s[ahead, 2], 3)
    scale = eye / -ground
    print(f"地面とみなした高さ {ground:.3f} -> 縮尺 {scale:.3f}。道筋の長さは {length * scale:.1f} m")

    frames = []
    for i, n in enumerate(names):
        c2w = poses[n].copy()
        c2w[:3, :3] = rot @ c2w[:3, :3]
        c2w[:3, 3] = (rot @ (c2w[:3, 3] - origin)) * scale
        frames.append({"image": str(images / n), "depth": None, "w": w, "h": h, "fx": float(f), "fy": float(f),
                       "cx": w / 2, "cy": h / 2, "c2w": c2w.tolist(),
                       "split": "test" if i % TEST_EVERY == TEST_EVERY // 2 else "train", "camera": "video"})
    p_s *= scale
    from plyfile import PlyData, PlyElement
    arr = np.empty(len(p_s), dtype=[("x", "f4"), ("y", "f4"), ("z", "f4"), ("red", "u1"), ("green", "u1"), ("blue", "u1")])
    arr["x"], arr["y"], arr["z"] = p_s.T
    arr["red"], arr["green"], arr["blue"] = (np.clip(cols, 0, 1) * 255).astype(np.uint8).T
    PlyData([PlyElement.describe(arr, "vertex")]).write(str(out / "points_init.ply"))
    meta = {"source": str(video), "depth_unit": 0.001, "init_points": "points_init.ply", "frames": frames,
            "frame": "x=進む向き, y=左, z=上, 単位m", "assumed": {"fov_deg": fov, "eye_height_m": eye}}
    (out / "scene.json").write_text(json.dumps(meta), encoding="utf-8")
    depth = p_s[:, 1]
    print(f"点の奥行き（窓の外向き、m）: 10% {np.percentile(depth, 10):.1f} / 50% {np.percentile(depth, 50):.1f} / 90% {np.percentile(depth, 90):.1f}")
    print(f"学習 {sum(f['split'] == 'train' for f in frames)} 枚、確認用 {sum(f['split'] == 'test' for f in frames)} 枚 -> {out}")


if __name__ == "__main__":
    main()
