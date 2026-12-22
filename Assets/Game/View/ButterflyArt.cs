using System.Collections.Generic;
using UnityEngine;
using Window.Core;

namespace Window.View
{
    /// <summary>
    /// モンシロチョウを、羽2枚と体の板で描く。羽は、体の軸を蝶番にして開け閉めする平行四辺形。
    /// 実物の大きさ（羽を開いた幅 約5.8cm。モンシロチョウの大きいほう）なので、画面では 50画素ほどしかない。模様は、白い地、前羽の先の黒、黒い点だけ。
    /// </summary>
    public sealed class ButterflyArt
    {
        const float Span = 0.029f;           // 羽1枚の、付け根から先まで（m）
        const float Chord = 0.029f;          // 前羽と後ろ羽を合わせた、前後の長さ（m）
        const float BodyLength = 0.018f, BodyThick = 0.0032f;
        const float BodyLift = -0.006f;      // 足元から体の真ん中まで（m）。足の長さ 4mm から、ネコと同じく塀のふちに隠れる分（約1cm）を引いた

        Texture2D _wing, _body, _blob;

        /// <param name="light">その場の明るさ（ネコに掛ける物と同じ）。</param>
        public void Sprites(List<SplatSprite> sprites, Butterfly b, Vector3 toSun, float light)
        {
            if (!b.Present) return;
            if (_wing == null)
            {
                _wing = Wing(64);
                _body = Soft(32, 8, 0.75f);
                _blob = Soft(32, 32, 0f);
            }
            float yaw = b.Yaw * Mathf.Deg2Rad, open = b.Wing * Mathf.Deg2Rad;
            var centre = new Vector3(b.X, b.Y + BodyLift, b.Z);
            // 飛んでいる間は、頭を少し上げる
            var ahead = new Vector3(Mathf.Cos(yaw), b.Resting ? 0.12f : 0.35f, Mathf.Sin(yaw)).normalized;
            var side = Vector3.Cross(Vector3.up, ahead).normalized;
            var up = Vector3.Cross(ahead, side);
            if (b.Height < 0.2f)
            {
                float near = 1f - Mathf.Max(0f, b.Height) / 0.2f;
                sprites.Add(new SplatSprite
                {
                    Texture = _blob, Tint = new Color(0f, 0f, 0f, 0.35f * near), Size = new Vector2(0.034f, 0.012f),
                    Position = new Vector3(b.X, b.Y - b.Height - 0.014f, b.Z + 0.005f),
                });
            }
            foreach (float s in new[] { 1f, -1f })
            {
                Vector3 outward = (side * (s * Mathf.Cos(open)) + up * Mathf.Sin(open)).normalized;
                var normal = Vector3.Cross(ahead, outward);
                // 羽は薄く、裏から当たった光も透ける。どちらの面でも、日に向くほど明るい
                float lit = light * (0.82f + 0.20f * Mathf.Abs(Vector3.Dot(normal, toSun)));
                sprites.Add(new SplatSprite
                {
                    Texture = _wing, Tint = new Color(lit, lit, lit * 0.97f, 1f), Flat = true,
                    Origin = centre - ahead * (Chord * 0.55f), U = ahead * Chord, V = outward * Span,
                    // 奥の羽、体、手前の羽の順に重ねる
                    Position = new Vector3(0f, 0f, b.Z + 0.002f * Mathf.Sign(outward.z)),
                });
            }
            float dark = light * 0.22f;
            var along = ahead * BodyLength;
            var thick = Vector3.Cross(Vector3.forward, ahead).normalized * BodyThick;
            sprites.Add(new SplatSprite
            {
                Texture = _body, Tint = new Color(dark, dark, dark, 1f), Flat = true, Origin = centre - along * 0.5f - thick * 0.5f, U = along, V = thick,
                Position = new Vector3(0f, 0f, b.Z),
            });
        }

