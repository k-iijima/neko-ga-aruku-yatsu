using NUnit.Framework;
using Window.Core;

namespace Window.Tests
{
    public class ViewMathTests
    {
        const float Fov = RoadSpec.HorizontalFovDeg;

        [Test]
        public void VisibleWidthGrowsWithDistance()
        {
            Assert.AreEqual(27.49f, ViewMath.VisibleWidth(20f, Fov), 0.05f);
            Assert.AreEqual(2f * ViewMath.VisibleWidth(10f, Fov), ViewMath.VisibleWidth(20f, Fov), 0.001f);
        }

        // 隣の壁（約4m）では、障害物が見えてから届くまでが人の反応より短い。
        // 忍者の走る線を決めるときの根拠（docs/決定ログ.md 2026-12-20）。
        [Test]
        public void NearWallLeavesNoTimeToReact()
        {
            float lead = ViewMath.LeadTime(RoadSpec.ParapetBaseDistance, Fov, RoadSpec.SpeedMps, 1f / 3f);
            Assert.Less(lead, 0.2f);
        }

        [Test]
        public void WallTwentyMetersAwayLeavesTimeToReact()
        {
            float lead = ViewMath.LeadTime(20f, Fov, RoadSpec.SpeedMps, 1f / 3f);
            Assert.Greater(lead, 0.8f);
        }

        [Test]
        public void EyeLevelIsAtScreenCenter()
        {
            float vfov = ViewMath.VerticalFov(Fov, 16f / 9f);
            Assert.AreEqual(0.5f, ViewMath.ScreenY(RoadSpec.EyeHeight, 20f, RoadSpec.EyeHeight, vfov), 0.0001f);
            Assert.AreEqual(42.3f, vfov, 0.1f);
        }

        [Test]
        public void BlurIsLargerForNearObjects()
        {
            float near = ViewMath.BlurFraction(4f, Fov, RoadSpec.SpeedMps, 1f / 250f);
            float far = ViewMath.BlurFraction(20f, Fov, RoadSpec.SpeedMps, 1f / 250f);
            Assert.AreEqual(5f, near / far, 0.001f);
        }
    }
}
