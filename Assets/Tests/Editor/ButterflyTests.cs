using System;
using NUnit.Framework;
using Window.Core;

namespace Window.Tests
{
    /// <summary>塀に来るチョウの動きと、ネコがつつく仕草。</summary>
    public class ButterflyTests
    {
        const float Dt = 1f / 120f;

        [Test]
        public void LandsOnTheSpotAndNeverJumps([Values(1, -1)] int side, [Values(1u, 7u, 99u)] uint seed)
        {
            var b = new Butterfly(seed);
            b.Come(2f, 0.5f, 3f, side);
            Assert.Greater((b.X - 2f) * side, 1f);          // 来る側の、画面の外から
            float x = b.X, y = b.Y, z = b.Z;
            void Step()
            {
                b.Advance(Dt);
                if (!b.Present) return;
                double moved = Math.Sqrt((b.X - x) * (b.X - x) + (b.Y - y) * (b.Y - y) + (b.Z - z) * (b.Z - z));
                Assert.Less(moved, 4f * Dt);                // 毎秒4m より速く動かない（位置が飛ばない）
                Assert.GreaterOrEqual(b.Y, 0.5f - 1e-3f);   // 塀にめり込まない
                x = b.X;
                y = b.Y;
                z = b.Z;
            }
            for (float s = 0f; s < Butterfly.ComeSeconds + 1f; s += Dt) Step();
            Assert.IsTrue(b.Resting);
            Assert.AreEqual(2f, b.X, 1e-3f);
            Assert.AreEqual(0.5f, b.Y, 1e-3f);
            b.Startle();
            for (float s = 0f; s < 1f; s += Dt) Step();
            Assert.IsTrue(b.Resting);
            Assert.Greater((b.X - 2f) * side, 0.003f);      // つつかれて、少し先へずれる
            b.Leave(false);
            for (float s = 0f; s < 1.4f; s += Dt) Step();
            Assert.Greater(b.Y, 0.8f);
            for (float s = 0f; s < 5f; s += Dt) Step();
            Assert.IsFalse(b.Present);
        }

        [Test]
        public void LeavingInAHurryStartsFromWhereverItIs()
        {
            var b = new Butterfly(5);
            b.Come(2f, 0.5f, 3f, 1);
            for (float s = 0f; s < 1.5f; s += Dt) b.Advance(Dt);
            float x = b.X, y = b.Y;
            b.Leave(true);
            b.Advance(Dt);
            Assert.AreEqual(x, b.X, 0.03f);
            Assert.AreEqual(y, b.Y, 0.03f);
        }

        static CatMotion Seated(out CatBody body, out TerrainGrid terrain)
        {
            terrain = CatBodyTests.Ground(x => 1f);
            body = new CatBody(terrain, 3f, 2f);
            var m = new CatMotion { SitDownSeconds = 1f, RiseSeconds = 1f, WashSeconds = 4f, SitLoopSeconds = 1f, LieDownSeconds = 1f, LieLoopSeconds = 1f, PokeSeconds = 8f };
            Run(m, body, terrain, 8f);
            Assert.AreEqual(CatClip.Sit, m.Clip);
            return m;
        }

        static void Run(CatMotion m, CatBody b, TerrainGrid t, float seconds)
        {
            for (float s = 0f; s < seconds; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                m.Advance(b, Dt);
            }
        }

        [Test]
        public void SeatedCatPokesOnlyWhileTemptedThenSitsAgain()
        {
            var m = Seated(out var b, out var t);
            m.Tempted = true;
            Run(m, b, t, 2.1f);                             // 座っている絵が、最初の姿勢に戻るまで待つ
            Assert.AreEqual(CatClip.Poke, m.Clip);
            m.Tempted = false;
            Run(m, b, t, 8f);
            Assert.AreEqual(CatClip.Sit, m.Clip);
            Run(m, b, t, CatMotion.WashFirst - 2.5f);       // 遊んだすぐ後には、顔を洗わない
            Assert.AreEqual(CatClip.Sit, m.Clip);
        }

        [Test]
        public void PressingWhilePokingDrawsThePawBackBeforeStanding([Values(0.3f, 2f, 3.9f, 4.5f, 7.5f)] float at)
        {
            var m = Seated(out var b, out var t);
            m.Tempted = true;
            Run(m, b, t, 2.1f + at);
            Assert.AreEqual(CatClip.Poke, m.Clip);
            Assert.IsTrue(m.BeginRise());
            Assert.IsTrue(m.Withdrawing);
            float last = m.Time;
            for (float s = 0f; s < 1f && m.Clip == CatClip.Poke; s += Dt)
            {
                Run(m, b, t, Dt * 0.5f);
                if (m.Clip != CatClip.Poke) break;
                Assert.Less(Math.Abs(m.Time - last), 0.01f);                        // 絵は飛ばない
                last = m.Time;
            }
            Assert.Less(Math.Min(last, 1f - last), 0.01f);                         // 座った姿に戻ってから立つ
            Assert.AreEqual(CatClip.Rise, m.Clip);
            Run(m, b, t, 1.1f);
            Assert.IsFalse(m.Seated);
        }
    }
}
