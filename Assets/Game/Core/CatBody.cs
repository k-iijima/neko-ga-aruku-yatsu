using System;

namespace Window.Core
{
    public enum CatManeuver
    {
        None, JumpUp, JumpDown, JumpOver,
        /// <summary>高い面に前足を掛けて、よじ登る。</summary>
        Scramble,
        /// <summary>高い面に跳びつくが届かず、元の所に落ちる。</summary>
        Slip,
    }

    /// <summary>
    /// 決まった動き（高い所へ跳び乗る、低い所へ降りる）のあいだに体が通る道。実物の動きの動画から取る。
    /// 始点を (0,0)、終点を (1,1) とした割合で持ち、実際の高さと距離に合わせて伸び縮みさせる。
    /// 絵の姿勢と体の位置が同じ動画から来るので、踏み切り、空中、着地の姿勢が位置とずれない。
    /// </summary>
    public sealed class CatPath
    {
        /// <summary>元の動きの長さ（秒）と、そのとき体が動いた距離（m。上と前が正）。</summary>
        public float Duration, NaturalDx, NaturalDy;
        /// <summary>
        /// 元の動きで、体が空中にいる間の下向きの加速度（m/s²）。現実なら重力と同じ 9.8 になる。生成した動画はゆっくりに
        /// 作られがちで、2 前後しかない。0 なら分からない。
        /// </summary>
        public float AirAccel;
        /// <summary>
        /// いちばん下の足が面を離れている間（進み具合で、いつからいつまで）。その前後は足が着いていて、体は元の動きの
        /// とおりにしか動かさない（引き伸ばすと、着いている足がすべる）。
        /// </summary>
        public float AirFrom, AirTo = 1f;
        /// <summary>時間を等分した各点での、横と縦の進み具合。</summary>
        public float[] U, V;
        /// <summary>
        /// 始点と終点を結ぶ線から、体がどれだけ上にあるか（m）。同じ高さへ跳び越す動きで使う。始点と終点の高さの差が
        /// ほとんどないので、高さを差の割合（V）では表せない。null なら使わない。
        /// </summary>
        public float[] Lift;
        /// <summary>
        /// よじ登る動きで、登った後に立つ所（面の角から、体の真ん中まで。m）。動画の中でネコが立った所から取る。
        /// 0 なら決まっていない。
        /// </summary>
        public float LandIn;
        /// <summary>
        /// 段を使う動きで、動きを始める所（段の縦の面から、体の真ん中まで。m）。動画の中でネコが立っていた所から取る。
        /// ここから始めると、前足が動画と同じように面に掛かる。0 なら決まっていない。
        /// </summary>
        public float Standoff;
        /// <summary>
        /// U が、体の横位置そのもの（始点 0、終点 1）。絵を場面の点に固定して置く動きで、絵の体の真ん中が実際に通る所を
        /// 書いてある。足が着いている間と空中とで分けて距離を足すことはしない。
        /// </summary>
        public bool Exact;
        /// <summary>
        /// よじ登る・届かずに落ちる動きで、前足が面の角に掛かる所（進み具合 0〜1）。空中で角をつかんだときは、
        /// 動きをここから始める。
        /// </summary>
        public float CatchAt;
        /// <summary>
        /// 進む入力があっても、ここまでは動きを終えない（進み具合 0〜1）。体の位置が決まるのが、前足だけ着いて後ろ足がまだ
        /// 空中にある時なら、足がそろう所を入れる。0 なら、体の位置が決まったらすぐ歩き出せる。
        /// </summary>
        public float StandFrom;

        public float LiftAt(float progress)
        {
            if (Lift == null || Lift.Length < 2) return 0f;
            float f = Math.Max(0f, Math.Min(1f, progress)) * (Lift.Length - 1);
            int i = Math.Min(Lift.Length - 2, (int)f);
            return Lift[i] + (Lift[i + 1] - Lift[i]) * (f - i);
        }

        public void Sample(float progress, out float u, out float v)
        {
            float f = Math.Max(0f, Math.Min(1f, progress)) * (U.Length - 1);
            int i = Math.Min(U.Length - 2, (int)f);
            float k = f - i;
            u = U[i] + (U[i + 1] - U[i]) * k;
            v = V[i] + (V[i + 1] - V[i]) * k;
        }
    }

