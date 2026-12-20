using System;
using Unity.Collections;
using UnityEngine;

namespace Window.View
{
    /// <summary>
    /// 掘った跡。忍者が走る線の上に立てた縦の面（x と高さ）を升目に切り、掘った升目を覚える。
    /// 描く側（Splat.shader）は、奥行きの帯に入る粒のうち、掘った升目に重なる部分を画素ごとに切り取る。
    /// 升目で切るので、穴のふちはドット絵の形になる。
    /// </summary>
    public sealed class DigMask : IDisposable
    {
        public Texture2D Texture { get; }
        public float OriginX { get; }
        public float OriginY { get; }
        public float Cell { get; }

        readonly NativeArray<byte> _cells;
        bool _dirty;

        public DigMask(float minX, float maxX, float minY, float maxY, float cell)
        {
            OriginX = minX;
            OriginY = minY;
            Cell = cell;
            int cols = Mathf.CeilToInt((maxX - minX) / cell), rows = Mathf.CeilToInt((maxY - minY) / cell);
            Texture = new Texture2D(cols, rows, TextureFormat.R8, false, true)
            {
                filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave,
            };
            _cells = Texture.GetRawTextureData<byte>();
            for (int i = 0; i < _cells.Length; i++) _cells[i] = 0;
            Texture.Apply(false);
        }

        /// <summary>四角の範囲を掘る。新しく掘れた升目の数を返す。</summary>
        public int Dig(Rect area)
        {
            int x0 = Mathf.Max(0, Mathf.FloorToInt((area.xMin - OriginX) / Cell));
            int x1 = Mathf.Min(Texture.width, Mathf.CeilToInt((area.xMax - OriginX) / Cell));
            int y0 = Mathf.Max(0, Mathf.FloorToInt((area.yMin - OriginY) / Cell));
            int y1 = Mathf.Min(Texture.height, Mathf.CeilToInt((area.yMax - OriginY) / Cell));
            int dug = 0;
            var cells = _cells;
            for (int y = y0; y < y1; y++)
            {
                for (int x = x0; x < x1; x++)
                {
                    int i = y * Texture.width + x;
                    if (cells[i] != 0) continue;
                    cells[i] = 255;
                    dug++;
                }
            }
            _dirty |= dug > 0;
            return dug;
        }

        public bool IsDug(float x, float y)
        {
            int cx = Mathf.FloorToInt((x - OriginX) / Cell), cy = Mathf.FloorToInt((y - OriginY) / Cell);
            return cx >= 0 && cy >= 0 && cx < Texture.width && cy < Texture.height && _cells[cy * Texture.width + cx] != 0;
        }

        /// <summary>描く前に呼ぶ。掘った分を GPU に送る。</summary>
        public void Upload()
        {
            if (!_dirty) return;
            Texture.Apply(false);
            _dirty = false;
        }

        public void Dispose() => UnityEngine.Object.DestroyImmediate(Texture);
    }
}
