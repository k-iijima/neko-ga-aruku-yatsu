using System;

namespace Window.Core
{
    public enum CatClip { Walk, Run, Air, Fall, Land, Squeeze, JumpUp, JumpDown, Turn, Idle, JumpOver, Hiss, Meow, Scramble, Slip, SitDown, Sit, Wash, Rise, LieDown, Lie, LieRise }

    /// <summary>体の状態から、どの動きの何秒目を見せるかを決める。</summary>
    public sealed class CatMotion
    {
        public const float RunAbove = 1.0f;          // これより速ければ走りに変える（m/s）
        public const float WalkBelow = 0.75f;        // これより遅ければ歩きに戻す。境目に幅を持たせ、細かく入れ替わらないようにする
        public const float GaitHold = 0.4f;          // 歩きと走りを入れ替えたら、この秒数は入れ替えない
        public const float HardLanding = 0.5f;       // これより高くから落ちたら、着地の動きを見せる（m）
        public const float LandSeconds = 0.7f;
        public const float FallAfter = 0.12f;        // 跳ばずに足場を失ってから、落下の動きに変えるまで（秒）
        public const float IdleAfter = 0.15f;        // 止まってから、止まっている間の動き（しっぽ、耳、呼吸）に変えるまで（秒）
        public const float HissSeconds = 1.8f;       // 威嚇（背を丸めてシャーと言う）にかかる秒数
        public const float MeowSeconds = 2.0f;       // 鳴く（顔を上げて口を開ける）にかかる秒数。声の長さ（約0.65秒）に口が開いている間を合わせた
        public const float TurnSeconds = 0.7f;       // 振り向くのにかかる秒数。実物のネコが、その場で向きを変える速さ
        public const float SitAfter = 5f;            // 止まってから、座り始めるまで（秒）
        public const float WashFirst = 6f;           // 座ってから、最初に顔を洗うまで（秒）
        public const float WashEvery = 12f;          // 顔を洗い終わってから、次に洗うまでの短いほう（秒）。これに 0〜8秒を足す
        public const float LieAfter = 12f;           // 座っている時間（顔を洗う間は数えない）がこれを超えたら、寝そべる（秒）
        public const float SitUpPace = 1.5f;         // 寝そべりかけで押されたとき、座った姿へ戻す速さ（寝そべる速さの何倍か）

        /// <summary>
        /// 止まっている間の仕草にかかる秒数（座る、立つ、顔を洗う）と、座っている絵の片道の長さ。絵から決まるので、絵を読んだ側が
        /// 入れる。SitDownSeconds が 0 なら、座らない（絵がないとき、テスト）。
        /// </summary>
        public float SitDownSeconds, RiseSeconds, WashSeconds, SitLoopSeconds;

        /// <summary>
        /// 寝そべる、寝そべった姿から立つのにかかる秒数と、寝そべっている絵の片道の長さ。LieDownSeconds が 0 なら、寝そべらない。
        /// </summary>
        public float LieDownSeconds, LieRiseSeconds, LieLoopSeconds;

        /// <summary>
        /// 歩きと走りの絵を、等倍で回したときに体が進む速さ（m/s）。絵の中で、着いている足が後ろへ動く速さから決まる。
        /// 歩きと走りは、時間でなく進んだ距離で絵を進める。こうすると、着いた足が地面の上で止まって見える。
        /// </summary>
        public float WalkNaturalSpeed = 0.22f;
        public float RunNaturalSpeed = 0.59f;
        /// <summary>歩きの絵の1周の長さ（絵の秒数）。</summary>
        public float WalkLoopSeconds = 1f;
        /// <summary>
        /// ほかの動きから歩きに戻るとき、歩きの1周のどこから始めるか（0〜1。動きごと）。その動きの最後の姿勢に、
        /// いちばん近い歩きの姿勢から続ける。決まった所から始めると、脚の位置が合わずに絵が跳ぶ。
        /// </summary>
        public readonly float[] WalkEntry = new float[22];
        /// <summary>歩きの1周の中の、今の位置（0〜1）。</summary>
        public float WalkPhase => WalkLoopSeconds > 0f ? Time / WalkLoopSeconds % 1f : 0f;
        /// <summary>向いている向き。右が 1、左が -1。止まっている間は、最後に動いた向きのまま。</summary>
        public int Facing { get; private set; } = 1;

