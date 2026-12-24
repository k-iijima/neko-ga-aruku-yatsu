using System;
using System.Collections.Generic;
using UnityEngine;
using Window.View;

namespace Window.App
{
    /// <summary>
    /// 動きが切り替わるとき、前の姿勢から次の姿勢へ、体の形ごと動かしてつなぐ。
    /// 姿勢の違う2枚をそのまま重ねて溶かすと、頭が2つ、脚が6本に見える。ここでは、体の各部の位置（tools/cat_marks.py が
    /// 全部のコマに付けた23点）を前の絵から次の絵へ動かし、2枚とも途中の同じ形に変形してから溶かす。
    /// 胴と頭はなめらかに変形し、しっぽと4本の脚は、胴から切り分けて1本ずつ骨に沿って動かす（まとめて変形すると、脚の間に膜が張る）。
    /// </summary>
    public sealed class PoseBlend
    {
        public const int Points = 23;
        const int Ear = 0, Chin = 2, Nape = 3, Withers = 4, Rump = 6, TailBase = 7, Butt = 11, Chest = 12, BellyFront = 13, BellyRear = 14;
        const int NearFore = 15, FarFore = 17, NearHind = 19, FarHind = 21;     // 手首（かかと）。次の番号が足先
        static readonly int[] Paws = { 16, 18, 20, 22 };
        static readonly int[] Body = { 0, 1, 2, 3, 4, 5, 6, 7, 11, 12, 13, 14 };
        const float Lift = 0.25f, LiftMost = 0.03f;       // 足の置き場が変わるとき、動く間に持ち上げる高さ（動く距離に対する割合、m）
        const int Cut = 4;                                // 脚としっぽの1節を、いくつに分けて曲げるか
        const int Columns = 22, Rows = 12;                // 胴の網の目

        /// <summary>1枚の絵を変形して描くための網の目と、体の部分の分け方（シェーダーに渡す）。</summary>
        public sealed class Skin
        {
            public readonly Mesh Mesh;
            public readonly Vector4[] Bones = new Vector4[14], Radii = new Vector4[14];
            internal readonly List<Vector3> At = new List<Vector3>();
            internal readonly List<Vector4> From = new List<Vector4>();      // 絵の中の位置（0〜1）と、変形する前の場面の位置（m）
            internal readonly List<Vector2> Part = new List<Vector2>();
            internal readonly List<int> Index = new List<int>();
            public Skin()
            {
                Mesh = new Mesh { hideFlags = HideFlags.HideAndDontSave };
                Mesh.MarkDynamic();
            }
        }

        /// <summary>体の部分ひとつ。折れ線（付け根から先へ）と、節ごとの太さの半分（m）。</summary>
        struct Limb
        {
            public Vector2 A, B, C, D;
            public int Count;
            public Vector4 Radius;
            public Vector2 this[int i] => i <= 0 ? A : i == 1 ? B : i == 2 ? C : D;
        }

        readonly Vector2[] _from = new Vector2[Points], _fromRest = new Vector2[Points], _now = new Vector2[Points], _shape = new Vector2[Points], _goal = new Vector2[Points];
        readonly Skin _old = new Skin(), _new = new Skin();
        readonly double[,] _solve = new double[Body.Length + 3, Body.Length + 5];
        Texture2D _fromTex;
        Vector2 _fromAt, _fromSize, _fromBody;
        bool _carry, _known;
        float _start = -1f, _seconds;

        /// <summary>今、画面に出ている形（場面の座標、m）。点のない絵なら、Known が false。</summary>
        public Vector2[] Shape => _shape;
        public bool Known => _known;
        public bool Busy { get; private set; }

        /// <summary>絵の点を、置いた場所での場面の座標（m）にする。点のないコマなら false。</summary>
        static bool Marks(CatClipData clip, int frame, Texture2D tex, Vector2 at, Vector2 size, Vector2[] to)
        {
            float[] m = clip.Meta.marks_px;
            int o = frame * Points * 2;
            if (m == null || m.Length < o + Points * 2 || m[o] < 0f) return false;
            for (int i = 0; i < Points; i++)
                to[i] = new Vector2(at.x + (m[o + i * 2] / clip.Width(tex) - 0.5f) * size.x, at.y + m[o + i * 2 + 1] / clip.Height(tex) * size.y);
            return true;
        }