        // 羽の形。横が体に沿った向き（0 が尾、1 が頭）、縦が付け根から先
        static readonly Vector2[] Fore =
        {
            new Vector2(0.55f, 0f), new Vector2(0.72f, 0f), new Vector2(0.86f, 0.35f), new Vector2(0.97f, 0.75f), new Vector2(0.98f, 0.92f),
            new Vector2(0.92f, 0.99f), new Vector2(0.80f, 0.95f), new Vector2(0.62f, 0.82f), new Vector2(0.50f, 0.66f),
        };
        static readonly Vector2[] Hind =
        {
            new Vector2(0.30f, 0f), new Vector2(0.62f, 0f), new Vector2(0.60f, 0.45f), new Vector2(0.52f, 0.68f), new Vector2(0.38f, 0.76f),
            new Vector2(0.20f, 0.70f), new Vector2(0.06f, 0.50f), new Vector2(0.05f, 0.30f), new Vector2(0.15f, 0.10f),
        };

        static Texture2D Wing(int n)
        {
            var px = new Color[n * n];
            const int fine = 4;
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    float r = 0f, g = 0f, b = 0f, a = 0f;
                    for (int k = 0; k < fine * fine; k++)
                    {
                        var p = new Vector2((x + (k % fine + 0.5f) / fine) / n, (y + (k / fine + 0.5f) / fine) / n);
                        bool fore = Inside(Fore, p);
                        if (!fore && !Inside(Hind, p)) continue;
                        var c = fore ? new Color(0.97f, 0.97f, 0.93f) : new Color(0.95f, 0.94f, 0.85f);
                        // 前羽の先の黒と、黒い点。付け根は、体の毛で灰色がかる
                        float tip = Mathf.Clamp01((p.x * 0.5f + p.y - 1.30f) * 12f);
                        float spot = fore ? Mathf.Max(Dot(p, 0.76f, 0.62f), Dot(p, 0.60f, 0.64f)) : Dot(p, 0.50f, 0.60f);
                        c = Color.Lerp(c, new Color(0.20f, 0.19f, 0.18f), Mathf.Max(tip * 0.85f, spot * 0.8f));
                        c = Color.Lerp(new Color(0.55f, 0.54f, 0.50f), c, Mathf.Clamp01(0.4f + p.y * 5f));
                        r += c.r;
                        g += c.g;
                        b += c.b;
                        a += 1f;
                    }
                    // 縁の外にも羽の色を入れておく。縮めて描いたときに、縁が黒ずまない
                    px[y * n + x] = a > 0f ? new Color(r / a, g / a, b / a, a / (fine * fine)) : new Color(0.95f, 0.95f, 0.9f, 0f);
                }
            }
            return Make(n, n, px);
        }

        static float Dot(Vector2 p, float x, float y) => Mathf.Clamp01((0.065f - Vector2.Distance(p, new Vector2(x, y))) * 40f);

        static bool Inside(Vector2[] shape, Vector2 p)
        {
            bool inside = false;
            for (int i = 0, j = shape.Length - 1; i < shape.Length; j = i++)
                if (shape[i].y > p.y != shape[j].y > p.y && p.x < (shape[j].x - shape[i].x) * (p.y - shape[i].y) / (shape[j].y - shape[i].y) + shape[i].x) inside = !inside;
            return inside;
        }

        /// <summary>ふちのぼけた楕円。solid は、ぼかさない内側の割合。</summary>
        static Texture2D Soft(int w, int h, float solid)
        {
            var px = new Color[w * h];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    float u = (x + 0.5f) / w * 2f - 1f, v = (y + 0.5f) / h * 2f - 1f;
                    px[y * w + x] = new Color(1f, 1f, 1f, Mathf.Clamp01((1f - Mathf.Sqrt(u * u + v * v)) / (1f - solid)));
                }
            }
            return Make(w, h, px);
        }

        static Texture2D Make(int w, int h, Color[] px)
        {
            // 小さく映るので、縮小版を持たせる（なければ、羽ばたくたびにちらつく）
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, true, true) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp };
            tex.SetPixels(px);
            tex.Apply(true);
            return tex;
        }
    }
}
