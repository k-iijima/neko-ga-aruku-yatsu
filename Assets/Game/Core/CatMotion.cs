using System;

namespace Window.Core
{
    public enum CatClip { Walk, Run, Air, Fall, Land, Squeeze, JumpUp, JumpDown, Turn, Idle, JumpOver, Hiss, Meow, Scramble, Slip, SitDown, Sit, Wash, Rise, LieDown, Lie, LieRise, Curl, Sleep, Stretch, Poke }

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
        public const float SitUpPace = 1.5f;         // 寝そべりかけ・丸まりかけで押されたとき、元の姿へ戻す速さ（元の速さの何倍か）
        public const float SettlePace = 3f;          // しっぽを振っている途中で押されたとき、立つ絵の最初の姿勢まで動かす速さ（元の速さの何倍か）
        public const float WithdrawPace = 7.5f;      // つついている途中で押されたとき、手を引いて座った姿へ戻す速さ（元の速さの何倍か）
        public const float GatherPace = 7f;          // まわりを見ている途中で押されたとき、顔としっぽを座った最初の姿へ戻す速さ（元の速さの何倍か）
        public const float SleepAfter = 20f;         // 寝そべっている時間がこれを超えたら、丸まって寝る（秒）

        /// <summary>
        /// 止まっている間の仕草にかかる秒数（座る、立つ、顔を洗う）と、座っている絵の片道の長さ。絵から決まるので、絵を読んだ側が
        /// 入れる。SitDownSeconds が 0 なら、座らない（絵がないとき、テスト）。
        /// </summary>
        public float SitDownSeconds, RiseSeconds, WashSeconds, SitLoopSeconds;

        /// <summary>前の小さな物を、前足でつつくのにかかる秒数。0 なら、つつかない。</summary>
        public float PokeSeconds;
        /// <summary>目の前に、つつきたくなる物が止まっている。座っていれば、手を出す。</summary>
        public bool Tempted;
        /// <summary>つつくのをやめて、手を引いている最中か。</summary>
        public bool Withdrawing => _seat == Seat.Withdrawing;

        /// <summary>
        /// 寝そべる、寝そべった姿から立つのにかかる秒数と、寝そべっている絵の片道の長さ。LieDownSeconds が 0 なら、寝そべらない。
        /// </summary>
        public float LieDownSeconds, LieRiseSeconds, LieLoopSeconds;

        /// <summary>
        /// 寝そべっている絵の中で、立つ絵の最初の姿勢（しっぽを垂らして前を向く）と同じ所（秒）。押されたら、いちばん近い所まで
        /// 素早く動かしてから立つ。空なら、その場ですぐ立つ絵に替える。
        /// </summary>
        public float[] LieGates = Array.Empty<float>();

        /// <summary>丸まって寝るまでと、起きて伸びをして立つまでにかかる秒数。CurlSeconds が 0 なら、寝ない。</summary>
        public float CurlSeconds, StretchSeconds;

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
        public readonly float[] WalkEntry = new float[26];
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

        /// <summary>進む向きを押されている。壁や端で進めずに止まっていても、押されている間は座らない。</summary>
        public bool Pushed;
        /// <summary>忍び寄っている途中で止まり、片足を上げたまま固まっている。歩きの絵の、その姿勢を保つ。</summary>
        public bool Frozen;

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

        /// <summary>座っている（座りかけ、顔を洗っている最中、つついている最中、寝そべっている間、寝ている間、立ちかけを含む）。その間は体を進めない。</summary>
        public bool Seated => _seat != Seat.None;