        /// <summary>
        /// 今の絵の点を読む。changed なら、直前に出ていた形から、この絵へのつなぎを始める（どちらかに点がなければ始めない）。
        /// carry なら、前の形を足先まで体に付いていかせる（跳ぶ、段を使う動き）。そうでなければ、着いている足はその場に残す。
        /// </summary>
        public bool Next(CatClipData clip, int frame, Texture2D tex, Vector2 at, Vector2 size, Vector2 body, float time, bool changed, bool carry, float seconds)
        {
            bool had = _known;
            if (changed && had)
            {
                // つなぎの途中でまた切り替わったら、途中の形から始める。絵は、濃く出ていたほうを使う
                Array.Copy(_shape, _from, Points);
                if (!Busy || time - _start > _seconds * 0.5f)
                {
                    Array.Copy(_now, _fromRest, Points);
                    _fromTex = _nowTex;
                    _fromAt = _nowAt;
                    _fromSize = _nowSize;
                }
            }
            _known = Marks(clip, frame, tex, at, size, _now);
            _nowTex = tex;
            _nowAt = at;
            _nowSize = size;
            if (changed)
            {
                _start = had && _known ? time - 1f / 120f : -1f;
                _seconds = seconds;
                _carry = carry;
                _fromBody = _nowBody;
                if (_start >= 0f)
                {
                    Swap(NearFore, FarFore);
                    Swap(NearHind, FarHind);
                }
            }
            _nowBody = body;
            Busy = _known && _start >= 0f && time - _start < _seconds;
            if (!Busy)
            {
                _start = -1f;
                Array.Copy(_now, _shape, Points);
                return false;
            }
            Progress = Mathf.Clamp01((time - _start) / _seconds);
            Pose(Progress * Progress * (3f - 2f * Progress), body - _fromBody);
            return true;
        }

        Texture2D _nowTex;
        Vector2 _nowAt, _nowSize, _nowBody;
        public float Progress { get; private set; }

        /// <summary>左右の脚が入れ替わった姿勢につなぐときは、近いほうの脚どうしを対応させる（輪郭は同じなので、見分けがつかない）。</summary>
        void Swap(int near, int far)
        {
            float same = 0f, cross = 0f;
            for (int k = 0; k < 2; k++)
            {
                same += (_from[near + k] - _now[near + k]).magnitude + (_from[far + k] - _now[far + k]).magnitude;
                cross += (_from[far + k] - _now[near + k]).magnitude + (_from[near + k] - _now[far + k]).magnitude;
            }
            if (cross >= same) return;
            for (int k = 0; k < 2; k++)
            {
                (_from[near + k], _from[far + k]) = (_from[far + k], _from[near + k]);
                (_fromRest[near + k], _fromRest[far + k]) = (_fromRest[far + k], _fromRest[near + k]);
            }
        }

        /// <summary>s（0〜1）まで進んだ形を作る。moved は、切り替わってから体が進んだ距離。</summary>
        void Pose(float s, Vector2 moved)
        {
            for (int i = 0; i < Points; i++)
            {
                bool paw = i >= NearFore && (i - NearFore) % 2 == 1, wrist = i >= NearFore && !paw;
                _goal[i] = _from[i] + moved * (_carry ? 1f : paw ? 0f : wrist ? 0.5f : 1f);
                _shape[i] = Vector2.LerpUnclamped(_goal[i], _now[i], s);
            }
            // しっぽは、向きと長さで混ぜる。まっすぐ混ぜると、大きく振れるときに途中で短くなる
            for (int i = TailBase + 1; i <= TailBase + 3; i++)
            {
                Vector2 a = _goal[i] - _goal[i - 1], b = _now[i] - _now[i - 1];
                float turn = Mathf.DeltaAngle(Mathf.Atan2(a.y, a.x) * Mathf.Rad2Deg, Mathf.Atan2(b.y, b.x) * Mathf.Rad2Deg) * Mathf.Deg2Rad;
                float angle = Mathf.Atan2(a.y, a.x) + turn * s, length = Mathf.Lerp(a.magnitude, b.magnitude, s);
                _shape[i] = _shape[i - 1] + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * length;
            }
            foreach (int p in Paws)
            {
                float up = Mathf.Min(LiftMost, Mathf.Abs(_goal[p].x - _now[p].x) * Lift) * Mathf.Sin(Mathf.PI * s);
                _shape[p].y += up;
                _shape[p - 1].y += up * 0.5f;
            }
        }

        /// <summary>前の絵と今の絵を、今の形に変形した板にして足す。place は、場面の x, y（m）を板の上の点にする。</summary>
        public void Sprites(List<SplatSprite> sprites, Func<Vector2, bool, Vector3> place, float light)
        {
            // 前半は前の絵の上に新しい絵が現れ、後半は新しい絵の下で前の絵が消える。どちらかが必ず不透明なので、体が透けない
            sprites.Add(Board(_old, _fromTex, _fromRest, _fromAt, _fromSize, place, true, light, Mathf.Clamp01(2f - 2f * Progress)));
            sprites.Add(Board(_new, _nowTex, _now, _nowAt, _nowSize, place, false, light, Mathf.Clamp01(2f * Progress)));
        }

