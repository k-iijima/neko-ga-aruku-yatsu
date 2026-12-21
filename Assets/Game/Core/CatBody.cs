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

        float _peak;
        bool _started;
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
            ManeuverEdgeX = edgeX;
            ManeuverEdgeY = edgeY;
            Maneuver = kind;
            _path = path;
            _fromX = X;
            _fromY = Y;
            _toX = toX;
            _toY = toY;
            _side = side;                   // 左へ動くときは、同じ道を左右反転して使う
            // 元の動きは、終点より少し高い所を通ってから下りて着く。高さを引き伸ばすと、その「行きすぎ」も一緒に
            // 伸びて、塀のはるか上を通ってしまう。行きすぎは MaxOvershoot までに抑える
            float peak = 1f;
            foreach (float v in path.V) peak = Math.Max(peak, v);
            float over = (peak - 1f) * Math.Abs(toY - Y);
            _overshoot = over > MaxOvershoot ? MaxOvershoot / over : 1f;
            // 空中で体が上下する幅が、元の動きの何倍になるか。山なりに跳ぶ動きは、いちばん高い所までの高さで比べる
            float reach = Math.Abs(toY - Y) * (1f + (peak - 1f) * _overshoot);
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
            _settle = Math.Max(path.AirTo, settle / (float)(n - 1));
            ManeuverProgress = 0f;
            Grounded = false;
            Squeezing = false;
            _started = true;
            return true;
        }

        /// <summary>
        /// 始めたばかりの決まった動きを、途中（足が着いている間の進み具合）から始める。動きの頭の「歩いてきて止まる」所を
        /// 飛ばすのに使う。体は今の位置から動き出し、終点は変わらない。
        /// </summary>
        public void Skip(float progress)
        {
            if (Maneuver == CatManeuver.None || ManeuverProgress > 0f || progress >= _path.AirFrom) return;
            _path.Sample(progress, out float u, out _);
            _fromX = X - _side * _path.NaturalDx * u;
            ManeuverProgress = progress;
        }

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
            if (Maneuver != CatManeuver.None)
            {
                ManeuverProgress += dt / _pathSeconds;
                _path.Sample(ManeuverProgress, out float u, out float v);
                if (v > 1f) v = 1f + (v - 1f) * _overshoot;
                // 横は、足が着いている間は元の動きのとおりに進め、元の動きより遠くへ行く分は、空中にいる間に足す
                float extra = Math.Abs(_toX - _fromX) - _path.NaturalDx;
                float inAir = _airU1 - _airU0 > 1e-4f ? Math.Max(0f, Math.Min(1f, (u - _airU0) / (_airU1 - _airU0))) : u;
                float nx = _fromX + _side * (_path.NaturalDx * u + extra * inAir);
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
            MoveY(terrain, Vy * dt);

            if (Grounded) AirTime = 0f;
            else AirTime += dt;
        }

        void MoveX(TerrainGrid t, float dx)
        {
            Blocked = false;
            float half = Width * 0.5f, nx = X + dx;
            float height = Squeezing ? CrouchHeight : Height;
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
            Y = top;
            Vy = 0f;
            Grounded = true;
            JustLanded = true;
            LastDrop = _peak - Y;
        }
    }
}
