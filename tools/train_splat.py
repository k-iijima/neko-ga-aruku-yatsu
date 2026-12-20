"""道路の景色の 3DGS を学習する。D:\\projects\\real3d の scripts/03_train.py を写して、屋外の長い道に合わせた。

変えた所:
  * --scene-scale を足した。元は「カメラが動いた範囲の半径」を粒の動かし幅の基準にしているが、170m 走る道では
    部屋（数m）の20倍になり、粒が大きく動きすぎて絵がぼけた（2026-12-20、PSNR 19.7dB）。道では小さく決め打ちする。
  * real3d の部品（real3d.common）は、REAL3D_ROOT の場所から読む。

使い方（real3d の .venv の python で動かす）:
  D:/projects/real3d/.venv/Scripts/python.exe tools/train_splat.py --scene data/scenes/<名前> --out data/out/<名前>

以下は元の説明。

Train a 3D Gaussian Splatting model from iPhone RGB + LiDAR depth.

Quality-relevant choices (vs. vanilla 3DGS):
  * Initialisation from the fused LiDAR point cloud (metric, dense, also on texture-less walls).
  * LiDAR depth supervision (edge-aware log-L1, as in DN-Splatter) -> flat walls/floors, fewer floaters.
  * Per-image affine colour correction -> absorbs iPhone auto-exposure / white-balance drift.
  * MCMC densification with a hard cap on #Gaussians -> predictable VRAM on an 8 GB laptop GPU.

usage:
  python scripts/03_train.py --scene data/scenes/classroom --out outputs/classroom
"""
from __future__ import annotations

import argparse
import json
import math
import sys
import time
from pathlib import Path

import cv2
import numpy as np
import torch
import torch.nn.functional as F
from scipy.spatial import cKDTree
from tqdm import tqdm

import os  # noqa: E402
sys.path.insert(0, os.environ.get("REAL3D_ROOT", "D:/projects/real3d"))
from real3d.common import (load_scene, read_ply_points, save_gaussians_ply, ssim, psnr,  # noqa: E402
                           fit_color_affine, bake_color_affine)

from gsplat import rasterization  # noqa: E402
from gsplat.strategy import MCMCStrategy  # noqa: E402

C0 = 0.28209479177387814


def parse():
    p = argparse.ArgumentParser()
    p.add_argument("--scene", required=True)
    p.add_argument("--out", required=True)
    p.add_argument("--steps", type=int, default=30000)
    p.add_argument("--max-side", type=int, default=1024, help="training image long side (px)")
    p.add_argument("--cap-max", type=int, default=1_000_000, help="max #Gaussians (VRAM bound)")
    p.add_argument("--sh-degree", type=int, default=3)
    p.add_argument("--depth-lambda", type=float, default=0.2, help="0 disables LiDAR depth loss")
    p.add_argument("--no-appearance", action="store_true")
    p.add_argument("--max-init-points", type=int, default=400_000)
    p.add_argument("--eval-every", type=int, default=10000)
    p.add_argument("--seed", type=int, default=0)
    p.add_argument("--scene-scale", type=float, default=5.0, help="粒の動かし幅の基準（m）。0 ならカメラの範囲から決める")
    return p.parse_args()


def load_frames(frames, max_side, depth_unit):
    imgs, deps, Ks = [], [], []
    for f in tqdm(frames, desc="load images"):
        im = cv2.imread(f.image, cv2.IMREAD_COLOR)[..., ::-1]
        h0, w0 = im.shape[:2]
        s = min(1.0, max_side / max(h0, w0))
        w, h = int(round(w0 * s)), int(round(h0 * s))
        if s < 1:
            im = cv2.resize(im, (w, h), interpolation=cv2.INTER_AREA)
        K = f.K.copy()
        K[0] *= w / f.w
        K[1] *= h / f.h
        imgs.append(torch.from_numpy(np.ascontiguousarray(im)))
        Ks.append(torch.from_numpy(K))
        if f.depth:
            d = cv2.imread(f.depth, cv2.IMREAD_UNCHANGED).astype(np.float32) * depth_unit
            d = cv2.resize(d, (w, h), interpolation=cv2.INTER_NEAREST)
            deps.append(torch.from_numpy(d).half())
        else:
            deps.append(None)
    return imgs, deps, Ks


