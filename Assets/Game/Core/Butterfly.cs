using System;

namespace Window.Core
{
    /// <summary>
    /// 塀に来るモンシロチョウの、位置と羽の角度。ひらひらと飛んできて止まり、つつかれると少し跳ねて、最後は飛んで逃げる。
    /// つかまらない。ネコと当たり判定はなく、いつ来て、いつ逃げるかは呼ぶ側が決める。
    /// </summary>
    public sealed class Butterfly
    {
        public const float ComeSeconds = 3.2f;
        const float Beat = 11f;                  // 羽ばたき（1秒あたり）。モンシロチョウは 10回前後
        const float GoneAfter = 3.6f;            // 逃げ始めてから、いなくなるまで（秒）
        const float LowSeconds = 0.55f;          // 逃げるとき、最初に低い所でひらひらしている秒数
        const float Hop = 0.006f;                // つつかれるたびに、先へずれる距離（m）

        // 逃げる道。止まっていた所から、先と上へ（秒、m、m）。動画のネコが目で追う先に合わせてある
        static readonly float[] AwayAt = { 0f, 0.3f, LowSeconds, 0.79f, 0.96f, 1.13f, 1.29f, 1.46f, GoneAfter };
        static readonly float[] AwayX = { 0f, 0.03f, 0.02f, 0.04f, 0.06f, 0.09f, 0.12f, 0.17f, 0.95f };
        static readonly float[] AwayY = { 0f, 0.05f, 0.04f, 0.12f, 0.22f, 0.32f, 0.41f, 0.50f, 2.1f };

        enum Phase { None, Coming, Resting, Leaving }
        Phase _phase;
        float _time, _spotX, _spotY, _spotZ, _side = 1f, _startled, _hops, _low, _fromX, _fromY, _fromZ, _shake;
        readonly float[] _wave = new float[6];
        uint _random;

        public Butterfly(uint seed) => _random = seed == 0 ? 1u : seed;

        public bool Present => _phase != Phase.None;
        public bool Resting => _phase == Phase.Resting;
        /// <summary>止まってからの秒数。止まっていなければ 0。</summary>
        public float RestedFor => _phase == Phase.Resting ? _time : 0f;
        /// <summary>体の真ん中。止まっているときは、塀の上端に足が着いた高さ。</summary>
        public float X { get; private set; }
        public float Y { get; private set; }
        public float Z { get; private set; }
        /// <summary>止まっている面からの高さ（m）。</summary>
        public float Height => Y - _spotY;
        /// <summary>羽と水平のなす角（度）。90 で背中の上に閉じ、0 で平らに開く。</summary>
        public float Wing { get; private set; } = 80f;
        /// <summary>頭の向き（度）。0 で画面の右、90 で奥。</summary>
        public float Yaw { get; private set; }

        /// <summary>0〜1 の乱数（見た目用。遊びの乱数とは別）。</summary>
        public float Next()
        {
            _random ^= _random << 13;
            _random ^= _random >> 17;
            _random ^= _random << 5;
            return (_random >> 8) / 16777216f;
        }

        /// <summary>(x, y, z) に止まりに来る。side は、来る側（右から来るなら 1）。</summary>
        public void Come(float x, float y, float z, int side)
        {
            _phase = Phase.Coming;
            _time = _hops = _startled = 0f;
            _spotX = x;
            _spotY = y;
            _spotZ = z;
            _side = side;
            Waves();
            Place();
        }

        /// <summary>つつかれた。羽をばたつかせて、少しだけ先へずれる。</summary>
        public void Startle()
        {
            if (_phase != Phase.Resting) return;
            _startled = 0.45f;
        }

        /// <summary>飛んで逃げる。急ぐときは、低い所でひらひらせずに、すぐ高く上がる。</summary>
        public void Leave(bool hurry)
        {
            if (_phase == Phase.None || _phase == Phase.Leaving) return;
            _fromX = X;
            _fromY = Y;
            _fromZ = Z;
            _shake = _phase == Phase.Resting ? 0f : 1f;
            _low = hurry ? LowSeconds : 0f;
            _phase = Phase.Leaving;
            _time = 0f;
        }

