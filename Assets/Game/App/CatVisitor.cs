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
    /// 奥の屋根で座って待ち、主役が近づくと、2段で塀の上へ来る別のネコ（試作）。
    /// 1. 屋根から、塀の裏の庭へ跳び降りる。落ちていく途中で、塀の陰に入って見えなくなる。
    /// 2. 少しして、塀の裏から塀の上へ跳び乗ってくる。前足と頭が先に塀の上に現れる。
    /// 屋根から塀まで一跳びだと約5.5m で、実物のネコ（水平に 1.5〜2m）には跳べない。2段なら、どちらも跳べる距離になる。
    /// 景色には奥行きがあるので、絵を塀より奥に置くだけで、塀の粒が手前に重なって隠す。隠すための処理は足していない。
    /// </summary>
    public sealed class CatVisitor
    {
        const float FootSink = 0.012f;
        const float Back = 0.25f;         // 軒先から、屋根の上へこれだけ入った所に座る（m）
        const float Arc = 0.10f;          // 屋根を踏み切ってから、いちばん高い所までの高さ（m）
        const float Forward = 1.6f;       // 屋根から跳び降りるとき、手前へ進む距離（m）
        const float Garden = 1.1f;        // 塀の上端から、裏の庭の地面までの深さ（m）。見えない所なので目安
        const float Behind = 0.35f;       // 塀の裏で構える位置の、塀の線からの奥行き（m）
        const float Pause = 0.7f;         // 庭に降りてから、塀へ跳び乗るまでの間（秒）
        const float Dissolve = 0.1f;
        const float DropFrom = 0.10f, DropTakeOff = 0.26f, DropLand = 0.58f;   // 跳び降りる動きの、使い始め、踏み切り、着地（進み具合）

        public struct Plan
        {
            public RoofData.Edge Roof;    // 待つ屋根の縁
            public Vector3 Wall;          // 塀の上の着地点（足元）
            public float TriggerX;        // 主役のネコがここを過ぎたら動き出す
        }

        readonly CatClipData _sit, _drop, _up, _stand;
        readonly CatPath _upPath;
        readonly float _baseMpp, _rise, _fall, _dropLead, _upSeconds;
        readonly Vector3 _roof, _garden, _crouch, _wall;
        readonly float _triggerX;
        float _time, _startAt = -1f;

        public CatVisitor(CatClipData sit, CatClipData drop, CatClipData up, CatClipData stand, float baseMpp, Plan plan)
        {
            _sit = sit;
            _drop = drop;
            _up = up;
            _stand = stand;
            _baseMpp = baseMpp;
            _triggerX = plan.TriggerX;
            _wall = plan.Wall;
            _roof = new Vector3(plan.Roof.x, plan.Roof.y + plan.Roof.slope * Back, plan.Roof.z + Back);
            float ground = _wall.y - Garden;
            _garden = new Vector3(_roof.x + 0.3f, ground, _roof.z - Forward);
            // 屋根から庭まで落ちる時間は、重力で決まる
            _rise = Mathf.Sqrt(2f * CatBody.Gravity * Arc);
            _fall = _rise / CatBody.Gravity + Mathf.Sqrt(2f * (Arc + _roof.y - ground) / CatBody.Gravity);
            // 構える所から踏み切りまでは、絵の空中のコマと同じ速さで回す
            _dropLead = _fall * (DropTakeOff - DropFrom) / (DropLand - DropTakeOff);
            // 塀の裏から跳び乗る。主役の「跳び乗る」と同じ動きと通り道を、塀の裏から始める
            _upPath = up.Path(baseMpp);
            _crouch = new Vector3(_wall.x - _upPath.NaturalDx, ground, _wall.z + Behind);
            float peak = 1f;
            foreach (float v in _upPath.V) peak = Mathf.Max(peak, v);
            float ratio = Garden / Mathf.Max(0.01f, Mathf.Abs(_upPath.NaturalDy) * peak);
            _upSeconds = _upPath.Duration * Mathf.Clamp(Mathf.Sqrt(ratio * _upPath.AirAccel / CatBody.Gravity), CatBody.MinPathScale, CatBody.MaxPathScale);
        }

        /// <summary>この一刻みで、塀の上に足が着いた。</summary>
        public bool JustLanded { get; private set; }

        public void Advance(float dt, float catX)
        {
            float landsAt = _startAt + _dropLead + _fall + Pause + _upSeconds * _up.Meta.air_to;
            JustLanded = _startAt >= 0f && _time < landsAt && _time + dt >= landsAt;
            _time += dt;
            if (_startAt < 0f && catX >= _triggerX) _startAt = _time;
        }

        /// <summary>塀の上に来ていて、x から range（m）以内にいるか。</summary>
        public bool Near(float x, float range)
        {
            if (_startAt < 0f) return false;
            float landed = _time - _startAt - (_dropLead + _fall + Pause);
            return landed > 0f && Mathf.Abs(_wall.x - x) < range;
        }

        public void Sprites(List<SplatSprite> sprites)
        {
            if (_startAt < 0f)
            {
                Add(sprites, _sit, Loop(_sit, _time), _roof, 1f);
                return;
            }
            float t = _time - _startAt;
            int last = _drop.Frames.Count - 1;
            if (t < _dropLead + _fall)
            {
                // 屋根の上で構え、手前へ跳び降りる。庭に着く頃には、塀の陰に入っている
                Vector3 at = _roof;
                float p;
                if (t < _dropLead) p = Mathf.Lerp(DropFrom, DropTakeOff, t / _dropLead);
                else
                {
                    float sec = t - _dropLead;
                    p = Mathf.Lerp(DropTakeOff, DropLand, sec / _fall);
                    at = Vector3.Lerp(_roof, _garden, sec / _fall);
                    at.y = Mathf.Max(_garden.y, _roof.y + _rise * sec - 0.5f * CatBody.Gravity * sec * sec);
                }
                if (t < Dissolve) Add(sprites, _sit, Loop(_sit, _startAt), _roof, 1f);
                Add(sprites, _drop, Mathf.RoundToInt(p * last), at, Mathf.Clamp01(t / Dissolve));
                return;
            }
            t -= _dropLead + _fall + Pause;
            if (t < 0f) return;         // 塀の裏にいて、見えない
            if (t < _upSeconds)
            {
                float p = t / _upSeconds;
                _upPath.Sample(p, out float u, out float v);
                float over = v > 1f ? 1f + (v - 1f) * Mathf.Min(1f, CatBody.MaxOvershoot / Mathf.Max(1e-3f, (v - 1f) * Garden)) : v;
                // 奥行きは、足が面を離れている間に、塀の裏から塀の線の上へ寄せる
                float near = Mathf.InverseLerp(_up.Meta.air_from, _up.Meta.air_to, p);
                var body = new Vector3(_crouch.x + _upPath.NaturalDx * u, _crouch.y + Garden * over, Mathf.Lerp(_crouch.z, _wall.z, near));
                int n = _up.Frames.Count, frame = Mathf.Min(n - 1, Mathf.RoundToInt(p * (n - 1)));
                // 足が着いている間は、いちばん下の足を面（始めは庭、終わりは塀の上）に合わせる。空中は重心で置く
                bool planted = p < _up.Meta.air_from || p > _up.Meta.air_to;
                float surface = p < 0.5f ? _crouch.y : _wall.y;
                float mpp = _up.Mpp(_baseMpp);
                float centre = _stand.Meta.cy * _stand.Mpp(_baseMpp);
                float bottom = planted ? surface - (_up.Meta.cy - _up.Meta.foot_px[frame]) * mpp : body.y + centre - _up.Meta.cy * mpp;
                Place(sprites, _up, frame, body.x, bottom, body.z, 1f);
                return;
            }
            float since = t - _upSeconds;
            Add(sprites, _stand, Loop(_stand, since), _wall, 1f);
        }

        static int Loop(CatClipData clip, float time) => Mathf.FloorToInt(time * clip.Fps) % clip.Frames.Count;

        /// <summary>いちばん下の足を、足元の位置（at）に合わせて置く。</summary>
        void Add(List<SplatSprite> sprites, CatClipData clip, int frame, Vector3 at, float alpha)
        {
            float mpp = clip.Mpp(_baseMpp);
            bool centred = clip.Meta.foot_px != null && clip.Meta.foot_px.Length == clip.Frames.Count;
            Place(sprites, clip, frame, at.x, centred ? at.y - (clip.Meta.cy - clip.Meta.foot_px[frame]) * mpp : at.y, at.z, alpha);
        }

        void Place(List<SplatSprite> sprites, CatClipData clip, int frame, float x, float bottom, float z, float alpha)
        {
            var tex = clip.Frames[frame];
            float mpp = clip.Mpp(_baseMpp), w = tex.width * mpp, h = tex.height * mpp;
            sprites.Add(new SplatSprite
            {
                Texture = tex, Tint = new Color(1f, 1f, 1f, alpha), Size = new Vector2(w, h),
                Position = new Vector3(x - clip.Meta.cx * mpp + w * 0.5f, bottom - FootSink, z),
            });
        }
    }
}
