using System;

namespace Window.Core
{
    /// <summary>
    /// 奥の屋根から来る別のネコの動き。いつ、どこで、何をしているか。絵は CatVisitor が選ぶ。
    ///
    /// 屋根で座って待つ → 主役が来ると、下をのぞいて庭へ跳び降りる → 塀の裏を走る（塀に隠れて見えない）→ 前足を塀に掛けて
    /// よじ登る → 塀の上に座る → 主役が近づくか威嚇すると、離れる向きへ塀の裏に降りる。上がったときにもう主役が
    /// 近づいてきていれば、座らずに、そのまま塀を越えていく。
    ///
    /// 主役とは当たり判定がないので、重ならないように動く。上がる所は、塀の裏にいるうちに、主役の進む先の、体が画面に収まり、
    /// 上がり終えたときに十分な間が残る平らな所から選ぶ。なければ、塀の裏で待つ。
    /// </summary>
    public sealed class RivalCat
    {
        public enum Act { Waiting, Leaping, Hidden, Climbing, Sitting, Rising, Leaving, Gone }

        public const float LeaveGap = 0.9f;      // 主役がこれより近づいたら、降りて去る（m）
        const float NoticeGap = 2.3f;            // 主役が屋根の横のこの距離に来たら、降り始める（m）
        const float Room = 1.1f;                 // 上がり終えたときの、主役との間（m）。画面の端は、主役の約1.47m 先
        const float RoomLeast = 0.95f;           // 平らな所を探して、主役のほうへ寄ってもよい限度（m）
        const float Flat = 0.35f;                // 上がる所の左右で、塀の高さが変わらない幅（m）
        const float Roam = 2f;                   // 屋根の横から、これより遠くへは走らない（m）
        const float Coming = 0.15f;              // 主役がこれより速く寄ってきていれば、近づいているとみなす（m/s）
        const float Forward = 1.6f;              // 屋根から跳び降りるとき、手前へ進む距離（m）
        const float Aside = 0.3f;                // 同じく、横へ進む距離（m）
        const float Garden = 1.1f;               // 塀の上端から、裏の庭の地面までの深さ（m）。見えない所なので目安
        const float RunSpeed = 4f;               // 庭を走る速さ（m/s）。ネコの小走りから駆け足
        const float Behind = 0.15f;              // 塀に登り始める所の、塀の線からの奥行き（m）
        const float Startle = 0.15f;             // 威嚇されてから、立ち上がり始めるまで（秒）
        const float Settle = 0.3f;               // 待つ、座る絵の途中から次の動きに移るとき、最初の姿勢へ戻すのにかける長さ（秒）
        const float Hurry = 1.25f;               // 座っていた所から去るときの、絵を速める倍率（足が離れるまで）
        const float ResetGap = 6f;               // 主役が屋根の横からこれだけ離れたら、また屋根で待っている（m。屋根も塀も画面の外）

        public struct Plan
        {
            public float RoofX, RoofY, RoofZ;    // 屋根の縁の、待つ所（足元）
            public Func<float, float> Top;       // 塀の上端の高さ（横位置 → m）
            public Func<float, float> Line;      // 塀の線の奥行き（横位置 → m）
            public float WaitSeconds, SitSeconds; // 待つ絵と座っている絵の、片道の長さ（秒）。端まで行ったら逆向きに戻る
            public float LeapSeconds, LeapAir;   // 降りる絵の長さと、その中で足が屋根を離れる時刻（秒）
            public float ClimbSeconds, ClimbUp;  // よじ登って座る絵の長さと、その中で、塀の上に立ち終える時刻（秒）
            public float LeaveSeconds, LeaveAir; // 去る絵の長さと、その中で足が塀を離れる時刻（秒）
            public float RiseSeconds;            // 座った所から腰を上げる絵の長さ（秒）
            public float LeaveLow;               // 去る絵の中で、腰を上げる絵が続く時刻（秒）。座っていたときは、ここから始める
        }