        SplatSprite Board(Skin skin, Texture2D tex, Vector2[] rest, Vector2 at, Vector2 size, Func<Vector2, bool, Vector3> place, bool under, float light, float alpha)
        {
            Build(skin, rest, _shape, at, size, p => place(p, under));
            return new SplatSprite { Texture = tex, Tint = new Color(light, light, light, alpha), Position = new Vector3(0f, 0f, place(at, under).z), Skin = skin.Mesh, SkinBones = skin.Bones, SkinRadii = skin.Radii };
        }

        static Limb Leg(Vector2[] p, bool fore, int wrist, float side)
        {
            // 付け根は、胴の下のほうに置く。奥の脚は少し後ろにずらす
            Vector2 top = fore ? p[Withers] * 0.3f + p[BellyFront] * 0.7f : p[Rump] * 0.25f + p[BellyRear] * 0.4f + p[Butt] * 0.35f;
            float r = fore ? 0.030f : 0.038f;
            return new Limb { A = top, B = p[wrist], C = p[wrist + 1], D = p[wrist + 1], Count = 3, Radius = new Vector4(r * side, 0.017f, 0.018f, 0.018f) };
        }

        static Limb Part(Vector2[] p, int part)
        {
            switch (part)
            {
                case 0: return Leg(p, false, FarHind, 0.8f);
                case 1: return Leg(p, true, FarFore, 0.8f);
                case 2: return new Limb { A = p[TailBase], B = p[TailBase + 1], C = p[TailBase + 2], D = p[TailBase + 3], Count = 4, Radius = new Vector4(0.018f, 0.016f, 0.016f, 0.016f) };
                case 4: return Leg(p, false, NearHind, 1f);
                default: return Leg(p, true, NearFore, 1f);
            }
        }

        const int Torso = 3;

        static void Bones(Skin skin, Vector2[] p)
        {
            int n = 0;
            void Bone(Vector2 a, Vector2 b, float ra, float rb, int part)
            {
                skin.Bones[n] = new Vector4(a.x, a.y, b.x, b.y);
                skin.Radii[n++] = new Vector4(ra, rb, part, 0f);
            }
            for (int part = 0; part < 6; part++)
            {
                if (part == Torso)
                {
                    Vector2 back = (p[Rump] + p[BellyRear]) * 0.5f, front = (p[Withers] + p[BellyFront]) * 0.5f, neck = (p[Nape] + p[Chest]) * 0.5f, head = (p[Ear] + p[Chin]) * 0.5f;
                    float ra = (p[Rump] - p[BellyRear]).magnitude * 0.46f, rb = (p[Withers] - p[BellyFront]).magnitude * 0.48f;
                    Bone(back, front, ra, rb, part);
                    Bone(front, neck, rb, (p[Nape] - p[Chest]).magnitude * 0.5f, part);
                    Bone(neck, head, (p[Nape] - p[Chest]).magnitude * 0.5f, 0.06f, part);
                    continue;
                }
                Limb limb = Part(p, part);
                for (int i = 0; i + 1 < limb.Count; i++) Bone(limb[i], limb[i + 1], limb.Radius[i], limb.Radius[i + 1], part);
            }
        }

        void Build(Skin skin, Vector2[] rest, Vector2[] shape, Vector2 at, Vector2 size, Func<Vector2, Vector3> place)
        {
            Bones(skin, rest);
            skin.At.Clear();
            skin.From.Clear();
            skin.Part.Clear();
            skin.Index.Clear();
            void Vertex(Vector2 from, Vector2 to, int part)
            {
                skin.At.Add(place(to));
                skin.From.Add(new Vector4((from.x - at.x) / size.x + 0.5f, (from.y - at.y) / size.y, from.x, from.y));
                skin.Part.Add(new Vector2(part, 0f));
            }
            void Quads(int first, int columns, int rows)
            {
                for (int y = 0; y < rows; y++)
                {
                    for (int x = 0; x < columns; x++)
                    {
                        int a = first + y * (columns + 1) + x, b = a + columns + 1;
                        skin.Index.Add(a); skin.Index.Add(a + 1); skin.Index.Add(b + 1);
                        skin.Index.Add(a); skin.Index.Add(b + 1); skin.Index.Add(b);
                    }
                }
            }
            // 奥の脚、しっぽ、胴、手前の脚の順に重ねる
            for (int part = 0; part < 6; part++)
            {
                int first = skin.At.Count;
                if (part == Torso)
                {
                    Fit(rest, shape);
                    for (int y = 0; y <= Rows; y++)
                    {
                        for (int x = 0; x <= Columns; x++)
                        {
                            var p = new Vector2(at.x + (x / (float)Columns - 0.5f) * size.x, at.y + y / (float)Rows * size.y);
                            Vertex(p, Bend(p, rest), part);
                        }
                    }
                    Quads(first, Columns, Rows);
                    continue;
                }
                Limb from = Part(rest, part), to = Part(shape, part);
                int steps = (from.Count - 1) * Cut;
                float wide = part == 2 ? 0.032f : 0.055f;
                for (int side = -1; side <= 1; side += 2)
                {
                    for (int i = -1; i <= steps + 1; i++)
                    {
                        // 付け根より手前と、足先より先へも少し伸ばす
                        Vector2 a = Along(from, i, steps, out Vector2 na), b = Along(to, i, steps, out Vector2 nb);
                        float w = side * wide * (part == 2 || i > Cut ? 0.75f : 1f);
                        Vertex(a + na * w, b + nb * w, part);
                    }
                }
                Quads(first, steps + 2, 1);
            }
            skin.Mesh.Clear();
            skin.Mesh.SetVertices(skin.At);
            skin.Mesh.SetUVs(0, skin.From);
            skin.Mesh.SetUVs(1, skin.Part);
            skin.Mesh.SetTriangles(skin.Index, 0);
        }

