using System;
using System.Collections.Generic;
using UnityEngine;

namespace Window.View
{
    /// <summary>描き足す電線。tools/splat_wires.py が書く wires.json。</summary>
    [Serializable]
    public sealed class WireData
    {
        [Serializable]
        public struct Wire { public float[] from, to; public float sag, thick; }
        public Wire[] wires;
    }

    /// <summary>
    /// 位置の決まった細い線として電線を描く。景色の粒では、電線は奥行きが決まらず、にじんで何重にも見える。
    /// 1本の線を短い板に分け、たるみに沿って並べる。板は奥行きを持つので、手前の木や屋根には隠れる。
    /// </summary>
    public sealed class WireSet
    {
        const int Pieces = 12;
        static readonly Color Dark = new Color(0.17f, 0.17f, 0.19f, 0.85f);

        readonly List<SplatSprite> _pieces = new List<SplatSprite>();
        readonly Texture2D _line;

        public WireSet(WireData data)
        {
            // 線の断面。ふちをぼかして、細くてもぎざぎざにならないようにする
            _line = new Texture2D(1, 8, TextureFormat.RGBA32, false, true)
            {
                filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave,
            };
            for (int y = 0; y < 8; y++)
            {
                float edge = Mathf.Clamp01(1.6f - Mathf.Abs(y - 3.5f) / 2.2f);
                _line.SetPixel(0, y, new Color(1f, 1f, 1f, edge));
            }
            _line.Apply(false);

            foreach (var w in data.wires)
            {
                Vector3 a = new Vector3(w.from[0], w.from[1], w.from[2]), b = new Vector3(w.to[0], w.to[1], w.to[2]);
                float drop = Vector3.Distance(a, b) * w.sag;
                Vector3 last = a;
                for (int i = 1; i <= Pieces; i++)
                {
                    float t = i / (float)Pieces;
                    // たるみは放物線で近似する（真ん中でいちばん下がる）
                    Vector3 p = Vector3.Lerp(a, b, t) + Vector3.down * (4f * drop * t * (1f - t));
                    Vector3 along = p - last;
                    // カメラは真横（+z）を見るので、画面の中で線に直角な向きは、x と高さの面で決まる
                    Vector3 across = new Vector3(-along.y, along.x, 0f).normalized * (w.thick * 2f);
                    _pieces.Add(new SplatSprite
                    {
                        Texture = _line, Tint = Dark, Flat = true, Origin = last - across * 0.5f, U = along, V = across,
                        Position = new Vector3(0f, 0f, (last.z + p.z) * 0.5f),
                    });
                    last = p;
                }
            }
        }

        /// <summary>線の板を足す。足した後は、呼ぶ側で奥行きの順に並べ直す。</summary>
        public void Sprites(List<SplatSprite> sprites) => sprites.AddRange(_pieces);
    }
}
