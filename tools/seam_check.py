"""動きのつなぎ目で、体の各部がどれだけ跳ぶかを測る。

    python tools/seam_check.py shots/trace/walk.csv [...]

入力は `python tools/unity.py shot ... -trace ファイル` が書く、主役の絵の置き場所と、画面に出た体の形（23点。1/60秒ごと）。

    食い違い   前の動きの最後の絵と、次の動きの最初の絵で、同じ部分が離れている距離（mm。平均と、いちばん離れた部分）。
               重ねて溶かすだけなら、この距離だけ離れて二重に見える
    1コマ      つないでいる間に、体の部分が1コマ（1/60秒）で動いた距離のうち、いちばん大きい物（mm）
    普段       切り替わる前と、つなぎ終わった後の 0.2秒の中での、同じ値。1コマの値がこれと大きく違わなければ、跳んで見えない

点のない絵（寝そべる、寝る、空中）との間は、従来どおり短く重ねて溶かすので、測らない。
"""
import csv
import json
import sys
from pathlib import Path

import numpy as np

ROOT = Path(__file__).resolve().parent.parent
CAT = ROOT / "Assets" / "DevData" / "Resources" / "Cat"
PARTS = ("耳", "鼻", "あご", "首", "肩", "背", "腰", "しっぽの付け根", "しっぽ1", "しっぽ2", "しっぽの先", "尻", "胸", "腹の前", "腹の後ろ",
         "手前の手首", "手前の前足", "奥の手首", "奥の前足", "手前のかかと", "手前の後ろ足", "奥のかかと", "奥の後ろ足")
FEET = ((15, 16, 17, 18), (19, 20, 21, 22))
_meta = {}


def marks(row: dict):
    """その行の絵の点を、置いた場所での場面の座標（m）で返す。点がなければ None。"""
    name = row["tex"].split("/")[0]
    if name not in _meta:
        import cv2
        meta = json.loads((CAT / name / "meta.json").read_text(encoding="utf-8")).get("marks_px")
        h, w = cv2.imread(str(CAT / row["tex"]), cv2.IMREAD_UNCHANGED).shape[:2]
        _meta[name] = (np.float32(meta).reshape(-1, len(PARTS), 2) if meta else None, w, h)
    points, w, h = _meta[name]
    if points is None or points[int(row["frame"]), 0, 0] < 0:
        return None
    p = points[int(row["frame"])]
    x, y, wide, tall = (float(row[k]) for k in ("x", "y", "w", "h"))
    return np.stack([x + (p[:, 0] / w - 0.5) * wide, y + p[:, 1] / h * tall], axis=1)


def shape(row: dict):
    return None if not row["x0"] else np.float32([[row[f"x{k}"], row[f"y{k}"]] for k in range(len(PARTS))])


def apart(a: np.ndarray, b: np.ndarray) -> np.ndarray:
    """点ごとの距離（mm）。左右の脚が入れ替わっただけの姿勢は、輪郭が同じなので、近いほうで比べる。"""
    d = np.linalg.norm(a - b, axis=1)
    for n0, n1, f0, f1 in FEET:
        cross = np.linalg.norm(a[[f0, f1, n0, n1]] - b[[n0, n1, f0, f1]], axis=1)
        if cross.sum() < d[[n0, n1, f0, f1]].sum():
            d[[n0, n1, f0, f1]] = cross
    return d * 1000


def main() -> None:
    print("場面      秒   つなぎ目                      食い違い 平均/最大mm       1コマmm            普段mm")
    for path in sys.argv[1:]:
        rows = list(csv.DictReader(open(path, encoding="utf-8")))
        still = [shape(r) for r in rows]

        def step(k: int):
            return None if still[k] is None or still[k - 1] is None else apart(still[k - 1], still[k])
        for i in range(1, len(rows)):
            p, q = rows[i - 1], rows[i]
            if p["clip"] == q["clip"]:
                continue
            head = f"{Path(path).stem:8s} {float(q['t']):6.2f} {p['clip'] + '[' + p['frame'] + ']→' + q['clip'] + '[' + q['frame'] + ']':28s}"
            a, b = marks(p), marks(q)
            if a is None or b is None:
                print(head, "点なし")
                continue
            gap = apart(a, b)
            end = i
            while end < len(rows) - 1 and float(rows[end]["pose"]) >= 0:
                end += 1
            busy = [(s.max(), PARTS[int(s.argmax())]) for s in (step(k) for k in range(i, end + 1)) if s is not None]
            calm = [s.max() for s in (step(k) for k in [*range(max(1, i - 12), i), *range(end + 1, min(len(rows), end + 13))]) if s is not None]
            top = max(busy)
            print(f"{head} {gap.mean():5.1f} /{gap.max():6.1f} {PARTS[int(gap.argmax())]:9s} {top[0]:5.1f} {top[1]:9s} {max(calm, default=0):5.1f}")


if __name__ == "__main__":
    main()
