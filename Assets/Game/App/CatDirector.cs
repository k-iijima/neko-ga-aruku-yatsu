using System.Collections.Generic;
using UnityEngine;
using Window.Core;
using Window.View;

namespace Window.App
{
    /// <summary>
    /// 車窓の1場面を進める。車（カメラ）は一定の速さで横へ進み、ネコは当たり判定の上を物理で動く。
    /// 体の状態から動きの絵を選び、写す範囲をネコの上下左右に付いていかせ、影と一緒に板として並べる。
    /// 実機の場面（CatStage）と撮影の道具（Shot）の両方が、これを使う。
    /// </summary>
    public sealed class CatDirector
    {
        public const float Step = 1f / 120f;          // 物理を進める刻み（秒）
        const float ShadowLift = 1.5f;
        const float FootSink = 0.012f;
        public const float FootBack = 0.05f;        // 塀の線から、ネコの板まで（m）
        const float SitPace = 1.2f, RisePace = 1.15f, LiePace = 1.4f, LieRisePace = 1.3f, CurlPace = 1.15f, StretchPace = 1.4f;
        // しっぽを垂らした絵を描く奥行き。塀の線より、これだけ手前（m）。塀の手前の面の粒は、線の 3〜15cm 手前に散らばっている
        const float FrontGap = 0.22f;
        const float TailDissolve = 0.1f;              // 寝そべった姿から立つとき。揺れているしっぽの位置が、立つ絵の最初と違う
        const float PhaseSlack = 0.06f;               // 歩きの姿勢が、動きの最初の姿勢に「合っている」とみなす幅（1周を 1 として）
        const float Dissolve = 0.08f;                 // 動きを切り替えるとき、前の絵と重ねる秒数
        // 寝ている絵の往復の中で、胸がふくらみ始めるコマと、しぼみ始めるコマ。背中の線の高さを測って拾った。絵を作り直したら、拾い直す
        static readonly int[] InhaleFrames = { 0, 31, 63 }, ExhaleFrames = { 15, 51, 79 };

        public struct Settings
        {
            public float Mpp;             // 基準の動きの絵の、1画素あたりの長さ（m）
            public float Speed;           // 歩く速さ（m/s）
            public float CatOffset;       // ネコを置く位置の、カメラからの横のずれ（m）
            public float FovDeg;          // 写す範囲の横の画角
            public float Follow;          // ネコの体の中心を置く画面の高さ（下から 0〜1）。負なら追わない
            public Vector3 ToSun;         // 太陽のある向き
            public Vector3 Start;         // カメラの最初の位置
            public bool Autopilot;        // 段と切れ目の前で、跳び乗る・降りる・跳び越すを自動で始める
            public uint Seed;             // 見た目の乱数の種（チョウの飛び方）
            public float MinX, MaxX;      // ネコが歩ける範囲（景色のある区間）。同じ値なら限らない
        }

        /// <summary>
        /// 進みたい向き。右が 1、左が -1、止まるが 0。タッチ、キーボード、撮影の道具は、どれもここに入れる。
        /// 離して 0 にすると、足をそろえる所まで歩いてから止まる。
        /// </summary>
        public int Move { get; set; }
        /// <summary>忍び足で進む。絵は進んだ距離で進むので、遅くしても足はすべらない。</summary>
        public bool Creeping { get; set; }
        float Pace => Creeping ? Hunt?.Stats.Creep ?? 0.5f : Hunt?.Stats.Walk ?? 1f;
        /// <summary>塀に来るネズミを狙う遊び（試作）。絵がなければ null。</summary>
        public MouseHunt Hunt;
        /// <summary>カメラが横へ動いている速さ（m/s）。動きのぶれに使う。</summary>
        public float CameraSpeed { get; private set; }

        public CatBody Body { get; }
        public CatMotion Motion { get; }
        /// <summary>ネコの体が立てる音の合図。</summary>
        public CatFoley Foley { get; }
        public float Time { get; private set; }
        public Vector3 CameraPosition => new Vector3(_cameraX, _s.Start.y, _s.Start.z);
        /// <summary>動きが切り替わるたびに呼ぶ（記録用）。</summary>
        public System.Action<CatClip> ClipChanged;
        /// <summary>奥から跳び乗ってくる別のネコ（試作）。なければ null。</summary>
        public CatVisitor Visitor;
        /// <summary>主役の絵を、最後にどこへ置いたか（記録用。つなぎ目のずれを tools/seam_check.py で測る）。</summary>
        public struct Placed
        {
            public CatClip Clip;
            public int Frame;
            public Texture2D Texture, Under;     // 今の絵と、重ねて消していく前の絵（なければ null）
            public Vector2 At, Size, UnderAt, UnderSize;
            public float Alpha, UnderAlpha;
        }
        public Placed Last { get; private set; }
        /// <summary>動きのつなぎ目で、体の形ごと動かす。</summary>
        public PoseBlend Pose { get; } = new PoseBlend();
        // 前の姿勢から次の姿勢へ動かす秒数。振り向く、威嚇する、跳ぶは、姿勢が合うのを待って始まり、すぐ大きく形が変わる。
        // 長くつなぐと、正面を向いた顔に前の横顔が残るので、短くする
        const float PoseSeconds = 0.25f, PoseTurnSeconds = 0.1f, PoseJumpSeconds = 0.15f;
        const float PoseClimbSeconds = 0.4f;          // よじ登った後。立つ所が絵と約11cm 違うので、ゆっくり前へ出る
        /// <summary>座っていると来るチョウ。</summary>
        public ButterflyVisit Butterfly { get; }