    /// <summary>
    /// ネコの体。当たり判定の升目の上で、歩く、跳ぶ、落ちる、着地する、狭い所をくぐる。
    /// 位置は足元の真ん中。単位は m と秒。重力は現実と同じ値。
    /// </summary>
    public sealed class CatBody
    {
        public const float Gravity = 9.8f;
        public const float Width = 0.45f;
        public const float Height = 0.30f;
        public const float CrouchHeight = 0.16f;     // 体を低くしてくぐれる高さ
        public const float StepUp = 0.12f;           // またいで上がれる段差
        public const float GroundAccel = 12f;
        public const float AirAccel = 2f;
        public const float MaxOvershoot = 0.05f;     // 跳び乗るとき、着く面より上へ行きすぎてよい高さ（m）。高いと、前足が空を切って見える
        public const float MinPathScale = 0.45f;     // 決まった動きを、元の長さのここまで縮めてよい。構えと着地は筋肉の動きで、重力では決まらない
        public const float MaxPathScale = 1.2f;
        public const float ForeAt = 0.14f;           // 体の真ん中から、前足の着く所まで（m）
        public const float HindAt = 0.15f;           // 体の真ん中から、後ろ足の着く所まで（m）
        public const float PawReach = 0.40f;         // 足元が面の上端にこれだけ足りなくても、前足は角に届く（m）
        public const float MinHang = 0.5f;           // これより低い段には、ぶら下がらない（後ろ足が下の面に届く）
        public const float PawAhead = 0.16f;         // 跳んでいる間、伸ばした前足は、体の前の端よりこれだけ先にある（m）

        public float X { get; private set; }
        public float Y { get; private set; }
        public float Vx { get; private set; }
        public float Vy { get; private set; }
        public bool Grounded { get; private set; }
        /// <summary>立ったままでは通れず、体を低くしている。</summary>
        public bool Squeezing { get; private set; }
        /// <summary>前がふさがって進めない。</summary>
        public bool Blocked { get; private set; }
        /// <summary>地面を離れてからの秒数。</summary>
        public float AirTime { get; private set; }
        /// <summary>この一歩で跳んだ、着地した。</summary>
        public bool JustJumped { get; private set; }
        public bool JustLanded { get; private set; }
        /// <summary>直前の着地で、いちばん高かった所から落ちた高さ。</summary>
        public float LastDrop { get; private set; }
        /// <summary>直前の踏み切りの上向きの速さ。</summary>
        public float LastJumpSpeed { get; private set; }
        /// <summary>決まった動きの最中か。その種類と、進み具合（0〜1）。</summary>
        public CatManeuver Maneuver { get; private set; }
        public float ManeuverProgress { get; private set; }
        /// <summary>今の決まった動きに掛ける秒数。</summary>
        public float ManeuverSeconds => _pathSeconds;
        /// <summary>今の決まった動きの、始めと終わりの面の高さ。</summary>
        public float ManeuverFromY => _fromY;
        public float ManeuverToY => _toY;
        public float ManeuverFromX => _fromX;
        public float ManeuverToX => _toX;
        /// <summary>今の決まった動きの向き。右が 1、左が -1。</summary>
        public int ManeuverSide => _side;
        /// <summary>よじ登る・届かずに落ちる動きで、前足を掛ける面の角。</summary>
        public float ManeuverEdgeX { get; private set; }
        public float ManeuverEdgeY { get; private set; }
        /// <summary>
        /// 空中で、前足だけが足場の角に掛かって止まっている。体の当たり判定の一部が足場に掛かっただけでは、乗れたことに
        /// しない（前足だけで宙に立って見える）。よじ登るか、ずり落ちるかは CatPilot.Catch が決める。決めなければ、次の一歩で落ちる。
        /// </summary>
        public bool Hanging { get; private set; }
        /// <summary>つかんだ角と、向き。</summary>
        public int HangSide { get; private set; }
        public float HangEdgeX { get; private set; }
        public float HangEdgeY { get; private set; }
        /// <summary>体の前の端が、角を越えている距離（m）。面の横にぶつかってつかんだときは 0。</summary>
        public float HangOver { get; private set; }
        /// <summary>足元が、面の上端に足りない高さ（m）。上から掛かったときは 0。</summary>
        public float HangShort { get; private set; }
        /// <summary>上から掛かった（体の前の端が、足場の上にある）。そうでなければ、面の横に前足が届いてつかんだ。</summary>
        public bool HangFromAbove { get; private set; }

