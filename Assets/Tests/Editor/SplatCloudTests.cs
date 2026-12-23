using System;
using System.IO;
using NUnit.Framework;
using Unity.Collections;
using UnityEngine;
using Window.View;

namespace Window.Tests
{
    public class SplatCloudTests
    {
        // tools/splat_export.py と同じ並び: 見出し64バイト、層の表（1層16バイト）、ガウシアン（1個40バイト）
        static NativeArray<byte> File(params float[][] slabsOfXs)
        {
            using var stream = new MemoryStream();
            using var w = new BinaryWriter(stream);
            int total = 0;
            foreach (var xs in slabsOfXs) total += xs.Length;
            w.Write(new[] { (byte)'W', (byte)'S', (byte)'P', (byte)'L' });
            w.Write(2);
            w.Write(total);
            w.Write(1.4f);
            w.Write(0.3f);
            w.Write(-80f);
            w.Write(80f);
            w.Write(slabsOfXs.Length);
            w.Write(new byte[64 - 32]);
            int start = 0;
            for (int i = 0; i < slabsOfXs.Length; i++)
            {
                float far = 10f * (slabsOfXs.Length - i);      // 奥から手前へ: 30〜20、20〜10 …
                w.Write(far - 10f); w.Write(far); w.Write(start); w.Write(slabsOfXs[i].Length);
                start += slabsOfXs[i].Length;
            }
            for (int i = 0; i < slabsOfXs.Length; i++)
            {
                foreach (float x in slabsOfXs[i])
                {
                    w.Write(x); w.Write(0f); w.Write(10f * (slabsOfXs.Length - i) - 5f);
                    for (int k = 0; k < 6; k++) w.Write(0.01f);
                    w.Write(0xFFFFFFFFu);
                }
            }
            return new NativeArray<byte>(stream.ToArray(), Allocator.Temp);
        }

        [Test]
        public void ReadsHeaderAndSlabs()
        {
            using var cloud = new SplatCloud(File(new[] { -5f, 0f, 5f }, new[] { 1f, 2f }));
            Assert.AreEqual(5, cloud.Count);
            Assert.AreEqual(1.4f, cloud.TrackHeight);
            Assert.AreEqual(0.3f, cloud.TrackDepth);
            Assert.AreEqual(-80f, cloud.TrackMinX);
            Assert.AreEqual(80f, cloud.TrackMaxX);
            Assert.AreEqual(2, cloud.Slabs.Length);
            Assert.AreEqual(20f, cloud.Slabs[0].ZFar);
            Assert.AreEqual(10f, cloud.Slabs[0].ZNear);
            Assert.AreEqual(3, cloud.Slabs[1].Start);
        }

        // 画面の横に入る範囲だけを、層ごとに取り出す
        [Test]
        public void RangePicksOnlyVisibleX()
        {
            using var cloud = new SplatCloud(File(new[] { -5f, 0f, 5f, 9f }, new[] { 1f, 2f, 30f }));
            cloud.Range(cloud.Slabs[0], -1f, 6f, out int first, out int count);
            Assert.AreEqual(1, first);
            Assert.AreEqual(2, count);
            cloud.Range(cloud.Slabs[1], 1.5f, 100f, out first, out count);
            Assert.AreEqual(5, first);
            Assert.AreEqual(2, count);
            cloud.Range(cloud.Slabs[0], 50f, 60f, out _, out count);
            Assert.AreEqual(0, count);
        }

        static SplatView Look(float x) => new SplatView
        {
            Position = new Vector3(x, 1.4f, 0.3f), WorldToView = Matrix4x4.identity, Fx = 1000f, Fy = 1000f, Cx = 480f, CyUp = 200f, CullSides = true,
        };

        // 粒はどれも高さ 0、奥行き 15 と 5。カメラの高さは 1.4 なので、写る高さは 奥が -0.095、手前が -0.30（標準偏差は 0.1m）
        [Test]
        public void PickerKeepsOnlyWhatIsOnScreenInTheSameOrder()
        {
            using var cloud = new SplatCloud(File(new[] { -20f, -5f, 0f, 5f, 20f }, new[] { -1f, 0f, 1f, 9f }));
            var view = Look(0f);
            Assert.IsTrue(cloud.Picker.Fits(view, 960));
            int Count(SplatView v)
            {
                cloud.Picker.Begin();
                cloud.Picker.Pick(v, 960, 400, float.MinValue, float.MaxValue, out int first, out int count);
                Assert.AreEqual(0, first);
                cloud.Picker.Upload();
                var ids = new uint[count];
                if (count > 0) cloud.Picker.List.GetData(ids, 0, 0, count);
                for (int i = 1; i < count; i++) Assert.Greater(ids[i], ids[i - 1], "奥から手前の順が崩れた");
                return count;
            }
            Assert.AreEqual(3, Count(view), "奥の -5〜5 だけ。手前の列は、画面のすぐ下に外れる");
            view.CyUp = 350f;                        // 下まで写すと、手前の -1〜1 も入る
            Assert.AreEqual(6, Count(view));
            view.CyUp = -200f;                       // 写す高さは 0.2 から上。どちらも画面の下に外れる
            Assert.AreEqual(0, Count(view));
        }

        [Test]
        public void PickerStepsAsideWhenTheViewOrTheSceneIsNotWhatItWasBuiltFor()
        {
            using var cloud = new SplatCloud(File(new[] { 0f }, new[] { 0f }));
            var raised = Look(0f);
            raised.Position += Vector3.up * 0.1f;
            Assert.IsFalse(cloud.Picker.Fits(raised, 960));
            cloud.Break(new Bounds(new Vector3(0f, 0f, 5f), Vector3.one), 1f);
            Assert.IsFalse(cloud.Picker.Fits(Look(0f), 960));
            cloud.Restore();
            Assert.IsTrue(cloud.Picker.Fits(Look(0f), 960));
        }

        [Test]
        public void RejectsOtherFiles()
        {
            var junk = new NativeArray<byte>(new byte[128], Allocator.Temp);
            Assert.Throws<InvalidOperationException>(() => new SplatCloud(junk));
        }
    }
}