        readonly TerrainGrid _terrain;
        readonly LaneData _lane;
        readonly CatClips _clips;
        readonly Settings _s;
        readonly CatPath _up, _down, _over, _scramble, _slip;
        int _slipped;                                 // 届かずに落ちた向き。その向きを押し続けている間は、くり返し跳びつかない
        const float SlipStand = 0.93f;                // 届かずに落ちる絵の中で、後ろ足も着いて顔を上げる所。絵を作り直したら、拾い直す
        const float PawShort = 0.12f;                 // 届かずに落ちるとき、前足の先が面の上端にどれだけ足りないか（m）
        readonly float _centreHeight;
        float _leftover, _centreUp, _centreX, _shiftVelocity, _shiftVelocityX, _followX = -1f, _cameraX, _look = 1f, _standPhase;
        const float StandSlack = 0.04f;               // 足がそろったとみなす幅（歩きの1周を 1 として）
        const float CameraLag = 0.25f, LookLag = 0.6f;
        const float FramingShift = 0.11f, FramingLag = 0.35f;   // 獲物がいる間、ネコを画面の後ろへ寄せる量（画面の幅に対する割合）と、寄せる速さ（秒）
        const float JumpKeep = 0.6f, JumpKeepFrom = 0.5f;     // 着地前に押された跳ぶ入力を覚えておく秒数と、受け始める所（跳ぶ動きの進み具合）
        float _framing, _jumpKept;
        bool _viewStarted, _wantHiss;
        CatClip _wantCall = CatClip.Meow;
        const float RivalRange = 2.5f;               // 別のネコがこの距離より近ければ、鳴かずに威嚇する（m）
        CatClip _last = CatClip.Walk, _shown = CatClip.Walk;
        Texture2D _blob, _shownTex, _fadeTex;
        Vector2 _shownOffset, _shownSize, _shownAt, _fadeOffset, _fadeSize, _fadeAt;
        float _fadeStart = -1f, _stuck, _stuckShown;
        int _stuckSide = 1;
        Texture2D _stop;
        const float StuckAfter = 0.4f;               // 押しても進めないまま、この秒数たったら「行けない」とみなす
        bool _fadeStays, _shownFront, _fadeFront;
        float _fadeSeconds = Dissolve;

        public CatDirector(TerrainGrid terrain, LaneData lane, CatClips clips, Settings settings)
        {
            _terrain = terrain;
            _lane = lane;
            _clips = clips;
            _s = settings;
            _up = clips[CatClip.JumpUp].Path(settings.Mpp);
            _down = clips[CatClip.JumpDown].Path(settings.Mpp);
            _over = clips[CatClip.JumpOver].Path(settings.Mpp);
            _scramble = clips[CatClip.Scramble].Path(settings.Mpp);
            _slip = clips[CatClip.Slip].Path(settings.Mpp);
            _slip.StandFrom = SlipStand;
            // 歩くときの重心の高さ。空中の動きは、重心がこの高さに来るように置く
            _centreHeight = clips[CatClip.Walk].Meta.cy * clips[CatClip.Walk].Mpp(settings.Mpp);
            Body = new CatBody(terrain, settings.Start.x + settings.CatOffset, settings.Start.y + 3f);
            _cameraX = settings.Start.x;
            // 歩きの中で、止まっている間の動きの最初の姿勢にいちばん近い所。止まるときは、ここまで歩いてから止まる
            _standPhase = clips[CatClip.Idle].Meta.enter_phase;
            // 絵を等倍で回したときに体が進む速さ。着いている足が絵の中で後ろへ動く速さから決まる
            float Natural(CatClipData c) => c.Meta.ground_px_per_frame * c.Mpp(settings.Mpp) * c.Fps;
            Motion = new CatMotion
            {
                WalkNaturalSpeed = Natural(clips[CatClip.Walk]), RunNaturalSpeed = Natural(clips[CatClip.Run]),
                WalkLoopSeconds = clips[CatClip.Walk].Frames.Count / clips[CatClip.Walk].Fps,
            };
            foreach (var (clip, _) in CatClips.Names) Motion.WalkEntry[(int)clip] = clips[clip].Meta.exit_phase;
            // 座る絵から歩きに戻るのは、逆にたどって最初のコマに戻ったとき
            Motion.WalkEntry[(int)CatClip.SitDown] = clips[CatClip.SitDown].Meta.enter_phase;
            // 止まっている間の仕草。座るのと立つのは、動画より少し速く回す（実物は、座るのに 1〜1.5秒、立つのに約1秒）
            Motion.SitDownSeconds = clips[CatClip.SitDown].Meta.duration / SitPace;
            Motion.RiseSeconds = clips[CatClip.Rise].Meta.duration / RisePace;
            Motion.WashSeconds = clips[CatClip.Wash].Meta.duration;
            Motion.PokeSeconds = clips[CatClip.Poke].Meta.duration;
            Butterfly = new ButterflyVisit(clips[CatClip.Poke], settings.Mpp, settings.Seed);
            Motion.SitLoopSeconds = (clips[CatClip.Sit].Frames.Count - 1) / clips[CatClip.Sit].Fps;
            // 寝そべる動きは、起き上がる動画を逆に回した物。実物が座った姿から寝そべるのは 1.5〜2秒
            Motion.LieDownSeconds = clips[CatClip.LieDown].Meta.duration / LiePace;
            Motion.LieRiseSeconds = clips[CatClip.LieRise].Meta.duration / LieRisePace;
            Motion.LieLoopSeconds = (clips[CatClip.Lie].Frames.Count - 1) / clips[CatClip.Lie].Fps;
            // コマの真ん中の時刻を渡す（端の時刻だと、丸めの誤差で隣のコマが出ることがある）
            if (clips[CatClip.Lie].Meta.rise_from != null)
                Motion.LieGates = System.Array.ConvertAll(clips[CatClip.Lie].Meta.rise_from, f => (f + 0.5f) / clips[CatClip.Lie].Fps);
            // 丸まるのは、動画に近い速さでゆっくり（約3.5秒）。起きて伸びをして立つのは、立ち終わるまで動かせないので速める（約3.5秒）
            Motion.CurlSeconds = clips[CatClip.Curl].Meta.duration / CurlPace;
            Motion.StretchSeconds = clips[CatClip.Stretch].Meta.duration / StretchPace;
            var sleep = clips[CatClip.Sleep];
            Foley = new CatFoley
            {
                SleepLoopSeconds = (sleep.Frames.Count - 1) / sleep.Fps,
                InhaleAt = System.Array.ConvertAll(InhaleFrames, f => f / sleep.Fps), ExhaleAt = System.Array.ConvertAll(ExhaleFrames, f => f / sleep.Fps),
            };
        }

