using System.Collections.Generic;
using UnityEngine;
using Window.Core;
using Window.View;

namespace Window.App
{
    /// <summary>
    /// 座っているネコのところへ、チョウを来させる。ネコが前足でつつき、最後の一突きで逃げる。
    /// つつく絵は、座っている絵の最初の姿勢から始まる。ネコがその姿勢に戻る頃に着くように、来る時を合わせる。
    /// </summary>
    public sealed class ButterflyVisit
    {
        const float Settled = 0.5f;              // 止まってから、ネコが手を出すまでの、いちばん短い間（秒）
        const float Again = 40f;                 // 前に来てから、次に来るまでの、いちばん短い間（秒）
        const float Chance = 0.6f;               // 2回目からは、座るたびにこの割合で来る
        const float Level = 0.03f;               // 止まる所の面が、ネコの足元とこれだけ違ったら来ない（m）
        const float InFront = 0.012f;            // ネコの板より、これだけ手前に止まる（m）

        readonly Butterfly _butterfly;
        readonly ButterflyArt _art = new ButterflyArt();
        readonly CatClipData _poke;
        readonly float _mpp;
        float _time, _cameAt = -1f, _poked;
        bool _expected;
        CatClip _last;

        public ButterflyVisit(CatClipData poke, float baseMpp, uint seed)
        {
            _poke = poke;
            _mpp = poke.Mpp(baseMpp);
            _butterfly = new Butterfly(seed);
        }

        /// <summary>来た、つついた、逃げた、を知らせる（記録用）。</summary>
        public System.Action<string> Happened;

        public void Advance(CatMotion motion, CatBody body, TerrainGrid terrain, LaneData lane, float dt)
        {
            _time += dt;
            if (motion.Clip == CatClip.SitDown && _last != CatClip.SitDown)
                _expected = _cameAt < 0f || (_time - _cameAt > Again && _butterfly.Next() < Chance);
            if (motion.Clip == CatClip.Poke && !motion.Withdrawing) Tap(motion);
            // 立とうとしたら（操作された）、手を出している途中でも逃げる
            if (_butterfly.Present && (motion.Withdrawing || (motion.Clip != CatClip.Sit && motion.Clip != CatClip.Poke))) _butterfly.Leave(true);
            if (_expected && motion.Clip == CatClip.Sit && !_butterfly.Present)
            {
                float loop = 2f * motion.SitLoopSeconds, left = loop - motion.Time % Mathf.Max(0.01f, loop), wait = Butterfly.ComeSeconds + Settled;
                if (left <= wait + 0.1f && left >= wait) Come(motion, body, terrain, lane);
            }
            _butterfly.Advance(dt);
            motion.Tempted = _butterfly.RestedFor > Settled * 0.8f;
            _last = motion.Clip;
        }

        void Come(CatMotion motion, CatBody body, TerrainGrid terrain, LaneData lane)
        {
            _expected = false;
            float x = body.X + motion.Facing * (_poke.Meta.spot_px - _poke.Meta.cx) * _mpp;
            if (Mathf.Abs(terrain.GroundBelow(x, body.Y + 0.2f) - body.Y) > Level || Mathf.Abs(terrain.GroundBelow(x + motion.Facing * 0.04f, body.Y + 0.2f) - body.Y) > Level) return;
            _cameAt = _time;
            _butterfly.Come(x, body.Y + lane.LipAt(x), lane.At(x) + CatDirector.FootBack - InFront, motion.Facing);
            Happened?.Invoke("チョウが来る");
        }

        void Tap(CatMotion motion)
        {
            float frame = motion.Time * (_poke.Frames.Count - 1);
            int[] taps = _poke.Meta.taps;
            if (_last != CatClip.Poke) _poked = 0f;
            for (int i = 0; i < taps.Length; i++)
            {
                if (_poked >= taps[i] || frame < taps[i]) continue;
                bool final = i == taps.Length - 1;
                if (final) _butterfly.Leave(false);
                else _butterfly.Startle();
                Happened?.Invoke(final ? "チョウが逃げる" : "つつく");
            }
            _poked = frame;
        }

        public void Sprites(List<SplatSprite> sprites, Vector3 toSun, float light) => _art.Sprites(sprites, _butterfly, toSun, light);
    }
}
