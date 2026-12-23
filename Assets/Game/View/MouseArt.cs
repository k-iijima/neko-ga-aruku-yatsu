using System;
using System.Collections.Generic;
using UnityEngine;
using Window.Core;

namespace Window.View
{
    /// <summary>
    /// 塀のネズミの板と、続けて捕った数の印。絵は tools/mouse_art.py が描いた試作用の物（実写ではない）。
    /// </summary>
    public sealed class MouseArt
    {
        [Serializable] sealed class Meta { public float mpp, cx, floor; }

        const float FootSink = 0.008f;           // 塀のふちが足先を隠すように下げる（m）
        const float Stride = 0.13f;              // 走る絵が1周する間に進む距離（m）
        const float MarkSize = 0.06f, MarkGap = 0.07f, MarkSeconds = 2.2f;
        const int MarkMost = 8;

        readonly Dictionary<string, Texture2D[]> _poses = new Dictionary<string, Texture2D[]>();
        readonly Meta _meta;
        Texture2D _blob, _paw;

        MouseArt(Meta meta) => _meta = meta;

        /// <summary>絵がなければ null（ネズミを出さない）。</summary>
        public static MouseArt FromResources(string root)
        {
            var text = Resources.Load<TextAsset>(root + "/meta");
            if (text == null) return null;
            var art = new MouseArt(JsonUtility.FromJson<Meta>(text.text));
            foreach (var (name, count) in new[] { ("nibble", 4), ("listen", 2), ("watch", 2), ("run", 6), ("held", 4) })
            {
                var frames = new Texture2D[count];
                for (int i = 0; i < count; i++)
                    if ((frames[i] = Resources.Load<Texture2D>($"{root}/{name}_{i}")) == null) return null;
                art._poses[name] = frames;
            }
            return art;
        }

        Texture2D Pose(Mouse m)
        {
            Texture2D At(string name, float f) => _poses[name][(int)(f % _poses[name].Length)];
            switch (m.Now)
            {
                // かじっては止まる。ずっと同じ速さで揺れると、機械に見える
                case Mouse.Act.Nibbling: return At("nibble", m.Time % 1.3f < 0.95f ? m.Time * 12f : 0f);
                case Mouse.Act.Listening: return At("listen", m.Time * 5f);
                case Mouse.Act.Watching: return At("watch", m.Time * 4f);
                case Mouse.Act.Held: return At("held", m.Time * 7f);
                default: return At("run", m.Ran / Stride * 6f);
            }
        }

        /// <param name="line">塀の線に立つ板の奥行き。</param>
        /// <param name="lip">見た目の塀の上端と、当たり判定の面の差（m）。</param>
        public void Sprites(List<SplatSprite> sprites, Mouse m, float line, float lip, float light)
        {
            if (!m.Present) return;
            var tex = Pose(m);
            float w = tex.width * _meta.mpp, h = tex.height * _meta.mpp, y = m.Y + lip - FootSink;
            if (m.Depth < 0.05f)
            {
                if (_blob == null) _blob = Draw(32, 16, (u, v) => Mathf.Pow(Mathf.Clamp01(1f - Mathf.Sqrt(u * u + v * v)), 1.5f));
                sprites.Add(new SplatSprite
                {
                    Texture = _blob, Tint = new Color(0f, 0f, 0f, 0.38f), Size = new Vector2(0.16f, 0.024f), Position = new Vector3(m.X, y - 0.008f, line + 0.012f),
                });
            }
            sprites.Add(new SplatSprite
            {
                Texture = tex, Tint = new Color(light, light, light, 1f), Size = new Vector2(m.Facing < 0 ? -w : w, h),
                // 跳びつかれている間と、押さえられている間は、ネコの前足の奥
                Position = new Vector3(m.X - m.Facing * (_meta.cx - 0.5f) * w, y - _meta.floor * h, line + m.Depth + (m.Now == Mouse.Act.Held || m.Hunted ? 0.006f : -0.004f)),
            });
        }

        /// <summary>捕った直後、ネコの頭の上に、続けて捕った数だけ肉球の印を出す。文字も数字も使わない。</summary>
        public void Marks(List<SplatSprite> sprites, Mouse m, Vector3 above, float since)
        {
            if (since < 0f || since > MarkSeconds) return;
            if (_paw == null) _paw = Draw(64, 64, Paw);
            int n = Mathf.Min(MarkMost, m.Streak);
            float fade = Mathf.Clamp01((MarkSeconds - since) / 0.5f);
            for (int i = 0; i < n; i++)
            {
                // 今とった分だけ、少し遅れて、膨らんで出る
                float t = Mathf.Clamp01(i == n - 1 ? (since - 0.15f) / 0.22f : since / 0.15f);
                float size = MarkSize * (i == n - 1 ? t * (1f + 0.5f * Mathf.Sin(t * Mathf.PI)) : 1f);
                if (size < 0.002f) continue;
                sprites.Add(new SplatSprite
                {
                    Texture = _paw, Tint = new Color(1f, 1f, 1f, 0.95f * fade * t), Size = new Vector2(size, size),
                    Position = above + new Vector3((i - (n - 1) * 0.5f) * MarkGap, (MarkSize - size) * 0.5f, 0f),
                });
            }
        }

        static float Paw(float u, float v)
        {
            float Oval(float x, float y, float a, float b) => Mathf.Clamp01((1f - Mathf.Sqrt((u - x) * (u - x) / (a * a) + (v - y) * (v - y) / (b * b))) * 8f);
            return Mathf.Max(Oval(0f, -0.35f, 0.52f, 0.42f), Mathf.Max(Mathf.Max(Oval(-0.68f, 0.12f, 0.2f, 0.27f), Oval(0.68f, 0.12f, 0.2f, 0.27f)),
                Mathf.Max(Oval(-0.26f, 0.52f, 0.21f, 0.3f), Oval(0.26f, 0.52f, 0.21f, 0.3f))));
        }

        static Texture2D Draw(int w, int h, Func<float, float, float> alpha)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, true, true) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp };
            var px = new Color[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    px[y * w + x] = new Color(1f, 1f, 1f, alpha((x + 0.5f) / w * 2f - 1f, (y + 0.5f) / h * 2f - 1f));
            tex.SetPixels(px);
            tex.Apply(true);
            return tex;
        }
    }
}
