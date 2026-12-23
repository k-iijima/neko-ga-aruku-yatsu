using System.Collections.Generic;
using UnityEngine;
using Window.Core;
using Window.View;

namespace Window.App
{
    /// <summary>
    /// ネズミ狩り。ネコの様子をネズミに伝え、跳ぶ入力をネズミへの跳びつきに変え、前足が着いた時に捕れたかを決める。
    /// ネズミの決まりは Mouse（Core）、絵は MouseArt。
    /// </summary>
    public sealed class MouseHunt
    {
        public const float PawAhead = 0.08f;         // 跳んで着いたとき、体の立つ所から、前足の着く所まで（m）
        public const float NearestLeap = 0.35f;      // 跳びつくときの、いちばん短い跳ぶ距離（m）
        const float PawDown = 0.70f;                 // 跳ぶ絵の中で、前足が面に着く所（0〜1）。絵を作り直したら、拾い直す
        const float FreezeMost = 3.5f;               // 片足を上げたまま固まっていられる長さ（秒）

        readonly MouseArt _art;
        float _sinceCatch = -1f, _frozen;
        bool _crept, _pouncing;

        public Mouse Mouse { get; }

        public MouseHunt(MouseArt art, uint seed)
        {
            _art = art;
            Mouse = new Mouse(seed);
        }

        /// <summary>ネコの向いている先に、狙えるネズミがいる距離（m）。いなければ負。</summary>
        float Gap(CatBody body, CatMotion motion)
        {
            float gap = (Mouse.X - body.X) * motion.Facing;
            return Mouse.Settled ? gap : -1f;
        }

        /// <summary>今跳べば、前足がネズミに届くか。</summary>
        public bool InReach(CatBody body, CatMotion motion)
        {
            float gap = Gap(body, motion);
            return gap > NearestLeap && gap <= CatPilot.BoundLength + PawAhead + Mouse.GrabReach * 0.5f;
        }

        /// <summary>跳ぶ距離。ネズミに届くなら、前足がちょうどその上に着く距離にする。</summary>
        public float Leap(CatBody body, CatMotion motion)
            => InReach(body, motion) ? Mathf.Clamp(Gap(body, motion) - PawAhead, NearestLeap, CatPilot.BoundLength) : CatPilot.BoundLength;

        /// <summary>跳んだ。aimed は、跳ぶ前に InReach だったか。</summary>
        public void Jumped(bool aimed)
        {
            Mouse.Pounced(aimed);
            _pouncing = true;
        }

        /// <summary>忍び足で近づいて止まったら、足をそろえずに、その姿勢で固まる。</summary>
        public bool Freeze(CatBody body, CatMotion motion, int move, float pace, float dt)
        {
            if (move != 0) _crept = pace < 0.99f;
            // 押さえている間も、足を踏み替えない（ネズミをまたいで隠してしまう）
            if (Mouse.Now == Mouse.Act.Held && move == 0) return true;
            bool freeze = move == 0 && _crept && Gap(body, motion) > 0f && motion.Clip == CatClip.Walk && body.Grounded && _frozen < FreezeMost;
            _frozen = move != 0 || motion.Clip != CatClip.Walk ? 0f : _frozen + dt;
            return freeze;
        }

        /// <summary>ネズミを画面に収めるために、ネコを画面の後ろ寄りに置く間か。</summary>
        public bool Framing(CatBody body, CatMotion motion) => Mouse.Present && Mouse.Now != Mouse.Act.Held && (Mouse.X - body.X) * motion.Facing > 0f;

        public void Advance(CatBody body, CatMotion motion, TerrainGrid terrain, CatVisitor visitor, int move, float pace, float minX, float maxX, float dt)
        {
            if (_sinceCatch >= 0f) _sinceCatch += dt;
            if (motion.Calling) Mouse.Startle(body.X);
            if (_pouncing && (body.Maneuver != CatManeuver.JumpOver || body.ManeuverProgress >= PawDown))
            {
                // 前足が着いた。放物線で跳んだとき（段から跳び降りるなど）は、ネズミには届かない
                if (body.Maneuver == CatManeuver.JumpOver && Mouse.Grab(body.ManeuverToX + body.ManeuverSide * PawAhead)) _sinceCatch = 0f;
                _pouncing = false;
            }
            Mouse.Advance(dt, new Mouse.Prowler
            {
                X = body.X, Y = body.Y, Facing = motion.Facing, Moving = move != 0 && !motion.Seated, Creeping = pace < 0.99f,
                Steady = body.Grounded && body.Maneuver == CatManeuver.None && !motion.Turning, Resting = motion.Seated,
                Crowded = visitor != null && (visitor.Cat.OnWall || visitor.Cat.Now == RivalCat.Act.Leaping),
            }, terrain, minX, maxX);
        }

        public void Sprites(List<SplatSprite> sprites, LaneData lane, CatBody body, CatMotion motion)
        {
            float x = Mouse.X, line = lane.At(x) + CatDirector.FootBack;
            _art.Sprites(sprites, Mouse, line, lane.LipAt(x), lane.LightAt(x));
            _art.Marks(sprites, Mouse, new Vector3(body.X + motion.Facing * 0.1f, body.Y + 0.37f, lane.At(body.X) - 0.02f), _sinceCatch);
        }
    }
}
