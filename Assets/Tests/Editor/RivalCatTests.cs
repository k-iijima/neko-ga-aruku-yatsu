using System;
using NUnit.Framework;
using Window.Core;

namespace Window.Tests
{
    /// <summary>屋根から塀へ来る別のネコ。主役と重ならないことと、画面の中に上がることと、動きが飛ばないこと。</summary>
    public class RivalCatTests
    {
        const float Dt = 1f / 120f, RoofX = -3.76f, StepX = -2.75f;
        const float Seen = 1.47f;            // 主役の先で、画面に写っている距離（m）
        const float Nose = 0.25f;            // 足の着く点から鼻先まで（m）

        static RivalCat Make() => new RivalCat(new RivalCat.Plan
        {
            RoofX = RoofX, RoofY = 2.28f, RoofZ = 8.42f, Top = x => x < StepX ? 0.46f : 0.20f, Line = x => 3.2f,
            WaitSeconds = 3.96f, SitSeconds = 3.33f, LeapSeconds = 1.40f, LeapAir = 0.93f, ClimbSeconds = 1.62f, ClimbUp = 0.97f, LeaveSeconds = 1.54f, LeaveAir = 1.12f, RiseSeconds = 0.27f, LeaveLow = 0.08f,
        });

        /// <summary>塀の上にいる間の、主役との間の最小値。x は時刻から主役の位置を返す。</summary>
        static float Closest(RivalCat cat, Func<float, float> x, float seconds, Action<float> each = null, int facing = 1)
        {
            float least = float.MaxValue;
            for (float t = 0f; t < seconds; t += Dt)
            {
                cat.Advance(Dt, x(t), facing);
                if (cat.OnWall) least = Math.Min(least, Math.Abs(cat.X - x(t)));
                each?.Invoke(x(t));
            }
            return least;
        }

        [Test]
        public void CrossesTheWallAheadOfAWalkingCat([Values(1, -1)] int facing, [Values(0.3f, 0.5f, 0.7f)] float speed)
        {
            var cat = Make();
            var was = cat.Now;
            bool left = false;
            float least = Closest(cat, t => RoofX - facing * (2.6f - speed * t), 12f, x =>
            {
                Assert.AreNotEqual(RivalCat.Act.Sitting, cat.Now);              // 座ってすぐ立つのは、せわしない
                if (cat.Now == RivalCat.Act.Leaving && was != cat.Now)
                {
                    left = true;
                    Assert.AreEqual(facing, cat.Facing);                        // 主役に背を向けている。去るときに、主役のほうへ跳ばない
                    Assert.Less((cat.X - x) * facing, Seen - Nose);             // 上がり終えたとき、体が画面に収まっている
                }
                was = cat.Now;
            }, facing);
            Assert.IsTrue(left);
            Assert.Greater(least, 0.3f);
        }

        [Test]
        public void SitsInFullViewWhileTheCatStandsStill([Values(-5.8f, -5f, -4.4f, -3.9f)] float at)
        {
            var cat = Make();
            Assert.Greater(Closest(cat, t => at, 12f), RivalCat.LeaveGap);
            if (cat.Now == RivalCat.Act.Hidden) return;                         // 塀の段のそばで、平らな所がない
            Assert.AreEqual(RivalCat.Act.Sitting, cat.Now);
            Assert.Less(cat.X - at, Seen - Nose);
        }

        [Test]
        public void KeepsAwayFromTheStep([Values(1, -1)] int facing)
        {
            for (float at = -5.5f; at < -1.5f; at += 0.07f)
            {
                var cat = Make();
                float here = at;
                Closest(cat, t => here, 6f, null, facing);
                if (cat.OnWall) Assert.Greater(Math.Abs(cat.X - StepX), 0.3f, $"主役 {here:F2}");
            }
        }

        [Test]
        public void LeavesWhenHissedAt()
        {
            var cat = Make();
            Closest(cat, t => -5f, 10f);
            Assert.IsTrue(cat.Near(-5f, 2.5f));
            cat.Scare();
            Assert.AreEqual(RivalCat.Act.Sitting, cat.Now);
            float waited = 0f;
            for (; cat.Now == RivalCat.Act.Sitting; waited += Dt) cat.Advance(Dt, -5f, 1);
            Assert.AreEqual(RivalCat.Act.Rising, cat.Now);
            Assert.That(waited, Is.InRange(0.1f, 0.5f));                        // すぐでも、遅すぎでもない
            for (float t = 0f; t < 1.8f; t += Dt) cat.Advance(Dt, -5f, 1);
            Assert.AreEqual(RivalCat.Act.Gone, cat.Now);
            Assert.IsFalse(cat.Near(-5f, 2.5f));
        }

        [Test]
        public void ReturnsToTheFirstPoseBeforeStandingUp([Values(8f, 9.3f, 11f, 13.7f)] float hissAt)
        {
            // 立つ絵は、座っている絵の最初のコマから始まる。途中のコマから移ると、頭が二重に見えるか、とぶ
            var cat = Make();
            Closest(cat, t => -5f, hissAt);
            cat.Scare();
            float last = 1f;
            for (float t = 0f; t < 1f && cat.Now == RivalCat.Act.Sitting; t += Dt)
            {
                last = cat.Time;
                cat.Advance(Dt, -5f, 1);
            }
            Assert.AreEqual(RivalCat.Act.Rising, cat.Now);
            Assert.Less(last, 0.2f);
        }

        [Test]
        public void GetsOutOfTheWayWhenTheCatStartsWalkingAgain()
        {
            var cat = Make();
            Assert.Greater(Closest(cat, t => -5f + 0.5f * Math.Max(0f, t - 8f), 14f), 0.3f);
            Assert.AreEqual(RivalCat.Act.Gone, cat.Now);
        }

        [Test]
        public void MovesWithoutJumpingWhileItIsSeen()
        {
            var cat = Make();
            float x = cat.X, y = cat.Y, z = cat.Z;
            var was = cat.Now;
            Closest(cat, t => -6.4f + 0.5f * t, 12f, _ =>
            {
                double moved = Math.Sqrt((cat.X - x) * (cat.X - x) + (cat.Y - y) * (cat.Y - y) + (cat.Z - z) * (cat.Z - z));
                bool behindWall = was == RivalCat.Act.Hidden || cat.Now == RivalCat.Act.Hidden || cat.Now == RivalCat.Act.Gone;
                if (!behindWall) Assert.Less(moved, 9f * Dt, $"{was} → {cat.Now}");     // 3m 落ちたときの速さは約7.7m/s
                (x, y, z, was) = (cat.X, cat.Y, cat.Z, cat.Now);
            });
        }

        [Test]
        public void WaitsOnTheRoofAgainAfterTheCatHasGoneFarAway()
        {
            var cat = Make();
            Closest(cat, t => -6.4f + 0.5f * t, 25f);
            Assert.AreEqual(RivalCat.Act.Waiting, cat.Now);
        }
    }
}
