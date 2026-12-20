using System;
using System.Runtime.InteropServices;
using Unity.Collections;
using UnityEngine;

namespace Window.View
{
    /// <summary>tools/splat_export.py が書いた 3DGS を、描画用のバッファに載せる。</summary>
    public sealed class SplatCloud : IDisposable
    {
        const int HeaderSize = 64;
        const uint Magic = 0x4C505357;   // "WSPL"

        [StructLayout(LayoutKind.Sequential)]
        struct Splat
        {
            public Vector3 Pos;
            public Vector3 CovA;
            public Vector3 CovB;
            public uint Color;
        }

        public GraphicsBuffer Buffer { get; }
        public int Count { get; }
        /// <summary>撮影したカメラが通った線。高さと、窓の外向きの位置。</summary>
        public float TrackHeight { get; }
        public float TrackDepth { get; }
        public float TrackMinX { get; }
        public float TrackMaxX { get; }

        readonly float[] _depths;   // 奥から手前の順（大きい順）

        public SplatCloud(NativeArray<byte> data)
        {
            var head = data.GetSubArray(0, HeaderSize);
            if (head.GetSubArray(0, 4).Reinterpret<uint>(1)[0] != Magic)
                throw new InvalidOperationException("3DGS のファイルではない");
            var ints = head.GetSubArray(4, 8).Reinterpret<int>(1);
            if (ints[0] != 1) throw new InvalidOperationException("3DGS のファイルの版が違う: " + ints[0]);
            Count = ints[1];
            var floats = head.GetSubArray(12, 16).Reinterpret<float>(1);
            TrackHeight = floats[0];
            TrackDepth = floats[1];
            TrackMinX = floats[2];
            TrackMaxX = floats[3];

            int stride = Marshal.SizeOf<Splat>();
            Buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, Count, stride);
            var splats = data.GetSubArray(HeaderSize, Count * stride).Reinterpret<Splat>(1);
            Buffer.SetData(splats);
            _depths = new float[Count];
            for (int i = 0; i < Count; i++) _depths[i] = splats[i].Pos.z;
        }

        /// <summary>奥行き z より奥にあるガウシアンの数。並びの先頭からこの数だけが、z に置いた物の後ろに描かれる。</summary>
        public int CountBehind(float z)
        {
            int lo = 0, hi = Count;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (_depths[mid] > z) lo = mid + 1;
                else hi = mid;
            }
            return lo;
        }

        public void Dispose() => Buffer.Dispose();
    }
}