        public CatClip Clip { get; private set; } = CatClip.Walk;
        /// <summary>
        /// くり返す動きでは絵の通しの秒数（歩きと走りは、進んだ距離を上の速さで割った値）、1回きりの動きでは 0〜1 の進み具合。
        /// </summary>
        public float Time { get; private set; }
        /// <summary>着地の動きの間は足が止まる。速さに掛ける倍率。</summary>
        public float SpeedScale => _land > 0f ? 0.15f : 1f;

        /// <summary>振り向いている最中か。その間は体を進めない。</summary>
        public bool Turning => _turn > 0f;

        /// <summary>
        /// その場で振り向き始める。歩きの絵のとき（止まっていても）だけ始められる。終わると、向きが反対になる。
        /// 絵を左右に入れ替えるだけだと、体が一瞬で裏返って見える。
        /// </summary>
        public bool BeginTurn()
        {
            if ((Clip != CatClip.Walk && Clip != CatClip.Idle) || Turning || Calling) return false;
            _turn = TurnSeconds;
            return true;
        }

        /// <summary>声を出している最中か（鳴く、威嚇する）。その間は体を進めない。</summary>
        public bool Calling => _hiss > 0f;
        /// <summary>今、または最後に出した声の動き（Meow か Hiss）。</summary>
        public CatClip Call { get; private set; } = CatClip.Meow;
        public bool Hissing => Calling && Call == CatClip.Hiss;

        /// <summary>その場で威嚇を始める。歩きの絵のとき（止まっていても）だけ始められる。</summary>
        public bool BeginHiss() => BeginCall(CatClip.Hiss, HissSeconds);

        /// <summary>その場で鳴き始める。</summary>
        public bool BeginMeow() => BeginCall(CatClip.Meow, MeowSeconds);

        bool BeginCall(CatClip call, float seconds)
        {
            if ((Clip != CatClip.Walk && Clip != CatClip.Idle) || Turning || Calling) return false;
            Call = call;
            _hiss = _callSeconds = seconds;
            return true;
        }

        /// <summary>座っている（座りかけ、顔を洗っている最中、立ちかけを含む）。その間は体を進めない。</summary>
        public bool Seated => _seat != Seat.None;

        /// <summary>
        /// 座っているネコを立たせる。立ち終わると、歩きの絵に戻る。座りかけの途中なら、そこまで下ろした腰を上げるだけなので、
        /// 立つ動きを途中から始める。寝そべっていれば、その姿から立つ。寝そべりかけの途中なら、座った姿へ戻ってから立つ
        /// （寝そべる絵を逆にたどるので、絵が跳ばない）。
        /// </summary>
        public bool BeginRise()
        {
            if (_seat == Seat.None || _seat == Seat.Rising || _seat == Seat.LieRising || _seat == Seat.SittingUp) return false;
            if (_seat == Seat.Lying)
            {
                _seat = Seat.LieRising;
                _seatTime = 0f;
                return true;
            }
            if (_seat == Seat.LyingDown)
            {
                _seat = Seat.SittingUp;
                return true;
            }
            float down = _seat == Seat.Down && SitDownSeconds > 0f ? Math.Min(1f, _seatTime / SitDownSeconds) : 1f;
            _seat = Seat.Rising;
            _seatTime = RiseSeconds * (1f - down);
            return true;
        }

        enum Seat { None, Down, Seated, Washing, Rising, LyingDown, Lying, SittingUp, LieRising }
        Seat _seat;
        float _seatTime, _washIn, _sat;
        uint _fidget = 2463534242u;      // 顔を洗う間合いを決める、見た目用の乱数。遊びの乱数とは別
        float _land, _gaitHold, _turn, _still, _hiss, _callSeconds = 1f;
        bool _jumped;
        float _lastX = float.NaN;