        /// <summary>
        /// 人の入力で声を出す。受け付けたら true。ふだんは鳴き、別のネコが近くにいるときは威嚇する。
        /// 歩いている途中なら、足がそろう所まで歩いてから始める。空中と、跳び乗る・降りる・振り向くの最中は受け付けない。
        /// </summary>
        public bool Call() => Want(Visitor != null && Visitor.Cat.Near(Body.X, RivalRange) ? CatClip.Hiss : CatClip.Meow);

        /// <summary>人の入力で威嚇する（相手がいなくても）。</summary>
        public bool Hiss() => Want(CatClip.Hiss);

        bool Want(CatClip call)
        {
            if (!Body.Grounded || Body.Maneuver != CatManeuver.None || Motion.Turning || Motion.Calling) return false;
            if (Motion.Clip != CatClip.Walk && Motion.Clip != CatClip.Idle) return false;
            _wantHiss = true;
            _wantCall = call;
            return true;
        }

        /// <summary>歩ける範囲（景色のある区間）の端にいるなら、その側（右 1、左 -1）。そうでなければ 0。</summary>
        public int AtEnd => _s.MaxX <= _s.MinX ? 0 : Body.X >= _s.MaxX ? 1 : Body.X <= _s.MinX ? -1 : 0;

        /// <summary>人の入力で跳ぶ。跳べたら true。決まりは CatPilot.Jump。</summary>
        public bool Jump()
        {
            // 座っているときは、まず立つ（跳ぶのは、立ってからもう一度押したとき）
            if (Motion.Seated)
            {
                Motion.BeginRise();
                return false;
            }
            // 跳んでいる間の次の入力は、着地したらすぐ跳べるように、少しの間だけ覚えておく
            if (Body.Maneuver == CatManeuver.JumpOver && Body.ManeuverProgress > JumpKeepFrom) _jumpKept = JumpKeep;
            bool aimed = Hunt != null && Hunt.InReach(Body, Motion);
            if (!CatPilot.Jump(Body, Motion, Move, _s.Speed, _terrain, _over, Hunt?.Leap(Body, Motion) ?? CatPilot.BoundLength)) return false;
            _jumpKept = 0f;
            Hunt?.Jumped(Body, aimed);
            return true;
        }

        /// <summary>
        /// 押している向きへ進めずに止まっているなら、その向き（右 1、左 -1）。そうでなければ 0。
        /// 登れない壁、降りられない高さの端、景色の端のどれでも同じ。そのあいだ、鼻先に「これ以上行けない」印を出す。
        /// </summary>
        public int Stuck => _stuck > StuckAfter ? Motion.Facing : 0;

