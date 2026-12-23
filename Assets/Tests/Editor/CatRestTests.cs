using NUnit.Framework;
using Window.Core;

namespace Window.Tests
{
    /// <summary>止まっている間の仕草（座る、顔を洗う、寝そべる、丸まって寝る、起きて伸びをする）。</summary>
    public class CatRestTests
    {
        const float Dt = 1f / 120f;

        static TerrainGrid Ground(System.Func<float, float> height) => CatBodyTests.Ground(height);

        static CatMotion SittingMotion() => new CatMotion { SitDownSeconds = 1.5f, RiseSeconds = 1f, WashSeconds = 4f, SitLoopSeconds = 3f };

        [Test]
        public void StandingStillLongEnoughSitsDownAndWashesItsFace()
        {
            var t = Ground(x => 1f);
            var b = new CatBody(t, 3f, 2f);
            var m = SittingMotion();
            float satDownAt = -1f, seatedAt = -1f, washedAt = -1f, backAt = -1f;
            for (float s = 0f; s < 40f; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                m.Advance(b, Dt);
                if (m.Clip == CatClip.SitDown && satDownAt < 0f) satDownAt = s;
                if (m.Clip == CatClip.Sit && seatedAt < 0f) seatedAt = s;
                if (m.Clip == CatClip.Wash && washedAt < 0f) washedAt = s;
                if (m.Clip == CatClip.Sit && washedAt >= 0f && backAt < 0f) backAt = s;
            }
            Assert.AreEqual(CatMotion.IdleAfter + CatMotion.SitAfter, satDownAt, 0.2f);
            Assert.AreEqual(satDownAt + 1.5f, seatedAt, 0.1f);
            Assert.Greater(washedAt, seatedAt + CatMotion.WashFirst - 0.1f);
            Assert.Less(washedAt, seatedAt + CatMotion.WashFirst + 6.1f);       // 座っている絵が最初の姿勢に戻るのを待つ（最長で1往復）
            Assert.AreEqual(washedAt + 4f, backAt, 0.1f);
            Assert.IsTrue(m.Seated);
            Assert.AreEqual(3f, b.X, 1e-3f);
        }

        [Test]
        public void PushingAgainstAWallNeverSitsDown()
        {
            var t = Ground(x => 1f);
            var b = new CatBody(t, 3f, 2f);
            var m = SittingMotion();
            m.Pushed = true;
            for (float s = 0f; s < 20f; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                m.Advance(b, Dt);
                Assert.IsFalse(m.Seated);
            }
            m.Pushed = false;
            for (float s = 0f; s < 0.1f; s += Dt) m.Advance(b, Dt);
            Assert.IsTrue(m.Seated);
        }

        [Test]
        public void SeatedCatStandsUpBeforeItMoves()
        {
            var t = Ground(x => 1f);
            var b = new CatBody(t, 3f, 2f);
            var m = SittingMotion();
            for (float s = 0f; s < 10f; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                m.Advance(b, Dt);
            }
            Assert.AreEqual(CatClip.Sit, m.Clip);
            Assert.IsFalse(CatPilot.Jump(b, m, 1, 0.5f));          // 座ったままでは跳べない
            Assert.IsTrue(b.Grounded);
            Assert.IsTrue(m.BeginRise());
            float rose = 0f;
            for (float s = 0f; s < 3f && m.Seated; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                m.Advance(b, Dt);
                if (m.Clip == CatClip.Rise) rose += Dt;
                else if (m.Seated) Assert.AreEqual(CatClip.Sit, m.Clip);
            }
            Assert.AreEqual(1f, rose, 0.1f);
            Assert.AreEqual(CatClip.Walk, m.Clip);
            Assert.IsTrue(CatPilot.Jump(b, m, 1, 0.5f));
        }

        [Test]
        public void PressedWhileLookingAroundFacesForwardBeforeStanding()
        {
            // 立つ絵は、座っている絵の最初の姿勢から始まる。途中の姿勢から替えると、顔としっぽが跳ぶ
            foreach (float wait in new[] { 0.5f, 2f, 3.5f, 5f })
            {
                var t = Ground(x => 1f);
                var b = new CatBody(t, 3f, 2f);
                var m = SittingMotion();
                m.WashSeconds = 0f;
                for (float s = 0f; s < 40f && m.Clip != CatClip.Sit; s += Dt)
                {
                    b.Step(t, Dt, 0f, 0f);
                    m.Advance(b, Dt);
                }
                for (float s = 0f; s < wait; s += Dt)
                {
                    b.Step(t, Dt, 0f, 0f);
                    m.Advance(b, Dt);
                }
                Assert.IsTrue(m.BeginRise());
                Assert.IsFalse(m.BeginRise());
                float last = m.Time, took = 0f;
                Assert.LessOrEqual(last, m.SitLoopSeconds);
                while (m.Clip == CatClip.Sit && took < 3f)
                {
                    last = m.Time;
                    b.Step(t, Dt, 0f, 0f);
                    m.Advance(b, Dt);
                    took += Dt;
                }
                Assert.AreEqual(CatClip.Rise, m.Clip);
                Assert.Less(last, 0.1f);
                Assert.Less(took, 0.5f);       // 待たせすぎない
            }
        }