        readonly Plan _p;
        readonly float _ground;
        float _catX, _speed, _scare = -1f, _pace = 1f;
        float _spotX, _spotY, _spotZ;            // 塀の上がる所（足元）
        bool _seen, _settling;

        public Act Now { get; private set; }
        /// <summary>今の動きの、絵の中の時刻（秒）。</summary>
        public float Time { get; private set; }
        /// <summary>足の着く点。空中では、足が離れた所からの動きを足した点。</summary>
        public float X { get; private set; }
        public float Y { get; private set; }
        public float Z { get; private set; }
        /// <summary>向き（右 1、左 -1）。塀の上では、主役と反対を向く。去るときに、主役のほうへ跳ばないため。</summary>
        public int Facing { get; private set; } = 1;
        /// <summary>屋根から庭まで落ちる時間（秒）。重力で決まる。</summary>
        public float FallSeconds { get; }

        public RivalCat(Plan plan)
        {
            _p = plan;
            _ground = plan.Top(plan.RoofX) - Garden;
            FallSeconds = (float)Math.Sqrt(2f * Math.Max(0.1f, plan.RoofY - _ground) / CatBody.Gravity);
            Begin(Act.Waiting);
        }

        /// <summary>塀の上（上がる途中と、降りて足が離れるまでを含む）にいるか。</summary>
        public bool OnWall => Now == Act.Climbing || Now == Act.Sitting || Now == Act.Rising || (Now == Act.Leaving && Time < _p.LeaveAir);

        /// <summary>塀の上にいて、x から range（m）以内か。</summary>
        public bool Near(float x, float range) => OnWall && Math.Abs(_spotX - x) < range;

        /// <summary>威嚇された。塀の上にいれば、少し間を置いて去る。上がっている途中なら、上がり終えてから去る。</summary>
        public void Scare()
        {
            if (_scare < 0f && (Now == Act.Climbing || Now == Act.Sitting)) _scare = Startle;
        }

        /// <summary>catX と catFacing は、主役の位置と向き（右 1、左 -1）。</summary>
        public void Advance(float dt, float catX, int catFacing)
        {
            if (dt <= 0f) return;
            float speed = _seen ? (catX - _catX) / dt : 0f;
            _speed += (speed - _speed) * Math.Min(1f, dt * 6f);
            _catX = catX;
            _seen = true;
            float was = Time;
            Time += dt * (Now == Act.Rising || (Now == Act.Leaving && Time < _p.LeaveAir) ? _pace : 1f);
            if (_scare > 0f) _scare = Math.Max(0f, _scare - dt);

            float gap = Math.Abs(_spotX - catX);
            bool far = Math.Abs(_p.RoofX - catX) > ResetGap, coming = _speed * Facing > Coming;
            switch (Now)
            {
                case Act.Waiting:
                    if (_settling || Math.Abs(_p.RoofX - catX) < NoticeGap) SettleInto(Act.Leaping, _p.WaitSeconds, dt);
                    break;
                case Act.Leaping:
                    if (Time >= _p.LeapAir + FallSeconds) Begin(Act.Hidden);
                    break;
                case Act.Hidden:
                    if (far) Begin(Act.Waiting);
                    else if (Choose(catX, catFacing)) Begin(Act.Climbing);
                    break;
                case Act.Climbing:
                    if (was < _p.ClimbUp && Time >= _p.ClimbUp && (coming || gap < LeaveGap || _scare >= 0f)) Begin(Act.Leaving);
                    else if (Time >= _p.ClimbSeconds) Begin(Act.Sitting);
                    break;
                case Act.Sitting:
                    if (far) Begin(Act.Waiting);
                    else if (_settling || gap < LeaveGap || (coming && gap < Room + 0.1f) || _scare == 0f) SettleInto(Act.Rising, _p.SitSeconds, dt);
                    break;
                case Act.Rising:
                    if (Time >= _p.RiseSeconds) Begin(Act.Leaving, _p.LeaveLow, Hurry);
                    break;
                case Act.Leaving:
                    if (Time >= _p.LeaveSeconds) Begin(Act.Gone);
                    break;
                case Act.Gone:
                    if (far) Begin(Act.Waiting);
                    break;
            }
            Place();
        }

