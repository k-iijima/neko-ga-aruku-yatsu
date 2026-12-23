using System;
using NUnit.Framework;
using Window.Core;

namespace Window.Tests
{
    /// <summary>塀のネズミと、忍び寄って捕る決まり。</summary>
    public class MouseTests
    {
        const float Dt = 1f / 120f, Walk = 0.5f, Creep = 0.25f, PawsDown = 1.05f;

        /// <summary>ネコの代わり。平らな塀を進み、跳べば PawsDown 秒後に前足が着く。</summary>
        sealed class Hunt
        {
            public readonly Mouse Mouse;
            public readonly TerrainGrid Terrain;
            public float X = 3f, Clock;
            public Mouse.Prowler Cat = new Mouse.Prowler { Y = 1f, Facing = 1, Steady = true, Creeping = true };

            public Hunt(uint seed, Func<float, float> top = null)
            {
                Terrain = CatBodyTests.Ground(top ?? (x => 1f));
                Mouse = new Mouse(seed);
            }

            public void Step(bool move, bool creep)
            {
                Cat.Moving = move;
                Cat.Creeping = creep;
                if (move) X += Cat.Facing * (creep ? Creep : Walk) * Dt;
                Cat.X = X;
                Mouse.Advance(Dt, Cat, Terrain, -100f, 100f);
                Clock += Dt;
            }

            public void Until(Func<bool> done, bool move = false, bool creep = true, float most = 30f)
            {
                for (float s = 0f; s < most && !done(); s += Dt) Step(move, creep);
                Assert.IsTrue(done());
            }

            public float Gap => (Mouse.X - X) * Cat.Facing;

            public bool Pounce(bool aimed)
            {
                Mouse.Pounced(aimed);
                float paw = aimed ? Mouse.X : X + 1f;
                Cat.Steady = false;
                for (float s = 0f; s < PawsDown; s += Dt) Step(false, true);
                Cat.Steady = true;
                bool caught = Mouse.Grab(paw);
                X = paw - 0.1f * Cat.Facing;
                return caught;
            }

            /// <summary>見てから reaction 秒遅れて動く人。食べている間に忍び寄り、届いたら跳ぶ。1回の狩りの終わりまで。</summary>
            public bool Round(float reaction)
            {
                Until(() => Mouse.Settled);
                float warned = 0f, calm = 0f;
                bool moving = false;
                while (Mouse.Settled)
                {
                    bool eating = Mouse.Now == Mouse.Act.Nibbling;
                    warned = eating ? 0f : warned + Dt;
                    calm = eating ? calm + Dt : 0f;
                    if (warned > reaction) moving = false;
                    if (calm > reaction) moving = true;
                    if (moving && eating && Gap < 1f) return Pounce(true);
                    Step(moving, true);
                }
                return false;
            }
        }

        [Test]
        public void WalkingStraightInAlwaysScaresItAfterItLooksAtTheCat([Values(1u, 5u, 23u, 77u)] uint seed)
        {
            var h = new Hunt(seed);
            h.Until(() => h.Mouse.Settled, true, false);
            float seen = 0f;
            while (h.Mouse.Settled)
            {
                if (h.Mouse.Now == Mouse.Act.Watching) seen += Dt;
                h.Step(true, false);
            }
            Assert.AreEqual(Mouse.Act.Fleeing, h.Mouse.Now);
            Assert.GreaterOrEqual(seen, Mouse.Grace - Dt);      // 逃げる前に、必ず、こちらを見る姿が見えている
            Assert.Greater(h.Gap, 0.7f);                       // 跳びつける距離までは近づけても、押さえる前に気づく
            Assert.AreEqual(1, h.Mouse.Escaped);
        }

        [Test]
        public void HoldingStillWhileItLooksKeepsItThere()
        {
            var h = new Hunt(3);
            h.Until(() => h.Mouse.Now == Mouse.Act.Watching);
            h.Until(() => h.Mouse.Now == Mouse.Act.Nibbling);
            Assert.AreEqual(0, h.Mouse.Escaped);
            Assert.AreEqual(1, h.Mouse.Facing);                 // 食べている間は、ネコに背を向けている
        }

