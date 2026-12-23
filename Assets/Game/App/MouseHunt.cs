using System.Collections.Generic;
using UnityEngine;
using Window.Core;
using Window.View;

namespace Window.App
{
    /// <summary>
    /// ネズミ狩り。ネコの様子をネズミに伝え、跳ぶ入力をネズミへの跳びつきに変え、前足が着いた時に捕れたかを決める。
    /// ネズミの決まりは Mouse、強化は HuntNet（どちらも Core）、絵は MouseArt、演出は HuntShow。
    /// </summary>
    public sealed class MouseHunt
    {
        public const float PawAhead = 0.08f;         // 跳んで着いたとき、体の立つ所から、前足の着く所まで（m）
        public const float NearestLeap = 0.35f;      // 跳びつくときの、いちばん短い跳ぶ距離（m）
        const float PawDown = 0.70f;                 // 跳ぶ絵の中で、前足が面に着く所（0〜1）。絵を作り直したら、拾い直す
        const float FreezeMost = 3.5f;               // 片足を上げたまま固まっていられる長さ（秒）
        const float SlowFrom = 0.34f, SlowTo = 0.62f, Slow = 0.38f;    // 跳びつく絵の中でスローにする所と、その速さ

        const float VoiceFrom = 0.4f;                // 鳴き始めてから、声が出るまで（秒。SoundPlan の声の遅れと同じ）
        const float NoticeSlow = 0.4f;               // 振り返る瞬間のスローの速さ

        const float ShowBack = 0.35f;                // 後光と集中線を置く奥行き（塀の線から。m）。塀の粒より奥にして、塀の面に光をにじませない

        readonly MouseArt _art;
        readonly HuntShow _show;
        float _sinceCatch = -1f, _sinceGift = -1f, _frozen, _lines, _called;
        bool _crept, _pouncing, _aimed, _rivalUp;
        int _gift;

        public Mouse Mouse { get; }
        public HuntNet Net { get; }
        public HuntStats Stats => Net.Stats;
        /// <summary>捕って、得点が入った。</summary>
        public System.Action Scored;

        public MouseHunt(MouseArt art, HuntShow show, HuntNet net, uint seed)
        {
            _art = art;
            _show = show;
            Net = net;
            Mouse = new Mouse(seed) { Stats = net.Stats };
        }

        /// <summary>遊んでいない間にたまった得点を、ネコの上に出す。</summary>
        public void Gift(int points) => (_gift, _sinceGift) = (points, 0f);

        /// <summary>ネコの向いている先に、狙えるネズミがいる距離（m）。いなければ負。</summary>
        float Gap(CatBody body, CatMotion motion) => Mouse.Settled ? (Mouse.X - body.X) * motion.Facing : -1f;

        /// <summary>今跳べば、前足がネズミに届くか。</summary>
        public bool InReach(CatBody body, CatMotion motion)
        {
            float gap = Gap(body, motion);
            return gap > NearestLeap && gap <= Stats.Reach + PawAhead + Stats.Grab * 0.5f;
        }

        /// <summary>跳ぶ距離。ネズミに届くなら、前足がちょうどその上に着く距離にする。</summary>
        public float Leap(CatBody body, CatMotion motion)
            => InReach(body, motion) ? Mathf.Clamp(Gap(body, motion) - PawAhead, NearestLeap, Stats.Reach) : CatPilot.BoundLength;

        /// <summary>跳んだ。aimed は、跳ぶ前に InReach だったか。</summary>
        public void Jumped(CatBody body, bool aimed)
        {
            Mouse.Pounced(aimed);
            _pouncing = true;
            _aimed = aimed && body.Maneuver == CatManeuver.JumpOver;
            if (_aimed) body.Hasten(Stats.Quick);
        }

        bool Soaring(CatBody body) => _pouncing && _aimed && body.Maneuver == CatManeuver.JumpOver && body.ManeuverProgress > SlowFrom && body.ManeuverProgress < SlowTo;

        /// <summary>音楽を決めるための、狩りの様子。</summary>
        public MusicCue Music(CatBody body) => new MusicCue
        {
            Prey = Mouse.Settled || Mouse.Hopping, Stared = Mouse.Now == Mouse.Act.Watching, Pouncing = _pouncing && _aimed, Soaring = Soaring(body), Caught = Mouse.Caught,
        };

        /// <summary>時間の進む速さ。獲物へ跳びつく空中だけ、大げさにスローにする。</summary>
        public float TimeScale(CatBody body) => Soaring(body) ? Slow : Noticing(body) ? NoticeSlow : 1f;

        /// <summary>左の瞳の強化で、ネズミが振り返る瞬間がゆっくり見えている。</summary>
        bool Noticing(CatBody body) => Stats.Slowly && Mouse.Now == Mouse.Act.Listening && !Mouse.Hunted && body.Maneuver == CatManeuver.None;

        /// <summary>鳴けば、いいことが起きる（すくむ、早く出てくる）。</summary>
        public bool VoiceHelps => Mouse.Settled ? Stats.Freeze > 0f && Mouse.CanFreeze : Mouse.Now == Mouse.Act.Away && Stats.Lure > 0f;