        public void Advance(CatBody body, float dt)
        {
            float moved = float.IsNaN(_lastX) ? 0f : Math.Abs(body.X - _lastX);
            _lastX = body.X;
            // 決まった動きの最中は、向きを変えない。構えている間、体の位置が数mm 前後に揺れるのを「反対へ動いた」と
            // 読むと、絵が1コマだけ左右に裏返る
            if (!Turning && body.Maneuver == CatManeuver.None)
            {
                if (body.Vx > 0.05f) Facing = 1;
                else if (body.Vx < -0.05f) Facing = -1;
            }
            if (body.JustJumped) _jumped = true;
            if (body.JustLanded)
            {
                _jumped = false;
                if (body.LastDrop > HardLanding) _land = LandSeconds;
            }
            if (!body.Grounded || body.Maneuver != CatManeuver.None) _seat = Seat.None;
            CatClip next;
            if (Turning && body.Grounded && body.Maneuver == CatManeuver.None)
            {
                next = CatClip.Turn;
                _turn -= dt;
                if (_turn <= 0f)
                {
                    _turn = 0f;
                    Facing = -Facing;
                    next = CatClip.Walk;
                }
            }
            else if (Calling && body.Grounded && body.Maneuver == CatManeuver.None)
            {
                next = Call;
                _hiss -= dt;
                if (_hiss <= 0f)
                {
                    _hiss = 0f;
                    next = CatClip.Walk;
                }
            }
            else if (body.Maneuver != CatManeuver.None)
            {
                _turn = 0f;
                _hiss = 0f;
                next = body.Maneuver == CatManeuver.JumpUp ? CatClip.JumpUp
                    : body.Maneuver == CatManeuver.JumpOver ? CatClip.JumpOver
                    : body.Maneuver == CatManeuver.Scramble ? CatClip.Scramble
                    : body.Maneuver == CatManeuver.Slip ? CatClip.Slip : CatClip.JumpDown;
            }
            else if (_land > 0f && body.Grounded)
            {
                next = CatClip.Land;
                _land -= dt;
            }
            else if (!body.Grounded)
            {
                // 跳んだ直後は跳ぶ動き。踏み切りと同じ高さへ戻る頃を過ぎても空中なら、落下の動きに変える
                float jumpAir = 2f * body.LastJumpSpeed / CatBody.Gravity;
                next = _jumped && body.AirTime < jumpAir + 0.25f ? CatClip.Air
                    : !_jumped && body.AirTime < FallAfter ? Clip
                    : CatClip.Fall;
            }
            else if (body.Squeezing) next = CatClip.Squeeze;
            else if (_seat != Seat.None)
            {
                // 座る → 座っている（ときどき顔を洗う）→ 立つ。顔を洗うのは、座っている絵が最初の姿勢に戻った時に始める
                // （顔を洗う絵は、その姿勢から始まる）
                // しばらく座っていると、寝そべる（寝そべる絵も、座っている絵の最初の姿勢から始まる）。寝そべったら、押されるまで
                // そのまま（しっぽを揺らす）
                _seatTime += _seat == Seat.SittingUp ? -dt * SitUpPace : dt;
                next = _seat == Seat.Down ? CatClip.SitDown : _seat == Seat.Washing ? CatClip.Wash : _seat == Seat.Rising ? CatClip.Rise
                    : _seat == Seat.LyingDown || _seat == Seat.SittingUp ? CatClip.LieDown : _seat == Seat.Lying ? CatClip.Lie
                    : _seat == Seat.LieRising ? CatClip.LieRise : CatClip.Sit;
                if (_seat == Seat.Down && _seatTime >= SitDownSeconds)
                {
                    _seat = Seat.Seated;
                    _washIn = WashFirst;
                    _sat = 0f;
                    next = CatClip.Sit;
                }
                else if (_seat == Seat.Seated)
                {
                    _washIn -= dt;
                    _sat += dt;
                    float loop = 2f * SitLoopSeconds;
                    bool atStart = Clip != CatClip.Sit || loop <= 0f || Time % loop < dt * 1.5f;
                    if (_sat >= LieAfter && LieDownSeconds > 0f && atStart)
                    {
                        _seat = Seat.LyingDown;
                        _seatTime = 0f;
                        next = CatClip.LieDown;
                    }
                    else if (_washIn <= 0f && WashSeconds > 0f && atStart)
                    {
                        _seat = Seat.Washing;
                        _seatTime = 0f;
                        next = CatClip.Wash;
                    }
                }
                else if (_seat == Seat.Washing && _seatTime >= WashSeconds)
                {
                    _seat = Seat.Seated;
                    _fidget ^= _fidget << 13;
                    _fidget ^= _fidget >> 17;
                    _fidget ^= _fidget << 5;
                    _washIn = WashEvery + (_fidget >> 8) / 16777216f * 8f;
                    next = CatClip.Sit;
                }
                else if ((_seat == Seat.Rising && _seatTime >= RiseSeconds) || (_seat == Seat.LieRising && _seatTime >= LieRiseSeconds))
                {
                    _seat = Seat.None;
                    next = CatClip.Walk;
                }
                else if (_seat == Seat.LyingDown && _seatTime >= LieDownSeconds)
                {
                    _seat = Seat.Lying;
                    next = CatClip.Lie;
                }
                else if (_seat == Seat.SittingUp && _seatTime <= 0f)
                {
                    _seat = Seat.Rising;
                    _seatTime = 0f;
                    next = CatClip.Rise;
                }
            }
            else
            {
                float speed = Math.Abs(body.Vx);
                bool run = Clip == CatClip.Run;
                if (Clip != CatClip.Run && Clip != CatClip.Walk && Clip != CatClip.Idle)
                {
                    // 跳んだ直後は勢いで速いだけなので、歩きから始める
                    run = false;
                    _gaitHold = GaitHold;
                }
                else if (_gaitHold <= 0f) run = Clip == CatClip.Run ? speed > WalkBelow : speed > RunAbove;
                next = run ? CatClip.Run : CatClip.Walk;
                // 歩きの絵のまま止まっていたら、止まっている間の動きに変える
                _still = speed < 0.02f ? _still + dt : 0f;
                if (!run && _still > IdleAfter) next = CatClip.Idle;
                // 止まったまましばらくすると、座る
                if (next == CatClip.Idle && SitDownSeconds > 0f && _still > IdleAfter + SitAfter)
                {
                    _seat = Seat.Down;
                    _seatTime = 0f;
                    next = CatClip.SitDown;
                }
            }
            if (next != CatClip.Idle && next != CatClip.Walk) _still = 0f;
            _gaitHold -= dt;

            if (next != Clip)
            {
                if ((next == CatClip.Run || next == CatClip.Walk) && (Clip == CatClip.Run || Clip == CatClip.Walk)) _gaitHold = GaitHold;
                // 寝そべっている絵は、寝そべる動きの終わりの姿勢（絵の最後のコマ）から、逆向きに始める
                Time = next == CatClip.Walk ? WalkEntry[(int)Clip] * WalkLoopSeconds : next == CatClip.Lie ? LieLoopSeconds : 0f;
                Clip = next;
            }
            switch (Clip)
            {
                case CatClip.Air:
                    Time = Math.Min(1f, body.AirTime / Math.Max(0.05f, 2f * body.LastJumpSpeed / CatBody.Gravity));
                    break;
                case CatClip.Land:
                    Time = 1f - Math.Max(0f, _land) / LandSeconds;
                    break;
                case CatClip.Turn:
                    Time = 1f - _turn / TurnSeconds;
                    break;
                case CatClip.Hiss:
                case CatClip.Meow:
                    Time = 1f - _hiss / _callSeconds;
                    break;
                case CatClip.JumpUp:
                case CatClip.JumpDown:
                case CatClip.JumpOver:
                case CatClip.Scramble:
                case CatClip.Slip:
                    Time = Math.Min(1f, body.ManeuverProgress);
                    break;
                case CatClip.SitDown:
                    Time = Math.Min(1f, _seatTime / Math.Max(0.01f, SitDownSeconds));
                    break;
                case CatClip.Wash:
                    Time = Math.Min(1f, _seatTime / Math.Max(0.01f, WashSeconds));
                    break;
                case CatClip.Rise:
                    Time = Math.Min(1f, _seatTime / Math.Max(0.01f, RiseSeconds));
                    break;
                case CatClip.LieDown:
                    Time = Math.Max(0f, Math.Min(1f, _seatTime / Math.Max(0.01f, LieDownSeconds)));
                    break;
                case CatClip.LieRise:
                    Time = Math.Min(1f, _seatTime / Math.Max(0.01f, LieRiseSeconds));
                    break;
                case CatClip.Walk:
                    Time += moved / WalkNaturalSpeed;
                    break;
                case CatClip.Run:
                    Time += moved / RunNaturalSpeed;
                    break;
                default:
                    Time += dt;
                    break;
            }
        }
    }

