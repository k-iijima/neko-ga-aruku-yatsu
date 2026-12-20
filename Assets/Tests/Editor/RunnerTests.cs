using NUnit.Framework;
using Window.Core;

namespace Window.Tests
{
    public class RunnerTests
    {
        [Test]
        public void JumpGoesUpAndComesBack()
        {
            var r = new Runner();
            Assert.IsTrue(r.Jump());
            float top = 0f;
            int steps = 0;
            do
            {
                r.Advance(1f / 120f, 20f);
                top = System.Math.Max(top, r.Height);
                steps++;
            } while (!r.Grounded && steps < 1000);
            Assert.Greater(top, 1.2f);
            Assert.Less(top, 2.2f);
            Assert.AreEqual(0f, r.Height);
            Assert.Less(steps / 120f, 1.0f);
        }

        [Test]
        public void CannotJumpInTheAir()
        {
            var r = new Runner();
            r.Jump();
            r.Advance(0.1f, 20f);
            Assert.IsFalse(r.Jump());
        }

        [Test]
        public void DistanceGrowsWithSpeed()
        {
            var r = new Runner();
            r.Advance(0.5f, 20f);
            Assert.AreEqual(10f, r.Distance, 1e-4f);
        }
    }
}
