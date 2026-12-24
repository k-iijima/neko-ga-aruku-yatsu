using System;
using UnityEngine;

namespace Window.View
{
    /// <summary>
    /// 画面に入る粒だけを、奥から手前の順のまま選び出す。描く側（Splat.shader の2つ目のパス）は、選んだ番号の列を頭から描く。
    /// カメラは水平に動くだけで向きを変えないので、粒が写る高さ（奥行き 1 あたりの上下）は、カメラがどこにいても変わらない。
    /// 初めに一度計算しておけば、毎コマは比べるだけで済む。
    /// </summary>
    public sealed class SplatPicker : IDisposable
    {
        // 描く側は、中心から標準偏差の 3.33倍より外では、必ず 1/255 より薄くなって捨てる
        const float Reach = 3.34f;
        const float SteepestX = 1.2f;       // 画面の横の端の、奥行き 1 あたりの横のずれ。これより広くは写さない
        const float SpillPixels = 2.5f;     // 画素でのぼかしの分

        struct Box
        {
            public float Left, Right, Depth, Low, High;   // 横の範囲（m）、カメラからの奥行き、写る高さの範囲（奥行き 1 あたり）
        }

        readonly SplatCloud _cloud;
        readonly Box[] _boxes;
        readonly uint[] _picked;
        GraphicsBuffer _list, _quads;
        Texture2D _tex;
        int _room;
        int _count;

        public int Count => _count;
        public GraphicsBuffer List => _list;
        public GraphicsBuffer Quads => _quads;
        /// <summary>選んだ番号を置いたテクスチャ（SplatCloud.InTextures のとき。ふだんは null）。</summary>
        public Texture2D Tex => _tex;

        public SplatPicker(SplatCloud cloud, int count)
        {
            _cloud = cloud;
            _boxes = new Box[count];
            _picked = new uint[count];
        }

        internal void Set(int i, Vector3 p, Vector3 covA, Vector3 covB)
        {
            float z = p.z - _cloud.TrackDepth, y = p.y - _cloud.TrackHeight;
            if (z < 0.2f)
            {
                _boxes[i] = new Box { Left = float.MaxValue, Right = float.MinValue };    // 描く側も、これより近い粒は描かない
                return;
            }
            float v = Mathf.Abs(y / z);
            float up = Reach * Mathf.Sqrt(Mathf.Max(0f, covB.x + 2f * v * Mathf.Abs(covB.y) + v * v * covB.z));
            float side = Reach * Mathf.Sqrt(Mathf.Max(0f, covA.x + 2f * SteepestX * Mathf.Abs(covA.z) + SteepestX * SteepestX * covB.z));
            _boxes[i] = new Box { Left = p.x - side, Right = p.x + side, Depth = z, Low = (y - up) / z, High = (y + up) / z };
        }

        /// <summary>この見方で使えるか。撮影したカメラの通った線の上から、真横を見るときだけ。</summary>
        public bool Fits(in SplatView view, int width)
            => view.CullSides && view.Position.y == _cloud.TrackHeight && view.Position.z == _cloud.TrackDepth && !_cloud.Touched
                && 1.3f * Mathf.Max(view.Cx, width - view.Cx) / view.Fx < SteepestX;

        public void Begin() => _count = 0;

        /// <summary>層の真ん中の奥行きが nearest 以上 farthest 未満の層から選ぶ。選んだ列の中での範囲を返す。</summary>
        public void Pick(in SplatView view, int width, int height, float nearest, float farthest, out int first, out int count)
        {
            first = _count;
            float x = view.Position.x;
            float left = (-view.Cx - SpillPixels) / view.Fx, right = (width - view.Cx + SpillPixels) / view.Fx;
            float low = (-view.CyUp - SpillPixels) / view.Fy, high = (height - view.CyUp + SpillPixels) / view.Fy;
            float blur = Mathf.Abs(view.ShutterTravel);
            foreach (var slab in _cloud.Slabs)
            {
                float mid = 0.5f * (Mathf.Max(slab.ZNear, view.Position.z) + slab.ZFar);
                if (mid < nearest || mid >= farthest) continue;
                if (!SplatDraw.SideRange(_cloud, slab, view, width, out int from, out int n)) continue;
                for (int i = from, end = from + n; i < end; i++)
                {
                    ref Box b = ref _boxes[i];
                    if (b.High < low || b.Low > high) continue;
                    if (b.Right + blur - x < left * b.Depth || b.Left - blur - x > right * b.Depth) continue;
                    _picked[_count++] = (uint)i;
                }
            }
            count = _count - first;
        }

        /// <summary>選び終わったら、描く前に一度呼ぶ。</summary>
        public void Upload()
        {
            if (_count == 0) return;
            if (_room < _count)
            {
                Dispose();
                int size = Mathf.Min(_picked.Length, Mathf.Max(65536, _count * 3 / 2));
                if (_cloud.SplatTex != null)
                {
                    int down = (size + SplatCloud.Across - 1) / SplatCloud.Across;
                    size = down * SplatCloud.Across;
                    _tex = SplatCloud.Data(SplatCloud.Across, down, TextureFormat.RFloat);
                }
                else _list = new GraphicsBuffer(GraphicsBuffer.Target.Structured, size, sizeof(uint));
                _room = size;
                // 粒1つを頂点4つの四角で描く。頂点の番号 / 4 が、列の中の順番になる
                _quads = new GraphicsBuffer(GraphicsBuffer.Target.Index, size * 6, sizeof(uint));
                var quads = new uint[size * 6];
                for (uint i = 0; i < size; i++)
                {
                    uint k = i * 6, v = i * 4;
                    (quads[k], quads[k + 1], quads[k + 2], quads[k + 3], quads[k + 4], quads[k + 5]) = (v, v + 1, v + 2, v, v + 2, v + 3);
                }
                _quads.SetData(quads);
            }
            if (_tex == null)
            {
                _list.SetData(_picked, 0, 0, _count);
                return;
            }
            var texels = _tex.GetRawTextureData<float>();
            for (int i = 0; i < _count; i++) texels[i] = _picked[i];
            _tex.Apply(false);
        }

        public void Dispose()
        {
            _list?.Dispose();
            _quads?.Dispose();
            _list = _quads = null;
            if (_tex != null) UnityEngine.Object.DestroyImmediate(_tex);
            _tex = null;
            _room = 0;
        }
    }
}
