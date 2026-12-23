using System;

namespace Window.Core
{
    /// <summary>ネズミの種類。塀の上や庭に実在する物。House はハツカネズミ、Roof はクマネズミ、White は白いネズミ（まれ）、
    /// Wood はアカネズミ（見終わると跳ねて場所を変える）、Brown はドブネズミ（大きく、1回目は振りほどく）。</summary>
    public enum MouseKind { House, Roof, White, Wood, Brown }

    /// <summary>
    /// 塀の上に来るネズミ。ネコに背を向けて物を食べ、ときどき顔を上げ（予兆）、立ち上がってこちらを見る。見ている間に動くと逃げる。
    /// 食べている間に近づき、届く所から跳びつけば捕れる。捕っても、前足の下からすり抜けて逃げる（殺さない）。
    /// 逃げるときは、必ずその前に、こちらを見る姿が見えている（すぐ近くまで寄りすぎたときと、声を出したときを除く）。
    /// </summary>
    public sealed class Mouse
    {
        /// <summary>Cowering は、跳びつきをかわした先で、すくんでいる所（強化で、もう一度跳びつけるとき）。
        /// Frozen は、ネコの声ですくんでいる所（強化）。どちらも、動いても逃げない。</summary>
        public enum Act { Away, Coming, Nibbling, Listening, Watching, Fleeing, Held, Cowering, Frozen }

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

        // 得点。食べ始めてから捕るまでが FullSeconds 以内なら Stats.Swift 倍で、LeastSeconds で 1 倍まで下がる
        public const float FullSeconds = 3f, LeastSeconds = 10f;
        const float CowerSeconds = 2.2f, CowerRun = 0.55f;
        const int WhiteFrom = 5;                       // これだけ捕ってから、白いネズミが来る
        const float WhiteChance = 0.05f;
        float _eating;
        bool _herded, _second, _cower, _shrugged, _froze, _voiced;
        int _driven;                                    // これから塀へ追い上げられてくる数
        const float DrivenAfter = 0.35f, DrivenLeast = 1.0f;
        int _away = 1, _hops;
        float _hop;
        const float HopLength = 0.28f, HopHeight = 0.05f, LureAfter = 2.2f;
        const int HopMost = 2;
        const float TwinChance = 0.35f;
        readonly System.Collections.Generic.Queue<(MouseKind kind, bool twin)> _invited = new System.Collections.Generic.Queue<(MouseKind, bool)>();

        public Mouse(uint seed)
        {
            _random = seed == 0 ? 1u : seed;
            Kind = MouseKind.House;
        }

        /// <summary>強化で変わる値。</summary>
        public HuntStats Stats = new HuntStats();
        /// <summary>今いる（いなければ、次に来る）ネズミの種類。</summary>
        public MouseKind Kind { get; private set; }
        /// <summary>2匹いっしょか。2匹目は、同じように動き、一度に捕れる。</summary>
        public bool Twin { get; private set; }
        /// <summary>今捕れば付く、速さの倍率（1 から Stats.Swift）。食べている木の実の大きさ（Fresh）で見せる。</summary>
        public float Bonus => 1f + (Stats.Swift - 1f) * Fresh;
        public float Fresh => 1f - Math.Max(0f, Math.Min(1f, (_eating - FullSeconds - Stats.Savor) / (LeastSeconds - FullSeconds)));
        /// <summary>最後に捕ったときに、3匹目ごとの大当たりが入った。</summary>
        public bool LastThird { get; private set; }
        /// <summary>最後に捕ったネズミの得点。</summary>
        public int LastPoints { get; private set; }

        public static int Worth(MouseKind kind) => kind == MouseKind.White ? 500 : kind == MouseKind.Brown ? 100 : kind == MouseKind.Wood ? 60 : kind == MouseKind.Roof ? 30 : 10;
        /// <summary>種類ごとの、顔を上げてから見るまでの長さ、見られて動いても許す時間、見ている長さの違い（秒）。</summary>
        float KindWarn => Kind == MouseKind.House ? 0.12f : Kind == MouseKind.White ? -0.08f : Kind == MouseKind.Wood ? -0.05f : 0f;
        float KindGrace => Kind == MouseKind.House ? 0.05f : Kind == MouseKind.White ? -0.05f : 0f;
        float KindWatch => Kind == MouseKind.House ? 0.8f : Kind == MouseKind.White ? 1.2f : Kind == MouseKind.Wood ? 0.7f : 1f;