        [Test]
        public void PressedWhileSittingDownRetracesTheSameClipBackToStanding()
        {
            var t = Ground(x => 1f);
            var b = new CatBody(t, 3f, 2f);
            var m = SittingMotion();
            for (float s = 0f; s < 40f && m.Clip != CatClip.SitDown; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                m.Advance(b, Dt);
            }
            for (float s = 0f; s < 0.5f; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                m.Advance(b, Dt);
            }
            Assert.IsTrue(m.BeginRise());
            Assert.IsFalse(m.BeginRise());
            float rose = 0f, last = m.Time;
            for (float s = 0f; s < 3f && m.Seated; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                m.Advance(b, Dt);
                rose = s;
                if (!m.Seated) break;
                // 立つ絵の途中へ跳ばず、座る絵を1コマずつ戻る
                Assert.AreEqual(CatClip.SitDown, m.Clip);
                Assert.LessOrEqual(m.Time, last);
                Assert.Less(last - m.Time, 0.05f);
                last = m.Time;
            }
            Assert.AreEqual(CatClip.Walk, m.Clip);
            Assert.Less(last, 0.05f);
            Assert.Less(rose, 0.5f);
        }

        [Test]
        public void WithoutSittingClipsTheCatStaysStanding()
        {
            var t = Ground(x => 1f);
            var b = new CatBody(t, 3f, 2f);
            var m = new CatMotion();
            for (float s = 0f; s < 30f; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                m.Advance(b, Dt);
            }
            Assert.AreEqual(CatClip.Idle, m.Clip);
            Assert.IsFalse(m.Seated);
        }

        static CatMotion LyingMotion()
        {
            var m = SittingMotion();
            m.LieDownSeconds = 2f;
            m.LieRiseSeconds = 1.2f;
            m.LieLoopSeconds = 4.5f;
            return m;
        }

        /// <summary>止まったまま、その動きの絵になるまで進める。なったら true。</summary>
        static bool Until(TerrainGrid t, CatBody b, CatMotion m, CatClip clip, float limit = 60f)
        {
            for (float s = 0f; s < limit && m.Clip != clip; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                m.Advance(b, Dt);
            }
            return m.Clip == clip;
        }

        [Test]
        public void SeatedLongEnoughLiesDownAndStaysLying()
        {
            var t = Ground(x => 1f);
            var b = new CatBody(t, 3f, 2f);
            var m = LyingMotion();
            float seatedAt = -1f, downAt = -1f, lyingAt = -1f, lyingTime = -1f;
            for (float s = 0f; s < 60f; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                m.Advance(b, Dt);
                if (m.Clip == CatClip.Sit && seatedAt < 0f) seatedAt = s;
                if (m.Clip == CatClip.LieDown && downAt < 0f) downAt = s;
                if (m.Clip == CatClip.Lie && lyingAt < 0f)
                {
                    lyingAt = s;
                    lyingTime = m.Time;
                }
                if (lyingAt >= 0f) Assert.AreEqual(CatClip.Lie, m.Clip);       // 寝そべったら、押されるまでそのまま
            }
            Assert.Greater(seatedAt, 0f);
            Assert.Greater(downAt, seatedAt + CatMotion.LieAfter - 0.1f);
            Assert.Less(downAt, seatedAt + CatMotion.LieAfter + 4f + 6.1f);      // 顔を洗う間（4秒）は数えず、座っている絵が最初の姿勢に戻るのを待つ
            Assert.AreEqual(downAt + 2f, lyingAt, 0.1f);
            Assert.AreEqual(4.5f, lyingTime, 0.05f);                             // 寝そべっている絵は、最後のコマから逆向きに始める
            Assert.IsTrue(m.Seated);
            Assert.AreEqual(3f, b.X, 1e-3f);
        }

