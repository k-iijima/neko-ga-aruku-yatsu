using System;
using System.Runtime.InteropServices;
using Unity.Collections;
using UnityEngine;

namespace Window.View
{
    /// <summary>
    /// tools/splat_export.py が書いた 3DGS を、描画用のバッファに載せる。
    /// ガウシアンは奥行きの薄い層に分かれ、層は奥から手前の順、層の中は x の小さい順に並んでいる。
    /// </summary>
    public sealed class SplatCloud : IDisposable
    {
        const int HeaderSize = 64;
        const uint Magic = 0x4C505357;   // "WSPL"
        const int Version = 2;

        [StructLayout(LayoutKind.Sequential)]
        struct Splat
        {
            public Vector3 Pos;
            public Vector3 CovA;
            public Vector3 CovB;
            public uint Color;
        }

        /// <summary>奥行き ZNear 以上 ZFar 未満の層。Start から Count 個。</summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct Slab
        {
            public float ZNear;
            public float ZFar;
            public int Start;
            public int Count;
        }

        public GraphicsBuffer Buffer { get; }
        /// <summary>ガウシアンごとの「壊れた時刻」（秒）。壊れていない物は Intact。</summary>
        public GraphicsBuffer State { get; }
        public const float Intact = 1e9f;
        /// <summary>「動かす物」の印。この粒は SplatView.Group の動きに付いていく。</summary>
        public const float Grouped = -1f;
        public int Count { get; }
        /// <summary>撮影したカメラが通った線。高さと、窓の外向きの位置。</summary>
        public float TrackHeight { get; }
        public float TrackDepth { get; }
        public float TrackMinX { get; }
        public float TrackMaxX { get; }
        /// <summary>奥から手前の順。</summary>
        public Slab[] Slabs { get; }
        public SplatPicker Picker { get; }
        /// <summary>粒をテクスチャに置く（ブラウザ版）。頂点シェーダーがバッファを読めない環境では、初めから true。読み込む前に決める。</summary>
        public static bool InTextures = SystemInfo.maxComputeBufferInputsVertex == 0;
        /// <summary>テクスチャに置いた粒。InTextures でなければ null（並びは SplatWeb.shader）。</summary>
        public Texture2D SplatTex { get; }
        public Texture2D ColorTex { get; }
        internal const int Across = 1024;    // テクスチャの横に並べる粒の数
        /// <summary>壊したか、動かす物にまとめた粒がある。</summary>
        public bool Touched { get; private set; }

        readonly float[] _xs;
        readonly Vector2[] _yz;
        readonly float[] _state;

        public SplatCloud(NativeArray<byte> data)
        {
            var head = data.GetSubArray(0, HeaderSize);
            if (head.GetSubArray(0, 4).Reinterpret<uint>(1)[0] != Magic)
                throw new InvalidOperationException("3DGS のファイルではない");
            var ints = head.GetSubArray(4, 8).Reinterpret<int>(1);
            if (ints[0] != Version)
                throw new InvalidOperationException($"3DGS のファイルの版が違う: {ints[0]}。tools/splat_export.py で書き出し直す");
            Count = ints[1];
            var floats = head.GetSubArray(12, 16).Reinterpret<float>(1);
            TrackHeight = floats[0];
            TrackDepth = floats[1];
            TrackMinX = floats[2];
            TrackMaxX = floats[3];
            int slabCount = head.GetSubArray(28, 4).Reinterpret<int>(1)[0];

            int slabBytes = slabCount * Marshal.SizeOf<Slab>();
            Slabs = data.GetSubArray(HeaderSize, slabBytes).Reinterpret<Slab>(1).ToArray();

            int stride = Marshal.SizeOf<Splat>();
            var splats = data.GetSubArray(HeaderSize + slabBytes, Count * stride).Reinterpret<Splat>(1);
            if (InTextures)
            {
                int down = (Count + Across - 1) / Across;
                SplatTex = Data(Across * 3, down, TextureFormat.RGBAFloat);
                ColorTex = Data(Across, down, TextureFormat.RGBA32);
                var texels = SplatTex.GetRawTextureData<Vector4>();
                var colors = ColorTex.GetRawTextureData<uint>();
                for (int i = 0; i < Count; i++)
                {
                    var s = splats[i];
                    texels[i * 3] = new Vector4(s.Pos.x, s.Pos.y, s.Pos.z, s.CovA.x);
                    texels[i * 3 + 1] = new Vector4(s.CovA.y, s.CovA.z, s.CovB.x, s.CovB.y);
                    texels[i * 3 + 2] = new Vector4(s.CovB.z, 0f, 0f, 0f);
                    colors[i] = s.Color;
                }
                SplatTex.Apply(false, true);
                ColorTex.Apply(false, true);
            }
            else
            {
                Buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, Count, stride);
                Buffer.SetData(splats);
            }
            _xs = new float[Count];
            _yz = new Vector2[Count];
            _state = new float[Count];
            Picker = new SplatPicker(this, Count);
            for (int i = 0; i < Count; i++)
            {
                Vector3 p = splats[i].Pos;
                _xs[i] = p.x;
                _yz[i] = new Vector2(p.y, p.z);
                _state[i] = Intact;
                Picker.Set(i, p, splats[i].CovA, splats[i].CovB);
            }
            if (InTextures) return;              // 壊す、動かすは、ブラウザ版にはない
            State = new GraphicsBuffer(GraphicsBuffer.Target.Structured, Count, sizeof(float));
            State.SetData(_state);
        }

