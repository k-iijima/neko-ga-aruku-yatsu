using NUnit.Framework;
using UnityEngine;
using Window.App;
using Window.Core;

namespace Window.Tests
{
    /// <summary>跳ぶ入力の取りこぼしがないこと。ネコの絵（追跡しない Assets/DevData）がない環境では飛ばす。</summary>
    public sealed class JumpInputTests
    {
        const float Dt = 1f / 60f;

        static CatDirector Walking()
        {
            Assume.That(Resources.Load<TextAsset>("Cat/walk/meta"), Is.Not.Null, "ネコの絵がない");
            const int cols = 800, rows = 120, top = 50;
            var cells = new byte[cols * rows];
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++) cells[r * cols + c] = (byte)(r < top ? 1 : 0);
            var terrain = new TerrainGrid(cols, rows, 0f, 0f, 0.02f, cells);
            var director = new CatDirector(terrain, new LaneData { x0 = 0f, step = 16f, z = new[] { 3f, 3f } }, CatClips.FromResources("Cat"), new CatDirector.Settings
            {
                Mpp = 0.00125f, Speed = 0.6f, FovDeg = 60f, Follow = -1f, Start = new Vector3(3f, 1f, 0f), Seed = 1, MinX = 1f, MaxX = 15f,
            });
            director.Move = 1;
            for (int i = 0; i < 240; i++) director.Advance(Dt);
            Assert.AreEqual(CatManeuver.None, director.Body.Maneuver);
            return director;
        }

        static void JumpUntil(CatDirector d, float progress)
        {
            Assert.IsTrue(d.Jump());
            for (int i = 0; i < 300 && d.Body.ManeuverProgress < progress; i++) d.Advance(Dt);
            Assert.AreEqual(CatManeuver.JumpOver, d.Body.Maneuver);
        }

        static bool JumpsAgain(CatDirector d)
        {
            // 進み具合が巻き戻ったら、次の跳びが始まっている
            float last = d.Body.ManeuverProgress;
            for (int i = 0; i < 90; i++)
            {
                d.Advance(Dt);
                bool jumping = d.Body.Maneuver == CatManeuver.JumpOver;
                if (jumping && d.Body.ManeuverProgress < last) return true;
                last = jumping ? d.Body.ManeuverProgress : 1f;
            }
            return false;
        }

        [Test]
        public void JumpPressedJustBeforeLandingHappensOnLanding()
        {
            var d = Walking();
            JumpUntil(d, 0.75f);
            Assert.IsFalse(d.Jump(), "跳んでいる間は、その場では跳ばない");
            Assert.IsTrue(JumpsAgain(d));
        }

        [Test]
        public void JumpPressedRightAfterTakingOffIsNotRepeated()
        {
            var d = Walking();
            JumpUntil(d, 0.2f);
            d.Jump();
            Assert.IsFalse(JumpsAgain(d));
        }
    }
}