        [Test]
        public void LyingCatStandsUpStraightFromLying()
        {
            var t = Ground(x => 1f);
            var b = new CatBody(t, 3f, 2f);
            var m = LyingMotion();
            Assert.IsTrue(Until(t, b, m, CatClip.Lie));
            Assert.IsFalse(CatPilot.Jump(b, m, 1, 0.5f));          // 寝そべったままでは跳べない
            Assert.IsTrue(m.BeginRise());
            Assert.IsFalse(m.BeginRise());
            float rose = 0f;
            for (float s = 0f; s < 4f && m.Seated; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                m.Advance(b, Dt);
                if (m.Seated) Assert.AreEqual(CatClip.LieRise, m.Clip);
                rose = s;
            }
            Assert.AreEqual(1.2f, rose, 0.1f);
            Assert.AreEqual(CatClip.Walk, m.Clip);
            Assert.IsTrue(CatPilot.Jump(b, m, 1, 0.5f));
        }

        /// <summary>
        /// 立つ絵は、しっぽを垂らして前を向いた姿から始まる。しっぽを振っている途中で押されたら、いちばん近いその姿まで素早く
        /// 動かしてから立つ。その場で立つ絵に替えると、しっぽと頭が二重に見える。
        /// </summary>
        [Test]
        public void PressedWhileSwingingTheTailBringsItDownBeforeStanding()
        {
            var t = Ground(x => 1f);
            for (float wait = 0.1f; wait < 9.2f; wait += 0.7f)
            {
                var b = new CatBody(t, 3f, 2f);
                var m = LyingMotion();
                m.LieGates = new[] { 0f, 1.9f, 3.8f };
                Assert.IsTrue(Until(t, b, m, CatClip.Lie));
                for (float s = 0f; s < wait; s += Dt)
                {
                    b.Step(t, Dt, 0f, 0f);
                    m.Advance(b, Dt);
                }
                float Pose() => m.Time % 9f <= 4.5f ? m.Time % 9f : 9f - m.Time % 9f;      // 端まで行ったら逆向きに戻る
                float last = Pose(), took = 0f;
                Assert.IsTrue(m.BeginRise());
                Assert.IsFalse(m.BeginRise());
                for (float s = 0f; s < 2f && m.Clip != CatClip.LieRise; s += Dt)
                {
                    b.Step(t, Dt, 0f, 0f);
                    m.Advance(b, Dt);
                    if (m.Clip == CatClip.Lie)
                    {
                        Assert.Less(System.Math.Abs(Pose() - last), Dt * CatMotion.SettlePace + 1e-3f);       // 絵は跳ばない
                        last = Pose();
                    }
                    took = s;
                }
                Assert.AreEqual(CatClip.LieRise, m.Clip);
                Assert.Less(System.Math.Min(System.Math.Abs(last), System.Math.Min(System.Math.Abs(last - 1.9f), System.Math.Abs(last - 3.8f))), 1e-3f);
                Assert.Less(took, 0.35f);
            }
        }

        [Test]
        public void PressedWhileLyingDownSitsBackUpThenStands()
        {
            var t = Ground(x => 1f);
            var b = new CatBody(t, 3f, 2f);
            var m = LyingMotion();
            Assert.IsTrue(Until(t, b, m, CatClip.LieDown));
            for (float s = 0f; s < 1f; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                m.Advance(b, Dt);
            }
            Assert.AreEqual(0.5f, m.Time, 0.02f);
            Assert.IsTrue(m.BeginRise());
            // 寝そべる絵を逆にたどって座った姿へ戻り（半分まで寝そべっていたので 1秒 ÷ 1.5）、そこから立つ（1秒）
            float back = 0f, rose = 0f, last = m.Time;
            for (float s = 0f; s < 5f && m.Seated; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                m.Advance(b, Dt);
                if (m.Clip == CatClip.LieDown)
                {
                    Assert.LessOrEqual(m.Time, last);
                    last = m.Time;
                    back = s;
                }
                else if (m.Seated) Assert.AreEqual(CatClip.Rise, m.Clip);
                rose = s;
            }
            Assert.AreEqual(1f / CatMotion.SitUpPace, back, 0.1f);
            Assert.AreEqual(1f / CatMotion.SitUpPace + 1f, rose, 0.15f);
            Assert.AreEqual(CatClip.Walk, m.Clip);
        }

        [Test]
        public void WithoutLyingClipsTheCatStaysSeated()
        {
            var t = Ground(x => 1f);
            var b = new CatBody(t, 3f, 2f);
            var m = SittingMotion();
            for (float s = 0f; s < 60f; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                m.Advance(b, Dt);
                Assert.AreNotEqual(CatClip.LieDown, m.Clip);
            }
            Assert.IsTrue(m.Clip == CatClip.Sit || m.Clip == CatClip.Wash);
        }

        static CatMotion SleepingMotion()
        {
            var m = LyingMotion();
            m.CurlSeconds = 2.4f;
            m.StretchSeconds = 2.5f;
            return m;
        }

