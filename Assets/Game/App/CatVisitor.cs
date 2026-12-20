using System.Collections.Generic;
using UnityEngine;
using Window.View;

namespace Window.App
{
    /// <summary>
    /// 奥の屋根から、手前の塀の上へ跳び乗ってくる別のネコ（試作）。景色には奥行きがあるので、絵を屋根の位置に置けば
    /// 手前の木に隠れ、手前へ動かせば、近づくぶんだけ大きく映る。絵の大きさは変えていない。
    /// 動きは「屋根の上から、こちらへ跳んで、横向きに着地する」1本の動画から取った連番。体の通り道は、
    /// 屋根の点と塀の上の点を結ぶ山なりの線で、踏み切りと着地のコマに合わせて進める。
    /// </summary>
    /// <summary>屋根の手前の縁。tools/splat_roofs.py が書く roofs.json。</summary>
    [System.Serializable]
    public sealed class RoofData
    {
        [System.Serializable]
        public struct Edge { public float x, y, z; }
        public Edge[] edges;

        /// <summary>横位置がいちばん近い縁。</summary>
        public Vector3 Nearest(float x)
        {
            var best = edges[0];
            foreach (var e in edges) if (Mathf.Abs(e.x - x) < Mathf.Abs(best.x - x)) best = e;
            return new Vector3(best.x, best.y, best.z);
        }
    }

    public sealed class CatVisitor
    {
        const float FootSink = 0.012f;
        public struct Plan
        {
            public Vector3 Roof;          // 屋根の上で待つ位置（足元）
            public Vector3 Wall;          // 塀の上の着地点（足元）
            public float TriggerX;        // 主役のネコがここを過ぎたら跳ぶ
            public float Seconds;         // 動き全体の秒数
            public float TakeOff, Land;   // 踏み切りと着地（動きの進み具合 0〜1）
            public float Arc;             // 山なりの高さ（m）
        }

        readonly CatClipData _clip;
        readonly float _mpp;
        readonly Plan _plan;
        float _time = -1f;

        public CatVisitor(CatClipData clip, float baseMpp, Plan plan)
        {
            _clip = clip;
            _mpp = clip.Mpp(baseMpp);
            _plan = plan;
        }

        public void Advance(float dt, float catX)
        {
            if (_time < 0f && catX >= _plan.TriggerX) _time = 0f;
            else if (_time >= 0f) _time += dt;
        }

        public void Sprites(List<SplatSprite> sprites)
        {
            float p = Mathf.Clamp01(Mathf.Max(0f, _time) / _plan.Seconds);
            int n = _clip.Frames.Count;
            int frame = Mathf.Min(n - 1, Mathf.RoundToInt(p * (n - 1)));
            var tex = _clip.Frames[frame];
            float s = Mathf.InverseLerp(_plan.TakeOff, _plan.Land, p);
            Vector3 at = Vector3.Lerp(_plan.Roof, _plan.Wall, s);
            at.y += 4f * _plan.Arc * s * (1f - s);
            // いちばん下の足を、通り道の高さに合わせる
            float below = _clip.Meta.foot_px != null && _clip.Meta.foot_px.Length == n ? _clip.Meta.foot_px[frame] : _clip.Meta.cy;
            float w = tex.width * _mpp, h = tex.height * _mpp;
            float bottom = at.y - (_clip.Meta.cy - below) * _mpp;
            sprites.Add(new SplatSprite
            {
                Texture = tex, Tint = Color.white, Size = new Vector2(w, h),
                Position = new Vector3(at.x - _clip.Meta.cx * _mpp + w * 0.5f, bottom - FootSink, at.z),
            });
        }
    }
}