        /// <summary>
        /// 主役の進む先に、上がる所を選ぶ。主役の後ろは画面に 0.8m ほどしか写らず、上がっても近すぎるか見えないので、選ばない。
        /// 庭に降りた所からそこまで走る時間がたっていなければ、まだ選べない。
        /// </summary>
        bool Choose(float catX, int catFacing)
        {
            float then = catX + _speed * _p.ClimbUp;        // このまま歩き続けたときの、上がり終えたときの主役の位置
            for (float room = Room; room >= RoomLeast - 1e-3f; room -= 0.03f)
            {
                float x = then + catFacing * room;
                if (Math.Abs(x - _p.RoofX) > Roam || (x - catX) * catFacing < RoomLeast) continue;
                float top = _p.Top(x);
                bool flat = true;
                for (float d = 0.05f; d <= Flat + 1e-3f && flat; d += 0.05f)
                    flat = Math.Abs(_p.Top(x + d) - top) < 0.03f && Math.Abs(_p.Top(x - d) - top) < 0.03f;
                if (!flat) continue;
                float dx = x - (_p.RoofX + Aside), dz = _p.RoofZ - Forward - _p.Line(x);
                if (Time < (float)Math.Sqrt(dx * dx + dz * dz) / RunSpeed) return false;
                (_spotX, _spotY, _spotZ) = (x, top, _p.Line(x));
                Facing = catFacing;
                return true;
            }
            return false;
        }

        /// <summary>
        /// 絵の最初の姿勢へ素早く戻してから、次の動きへ移る。次の動きの絵は、その姿勢から始まる。途中の姿勢から移ると、
        /// 2つの絵を重ねても、頭が二重に見える。
        /// </summary>
        void SettleInto(Act next, float oneWay, float dt)
        {
            if (!_settling)
            {
                _settling = true;
                float t = Time % (2f * oneWay);
                Time = t <= oneWay ? t : 2f * oneWay - t;
            }
            Time -= dt + dt * oneWay / Settle;       // 初めの dt は、Advance が足した分
            if (Time <= 0f) Begin(next);
        }

        void Begin(Act act, float from = 0f, float pace = 1f)
        {
            Now = act;
            _settling = false;
            Time = from;
            _pace = act == Act.Rising ? Hurry : pace;
            if (act == Act.Waiting) Facing = 1;
            if (act == Act.Rising || act == Act.Leaving || act == Act.Waiting) _scare = -1f;
            Place();
        }

        void Place()
        {
            (X, Y, Z) = (_spotX, _spotY, _spotZ);
            if (Now == Act.Waiting || Now == Act.Leaping)
            {
                // 足が屋根を離れたら、上へは跳ばず、手前へ進みながら落ちる。高い所から降りるネコは、下へ体を伸ばして落ちる距離を縮める
                float t = Now == Act.Leaping ? Math.Max(0f, Math.Min(FallSeconds, Time - _p.LeapAir)) : 0f, k = t / FallSeconds;
                (X, Y, Z) = (_p.RoofX + Aside * k, _p.RoofY - 0.5f * CatBody.Gravity * t * t, _p.RoofZ - Forward * k);
            }
            else if (Now == Act.Climbing)
            {
                float k = Math.Min(1f, Time / Math.Max(1e-3f, _p.ClimbUp));
                Z = _spotZ + Behind * (1f - k * k * (3f - 2f * k));
            }
            else if (Now == Act.Leaving)
            {
                float t = Math.Max(0f, Time - _p.LeaveAir);
                Y -= 0.5f * CatBody.Gravity * t * t;
                Z += Behind * Math.Min(1f, Time / Math.Max(1e-3f, _p.LeaveAir));
            }
        }
    }
}
