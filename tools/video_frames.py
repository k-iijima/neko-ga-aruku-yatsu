"""緑の背景で作った走る動画（tools/video.py）から、くり返して回せる連番の絵を作る。

    python tools/video_frames.py cat_5_run                 くり返す動き（走る、落ち続ける）。1周期を自動で探す
    python tools/video_frames.py cat_5_jump --range 30,80  1回きりの動き（跳ぶ、着地、すり抜ける）。使うコマの範囲を指定する
    python tools/video_frames.py cat_5_jump --range 40,68 --as cat_5_air --center
        --as で出力の名前を変える。--center は、コマごとに体の重心をそろえる（位置を物理で動かすときに、絵の中の
        上下の動きと二重にならないようにする）。--centerx は横だけそろえる（足が地面に着いている動き用。
        縦までそろえると、しゃがんだときに足が浮く）。重心が絵のどこにあるかは meta.json に書く
        --plant は、コマごとに足の下端を同じ高さにそろえる（歩きのように、いつもどれかの足が着いている動き用）
        --path は、カメラを固定して作った動き（跳び乗る、降りる）用。体の重心が画面の中を通った道を meta.json に書く。
        ゲームでは、体をこの道に沿って動かす（始点と終点を、実際の高さと距離に合わせて伸び縮みさせる）
        --size は、この動画でネコを画面に置いたときの倍率（tools/video.py が出力する値）。動画ごとにネコの映る大きさが
        違うので、1画素が実寸で何 m かを合わせるのに使う
        --steady は、動画の途中でネコの映る大きさが変わるのを直す。カメラを固定するよう指示しても、生成された動画は
        少しずつ寄っていくことがある（跳び乗る動画で約1.4倍、降りる動画で約1.65倍）。体の面積の平方根がコマに対して
        まっすぐ増えるとみなして、その分だけ各コマを縮め、通り道も画面の真ん中を中心に縮める
        --match <動きの名前> は、最初の数コマの体の面積が、その動き（歩きなど）と同じ実寸になるように倍率を決める
        --smooth N は、コマの間を埋めて枚数を N 倍にする（tools/frame_morph.py）。動画は 1秒24コマで、画面は 1秒60回描く。
        跳ぶ動きを現実の速さ（元の約半分の時間）で回すと、絵の刻みが粗くて動きががたつくので、2倍に細かくする
        --feet は、--path の通り道を、着いている足を基準に求める（tools/foot_path.py）。足が着いている間に地面が動かない
        --from N は、大きさ合わせには範囲の最初のコマを使い、絵にするのは N コマ目からにする
        --until N は、大きさ合わせには範囲の最後のコマを使い、絵にするのは N コマ目の手前までにする
        --height は、--ends の大きさの直しを、立った高さの増え方に沿って行う（振り向く動き用）
        --still は、その場から動かない動き用。コマごとの位置合わせをしない
        --loopseam N は、--range の動きをくり返せるように、終わりの N コマを範囲の手前のコマへ寄せる
        --level は、同じ高さへ跳び越す動き用。体の高さを、始点と終点を結ぶ線からの高さ（lift_px）で書く
        --large は、--steady で、最後のコマの大きさに合わせる（遠くから近づいてくる動き用）
        --match-end は、--match の大きさ合わせを、最後の数コマ（立った姿勢）で行う。座った姿勢から始まる動き用
        --grow 60-94 は、--ends の大きさの直しを、空中のコマ（60〜93）を除いた3次の曲線で行う。跳ぶ動き用
        --stand <動きの名前> は、始めと終わりの立った姿勢の背中の高さを、その動き（歩き）と同じ実寸に合わせる。
        --match（面積で合わせる）より正確。始めと終わりがどちらも立った姿勢の動きに使う
        --forward は、--feet の通り道で、体が後ろへ戻らないようにする
        --pace 4-36:4 は、その範囲のコマを4つに1つだけ使う（構える前の、立って見ている間を早送りにする）
        --ends は、--steady の大きさの直しを、始めと終わりの数コマの大きさを結ぶ線で行う（どちらも立った姿勢のとき）
        --rootloop は、カメラを固定して画面を横切らせた歩きから、1周ぶんのコマを自動で選ぶ（体が画面の端に掛からない
        範囲で、大きさと重心をそろえた姿勢が元に戻るまで）。--steady --rootmotion と一緒に使う
        --rootmotion は、カメラを固定して画面を横切らせた歩き用。足の動きでなく、体が実際に進んだ速さ（重心の横の動き）を
        ground_px_per_frame にする。その場で歩かせた動画より、歩幅が実物に近い（0.37m。その場歩きは 0.26〜0.29m）

くり返す動きでは、着いている足が1コマに何画素うしろへ動くか（ground_px_per_frame）も測って meta.json に書く。
これが「この絵を1コマ進めたら、体は地面の上をどれだけ進むべきか」で、ゲームでは進んだ距離に合わせて絵を進める。
時間で絵を進めると、足がすべる。

1. 緑を抜いて背景を透明にする。
2. くり返す動きなら、1周期を探す（似た姿勢に戻る2コマの間）。頭の1秒は止め絵からの動き出しなので使わない。
3. 全コマを同じ枠で切り出し、Assets/Generated/animation/<ID>/<ID>_01.png から書く。
"""
import subprocess
import sys
from pathlib import Path