    /// <summary>
    /// 入力の代わりに動きを決める、確認用の操縦。実物のネコのように、高い面の前では止まって跳び乗り、
    /// 足場の端では止まって降り、狭い切れ目は跳び越す。
    /// </summary>
    public static class CatPilot
    {
        public const float MaxClimb = 1.7f;          // 登れる高さの限度（m）
        public const float CleanClimb = 1.2f;        // ここまでは、きれいに跳び乗る。これより高いと、前足を掛けてよじ登る
        public const float SlipClimb = 2.0f;         // 登れないが、ここまでは跳びついてみる（届かずに落ちる）。これより高い面には跳ばない
        public const float CloseUp = 0.08f;          // 高い面に跳びつく前に、前足の先と面の間をここまで詰める（m）
        public const float TopClear = 0.17f;         // 登った面の端から、体の真ん中まで空ける距離（m）。これより端に寄ると、歩きの後ろ足が端の外に出る
        public const float LandIn = CatBody.Width * 0.5f + 0.08f;   // よじ登ったとき、面の角からどれだけ入った所に立つか（m）
        public const float MaxLeap = 1.1f;           // 跳び越せる切れ目の幅（m）
        public const float MaxDrop = 1.3f;           // 自分から降りる高さの限度（m）。塀の上から道路までは降りない
        public const float Toe = 0.14f;              // 体の真ん中から、前足の先まで（m）
        const float Scan = 0.02f;
        const float Crack = 0.06f;                   // これより細い割れ目は、またいで歩く（m）

