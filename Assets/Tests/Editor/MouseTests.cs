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
            h.Mouse.Hear(h.X, true);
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
        public void VoiceFreezesTheMouseOncePerMouseAndTheCatMayWalkUpToIt()
        {
            var h = new Hunt(5);
            h.Mouse.Stats = new HuntStats { Freeze = 1.2f };
            h.Until(() => h.Mouse.Now == Mouse.Act.Nibbling);
            // 声は、聞こえている間 毎回呼ばれる。その間は、すくんだまま
            for (float s = 0f; s < 1.6f; s += Dt)
            {
                h.Mouse.Hear(h.X, s == 0f);
                h.Step(false, true);
            }
            Assert.AreEqual(Mouse.Act.Frozen, h.Mouse.Now);
            for (float s = 0f; s < 1.1f; s += Dt) h.Step(true, false);           // ふつうに歩いても逃げない
            Assert.AreEqual(Mouse.Act.Frozen, h.Mouse.Now);
            h.Until(() => h.Mouse.Now == Mouse.Act.Nibbling, most: 0.3f);
            h.Mouse.Hear(h.X, true);                                             // 2回目は、すくまず、顔を上げるだけ
            h.Mouse.Hear(h.X, false);
            Assert.AreEqual(Mouse.Act.Listening, h.Mouse.Now);
            Assert.AreEqual(0, h.Mouse.Escaped);
        }

        [Test]
        public void PounceOnAFrozenMouseWorks()
        {
            var h = new Hunt(5);
            h.Mouse.Stats = new HuntStats { Freeze = 1.2f };
            h.Until(() => h.Mouse.Now == Mouse.Act.Nibbling);
            h.Mouse.Hear(h.X, true);
            Assert.IsTrue(h.Pounce(true));
        }

        [Test]
        public void CallingBringsTheNextMouseSooner()
        {
            float Wait(bool call)
            {
                var h = new Hunt(9);
                h.Mouse.Stats = new HuntStats { Lure = 1.8f };
                h.Until(() => h.Mouse.Settled);
                h.Mouse.Stats.Freeze = 0f;
                h.Mouse.Hear(h.X, true);                                         // すくむ強化がないうちは、いる時に鳴くと逃げる
                h.Until(() => !h.Mouse.Present);
                float from = h.Clock;
                if (call) h.Mouse.Hear(h.X, true);
                h.Until(() => h.Mouse.Present);
                return h.Clock - from;
            }
            Assert.Less(Wait(true), 0.6f);
            Assert.Greater(Wait(false), 1.5f);
        }

        [Test]
        public void BrownRatShakesOffTheFirstPounceUnlessThePawsAreBig([Values(false, true)] bool strong)
        {
            var h = new Hunt(3);
            h.Mouse.Stats = new HuntStats { Brown = true, Strong = strong };
            h.Mouse.Invite(MouseKind.Brown);
            h.Mouse.Carry(10, 3, 0);
            h.Until(() => h.Mouse.Now == Mouse.Act.Nibbling);
            Assert.AreEqual(MouseKind.Brown, h.Mouse.Kind);
            Assert.AreEqual(strong, h.Pounce(true));
            if (strong) return;
            h.Until(() => h.Mouse.Now == Mouse.Act.Cowering, most: 1.5f);
            Assert.That(h.Gap, Is.InRange(0.35f, 1f), "その場から、もう一度届く");
            Assert.IsTrue(h.Pounce(true));
            Assert.AreEqual((11, 4, 0), (h.Mouse.Caught, h.Mouse.Streak, h.Mouse.Escaped));
        }

        [Test]
        public void WoodMouseHopsAwayAfterALookButStaysWithinReachOfTheScreen()
        {
            var h = new Hunt(3);
            h.Mouse.Stats = new HuntStats { Wood = true };
            h.Mouse.Invite(MouseKind.Wood);
            h.Mouse.Carry(10, 0, 0);
            h.Until(() => h.Mouse.Settled);
            float at = h.Mouse.X, top = 0f;
            for (float s = 0f; s < 20f; s += Dt)
            {
                h.Step(false, true);
                if (h.Mouse.Hopping) top = Math.Max(top, h.Mouse.Y - 1f);
                Assert.IsTrue(h.Mouse.Present);
            }
            Assert.That(h.Mouse.X - at, Is.InRange(0.4f, 0.62f));               // 2回まで
            Assert.Greater(top, 0.03f);
        }

        [Test]
        public void TwinsAreCaughtTogetherForBothScores()
        {
            var h = new Hunt(3);
            h.Mouse.Invite(MouseKind.Roof, true);
            h.Mouse.Carry(10, 0, 0);
            h.Until(() => h.Mouse.Now == Mouse.Act.Nibbling);
            Assert.IsTrue(h.Mouse.Twin);
            float bonus = h.Mouse.Bonus;
            Assert.IsTrue(h.Pounce(true));
            Assert.AreEqual((12, 2), (h.Mouse.Caught, h.Mouse.Streak));
            Assert.AreEqual(30 * bonus * 2.1f, h.Mouse.LastPoints, 3f);
        }

        [Test]
        public void DrivenMiceComeOneAfterAnotherAndCower()
        {
            var h = new Hunt(6);
            h.Mouse.Stats = new HuntStats { Herd = 2, Cower = 1.8f };
            h.Mouse.Carry(10, 0, 0);
            h.Mouse.Drive();
            for (int i = 0; i < 2; i++)
            {
                float from = h.Clock;
                h.Until(() => h.Mouse.Settled, most: 3.5f);
                Assert.AreEqual(Mouse.Act.Frozen, h.Mouse.Now, "追い上げられたネズミは、すくんでいる");
                Assert.IsTrue(h.Pounce(true));
                h.Until(() => !h.Mouse.Present);
            }
            h.Until(() => h.Mouse.Settled);
            Assert.AreEqual(Mouse.Act.Nibbling, h.Mouse.Now, "その次は、ふつうに来る");
        }

        [Test]
        public void DrivenMouseStopsCoweringAfterAWhile()
        {
            var h = new Hunt(6);
            h.Mouse.Stats = new HuntStats { Herd = 1, Cower = 1.2f };
            h.Mouse.Drive();
            h.Until(() => h.Mouse.Now == Mouse.Act.Frozen);
            float from = h.Clock;
            h.Until(() => h.Mouse.Now == Mouse.Act.Nibbling);
            Assert.AreEqual(1.2f, h.Clock - from, 0.05f);
        }

        [Test]
        public void EveryThirdCatchInARowIsAJackpot()
        {
            var h = new Hunt(8);
            h.Mouse.Stats = new HuntStats { Third = true, Chain = 0.2f, ChainMost = 3f };
            var third = new System.Collections.Generic.List<bool>();
            for (int i = 0; i < 6; i++)
            {
                Assert.IsTrue(h.Round(0.3f), i.ToString());
                third.Add(h.Mouse.LastThird);
                h.Until(() => !h.Mouse.Present);
            }
            CollectionAssert.AreEqual(new[] { false, false, true, false, false, true }, third);
            Assert.AreEqual(1.4f * 3f, h.Mouse.Stats.ChainBonus(3), 1e-4f);
            Assert.AreEqual(3f, h.Mouse.Stats.ChainBonus(50), 1e-4f);              // 上限
        }

        [Test]
        public void EyesLengthenTheWarningAndKeepTheNutBig()
        {
            float Warning(HuntStats stats)
            {
                var h = new Hunt(4);
                h.Mouse.Stats = stats;
                h.Until(() => h.Mouse.Now == Mouse.Act.Listening);
                float from = h.Clock;
                h.Until(() => h.Mouse.Now == Mouse.Act.Watching);
                return h.Clock - from;
            }
            Assert.AreEqual(0.24f, Warning(new HuntStats { Warn = 0.24f }) - Warning(new HuntStats()), 0.02f);
            float After(float savor)
            {
                var h = new Hunt(4);
                h.Mouse.Stats = new HuntStats { Savor = savor };
                h.Until(() => h.Mouse.Settled);
                for (float s = 0f; s < 5f; s += Dt) h.Step(false, true);
                return h.Mouse.Bonus;
            }
            Assert.AreEqual(new HuntStats().Swift, After(2.4f), 0.01f);
            Assert.Less(After(0f), 2.6f);
        }

        [Test]
        public void RightEyeBringsRicherMice()
        {
            double Average(HuntStats stats)
            {
                double sum = 0;
                var m = new Mouse(77) { Stats = stats };
                for (int i = 0; i < 4000; i++)
                {
                    m.Carry(30, 0, 0);
                    sum += Mouse.Worth(m.Kind) * (m.Twin ? 2 : 1);
                }
                TestContext.WriteLine($"1匹の点の平均 {sum / 4000:F1}");
                return sum / 4000;
            }
            double plain = Average(new HuntStats()), wood = Average(new HuntStats { Wood = true }), full = Average(new HuntStats { Wood = true, Brown = true, Rare = 6, Whites = true });
            Assert.Greater(wood, plain);
            Assert.Greater(full, wood * 1.5);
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