        void Waves()
        {
            for (int i = 0; i < _wave.Length; i++) _wave[i] = Next() * 6.283f;
        }

        public void Advance(float dt)
        {
            if (_phase == Phase.None) return;
            _time += dt;
            if (_startled > 0f)
            {
                _startled -= dt;
                _hops += dt / 0.45f;
            }
            if (_phase == Phase.Coming && _time >= ComeSeconds)
            {
                _phase = Phase.Resting;
                _time = 0f;
            }
            if (_phase == Phase.Leaving && _low + _time >= GoneAfter)
            {
                _phase = Phase.None;
                return;
            }
            Place();
        }

        void Place()
        {
            // 羽を打ち下ろすたびに体が少し浮く。まっすぐ飛ばずに、上下左右へふらつく
            float beat = (float)Math.Sin(_time * Beat * 6.283f + _wave[0]);
            float swayX = Sway(1.1f, 2.7f, 1), swayY = Sway(1.6f, 3.3f, 3);
            if (_phase == Phase.Coming)
            {
                // 遠くから近づき、着く前にゆっくりになる
                float t = Math.Min(1f, _time / ComeSeconds), left = (float)Math.Pow(1f - t, 1.7), loose = Math.Min(1f, (1f - t) * 3.5f);
                X = _spotX + _side * (1.5f * left * (0.45f + 0.55f * left) + 0.05f * loose * swayX);
                Y = _spotY + 0.75f * left * (1.6f - 0.6f * left) + loose * (0.05f * swayY + 0.05f + 0.006f * beat);
                Z = _spotZ + 0.35f * left + 0.04f * loose * swayX;
                Wing = Flap(beat);
                Yaw = _side > 0f ? 180f - 25f * swayX * loose - 30f * (1f - loose) : 25f * swayX * loose + 30f * (1f - loose);
                return;
            }
            if (_phase == Phase.Resting)
            {
                // 羽を閉じて止まり、ときどきゆっくり開く。つつかれたら、ぱたぱたする
                X = _spotX + _side * _hops * Hop;
                Y = _spotY + (_startled > 0f ? 0.022f * (float)Math.Sin((0.45f - _startled) / 0.45f * 3.1416f) : 0f);
                Z = _spotZ;
                float open = 0.5f - 0.5f * (float)Math.Cos(Math.Min(_time, 1000f) * 6.283f / 2.4f);
                Wing = _startled > 0f ? Flap(beat) : 84f - 48f * open * open;
                Yaw = _side > 0f ? 150f : 30f;
                return;
            }
            float at = _low + _time;
            float grow = Math.Min(1f, _shake + _time * 2f);
            X = _fromX + _side * (Along(AwayX, at) - Along(AwayX, _low) + 0.03f * grow * swayX * Math.Min(1f, _time * 3f));
            Y = _fromY + Along(AwayY, at) - Along(AwayY, _low) + Math.Min(1f, _time * 3f) * (0.025f * grow * swayY + 0.006f * beat);
            Z = _fromZ + 0.12f * Math.Max(0f, at - LowSeconds);
            Wing = Flap(beat);
            float turn = Math.Min(1f, _time * 4f);
            Yaw = _side > 0f ? 150f - turn * (120f - 25f * swayX) : 30f + turn * (120f - 25f * swayX);
        }

        float Sway(float slow, float fast, int k) => 0.65f * (float)Math.Sin(_time * slow * 6.283f * 0.5f + _wave[k]) + 0.35f * (float)Math.Sin(_time * fast * 6.283f * 0.5f + _wave[k + 1]);

        static float Flap(float beat) => 32f + 48f * beat;

        static float Along(float[] table, float at)
        {
            for (int i = 1; i < AwayAt.Length; i++)
                if (at <= AwayAt[i]) return table[i - 1] + (table[i] - table[i - 1]) * (at - AwayAt[i - 1]) / (AwayAt[i] - AwayAt[i - 1]);
            return table[table.Length - 1];
        }
    }
}
