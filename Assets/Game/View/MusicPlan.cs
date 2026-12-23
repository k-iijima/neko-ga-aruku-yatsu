using Window.Core;

namespace Window.View
{
    /// <summary>音楽を決めるのに使う、場面の様子。</summary>
    public struct MusicCue
    {
        /// <summary>狙えるネズミが塀の上にいる。</summary>
        public bool Prey;
        /// <summary>ネズミがこちらを見ている。</summary>
        public bool Stared;
        /// <summary>獲物へ跳びついている（跳んでから、前足が着くまで）。Soaring は、そのうちスローの間。</summary>
        public bool Pouncing, Soaring;
        /// <summary>強化の画面を開いている。</summary>
        public bool Map;
        /// <summary>捕った数。増えたら、捕った時の曲を鳴らす。</summary>
        public int Caught;
        /// <summary>何周目か。1周ごとに、曲の組（a、b）を替える（聴き比べのため。仮）。</summary>
        public int Round;
    }

    /// <summary>
    /// どの曲を、いつ、どの大きさで鳴らすかを決める。実機（MusicPlayer）と撮影の道具（Shot）の両方が、これを使う。
    /// - 忍び寄る: 狙えるネズミがいる間。ネズミがこちらを見ると、ぴたっと止まり、目をそらすと続きから鳴る。
    /// - 跳びつく: スローに入った瞬間の一撃。外すと、ぶつ切りで静かになる。
    /// - 捕る: ファンファーレ。
    /// - 強化の画面: 猫の顔を祀る曲。
    /// 何も起きていない間は鳴らさない（静かな住宅街に戻る）。
    /// </summary>
    public sealed class MusicPlan
    {
        public sealed class Track
        {
            public readonly string Kind;
            public readonly bool Loop;
            readonly float _most;
            float _aim, _fade = 1f, _level;
            /// <summary>Assets/Art/Audio/ の中の名前。</summary>
            public string Name { get; private set; }
            public float Volume => _level * _most;
            /// <summary>頭から鳴らし直した回数。増えたら、鳴らす側は頭へ戻す。</summary>
            public int Starts { get; private set; }
            public bool Sounding => _level > 0f || _aim > 0f;

            internal Track(string kind, bool loop, float most) => (Kind, Loop, _most) = (kind, loop, most);

            internal void Start(string set, float fade)
            {
                Name = $"music_{Kind}_{set}";
                Starts++;
                _level = fade > 0f ? 0f : 1f;
                To(1f, fade);
            }

            internal void To(float aim, float fade) => (_aim, _fade) = (aim, fade);

            internal void Advance(float dt)
            {
                float step = _fade > 0f ? dt / _fade : 1f;
                _level = _level < _aim ? System.Math.Min(_aim, _level + step) : System.Math.Max(_aim, _level - step);
            }
        }

        public static readonly string[] Sets = { "a", "b" };
        const float Stop = 0.06f, Resume = 0.12f, Leave = 0.8f;      // 曲を止める、戻す、去らせる秒数

        public readonly Track Sneak = new Track("sneak", true, 0.8f), Pounce = new Track("pounce", false, 0.9f),
            Catch = new Track("catch", false, 0.85f), Face = new Track("face", true, 0.8f);
        public readonly Track[] Tracks;
        MusicCue _was;
        bool _started;

        public MusicPlan() => Tracks = new[] { Sneak, Pounce, Catch, Face };

        public void Advance(MusicCue cue, float dt)
        {
            if (!_started) _was = new MusicCue { Caught = cue.Caught };
            _started = true;
            string set = Sets[cue.Round % Sets.Length];

            bool sneaking = cue.Prey && !cue.Map;
            if (sneaking && !(_was.Prey && !_was.Map)) Sneak.Start(set, Resume);
            if (!sneaking) Sneak.To(0f, cue.Caught > _was.Caught || cue.Map ? Stop : Leave);
            else if (cue.Stared || cue.Pouncing) Sneak.To(0f, Stop);
            else Sneak.To(1f, Resume);

            if (cue.Soaring && !_was.Soaring) Pounce.Start(set, 0f);
            if (cue.Caught > _was.Caught)
            {
                Pounce.To(0f, 0.15f);
                Catch.Start(set, 0f);
            }
            else if (!cue.Pouncing && _was.Pouncing) Pounce.To(0f, Stop);
            // 捕ってすぐ端まで歩いても、画面の曲と重ねない
            if (cue.Map && !_was.Map)
            {
                Pounce.To(0f, 0.4f);
                Catch.To(0f, 0.4f);
                Face.Start(set, 0.4f);
            }
            if (!cue.Map && _was.Map) Face.To(0f, 0.5f);

            _was = cue;
            foreach (var t in Tracks) t.Advance(dt);
        }
    }
}