        /// <summary>忍び足で近づいて止まったら、足をそろえずに、その姿勢で固まる。</summary>
        public bool Freeze(CatBody body, CatMotion motion, int move, bool creeping, float dt)
        {
            if (move != 0) _crept = creeping;
            // 押さえている間も、足を踏み替えない（ネズミをまたいで隠してしまう）
            if (Mouse.Now == Mouse.Act.Held && move == 0) return true;
            bool freeze = move == 0 && _crept && Gap(body, motion) > 0f && motion.Clip == CatClip.Walk && body.Grounded && _frozen < FreezeMost;
            _frozen = move != 0 || motion.Clip != CatClip.Walk ? 0f : _frozen + dt;
            return freeze;
        }

        /// <summary>ネズミを画面に収めるために、ネコを画面の後ろ寄りに置く間か。</summary>
        public bool Framing(CatBody body, CatMotion motion) => Mouse.Present && Mouse.Now != Mouse.Act.Held && (Mouse.X - body.X) * motion.Facing > 0f;

        public void Advance(CatBody body, CatMotion motion, TerrainGrid terrain, CatVisitor visitor, int move, bool creeping, float minX, float maxX, float dt)
        {
            Mouse.Stats = Net.Stats;
            if (_sinceCatch >= 0f) _sinceCatch += dt;
            if (_sinceGift >= 0f) _sinceGift += dt;
            // 仲間になった別のネコは、塀の裏へ降りると、そこにいるネズミを塀へ追い上げる
            bool rivalUp = visitor != null && visitor.Cat.OnWall;
            if (_rivalUp && !rivalUp) Mouse.Drive();
            _rivalUp = rivalUp;
            // スローの間は時間が遅く進むので、線はその分速く出す
            _lines = Mathf.MoveTowards(_lines, Soaring(body) ? 1f : Noticing(body) ? 0.3f : 0f, dt * (Soaring(body) || Noticing(body) ? 16f : 5f));
            // 声は、鳴く動きの頭ではなく、口が開いてから聞こえる
            float called = motion.Calling ? _called + dt : 0f;
            if (called >= VoiceFrom) Mouse.Hear(body.X, _called < VoiceFrom);
            _called = called;
            if (_pouncing && (body.Maneuver != CatManeuver.JumpOver || body.ManeuverProgress >= PawDown))
            {
                // 前足が着いた。放物線で跳んだとき（段から跳び降りるなど）は、ネズミには届かない
                if (body.Maneuver == CatManeuver.JumpOver && Mouse.Grab(body.ManeuverToX + body.ManeuverSide * PawAhead))
                {
                    _sinceCatch = 0f;
                    Net.Earn(Mouse.LastPoints);
                    Scored?.Invoke();
                }
                _pouncing = false;
            }
            Mouse.Advance(dt, new Mouse.Prowler
            {
                X = body.X, Y = body.Y, Facing = motion.Facing, Moving = move != 0 && !motion.Seated, Creeping = creeping,
                Steady = body.Grounded && body.Maneuver == CatManeuver.None && !motion.Turning, Resting = motion.Seated,
                Crowded = visitor != null && (visitor.Cat.OnWall || visitor.Cat.Now == RivalCat.Act.Leaping),
            }, terrain, minX, maxX);
        }

        public void Sprites(List<SplatSprite> sprites, LaneData lane, CatBody body, CatMotion motion)
        {
            float x = Mouse.X, line = lane.At(x) + CatDirector.FootBack, cat = lane.At(body.X);
            _art.Sprites(sprites, Mouse, line, lane.LipAt(x), lane.LightAt(x));
            bool clear = body.Grounded && !motion.Seated && (_sinceCatch < 0f || _sinceCatch > 2.2f);
            if (Stats.Scent && !Mouse.Present && clear)
                _art.Scent(sprites, Mouse.Kind, Mouse.Twin, new Vector3(body.X + motion.Facing * 0.25f, body.Y + 0.32f, cat - 0.02f), motion.Facing, Mouse.Time);
            // 声の強化があるときだけ、鳴いた声が輪になって先へ飛ぶ
            if (_called >= VoiceFrom && (Stats.Lure > 0f || Stats.Freeze > 0f))
                _show.Voice(sprites, new Vector3(body.X + motion.Facing * 0.24f, body.Y + 0.27f, cat - 0.025f), motion.Facing, _called - VoiceFrom);
            _show.Lines(sprites, new Vector2(x, Mouse.Y + 0.05f), cat + ShowBack, _lines);
            _show.Caught(sprites, new Vector2(body.X + motion.Facing * 0.1f, body.Y), cat + ShowBack, cat - 0.03f, Mouse.LastPoints, Mouse.Streak, _sinceCatch,
                Mouse.Kind == MouseKind.White || Mouse.LastThird ? 1.6f : 1f, Stats.Third);
            _show.Gift(sprites, new Vector2(body.X, body.Y), cat - 0.03f, _gift, _sinceGift);
        }
    }
}