        public void Advance(float dt)
        {
            _leftover += dt * (Hunt?.TimeScale(Body) ?? 1f);
            while (_leftover >= Step)
            {
                _leftover -= Step;
                Time += Step;
                if (_jumpKept > 0f && (_jumpKept -= Step) > 0f && Body.Maneuver == CatManeuver.None) Jump();
                int side = Move;
                if (_s.MaxX > _s.MinX && ((side > 0 && Body.X >= _s.MaxX) || (side < 0 && Body.X <= _s.MinX))) side = 0;
                bool acting = side != 0;
                // 座っている間に、進む向きや声を押されたら、まず立つ。立ち終わるまでは進まない
                if (Motion.Seated)
                {
                    if (Move != 0 || _wantHiss) Motion.BeginRise();
                    side = 0;
                    acting = false;
                }
                // 向きを変えるときは、その場で振り向いてから歩き出す。歩いている途中なら、足がそろう所まで歩いてから振り向く。
                // 空中と、跳び乗る・降りるの最中は、向きを変えない
                if (_wantHiss && !Motion.Calling && !Motion.Seated)
                {
                    bool can = Body.Grounded && Body.Maneuver == CatManeuver.None && !Motion.Turning
                        && (Motion.Clip == CatClip.Walk || Motion.Clip == CatClip.Idle);
                    if (!can) _wantHiss = false;
                    else if (Motion.Clip == CatClip.Idle || Ready(_wantCall) || Body.Blocked || Mathf.Abs(Body.Vx) < 0.02f)
                    {
                        if (_wantCall == CatClip.Hiss)
                        {
                            Motion.BeginHiss();
                            if (Visitor != null && Visitor.Cat.Near(Body.X, RivalRange)) Visitor.Cat.Scare();
                        }
                        else Motion.BeginMeow();
                        _wantHiss = false;
                    }
                    else
                    {
                        side = Motion.Facing;      // 足がそろう所まで歩く
                        acting = false;
                    }
                }
                if (Motion.Calling)
                {
                    side = 0;
                    acting = false;
                }
                if (Motion.Turning) side = 0;
                else if (side != 0 && side != Motion.Facing)
                {
                    acting = false;
                    bool free = Body.Grounded && Body.Maneuver == CatManeuver.None && (Motion.Clip == CatClip.Walk || Motion.Clip == CatClip.Idle);
                    if (free && (Motion.Clip == CatClip.Idle || Ready(CatClip.Turn) || Body.Blocked || Mathf.Abs(Body.Vx) < 0.02f)) Motion.BeginTurn();
                    side = free && !Motion.Turning ? Motion.Facing : 0;
                }
                if (Motion.Turning) acting = false;
                // 止まるときは、片足を上げたまま固まらないように、足がそろう所まで歩いてから止まる（半周、約15cm 以内）
                // 獲物に忍び寄っている間は、片足を上げたまま、その場で固まる
                Motion.Frozen = Hunt != null && Hunt.Freeze(Body, Motion, Move, Creeping, Step);
                if (side == 0 && !Motion.Frozen && Motion.Clip == CatClip.Walk && Body.Grounded && !Body.Blocked && !Standing()) side = Motion.Facing;
                if (Move != _slipped) _slipped = 0;
                if (_s.Autopilot && acting)
                {
                    CatPilot.Act(_terrain, Body, _up, _down, Ready(CatClip.JumpUp), Ready(CatClip.JumpDown), side, _over, Ready(CatClip.JumpOver),
                        _scramble, _slipped == side ? null : _slip);
                    if (Body.Maneuver == CatManeuver.Slip) _slipped = side;
                }
                // ネコは自分から足場を踏み外さない。降りる・跳び越すを始めないまま端まで来たら、そこで止まる
                if (side != 0 && Body.Maneuver == CatManeuver.None && CatPilot.EdgeAhead(_terrain, Body, side)) side = 0;
                if (_s.MaxX > _s.MinX && ((side > 0 && Body.X >= _s.MaxX) || (side < 0 && Body.X <= _s.MinX))) side = 0;
                Body.Step(_terrain, Step, side * _s.Speed * (Move != 0 ? Pace : 1f) * Motion.SpeedScale, 0f);
                // 跳んで、前足だけが角に掛かった。よじ登るか、ずり落ちるかを決める
                CatPilot.Catch(_terrain, Body, _scramble, _slip);
                Motion.Pushed = Move != 0;
                Motion.Advance(Body, Step);
                Foley.Advance(Motion);
                Butterfly.Advance(Motion, Body, _terrain, _lane, Step);
                Hunt?.Advance(Body, Motion, _terrain, Visitor, Move, Creeping, _s.MinX, _s.MaxX, Step);
                _framing += ((Hunt != null && Hunt.Framing(Body, Motion) ? 1f : 0f) - _framing) * (1f - Mathf.Exp(-Step / FramingLag));

                // カメラは、ネコの少し先を写すように横へ付いていく。向きを変えたら、先を写す側もゆっくり入れ替える
                _look += (Motion.Facing - _look) * (1f - Mathf.Exp(-Step / LookLag));
                float before = _cameraX;
                _cameraX += (Body.X - _s.CatOffset * _look - _cameraX) * (1f - Mathf.Exp(-Step / CameraLag));
                CameraSpeed = Mathf.Abs(_cameraX - before) / Step;

                // 押しているのに進めない時間を数える。姿勢が合うのを待つ一瞬の足止めは、短いので印を出さない
                bool pushing = Move != 0 && Move == Motion.Facing && !Motion.Turning && !Motion.Calling && !Motion.Seated && Body.Grounded
                    && Body.Maneuver == CatManeuver.None && Mathf.Abs(Body.Vx) < 0.02f;
                _stuck = pushing ? _stuck + Step : 0f;
                // 印は、ふわっと出して、ふわっと消す（点滅させない）
                if (Stuck != 0) _stuckSide = Stuck;
                _stuckShown = Mathf.MoveTowards(_stuckShown, Stuck != 0 ? 1f : 0f, Step * 5f);

                Visitor?.Cat.Advance(Step, Body.X, Motion.Facing);
                if (Motion.Clip == _last) continue;
                _last = Motion.Clip;
                ClipChanged?.Invoke(_last);
            }
        }

