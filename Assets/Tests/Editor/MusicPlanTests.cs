using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Window.View;

namespace Window.Tests
{
    /// <summary>音楽の鳴らし方（MusicPlan）と、鳴らす側（MusicPlayer）。</summary>
    public sealed class MusicPlanTests
    {
        const float Dt = 1f / 60f;

        static void Run(MusicPlan plan, MusicCue cue, float seconds)
        {
            for (float s = 0f; s < seconds; s += Dt) plan.Advance(cue, Dt);
        }

        [Test]
        public void SneakingMusicStopsDeadWhileTheMouseStaresAndPicksUpWhereItLeft()
        {
            var plan = new MusicPlan();
            Run(plan, new MusicCue(), 1f);
            foreach (var t in plan.Tracks) Assert.AreEqual(0f, t.Volume, t.Kind);
            Run(plan, new MusicCue { Prey = true }, 1f);
            Assert.Greater(plan.Sneak.Volume, 0.5f);
            Run(plan, new MusicCue { Prey = true, Stared = true }, 0.1f);
            Assert.AreEqual(0f, plan.Sneak.Volume);
            Run(plan, new MusicCue { Prey = true }, 0.3f);
            Assert.Greater(plan.Sneak.Volume, 0.5f);
            Assert.AreEqual(1, plan.Sneak.Starts, "続きから鳴る");
            Run(plan, new MusicCue(), 1f);
            Assert.AreEqual(0f, plan.Sneak.Volume);
            Run(plan, new MusicCue { Prey = true }, 0.1f);
            Assert.AreEqual(2, plan.Sneak.Starts, "次のネズミでは頭から");
        }

        [Test]
        public void PounceHitsAtOnceThenFanfareOnCatchOrSilenceOnMiss([Values(true, false)] bool caught)
        {
            var plan = new MusicPlan();
            Run(plan, new MusicCue { Prey = true, Caught = 3 }, 1f);
            Assert.AreEqual(0, plan.Catch.Starts, "前から捕っていた数では鳴らない");
            Run(plan, new MusicCue { Prey = true, Caught = 3, Pouncing = true }, 0.2f);
            plan.Advance(new MusicCue { Prey = true, Caught = 3, Pouncing = true, Soaring = true }, Dt);
            Assert.Greater(plan.Pounce.Volume, 0.8f);
            Run(plan, new MusicCue { Prey = true, Caught = 3, Pouncing = true, Soaring = true }, 0.5f);
            Assert.AreEqual(1, plan.Pounce.Starts);
            Assert.AreEqual(0f, plan.Sneak.Volume);
            var after = new MusicCue { Caught = caught ? 4 : 3 };
            plan.Advance(after, Dt);
            Assert.AreEqual(caught ? 1 : 0, plan.Catch.Starts);
            Run(plan, after, 0.3f);
            Assert.AreEqual(0f, plan.Pounce.Volume);
            if (caught) Assert.Greater(plan.Catch.Volume, 0.8f);
            else foreach (var t in plan.Tracks) Assert.AreEqual(0f, t.Volume, t.Kind);
        }

        [Test]
        public void FaceMusicPlaysAloneOnTheUpgradeScreenAndSetsTakeTurns()
        {
            var plan = new MusicPlan();
            Run(plan, new MusicCue(), 0.1f);
            Run(plan, new MusicCue { Caught = 1 }, 0.5f);
            Run(plan, new MusicCue { Caught = 1, Map = true }, 1f);
            Assert.AreEqual("music_face_a", plan.Face.Name);
            foreach (var t in plan.Tracks) Assert.AreEqual(t == plan.Face, t.Volume > 0f, t.Kind);
            Run(plan, new MusicCue { Caught = 1, Round = 1 }, 1f);
            Assert.AreEqual(0f, plan.Face.Volume);
            Run(plan, new MusicCue { Caught = 1, Round = 1, Prey = true }, 1f);
            Assert.AreEqual("music_sneak_b", plan.Sneak.Name);
        }

        [Test]
        public void EveryTrackExistsAndThePlayerFollowsThePlan()
        {
            var plan = new MusicPlan();
            foreach (var t in plan.Tracks)
                foreach (string set in MusicPlan.Sets) Assert.IsTrue(File.Exists($"Assets/Art/Audio/music_{t.Kind}_{set}.ogg"), t.Kind + set);
            var parent = new GameObject("test");
            var clips = AssetDatabase.FindAssets("t:AudioClip", new[] { "Assets/Art/Audio" })
                .Select(id => AssetDatabase.LoadAssetAtPath<AudioClip>(AssetDatabase.GUIDToAssetPath(id))).ToArray();
            var player = new MusicPlayer(parent.transform, clips, plan);
            var sneak = parent.GetComponentsInChildren<AudioSource>()[0];
            foreach (bool stared in new[] { false, true, false })
            {
                for (int i = 0; i < 30; i++)
                {
                    plan.Advance(new MusicCue { Prey = true, Stared = stared }, Dt);
                    player.Apply();
                }
                Assert.AreEqual("music_sneak_a", sneak.clip.name);
                Assert.IsTrue(sneak.loop);
                Assert.AreEqual(plan.Sneak.Volume, sneak.volume, 1e-4f);
            }
            player.Dispose();
            Assert.AreEqual(0, parent.transform.childCount);
            Object.DestroyImmediate(parent);
        }
    }
}