        float _peak;
        bool _started, _noCatch;
        CatPath _path;
        float _fromX, _fromY, _toX, _toY, _pathSeconds, _overshoot = 1f, _airU0, _airU1, _settle = 1f;
        int _side = 1;

        public CatBody(TerrainGrid terrain, float x, float y)
        {
            X = x;
            Y = terrain.GroundBelow(x, y);
            Grounded = true;
            _peak = Y;
        }

        /// <summary>
        /// 決まった動きを始める。地面にいるときだけ始められる。終点 (toX, toY) は、着地する足元の位置。
        /// かかる時間は、空中での体の加速度が重力と同じになるように決める。元の動きの加速度が a、高さを r 倍に伸ばすなら、
        /// 時間を √(r·a/g) 倍にすると、空中の加速度がちょうど g になる。
        /// </summary>
        public bool Begin(CatManeuver kind, CatPath path, float toX, float toY) => Begin(kind, path, toX, toY, toX >= X ? 1 : -1, toX, toY);

        /// <param name="side">動きの向き。終点が始点と同じ動き（届かずに落ちる）では、終点から向きが決まらない。</param>
        /// <param name="edgeX">前足を掛ける面の角（よじ登る、届かずに落ちる）。</param>
        public bool Begin(CatManeuver kind, CatPath path, float toX, float toY, int side, float edgeX, float edgeY)
        {
            if (!Grounded || Maneuver != CatManeuver.None) return false;
            Start(kind, path, X, Y, toX, toY, side, edgeX, edgeY);
            ManeuverProgress = 0f;
            _started = true;
            return true;
        }

        /// <summary>
        /// 空中で角をつかんだ所から、決まった動きを途中から始める。始点 (fromX, fromY) は、その動きが床から始まったとしたら
        /// ネコが立っていた所（絵を置く基準になる）。登る動きは、体の高さが今の高さに合う所から始める。
        /// </summary>
        public bool BeginHanging(CatManeuver kind, CatPath path, float fromX, float fromY, float toX, float toY)
        {
            if (!Hanging || Maneuver != CatManeuver.None) return false;
            Hanging = false;
            float y = Y;
            Start(kind, path, fromX, fromY, toX, toY, HangSide, HangEdgeX, HangEdgeY);
            // 面の横にぶつかってつかんだときは、ぶら下がる所から始める。上から掛かったときは、体がもう面の高さにあるので、
            // 体の高さが合う所（体を引き上げ終わる頃）から始める
            float p = path.CatchAt;
            if (toY - fromY > StepUp && HangFromAbove)
            {
                for (; p < 0.97f; p += 0.01f)
                {
                    path.Sample(p, out _, out float v);
                    if (fromY + (toY - fromY) * v + path.LiftAt(p) >= y - 0.02f) break;
                }
            }
            ManeuverProgress = p;
            Vx = Vy = 0f;
            return true;
        }

        /// <summary>つかんだ角を離して落ちる。着地するまで、もうつかまない。</summary>
        public void Release()
        {
            if (!Hanging) return;
            Hanging = false;
            _noCatch = true;
            float clear = Width * 0.5f + 0.005f;
            if ((HangEdgeX - X) * HangSide < clear) X = HangEdgeX - HangSide * clear;
            Vx = 0f;
        }

