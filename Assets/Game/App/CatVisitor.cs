using System.Collections.Generic;
using UnityEngine;
using Window.Core;
using Window.View;

namespace Window.App
{
    /// <summary>屋根の手前の縁。tools/splat_roofs.py が書く roofs.json。</summary>
    [System.Serializable]
    public sealed class RoofData
    {
        [System.Serializable]
        public struct Edge { public float x, y, z, slope; }
        public Edge[] edges;

        /// <summary>横位置がいちばん近い縁。</summary>
        public Edge Nearest(float x)
        {
            var best = edges[0];
            foreach (var e in edges) if (Mathf.Abs(e.x - x) < Mathf.Abs(best.x - x)) best = e;
            return best;
        }
    }

    /// <summary>
    /// 奥の屋根で座って待ち、主役が近づくと立ち上がって、手前の塀の上へ跳び乗ってくる別のネコ（試作）。
    /// 景色には奥行きがあるので、絵を屋根の位置に置けば手前の木に隠れ、手前へ動かせば、近づくぶんだけ大きく映る。
    /// 絵の大きさは変えない。空中は、重力で決まる放物線で動かす（踏み切りと着地のコマに、その時間を合わせる）。
    /// </summary>
    public sealed class CatVisitor
    {
        const float FootSink = 0.012f;
        const float Back = 0.25f;         // 軒先から、屋根の上へこれだけ入った所に座る（m）
        const float Arc = 0.12f;          // 踏み切ってから、いちばん高い所までの高さ（m）
        const float Dissolve = 0.1f;

        public struct Plan
        {
            public RoofData.Edge Roof;    // 待つ屋根の縁
            public Vector3 Wall;          // 塀の上の着地点（足元）
            public float TriggerX;        // 主役のネコがここを過ぎたら立ち上がる
        }

        readonly CatClipData _sit, _jump, _stand;
        readonly float _baseMpp, _seconds, _takeOff, _land, _rise;
        readonly Vector3 _roof, _wall;
        readonly float _triggerX;
        float _time, _jumpAt = -1f;

        public CatVisitor(CatClipData sit, CatClipData jump, CatClipData stand, float baseMpp, Plan plan)
        {
            _sit = sit;
            _jump = jump;
            _stand = stand;
            _baseMpp = baseMpp;
            _triggerX = plan.TriggerX;
            _roof = new Vector3(plan.Roof.x, plan.Roof.y + plan.Roof.slope * Back, plan.Roof.z + Back);
            _wall = plan.Wall;
            _takeOff = jump.Meta.air_from;
            _land = jump.Meta.air_to;
            // 空中にいる時間は、重力で決まる。絵の踏み切りから着地までが、その時間になるように全体の長さを決める
            _rise = Mathf.Sqrt(2f * CatBody.Gravity * Arc);
            float air = _rise / CatBody.Gravity + Mathf.Sqrt(2f * (Arc + _roof.y - _wall.y) / CatBody.Gravity);
            _seconds = air / Mathf.Max(0.05f, _land - _takeOff);
        }

        public void Advance(float dt, float catX)
        {
            _time += dt;
            if (_jumpAt < 0f && catX >= _triggerX) _jumpAt = _time;
        }

        public void Sprites(List<SplatSprite> sprites)
        {
            if (_jumpAt < 0f)
            {
                Add(sprites, _sit, Loop(_sit, _time), _roof, 1f);
                return;
            }
            float t = _time - _jumpAt, p = t / _seconds;
            if (p >= 1f)
            {
                float since = t - _seconds;
                if (since < Dissolve) Add(sprites, _jump, _jump.Frames.Count - 1, _wall, 1f);
                Add(sprites, _stand, Loop(_stand, since), _wall, Mathf.Clamp01(since / Dissolve));
                return;
            }
            Vector3 at = _roof;
            if (p > _takeOff)
            {
                float tau = Mathf.Min(p, _land) - _takeOff, whole = _land - _takeOff;
                at = Vector3.Lerp(_roof, _wall, tau / whole);
                float sec = tau * _seconds;
                at.y = Mathf.Max(_wall.y, _roof.y + _rise * sec - 0.5f * CatBody.Gravity * sec * sec);
                if (p >= _land) at = _wall;
            }
            if (t < Dissolve) Add(sprites, _sit, Loop(_sit, _jumpAt), _roof, 1f);
            Add(sprites, _jump, Mathf.Min(_jump.Frames.Count - 1, Mathf.RoundToInt(p * (_jump.Frames.Count - 1))), at, Mathf.Clamp01(t / Dissolve));
        }

        static int Loop(CatClipData clip, float time) => Mathf.FloorToInt(time * clip.Fps) % clip.Frames.Count;

        /// <summary>いちばん下の足を、足元の位置（at）に合わせて置く。</summary>
        void Add(List<SplatSprite> sprites, CatClipData clip, int frame, Vector3 at, float alpha)
        {
            var tex = clip.Frames[frame];
            float mpp = clip.Mpp(_baseMpp), w = tex.width * mpp, h = tex.height * mpp;
            bool centred = clip.Meta.foot_px != null && clip.Meta.foot_px.Length == clip.Frames.Count;
            float bottom = centred ? at.y - (clip.Meta.cy - clip.Meta.foot_px[frame]) * mpp : at.y;
            sprites.Add(new SplatSprite
            {
                Texture = tex, Tint = new Color(1f, 1f, 1f, alpha), Size = new Vector2(w, h),
                Position = new Vector3(at.x - clip.Meta.cx * mpp + w * 0.5f, bottom - FootSink, at.z),
            });
        }
    }
}