        /// <summary>折れ線を角のない曲線にした、i 番目の点と、横の向き。両端の外は、まっすぐ 3.5cm 伸ばす。</summary>
        static Vector2 Along(in Limb limb, int i, int steps, out Vector2 normal)
        {
            float u = Mathf.Clamp(i, 0, steps) / (float)Cut;
            Vector2 p = Curve(limb, u), ahead = Curve(limb, Mathf.Min(u + 0.12f, limb.Count - 1)), behind = Curve(limb, Mathf.Max(u - 0.12f, 0f));
            Vector2 d = (ahead - behind).normalized;
            normal = new Vector2(-d.y, d.x);
            return i < 0 ? p - d * 0.035f : i > steps ? p + d * 0.035f : p;
        }

        static Vector2 Curve(in Limb limb, float u)
        {
            int i = Mathf.Clamp(Mathf.FloorToInt(u), 0, limb.Count - 2);
            float t = u - i;
            Vector2 b = limb[i], c = limb[i + 1], a = i > 0 ? limb[i - 1] : b * 2f - c, d = i + 2 < limb.Count ? limb[i + 2] : c * 2f - b;
            return 0.5f * (2f * b + (c - a) * t + (2f * a - 5f * b + 4f * c - d) * (t * t) + (3f * b - a - 3f * c + d) * (t * t * t));
        }

        static double Kernel(Vector2 d)
        {
            double r = Math.Max(1e-9, (double)d.x * d.x + (double)d.y * d.y);
            return 0.5 * r * Math.Log(r);
        }

        /// <summary>胴の点を rest から shape へ動かす、なめらかな変形（薄板スプライン）を解く。</summary>
        void Fit(Vector2[] rest, Vector2[] shape)
        {
            int n = Body.Length, m = n + 3;
            for (int i = 0; i < m; i++) for (int j = 0; j < m + 2; j++) _solve[i, j] = 0.0;
            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j < n; j++) _solve[i, j] = Kernel(rest[Body[i]] - rest[Body[j]]);
                _solve[i, i] += 1e-5;
                _solve[i, n] = _solve[n, i] = 1.0;
                _solve[i, n + 1] = _solve[n + 1, i] = rest[Body[i]].x;
                _solve[i, n + 2] = _solve[n + 2, i] = rest[Body[i]].y;
                _solve[i, m] = shape[Body[i]].x - rest[Body[i]].x;
                _solve[i, m + 1] = shape[Body[i]].y - rest[Body[i]].y;
            }
            for (int c = 0; c < m; c++)
            {
                int best = c;
                for (int r = c + 1; r < m; r++) if (Math.Abs(_solve[r, c]) > Math.Abs(_solve[best, c])) best = r;
                if (best != c) for (int j = c; j < m + 2; j++) (_solve[c, j], _solve[best, j]) = (_solve[best, j], _solve[c, j]);
                for (int r = 0; r < m; r++)
                {
                    if (r == c) continue;
                    double k = _solve[r, c] / _solve[c, c];
                    for (int j = c; j < m + 2; j++) _solve[r, j] -= k * _solve[c, j];
                }
            }
            for (int r = 0; r < m; r++)
            {
                _solve[r, m] /= _solve[r, r];
                _solve[r, m + 1] /= _solve[r, r];
            }
        }

        Vector2 Bend(Vector2 p, Vector2[] rest)
        {
            int n = Body.Length, m = n + 3;
            double x = _solve[n, m] + _solve[n + 1, m] * p.x + _solve[n + 2, m] * p.y, y = _solve[n, m + 1] + _solve[n + 1, m + 1] * p.x + _solve[n + 2, m + 1] * p.y;
            for (int i = 0; i < n; i++)
            {
                double k = Kernel(p - rest[Body[i]]);
                x += _solve[i, m] * k;
                y += _solve[i, m + 1] * k;
            }
            return p + new Vector2((float)x, (float)y);
        }
    }
}
