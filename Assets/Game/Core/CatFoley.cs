using System;

namespace Window.Core
{
    /// <summary>ネコの体が立てる音の種類。寝息の、吸う、吐く。</summary>
    public enum CatCue { BreathIn, BreathOut }

    /// <summary>
    /// 体と動きの状態から、いつ、どの音が立つかを決める。どの音を鳴らすかは知らない。
    /// 足の立てる音（歩く、着地、爪）はない。ネコは肉球が柔らかく、離れた所からは聞こえない。
    /// </summary>
    public sealed class CatFoley
    {
        /// <summary>寝ている絵の片道の長さと、その往復の中で、胸がふくらみ始める所、しぼみ始める所（秒）。空なら、寝息を立てない。</summary>
        public float SleepLoopSeconds;
        public float[] InhaleAt = Array.Empty<float>(), ExhaleAt = Array.Empty<float>();

        /// <summary>音が立つたびに呼ぶ。</summary>
        public Action<CatCue> Cue;

        float _breath = -1f;

        /// <summary>動きを1刻み進めた後に、毎回呼ぶ。</summary>
        public void Advance(CatMotion motion)
        {
            float loop = 2f * SleepLoopSeconds;
            if (motion.Clip != CatClip.Sleep || loop <= 0f)
            {
                _breath = -1f;
                return;
            }
            float now = motion.Time % loop;
            if (now < _breath) _breath = -1f;   // 1往復して、頭に戻った
            foreach (float at in InhaleAt) if (_breath < at && now >= at) Cue?.Invoke(CatCue.BreathIn);
            foreach (float at in ExhaleAt) if (_breath < at && now >= at) Cue?.Invoke(CatCue.BreathOut);
            _breath = now;
        }
    }
}
