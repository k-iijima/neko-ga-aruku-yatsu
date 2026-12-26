using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine.TextCore.LowLevel;
using Window.App;
using Window.Core;
using Window.View;

namespace Window.Tests
{
    /// <summary>猫の顔の強化と、その記録。</summary>
    public class HuntNetTests
    {
        const int All = 74;

        [Test]
        public void EyeRingOpensFromBothSidesAndLeadsToTheEar()
        {
            var net = new HuntNet();
            net.Earn(1000000);
            foreach (string id in new[] { "nose", "eyeL0", "eyeL7", "eyeL6" }) Assert.IsTrue(net.Buy(id), id);
            Assert.IsFalse(net.Buy("pupilL"));                     // 瞳は、下か上から
            Assert.IsFalse(net.Buy("earL0"));
            Assert.IsTrue(net.Buy("eyeL5"));                       // 反対回り（1〜4）を取っていなくても、上へ行ける
            Assert.IsTrue(net.Buy("pupilL"));
            Assert.IsTrue(net.Buy("earL0"));
            Assert.IsTrue(net.Buy("eyeL4"), "上から降りてきてもよい");
            Assert.AreEqual(8, net.Fresh.Count);
        }

        [Test]
        public void EveryPointCanBeReachedFromTheNose()
        {
            var net = new HuntNet();
            net.Earn(1000000);
            Assert.AreEqual(All, HuntNet.Nodes.Count);
            Assert.AreEqual(All, HuntNet.Nodes.Select(n => n.Id).Distinct().Count());
            while (HuntNet.Nodes.FirstOrDefault(n => net.CanBuy(n)) is HuntNet.Node next) Assert.IsTrue(net.Buy(next.Id));
            Assert.AreEqual(All, net.Count);
            Assert.AreEqual(1000000 - HuntNet.Nodes.Sum(n => n.Cost), net.Points);
        }

        [Test]
        public void BuyingNeedsTheNeighbourAndTheScoreAndNeverChargesTwice()
        {
            var net = new HuntNet();
            net.Earn(100);
            Assert.IsFalse(net.Buy("mouth"));                      // 隣（鼻）がまだ
            Assert.IsTrue(net.Buy("nose"));
            Assert.IsFalse(net.Buy("nose"));                       // もう取ってある
            Assert.AreEqual(60, net.Points);
            Assert.IsTrue(net.Buy("mouth"));
            Assert.IsFalse(net.Buy("mouth1L"));                    // 足りない
            Assert.AreEqual(0, net.Points);
        }

        [Test]
        public void EveryPointChangesSomething()
        {
            var net = new HuntNet();
            net.Earn(1000000);
            string State() => string.Join(",", typeof(HuntStats).GetFields().Select(f => f.GetValue(net.Stats)));
            while (net.Count < All)
            {
                var n = HuntNet.Nodes.First(m => net.CanBuy(m));
                string before = State();
                Assert.IsTrue(net.Buy(n.Id), n.Id);
                Assert.AreNotEqual(before, State(), n.Id);
            }
        }

