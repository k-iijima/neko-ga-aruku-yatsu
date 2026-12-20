using System;

namespace Window.Core
{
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

        float _peak;

        public CatBody(TerrainGrid terrain, float x, float y)
        {
            X = x;
            Y = terrain.GroundBelow(x, y);
            Grounded = true;
            _peak = Y;
        }

        /// <param name="targetSpeed">進みたい速さ。</param>
        /// <param name="jumpSpeed">0 より大きければ、地面にいるときにその上向きの速さで跳ぶ。</param>
        public void Step(TerrainGrid terrain, float dt, float targetSpeed, float jumpSpeed)
        {
            JustJumped = JustLanded = false;
            float accel = (Grounded ? GroundAccel : AirAccel) * dt;
            Vx += Math.Max(-accel, Math.Min(accel, targetSpeed - Vx));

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
                // 足の下が空いたら落ち始める
                if (t.SolidBox(X - half, Y - 0.03f, X + half, Y)) return;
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