        /// <summary>
        /// その向きへもう一歩進むと、前足が足場の端を踏み外すか。足が落ちないほど細い割れ目は数えない。
        /// 降りる・跳び越すを始めないまま歩くとき（止まる前や振り向く前に足をそろえるとき、降りられない高さの端）に、
        /// ここで止まれば、ネコが自分から落ちることはない。
        /// </summary>
        public static bool EdgeAhead(TerrainGrid terrain, CatBody body, int side)
        {
            if (!body.Grounded || side == 0) return false;
            float at = body.X + side * Toe;
            bool Low(float x) => body.Y - terrain.GroundBelow(x, body.Y + 0.05f) > CatBody.StepUp * 1.5f;
            return Low(at) && Low(at + side * Crack);
        }

        public const float CatchPull = 0.10f;        // 上から掛かったとき、体の前の端が角をこれだけ越えていれば、よじ登れる（m）
        public const float CatchShort = 0.15f;       // 面の横にぶつかったとき、足元が上端にこれだけ足りなくても、よじ登れる（m）

        /// <summary>
        /// 空中で前足が角に掛かったとき（CatBody.Hanging）に、どうなるかを決める。動きを始めたら true。
        /// 十分に届いていれば、後ろ足で面を蹴ってよじ登る。届き方が足りなければ、ぶら下がってから、ずり落ちる。
        /// 動きを渡されていないとき、登った先や落ちた先に立つ場所がないときは、そのまま離して落とす。
        /// </summary>
        public static bool Catch(TerrainGrid terrain, CatBody body, CatPath scramble, CatPath slip)
        {
            if (!body.Hanging) return false;
            int side = body.HangSide;
            float face = body.HangEdgeX, top = body.HangEdgeY, half = CatBody.Width * 0.5f;
            bool Fits(float x, float y) => !terrain.SolidBox(x - half, y + 0.01f, x + half, y + CatBody.Height);
            // 体を置く高さ。体の幅の中の、いちばん高い面（上端は列ごとに数cm 上下する。真ん中の列だけで見ると、体が隣の列に埋まる）
            float Rest(float x, float y)
            {
                float h = terrain.GroundBelow(x + half - 0.01f, y);
                for (float at = x - half + 0.01f; at < x + half - 0.01f; at += terrain.Cell) h = Math.Max(h, terrain.GroundBelow(at, y));
                return h;
            }
            bool enough = body.HangFromAbove ? body.HangOver >= CatchPull : body.HangShort <= CatchShort;
            if (enough && scramble != null)
            {
                float land = face + side * Math.Max(scramble.LandIn > 0f ? scramble.LandIn : LandIn, TopClear);
                float from = face - side * Math.Max(scramble.Standoff, half + 0.02f);
                // 登った先の高さは、角の高さと数cm 違うことがある（上端のでこぼこ）。立てるかどうかは、その場の高さで見る
                float onTop = Rest(land, top + CatBody.StepUp);
                if (Math.Abs(onTop - top) <= CatBody.StepUp && Fits(land, onTop)
                    && body.BeginHanging(CatManeuver.Scramble, scramble, from, terrain.GroundBelow(from, top - 0.05f), land, onTop)) return true;
            }
            if (slip != null)
            {
                // 落ちた先は、体の幅のどこかが載る、いちばん高い面（面の足元が盛り上がっていても、体が埋まらない）
                float from = face - side * Math.Max(slip.Standoff, half + 0.02f);
                float floor = Rest(from, top - 0.05f);
                if (top - floor >= CatBody.MinHang && Fits(from, floor) && body.BeginHanging(CatManeuver.Slip, slip, from, floor, from, floor)) return true;
            }
            body.Release();
            return false;
        }

