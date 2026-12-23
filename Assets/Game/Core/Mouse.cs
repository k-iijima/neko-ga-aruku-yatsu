using System;

namespace Window.Core
{
    /// <summary>
    /// 塀の上に来るネズミ。ネコに背を向けて物を食べ、ときどき顔を上げ（予兆）、立ち上がってこちらを見る。見ている間に動くと逃げる。
    /// 食べている間に近づき、届く所から跳びつけば捕れる。捕っても、前足の下からすり抜けて逃げる（殺さない）。
    /// 逃げるときは、必ずその前に、こちらを見る姿が見えている（すぐ近くまで寄りすぎたときと、声を出したときを除く）。
    /// </summary>
    public sealed class Mouse
    {
        public enum Act { Away, Coming, Nibbling, Listening, Watching, Fleeing, Held }

        public const float ComeGap = 1.6f;            // 食べる所の、ネコからの距離（m）。画面の端は、狩りの間は約1.7m 先
        public const float WalkLead = 0.2f;          // ネコが歩いているときに、さらに先へ出る距離（m）
        public const float HearWalk = 1.45f;          // ふつうの歩きは、この距離から聞こえて、顔を上げる（m）。画面に入ってからにする
        public const float TooClose = 0.45f;          // 忍び足でも、これより寄ると気づいて逃げる（m）
        public const float LostGap = 2.6f;            // ネコがこれより離れたら、いなくなる（m）
        public const float ListenSeconds = 0.45f;     // 顔を上げてから、こちらを見るまで（秒）。止まるための間
        public const float Grace = 0.25f;             // 見られてから、これだけ動いていても許す（秒）
        const float ListenLess = 0.17f, GraceLess = 0.10f;   // 用心深くなると、上の2つがここまで縮む（秒）
        public const float GrabReach = 0.12f;         // 前足の着く所と、これだけずれていても押さえられる（m）
        public const float HoldSeconds = 1.5f;        // 押さえている長さ（秒）
        const float HoldLeast = 0.5f, Level = 0.05f, Behind = 0.22f, ClimbSeconds = 0.22f, Below = 0.14f;
        const float ComeSpeed = 1.1f, ComeRun = 0.28f, FleeSpeed = 2.3f, FleeAccel = 14f, FleeRun = 0.4f, Bored = 6f;
        // 跳びつかれてから、走り出すまで（秒）。食べていれば、前足が着くまで（約1.1秒）に間に合わない
        const float ReactEating = 1.6f, ReactMissed = 0.6f, ReactListening = 0.4f, ReactWatching = 0.12f;

        /// <summary>ネコの様子。Moving は、人が進む向きを押しているか（止まる前に足をそろえる動きは数えない）。</summary>
        public struct Prowler
        {
            public float X, Y;
            public int Facing;
            public bool Moving, Creeping, Steady, Resting;
            /// <summary>ほかのネコが塀にいる。その間は来ない。いれば逃げる。</summary>
            public bool Crowded;
        }

        uint _random;
        float _wait = 1.5f, _length, _seen, _react = -1f, _speed, _run, _spotX, _bored, _fall;
        bool _diving, _wasHeld;

        public Mouse(uint seed) => _random = seed == 0 ? 1u : seed;

        public Act Now { get; private set; }
        /// <summary>今の様子になってからの秒数。</summary>
        public float Time { get; private set; }
        public float X { get; private set; }
        /// <summary>足元の高さ（当たり判定の面。見た目の塀の上端との差は、描く側が足す）。</summary>
        public float Y { get; private set; }
        /// <summary>塀の線からの奥行き（m）。塀の裏から出てきて、塀の裏へ逃げる。</summary>
        public float Depth { get; private set; }
        public int Facing { get; private set; } = 1;
        /// <summary>走った距離の合計（m）。走る絵を進めるのに使う。</summary>
        public float Ran { get; private set; }
        /// <summary>捕った数と、続けて捕った数。続くほど、用心深いネズミが来る。</summary>
        public int Caught { get; private set; }
        public int Streak { get; private set; }
        public int Escaped { get; private set; }
        /// <summary>捕った、逃げた、を知らせる（記録用）。</summary>
        public Action<string> Happened;