def init_params(xyz, rgb, sh_degree, scene_scale, device):
    tree = cKDTree(xyz)
    dist, _ = tree.query(xyz, k=4)
    dist_avg = np.sqrt((dist[:, 1:] ** 2).mean(1)).clip(1e-4, None)
    n = len(xyz)
    scales = torch.log(torch.from_numpy(dist_avg).float() * 0.5)[:, None].repeat(1, 3)
    quats = torch.rand(n, 4)
    opac = torch.logit(torch.full((n,), 0.5))
    sh0 = ((torch.from_numpy(rgb).float() - 0.5) / C0)[:, None, :]
    shN = torch.zeros(n, (sh_degree + 1) ** 2 - 1, 3)
    params = torch.nn.ParameterDict({
        "means": torch.nn.Parameter(torch.from_numpy(xyz).float()),
        "scales": torch.nn.Parameter(scales),
        "quats": torch.nn.Parameter(quats),
        "opacities": torch.nn.Parameter(opac),
        "sh0": torch.nn.Parameter(sh0),
        "shN": torch.nn.Parameter(shN),
    }).to(device)
    lrs = {"means": 1.6e-4 * scene_scale, "scales": 5e-3, "quats": 1e-3, "opacities": 5e-2,
           "sh0": 2.5e-3, "shN": 2.5e-3 / 20}
    opts = {k: torch.optim.Adam([{"params": params[k], "lr": lr, "name": k}], eps=1e-15)
            for k, lr in lrs.items()}
    return params, opts


def rgb_edge_weight(gt):  # gt [H,W,3]
    g = gt.mean(-1)
    gx = F.pad((g[:, 1:] - g[:, :-1]).abs(), (0, 1))
    gy = F.pad((g[1:] - g[:-1]).abs(), (0, 0, 0, 1))
    return torch.exp(-(gx + gy) * 10.0)