        [Test]
        public void PointsOnTheMapAreFarEnoughApartToTap()
        {
            foreach (var a in HuntNet.Nodes)
                foreach (var b in HuntNet.Nodes)
                    if (a != b) Assert.Greater(Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y)), 60.0, a.Id + " " + b.Id);
        }

        [Test]
        public void FirstPointComesAfterAboutTwoCatchesAndTheMapFillsAtASteadyPace()
        {
            // 1周で4匹。9割を捕り、食べ始めから5秒かかる人が、いつも、取れる中でいちばん安い点を取る
            var net = new HuntNet();
            var random = new Random(3);
            int laps = 0, caught = 0, streak = 0, dry = 0, longestDry = 0, first = 0;
            while (net.Count < All && laps < 200)
            {
                laps++;
                for (int i = 0; i < 4 + net.Stats.Herd; i++)
                {
                    if (random.NextDouble() > 0.9) { streak = 0; continue; }
                    caught++;
                    streak++;
                    var mouse = new Mouse((uint)random.Next(1, 1 << 30)) { Stats = net.Stats };
                    mouse.Carry(caught - 1, 0, 0);
                    double speed = 1 + (net.Stats.Swift - 1) * Math.Min(1.0, 0.715 + net.Stats.Savor / 7);
                    net.Earn((int)(Mouse.Worth(mouse.Kind) * (mouse.Twin ? 2 : 1) * net.Stats.Points * speed * net.Stats.ChainBonus(streak)));
                    if (first == 0 && net.Points >= 40) first = caught;
                }
                int had = net.Count;
                while (HuntNet.Nodes.Where(net.CanBuy).OrderBy(n => n.Cost).FirstOrDefault() is HuntNet.Node next) net.Buy(next.Id);
                dry = net.Count == had ? dry + 1 : 0;
                longestDry = Math.Max(longestDry, dry);
                TestContext.WriteLine($"強化 {laps}周目: {net.Count}点、残り {net.Points}");
            }
            Assert.AreEqual(2, first);
            Assert.That(laps, Is.InRange(22, 45));
            Assert.LessOrEqual(longestDry, 3);                     // 何も取れない周が、4周続かない
        }

        [TestCase(2400, 1080)]
        [TestCase(1920, 1080)]
        [TestCase(1334, 750)]
        public void TappingSelectsThenBuysAndEverythingFitsOnTheScreen(int w, int h)
        {
            var go = new UnityEngine.GameObject("cam", typeof(UnityEngine.Camera));
            var view = new HuntMapView(go.GetComponent<UnityEngine.Camera>(), w, h);
            try
            {
                var net = new HuntNet();
                net.Earn(100);
                view.Show(net);
                foreach (var n in HuntNet.Nodes)
                {
                    var at = view.PlaceOf(n.Id);
                    Assert.That(at.x, Is.InRange(0f, view.BuyPlace.x), n.Id);
                    Assert.That(at.y, Is.InRange(0f, (float)h), n.Id);
                }
                Assert.AreEqual(HuntMapView.Tap.Selected, view.Press(view.PlaceOf("mouth"), net));
                Assert.AreEqual(100, net.Points);                                                    // 選んだだけでは減らない
                view.Press(view.BuyPlace, net);
                Assert.IsFalse(net.Has("mouth"));                                                    // 隣がまだの点は取れない
                view.Press(view.PlaceOf("nose"), net);
                Assert.AreEqual(HuntMapView.Tap.Bought, view.Press(view.BuyPlace, net));
                Assert.AreNotEqual(HuntMapView.Tap.Bought, view.Press(view.BuyPlace, net));          // 続けて押しても、二重に払わない
                Assert.AreEqual(60, net.Points);
                view.Press(view.PlaceOf("mouth"), net);
                view.Press(view.BuyPlace, net);
                view.Press(view.PlaceOf("mouth1L"), net);
                Assert.AreEqual(HuntMapView.Tap.Refused, view.Press(view.BuyPlace, net));
                Assert.AreEqual(0, net.Points);
                Assert.AreEqual(HuntMapView.Tap.Go, view.Press(view.GoPlace, net));
            }
            finally
            {
                view.Dispose();
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void EveryLetterOnTheMapIsInTheFontWeShip(bool bold)
        {
            // ブラウザ版は OS の書体を借りられない。FontEngine は、書体のファイルに入っている字だけを見る
            var face = HuntMapView.Face(bold);
            Assert.AreEqual(FontEngineError.Success, FontEngine.LoadFontFace(face, 32));
            string all = "0123456789,-" + string.Concat(HuntNet.Nodes.Select(n => HuntMapView.Words(n)).Select(w => w.name + w.effect));
            string missing = string.Concat(all.Distinct().Where(c => !FontEngine.TryGetGlyphIndex(c, out uint i) || i == 0));
            Assert.AreEqual("", missing);
        }

        static string Temp() => Path.Combine(Path.GetTempPath(), "hunt-" + Guid.NewGuid().ToString("N") + ".json");

        [Test]
        public void RecordComesBack()
        {
            string path = Temp();
            var net = new HuntNet();
            net.Earn(100);
            net.Buy("nose");
            var mouse = new Mouse(1);
            mouse.Carry(7, 2, 3);
            new HuntStore(path).Save(net, mouse);
            new HuntStore(path).Save(net, mouse);                  // 2回目は上書き
            var back = new HuntNet();
            var store = new HuntStore(path);
            store.Load(back);
            Assert.AreEqual((60L, true, 7, 3), (back.Points, back.Has("nose"), store.Caught, store.Escaped));
            Assert.IsTrue(back.Stats.Scent);
            File.Delete(path);
        }

        [Test]
        public void SleepingEarnsUpToTheLimitAndNeverForAClockSetBack()
        {
            var net = new HuntNet();
            Assert.AreEqual(0, net.Stats.Napped(36000));                       // 強化がなければ、たまらない
            net.Load(0, new[] { "cheekL0" });
            int hour = net.Stats.Napped(3600);
            Assert.Greater(hour, 0);
            Assert.AreEqual(0, net.Stats.Napped(30));
            Assert.AreEqual(0, net.Stats.Napped(-5000));
            Assert.AreEqual(hour * 3, net.Stats.Napped(3600 * 100));
            net.Load(0, HuntNet.Nodes.Select(n => n.Id));
            Assert.AreEqual((int)(net.Stats.NapHour * 9), net.Stats.Napped(3600 * 100));
        }

        [Test]
        public void TimeOfLeavingIsKeptAndOldRecordsHaveNone()
        {
            string path = Temp();
            File.WriteAllText(path, "{\"version\":1,\"points\":91,\"caught\":7,\"escaped\":8,\"taken\":[\"nose\",\"mouth\"]}");
            var net = new HuntNet();
            var store = new HuntStore(path);
            store.Load(net);
            Assert.AreEqual((91L, 2, 0L), (net.Points, net.Count, store.Left));  // 前の版の記録も読める
            store.Save(net, new Mouse(1), 1234567890L);
            store = new HuntStore(path);
            store.Load(new HuntNet());
            Assert.AreEqual(1234567890L, store.Left);
            File.Delete(path);
        }

        [Test]
        public void CheekPointsWorkInAnyOrder()
        {
            // あごから逆に回って取ると、大きい点が最後になる。それでも、取った分だけ強くなる
            var net = new HuntNet();
            net.Load(1000000, new[] { "chin" });
            int herd = 0;
            float cower = 0f, nap = 0f;
            foreach (string id in new[] { "4", "3", "2", "1", "0" })
            {
                Assert.IsTrue(net.Buy("cheekR" + id) && net.Buy("cheekL" + id), id);
                Assert.IsTrue(net.Stats.Herd > herd || net.Stats.Cower > cower, id);
                Assert.Greater(net.Stats.NapHour * net.Stats.NapHours, nap, id);
                (herd, cower, nap) = (net.Stats.Herd, net.Stats.Cower, net.Stats.NapHour * net.Stats.NapHours);
            }
        }

        [Test]
        public void UnreadableRecordIsKeptAsideAndNewerOneIsNotOverwritten()
        {
            string path = Temp();
            File.WriteAllText(path, "{こわれている");
            var store = new HuntStore(path);
            UnityEngine.TestTools.LogAssert.ignoreFailingMessages = true;
            store.Load(new HuntNet());
            store.Save(new HuntNet(), new Mouse(1));
            Assert.AreEqual("{こわれている", File.ReadAllText(path + ".unreadable"));
            File.Delete(path + ".unreadable");

            const string newer = "{\"version\":99,\"points\":5,\"taken\":[]}";
            File.WriteAllText(path, newer);
            store = new HuntStore(path);
            store.Load(new HuntNet());
            store.Save(new HuntNet(), new Mouse(1));
            Assert.AreEqual(newer, File.ReadAllText(path));
            File.Delete(path);
        }
    }
}