        void Start(CatManeuver kind, CatPath path, float fromX, float fromY, float toX, float toY, int side, float edgeX, float edgeY)
        {
            ManeuverEdgeX = edgeX;
            ManeuverEdgeY = edgeY;
            Maneuver = kind;
            _path = path;
            _fromX = fromX;
            _fromY = fromY;
            _toX = toX;
            _toY = toY;
            _side = side;                   // 左へ動くときは、同じ道を左右反転して使う
            // 元の動きは、終点より少し高い所を通ってから下りて着く。高さを引き伸ばすと、その「行きすぎ」も一緒に
            // 伸びて、塀のはるか上を通ってしまう。行きすぎは MaxOvershoot までに抑える
            float peak = 1f;
            foreach (float v in path.V) peak = Math.Max(peak, v);
            float over = (peak - 1f) * Math.Abs(toY - fromY);
            _overshoot = over > MaxOvershoot ? MaxOvershoot / over : 1f;
            // 空中で体が上下する幅が、元の動きの何倍になるか。山なりに跳ぶ動きは、いちばん高い所までの高さで比べる
            float reach = Math.Abs(toY - fromY) * (1f + (peak - 1f) * _overshoot);
            float natural = Math.Abs(path.NaturalDy) * peak;
            float ratio = natural > 0.01f && path.Lift == null ? reach / natural : 1f;
            // 加速度が分からない動きは、元の長さのまま使い、高いときだけ少し延ばす
            float scale = path.AirAccel > 0f
                ? Math.Max(MinPathScale, Math.Min(MaxPathScale, (float)Math.Sqrt(ratio * path.AirAccel / Gravity)))
                : Math.Max(1f, Math.Min(MaxPathScale, (float)Math.Sqrt(ratio)));
            _pathSeconds = path.Duration * scale;
            path.Sample(path.AirFrom, out _airU0, out _);
            path.Sample(path.AirTo, out _airU1, out _);
            // 動きの終わりの、体がもう動かない所（着地して立っているだけの所）。進みたい入力があれば、ここで動きを終えて歩き出す
            int n = path.U.Length, settle = n - 1;
            while (settle > 0 && Math.Abs(path.U[settle - 1] - path.U[n - 1]) < 0.01f && Math.Abs(path.V[settle - 1] - path.V[n - 1]) < 0.01f
                && Math.Abs(path.LiftAt((settle - 1) / (float)(n - 1))) < 0.005f) settle--;
            _settle = Math.Max(Math.Max(path.AirTo, path.StandFrom), settle / (float)(n - 1));
            Grounded = false;
            Squeezing = false;
        }

        /// <summary>今の決まった動きを、rate 倍の速さで進める（獲物へ跳びつくとき）。</summary>
        public void Hasten(float rate) => _pathSeconds /= Math.Max(0.1f, rate);

        /// <summary>
        /// 決まった動きを、足がまだ面に着いている最初の間だけ取りやめる。歩み寄りの途中で、人が跳ぶと決めたときに使う。
        /// 足が離れた後は、取りやめられない。
        /// </summary>
        public bool Cancel()
        {
            if (Maneuver == CatManeuver.None || ManeuverProgress >= _path.AirFrom) return false;
            Maneuver = CatManeuver.None;
            Grounded = true;
            Y = _fromY;
            Vy = 0f;
            AirTime = 0f;
            _peak = Y;
            return true;
        }

        /// <summary>地面から、横向きの速さも付けて跳ぶ（切れ目を跳び越すとき）。</summary>
        public bool Leap(float vx, float vy)
        {
            if (!Grounded || Maneuver != CatManeuver.None) return false;
            Vx = vx;
            Vy = vy;
            Grounded = false;
            _started = true;
            LastJumpSpeed = vy;
            AirTime = 0f;
            _peak = Y;
            return true;
        }

        /// <param name="targetSpeed">進みたい速さ。</param>
        /// <param name="jumpSpeed">0 より大きければ、地面にいるときにその上向きの速さで跳ぶ。</param>
        public void Step(TerrainGrid terrain, float dt, float targetSpeed, float jumpSpeed)
        {
            // Begin や Leap で始めた動きは、次の一歩で「跳んだ」と知らせる
            JustJumped = _started;
            _started = false;
            JustLanded = false;
            if (Hanging) Release();          // つかんだ後、よじ登るとも落ちるとも決めてもらえなかった
            if (Grounded) _noCatch = false;
            if (Maneuver != CatManeuver.None)
            {
                ManeuverProgress += dt / _pathSeconds;
                _path.Sample(ManeuverProgress, out float u, out float v);
                if (v > 1f) v = 1f + (v - 1f) * _overshoot;
                // 横は、足が着いている間は元の動きのとおりに進め、元の動きより遠くへ行く分は、空中にいる間に足す
                float extra = Math.Abs(_toX - _fromX) - _path.NaturalDx;
                float inAir = _airU1 - _airU0 > 1e-4f ? Math.Max(0f, Math.Min(1f, (u - _airU0) / (_airU1 - _airU0))) : u;
                float nx = _path.Exact ? _fromX + (_toX - _fromX) * u : _fromX + _side * (_path.NaturalDx * u + extra * inAir);
                float ny = _fromY + (_toY - _fromY) * v + _path.LiftAt(ManeuverProgress);
                Vx = (nx - X) / dt;
                Vy = (ny - Y) / dt;
                X = nx;
                Y = ny;
                AirTime += dt;
                if (ManeuverProgress < 1f && !(ManeuverProgress >= _settle && Math.Abs(targetSpeed) > 0.01f)) return;
                X = _toX;
                Y = _toY;
                Vy = 0f;
                Vx = targetSpeed >= 0f ? Math.Max(0f, Math.Min(targetSpeed, Vx)) : Math.Min(0f, Math.Max(targetSpeed, Vx));
                Maneuver = CatManeuver.None;
                Grounded = true;
                JustLanded = true;
                LastDrop = 0f;      // 自分で降りたので、落ちた扱いにしない
                AirTime = 0f;
                _peak = Y;
                return;
            }
            float accel = (Grounded ? GroundAccel : AirAccel) * dt;
            // 空中では、勢いを保つ。同じ向きへ進みたいのに今のほうが速いときは、遅くしない（跳んだ距離が、押し方で縮まない）
            bool coasting = !Grounded && Vx * targetSpeed >= 0f && Math.Abs(targetSpeed) < Math.Abs(Vx);
            if (!coasting) Vx += Math.Max(-accel, Math.Min(accel, targetSpeed - Vx));

            if (jumpSpeed > 0f && Grounded)
            {
                Vy = jumpSpeed;
                Grounded = false;
                JustJumped = true;
                LastJumpSpeed = jumpSpeed;
                AirTime = 0f;
                _peak = Y;
            }
            if (!Grounded) Vy -= Gravity * dt;

            MoveX(terrain, Vx * dt);
            if (!Hanging) MoveY(terrain, Vy * dt);

            if (Grounded) AirTime = 0f;
            else AirTime += dt;
        }