        /// <summary>歩きの今の姿勢が、足のそろった姿勢か（左右の脚が入れ替わった半周先も同じ）。</summary>
        bool Standing() => Mathf.Abs(Mathf.Repeat(Motion.WalkPhase - _standPhase + 0.25f, 0.5f) - 0.25f) < StandSlack;

        /// <summary>
        /// 歩きの今の姿勢が、その動きの最初の姿勢に合っているか。左右の脚が入れ替わった半周先の姿勢も、輪郭は同じなので合うとみなす。
        /// </summary>
        bool Ready(CatClip clip)
        {
            if (Motion.Clip != CatClip.Walk) return true;
            float d = Mathf.Abs(Mathf.Repeat(Motion.WalkPhase - _clips[clip].Meta.enter_phase + 0.25f, 0.5f) - 0.25f);
            return d < PhaseSlack;
        }

        /// <summary>今の写す範囲。dt は、前に呼んでからの秒数（追従のなめらかさに使う）。</summary>
        public SplatView View(int width, int height, float dt)
        {
            var view = SplatView.Level(CameraPosition, _s.FovDeg, width, height);
            if (_s.Follow < 0f) return view;
            float depth = Mathf.Max(0.5f, _lane.At(Body.X) - view.Position.z);
            if (_followX < 0f) _followX = (_s.CatOffset * view.Fx / Mathf.Max(0.5f, _lane.At(_s.Start.x) - _s.Start.z) + view.Cx) / width;
            // 跳ぶ・落ちる間は速く追う。少し先の位置を見て追うと、遅れが目立たない
            float ahead = Body.Grounded ? 0f : Body.Vy * 0.08f;
            float wantY = _s.Follow * height - view.Fy * (Body.Y + ahead + _centreHeight - view.Position.y) / depth;
            // 横も、ネコが画面の決めた位置から外れないように追う。車は一定の速さで進むので、遅れたネコは写す範囲のほうを寄せて残す
            float follow = Mathf.Lerp(1f - _followX, _followX, (_look + 1f) * 0.5f);
            follow -= FramingShift * _framing * _look;
            float wantX = follow * width - view.Fx * (Body.X - view.Position.x) / depth;
            if (!_viewStarted || dt <= 0f)
            {
                _centreUp = wantY;
                _centreX = wantX;
                _viewStarted = true;
            }
            else
            {
                _centreUp = Mathf.SmoothDamp(_centreUp, wantY, ref _shiftVelocity, Body.Grounded ? 0.3f : 0.1f, Mathf.Infinity, dt);
                _centreX = Mathf.SmoothDamp(_centreX, wantX, ref _shiftVelocityX, 0.25f, Mathf.Infinity, dt);
            }
            view.CyUp = _centreUp;
            view.Cx = _centreX;
            return view;
        }

