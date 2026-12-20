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

        [Test]
        public void RejectsOtherFiles()
        {
            var junk = new NativeArray<byte>(new byte[128], Allocator.Temp);
            Assert.Throws<InvalidOperationException>(() => new SplatCloud(junk));
        }
    }
}