import cv2
import numpy as np

ROOT = Path(__file__).resolve().parent.parent


def key_green(bgr: np.ndarray) -> np.ndarray:
    f = bgr.astype(np.float32)
    b, g, r = f[..., 0], f[..., 1], f[..., 2]
    spill = g - np.maximum(r, b)                     # 緑がどれだけ勝っているか
    alpha = 1.0 - np.clip((spill - 8.0) / 40.0, 0, 1)
    # 輪郭に緑の縁が残るので、不透明な範囲を1画素ぶん内側に削ってから、ふちをなめらかにする
    alpha = cv2.erode(alpha, np.ones((3, 3), np.uint8))
    alpha = cv2.GaussianBlur(alpha, (3, 3), 0)
    g = np.minimum(g, np.maximum(r, b))              # 残る緑かぶりを抑える
    out = np.dstack([b, g, r, alpha * 255.0])
    return np.clip(out, 0, 255).astype(np.uint8)


def main() -> None:
    name = sys.argv[1]
    out_name = sys.argv[sys.argv.index("--as") + 1] if "--as" in sys.argv else name
    video = ROOT / "data" / "video" / f"{name}.mp4"
    cap = cv2.VideoCapture(str(video))
    fps = cap.get(cv2.CAP_PROP_FPS)
    frames = []
    while True:
        ok, frame = cap.read()
        if not ok:
            break
        frames.append(key_green(frame))
    print(f"{len(frames)} コマ、{fps:.0f} fps")

    if "--range" in sys.argv:
        a, b = (int(v) for v in sys.argv[sys.argv.index("--range") + 1].split(","))
        pick = list(range(a, b))
        if "--pace" in sys.argv:
            # 「コマの範囲:間引き」。その範囲は、間引きの数ごとに1コマだけ使う（その分だけ速く動く）
            span, step = sys.argv[sys.argv.index("--pace") + 1].split(":")
            p0, p1 = (int(v) for v in span.split("-"))
            pick = [i for i in pick if not p0 <= i < p1 or (i - p0) % int(step) == 0]
        seam = int(sys.argv[sys.argv.index("--loopseam") + 1]) if "--loopseam" in sys.argv else 0
        pick = list(range(a - seam, a)) + pick
        write(out_name, [frames[i] for i in pick], pick)
        return

    if "--rootloop" in sys.argv:
        h, w = frames[0].shape[:2]
        inside = []
        for i, f in enumerate(frames):
            ys, xs = np.nonzero(f[..., 3] > 128)
            if len(xs) and xs.min() > 4 and xs.max() < w - 5 and i >= int(fps * 0.4):
                inside.append(i)
        size = np.sqrt([float((frames[i][..., 3] > 128).sum()) for i in inside])
        zoom = size[0] / np.polyval(np.polyfit(np.arange(len(size)), size, 1), np.arange(len(size)))
        small = []
        for z, i in zip(zoom, inside):
            ys, xs = np.nonzero(frames[i][..., 3] > 128)
            m = np.float32([[z, 0, w / 2 - z * xs.mean()], [0, z, h / 2 - z * ys.mean()]])
            a = cv2.warpAffine(frames[i], m, (w, h))[..., 3]
            half = int(size[0] * 1.2)
            small.append(cv2.resize(a[h // 2 - half:h // 2 + half, w // 2 - half * 2:w // 2 + half * 2], (120, 60)).astype(np.float32))
        small = np.stack(small)
        best = (1e9, 0)
        for period in range(int(fps * 0.7), min(len(small) - 4, int(fps * 1.8))):
            d = float(np.mean([np.abs(small[k] - small[k + period]).mean() for k in range(0, len(small) - period)]))
            if d < best[0]:
                best = (d, period)
        period = best[1]
        a = inside[0]
        print(f"1周: {a} 〜 {a + period}（{period} コマ、{period / fps:.2f} 秒）")
        write(out_name, [frames[i] for i in inside[:period]])
        return

    small = np.stack([cv2.resize(f, (160, 90), interpolation=cv2.INTER_AREA).astype(np.float32) for f in frames])
    start = int(fps)
    best = (1e9, 0, 0)
    for a in range(start, len(frames) - 6):
        for b in range(a + 6, min(len(frames), a + int(fps * 1.2))):
            d = float(np.abs(small[a] - small[b]).mean())
            # 1コマ先どうしも似ていれば、同じ向きに動いている（行きと帰りの取り違えを避ける）
            if b + 1 < len(frames):
                d += float(np.abs(small[a + 1] - small[b + 1]).mean())
            if d < best[0]:
                best = (d, a, b)
    _, a, b = best
    print(f"周期: {a} 〜 {b}（{b - a} コマ、{(b - a) / fps:.2f} 秒）、つなぎ目の差 {best[0]:.2f}")
    write(out_name, frames[a:b])


def ground_speed(loop: list) -> float:
    """着いている足が、1コマに何画素うしろへ動くか。足の裏の高さにある足を1本ずつ見つけ、次のコマの同じ足まで追う。"""
    paws = []
    for f in loop:
        a = f[..., 3] > 128
        low = np.nonzero(a)[0].max()
        strip = a[low - 10:low + 1].any(0).astype(np.uint8).reshape(1, -1)
        n, lab = cv2.connectedComponents(strip)
        paws.append([float(np.nonzero(lab[0] == k)[0].mean()) for k in range(1, n)])
    moves = []
    for i, now in enumerate(paws):
        nxt = paws[(i + 1) % len(paws)]
        for x in now:
            near = [y - x for y in nxt if abs(y - x) < 30]
            if near:
                moves.append(min(near, key=abs))
    back = [-m for m in moves if m < -2]
    return float(np.median(back)) if back else 0.0


def back_height(frame: np.ndarray) -> float:
    """立っているネコの、足の裏から背中の上端までの高さ（画素）。体の真ん中あたりの列で測る。

    輪郭の面積は、しっぽの位置や脚の開き方で 1〜2割変わるので、大きさの物差しにならない。背中の高さは、
    立っているか歩いているかぎり、ほとんど変わらない（歩きの絵で 220mm、止まっている絵で 218mm）。
    """
    a = frame[..., 3] > 128
    ys, xs = np.nonzero(a)
    cx = int(xs.mean())
    tops = [np.nonzero(a[:, c])[0].min() for c in range(cx - 15, cx + 16) if 0 <= c < a.shape[1] and a[:, c].any()]
    return float(ys.max() - np.median(tops))


def write(name: str, loop: list, numbers: list = None) -> None:
    numbers = numbers or list(range(len(loop)))
    h, w = loop[0].shape[:2]
    zoom = np.ones(len(loop))
    if "--steady" in sys.argv:
        size = np.sqrt([float((f[..., 3] > 128).sum()) for f in loop])
        fit = np.polyval(np.polyfit(np.arange(len(loop)), size, 1), np.arange(len(loop)))
        if "--ends" in sys.argv:
            # 始めと終わりがどちらも立った姿勢なら、その2つの大きさを結ぶ。途中の跳ぶ姿勢は面積が変わるので当てにしない
            fit = np.linspace(size[:3].mean(), size[-3:].mean(), len(loop))
            if "--grow" in sys.argv:
                # 映る大きさは、一定の速さでは増えない（前半で急に大きくなる動画が多く、直線で結ぶと途中で最大2割ずれた）。
                # 足が着いている間のコマに3次の曲線を当てはめる。空中のコマ（--grow 始-終）は、体を伸ばして面積が増えるので除く
                a0, a1 = (int(v) for v in sys.argv[sys.argv.index("--grow") + 1].split("-"))
                at = np.array(numbers, np.float64)
                on = (at < a0) | (at >= a1)
                fit = np.polyval(np.polyfit(at[on], size[on], 3), at)
            if "--height" in sys.argv:
                # 途中で向きが変わる動き（振り向く）は、大きくなる速さが一定でない。立った高さ（足の裏から耳の先）は
                # 向きが変わってもあまり変わらないので、その増え方に沿って、始めの大きさから終わりの大きさへ移す
                tall = np.array([float(np.ptp(np.nonzero(f[..., 3] > 128)[0])) for f in loop])
                tall = np.convolve(np.pad(tall, 2, mode="edge"), np.ones(5) / 5, mode="valid")
                along = np.clip((tall - tall[:3].mean()) / (tall[-3:].mean() - tall[:3].mean()), 0, 1)
                fit = size[:3].mean() + (size[-3:].mean() - size[:3].mean()) * along
        zoom = fit[0] / fit
        if "--large" in sys.argv:
            # 遠くから近づいてくる動き。小さく映った最初のコマに合わせると全体が粗くなるので、大きく映った最後のコマに合わせる
            zoom = fit[-1] / fit
        print(f"大きさの直し: 最初のコマを {zoom[0]:.2f} 倍、最後のコマを {zoom[-1]:.2f} 倍にする")
    stand_scale = None
    if "--stand" in sys.argv:
        # 始めと終わりの立った姿勢で、背中の高さが同じになるように大きさを直し、その高さを歩きの絵と同じ実寸にする
        import json as _json
        ref = ROOT / "Assets" / "Generated" / "animation" / sys.argv[sys.argv.index("--stand") + 1]
        ref_scale = _json.loads((ref / "meta.json").read_text(encoding="utf-8")).get("mpp_scale", 1.0)
        ref_back = np.median([back_height(cv2.imread(str(f), cv2.IMREAD_UNCHANGED)) for f in sorted(ref.glob("*.png"))[::4]])
        first = float(np.median([back_height(f) * z for f, z in zip(loop[:4], zoom[:4])]))
        last = float(np.median([back_height(f) * z for f, z in zip(loop[-4:], zoom[-4:])]))
        zoom = zoom * np.linspace(1.0, first / last, len(loop))
        stand_scale = float(ref_scale * ref_back / first)
        print(f"背中の高さ: 始め {first:.0f} 画素、終わり {last:.0f} 画素（終わりを {first / last:.2f} 倍に直す）")
    calib_area = None
    if "--from" in sys.argv:
        # 大きさは範囲の最初のコマ（立った姿勢）で合わせ、絵にするのは --from のコマから。構える途中の姿勢は面積が違うので、
        # そこで大きさを合わせると、動きの間でネコの大きさが 2〜3% 変わる
        calib_area = float(np.mean([(f[..., 3] > 128).sum() * z * z for f, z in zip(loop[:3], zoom[:3])]))
        keep = [i for i, n in enumerate(numbers) if n >= int(sys.argv[sys.argv.index("--from") + 1])]
        loop, numbers, zoom = [loop[i] for i in keep], [numbers[i] for i in keep], zoom[keep]
    if "--until" in sys.argv:
        # 同じく、大きさ合わせには範囲の最後のコマ（立った姿勢）を使い、絵にするのは --until のコマの手前まで
        keep = [i for i, n in enumerate(numbers) if n < int(sys.argv[sys.argv.index("--until") + 1])]
        loop, numbers, zoom = [loop[i] for i in keep], [numbers[i] for i in keep], zoom[keep]
    root_speed = 0.0
    if "--rootmotion" in sys.argv:
        xs = np.array([np.nonzero(f[..., 3] > 128)[1].mean() for f in loop])
        xs = w / 2 + (xs - w / 2) * zoom
        root_speed = float(np.polyfit(np.arange(len(xs)), xs, 1)[0])
    path = None
    if "--path" in sys.argv:
        if "--feet" in sys.argv:
            # 着いている足を基準に求める（tools/foot_path.py）。縦は、画像と同じく下を正にして持つ
            from foot_path import body_path
            px, py, planted = body_path(loop, zoom, numbers)
            if "--forward" in sys.argv:
                # 着地のあと、ネコが足を伸ばしたり足踏みをしたりして、重心が少し後ろへ戻ることがある。体は後ろへ戻さない
                px = np.maximum.accumulate(px)
            cs = np.stack([px, -py], axis=1)
        else:
            cs = np.array([[np.nonzero(f[..., 3] > 128)[1].mean(), np.nonzero(f[..., 3] > 128)[0].mean()] for f in loop])
            cs = np.array([w / 2, h / 2]) + (cs - np.array([w / 2, h / 2])) * zoom[:, None]
            planted = None
        k = np.ones(3) / 3
        cs = np.stack([np.convolve(np.pad(cs[:, i], 1, mode="edge"), k, mode="valid") for i in (0, 1)], axis=1)
        start, end = cs[:2].mean(0), cs[-2:].mean(0)
        # 空中にいる間の、下向きの加速度（画素/秒²）。体は空中では重力で落ちるので、これが現実の 9.8 m/s² に当たる。
        # 生成した動画はゆっくりに作られがちで、ゲームではこの値を見て時間を縮める（CatBody.Begin）
        fall = np.gradient(np.gradient(cs[:, 1])) * 24.0 * 24.0
        air = float(np.convolve(fall, np.ones(7) / 7, mode="valid").max())
        path = {"air_accel_px": max(0.0, air), "path_u": [round(float(v), 4) for v in (cs[:, 0] - start[0]) / (end[0] - start[0])],
                "path_v": [round(float(v), 4) for v in (cs[:, 1] - start[1]) / (end[1] - start[1])],
                "dx_px": float(end[0] - start[0]), "dy_px": float(start[1] - end[1]), "duration": len(loop) / 24.0}
        if "--level" in sys.argv:
            # 同じ高さへ跳び越す動き。始点と終点の高さがほぼ同じで、高さを差の割合では表せない。高さの割合は横の進みと
            # 同じにし、始点と終点を結ぶ線から体がどれだけ上にあるかを、別に画素で書く
            along = (cs[:, 0] - start[0]) / (end[0] - start[0])
            path["path_v"] = [round(float(v), 4) for v in along]
            path["lift_px"] = [round(float(v), 2) for v in (start[1] + (end[1] - start[1]) * along) - cs[:, 1]]
        path_points = cs
        print(f"通り道: 横 {path['dx_px']:.0f} 画素、縦 {path['dy_px']:.0f} 画素（上が正）、{path['duration']:.2f} 秒、空中の加速度 {path['air_accel_px']:.0f} 画素/秒/秒")
    both, only_x = "--center" in sys.argv, "--centerx" in sys.argv
    centre_y = float(np.mean([np.nonzero(f[..., 3] > 128)[0].mean() for f in loop]))
    if both or only_x:
        moved = []
        for f, z in zip(loop, zoom):
            ys, xs = np.nonzero(f[..., 3] > 128)
            # 重心を絵の真ん中へ運び、そこを中心に大きさを直す
            ty = (h / 2 - z * ys.mean()) if both else (1 - z) * ys.mean()
            m = np.float32([[z, 0, w / 2 - z * xs.mean()], [0, z, ty]])
            moved.append(cv2.warpAffine(f, m, (w, h), flags=cv2.INTER_AREA if z < 1 else cv2.INTER_LINEAR, borderValue=(0, 0, 0, 0)))
        loop = moved
        if both:
            centre_y = h / 2
    if "--plant" in sys.argv:
        lows = [int(np.nonzero(f[..., 3] > 128)[0].max()) for f in loop]
        base = max(lows)
        loop = [cv2.warpAffine(f, np.float32([[1, 0, 0], [0, 1, base - lo]]), (w, h), flags=cv2.INTER_NEAREST,
                               borderValue=(0, 0, 0, 0)) for f, lo in zip(loop, lows)]
        centre_y = float(np.mean([np.nonzero(f[..., 3] > 128)[0].mean() for f in loop]))
    if path:
        # 足が面を離れている間（動きの進み具合で、いつからいつまで）。いちばん下の足の高さが、始めの面からも終わりの面からも
        # 離れている間を空中とする。ゲームでは、それ以外の間、いちばん下の足を面の高さに合わせる
        foot = path_points[:, 1] + np.array([float(np.nonzero(f[..., 3] > 128)[0].max()) for f in loop]) - centre_y
        near = 5.0
        left = next((i for i in range(len(foot)) if abs(foot[i] - np.median(foot[:3])) > near), len(foot) - 1)
        back = next((i for i in range(len(foot) - 1, -1, -1) if abs(foot[i] - np.median(foot[-3:])) > near), 0)
        if planted is not None:
            off = np.nonzero(~planted)[0]
            by_height = left
            left, back = (int(off[0]), int(off[-1])) if len(off) else (len(foot) - 1, 0)
            if left <= 1:
                # 始めで止まっている足が見つからなかった（歩み寄りを間引くと、足が1コマごとに入れ替わる）。
                # いちばん下の足の高さが、始めの面から離れた所を踏み切りとする
                left = by_height
            if back >= len(foot) - 2:
                # 終わりで足が見つからなかった（足踏みなどで、止まっている足がない）。重心の高さが落ち着いた所を着地とする
                height = path_points[:, 1]
                back = next((i for i in range(len(height) - 1, -1, -1) if abs(height[i] - height[-3:].mean()) > 6.0), 0)
        if "--level" in sys.argv:
            # 同じ高さへ跳び越す動きは、歩み寄りで足が次々に入れ替わり、止まっている足では踏み切りを決めにくい。
            # 体が、いちばん高い所の半分近くまで上がっている間を空中とする（その前の上がり始めは、後ろ足で伸び上がっている間）
            lift = np.array(path["lift_px"])
            high = np.nonzero(lift > 0.45 * lift.max())[0]
            left, back = int(high[0]) + 1, int(high[-1]) - 1
        path["air_from"] = max(0, left - 1) / (len(foot) - 1)
        path["air_to"] = min(len(foot) - 1, back + 1) / (len(foot) - 1)
        print(f"足が面を離れているのは、進み具合 {path['air_from']:.2f}〜{path['air_to']:.2f}")
    seam = int(sys.argv[sys.argv.index("--loopseam") + 1]) if "--loopseam" in sys.argv else 0
    if seam:
        # くり返す動き（止まっている間の動き）のつなぎ目。範囲の手前の数コマを取っておき、終わりの数コマを、
        # その手前のコマへ少しずつ寄せる。最後のコマの次に最初のコマが来ても、絵が跳ばない
        from frame_morph import morph, premultiply, unpremultiply
        lead, loop = loop[:seam], loop[seam:]
        for j in range(seam):
            k = len(loop) - seam + j
            loop[k] = unpremultiply(morph(premultiply(loop[k]), premultiply(lead[j]), (j + 1) / (seam + 1)))
    times = int(sys.argv[sys.argv.index("--smooth") + 1]) if "--smooth" in sys.argv else 1
    if times > 1:
        from frame_morph import between, premultiply, unpremultiply
        loop = [unpremultiply(f) for f in between([premultiply(f) for f in loop], times, loop="--range" not in sys.argv)]
    speed = root_speed if root_speed else ground_speed(loop) if "--range" not in sys.argv else 0.0
    mask = np.max(np.stack([f[..., 3] for f in loop]), axis=0) > 24
    ys, xs = np.nonzero(mask)
    x0, x1, y0, y1 = xs.min(), xs.max() + 1, ys.min(), ys.max() + 1
    out = ROOT / "Assets" / "Generated" / "animation" / name
    out.mkdir(parents=True, exist_ok=True)
    for old in out.glob("*.png"):
        old.unlink()
    for i, f in enumerate(loop, 1):
        cv2.imwrite(str(out / f"{name}_{i:03d}.png"), f[y0:y1, x0:x1])
    # 重心の位置（切り出した絵の左下から、画素）。横をそろえていなければ、横は絵の真ん中とみなす
    import json
    cx = (w / 2 - x0) if (both or only_x) else (x1 - x0) / 2
    if "--still" in sys.argv:
        # その場から動かない動き。コマごとに位置をそろえず（しっぽの振りで重心が動き、体のほうが揺れてしまう）、
        # 全コマの重心の平均を体の位置とする
        cx = float(np.mean([np.nonzero(f[..., 3] > 128)[1].mean() for f in loop])) - x0
    meta = {"cx": float(cx), "cy": float(y1 - centre_y), "fps": 24 * times, "ground_px_per_frame": speed / times,
            "mpp_scale": 1.0 / float(sys.argv[sys.argv.index("--size") + 1]) if "--size" in sys.argv else 1.0}
    if "--match" in sys.argv:
        ref = ROOT / "Assets" / "Generated" / "animation" / sys.argv[sys.argv.index("--match") + 1]
        ref_scale = json.loads((ref / "meta.json").read_text(encoding="utf-8")).get("mpp_scale", 1.0)
        ref_area = np.mean([float((cv2.imread(str(f), cv2.IMREAD_UNCHANGED)[..., 3] > 128).sum()) for f in sorted(ref.glob("*.png"))])
        own_area = calib_area or np.mean([float((f[..., 3] > 128).sum()) for f in (loop[-3:] if "--match-end" in sys.argv else loop[:3])])
        meta["mpp_scale"] = float(ref_scale * np.sqrt(ref_area / own_area))
        print(f"倍率: 1画素を基準の {meta['mpp_scale']:.3f} 倍の長さとする（{ref.name} の体の大きさに合わせた）")
    if both and not path:
        # 重心でそろえた絵は、いちばん下の足が重心から何画素下にあるかも書く（足を面に合わせて置くときに使う）
        meta["foot_px"] = [float(np.nonzero(f[..., 3] > 128)[0].max() - centre_y) for f in loop]
    if stand_scale:
        meta["mpp_scale"] = stand_scale
        print(f"倍率: 1画素を基準の {stand_scale:.3f} 倍の長さとする（背中の高さを歩きに合わせた）")
    if path:
        # 各コマで、いちばん下の足が重心から何画素下にあるか。動きの始めと終わり（足が着いている間）は、重心でなく
        # この足の高さを地面に合わせる。重心で合わせると、しゃがんだ姿勢では足が地面にめり込む
        path["foot_px"] = [float(np.nonzero(f[..., 3] > 128)[0].max() - centre_y) for f in loop]
        meta.update(path)
    (out / "meta.json").write_text(json.dumps(meta), encoding="utf-8")
    if speed:
        print(f"着いている足は1コマに {speed:.1f} 画素うしろへ動く")
    print(f"{len(loop)} 枚、{x1 - x0}x{y1 - y0} -> {out}")


if __name__ == "__main__":
    main()