        /// <summary>次に来る種類を決める。初めの2匹は、捕りやすいハツカネズミ。</summary>
        void Choose()
        {
            if (_invited.Count > 0)
            {
                (Kind, Twin) = _invited.Dequeue();
                return;
            }
            // 上から順に、まれな種類の分を取っていき、残りをハツカネズミとクマネズミで分ける
            float r = Between(0f, 1f), house = Math.Max(0.4f, 0.8f - 0.02f * Caught);
            float white = Caught >= WhiteFrom ? WhiteChance + (Stats.Whites ? 0.10f : 0f) : 0f;
            float brown = Stats.Brown ? 0.10f + 0.02f * Stats.Rare : 0f, wood = Stats.Wood ? 0.16f + 0.03f * Stats.Rare : 0f;
            float rest = 1f - white - brown - wood;
            Kind = Caught < 2 ? MouseKind.House : r > 1f - white ? MouseKind.White : r > 1f - white - brown ? MouseKind.Brown : r > rest ? MouseKind.Wood
                : r < house * rest ? MouseKind.House : MouseKind.Roof;
            Twin = Stats.Twins && Kind != MouseKind.White && Kind != MouseKind.Brown && Between(0f, 1f) < TwinChance;
        }

        /// <summary>次に来る種類を決めておく（取ったばかりの強化を、すぐ味見できるように）。Carry か、次に種類を決める時から効く。</summary>
        public void Invite(MouseKind kind, bool twin = false) => _invited.Enqueue((kind, twin));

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
        public bool Settled => Now == Act.Nibbling || Now == Act.Listening || Now == Act.Watching || Now == Act.Cowering || Now == Act.Frozen;
        /// <summary>ネコから見て、どちら側にいるか（右 1、左 -1）。</summary>
        public int Away => _away;
        /// <summary>塀の上で、跳ねて場所を移っている。</summary>
        public bool Hopping => Now == Act.Coming && _hop > 0f;
        /// <summary>鳴けば、まだすくむ（1匹につき1回）。</summary>
        public bool CanFreeze => !_froze && _react < 0f;
        /// <summary>ネコが、このネズミへ跳んでいる最中か。</summary>
        public bool Hunted => _react >= 0f;
        /// <summary>用心深さ（0〜1）。</summary>
        public float Wary => Math.Min(1f, Streak / 8f);

        /// <summary>場面を頭から始めるときに、数を引き継ぐ。</summary>
        public void Carry(int caught, int streak, int escaped)
        {
            (Caught, Streak, Escaped) = (caught, streak, escaped);
            Choose();
        }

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
            bool late = Now == Act.Nibbling || Now == Act.Cowering || Now == Act.Frozen || Stats.Snap;     // 気づいても間に合わない
            _react = late ? (aimed ? ReactEating : ReactMissed) : Now == Act.Watching ? ReactWatching : ReactListening;
        }

        /// <summary>ネコの前足が pawX に着いた。押さえたら true。</summary>
        public bool Grab(float pawX)
        {
            if (!Settled || Math.Abs(X - pawX) > Stats.Grab) return false;
            if (Kind == MouseKind.Brown && !Stats.Strong && !_shrugged)
            {
                // 大きいので、1回目は振りほどいて少し先へ逃げ、向き直る。そこへもう一度跳びつけば捕れる
                _shrugged = true;
                Flee(_away, null);
                _cower = true;
                Happened?.Invoke("ネズミが振りほどいた");
                return false;
            }
            LastPoints = 0;
            LastThird = false;
            for (int i = 0; i < (Twin ? 2 : 1); i++)
            {
                Caught++;
                Streak++;
                LastPoints += (int)Math.Round(Worth(Kind) * Stats.Points * Bonus * Stats.ChainBonus(Streak));
                LastThird |= Stats.IsThird(Streak);
            }
            _react = -1f;
            Begin(Act.Held, HoldSeconds);
            Happened?.Invoke("ネズミを捕った");
            return true;
        }

