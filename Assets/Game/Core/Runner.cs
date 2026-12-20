using System;

namespace Window.Core
{
    /// <summary>走る線の上の忍者。今は跳ぶことだけができる。高さは線からの差（m）。</summary>
    public sealed class Runner
    {
        public const float Gravity = 22f;       // 仮: 手触りで決める値。現実の重力ではない
        public const float JumpSpeed = 8.5f;    // 仮

        public float Height { get; private set; }
        public float Distance { get; private set; }
        float _velocity;

        public bool Grounded => Height <= 0f && _velocity <= 0f;

        /// <summary>跳べたら true。空中では跳べない。</summary>
        public bool Jump()
        {
            if (!Grounded) return false;
            _velocity = JumpSpeed;
            return true;
        }

        public void Advance(float dt, float speedMps)
        {
            Distance += speedMps * dt;
            if (Grounded) return;
            _velocity -= Gravity * dt;
            Height = Math.Max(0f, Height + _velocity * dt);
            if (Height <= 0f) _velocity = 0f;
        }
    }
}