        [Test]
        public void PounceWorksOnlyWhileItIsEating([Values(Mouse.Act.Nibbling, Mouse.Act.Listening, Mouse.Act.Watching)] Mouse.Act when)
        {
            var h = new Hunt(9);
            h.Until(() => h.Mouse.Settled);
            h.X = h.Mouse.X - 0.9f;
            h.Until(() => h.Mouse.Now == when);
            Assert.AreEqual(when == Mouse.Act.Nibbling, h.Pounce(true));
        }

        [Test]
        public void FasterCatchIsWorthMore()
        {
            int Catch(float wait)
            {
                var h = new Hunt(9);
                h.Until(() => h.Mouse.Settled);
                h.X = h.Mouse.X - 0.9f;
                for (float s = 0f; s < wait || h.Mouse.Now != Mouse.Act.Nibbling; s += Dt) h.Step(false, true);
                Assert.IsTrue(h.Pounce(true));
                return h.Mouse.LastPoints;
            }
            Assert.AreEqual(Mouse.Worth(MouseKind.House) * 3, Catch(0f));
            Assert.Less(Catch(6f), Catch(0f));
            Assert.AreEqual(Mouse.Worth(MouseKind.House), Catch(15f));
        }

        [Test]
        public void SnapPounceWorksEvenWhileItLooks()
        {
            var h = new Hunt(9);
            h.Mouse.Stats = new HuntStats { Snap = true };
            h.Until(() => h.Mouse.Settled);
            h.X = h.Mouse.X - 0.9f;
            h.Until(() => h.Mouse.Now == Mouse.Act.Watching);
            Assert.IsTrue(h.Pounce(true));
        }

        [Test]
        public void SecondPounceWorksOnceAfterAMissAndKeepsTheStreak()
        {
            var h = new Hunt(9);
            h.Mouse.Carry(5, 3, 0);
            h.Mouse.Stats = new HuntStats { Second = true };
            h.Until(() => h.Mouse.Settled);
            h.X = h.Mouse.X - 0.9f;
            h.Until(() => h.Mouse.Now == Mouse.Act.Watching);
            Assert.IsFalse(h.Pounce(true));
            h.Until(() => h.Mouse.Now == Mouse.Act.Cowering, most: 1f);
            Assert.IsTrue(h.Pounce(true));
            Assert.AreEqual(4, h.Mouse.Streak);
        }

        [Test]
        public void CoweringMouseRunsAwayIfLeftAlone()
        {
            var h = new Hunt(9);
            h.Mouse.Stats = new HuntStats { Second = true };
            h.Until(() => h.Mouse.Now == Mouse.Act.Watching);
            h.Pounce(true);
            h.Until(() => h.Mouse.Now == Mouse.Act.Cowering, most: 1f);
            h.Until(() => !h.Mouse.Present, most: 5f);
            Assert.AreEqual(1, h.Mouse.Escaped);
        }

        [Test]
        public void ShortPounceMissesAndItEscapes()
        {
            var h = new Hunt(9);
            h.Until(() => h.Mouse.Settled);
            Assert.IsFalse(h.Pounce(false));
            Assert.AreEqual(1, h.Mouse.Escaped);
        }

        [Test]
        public void GoingTooNearScaresItEvenWhenCreeping()
        {
            var h = new Hunt(9);
            h.Until(() => h.Mouse.Settled);
            h.X = h.Mouse.X - Mouse.TooClose - 0.01f;
            for (float s = 0f; s < 0.2f; s += Dt) h.Step(true, true);
            Assert.AreEqual(Mouse.Act.Fleeing, h.Mouse.Now);
        }

