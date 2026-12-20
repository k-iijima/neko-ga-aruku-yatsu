using System;

namespace Window.Core
{
    public enum CatClip { Walk, Run, Air, Fall, Land, Squeeze }

    /// <summary>体の状態から、どの動きの何秒目を見せるかを決める。</summary>
    public sealed class CatMotion
    {
        public const float RunAbove = 0.9f;          // これより速ければ走り（m/s）
        public const float HardLanding = 0.5f;       // これより高くから落ちたら、着地の動きを見せる（m）
        public const float LandSeconds = 0.7f;
        public const float FallAfter = 0.12f;        // 跳ばずに足場を失ってから、落下の動きに変えるまで（秒）

        /// <summary>
        /// 歩きと走りの絵を、等倍で回したときに体が進む速さ（m/s）。絵の中で、着いている足が後ろへ動く速さから決まる。
        /// 歩きと走りは、時間でなく進んだ距離で絵を進める。こうすると、着いた足が地面の上で止まって見える。
        /// </summary>
        public float WalkNaturalSpeed = 0.22f;
        public float RunNaturalSpeed = 0.59f;

        public CatClip Clip { get; private set; } = CatClip.Walk;
        /// <summary>
        /// くり返す動きでは絵の通しの秒数（歩きと走りは、進んだ距離を上の速さで割った値）、1回きりの動きでは 0〜1 の進み具合。
        /// </summary>
        public float Time { get; private set; }
        /// <summary>着地の動きの間は足が止まる。速さに掛ける倍率。</summary>
        public float SpeedScale => _land > 0f ? 0.15f : 1f;

        float _land;
        bool _jumped;
        float _lastX = float.NaN;

        public void Advance(CatBody body, float dt)
        {
            float moved = float.IsNaN(_lastX) ? 0f : Math.Abs(body.X - _lastX);
            _lastX = body.X;
            if (body.JustJumped) _jumped = true;
            if (body.JustLanded)
            {
                _jumped = false;
                if (body.LastDrop > HardLanding) _land = LandSeconds;
            }
            CatClip next;
            if (_land > 0f && body.Grounded)
            {
                next = CatClip.Land;
                _land -= dt;
            }
            else if (!body.Grounded)
            {
                // 跳んだ直後は跳ぶ動き。踏み切りと同じ高さへ戻る頃を過ぎても空中なら、落下の動きに変える
                float jumpAir = 2f * body.LastJumpSpeed / CatBody.Gravity;
                next = _jumped && body.AirTime < jumpAir * 1.05f ? CatClip.Air
                    : !_jumped && body.AirTime < FallAfter ? Clip
                    : CatClip.Fall;
            }
            else if (body.Squeezing) next = CatClip.Squeeze;
            else next = Math.Abs(body.Vx) > RunAbove ? CatClip.Run : CatClip.Walk;

            if (next != Clip)
            {
                Clip = next;
                Time = 0f;
            }
            switch (Clip)
            {
                case CatClip.Air:
                    Time = Math.Min(1f, body.AirTime / Math.Max(0.05f, 2f * body.LastJumpSpeed / CatBody.Gravity));
                    break;
                case CatClip.Land:
                    Time = 1f - Math.Max(0f, _land) / LandSeconds;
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

    /// <summary>入力の代わりに跳ぶ時を決める、確認用の操縦。前が壁なら、越えられる強さで跳ぶ。</summary>
    public static class CatPilot
    {
        public const float MaxJumpSpeed = 6.2f;      // 約 1.9m まで跳べる

        /// <summary>跳ぶなら上向きの速さ、跳ばないなら 0。</summary>
        public static float Decide(TerrainGrid terrain, CatBody body)
        {
            if (!body.Grounded) return 0f;
            float ahead = body.X + CatBody.Width * 0.5f + 0.25f;
            float wall = terrain.GroundBelow(ahead, body.Y + 2.2f) - body.Y;
            if (wall <= CatBody.StepUp) return 0f;
            // 体を低くすれば通れる隙間なら、跳ばずにくぐる
            if (!terrain.SolidBox(ahead - 0.1f, body.Y + 0.01f, ahead + 0.1f, body.Y + CatBody.CrouchHeight)) return 0f;
            float speed = (float)Math.Sqrt(2f * CatBody.Gravity * (wall + 0.2f));
            return speed <= MaxJumpSpeed ? speed : 0f;
        }
    }
}
