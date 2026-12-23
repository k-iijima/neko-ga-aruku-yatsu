using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Window.App;
using Window.View;

namespace Window.Tests
{
    /// <summary>動きのつなぎ目で、体の形が跳ばないこと。</summary>
    public sealed class PoseBlendTests
    {
        const float Dt = 1f / 60f, Seconds = 0.25f;
        static readonly Vector2 Size = new Vector2(0.6f, 0.4f);
        Texture2D _tex;

        [SetUp] public void Make() => _tex = new Texture2D(60, 40);
        [TearDown] public void Drop() => Object.DestroyImmediate(_tex);

        // 立った姿（体の部分の、絵の左下からの画素）。shift は頭と背中、step は足先をずらす量
        static float[] Standing(float shift, float step)
        {
            float[] p =
            {
                50, 36, 56, 30, 54, 28, 46, 33, 41, 31, 30, 32, 21, 31, 17, 28, 12, 24, 8, 20, 3, 22, 18, 24, 48, 24, 40, 18, 26, 18,
                41, 10, 41, 2, 45, 10, 46, 2, 20, 10, 23, 2, 16, 10, 15, 2,
            };
            for (int i = 0; i < PoseBlend.Points; i++) p[i * 2] += i < 15 ? shift : (i % 2 == 0 ? step : step * 0.5f);
            return p;
        }

        static CatClipData Clip(float[] marks) => new CatClipData { Meta = new CatClipMeta { marks_px = marks } };

        [Test]
        public void TheShapeMovesFromTheLastPoseToTheNextWithoutJumping()
        {
            var pose = new PoseBlend();
            CatClipData a = Clip(Standing(0f, 0f)), b = Clip(Standing(3f, 4f));
            Assert.IsFalse(pose.Next(a, 0, _tex, Vector2.zero, Size, Vector2.zero, 0f, false, false, Seconds));
            var from = (Vector2[])pose.Shape.Clone();
            var last = (Vector2[])from.Clone();
            float time = 0f;
            int frames = 0;
            for (bool changed = true; ; changed = false)
            {
                time += Dt;
                bool busy = pose.Next(b, 0, _tex, Vector2.zero, Size, Vector2.zero, time, changed, false, Seconds);
                for (int i = 0; i < PoseBlend.Points; i++) Assert.Less((pose.Shape[i] - last[i]).magnitude, 0.012f, $"点 {i}");
                System.Array.Copy(pose.Shape, last, last.Length);
                if (!busy) break;
                frames++;
                Assert.Less(frames, 30);
                var sprites = new List<SplatSprite>();
                pose.Sprites(sprites, (p, under) => p, 1f);
                Assert.AreEqual(2, sprites.Count);
                // どちらかが必ず不透明（体が透けない）
                Assert.AreEqual(1f, Mathf.Max(sprites[0].Tint.a, sprites[1].Tint.a), 1e-4f);
                foreach (var v in sprites[1].Skin.vertices) Assert.IsFalse(float.IsNaN(v.x) || float.IsNaN(v.y));
            }
            Assert.AreEqual(Seconds, frames * Dt, 2f * Dt);
            Assert.AreEqual(0.03f, last[0].x - from[0].x, 1e-3f);
        }

        [Test]
        public void SwappedLegsAreMatchedToTheNearerOne()
        {
            // 左右の脚が入れ替わっただけの姿勢は、輪郭が同じ。脚を交差させずに、その場に残す
            float[] same = Standing(0f, 0f), swapped = (float[])same.Clone();
            foreach (int leg in new[] { 15, 19 })
                for (int k = 0; k < 4; k++) (swapped[leg * 2 + k], swapped[leg * 2 + 4 + k]) = (swapped[leg * 2 + 4 + k], swapped[leg * 2 + k]);
            var pose = new PoseBlend();
            pose.Next(Clip(same), 0, _tex, Vector2.zero, Size, Vector2.zero, 0f, false, false, Seconds);
            CatClipData next = Clip(swapped);
            for (int f = 1; f < 10; f++)
            {
                pose.Next(next, 0, _tex, Vector2.zero, Size, Vector2.zero, f * Dt, f == 1, false, Seconds);
                Assert.AreEqual(swapped[16 * 2] / 60f * 0.6f - 0.3f, pose.Shape[16].x, 1e-3f);
            }
        }

        [Test]
        public void ClipsWithoutMarksAreLeftToThePlainDissolve()
        {
            var pose = new PoseBlend();
            pose.Next(Clip(Standing(0f, 0f)), 0, _tex, Vector2.zero, Size, Vector2.zero, 0f, false, false, Seconds);
            Assert.IsFalse(pose.Next(Clip(null), 0, _tex, Vector2.zero, Size, Vector2.zero, Dt, true, false, Seconds));
            Assert.IsFalse(pose.Known);
        }
    }
}
