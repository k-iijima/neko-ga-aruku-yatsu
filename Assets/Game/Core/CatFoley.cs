using System;

namespace Window.Core
{
    /// <summary>ネコの体が立てる音の種類。</summary>
    public enum CatCue
    {
        /// <summary>足が着いた。</summary>
        Land,
        /// <summary>前足の爪が、面の角に掛かった。</summary>
        Hook,
        /// <summary>よじ登りながら、後ろ足の爪が面を掻いた。</summary>
        Scrape,
        /// <summary>届かずに、前足の爪が面をすべった。</summary>
        Slide,
        /// <summary>寝息。吸う、吐く。</summary>
        BreathIn, BreathOut,
        /// <summary>別のネコが、塀の上に着いた。</summary>
        OtherLand,
    }

    /// <summary>
    /// 体と動きの状態から、いつ、どの音が立つかを決める。どの音を鳴らすかは知らない。
    /// 歩く足音はない。ネコは肉球が柔らかく、歩くときは爪をしまうので、離れた所からは聞こえない。
    /// </summary>
    public sealed class CatFoley
    {
        // 絵の中で足が面を掻いている所（動きの進み具合）。絵を見て拾った。よじ登る・届かずに落ちる絵を作り直したら、拾い直す
        static readonly float[] ScrapeAt = { 0.47f, 0.59f, 0.70f, 0.80f };
        const float SlideAt = 0.52f;
        const float LoudDrop = 1.2f;            // この高さ（m）から降りたときに、着地の音がいちばん大きくなる
        const float SoftStep = 0.05f;           // これより低い所からの着地は、音がしない（m）

        /// <summary>寝ている絵の片道の長さと、その往復の中で、胸がふくらみ始める所、しぼみ始める所（秒）。空なら、寝息を立てない。</summary>
        public float SleepLoopSeconds;
        public float[] InhaleAt = Array.Empty<float>(), ExhaleAt = Array.Empty<float>();

        /// <summary>音が立つたびに呼ぶ。2つ目は強さ（0〜1）。</summary>
        public Action<CatCue, float> Cue;

        CatManeuver _maneuver;
        float _progress, _breath = -1f;
        bool _hooked, _landed;

        /// <summary>体と動きを1刻み進めた後に、毎回呼ぶ。</summary>
        public void Advance(CatBody body, CatMotion motion)
        {
            if (body.Maneuver != CatManeuver.None) Maneuver(body);
            else
            {
                // 決まった動きの終わりにも「着地した」が来る。ふつうは足がその前に着いていて、音はもう出している
                if (body.JustLanded && _maneuver != CatManeuver.None) Touch(body);
                else if (body.JustLanded && body.LastDrop > SoftStep) Cue?.Invoke(CatCue.Land, Strength(body.LastDrop));
                _maneuver = CatManeuver.None;
            }
            Breathe(motion);
        }

        void Maneuver(CatBody body)
        {
            float now = body.ManeuverProgress;
            if (_maneuver != body.Maneuver || now < _progress)
            {
                _maneuver = body.Maneuver;
                _progress = now;                // 空中で角をつかんだときは、途中から始まる。過ぎた所の音は鳴らさない
                _hooked = _landed = false;
            }
            bool climbing = _maneuver == CatManeuver.Scramble, slipping = _maneuver == CatManeuver.Slip;
            if ((climbing || slipping) && !_hooked && now >= body.ManeuverCatchAt)
            {
                _hooked = true;
                Cue?.Invoke(CatCue.Hook, 1f);
            }
            if (climbing)
            {
                foreach (float at in ScrapeAt)
                    if (_progress < at && now >= at) Cue?.Invoke(CatCue.Scrape, 1f);
            }
            if (slipping && _progress < SlideAt && now >= SlideAt) Cue?.Invoke(CatCue.Slide, 1f);
            if (now >= body.ManeuverLandAt) Touch(body);
            _progress = now;
        }

        /// <summary>決まった動きで、足が着いた。よじ登ったときは、体を引き上げてそっと足を置くので、音はしない。</summary>
        void Touch(CatBody body)
        {
            if (_landed || _maneuver == CatManeuver.Scramble) return;
            _landed = true;
            float drop = _maneuver == CatManeuver.Slip ? body.ManeuverEdgeY - body.ManeuverFromY : body.ManeuverFromY - body.ManeuverToY;
            Cue?.Invoke(CatCue.Land, Strength(drop));
        }

        void Breathe(CatMotion motion)
        {
            float loop = 2f * SleepLoopSeconds;
            if (motion.Clip != CatClip.Sleep || loop <= 0f)
            {
                _breath = -1f;
                return;
            }
            float now = motion.Time % loop;
            if (now < _breath) _breath = -1f;   // 1往復して、頭に戻った
            foreach (float at in InhaleAt) if (_breath < at && now >= at) Cue?.Invoke(CatCue.BreathIn, 1f);
            foreach (float at in ExhaleAt) if (_breath < at && now >= at) Cue?.Invoke(CatCue.BreathOut, 1f);
            _breath = now;
        }

        /// <summary>落ちた高さから、着地の音の強さ。登って着いたとき（高さが負）は、いちばん弱い音。</summary>
        static float Strength(float drop) => 0.45f + 0.55f * Math.Max(0f, Math.Min(1f, drop / LoudDrop));
    }
}
