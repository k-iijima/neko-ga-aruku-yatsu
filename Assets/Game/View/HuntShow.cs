using System;
using System.Collections.Generic;
using UnityEngine;

namespace Window.View
{
    /// <summary>
    /// 狩りの大げさな演出。ネコと景色は実写のまま、跳びつく間は集中線、捕った瞬間は後光と巨大な得点を出す（バカゲーにする。ユーザー、2026-12-23）。
    /// 光は回るだけで、点滅させない。どれも、ネコの板のすぐ奥か手前に置く板。
    /// </summary>
    public sealed class HuntShow
    {
        const float Seconds = 2.2f;              // 捕った後の演出の長さ
        const float DigitHeight = 0.17f;         // 得点の字の高さ（m）
        const float DigitStep = 0.62f;           // 字の送り（高さに対する割合）
        const float PawSize = 0.06f, PawGap = 0.07f;
        const int PawMost = 8;

        readonly Texture2D[] _digits;            // 0〜9 と +
        Texture2D _rays, _lines, _paw, _wave;

        HuntShow(Texture2D[] digits) => _digits = digits;

        /// <summary>数字の絵（tools/mouse_art.py）がなければ null。</summary>
        public static HuntShow FromResources(string root)
        {
            var digits = new Texture2D[11];
            for (int i = 0; i < 11; i++)
                if ((digits[i] = Resources.Load<Texture2D>(i < 10 ? $"{root}/digit_{i}" : $"{root}/digit_plus")) == null) return null;
            return new HuntShow(digits);
        }

        /// <summary>跳びついている間の集中線。amount は濃さ（0〜1）、target は獲物の位置、back はネコの板より奥の奥行き。</summary>
        public void Lines(List<SplatSprite> sprites, Vector2 target, float back, float amount)
        {
            if (amount < 0.02f) return;
            if (_lines == null) _lines = Draw(1024, SpeedLines);
            Board(sprites, _lines, new Vector3(target.x, target.y, back), 4.4f, 0f, new Color(1f, 1f, 1f, 0.8f * amount));
        }

        /// <summary>声が、口から先へ弧になって飛ぶ。mouth は口の位置、since は声が出てからの秒数。</summary>
        public void Voice(List<SplatSprite> sprites, Vector3 mouth, int facing, float since)
        {
            if (_wave == null) _wave = Draw(256, (u, v) => (0.055f - Mathf.Abs(Mathf.Sqrt(u * u + v * v) - 0.9f)) * 60f * Mathf.Clamp01((u - 0.72f) * 9f));
            for (int i = 0; i < 4; i++)
            {
                float t = (since - i * 0.13f) / 0.75f;
                if (t <= 0f || t >= 1f) continue;
                float size = 0.12f + 2.6f * t;
                sprites.Add(new SplatSprite
                {
                    Texture = _wave, Tint = new Color(1f, 0.95f, 0.75f, 0.85f * (1f - t)), Size = new Vector2(facing < 0 ? -size : size, size),
                    Position = mouth - new Vector3(0f, size * 0.5f, 0f),
                });
            }
        }

        /// <param name="since">捕ってからの秒数。</param>
        /// <param name="grand">大げさにする度合い（1 がふつう。白いネズミと、3匹目ごとの大当たりは 1.6）。</param>
        /// <param name="threes">続けて捕った数を、3つの肉球の組で出す。3つ埋まると大当たり。</param>
        public void Caught(List<SplatSprite> sprites, Vector2 cat, float back, float front, int points, int streak, float since, float grand, bool threes)
        {
            if (since < 0f || since > Seconds) return;
            float fade = Mathf.Clamp01((Seconds - since) / 0.5f), rise = Mathf.Clamp01(since / 0.18f);
            if (_rays == null)
            {
                _rays = Draw(512, SunRays);
                _paw = Draw(64, Paw);
            }
            // 後光。ゆっくり回る
            Board(sprites, _rays, new Vector3(cat.x, cat.y + 0.18f, back), 3.4f * grand * (0.7f + 0.3f * rise), since * 0.35f, new Color(1f, 0.86f, 0.38f, 0.78f * fade * rise));

            // 得点。大きく落ちてきて、少し弾む
            float t = Mathf.Clamp01(since / 0.28f);
            float punch = 1f + 1.6f * (1f - t) * (1f - t) + 0.12f * Mathf.Sin(Mathf.Clamp01((since - 0.28f) / 0.3f) * Mathf.PI);
            Number(sprites, points, new Vector2(cat.x, cat.y + 0.46f + DigitHeight * grand * 0.5f + 0.03f * Mathf.Clamp01(since / Seconds)), front,
                DigitHeight * grand * punch, fade * Mathf.Clamp01(since / 0.08f));

            // 続けて捕った数の肉球。threes なら、3つの枠を出して、捕った分だけ埋める（あと何匹で大当たりかが見える）
            int n = Mathf.Min(PawMost, streak);
            if (threes)
            {
                int filled = streak < 1 ? 0 : (streak - 1) % 3 + 1;
                for (int i = 0; i < 3; i++)
                {
                    bool on = i < filled;
                    float k = i == filled - 1 ? Mathf.Clamp01((since - 0.3f) / 0.2f) : 1f, size = PawSize * 1.35f * (on ? k : 0.8f);
                    if (size < 0.002f) continue;
                    var tint = !on ? new Color(0.82f, 0.86f, 0.95f, 0.38f) : filled == 3 ? new Color(1f, 0.78f, 0.18f, 1f) : new Color(1f, 1f, 1f, 0.95f);
                    tint.a *= fade;
                    sprites.Add(new SplatSprite
                    {
                        Texture = _paw, Tint = tint, Size = new Vector2(size, size),
                        Position = new Vector3(cat.x + (i - 1) * PawGap * 1.4f, cat.y + 0.355f + (PawSize * 1.35f - size) * 0.5f, front),
                    });
                }
                return;
            }
            for (int i = 0; i < n; i++)
            {
                float k = Mathf.Clamp01(i == n - 1 ? (since - 0.3f) / 0.2f : since / 0.15f), size = PawSize * k;
                if (size < 0.002f) continue;
                sprites.Add(new SplatSprite
                {
                    Texture = _paw, Tint = new Color(1f, 1f, 1f, 0.95f * fade * k), Size = new Vector2(size, size),
                    Position = new Vector3(cat.x + (i - (n - 1) * 0.5f) * PawGap, cat.y + 0.37f + (PawSize - size) * 0.5f, front),
                });
            }
        }