        public bool Present => Now != Act.Away;
        /// <summary>塀の上に落ち着いていて、狙える。</summary>
        public bool Settled => Now == Act.Nibbling || Now == Act.Listening || Now == Act.Watching;
        /// <summary>ネコが、このネズミへ跳んでいる最中か。</summary>
        public bool Hunted => _react >= 0f;
        /// <summary>用心深さ（0〜1）。</summary>
        public float Wary => Math.Min(1f, Streak / 8f);

        /// <summary>場面を頭から始めるときに、数を引き継ぐ。</summary>
        public void Carry(Mouse old) => (Caught, Streak, Escaped) = (old.Caught, old.Streak, old.Escaped);

        float Between(float a, float b)
        {
            _random ^= _random << 13;
            _random ^= _random >> 17;
            _random ^= _random << 5;
            return a + (b - a) * ((_random >> 8) / 16777216f);
        }

        void Begin(Act act, float length = 0f)
        {
            Now = act;
            Time = 0f;
            _length = length;
        }

        /// <summary>ネコが跳んだ。aimed は、このネズミに届く跳び方か。何をしていたかで、走り出すまでの間が決まる。</summary>
        public void Pounced(bool aimed)
        {
            if (!Settled || _react >= 0f) return;
            _react = Now == Act.Watching ? ReactWatching : Now == Act.Listening ? ReactListening : aimed ? ReactEating : ReactMissed;
        }

        /// <summary>ネコの前足が pawX に着いた。押さえたら true。</summary>
        public bool Grab(float pawX)
        {
            if (!Settled || Math.Abs(X - pawX) > GrabReach) return false;
            Caught++;
            Streak++;
            _react = -1f;
            Begin(Act.Held, HoldSeconds);
            Happened?.Invoke("ネズミを捕った");
            return true;
        }

        /// <summary>大きな声がした。</summary>
        public void Startle(float catX)
        {
            if (Settled || Now == Act.Coming) Flee(X >= catX ? 1 : -1, "声で逃げた");
        }

        void Flee(int side, string why)
        {
            _wasHeld = Now == Act.Held;
            if (!_wasHeld && why != null)
            {
                Streak = 0;
                Escaped++;
            }
            Facing = side;
            _react = -1f;
            _speed = _run = _fall = 0f;
            _diving = false;
            Begin(Act.Fleeing);
            if (why != null) Happened?.Invoke("ネズミが" + why);
        }

