using System;
using System.Collections.Generic;
using UnityEngine;
using Window.Core;

namespace Window.View
{
    /// <summary>塀のネズミの板。絵は tools/mouse_art.py が描いた試作用の物（実写ではない）で、種類ごとに一式ある。</summary>
    public sealed class MouseArt
    {
        [Serializable] sealed class Meta { public float mpp, cx, floor; }

        const float FootSink = 0.008f;           // 塀のふちが足先を隠すように下げる（m）
        const float Stride = 0.13f;              // 走る絵が1周する間に進む距離（m。クマネズミ）
        static readonly (string name, int count)[] Poses = { ("nibble", 4), ("listen", 2), ("watch", 2), ("run", 6), ("held", 4) };
        // 種類ごとの、絵のフォルダと、クマネズミを 1 とした大きさ
        static readonly (string folder, float size)[] Kinds = { ("house", 0.72f), ("roof", 1f), ("white", 0.95f) };

        readonly Dictionary<string, Texture2D[]>[] _poses = new Dictionary<string, Texture2D[]>[Kinds.Length];
        readonly Meta _meta;
        Texture2D _blob, _nut, _bubble;

        MouseArt(Meta meta) => _meta = meta;

        /// <summary>絵がそろっていなければ null（ネズミを出さない）。</summary>
        public static MouseArt FromResources(string root)
        {
            var text = Resources.Load<TextAsset>(root + "/meta");
            if (text == null) return null;
            var art = new MouseArt(JsonUtility.FromJson<Meta>(text.text)) { _nut = Resources.Load<Texture2D>(root + "/nut") };
            if (art._nut == null) return null;
            for (int k = 0; k < Kinds.Length; k++)
            {
                art._poses[k] = new Dictionary<string, Texture2D[]>();
                foreach (var (name, count) in Poses)
                {
                    var frames = new Texture2D[count];
                    for (int i = 0; i < count; i++)
                        if ((frames[i] = Resources.Load<Texture2D>($"{root}/{Kinds[k].folder}/{name}_{i}")) == null) return null;
                    art._poses[k][name] = frames;
                }
            }
            return art;
        }

        Texture2D Pose(Mouse m, float size)
        {
            Texture2D At(string name, float f) => _poses[(int)m.Kind][name][(int)(f % _poses[(int)m.Kind][name].Length)];
            switch (m.Now)
            {
                // かじっては止まる。ずっと同じ速さで揺れると、機械に見える
                case Mouse.Act.Nibbling: return At("nibble", m.Time % 1.3f < 0.95f ? m.Time * 12f : 0f);
                case Mouse.Act.Listening: return At("listen", m.Time * 5f);
                case Mouse.Act.Watching: return At("watch", m.Time * 4f);
                case Mouse.Act.Held: return At("held", m.Time * 7f);
                case Mouse.Act.Cowering: return At("held", m.Time * 14f);      // 平たく伏せて震える
                default: return At("run", m.Ran / (Stride * size) * 6f);
            }
        }

        /// <param name="line">塀の線に立つ板の奥行き。</param>
        /// <param name="lip">見た目の塀の上端と、当たり判定の面の差（m）。</param>
        public void Sprites(List<SplatSprite> sprites, Mouse m, float line, float lip, float light)
        {
            if (!m.Present) return;
            float size = Kinds[(int)m.Kind].size, mpp = _meta.mpp * size;
            var tex = Pose(m, size);
            float w = tex.width * mpp, h = tex.height * mpp, y = m.Y + lip - FootSink * size;
            // 跳びつかれている間と、押さえられている間は、ネコの前足の奥
            float z = line + m.Depth + (m.Now == Mouse.Act.Held || m.Hunted ? 0.006f : -0.004f);
            if (m.Depth < 0.05f)
            {
                if (_blob == null) _blob = HuntShow.Draw(32, (u, v) => Mathf.Pow(Mathf.Clamp01(1f - Mathf.Sqrt(u * u + v * v)), 1.5f));
                sprites.Add(new SplatSprite
                {
                    Texture = _blob, Tint = new Color(0f, 0f, 0f, 0.38f), Size = new Vector2(0.16f, 0.024f) * size, Position = new Vector3(m.X, y - 0.008f, line + 0.012f),
                });
            }
            sprites.Add(new SplatSprite
            {
                Texture = tex, Tint = new Color(light, light, light, 1f), Size = new Vector2(m.Facing < 0 ? -w : w, h),
                Position = new Vector3(m.X - m.Facing * (_meta.cx - 0.5f) * w, y - _meta.floor * h, z),
            });
            // 木の実。食べるほど小さくなり、速さの倍率が下がるのを見せる。位置は、絵の前足の所（m。クマネズミ）
            Vector2 paw = m.Now == Mouse.Act.Nibbling ? new Vector2(0.073f, 0.026f) : m.Now == Mouse.Act.Listening ? new Vector2(0.057f, 0.045f)
                : m.Now == Mouse.Act.Watching ? new Vector2(0.036f, 0.063f) : Vector2.zero;
            if (paw.x <= 0f) return;
            float nut = 0.044f * (0.3f + 0.7f * (m.Bonus - 1f) / (Mouse.FullBonus - 1f));
            sprites.Add(new SplatSprite
            {
                Texture = _nut, Tint = new Color(light, light, light, 1f), Size = new Vector2(nut, nut),
                Position = new Vector3(m.X + m.Facing * paw.x * size, y + paw.y * size - nut * 0.5f, z - 0.001f),
            });
        }

        /// <summary>次に来るネズミを匂いで当てて、ネコが頭の上の吹き出しに思い浮かべる。head は頭の上の点。</summary>
        public void Scent(List<SplatSprite> sprites, MouseKind kind, Vector3 head, int facing, float time)
        {
            if (_bubble == null) _bubble = HuntShow.Draw(128, (u, v) => (1f - Mathf.Sqrt(u * u + v * v)) * 40f);
            float grow = Mathf.Clamp01(time / 0.5f), bob = 0.006f * Mathf.Sin(time * 2.4f);
            void Puff(float x, float y, float w, float h, float from)
            {
                float k = Mathf.Clamp01((grow - from) * 3f);
                if (k <= 0f) return;
                sprites.Add(new SplatSprite
                {
                    Texture = _bubble, Tint = Color.white, Size = new Vector2(w, h) * k,
                    Position = head + new Vector3(facing * x, y + bob - h * k * 0.5f, 0f),
                });
            }
            Puff(0.02f, 0.03f, 0.02f, 0.02f, 0f);
            Puff(0.05f, 0.065f, 0.034f, 0.034f, 0.25f);
            // 雲の形。丸を3つ重ねる
            Puff(0.10f, 0.165f, 0.15f, 0.12f, 0.5f);
            Puff(0.24f, 0.165f, 0.15f, 0.12f, 0.5f);
            Puff(0.17f, 0.175f, 0.20f, 0.155f, 0.5f);
            if (grow < 0.95f) return;
            var tex = _poses[(int)kind]["nibble"][(int)(time * 6f) % 4];
            float mpp = _meta.mpp * Kinds[(int)kind].size * 0.72f, w2 = tex.width * mpp, h2 = tex.height * mpp;
            // 絵の真ん中（体と尾の間）が、雲の真ん中に来るように置く
            sprites.Add(new SplatSprite
            {
                Texture = tex, Tint = Color.white, Size = new Vector2(facing < 0 ? -w2 : w2, h2),
                Position = head + new Vector3(facing * (0.17f + 0.02f * Kinds[(int)kind].size), 0.135f + bob, -0.001f),
            });
        }
    }
}