        void MoveX(TerrainGrid t, float dx)
        {
            Blocked = false;
            float half = Width * 0.5f, nx = X + dx;
            float height = Squeezing ? CrouchHeight : Height;
            // 跳んでいる間は、伸ばした前足が面に届いた所でつかむ（体がぶつかるまで待つと、前足が面の中に入って見える）
            if (!Grounded && !_noCatch && dx != 0f && CatchFace(t, dx > 0f ? 1 : -1, nx + (dx > 0f ? PawAhead : -PawAhead))) return;
            if (!t.SolidBox(nx - half, Y + 0.01f, nx + half, Y + height))
            {
                X = nx;
                // 低くしていた体は、立てる所に出たら起こす
                if (Squeezing && !t.SolidBox(X - half, Y + 0.01f, X + half, Y + Height)) Squeezing = false;
                return;
            }
            if (Grounded)
            {
                // 小さな段差はまたぐ
                for (float up = t.Cell; up <= StepUp + 1e-4f; up += t.Cell)
                {
                    if (t.SolidBox(nx - half, Y + up + 0.01f, nx + half, Y + up + height)) continue;
                    // 通れるいちばん小さい高さだけ上がる。体の真ん中の下の地面に合わせると、段の端をまたいでいるときに
                    // 低いほうの面まで一気に下がってしまう
                    X = nx;
                    Y += up;
                    return;
                }
                // 立ったままでは通れなくても、体を低くすれば通れる
                if (!Squeezing && !t.SolidBox(nx - half, Y + 0.01f, nx + half, Y + CrouchHeight))
                {
                    Squeezing = true;
                    X = nx;
                    return;
                }
            }
            Blocked = true;
            Vx = 0f;
        }

        /// <summary>空中で面の横にぶつかった。上端が前足の届く高さにあり、下が深ければ、角をつかむ。</summary>
        bool CatchFace(TerrainGrid t, int side, float nx)
        {
            float half = Width * 0.5f, probe = nx + side * half;
            float top = t.GroundBelow(probe, Y + PawReach + 0.02f);
            float miss = top - Y;
            if (miss <= 0.01f || miss > PawReach || t.Solid(probe, top + 0.03f)) return false;
            // 面の位置。前足の先は面より奥まで届いていることがあるので、体の前の端から先へ探す
            float edge = float.NaN;
            for (float x = X + side * half; float.IsNaN(edge); x += side * t.Cell * 0.5f)
            {
                bool last = (probe - x) * side <= 0f;
                if (last) x = probe;                    // 刻みの間に落ちないよう、前足の先そのものも見る
                if (t.Solid(x, top - 0.01f))
                {
                    float col = (float)Math.Floor((x - t.OriginX) / t.Cell);
                    edge = t.OriginX + (side > 0 ? col : col + 1f) * t.Cell;
                }
                if (last) break;
            }
            if (float.IsNaN(edge) || top - t.GroundBelow(X, Y + 0.05f) < MinHang) return false;
            Hang(side, edge, top, 0f, miss, false);
            return true;
        }