        public void Advance(float dt, in Prowler cat, TerrainGrid terrain, float minX, float maxX)
        {
            Time += dt;
            float gap = Math.Abs(X - cat.X);
            int away = X >= cat.X ? 1 : -1;
            if (Settled)
            {
                if (_react >= 0f)
                {
                    _react -= dt;
                    // 食べている最中に跳びつかれたら、気づいて顔を上げるが、間に合わない
                    if (Now == Act.Nibbling && _react < ReactEating - 0.6f) Begin(Act.Listening, 9f);
                    if (_react < 0f)
                    {
                        Flee(away, "跳びつきをかわした");
                        return;
                    }
                }
                else
                {
                    _bored = cat.Resting ? _bored + dt : 0f;
                    if (cat.Moving && gap < TooClose) { Flee(away, "近すぎて逃げた"); return; }
                    if (cat.Crowded || gap > LostGap || _bored > Bored) { Flee(away, null); return; }
                }
            }
            switch (Now)
            {
                case Act.Away:
                    if (Time >= _wait && cat.Steady && !cat.Resting && !cat.Crowded && !Come(cat, terrain, minX, maxX)) _wait = Time + 0.3f;
                    break;
                case Act.Coming:
                    float up = Math.Min(1f, Time / ClimbSeconds);
                    Depth = Behind * (1f - up);
                    Y = terrain.GroundBelow(X, cat.Y + 0.1f) - Below * (1f - up) * (1f - up);
                    if (up < 1f) break;
                    float left = Math.Abs(_spotX - X), step = Math.Min(left, Math.Min(ComeSpeed, 0.15f + left * 8f) * dt);
                    X += Facing * step;
                    Ran += step;
                    if (left < 0.004f) Begin(Act.Nibbling, Between(1.9f, 2.6f) - 0.6f * Wary);
                    break;
                case Act.Nibbling:
                    // ふつうに歩いて近づくと、足音で早く顔を上げる
                    bool heard = cat.Moving && !cat.Creeping && gap < HearWalk && Time > 0.5f;
                    if (_react < 0f && (heard || Time >= _length)) Begin(Act.Listening, ListenSeconds - ListenLess * Wary);
                    break;
                case Act.Listening:
                    if (Time < _length) break;
                    _seen = 0f;
                    Facing = -away;
                    Begin(Act.Watching, Between(0.8f, 1.3f) + Between(0f, 0.9f) * Wary);
                    break;
                case Act.Watching:
                    if (_react >= 0f) break;
                    if (cat.Moving) _seen += dt;
                    if (_seen > Grace - GraceLess * Wary)
                    {
                        Flee(away, "見つけて逃げた");
                        break;
                    }
                    if (Time < _length) break;
                    Facing = away;
                    Begin(Act.Nibbling, Between(1.3f, 2.8f) - 0.7f * Wary * Between(0.4f, 1f));
                    break;
                case Act.Held:
                    if (Time >= HoldSeconds || (Time > HoldLeast && cat.Moving && cat.Steady)) Flee(cat.Facing, null);
                    break;
                case Act.Fleeing:
                    Run(dt, terrain);
                    break;
            }
        }

        void Run(float dt, TerrainGrid terrain)
        {
            _speed = Math.Min(FleeSpeed, _speed + FleeAccel * dt);
            float step = _speed * dt;
            X += Facing * step;
            _run += step;
            Ran += step;
            if (!_diving)
            {
                float next = terrain.GroundBelow(X + Facing * 0.08f, Y + 0.12f);
                if (_run >= FleeRun || Math.Abs(next - Y) > Level) _diving = true;
                else Y += Math.Max(-0.6f * dt, Math.Min(0.6f * dt, terrain.GroundBelow(X, Y + 0.12f) - Y));
                return;
            }
            // 塀の裏へ跳び降りる
            Depth = Math.Min(Behind, Depth + 2.2f * dt);
            _fall += CatBody.Gravity * dt;
            if (Depth > 0.1f) Y -= _fall * dt;
            if (_fall < 5f) return;
            Begin(Act.Away);
            _wait = _wasHeld ? Between(1.6f, 2.6f) : Between(1.8f, 3.2f);
        }

        /// <summary>ネコの向いている先の、同じ高さが続く所に出る。なければ false（少し後でまた探す）。</summary>
        bool Come(in Prowler cat, TerrainGrid terrain, float minX, float maxX)
        {
            int side = cat.Facing;
            float reach = ComeGap + (cat.Moving ? WalkLead : 0f), spot = cat.X + side * reach;
            if (spot < minX - 0.8f || spot > maxX + 0.8f) return false;
            for (float d = 0f; d <= reach + 0.2f; d += 0.04f)
                if (Math.Abs(terrain.GroundBelow(cat.X + side * d, cat.Y + CatBody.Height) - cat.Y) > Level) return false;
            _spotX = spot;
            X = spot - side * ComeRun;
            Y = terrain.GroundBelow(X, cat.Y + 0.1f) - Below;
            Depth = Behind;
            Facing = side;
            _react = -1f;
            _bored = 0f;
            Begin(Act.Coming);
            Happened?.Invoke("ネズミが来た");
            return true;
        }
    }
}