        public const float JumpSpeed = 3.0f;         // 人が跳ばせるときの、上向きの速さ（m/s）。高さ約46cm
        public const float StepDown = 0.45f;         // ここまでの段は、前足を下ろして降りる。これより高い段は、跳んで降りる（m）
        public const float DropLength = 0.7f;        // 低い面へ跳んで降りる距離（m）
        public const float DropClear = 0.15f;        // 降りた先で、体の後ろの端と段の間に空ける距離（m）。後ろ足としっぽが段に重ならない
        public const float BoundLength = 0.9f;       // 平らな所で跳ぶ距離（m）
        public const float JumpPush = 0.8f;          // 跳ぶときに、歩く速さに足す前向きの速さ（m/s）

        /// <summary>
        /// 人の入力で跳ぶ。跳べたら true。押している向き（押していなければ、向いている向き）へ跳ぶ。
        /// - 振り向いている最中と、声を出している最中は跳べない。
        /// - 向いている向きと逆を押しているときは跳ばない（先に振り向く）。体が一瞬で裏返るのを防ぐ。
        /// - 降りる・跳び乗るの歩み寄りの途中（足がまだ着いている間）なら、それをやめて跳ぶ。
        ///   段の手前から跳べば、そのまま下の面まで跳び降りる。
        /// </summary>
        /// <param name="terrain">地形。bound と一緒に渡すと、平らな所では、しゃがんで踏み切り、前足から着地する動きで跳ぶ。</param>
        /// <param name="bound">同じ高さの足場へ跳ぶ動き（跳び越すのと同じ物）。</param>
        public static bool Jump(CatBody body, CatMotion motion, int move, float walkSpeed, TerrainGrid terrain = null, CatPath bound = null)
        {
            if (motion.Turning || motion.Calling || motion.Seated) return false;
            if (move != 0 && move != motion.Facing) return false;
            if (body.Maneuver == CatManeuver.JumpOver) return false;      // もう跳んでいる
            float forward = Math.Max(Math.Abs(body.Vx), walkSpeed);
            if (body.Maneuver != CatManeuver.None)
            {
                if (!body.Cancel()) return false;
                forward = walkSpeed;      // 歩み寄りは速回しなので、その速さは引き継がない
            }
            if (!body.Grounded) return false;
            int side = motion.Facing;
            if (terrain != null && bound != null)
            {
                // 着く所が同じ高さで、途中にぶつかる物がなければ、決まった動きで跳ぶ（しゃがむ、踏み切る、前足から着く）。
                // 放物線で跳ぶと、絵が1コマで空中の姿勢に替わり、着地も伸びた姿勢のまま歩きに戻る
                float half = CatBody.Width * 0.5f;
                float toX = body.X + side * BoundLength;
                float land = terrain.GroundBelow(toX, body.Y + CatBody.StepUp + 0.02f);
                // 着く所は、前の端だけでなく、後ろ足の下にも足場がいる（切れ目の向こうに、前半分だけ掛かる所へは、この動きで跳ばない）
                bool level = Math.Abs(land - body.Y) <= CatBody.StepUp
                    && Math.Abs(terrain.GroundBelow(toX + side * (half - 0.02f), body.Y + CatBody.StepUp + 0.02f) - body.Y) <= CatBody.StepUp
                    && Math.Abs(terrain.GroundBelow(toX - side * CatBody.HindAt, body.Y + CatBody.StepUp + 0.02f) - body.Y) <= CatBody.StepUp;
                float near = body.X + side * half, far = toX + side * half;
                bool clear = !terrain.SolidBox(Math.Min(near, far), body.Y + CatBody.StepUp + 0.02f, Math.Max(near, far), body.Y + CatBody.Height + 0.1f);
                if (level && clear && body.Begin(CatManeuver.JumpOver, bound, toX, land)) return true;
            }
            // 段から跳び降りる、切れ目へ跳ぶ、物に向かって跳ぶときは、放物線で跳ぶ
            return body.Leap(side * (forward + JumpPush), JumpSpeed);
        }

