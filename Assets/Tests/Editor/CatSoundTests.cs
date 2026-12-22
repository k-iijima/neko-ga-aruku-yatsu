using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Window.Core;
using Window.View;

namespace Window.Tests
{
    /// <summary>ネコの体の音の合図（CatFoley）と、鳴らし方（SoundPlan）。</summary>
    public class CatSoundTests
    {
        const float Dt = 1f / 120f;

        static List<(CatCue cue, float strength)> Listen(CatFoley foley)
        {
            var heard = new List<(CatCue, float)>();
            foley.Cue = (c, s) => heard.Add((c, s));
            return heard;
        }

        static void Run(TerrainGrid t, CatBody b, CatMotion m, CatFoley f, float seconds, float speed)
        {
            for (float s = 0f; s < seconds; s += Dt)
            {
                b.Step(t, Dt, speed, 0f);
                m.Advance(b, Dt);
                f.Advance(b, m);
            }
        }

        [Test]
        public void WalkingIsSilent()
        {
            var t = CatBodyTests.Ground(x => 1f);
            var b = new CatBody(t, 1f, 2f);
            var f = new CatFoley();
            var heard = Listen(f);
            Run(t, b, new CatMotion(), f, 5f, 0.5f);
            Assert.IsEmpty(heard);
        }

        [Test]
        public void HigherDropLandsLouder()
        {
            float Land(float height)
            {
                var t = CatBodyTests.Ground(x => x < 5f ? 0.5f + height : 0.5f);
                var b = new CatBody(t, 4.5f, 3f);
                var f = new CatFoley();
                var heard = Listen(f);
                Run(t, b, new CatMotion(), f, 3f, 1f);
                Assert.AreEqual(1, heard.Count(h => h.cue == CatCue.Land));
                return heard[0].strength;
            }
            Assert.Greater(Land(1.0f), Land(0.4f));
        }

        [Test]
        public void ClimbingHooksThenScrapesAndEndsQuietly()
        {
            Assert.AreEqual(CatManeuver.Scramble, CatBodyTests.ClimbAt(1.5f, out var b, out var t));
            var f = new CatFoley();
            var heard = Listen(f);
            Run(t, b, new CatMotion(), f, 3f, 0f);
            CollectionAssert.AreEqual(new[] { CatCue.Hook, CatCue.Scrape, CatCue.Scrape, CatCue.Scrape, CatCue.Scrape }, heard.Select(h => h.cue));
        }

        [Test]
        public void SlippingSlidesThenLandsOnce()
        {
            Assert.AreEqual(CatManeuver.Slip, CatBodyTests.ClimbAt(1.9f, out var b, out var t));
            var f = new CatFoley();
            var heard = Listen(f);
            Run(t, b, new CatMotion(), f, 3f, 0f);
            CollectionAssert.AreEqual(new[] { CatCue.Hook, CatCue.Slide, CatCue.Land }, heard.Select(h => h.cue));
        }

        [Test]
        public void SleepingBreathesInAndOutInTurnAndStopsWhenWoken()
        {
            var t = CatBodyTests.Ground(x => 1f);
            var b = new CatBody(t, 3f, 2f);
            var m = new CatMotion { SitDownSeconds = 1f, RiseSeconds = 1f, SitLoopSeconds = 1f, LieDownSeconds = 1f, LieRiseSeconds = 1f, LieLoopSeconds = 1f, CurlSeconds = 1f, StretchSeconds = 1f };
            var f = new CatFoley { SleepLoopSeconds = 4f, InhaleAt = new[] { 0f, 2.6f, 5.2f }, ExhaleAt = new[] { 1.3f, 4f, 6.6f } };
            var heard = Listen(f);
            for (float s = 0f; s < 90f && !m.Asleep; s += Dt) Run(t, b, m, f, Dt * 0.5f, 0f);
            Assert.IsTrue(m.Asleep);
            Assert.LessOrEqual(heard.Count, 1);          // 寝るまでは、息の音はしない
            Run(t, b, m, f, 24f, 0f);                    // 3往復
            Assert.AreEqual(18, heard.Count, 1);
            for (int i = 0; i < heard.Count; i++) Assert.AreEqual(i % 2 == 0 ? CatCue.BreathIn : CatCue.BreathOut, heard[i].cue);
            m.BeginRise();
            int before = heard.Count;
            Run(t, b, m, f, 1f, 0f);
            Assert.AreEqual(before, heard.Count);
        }

        [Test]
        public void PlayerSurvivesMoreSoundsThanItHasVoicesFor()
        {
            var parent = new GameObject("test");
            var clips = AssetDatabase.FindAssets("t:AudioClip", new[] { "Assets/Art/Audio" })
                .Select(id => AssetDatabase.LoadAssetAtPath<AudioClip>(AssetDatabase.GUIDToAssetPath(id))).ToArray();
            var player = new SoundPlayer(parent.transform, clips);
            var town = parent.GetComponentsInChildren<AudioSource>().Single(s => s.loop);
            Assert.AreEqual(SoundPlan.Town, town.clip.name);
            for (int i = 0; i < 40; i++)
            {
                player.Play(new SoundShot { Name = clips[i % clips.Length].name, Volume = 0.1f, Pitch = 1f, Pan = -0.5f, PanTo = 0.5f, Delay = i % 2 * 0.1f });
                player.Advance(0.02f);
            }
            player.Play(new SoundShot { Name = "ない音", Volume = 1f, Pitch = 1f });      // 素材がなくても止まらない
            Assert.AreEqual(12, parent.GetComponentsInChildren<AudioSource>().Count(s => !s.loop && s.clip != null));
            player.Dispose();
            Assert.AreEqual(0, parent.transform.childCount);
            Object.DestroyImmediate(parent);
        }

        [Test]
        public void EveryPlannedSoundExistsAndIsNotRepeatedBackToBack()
        {
            var shots = new List<SoundShot>();
            var plan = new SoundPlan(3) { Play = shots.Add };
            var m = new CatMotion();
            for (float s = 0f; s < 1200f; s += 0.1f) plan.Advance(m, 0.1f);
            foreach (CatCue cue in System.Enum.GetValues(typeof(CatCue)))
                for (int i = 0; i < 30; i++) plan.On(cue, 1f);
            foreach (string name in shots.Select(s => s.Name).Append(SoundPlan.Town).Append("cat_meow").Append("cat_hiss").Distinct())
                Assert.IsTrue(File.Exists($"Assets/Art/Audio/{name}.ogg"), name);
            var lands = shots.Where(s => s.Name.StartsWith("cat_land_")).ToList();
            for (int i = 1; i < lands.Count; i++) Assert.AreNotEqual(lands[i - 1].Name, lands[i].Name);
            foreach (var s in shots) Assert.That(s.Volume, Is.InRange(0.01f, 0.8f), s.Name);
            // 鳥もカラスも車も、20分の間に鳴っている
            foreach (string kind in new[] { "amb_sparrow", "amb_bulbul", "amb_crow", "amb_car" }) Assert.IsTrue(shots.Any(s => s.Name.StartsWith(kind)), kind);
        }
    }
}