        [Test]
        public void CaughtMouseSlipsAwayAndAnotherComes()
        {
            var h = new Hunt(2);
            Assert.IsTrue(h.Round(0.3f));
            Assert.AreEqual(Mouse.Act.Held, h.Mouse.Now);
            h.Until(() => h.Mouse.Now == Mouse.Act.Fleeing);
            h.Until(() => !h.Mouse.Present);
            Assert.AreEqual((1, 1, 0), (h.Mouse.Caught, h.Mouse.Streak, h.Mouse.Escaped));
            h.Until(() => h.Mouse.Settled);
            Assert.Greater(h.Gap, 1.2f);
        }

        [Test]
        public void EscapeEndsTheStreakButKeepsTheCount()
        {
            var h = new Hunt(2);
            Assert.IsTrue(h.Round(0.3f));
            h.Until(() => h.Mouse.Settled);
            h.Mouse.Startle(h.X);
            Assert.AreEqual((1, 0, 1), (h.Mouse.Caught, h.Mouse.Streak, h.Mouse.Escaped));
        }

        [Test]
        public void ComesOnlyWhereTheWallIsLevelAllTheWay()
        {
            var h = new Hunt(4, x => x > 4f ? 1.5f : 1f);
            for (float s = 0f; s < 10f; s += Dt) h.Step(false, true);
            Assert.IsFalse(h.Mouse.Present);
            h.Cat.Facing = -1;
            h.X = 3.5f;
            h.Until(() => h.Mouse.Settled);
            Assert.Less(h.Mouse.X, h.X);
        }

        [Test]
        public void MovesSmoothlyFromComingToLeaving()
        {
            var h = new Hunt(6);
            h.Until(() => h.Mouse.Present);
            float x = h.Mouse.X, y = h.Mouse.Y;
            for (float s = 0f; s < 6f; s += Dt)
            {
                h.Step(s > 2f, false);
                if (!h.Mouse.Present) break;
                Assert.Less(Math.Abs(h.Mouse.X - x) + Math.Abs(h.Mouse.Y - y), 8f * Dt);
                (x, y) = (h.Mouse.X, h.Mouse.Y);
            }
        }

        [Test]
        public void QuickPlayersKeepCatchingAndSlowOnesMissOnceItGetsWary()
        {
            // 反応の遅さごとの、捕れた割合と、1匹にかかる秒数。難しさの目安（表は、テストの出力に出る）
            float Rate(float reaction)
            {
                int caught = 0, rounds = 0, best = 0;
                float clock = 0f;
                for (uint seed = 1; seed <= 20; seed++)
                {
                    var h = new Hunt(seed);
                    for (int i = 0; i < 12; i++, rounds++)
                    {
                        if (h.X > 8f) h.X = 3f;
                        if (h.Round(reaction)) caught++;
                        best = Math.Max(best, h.Mouse.Streak);
                        h.Until(() => !h.Mouse.Present);
                    }
                    clock += h.Clock;
                }
                TestContext.WriteLine($"反応 {reaction:F2}秒: {100f * caught / rounds:F0}%、1回 {clock / rounds:F1}秒、最長の連続 {best}");
                return caught / (float)rounds;
            }
            Assert.Greater(Rate(0.3f), 0.95f);
            float slow = Rate(0.5f);
            Rate(0.6f);
            Assert.Less(Rate(0.75f), slow);
        }

        [Test]
        public void FrozenCatHoldsTheStepUntilReleased()
        {
            var t = CatBodyTests.Ground(x => 1f);
            var b = new CatBody(t, 3f, 2f);
            var m = new CatMotion { SitDownSeconds = 1f };
            void Run(float seconds, float speed)
            {
                for (float s = 0f; s < seconds; s += Dt)
                {
                    b.Step(t, Dt, speed, 0f);
                    m.Advance(b, Dt);
                }
            }
            Run(1f, Creep);
            m.Frozen = true;
            Run(0.1f, 0f);
            float phase = m.WalkPhase;
            Run(3f, 0f);
            Assert.AreEqual(CatClip.Walk, m.Clip);
            Assert.AreEqual(phase, m.WalkPhase, 1e-4f);
            m.Frozen = false;
            Run(0.5f, 0f);
            Assert.AreEqual(CatClip.Idle, m.Clip);
        }
    }
}