        /// <summary>遊んでいない間にたまった得点。寝ているネコの上へ、ゆっくり浮かぶ。</summary>
        public void Gift(List<SplatSprite> sprites, Vector2 cat, float front, int points, float since)
        {
            const float seconds = 5f;
            if (since < 0f || since > seconds) return;
            Number(sprites, points, new Vector2(cat.x, cat.y + 0.42f + 0.10f * since / seconds), front, DigitHeight, Mathf.Clamp01(since / 0.6f) * Mathf.Clamp01((seconds - since) / 0.8f));
        }

        void Number(List<SplatSprite> sprites, int points, Vector2 middle, float front, float high, float alpha)
        {
            string text = "+" + points;
            float step = high * DigitStep;
            for (int i = 0; i < text.Length; i++)
            {
                var tex = _digits[text[i] == '+' ? 10 : text[i] - '0'];
                sprites.Add(new SplatSprite
                {
                    Texture = tex, Tint = new Color(1f, 1f, 1f, alpha), Size = new Vector2(high * tex.width / tex.height, high),
                    Position = new Vector3(middle.x + (i - (text.Length - 1) * 0.5f) * step, middle.y - high * 0.5f, front),
                });
            }
        }

        static void Board(List<SplatSprite> sprites, Texture2D tex, Vector3 centre, float size, float turn, Color tint)
        {
            var u = new Vector3(Mathf.Cos(turn), Mathf.Sin(turn), 0f) * size;
            var v = new Vector3(-u.y, u.x, 0f);
            sprites.Add(new SplatSprite { Texture = tex, Tint = tint, Flat = true, Origin = centre - (u + v) * 0.5f, U = u, V = v, Position = new Vector3(0f, 0f, centre.z) });
        }

        /// <summary>外から中心へ向かう、太さのばらばらな線。中心は空ける。</summary>
        static float SpeedLines(float u, float v)
        {
            float r = Mathf.Sqrt(u * u + v * v), a = Mathf.Atan2(v, u) / (2f * Mathf.PI) + 0.5f;
            const int n = 64;
            float best = 0f, at = a * n;
            int cell = Mathf.FloorToInt(at);
            float h = Hash(cell % n), width = 0.26f + 0.34f * Hash(cell % n + 200), start = 0.20f + 0.28f * h;
            float off = Mathf.Abs(at - cell - 0.5f) / Mathf.Max(0.01f, width * Mathf.Clamp01((r - start) * 2.2f));
            if (r > start) best = Mathf.Clamp01((1f - off) * 1.6f);
            return best * Mathf.Clamp01((1f - r) * 6f);
        }

        /// <summary>放射状の光。16本。外へ薄れる。</summary>
        static float SunRays(float u, float v)
        {
            float r = Mathf.Sqrt(u * u + v * v), a = Mathf.Atan2(v, u) / (2f * Mathf.PI) + 0.5f;
            float wave = Mathf.Abs(Mathf.Repeat(a * 16f, 1f) - 0.5f) * 2f;
            float beam = Mathf.Clamp01((wave - 0.42f) * 9f * Mathf.Max(0.15f, r));
            return Mathf.Clamp01(beam * Mathf.Pow(Mathf.Clamp01(1f - r), 0.8f) + 0.55f * Mathf.Pow(Mathf.Clamp01(1f - r * 1.7f), 2f));
        }

        internal static float Paw(float u, float v)
        {
            float Oval(float x, float y, float a, float b) => Mathf.Clamp01((1f - Mathf.Sqrt((u - x) * (u - x) / (a * a) + (v - y) * (v - y) / (b * b))) * 8f);
            return Mathf.Max(Oval(0f, -0.35f, 0.52f, 0.42f), Mathf.Max(Mathf.Max(Oval(-0.68f, 0.12f, 0.2f, 0.27f), Oval(0.68f, 0.12f, 0.2f, 0.27f)),
                Mathf.Max(Oval(-0.26f, 0.52f, 0.21f, 0.3f), Oval(0.26f, 0.52f, 0.21f, 0.3f))));
        }

        static float Hash(int i) => Mathf.Repeat(Mathf.Sin(i * 12.9898f + 4.1f) * 43758.5453f, 1f);

        /// <summary>白い模様を、濃さの式（-1〜1 の横と縦）から描く。</summary>
        public static Texture2D Draw(int n, Func<float, float, float> alpha)
        {
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, true, true) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(255f * Mathf.Clamp01(alpha((x + 0.5f) / n * 2f - 1f, (y + 0.5f) / n * 2f - 1f))));
            tex.SetPixels32(px);
            tex.Apply(true);
            return tex;
        }
    }
}