        void Hang(int side, float edgeX, float edgeY, float over, float miss, bool fromAbove)
        {
            Hanging = true;
            HangFromAbove = fromAbove;
            HangSide = side;
            HangEdgeX = edgeX;
            HangEdgeY = edgeY;
            HangOver = over;
            HangShort = miss;
            Vx = Vy = 0f;
            Blocked = false;
        }

        void MoveY(TerrainGrid t, float dy)
        {
            float half = Width * 0.5f;
            if (Grounded)
            {
                // 足の下が空いたら落ち始める。ただし、またげる高さの下りは、落ちずにそのまま足を下ろす
                if (t.SolidBox(X - half, Y - 0.03f, X + half, Y)) return;
                float below = Math.Max(Math.Max(t.GroundBelow(X - half + 0.01f, Y), t.GroundBelow(X + half - 0.01f, Y)), t.GroundBelow(X, Y));
                if (Y - below <= StepUp)
                {
                    Y = below;
                    return;
                }
                Grounded = false;
                _peak = Y;
                AirTime = 0f;
                return;
            }
            float ny = Y + dy;
            float height = Squeezing ? CrouchHeight : Height;
            if (dy > 0f)
            {
                if (t.SolidBox(X - half, ny + 0.01f, X + half, ny + height)) Vy = 0f;   // 頭を打った
                else Y = ny;
                _peak = Math.Max(_peak, Y);
                return;
            }
            if (!t.SolidBox(X - half, ny, X + half, ny + height))
            {
                Y = ny;
                return;
            }
            // 着地。足を、当たった面の上にそろえる
            float top = Math.Max(Math.Max(t.GroundBelow(X - half + 0.01f, Y), t.GroundBelow(X + half - 0.01f, Y)), t.GroundBelow(X, Y));
            // 前へ跳んできて、体の前の端だけが足場に掛かった（後ろ足の下に足場がない）。乗れたことにしない。
            // 下が深ければ、前足で角をつかむ。低い段なら、段の手前へ下がって、下の面に降りる
            int side = Vx > 0.05f ? 1 : Vx < -0.05f ? -1 : 0;
            if (side != 0 && !_noCatch && top - t.GroundBelow(X + side * (half - 0.01f), Y) <= StepUp && top - t.GroundBelow(X - side * HindAt, Y) > StepUp)
            {
                float edge = X + side * half;
                for (float d = 0.01f; d <= Width; d += t.Cell * 0.5f)
                {
                    float x = X + side * (half - d);
                    if (top - t.GroundBelow(x, Y) <= StepUp) continue;
                    float col = (float)Math.Floor((x - t.OriginX) / t.Cell);
                    edge = t.OriginX + (side > 0 ? col + 1f : col) * t.Cell;
                    break;
                }
                if (top - t.GroundBelow(edge - side * 0.03f, top - 0.01f) >= MinHang)
                {
                    Hang(side, edge, top, (X + side * half - edge) * side, 0f, true);
                    Y = Math.Max(Y, top);
                    return;
                }
                X = edge - side * (half + 0.005f);
                Vx = 0f;
                return;
            }
            // 逆に、体の後ろの端だけが、跳んできた足場に残っている（前足の下にも後ろ足の下にも足場がない）。これも乗れた
            // ことにしない。足場から離れて、そのまま落ちる
            if (side != 0 && top - t.GroundBelow(X - side * (half - 0.01f), Y) <= StepUp && top - t.GroundBelow(X - side * HindAt, Y) > StepUp
                && top - t.GroundBelow(X + side * ForeAt, Y) > StepUp)
            {
                for (float d = 0.01f; d <= Width; d += t.Cell * 0.5f)
                {
                    float x = X - side * (half - d);
                    if (top - t.GroundBelow(x, Y) <= StepUp) continue;
                    float col = (float)Math.Floor((x - t.OriginX) / t.Cell);
                    X = t.OriginX + (side > 0 ? col : col + 1f) * t.Cell + side * (half + 0.005f);
                    break;
                }
                return;
            }
            Y = top;
            Vy = 0f;
            Grounded = true;
            JustLanded = true;
            LastDrop = _peak - Y;
        }
    }
}