        /// <summary>ネコと影を、奥から手前の順に並べて足す。</summary>
        public void Sprites(List<SplatSprite> sprites, float eyeHeight)
        {
            var clip = _clips[Motion.Clip];
            bool path = Motion.Clip == CatClip.JumpUp || Motion.Clip == CatClip.JumpDown || Motion.Clip == CatClip.JumpOver
                || Motion.Clip == CatClip.Scramble || Motion.Clip == CatClip.Slip;
            bool once = Motion.Clip == CatClip.Air || Motion.Clip == CatClip.Land || Motion.Clip == CatClip.Turn || Motion.Clip == CatClip.Hiss || Motion.Clip == CatClip.Meow || path
                || Motion.Clip == CatClip.SitDown || Motion.Clip == CatClip.Wash || Motion.Clip == CatClip.Poke || Motion.Clip == CatClip.Rise
                || Motion.Clip == CatClip.LieDown || Motion.Clip == CatClip.LieRise || Motion.Clip == CatClip.Curl || Motion.Clip == CatClip.Stretch;
            float cm = clip.Mpp(_s.Mpp);
            int n = clip.Frames.Count;
            int frame = once ? Mathf.Min(n - 1, Mathf.RoundToInt(Motion.Time * (n - 1))) : Mathf.FloorToInt(Motion.Time * clip.Fps) % n;
            if ((Motion.Clip == CatClip.Sit || Motion.Clip == CatClip.Lie || Motion.Clip == CatClip.Sleep) && n > 1)
            {
                // 座っている絵、寝そべっている絵、寝ている絵は、端まで行ったら逆向きに戻す（まわりを見る、しっぽを揺らす、
                // 呼吸するといった小さな動きなので、逆に回しても不自然でない）
                int k = Mathf.FloorToInt(Motion.Time * clip.Fps) % (2 * n - 2);
                frame = k < n ? k : 2 * n - 2 - k;
            }
            var tex = clip.Frames[frame];
            bool air = Motion.Clip == CatClip.Air || Motion.Clip == CatClip.Fall || path;
            float w = clip.Width(tex) * cm, h = clip.Height(tex) * cm;
            // 左を向いているときは、絵を体の位置で左右反転する
            bool mirror = Motion.Facing < 0;
            float left = mirror ? Body.X - (w - clip.Meta.cx * cm) : Body.X - clip.Meta.cx * cm;
            // 足を置く高さは、その場の見た目の塀の上端に合わせる（当たり判定の上端とは、場所ごとに数cm 違う）
            float lip = _lane.LipAt(Body.X);
            // 座った腰としっぽは、前足の着く線より下に写っている（floor_px）。その分だけ絵を下げ、前足を面に合わせる
            float bottom = air ? Body.Y + _centreHeight - clip.Meta.cy * cm : Body.Y + lip - clip.Meta.floor_px * cm;
            if (path && clip.Meta.anchor_px != null && clip.Meta.anchor_px.Length == n * 6 && Body.Maneuver != CatManeuver.None)
            {
                // よじ登る・届かずに落ちる。絵の決まった点を、場面の決まった点に固定して置く: 踏み切る前は立っていた所、
                // 前足を掛けた後は面の角。間は混ぜる。面の高さが動画と違っても、足は床から、前足と後ろ足は面からずれない
                float[] p = clip.Meta.anchor_px, k = clip.Meta.anchor_w;
                int o = frame * 6, s = Body.ManeuverSide;
                bool slip = Motion.Clip == CatClip.Slip;
                // よじ登る絵の点は、面の角そのもの。届かずに落ちる絵の点は前足の先で、面の上端に少し足りない所に当てる
                float edgeX = Body.ManeuverEdgeX - (slip ? s * 0.01f : 0f);
                float edgeY = Body.ManeuverEdgeY - (slip ? PawShort : 0f);
                // 絵の左端から点までの距離（左向きなら、反転した絵の右端から）を引いて、絵の真ん中の位置にする
                float Centre(float worldX, float px) => worldX + s * (w * 0.5f - px * cm);
                // 動きの絵は、面から決まった距離に立った所から始まる（前足が、動画と同じように面に掛かる）。それより面に近い所から
                // 始めたときは、絵をその距離の所に置く。体は下がれないので、絵だけが下がる（近いまま置くと、体が面の中へ入る）。
                // 降りるとき・跳ぶときは、先にあるのは面でなく足場の端なので、何もしない
                float fromX = Body.ManeuverFromX;
                float standoff = clip.Meta.standoff_px * cm;
                if (standoff > 0f && Body.ManeuverEdgeY > Body.ManeuverFromY + CatBody.StepUp)
                    fromX = Body.ManeuverEdgeX - s * Mathf.Max(standoff, (Body.ManeuverEdgeX - fromX) * s);
                float x = k[frame * 3] * Centre(fromX, p[o]) + k[frame * 3 + 1] * Centre(edgeX, p[o + 2]);
                float fromLip = _lane.LipAt(Body.ManeuverFromX), toLip = _lane.LipAt(slip ? edgeX + s * 0.03f : Body.ManeuverToX);
                bottom = k[frame * 3] * (Body.ManeuverFromY + fromLip - p[o + 1] * cm) + k[frame * 3 + 1] * (edgeY + toLip - p[o + 3] * cm);
                left = x - w * 0.5f;
                mirror = s < 0;
            }
            float lineZ = _lane.At(Body.X);
            int first = sprites.Count;
            Visitor?.Sprites(sprites, SoftBlob());

            // 影。足の下の面が目より十分低ければ、その面に体の形の影を落とす（太陽と反対の向きへ、高さに応じて伸びる）。
            // 目の高さに近い面（塀の上）は上面がほとんど見えないので、足元を暗くするだけにする
            float floor = _terrain.GroundBelow(Body.X, Body.Y + 0.05f);
            if (floor < eyeHeight - 0.3f)
            {
                Vector3 Drop(Vector3 p) => p - _s.ToSun * ((p.y - floor) / _s.ToSun.y) + new Vector3(0f, 0.01f, 0f);
                var bl = Drop(new Vector3(left, bottom, lineZ));
                var br = Drop(new Vector3(left + w, bottom, lineZ));
                var tl = Drop(new Vector3(left, bottom + h, lineZ));
                sprites.Add(new SplatSprite
                {
                    Texture = tex, Tint = new Color(0f, 0f, 0f, 0.42f), Flat = true,
                    Origin = mirror ? br : bl, U = mirror ? bl - br : br - bl, V = tl - bl,
                    // 路面は大きな粒でできていて、粒の中心が影より手前にある物も多い。影の奥行きで差し込むと、
                    // その粒に上から塗りつぶされる。影は路面より後に描きたいので、手前へずらして差し込む
                    Position = new Vector3(0f, 0f, Mathf.Min(bl.z, tl.z) - ShadowLift),
                });
            }
            else if (!air)
            {
                sprites.Add(new SplatSprite
                {
                    Texture = SoftBlob(), Tint = new Color(0f, 0f, 0f, 0.3f),
                    Position = new Vector3(Body.X, Body.Y + lip - 0.02f, lineZ + 0.01f), Size = new Vector2(w * 0.6f, 0.045f),
                });
            }
            // 当たり判定の上端は、見た目の上端より 1〜2cm 高く出る（升目の刻みと、ふちの粒のにじみ）。そのぶん体を下げ、
            // 塀の手前の面より少し奥に立たせる。こうすると、塀のふちが足の先を隠して、乗っているように見える
            // 動きが切り替わった直後は、前の動きの最後の絵と短く重ねる。前半は前の絵の上に新しい絵が現れ、後半は新しい絵の下で
            // 前の絵が消える。どちらかが必ず不透明なので、体が透けない
            // その場の光。木陰では、塀の上と同じ割合で暗くする（舞台ごとに測った表を引く）
            float lit = _lane.LightAt(Body.X);
            var size = new Vector2(mirror ? -w : w, h);
            var foot = new Vector2(left + w * 0.5f, bottom);
            // 垂らしたしっぽが塀の上端より下に写っているコマは、塀より手前に描く（奥に描くと、しっぽが塀に隠れる）
            bool front = frame >= clip.Meta.front_from && frame < clip.Meta.front_from + clip.Meta.front_count;
            // 板を、塀の手前の面より奥（ふだん）か、手前（front）に立てる。手前に立てるときは、奥に立てたときと画面の同じ所に
            // 同じ大きさで写るように、目の位置を中心に縮めて寄せる。こうすると、奥と手前を入れ替えても絵が動かない
            Vector3 Stand(Vector2 p, float back, bool near)
            {
                var q = new Vector3(p.x, p.y - FootSink, lineZ + FootBack + back);
                Vector3 eye = CameraPosition;
                return near ? eye + (q - eye) * ((lineZ - FrontGap + back - eye.z) / (q.z - eye.z)) : q;
            }
            SplatSprite Board(Texture2D texture, Vector2 at, Vector2 boardSize, float alpha, float back, bool near)
            {
                var tint = new Color(lit, lit, lit, alpha);
                if (!near) return new SplatSprite { Texture = texture, Tint = tint, Size = boardSize, Position = Stand(at, back, false) };
                var corner = Stand(at - new Vector2(boardSize.x * 0.5f, 0f), back, true);
                return new SplatSprite
                {
                    Texture = texture, Tint = tint, Flat = true, Origin = corner, Position = new Vector3(0f, 0f, corner.z),
                    U = Stand(at + new Vector2(boardSize.x * 0.5f, 0f), back, true) - corner,
                    V = Stand(at + new Vector2(-boardSize.x * 0.5f, boardSize.y), back, true) - corner,
                };
            }
            bool changed = false, carry = false;
            float poseSeconds = PoseSeconds;
            if ((Motion.Clip != _shown || size.x * _shownSize.x < 0f) && _shownTex != null)
            {
                _fadeTex = _shownTex;
                _fadeOffset = _shownOffset;
                _fadeSize = _shownSize;
                _fadeAt = _shownAt;
                _fadeFront = _shownFront;
                _fadeStart = Time;
                bool Sitting(CatClip c) => c == CatClip.Sit || c == CatClip.Rise || c == CatClip.Wash || c == CatClip.Poke;
                // 体の点がない絵（寝そべる、寝る、空中）との間は、短く重ねて溶かす
                _fadeSeconds = Motion.Clip == CatClip.LieRise || (_shown == CatClip.LieDown && Sitting(Motion.Clip)) ? TailDissolve : Dissolve;
                // 足が着いたまま切り替わるときは、前の絵をその場に残す（着いた足は動かない）。跳ぶ・落ちるへの切り替えは、
                // 体ごと動くので、前の絵も体に付いていかせる。段を使う動き（降りる、跳び乗るなど）は、歩きながら始まり、
                // 歩きながら終わる。前の絵をその場に残すと、進んだ分だけ二重に見えるので、これも体に付いていかせる
                bool Carried(CatClip c) => c == CatClip.Air || c == CatClip.Fall || c == CatClip.JumpUp || c == CatClip.JumpDown
                    || c == CatClip.JumpOver || c == CatClip.Scramble || c == CatClip.Slip;
                _fadeStays = !Carried(_shown) && !Carried(Motion.Clip);
                // 跳んでいる途中で角をつかんだときは、跳ぶ絵をその場に残す。体の位置は、つかんだ瞬間にぶら下がる位置へ移るので、
                // 付いていかせると、跳ぶ絵が一緒に跳ねて2匹に見える
                bool flying = _shown == CatClip.Air || _shown == CatClip.Fall;
                if (flying && (Motion.Clip == CatClip.Scramble || Motion.Clip == CatClip.Slip)) _fadeStays = true;
                // 歩きと、止まっている間の絵は、同じ姿勢に合わせてある（tools/pose_fit.py）。重ねると、頭やしっぽの数mm の
                // 違いが二重に見えるので、重ねずに入れ替える
                bool Standing(CatClip c) => c == CatClip.Walk || c == CatClip.Idle;
                bool still = Standing(_shown) && Standing(Motion.Clip) && size.x * _shownSize.x > 0f;
                if (still) _fadeStart = -1f;
                // 寝そべる絵の最後のコマと、寝そべっている絵の始めのコマは、同じ絵
                if (_shown == CatClip.LieDown && Motion.Clip == CatClip.Lie) _fadeStart = -1f;
                // 丸まる絵は寝そべっている絵の最初のコマから始まり、寝ている絵は丸まる絵の最後のコマから始まる
                if ((_shown == CatClip.Lie && Motion.Clip == CatClip.Curl) || (_shown == CatClip.Curl && Motion.Clip == CatClip.Sleep)) _fadeStart = -1f;
                // 立つ絵（伸びをして立つ、寝そべった姿から立つ）の最後のコマは、歩きの絵そのもの（tools/wake_walk.py）
                if ((_shown == CatClip.Stretch || _shown == CatClip.LieRise) && Motion.Clip == CatClip.Walk) _fadeStart = -1f;
                changed = _fadeStart >= 0f || still;
                carry = !_fadeStays;
                if (Motion.Clip == CatClip.Turn || Motion.Clip == CatClip.Hiss) poseSeconds = PoseTurnSeconds;
                else if (Carried(Motion.Clip)) poseSeconds = PoseJumpSeconds;
                else if (_shown == CatClip.Scramble) poseSeconds = PoseClimbSeconds;
            }
            // 体の各部の位置が分かっている絵どうしなら、重ねて溶かす代わりに、前の姿勢から次の姿勢へ形ごと動かす
            bool posing = Pose.Next(clip, frame, tex, foot, size, new Vector2(Body.X, Body.Y), Time, changed, carry, poseSeconds);
            if (posing) _fadeStart = -1f;
            _shown = Motion.Clip;
            _shownFront = front;
            _shownTex = tex;
            _shownOffset = foot - new Vector2(Body.X, Body.Y);
            _shownSize = size;
            _shownAt = foot;
            float fade = _fadeStart >= 0f ? (Time - _fadeStart) / _fadeSeconds : 1f;
            var placed = new Placed { Clip = Motion.Clip, Frame = frame, Texture = tex, At = foot, Size = size, Alpha = Mathf.Clamp01(2f * fade) };
            if (fade < 1f)
            {
                Vector2 at = _fadeStays ? _fadeAt : new Vector2(Body.X, Body.Y) + _fadeOffset;
                placed.Under = _fadeTex;
                placed.UnderAt = at;
                placed.UnderSize = _fadeSize;
                placed.UnderAlpha = Mathf.Clamp01(2f - 2f * fade);
                sprites.Add(Board(_fadeTex, at, _fadeSize, placed.UnderAlpha, 0.001f, _fadeFront));
            }
            Last = placed;
            if (posing) Pose.Sprites(sprites, (p, under) => Stand(p, under ? 0.001f : 0f, under ? _fadeFront : front), lit);
            else sprites.Add(Board(tex, foot, size, placed.Alpha, 0f, front));
            Butterfly.Sprites(sprites, _s.ToSun, lit);
            Hunt?.Sprites(sprites, _lane, Body, Motion);
            if (_stuckShown > 0.01f)
            {
                // 「これ以上行けない」印。鼻先の少し先、頭の高さに、ネコより手前に出す。景色を隠さない大きさと濃さにする
                float mark = 0.11f * (0.8f + 0.2f * _stuckShown);
                sprites.Add(new SplatSprite
                {
                    Texture = StopIcon(), Tint = new Color(1f, 1f, 1f, 0.8f * _stuckShown), Size = new Vector2(mark, mark),
                    Position = new Vector3(Body.X + _stuckSide * 0.40f, Body.Y + 0.20f, lineZ - 0.02f),
                });
            }
            sprites.Sort(first, sprites.Count - first, Comparer<SplatSprite>.Create((p, q) => q.Position.z.CompareTo(p.Position.z)));
        }