        [Test]
        public void LyingLongEnoughCurlsUpAndSleeps()
        {
            var t = Ground(x => 1f);
            var b = new CatBody(t, 3f, 2f);
            var m = SleepingMotion();
            float lyingAt = -1f, curlAt = -1f, asleepAt = -1f, lyingTime = -1f;
            for (float s = 0f; s < 120f; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                float before = m.Time;
                m.Advance(b, Dt);
                if (m.Clip == CatClip.Lie && lyingAt < 0f) lyingAt = s;
                if (m.Clip == CatClip.Curl && curlAt < 0f)
                {
                    curlAt = s;
                    lyingTime = before;
                }
                if (m.Clip == CatClip.Sleep && asleepAt < 0f) asleepAt = s;
                if (asleepAt >= 0f) Assert.AreEqual(CatClip.Sleep, m.Clip);     // 寝たら、押されるまでそのまま
            }
            Assert.Greater(lyingAt, 0f);
            Assert.Greater(curlAt, lyingAt + CatMotion.SleepAfter - 0.1f);
            Assert.Less(curlAt, lyingAt + CatMotion.SleepAfter + 9.1f);          // 寝そべっている絵が最初の姿勢に戻るのを待つ（最長で1往復）
            Assert.AreEqual(0f, lyingTime % 9f, 0.05f);                          // 丸まる絵は、寝そべっている絵の最初のコマから始まる
            Assert.AreEqual(curlAt + 2.4f, asleepAt, 0.1f);
            Assert.IsTrue(m.Seated);
            Assert.IsTrue(m.Asleep);
            Assert.AreEqual(3f, b.X, 1e-3f);
        }

        [Test]
        public void SleepingCatStretchesBeforeItMoves()
        {
            var t = Ground(x => 1f);
            var b = new CatBody(t, 3f, 2f);
            var m = SleepingMotion();
            Assert.IsTrue(Until(t, b, m, CatClip.Sleep, 120f));
            Assert.IsFalse(CatPilot.Jump(b, m, 1, 0.5f));          // 寝たままでは跳べない
            Assert.IsTrue(m.BeginRise());
            Assert.IsFalse(m.BeginRise());                         // 伸びをしている間は、押しても早まらない
            Assert.IsFalse(m.Asleep);
            float rose = 0f;
            for (float s = 0f; s < 6f && m.Seated; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                m.Advance(b, Dt);
                if (m.Seated) Assert.AreEqual(CatClip.Stretch, m.Clip);
                rose = s;
            }
            Assert.AreEqual(2.5f, rose, 0.1f);
            Assert.AreEqual(CatClip.Walk, m.Clip);
            Assert.IsTrue(CatPilot.Jump(b, m, 1, 0.5f));
        }

        [Test]
        public void PressedWhileCurlingUpGoesBackToLyingThenStands()
        {
            var t = Ground(x => 1f);
            var b = new CatBody(t, 3f, 2f);
            var m = SleepingMotion();
            Assert.IsTrue(Until(t, b, m, CatClip.Curl, 120f));
            for (float s = 0f; s < 1.2f; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                m.Advance(b, Dt);
            }
            Assert.AreEqual(0.5f, m.Time, 0.02f);
            Assert.IsTrue(m.BeginRise());
            // 丸まる絵を逆にたどって寝そべった姿へ戻り（半分まで丸まっていたので 1.2秒 ÷ 1.5）、そこから立つ（1.2秒）
            float back = 0f, rose = 0f, last = m.Time;
            for (float s = 0f; s < 5f && m.Seated; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                m.Advance(b, Dt);
                if (m.Clip == CatClip.Curl)
                {
                    Assert.LessOrEqual(m.Time, last);
                    last = m.Time;
                    back = s;
                }
                else if (m.Seated) Assert.AreEqual(CatClip.LieRise, m.Clip);
                rose = s;
            }
            Assert.AreEqual(1.2f / CatMotion.SitUpPace, back, 0.1f);
            Assert.AreEqual(1.2f / CatMotion.SitUpPace + 1.2f, rose, 0.15f);
            Assert.AreEqual(CatClip.Walk, m.Clip);
        }

        [Test]
        public void WithoutSleepingClipsTheCatStaysLying()
        {
            var t = Ground(x => 1f);
            var b = new CatBody(t, 3f, 2f);
            var m = LyingMotion();
            Assert.IsTrue(Until(t, b, m, CatClip.Lie));
            for (float s = 0f; s < 60f; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                m.Advance(b, Dt);
                Assert.AreEqual(CatClip.Lie, m.Clip);
            }
            Assert.IsFalse(m.Asleep);
        }
    }
}