def main():
    a = parse()
    torch.manual_seed(a.seed)
    np.random.seed(a.seed)
    dev = "cuda"
    scene_dir, out = Path(a.scene), Path(a.out)
    (out / "progress").mkdir(parents=True, exist_ok=True)
    meta, frames = load_scene(scene_dir)
    train = [f for f in frames if f.split == "train"]
    test = [f for f in frames if f.split == "test"]
    print(f"train {len(train)}  test {len(test)}")

    imgs, deps, Ks = load_frames(train, a.max_side, meta["depth_unit"])
    t_imgs, t_deps, t_Ks = load_frames(test, a.max_side, meta["depth_unit"]) if test else ([], [], [])
    c2ws = torch.stack([torch.from_numpy(f.c2w) for f in train])
    viewmats = torch.linalg.inv(c2ws)
    t_viewmats = torch.linalg.inv(torch.stack([torch.from_numpy(f.c2w) for f in test])) if test else None
    centers = c2ws[:, :3, 3].numpy()
    scene_scale = float(np.linalg.norm(centers - centers.mean(0), axis=1).max() * 1.1)
    print(f"scene scale (camera radius) {scene_scale:.2f} m")
    if a.scene_scale > 0:
        scene_scale = a.scene_scale
        print(f"-> {scene_scale:.2f} m に決め打ち")

    xyz, rgb = read_ply_points(scene_dir / meta["init_points"])
    if len(xyz) > a.max_init_points:
        sel = np.random.choice(len(xyz), a.max_init_points, replace=False)
        xyz, rgb = xyz[sel], rgb[sel]
    print(f"init Gaussians from LiDAR: {len(xyz):,}")
    params, opts = init_params(xyz, rgb, a.sh_degree, scene_scale, dev)
    sched = torch.optim.lr_scheduler.ExponentialLR(opts["means"], gamma=0.01 ** (1.0 / a.steps))

    strategy = MCMCStrategy(cap_max=a.cap_max, refine_stop_iter=int(a.steps * 0.8))
    strategy.check_sanity(params, opts)
    sstate = strategy.initialize_state()

    use_app = not a.no_appearance
    if use_app:
        app_A = torch.nn.Parameter(torch.eye(3, device=dev).repeat(len(train), 1, 1))
        app_b = torch.nn.Parameter(torch.zeros(len(train), 3, device=dev))
        app_opt = torch.optim.Adam([app_A, app_b], lr=5e-4)

    # fixed view for the progress time-lapse
    snap_i = len(train) // 2
    snap_steps = sorted(set([0, 25, 50, 100, 200, 300, 500, 750] + list(range(1000, a.steps + 1, 500))))

    def fwd(vm, K, w, h, sh_deg, mode="RGB+ED"):
        colors = torch.cat([params["sh0"], params["shN"]], 1)
        return rasterization(
            params["means"], params["quats"], torch.exp(params["scales"]),
            torch.sigmoid(params["opacities"]), colors, vm[None].to(dev), K[None].to(dev), w, h,
            sh_degree=sh_deg, render_mode=mode, rasterize_mode="antialiased", near_plane=0.05,
            packed=False)

    @torch.no_grad()
    def evaluate(step):
        if not test:
            return {}
        ps, ss = [], []
        for i in range(len(test)):
            gt = t_imgs[i].to(dev).float() / 255
            h, w = gt.shape[:2]
            out_, _, _ = fwd(t_viewmats[i], t_Ks[i], w, h, a.sh_degree, "RGB")
            pred = out_[0].clamp(0, 1)
            ps.append(psnr(pred, gt))
            ss.append(ssim(pred.permute(2, 0, 1)[None], gt.permute(2, 0, 1)[None]).item())
        m = {"step": step, "psnr": float(np.mean(ps)), "ssim": float(np.mean(ss)),
             "num_gaussians": int(params["means"].shape[0])}
        print(f"\n[eval {step}] PSNR {m['psnr']:.2f}  SSIM {m['ssim']:.4f}  N={m['num_gaussians']:,}")
        return m

    log, metrics = [], []
    t0 = time.time()
    pbar = tqdm(range(a.steps + 1), desc="train")
    for step in pbar:
        if step in snap_steps:
            with torch.no_grad():
                gt = imgs[snap_i]
                h, w = gt.shape[:2]
                o, _, _ = fwd(viewmats[snap_i], Ks[snap_i], w, h, min(step // 1000, a.sh_degree), "RGB")
                cv2.imwrite(str(out / "progress" / f"step_{step:06d}.jpg"),
                            (o[0].clamp(0, 1).cpu().numpy()[..., ::-1] * 255).astype(np.uint8),
                            [cv2.IMWRITE_JPEG_QUALITY, 92])
        if step == a.steps:
            break

        i = np.random.randint(len(train))
        gt = imgs[i].to(dev, non_blocking=True).float() / 255
        h, w = gt.shape[:2]
        sh_deg = min(step // 1000, a.sh_degree)
        out_, alpha, info = fwd(viewmats[i], Ks[i], w, h, sh_deg)
        pred, dpred = out_[0, ..., :3], out_[0, ..., 3]
        if use_app and step > 1000:
            pred = pred @ app_A[i].T + app_b[i]

        l1 = (pred - gt).abs().mean()
        s = 1 - ssim(pred.permute(2, 0, 1)[None], gt.permute(2, 0, 1)[None])
        loss = 0.8 * l1 + 0.2 * s
        ld = torch.zeros((), device=dev)
        if a.depth_lambda > 0 and deps[i] is not None:
            dgt = deps[i].to(dev).float()
            m = dgt > 0.05
            if m.any():
                wgt = rgb_edge_weight(gt)
                ld = (wgt * (torch.log1p(dpred.clamp(min=0)) - torch.log1p(dgt)).abs())[m].mean()
                loss = loss + a.depth_lambda * ld
        # MCMC regularisers
        loss = loss + 0.01 * torch.sigmoid(params["opacities"]).mean() + 0.01 * torch.exp(params["scales"]).mean()
        if use_app:
            I3 = torch.eye(3, device=dev)
            loss = loss + 1e-3 * ((app_A - I3).square().mean() + app_b.square().mean())
            # gauge fixing: the *average* appearance must stay identity, otherwise the
            # canonical colour of the model drifts away from the photos
            loss = loss + 1.0 * ((app_A.mean(0) - I3).square().sum() + app_b.mean(0).square().sum())

        loss.backward()
        for o in opts.values():
            o.step()
            o.zero_grad(set_to_none=True)
        if use_app:
            app_opt.step()
            app_opt.zero_grad(set_to_none=True)
        sched.step()
        strategy.step_post_backward(params, opts, sstate, step, info, lr=sched.get_last_lr()[0])

        if step % 100 == 0:
            n = params["means"].shape[0]
            pbar.set_postfix(l1=f"{l1.item():.4f}", depth=f"{ld.item():.4f}", N=f"{n/1e6:.2f}M",
                             mem=f"{torch.cuda.max_memory_allocated()/2**30:.1f}G")
            log.append({"step": step, "l1": l1.item(), "ssim_loss": s.item(), "depth": ld.item(),
                        "n": n, "t": time.time() - t0})
        if a.eval_every and step > 0 and step % a.eval_every == 0:
            metrics.append(evaluate(step))

    train_min = (time.time() - t0) / 60
    metrics.append(evaluate(a.steps))
    # re-anchor colours to the photos (global 3x4 transform baked into SH)
    A, b = fit_color_affine(params, train, sh_degree=a.sh_degree)
    bake_color_affine(params, A, b)
    color_affine = {"A": A.cpu().tolist(), "b": b.cpu().tolist()}
    ev = evaluate(a.steps)
    if ev:
        ev["color_calibrated"] = True
        metrics.append(ev)
    print(f"training time {train_min:.1f} min")

    ck_meta = {"sh_degree": a.sh_degree, "scene_scale": scene_scale, "steps": a.steps,
               "depth_lambda": a.depth_lambda, "appearance": use_app, "train_minutes": train_min,
               "color_affine": color_affine}
    torch.save({"params": {k: v.detach().cpu() for k, v in params.items()}, "meta": ck_meta},
               out / "gaussians.pt")
    save_gaussians_ply(out / "gaussians.ply", params)
    (out / "train_log.json").write_text(json.dumps(log), encoding="utf-8")
    (out / "metrics.json").write_text(json.dumps({"meta": ck_meta, "eval": metrics}, indent=2), encoding="utf-8")
    print(f"saved -> {out/'gaussians.ply'}")


if __name__ == "__main__":
    main()