        /// <summary>
        /// ネコの声がした。聞こえている間、毎回呼ぶ。begins は、その声の最初の1回。
        /// ふだんは逃げる。強化があれば、1匹につき1回だけすくみ（声が終わってから Stats.Freeze 秒）、2回目からは顔を上げるだけ。
        /// いない間なら、強化があれば早く出てくる。
        /// </summary>
        public void Hear(float catX, bool begins)
        {
            if (Now == Act.Away)
            {
                if (Stats.Lure > 0f) _wait = Math.Min(_wait, Time + Math.Max(0.3f, LureAfter - Stats.Lure));
                return;
            }
            if (!Settled && Now != Act.Coming) return;
            if (Stats.Freeze <= 0f)
            {
                Flee(X >= catX ? 1 : -1, "声で逃げた");
                return;
            }
            if (!Settled || _react >= 0f) return;
            if (begins)
            {
                _voiced = !_froze;
                _froze = true;
                if (_voiced)
                {
                    Begin(Act.Frozen, Stats.Freeze);
                    Happened?.Invoke("ネズミがすくんだ");
                }
                else if (Now == Act.Nibbling) Begin(Act.Listening, ListenSeconds + KindWarn + Stats.Warn);
            }
            else if (_voiced && Now == Act.Frozen) Time = 0f;
        }

        /// <summary>別のネコが塀の裏へ降りて、ネズミを追い上げた。続けて Stats.Herd 匹が、塀へ逃げてきて、すくむ。</summary>
        public void Drive()
        {
            _driven = Stats.Herd;
            if (_driven > 0 && Now == Act.Away) _wait = Math.Min(_wait, Time + DrivenAfter);
        }