        /// <summary>
        /// 座っているネコを立たせる。立ち終わると、歩きの絵に戻る。座りかけの途中なら、座る絵を逆にたどって、立った姿へ戻る
        /// （立つ絵は別の動画で、途中どうしの姿勢が合わない）。寝そべっていれば、しっぽを下ろして、その姿から立つ。寝そべりかけの途中なら、座った姿へ戻ってから立つ
        /// （寝そべる絵を逆にたどるので、絵が跳ばない）。寝ていれば、起きて伸びをしてから立つ。丸まりかけの途中なら、
        /// 寝そべった姿へ戻ってから立つ。つついている途中なら、手を引いてから立つ。
        /// まわりを見ている途中なら、前を向いてから立つ。
        /// </summary>
        public bool BeginRise()
        {
            if (_seat == Seat.None || _seat == Seat.Rising || _seat == Seat.LieRising || _seat == Seat.SittingUp
                || _seat == Seat.Settling || _seat == Seat.Withdrawing || _seat == Seat.Uncurling || _seat == Seat.Stretching || _seat == Seat.Unsitting || _seat == Seat.Gathering) return false;
            if (_seat == Seat.Sleeping)
            {
                _seat = Seat.Stretching;
                _seatTime = 0f;
                return true;
            }
            if (_seat == Seat.Poking)
            {
                // つつく絵は、始めも終わりも座った姿。近いほうへ素早く動かしてから立つ
                _seat = Seat.Withdrawing;
                _gate = _seatTime < PokeSeconds * 0.5f ? 0f : PokeSeconds;
                return true;
            }
            if (_seat == Seat.Curling)
            {
                _seat = Seat.Uncurling;
                return true;
            }
            if (_seat == Seat.Lying && Clip == CatClip.Lie && LieGates.Length > 0)
            {
                _seat = Seat.Settling;
                // 寝そべっている絵は、端まで行ったら逆向きに戻る。今の姿勢を、行きの絵の秒数に直す
                float loop = 2f * LieLoopSeconds;
                Time = loop > 0f ? Time % loop : 0f;
                if (Time > LieLoopSeconds) Time = loop - Time;
                _gate = LieGates[0];
                foreach (float gate in LieGates)
                    if (Math.Abs(gate - Time) < Math.Abs(_gate - Time)) _gate = gate;
                return true;
            }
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
            if (_seat == Seat.Down)
            {
                _seat = Seat.Unsitting;
                return true;
            }
            if (_seat == Seat.Seated && Clip == CatClip.Sit && SitLoopSeconds > 0f)
            {
                // 立つ絵は、前を向いてしっぽを巻いた、座っている絵の最初の姿勢から始まる。まわりを見ている途中なら、そこへ素早く戻す
                _seat = Seat.Gathering;
                Time %= 2f * SitLoopSeconds;
                if (Time > SitLoopSeconds) Time = 2f * SitLoopSeconds - Time;
                return true;
            }
            _seat = Seat.Rising;
            _seatTime = 0f;
            return true;
        }

        /// <summary>場面の初めから、丸まって寝ていることにする。押されたら、伸びをして起きる。</summary>
        public void StartAsleep()
        {
            _seat = Seat.Sleeping;
            Clip = CatClip.Sleep;
            Time = 0f;
        }

        /// <summary>丸まって寝ている（丸まりかけ、起きて伸びをしている間は含まない）。</summary>
        public bool Asleep => _seat == Seat.Sleeping;