        /// <summary>動きを始めたら true。体に直接指示する。右へ進む。</summary>
        public static bool Act(TerrainGrid terrain, CatBody body, CatPath up, CatPath down) => Act(terrain, body, up, down, true, true, 1);

        /// <param name="upReady">歩きの姿勢が、跳び乗る動きの最初の姿勢に合っている。</param>
        /// <param name="downReady">歩きの姿勢が、降りる動きの最初の姿勢に合っている。</param>
        /// <param name="side">進む向き。右が 1、左が -1。</param>
        /// <remarks>
        /// 姿勢が合っていない間は、まだ歩ける余地があれば、始めずに歩き続ける（合う瞬間を待つ）。
        /// 着地点は、元の動きで体が進む距離だけ先にする。それでは足りないときだけ、遠くへ伸ばす。
        /// </remarks>
        /// <param name="over">同じ高さの足場へ跳び越す動き。null なら、放物線で跳ぶ（絵は跳躍のくり返し）。</param>
        /// <param name="scramble">前足を掛けてよじ登る動き。null なら、高い面にも跳び乗る。</param>
        /// <param name="slip">跳びつくが届かずに落ちる動き。null なら、登れない面には跳ばない。</param>
        public static bool Act(TerrainGrid terrain, CatBody body, CatPath up, CatPath down, bool upReady, bool downReady, int side = 1,
            CatPath over = null, bool overReady = true, CatPath scramble = null, CatPath slip = null)
        {
            if (!body.Grounded || body.Maneuver != CatManeuver.None) return false;
            float half = CatBody.Width * 0.5f;
            float front = body.X + side * half;

            // 前に、またげない高さの面があるか
            for (float d = 0f; d <= 0.25f; d += Scan)
            {
                float at = front + side * d;
                float rise = terrain.GroundBelow(at, body.Y + SlipClimb + 0.3f) - body.Y;
                if (rise <= CatBody.StepUp) continue;
                // 体を低くすれば通れる隙間なら、跳ばずにくぐる
                if (!terrain.SolidBox(at - 0.05f, body.Y + 0.01f, at + 0.05f, body.Y + CatBody.CrouchHeight)) return false;
                // 登る高さで、動きが変わる。きれいに跳び乗る → 前足を掛けてよじ登る → 跳びつくが届かずに落ちる → 跳ばない。
                // よじ登る・落ちるの動きを渡されていなければ、限度まで跳び乗る
                float toX = body.X + side * Math.Max(half + d + half + 0.08f, up.NaturalDx);
                // 面の手前に、低い出っ張り（塀の土台など）が付いていることがある。登る高さは、最初に当たった所でなく、
                // 着地する所までのいちばん高い面で決める。前足を掛ける角も、その面の手前の端にする
                float top = body.Y + rise, face = at;
                for (float x = at; (toX - x) * side >= 0f; x += side * Scan)
                {
                    float h = terrain.GroundBelow(x, body.Y + SlipClimb + 0.3f);
                    if (h <= top + CatBody.StepUp) continue;
                    top = h;
                    face = x;
                }
                rise = top - body.Y;
                bool reach = rise <= MaxClimb, tall = rise > CleanClimb;
                if (!reach && (slip == null || rise > SlipClimb)) return false;
                // 動きの絵は、面から決まった距離に立った所から始まる（前足が、動画と同じように面に掛かる）。そこまで歩いてから始める。
                // 距離を合わせるほうを優先し、歩きの姿勢が合うのは待たない（待つと近づきすぎる）。
                // 距離の決まっていない絵は、姿勢が合うのを待つ。高い面に跳びつくときは、面のすぐ手前まで歩く
                CatPath chosen = !reach ? slip : tall && scramble != null ? scramble : up;
                if (chosen.Standoff > 0f)
                {
                    if ((face - body.X) * side > chosen.Standoff + 0.005f) return false;
                }
                else
                {
                    if (!upReady && d > Scan * 1.5f) return false;
                    if (chosen != up && (face - front) * side > CloseUp) return false;
                }
                if (!reach) return body.Begin(CatManeuver.Slip, slip, body.X, body.Y, side, face, top);
                if (chosen == scramble)
                {
                    float land = face + side * Math.Max(scramble.LandIn > 0f ? scramble.LandIn : LandIn, TopClear);
                    return body.Begin(CatManeuver.Scramble, scramble, land, terrain.GroundBelow(land, top + 0.3f), side, face, top);
                }
                if (up.LandIn > 0f) toX = face + side * Math.Max(up.LandIn, TopClear);
                return body.Begin(CatManeuver.JumpUp, up, toX, terrain.GroundBelow(toX, body.Y + MaxClimb + 0.3f), side, face, top);
            }

            // 前で足場が切れているか
            // 端は、体の前端から Near 先まで探す。降りる絵がそれより遠くから始まるときは、その距離まで探す（近くでしか
            // 探さないと、始めるのが遅れて、絵が端の先へずれる）。遠くに見つけた端は、歩み寄って降りる動きにだけ使う
            const float Near = 0.10f;
            float look = down.Standoff > 0f ? Math.Max(Near, down.Standoff - half + 2f * Scan) : Near;
            float edge = float.NaN, ahead = 0f;
            for (float d = -0.05f; d <= look; d += Scan)
            {
                if (body.Y - terrain.GroundBelow(front + side * d, body.Y + 0.05f) < CatBody.StepUp * 1.5f) continue;
                // 足が落ちないほど細い割れ目は、足場の切れ目として扱わない
                if (body.Y - terrain.GroundBelow(front + side * (d + Crack), body.Y + 0.05f) < CatBody.StepUp * 1.5f) continue;
                edge = front + side * d;
                ahead = d;
                break;
            }
            if (float.IsNaN(edge)) return false;
            float toEdge = Math.Abs(edge - body.X);

            // 向こう側に同じくらいの高さの足場が近くにあれば、跳び越す
            for (float d = 0.1f; d <= MaxLeap; d += Scan)
            {
                float far = terrain.GroundBelow(edge + side * d, body.Y + 0.3f);
                if (Math.Abs(far - body.Y) > CatBody.StepUp) continue;
                if (ahead > Near + 1e-4f) return false;            // 跳び越すのは、端の近くまで歩いてから
                if (over != null)
                {
                    if (!overReady && ahead > -0.05f + Scan * 1.5f) return false;
                    float overX = body.X + side * Math.Max(toEdge + d + half + 0.06f, over.NaturalDx);
                    return body.Begin(CatManeuver.JumpOver, over, overX, terrain.GroundBelow(overX, body.Y + 0.3f));
                }
                const float vy = 2.6f;
                float air = 2f * vy / CatBody.Gravity;
                return body.Leap(side * (toEdge + d + half + 0.1f) / air, vy);
            }
            // なければ、下の面へ降りる。低い段は、前足を下ろして降りる。動きの絵は、端から決まった距離に立った所から始まるので、
            // そこまで歩いてから始める（それより近づけない所では、その場で）。降りた先では、体が段に重ならない所に立つ
            if (down.Standoff > 0f)
            {
                float stepX = edge + side * Math.Max(down.LandIn, half + 0.02f);
                float stepFloor = terrain.GroundBelow(stepX, body.Y);
                if (body.Y - stepFloor <= StepDown)
                {
                    if (toEdge > Math.Max(down.Standoff, Toe + 0.02f) + 0.005f) return false;
                    return body.Begin(CatManeuver.JumpDown, down, stepX, stepFloor, side, edge, stepFloor);
                }
            }
            if (ahead > Near + 1e-4f) return false;
            if (over != null && over.Exact)
            {
                // 高い段は、跳び越すのと同じ動きで、端から跳んで降りる。段から離れた所に着くので、体が段に重ならない
                if (!overReady && ahead > -0.05f + Scan * 1.5f) return false;
                float dropX = body.X + side * Math.Max(toEdge + half + DropClear, DropLength);
                float floor = terrain.GroundBelow(dropX, body.Y);
                if (body.Y - floor > MaxDrop) return false;       // 高すぎる所からは降りない（端で止まる）
                return body.Begin(CatManeuver.JumpOver, over, dropX, floor);
            }
            if (!downReady && ahead > -0.05f + Scan * 1.5f) return false;
            float downX = body.X + side * Math.Max(toEdge + half + 0.04f, down.NaturalDx);
            if (body.Y - terrain.GroundBelow(downX, body.Y) > MaxDrop) return false;
            return body.Begin(CatManeuver.JumpDown, down, downX, terrain.GroundBelow(downX, body.Y));
        }
    }
}