        internal static Texture2D Data(int width, int height, TextureFormat format) => new Texture2D(width, height, format, false, true)
        {
            hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp,
        };

        /// <summary>層の中で、x が minX 以上 maxX 以下のガウシアンの範囲（全体での番号）。</summary>
        public void Range(in Slab slab, float minX, float maxX, out int first, out int count)
        {
            first = LowerBound(slab.Start, slab.Start + slab.Count, minX);
            count = LowerBound(first, slab.Start + slab.Count, maxX) - first;
        }

        int LowerBound(int lo, int hi, float x)
        {
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (_xs[mid] < x) lo = mid + 1;
                else hi = mid;
            }
            return lo;
        }

        /// <summary>
        /// 箱の中にある、まだ壊れていないガウシアンを、時刻 time に壊れたことにする。壊した数を返す。
        /// 描く側（Splat.shader）が、壊れた時刻からの経過で破片として飛ばし、消す。
        /// </summary>
        public int Break(Bounds box, float time) => Mark(box, time);

        /// <summary>箱の中の粒を、1つの「動かす物」にまとめる。まとめた数を返す。</summary>
        public int Group(Bounds box) => Mark(box, Grouped);

        int Mark(Bounds box, float time)
        {
            int broken = 0;
            Vector3 min = box.min, max = box.max;
            foreach (var slab in Slabs)
            {
                if (slab.ZFar <= min.z || slab.ZNear > max.z) continue;
                Range(slab, min.x, max.x, out int first, out int count);
                int lo = -1, hi = -1;
                for (int i = first; i < first + count; i++)
                {
                    Vector2 yz = _yz[i];
                    if (_state[i] != Intact || yz.x < min.y || yz.x > max.y || yz.y < min.z || yz.y > max.z) continue;
                    _state[i] = time;
                    if (lo < 0) lo = i;
                    hi = i;
                    broken++;
                }
                if (lo >= 0) State.SetData(_state, lo, lo, hi - lo + 1);
            }
            if (broken > 0) Touched = true;
            return broken;
        }

        /// <summary>壊した物をすべて元に戻す。</summary>
        public void Restore()
        {
            for (int i = 0; i < Count; i++) _state[i] = Intact;
            State.SetData(_state);
            Touched = false;
        }

        public void Dispose()
        {
            Picker.Dispose();
            Buffer?.Dispose();
            State?.Dispose();
            if (SplatTex != null) UnityEngine.Object.DestroyImmediate(SplatTex);
            if (ColorTex != null) UnityEngine.Object.DestroyImmediate(ColorTex);
        }
    }
}