        enum Seat { None, Down, Seated, Washing, Poking, Withdrawing, Rising, LyingDown, Lying, Settling, SittingUp, LieRising, Curling, Sleeping, Uncurling, Stretching, Unsitting, Gathering }
        Seat _seat;
        float _gate;                     // 立つ前に動かしていく姿勢（寝そべっている絵、つつく絵の秒数）
        float _seatTime, _washIn, _sat, _lain;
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
                // しっぽを揺らす。そのまま長く放っておくと、丸まって寝る（丸まる絵は、寝そべっている絵の最初の姿勢から始まる）。
                // 寝たら、押されるまでそのまま
                if (_seat == Seat.Withdrawing) _seatTime = _seatTime < _gate ? Math.Min(_gate, _seatTime + dt * WithdrawPace) : Math.Max(_gate, _seatTime - dt * WithdrawPace);
                else _seatTime += _seat == Seat.SittingUp || _seat == Seat.Uncurling || _seat == Seat.Unsitting ? -dt * SitUpPace : dt;
                next = _seat == Seat.Down || _seat == Seat.Unsitting ? CatClip.SitDown : _seat == Seat.Washing ? CatClip.Wash : _seat == Seat.Poking || _seat == Seat.Withdrawing ? CatClip.Poke : _seat == Seat.Rising ? CatClip.Rise
                    : _seat == Seat.LyingDown || _seat == Seat.SittingUp ? CatClip.LieDown : _seat == Seat.Lying || _seat == Seat.Settling ? CatClip.Lie
                    : _seat == Seat.LieRising ? CatClip.LieRise : _seat == Seat.Curling || _seat == Seat.Uncurling ? CatClip.Curl
                    : _seat == Seat.Sleeping ? CatClip.Sleep : _seat == Seat.Stretching ? CatClip.Stretch : CatClip.Sit;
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
                    if (Tempted && PokeSeconds > 0f && atStart)
                    {
                        _seat = Seat.Poking;
                        _seatTime = 0f;
                        next = CatClip.Poke;
                    }
                    else if (_sat >= LieAfter && LieDownSeconds > 0f && atStart)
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
                else if (_seat == Seat.Poking && _seatTime >= PokeSeconds)
                {
                    // 遊んだ後は、座り直したのと同じ。すぐ顔を洗ったり寝そべったりしない
                    _seat = Seat.Seated;
                    _washIn = WashFirst;
                    _sat = 0f;
                    next = CatClip.Sit;
                }
                else if ((_seat == Seat.Rising && _seatTime >= RiseSeconds) || (_seat == Seat.LieRising && _seatTime >= LieRiseSeconds)
                    || (_seat == Seat.Stretching && _seatTime >= StretchSeconds))
                {
                    _seat = Seat.None;
                    next = CatClip.Walk;
                }
                else if (_seat == Seat.Gathering && Time <= 0f)
                {
                    _seat = Seat.Rising;
                    _seatTime = 0f;
                    next = CatClip.Rise;
                }
                else if (_seat == Seat.Unsitting && _seatTime <= 0f)
                {
                    _seat = Seat.None;
                    next = CatClip.Walk;
                }
                else if (_seat == Seat.LyingDown && _seatTime >= LieDownSeconds)
                {
                    _seat = Seat.Lying;
                    _lain = 0f;
                    next = CatClip.Lie;
                }
                else if (_seat == Seat.Lying)
                {
                    _lain += dt;
                    float loop = 2f * LieLoopSeconds;
                    if (_lain >= SleepAfter && CurlSeconds > 0f && Clip == CatClip.Lie && (loop <= 0f || Time % loop < dt * 1.5f))
                    {
                        _seat = Seat.Curling;
                        _seatTime = 0f;
                        next = CatClip.Curl;
                    }
                }
                else if (_seat == Seat.Settling && Time == _gate)
                {
                    _seat = Seat.LieRising;
                    _seatTime = 0f;
                    next = CatClip.LieRise;
                }
                else if (_seat == Seat.Curling && _seatTime >= CurlSeconds)
                {
                    _seat = Seat.Sleeping;
                    next = CatClip.Sleep;
                }
                else if (_seat == Seat.Uncurling && _seatTime <= 0f)
                {
                    _seat = Seat.LieRising;
                    _seatTime = 0f;
                    next = CatClip.LieRise;
                }
                else if (_seat == Seat.Withdrawing ? _seatTime == _gate : _seat == Seat.SittingUp && _seatTime <= 0f)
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
                _still = speed < 0.02f && !Frozen ? _still + dt : 0f;
                if (!run && _still > IdleAfter) next = CatClip.Idle;
                // 止まったまましばらくすると、座る
                if (next == CatClip.Idle && SitDownSeconds > 0f && !Pushed && _still > IdleAfter + SitAfter)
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
                    Time = Math.Max(0f, Math.Min(1f, _seatTime / Math.Max(0.01f, SitDownSeconds)));
                    break;
                case CatClip.Wash:
                    Time = Math.Min(1f, _seatTime / Math.Max(0.01f, WashSeconds));
                    break;
                case CatClip.Poke:
                    Time = Math.Min(1f, _seatTime / Math.Max(0.01f, PokeSeconds));
                    break;
                case CatClip.Rise:
                    Time = Math.Min(1f, _seatTime / Math.Max(0.01f, RiseSeconds));
                    break;
                case CatClip.LieDown:
                    Time = Math.Max(0f, Math.Min(1f, _seatTime / Math.Max(0.01f, LieDownSeconds)));
                    break;
                case CatClip.Sit when _seat == Seat.Gathering:
                    Time = Math.Max(0f, Time - dt * GatherPace);
                    break;
                case CatClip.Lie when _seat == Seat.Settling:
                    Time = Time < _gate ? Math.Min(_gate, Time + dt * SettlePace) : Math.Max(_gate, Time - dt * SettlePace);
                    break;
                case CatClip.LieRise:
                    Time = Math.Min(1f, _seatTime / Math.Max(0.01f, LieRiseSeconds));
                    break;
                case CatClip.Curl:
                    Time = Math.Max(0f, Math.Min(1f, _seatTime / Math.Max(0.01f, CurlSeconds)));
                    break;
                case CatClip.Stretch:
                    Time = Math.Min(1f, _seatTime / Math.Max(0.01f, StretchSeconds));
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
}
