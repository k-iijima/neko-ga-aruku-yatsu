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
        // tools/splat_export.py と同じ並び: 見出し64バイト、1個40バイト、奥から手前の順
        static NativeArray<byte> File(params float[] depths)
        {
            using var stream = new MemoryStream();
            using var w = new BinaryWriter(stream);
            w.Write(new[] { (byte)'W', (byte)'S', (byte)'P', (byte)'L' });
            w.Write(1);
            w.Write(depths.Length);
            w.Write(1.4f);
            w.Write(0.3f);
            w.Write(-80f);
            w.Write(80f);
            w.Write(new byte[64 - 28]);
            foreach (float z in depths)
            {
                w.Write(0f); w.Write(0f); w.Write(z);
                for (int i = 0; i < 6; i++) w.Write(0.01f);
                w.Write(0xFFFFFFFFu);
            }
            return new NativeArray<byte>(stream.ToArray(), Allocator.Temp);
        }

        [Test]
        public void ReadsHeader()
        {
            using var cloud = new SplatCloud(File(30f, 20f, 10f));
            Assert.AreEqual(3, cloud.Count);
            Assert.AreEqual(1.4f, cloud.TrackHeight);
            Assert.AreEqual(0.3f, cloud.TrackDepth);
            Assert.AreEqual(-80f, cloud.TrackMinX);
            Assert.AreEqual(80f, cloud.TrackMaxX);
        }

        // 板を奥行き z に立てたとき、これより奥のガウシアンだけが先に描かれる
        [Test]
        public void CountBehindSplitsAtDepth()
        {
            using var cloud = new SplatCloud(File(30f, 20f, 20f, 10f, 5f));
            Assert.AreEqual(0, cloud.CountBehind(40f));
            Assert.AreEqual(1, cloud.CountBehind(25f));
            Assert.AreEqual(1, cloud.CountBehind(20f));
            Assert.AreEqual(3, cloud.CountBehind(15f));
            Assert.AreEqual(5, cloud.CountBehind(1f));
        }

        [Test]
        public void RejectsOtherFiles()
        {
            var junk = new NativeArray<byte>(new byte[128], Allocator.Temp);
            Assert.Throws<InvalidOperationException>(() => new SplatCloud(junk));
        }
    }
}
