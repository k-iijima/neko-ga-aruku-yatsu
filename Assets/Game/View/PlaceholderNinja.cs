using UnityEngine;

namespace Window.View
{
    /// <summary>仮の忍者の絵。位置と大きさ、隠れ方を確かめるためだけの物で、採用する絵ではない。</summary>
    public static class PlaceholderNinja
    {
        // . 透明  # 装束  o 肌  r 鉢巻  k 刀
        static readonly string[] Rows =
        {
            "................",
            "......####......",
            ".....######..rr.",
            ".....#oooo#rrr..",
            ".....######.....",
            "......####......",
            "....########....",
            "...##########.k.",
            "..###.####.##k..",
            "..##..####..k...",
            "......####.k....",
            "......####......",
            ".....######.....",
            "....###..###....",
            "...###....###...",
            "..###......##...",
            ".###.......###..",
            ".##.........##..",
        };

        public static Texture2D Create()
        {
            int h = Rows.Length, w = Rows[0].Length;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false, true)
            {
                filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp,
            };
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    px[(h - 1 - y) * w + x] = Rows[y][x] switch
                    {
                        '#' => new Color32(28, 30, 52, 255),
                        'o' => new Color32(226, 184, 150, 255),
                        'r' => new Color32(190, 40, 44, 255),
                        'k' => new Color32(170, 176, 186, 255),
                        _ => new Color32(0, 0, 0, 0),
                    };
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false);
            return tex;
        }
    }
}