        /// <summary>「これ以上行けない」印。輪に斜めの線（通行止めの形）。色でなく形で伝える。</summary>
        Texture2D StopIcon()
        {
            if (_stop != null) return _stop;
            const int n = 128;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false, true) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    float u = (x + 0.5f) / n * 2f - 1f, v = (y + 0.5f) / n * 2f - 1f, r = Mathf.Sqrt(u * u + v * v);
                    float edge = n * 0.5f;
                    float disc = Mathf.Clamp01((0.98f - r) * edge);
                    float ring = Mathf.Clamp01((0.13f - Mathf.Abs(r - 0.78f)) * edge);
                    float slash = Mathf.Clamp01((0.13f - Mathf.Abs(u + v) * 0.7071f) * edge) * Mathf.Clamp01((0.78f - r) * edge);
                    float white = Mathf.Max(ring, slash);
                    // 白い印の外側に暗いふちを付ける。明るい空の前でも、暗い木の前でも読める
                    float a = Mathf.Max(white, disc * 0.28f);
                    byte c = (byte)(white * 255f);
                    px[y * n + x] = new Color32(c, c, c, (byte)(a * 255f));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false);
            return _stop = tex;
        }

        /// <summary>ふちがぼけた丸。足元を暗くするのに使う。</summary>
        Texture2D SoftBlob()
        {
            if (_blob != null) return _blob;
            const int n = 32;
            _blob = new Texture2D(n, n, TextureFormat.RGBA32, false, true)
            {
                filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave,
            };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                    float a = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(a * a * 255f));
                }
            }
            _blob.SetPixels32(px);
            _blob.Apply(false);
            return _blob;
        }

        public static Vector3 SunDirection(float azimuthDeg, float elevationDeg)
        {
            float az = azimuthDeg * Mathf.Deg2Rad, el = elevationDeg * Mathf.Deg2Rad;
            return new Vector3(Mathf.Cos(el) * Mathf.Sin(az), Mathf.Sin(el), Mathf.Cos(el) * Mathf.Cos(az));
        }
    }
}