        void Flee(int side, string why)
        {
            _wasHeld = Now == Act.Held;
            if (!_wasHeld && why != null)
            {
                Streak = 0;
                Escaped++;
            }
            _cower = false;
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
            int away = _away = X >= cat.X ? 1 : -1;
            if (Settled)
            {
                if (_react >= 0f)
                {
                    _react -= dt;
                    // 食べている最中に跳びつかれたら、気づいて顔を上げるが、間に合わない
                    if (Now == Act.Nibbling && _react < ReactEating - 0.6f) Begin(Act.Listening, 9f);
                    if (_react < 0f && Stats.Second && !_second)
                    {
                        // かわしても、少し先ですくむ。もう一度だけ跳びつける
                        _second = true;
                        Flee(away, null);
                        _cower = true;
                        return;
                    }
                    if (_react < 0f)
                    {
                        Flee(away, "跳びつきをかわした");
                        return;
                    }
                }
                else
                {
                    _bored = cat.Resting ? _bored + dt : 0f;
                    if (Now != Act.Cowering && Now != Act.Frozen && cat.Moving && gap < Stats.TooClose) { Flee(away, "近すぎて逃げた"); return; }
                    if (cat.Crowded || gap > LostGap || _bored > Bored) { Flee(away, null); return; }
                }
            }
            if (Settled) _eating += dt;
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
                    if (_hop > 0f) Y += HopHeight * (float)Math.Sin(Math.PI * Math.Min(1f, left / _hop));
                    if (left >= 0.004f) break;
                    if (_herded) Begin(Act.Frozen, Stats.Cower);
                    else Begin(Act.Nibbling, Between(1.9f, 2.6f) - 0.6f * Wary);
                    _herded = false;
                    break;
                case Act.Nibbling:
                    // ふつうに歩いて近づくと、足音で早く顔を上げる
                    bool heard = cat.Moving && !cat.Creeping && gap < Stats.Hear && Time > 0.5f;
                    if (_react < 0f && (heard || Time >= _length)) Begin(Act.Listening, ListenSeconds + KindWarn + Stats.Warn - ListenLess * Wary);
                    break;
                case Act.Listening:
                    if (Time < _length) break;
                    _seen = 0f;
                    Facing = -away;
                    Begin(Act.Watching, (Between(0.8f, 1.3f) + Between(0f, 0.9f) * Wary) * KindWatch);
                    break;
                case Act.Watching:
                    if (_react >= 0f) break;
                    if (cat.Moving) _seen += dt;
                    if (_seen > Grace + KindGrace + Stats.Grace - GraceLess * Wary)
                    {
                        Flee(away, "見つけて逃げた");
                        break;
                    }
                    if (Time < _length) break;
                    Facing = away;
                    if (Kind == MouseKind.Wood && _hops < HopMost && Flat(terrain, X, away, HopLength + 0.1f) && X + away * HopLength > minX - 0.8f && X + away * HopLength < maxX + 0.8f)
                    {
                        // 跳ねて、少し先へ移る
                        _hops++;
                        _spotX = X + away * HopLength;
                        _hop = HopLength;
                        Begin(Act.Coming);
                        Time = ClimbSeconds;
                        break;
                    }
                    Begin(Act.Nibbling, Between(1.3f, 2.8f) - 0.7f * Wary * Between(0.4f, 1f));
                    break;
                case Act.Cowering:
                    if (_react < 0f && Time > CowerSeconds) Flee(away, "跳びつきをかわした");
                    break;
                case Act.Frozen:
                    if (_react >= 0f || Time < _length) break;
                    Facing = away;
                    Begin(Act.Nibbling, Between(1.3f, 2.2f));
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
                if (_cower && _run >= CowerRun)
                {
                    _cower = false;
                    Begin(Act.Cowering);
                    return;
                }
                if ((!_cower && _run >= FleeRun) || Math.Abs(next - Y) > Level) _diving = true;
                else Y += Math.Max(-0.6f * dt, Math.Min(0.6f * dt, terrain.GroundBelow(X, Y + 0.12f) - Y));
                return;
            }
            // 塀の裏へ跳び降りる
            Depth = Math.Min(Behind, Depth + 2.2f * dt);
            _fall += CatBody.Gravity * dt;
            if (Depth > 0.1f) Y -= _fall * dt;
            if (_fall < 5f) return;
            Begin(Act.Away);
            _wait = (_wasHeld ? Between(1.6f, 2.6f) : Between(1.8f, 3.2f)) - Stats.Sooner;
            if (_driven > 0) _wait = Math.Min(_wait, DrivenAfter);
            Choose();
        }

        /// <summary>x から side の向きに length だけ、同じ高さの面が続くか。</summary>
        static bool Flat(TerrainGrid terrain, float x, int side, float length, float y)
        {
            for (float d = 0f; d <= length; d += 0.04f)
                if (Math.Abs(terrain.GroundBelow(x + side * d, y + CatBody.Height) - y) > Level) return false;
            return true;
        }

        bool Flat(TerrainGrid terrain, float x, int side, float length) => Flat(terrain, x, side, length, Y);

        /// <summary>ネコの向いている先の、同じ高さが続く所に出る。なければ false（少し後でまた探す）。</summary>
        bool Come(in Prowler cat, TerrainGrid terrain, float minX, float maxX)
        {
            int side = cat.Facing;
            float from = cat.X, level = cat.Y;
            float reach = ComeGap + (cat.Moving ? WalkLead : 0f), spot = cat.X + side * reach;
            bool Fits(float at) => spot >= minX - 0.8f && spot <= maxX + 0.8f && Flat(terrain, from, side, at + (Twin ? 0.35f : 0.2f), level);
            // 追い上げられてきたネズミは、別のネコが降りてすぐに出したいので、近くても出る
            while (_driven > 0 && reach > DrivenLeast && !Fits(reach)) spot = cat.X + side * (reach -= 0.1f);
            if (!Fits(reach)) return false;
            _herded = _driven > 0;
            if (_herded) _driven--;
            _spotX = spot;
            X = spot - side * ComeRun;
            Y = terrain.GroundBelow(X, cat.Y + 0.1f) - Below;
            Depth = Behind;
            Facing = side;
            _react = -1f;
            _bored = _eating = 0f;
            _away = side;
            _second = _cower = _shrugged = _froze = _voiced = false;
            _hops = 0;
            _hop = 0f;
            Begin(Act.Coming);
            Happened?.Invoke(_herded ? "ネズミが追い上げられてきた" : "ネズミが来た");
            return true;
        }
    }
}
