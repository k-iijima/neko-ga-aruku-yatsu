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
    /// 奥の屋根から塀の上へ来る別のネコの絵。動きの決まりは RivalCat、絵は tools/pack_visitor.py。
    /// どの絵も、足の着く点が meta の cx, cy にそろえてあるので、その点を RivalCat の位置に当てるだけでよい。
    /// 景色には奥行きがあるので、絵を塀の線より奥に置くだけで、塀の粒が手前に重なって隠す。隠すための処理は足していない。
    /// </summary>
    public sealed class CatVisitor
    {
        public static readonly string[] Names = { "wait", "drop", "climb", "sit", "rise", "leave" };

        const float EaveIn = 0.08f;       // 屋根の縁から、これだけ入った所に座る（m）
        const float FootSink = 0.012f;    // 塀のふちが足の先を隠すように、体を下げる（CatDirector と同じ）
        const float ShadeRoof = 0.30f, ShadeWall = 0.30f;

        readonly CatClipData _wait, _drop, _climb, _sit, _rise, _leave;
        readonly float _baseMpp;
        readonly LaneData _lane;

        public RivalCat Cat { get; }

        /// <summary>clips は Names の順。</summary>
        public CatVisitor(CatClipData[] clips, float baseMpp, RoofData.Edge roof, TerrainGrid terrain, LaneData lane)
        {
            (_wait, _drop, _climb, _sit, _rise, _leave) = (clips[0], clips[1], clips[2], clips[3], clips[4], clips[5]);
            _baseMpp = baseMpp;
            _lane = lane;
            Cat = new RivalCat(new RivalCat.Plan
            {
                RoofX = roof.x, RoofY = roof.y + roof.slope * EaveIn, RoofZ = roof.z + EaveIn,
                Top = x => terrain.GroundBelow(x, 3f) + lane.LipAt(x) - FootSink, Line = x => lane.At(x) + CatDirector.FootBack,
                WaitSeconds = (_wait.Frames.Count - 1) / _wait.Fps, SitSeconds = (_sit.Frames.Count - 1) / _sit.Fps,
                LeapSeconds = _drop.Meta.duration, LeapAir = _drop.Meta.duration * _drop.Meta.air_from,
                ClimbSeconds = _climb.Meta.duration, ClimbUp = _climb.Meta.duration * _climb.Meta.air_to, RiseSeconds = _rise.Meta.duration, LeaveLow = _leave.Meta.duration * _leave.Meta.air_to,
                LeaveSeconds = _leave.Meta.duration, LeaveAir = _leave.Meta.duration * _leave.Meta.air_from,
            });
        }

        /// <summary>shade は、足元を暗くする柔らかい丸。</summary>
        public void Sprites(List<SplatSprite> sprites, Texture2D shade)
        {
            float t = Cat.Time, lit = _lane.LightAt(Cat.X);
            switch (Cat.Now)
            {
                case RivalCat.Act.Waiting:
                    Shade(sprites, shade, ShadeRoof, 0.34f, 1f);
                    Add(sprites, _wait, Swing(_wait, t), 1f);
                    break;
                case RivalCat.Act.Leaping:
                {
                    float air = _drop.Meta.duration * _drop.Meta.air_from;
                    // 空中の絵は、落ちる時間いっぱいに広げる
                    float p = t < air ? t / _drop.Meta.duration : Mathf.Lerp(_drop.Meta.air_from, 1f, (t - air) / Cat.FallSeconds);
                    Shade(sprites, shade, ShadeRoof * Mathf.Clamp01(1f - (t - air) * 8f), 0.34f, 1f);
                    Add(sprites, _drop, At(_drop, p), 1f);
                    break;
                }
                case RivalCat.Act.Climbing:
                    Shade(sprites, shade, ShadeWall * Mathf.InverseLerp(0.5f, 0.8f, t / _climb.Meta.duration), 0.32f, lit);
                    Add(sprites, _climb, At(_climb, t / _climb.Meta.duration), lit);
                    break;
                case RivalCat.Act.Sitting:
                    Shade(sprites, shade, ShadeWall, 0.32f, lit);
                    Add(sprites, _sit, Swing(_sit, t), lit);
                    break;
                case RivalCat.Act.Rising:
                    Shade(sprites, shade, ShadeWall, 0.32f, lit);
                    Add(sprites, _rise, At(_rise, t / _rise.Meta.duration), lit);
                    break;
                case RivalCat.Act.Leaving:
                    Shade(sprites, shade, ShadeWall * Mathf.Clamp01(1f - (t - _leave.Meta.duration * _leave.Meta.air_from) * 8f), 0.32f, lit);
                    Add(sprites, _leave, At(_leave, t / _leave.Meta.duration), lit);
                    break;
            }
        }

        static int At(CatClipData clip, float p) => Mathf.Clamp(Mathf.RoundToInt(p * (clip.Frames.Count - 1)), 0, clip.Frames.Count - 1);

        /// <summary>端まで行ったら逆向きに戻す（見回す、しっぽを揺らすといった小さな動きなので、逆に回しても不自然でない）。</summary>
        static int Swing(CatClipData clip, float time)
        {
            int n = clip.Frames.Count, k = n > 1 ? Mathf.FloorToInt(time * clip.Fps) % (2 * n - 2) : 0;
            return k < n ? k : 2 * n - 2 - k;
        }

        /// <summary>足の着く点を Cat の位置に当てて置く。左を向くときは、その点を軸に左右反転する。</summary>
        void Add(List<SplatSprite> sprites, CatClipData clip, int frame, float lit)
        {
            var tex = clip.Frames[frame];
            float mpp = clip.Mpp(_baseMpp), w = clip.Width(tex) * mpp, h = clip.Height(tex) * mpp;
            sprites.Add(new SplatSprite
            {
                Texture = tex, Tint = new Color(lit, lit, lit, 1f), Size = new Vector2(w * Cat.Facing, h),
                Position = new Vector3(Cat.X + (w * 0.5f - clip.Meta.cx * mpp) * Cat.Facing, Cat.Y - clip.Meta.cy * mpp, Cat.Z),
            });
        }

        /// <summary>足の下の暗がり。これがないと、瓦や塀の上に浮いて見える。</summary>
        void Shade(List<SplatSprite> sprites, Texture2D shade, float strength, float width, float lit)
        {
            if (strength <= 0.01f) return;
            sprites.Add(new SplatSprite
            {
                Texture = shade, Tint = new Color(0f, 0f, 0f, strength * lit), Size = new Vector2(width, 0.045f),
                Position = new Vector3(Cat.X + 0.05f * Cat.Facing, Cat.Y - 0.02f, Cat.Z + 0.01f),
            });
        }
    }
}
