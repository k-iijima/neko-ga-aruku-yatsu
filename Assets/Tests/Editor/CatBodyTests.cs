using NUnit.Framework;
using Window.Core;

namespace Window.Tests
{
    public class CatBodyTests
    {
        const float Dt = 1f / 120f;

        // 地面の高さを x ごとに決めた地形。cell = 5cm、x は 0〜10m、y は 0〜3m
        static TerrainGrid Ground(System.Func<float, float> height, System.Func<float, float, bool> extra = null)
        {
            const int cols = 200, rows = 60;
            const float cell = 0.05f;
            var cells = new byte[cols * rows];
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    float x = (c + 0.5f) * cell, y = (r + 0.5f) * cell;
                    if (y < height(x) || (extra != null && extra(x, y))) cells[r * cols + c] = 1;
                }
            }
            return new TerrainGrid(cols, rows, 0f, 0f, cell, cells);
        }

        static void Run(TerrainGrid t, CatBody b, float seconds, float speed, System.Func<float> jump = null)
        {
            for (float s = 0f; s < seconds; s += Dt) b.Step(t, Dt, speed, jump?.Invoke() ?? 0f);
        }

        // 確認用の通り道。横はまっすぐ進み、縦は「上がってから少し下りる」山なり
        static CatPath Path(float duration, float dy)
        {
            const int n = 21;
            var p = new CatPath { Duration = duration, NaturalDx = 0.5f, NaturalDy = dy, U = new float[n], V = new float[n] };
            for (int i = 0; i < n; i++)
            {
                float k = i / (float)(n - 1);
                p.U[i] = k;
                p.V[i] = k + 0.3f * (float)System.Math.Sin(k * System.Math.PI);
            }
            return p;
        }

        static void Pilot(TerrainGrid t, CatBody b, float seconds, float speed)
        {
            var up = Path(0.6f, 0.5f);
            var down = Path(0.7f, -0.5f);
            for (float s = 0f; s < seconds; s += Dt)
            {
                CatPilot.Act(t, b, up, down);
                b.Step(t, Dt, speed, 0f);
            }
        }

        [Test]
        public void WalksAlongFlatGround()
        {
            var t = Ground(x => 1f);
            var b = new CatBody(t, 1f, 2f);
            Assert.AreEqual(1f, b.Y, 0.001f);
            Run(t, b, 2f, 1.4f);
            Assert.IsTrue(b.Grounded);
            Assert.AreEqual(1f, b.Y, 0.001f);
            Assert.AreEqual(1f + 1.4f * 2f, b.X, 0.2f);
        }

        [Test]
        public void FallsOffTheEndOfAWallAndLands()
        {
            var t = Ground(x => x < 3f ? 1.5f : 0.3f);
            var b = new CatBody(t, 2f, 2f);
            bool landed = false;
            float drop = 0f;
            for (float s = 0f; s < 3f; s += Dt)
            {
                b.Step(t, Dt, 1.4f, 0f);
                if (b.JustLanded) { landed = true; drop = b.LastDrop; }
            }
            Assert.IsTrue(landed);
            Assert.AreEqual(1.2f, drop, 0.06f);
            Assert.AreEqual(0.3f, b.Y, 0.001f);
            Assert.IsTrue(b.Grounded);
        }

        [Test]
        public void IsStoppedByAWallItCannotStepOver()
        {
            var t = Ground(x => x < 3f ? 0.3f : 1.5f);
            var b = new CatBody(t, 1f, 1f);
            Run(t, b, 3f, 1.4f);
            Assert.IsTrue(b.Blocked);
            Assert.Less(b.X, 3f - CatBody.Width * 0.5f + 0.01f);
        }

        [Test]
        public void StepsOverASmallBump()
        {
            var t = Ground(x => x < 3f ? 0.3f : 0.4f);
            var b = new CatBody(t, 1f, 1f);
            Run(t, b, 3f, 1.4f);
            Assert.Greater(b.X, 4f);
            Assert.AreEqual(0.4f, b.Y, 0.001f);
        }

        // 高い面に跳び乗ったあと、上端がでこぼこでも、低い面へ落ちない
        [Test]
        public void StaysOnTopAfterJumpingOntoAWallWithARoughTop()
        {
            var t = Ground(x => x < 3f ? 0.3f : x < 3.6f ? 1.5f : 1.55f);
            var b = new CatBody(t, 1f, 1f);
            Pilot(t, b, 8f, 0.6f);
            Assert.Greater(b.X, 4f);
            Assert.AreEqual(1.55f, b.Y, 0.001f);
        }

        [Test]
        public void PilotJumpsOntoAWall()
        {
            var t = Ground(x => x < 3f ? 0.3f : 1.5f);
            var b = new CatBody(t, 1f, 1f);
            bool used = false;
            var up = Path(0.6f, 0.5f);
            for (float s = 0f; s < 6f; s += Dt)
            {
                CatPilot.Act(t, b, up, up);
                used |= b.Maneuver == CatManeuver.JumpUp;
                b.Step(t, Dt, 0.6f, 0f);
            }
            Assert.IsTrue(used);
            Assert.Greater(b.X, 3.5f);
            Assert.AreEqual(1.5f, b.Y, 0.001f);
            Assert.IsTrue(b.Grounded);
        }

        // またげる高さの下りは、落ちる動きを挟まずにそのまま歩く
        [Test]
        public void WalksDownASmallStepWithoutFalling()
        {
            var t = Ground(x => x < 3f ? 1.5f : 1.4f);
            var b = new CatBody(t, 1.5f, 2f);
            var m = new CatMotion();
            bool left = false;
            for (float s = 0f; s < 5f; s += Dt)
            {
                b.Step(t, Dt, 0.6f, 0f);
                m.Advance(b, Dt);
                left |= !b.Grounded || m.Clip != CatClip.Walk;
            }
            Assert.IsFalse(left);
            Assert.AreEqual(1.4f, b.Y, 0.001f);
            Assert.Greater(b.X, 3.5f);
        }

        // 跳び乗るとき、着く面より上へ行きすぎない
        [Test]
        public void JumpUpDoesNotOvershootFar()
        {
            var t = Ground(x => x < 3f ? 0.3f : 1.5f);
            var b = new CatBody(t, 1f, 1f);
            var up = Path(0.6f, 0.2f);      // 元の動きは 0.2m の段。1.2m の塀に引き伸ばして使う
            float highest = 0f;
            for (float s = 0f; s < 6f; s += Dt)
            {
                CatPilot.Act(t, b, up, up);
                b.Step(t, Dt, 0.6f, 0f);
                highest = System.Math.Max(highest, b.Y);
            }
            Assert.AreEqual(1.5f, b.Y, 0.001f);
            Assert.LessOrEqual(highest, 1.5f + CatBody.MaxOvershoot + 0.001f);
        }

        // 追いつこうとして速さが境目を行き来しても、歩きと走りが細かく入れ替わらない
        [Test]
        public void GaitDoesNotFlicker()
        {
            var t = Ground(x => 1f);
            var b = new CatBody(t, 1f, 2f);
            var m = new CatMotion();
            int changes = 0;
            CatClip last = m.Clip;
            for (float s = 0f; s < 4f; s += Dt)
            {
                float speed = 0.95f + 0.1f * (float)System.Math.Sin(s * 40.0);     // 境目のまわりで細かく揺れる速さ
                b.Step(t, Dt, speed, 0f);
                m.Advance(b, Dt);
                if (m.Clip != last) { changes++; last = m.Clip; }
            }
            Assert.LessOrEqual(changes, 1);
        }

        // 足場の端では、歩いたまま落ちずに、降りる動きで下の面へ着く。自分で降りたので、落ちた扱いにならない
        [Test]
        public void PilotClimbsDownAtAnEdge()
        {
            var t = Ground(x => x < 3f ? 1.5f : 0.3f);
            var b = new CatBody(t, 1.5f, 2f);
            bool used = false, fell = false;
            var m = new CatMotion();
            var path = Path(0.7f, -0.5f);
            for (float s = 0f; s < 6f; s += Dt)
            {
                CatPilot.Act(t, b, path, path);
                used |= b.Maneuver == CatManeuver.JumpDown;
                b.Step(t, Dt, 0.6f * m.SpeedScale, 0f);
                m.Advance(b, Dt);
                fell |= m.Clip == CatClip.Fall || m.Clip == CatClip.Land;
            }
            Assert.IsTrue(used);
            Assert.IsFalse(fell);
            Assert.AreEqual(0.3f, b.Y, 0.001f);
            Assert.Greater(b.X, 3.5f);
        }

        // 元の動きがゆっくり（空中の加速度が重力の 1/4）なら、時間を半分にして重力に合わせる
        [Test]
        public void ManeuverTimeMatchesGravity()
        {
            var t = Ground(x => x < 3f ? 1.5f : 1.0f);
            var b = new CatBody(t, 2.5f, 2f);
            var path = Path(2f, -0.5f);
            path.AirAccel = CatBody.Gravity / 4f;
            Assert.IsTrue(b.Begin(CatManeuver.JumpDown, path, 3.4f, 1.0f));
            Assert.AreEqual(1.0f, b.ManeuverSeconds, 0.001f);
            Run(t, b, 0.9f, 0.6f);
            Assert.AreEqual(CatManeuver.JumpDown, b.Maneuver);
            Run(t, b, 0.2f, 0.6f);
            Assert.AreEqual(CatManeuver.None, b.Maneuver);
            Assert.AreEqual(1.0f, b.Y, 0.001f);
        }

        // 高さを伸ばして使うときは、落ちる時間が高さの平方根に比例するぶんだけ長くする
        [Test]
        public void ManeuverTimeGrowsWithTheSquareRootOfHeight()
        {
            var t = Ground(x => x < 3f ? 2.5f : 0.5f);
            var b = new CatBody(t, 2.5f, 3f);
            var path = Path(2f, -0.5f);
            for (int i = 0; i < path.V.Length; i++) path.V[i] = path.U[i];      // 山なりでない、まっすぐ降りる道
            path.AirAccel = CatBody.Gravity / 16f;      // 高さ 4倍で、時間は √(4/16) = 0.5倍
            Assert.IsTrue(b.Begin(CatManeuver.JumpDown, path, 3.4f, 0.5f));
            Assert.AreEqual(1.0f, b.ManeuverSeconds, 0.001f);
        }

        // 構えと着地は重力で決まらないので、縮めすぎない
        [Test]
        public void ManeuverTimeIsNotCutBelowTheLimit()
        {
            var t = Ground(x => x < 3f ? 1.5f : 1.0f);
            var b = new CatBody(t, 2.5f, 2f);
            var path = Path(2f, -0.5f);
            path.AirAccel = 0.1f;
            Assert.IsTrue(b.Begin(CatManeuver.JumpDown, path, 3.4f, 1.0f));
            Assert.AreEqual(2f * CatBody.MinPathScale, b.ManeuverSeconds, 0.001f);
        }

        // 足が着いている間は、元の動きより遠くへ行く分を足さない（足がすべらない）。空中にいる間に足す
        [Test]
        public void ExtraDistanceIsCoveredOnlyInTheAir()
        {
            var t = Ground(x => x < 3f ? 1.5f : 1.0f);
            var b = new CatBody(t, 2.5f, 2f);
            var path = Path(1f, -0.5f);
            for (int i = 0; i < path.V.Length; i++) path.V[i] = path.U[i];
            path.AirFrom = 0.4f;
            path.AirTo = 0.6f;
            Assert.IsTrue(b.Begin(CatManeuver.JumpDown, path, 2.5f + 0.9f, 1.0f));     // 元の動きは 0.5m。0.4m 余分に進む
            Run(t, b, 0.3f, 0.6f);
            Assert.AreEqual(2.5f + 0.5f * 0.3f, b.X, 0.01f);
            Run(t, b, 0.4f, 0.6f);
            Assert.AreEqual(2.5f + 0.5f * 0.7f + 0.4f, b.X, 0.01f);
            Run(t, b, 0.4f, 0.6f);
            Assert.AreEqual(CatManeuver.None, b.Maneuver);
        }

        // 歩きの姿勢が合っていない間は、まだ歩ける余地があれば、降りる動きを始めない
        [Test]
        public void PilotWaitsForAMatchingPose()
        {
            var t = Ground(x => x < 3f ? 1.5f : 0.3f);
            var b = new CatBody(t, 2.7f, 2f);       // 体の前の端は 2.925。端まで 7.5cm
            var path = Path(0.7f, -0.5f);
            Assert.IsFalse(CatPilot.Act(t, b, path, path, true, false));
            Assert.IsTrue(CatPilot.Act(t, b, path, path, true, true));
            var late = new CatBody(t, 2.84f, 2f);   // 前の端が、足場の端を 6.5cm 越えた。もう待てない
            Assert.IsTrue(CatPilot.Act(t, late, path, path, true, false));
        }

        // ほかの動きから歩きに戻るときは、決めた姿勢から歩きを続ける
        [Test]
        public void WalkResumesFromTheMatchingPose()
        {
            var t = Ground(x => x < 3f ? 1.5f : 1.0f);
            var b = new CatBody(t, 2.5f, 2f);
            var m = new CatMotion { WalkLoopSeconds = 1.2f };
            m.WalkEntry[(int)CatClip.JumpDown] = 0.5f;
            var path = Path(0.5f, -0.5f);
            Assert.IsTrue(b.Begin(CatManeuver.JumpDown, path, 3.4f, 1.0f));
            bool resumed = false;
            for (float s = 0f; s < 1f && !resumed; s += Dt)
            {
                b.Step(t, Dt, 0.5f, 0f);
                CatClip before = m.Clip;
                m.Advance(b, Dt);
                if (before != CatClip.JumpDown || m.Clip != CatClip.Walk) continue;
                resumed = true;
                Assert.AreEqual(0.5f, m.WalkPhase, 0.02f);
            }
            Assert.IsTrue(resumed);
        }

        // 足が落ちないほど細い割れ目（当たり判定のむら）は、跳び越さずに歩いて渡る
        [Test]
        public void PilotWalksOverANarrowCrack()
        {
            var t = Ground(x => x > 3f && x < 3.04f ? 0.3f : 1.5f);
            var b = new CatBody(t, 1.5f, 2f);
            bool acted = false;
            for (float s = 0f; s < 6f; s += Dt)
            {
                acted |= CatPilot.Act(t, b, Path(0.6f, 0.5f), Path(0.7f, -0.5f));
                b.Step(t, Dt, 0.6f, 0f);
            }
            Assert.IsFalse(acted);
            Assert.AreEqual(1.5f, b.Y, 0.001f);
            Assert.Greater(b.X, 4f);
        }

        // 左へ歩いても、端で降り、高い面には跳び乗る（同じ動きを左右反転して使う）
        [Test]
        public void PilotWorksToTheLeft()
        {
            var t = Ground(x => x > 3f && x < 6f ? 1.5f : 0.3f);
            var b = new CatBody(t, 4.5f, 2f);
            bool down = false;
            for (float s = 0f; s < 6f; s += Dt)
            {
                CatPilot.Act(t, b, Path(0.6f, 0.5f), Path(0.7f, -0.5f), true, true, -1);
                down |= b.Maneuver == CatManeuver.JumpDown;
                b.Step(t, Dt, -0.6f, 0f);
            }
            Assert.IsTrue(down);
            Assert.AreEqual(0.3f, b.Y, 0.001f);
            Assert.Less(b.X, 2.5f);

            var c = new CatBody(t, 8f, 1f);
            bool up = false;
            for (float s = 0f; s < 6f; s += Dt)
            {
                CatPilot.Act(t, c, Path(0.6f, 0.5f), Path(0.7f, -0.5f), true, true, -1);
                up |= c.Maneuver == CatManeuver.JumpUp;
                c.Step(t, Dt, -0.6f, 0f);
            }
            Assert.IsTrue(up);
            Assert.AreEqual(1.5f, c.Y, 0.001f);
            Assert.Less(c.X, 5.8f);
        }

        // 向きは、動いた向きに付いていく。止まっている間は変わらない
        [Test]
        public void FacingFollowsTheDirectionOfTravel()
        {
            var t = Ground(x => 1f);
            var b = new CatBody(t, 5f, 2f);
            var m = new CatMotion();
            for (float s = 0f; s < 0.5f; s += Dt) { b.Step(t, Dt, -0.5f, 0f); m.Advance(b, Dt); }
            Assert.AreEqual(-1, m.Facing);
            for (float s = 0f; s < 0.5f; s += Dt) { b.Step(t, Dt, 0f, 0f); m.Advance(b, Dt); }
            Assert.AreEqual(-1, m.Facing);
            for (float s = 0f; s < 0.5f; s += Dt) { b.Step(t, Dt, 0.5f, 0f); m.Advance(b, Dt); }
            Assert.AreEqual(1, m.Facing);
        }

        // 振り向く間は向きを変えず、終わったら反対を向いて、決めた姿勢から歩きを続ける
        [Test]
        public void TurnFlipsFacingWhenItEnds()
        {
            var t = Ground(x => 1f);
            var b = new CatBody(t, 5f, 2f);
            var m = new CatMotion { WalkLoopSeconds = 1.2f };
            m.WalkEntry[(int)CatClip.Turn] = 0.25f;
            m.Advance(b, Dt);
            Assert.IsTrue(m.BeginTurn());
            Assert.IsFalse(m.BeginTurn());
            for (float s = 0f; s < CatMotion.TurnSeconds * 0.5f; s += Dt) { b.Step(t, Dt, 0f, 0f); m.Advance(b, Dt); }
            Assert.AreEqual(CatClip.Turn, m.Clip);
            Assert.AreEqual(1, m.Facing);
            Assert.AreEqual(0.5f, m.Time, 0.05f);
            for (float s = 0f; s < CatMotion.TurnSeconds * 0.6f; s += Dt) { b.Step(t, Dt, 0f, 0f); m.Advance(b, Dt); }
            Assert.AreEqual(CatClip.Walk, m.Clip);
            Assert.AreEqual(-1, m.Facing);
            Assert.AreEqual(0.25f, m.WalkPhase, 0.02f);
        }

        // 跳び越す動きがあれば、切れ目はその動きで越える。高さは、始点と終点を結ぶ線からの高さで決まる
        [Test]
        public void PilotCrossesAGapWithTheLeapManeuver()
        {
            var t = Ground(x => x < 3f || x > 3.6f ? 1.5f : 0.3f);
            var b = new CatBody(t, 1.5f, 2f);
            var over = Path(0.8f, 0f);
            for (int i = 0; i < over.V.Length; i++) over.V[i] = over.U[i];
            over.Lift = new float[over.U.Length];
            for (int i = 0; i < over.Lift.Length; i++) over.Lift[i] = 0.2f * (float)System.Math.Sin(over.U[i] * System.Math.PI);
            bool used = false;
            float highest = 0f, lowest = 9f;
            for (float s = 0f; s < 8f; s += Dt)
            {
                CatPilot.Act(t, b, Path(0.6f, 0.5f), Path(0.7f, -0.5f), true, true, 1, over);
                used |= b.Maneuver == CatManeuver.JumpOver;
                b.Step(t, Dt, 0.6f, 0f);
                highest = System.Math.Max(highest, b.Y);
                lowest = System.Math.Min(lowest, b.Y);
            }
            Assert.IsTrue(used);
            Assert.AreEqual(1.7f, highest, 0.02f);
            Assert.Greater(lowest, 1.49f);
            Assert.AreEqual(1.5f, b.Y, 0.001f);
            Assert.Greater(b.X, 4f);
        }

        // 決まった動きの最中は、体が少し後ろへ揺れても向きを変えない
        [Test]
        public void FacingIsLockedDuringAManeuver()
        {
            var t = Ground(x => x < 3f ? 1.5f : 1.0f);
            var b = new CatBody(t, 2.5f, 2f);
            var m = new CatMotion();
            for (float s = 0f; s < 0.3f; s += Dt) { b.Step(t, Dt, 0.5f, 0f); m.Advance(b, Dt); }
            var path = Path(1f, -0.5f);
            path.U[1] = -0.05f;         // 動き始めに、少し後ろへ下がる道
            Assert.IsTrue(b.Begin(CatManeuver.JumpDown, path, b.X + 0.9f, 1.0f));
            for (float s = 0f; s < 0.5f; s += Dt)
            {
                b.Step(t, Dt, 0.5f, 0f);
                m.Advance(b, Dt);
                Assert.AreEqual(1, m.Facing);
            }
        }

        // 威嚇の間は体を進めず、終わったら歩きに戻る。振り向きとは同時に始められない
        [Test]
        public void HissHoldsThenReturnsToWalk()
        {
            var t = Ground(x => 1f);
            var b = new CatBody(t, 5f, 2f);
            var m = new CatMotion { WalkLoopSeconds = 1.2f };
            m.WalkEntry[(int)CatClip.Hiss] = 0.4f;
            m.Advance(b, Dt);
            Assert.IsTrue(m.BeginHiss());
            Assert.IsFalse(m.BeginHiss());
            Assert.IsFalse(m.BeginTurn());
            for (float s = 0f; s < CatMotion.HissSeconds * 0.5f; s += Dt) { b.Step(t, Dt, 0f, 0f); m.Advance(b, Dt); }
            Assert.AreEqual(CatClip.Hiss, m.Clip);
            Assert.AreEqual(0.5f, m.Time, 0.05f);
            for (float s = 0f; s < CatMotion.HissSeconds * 0.6f; s += Dt) { b.Step(t, Dt, 0f, 0f); m.Advance(b, Dt); }
            Assert.AreNotEqual(CatClip.Hiss, m.Clip);
            Assert.IsFalse(m.Hissing);
            Assert.AreEqual(1, m.Facing);
        }

        // 鳴く動きも、威嚇と同じく、その場で止まって終わったら歩きに戻る。2つは同時に始められない
        [Test]
        public void MeowHoldsThenReturnsToWalk()
        {
            var t = Ground(x => 1f);
            var b = new CatBody(t, 5f, 2f);
            var m = new CatMotion();
            m.Advance(b, Dt);
            Assert.IsTrue(m.BeginMeow());
            Assert.IsFalse(m.BeginHiss());
            Assert.IsFalse(m.Hissing);
            for (float s = 0f; s < CatMotion.MeowSeconds * 0.5f; s += Dt) { b.Step(t, Dt, 0f, 0f); m.Advance(b, Dt); }
            Assert.AreEqual(CatClip.Meow, m.Clip);
            for (float s = 0f; s < CatMotion.MeowSeconds * 0.6f; s += Dt) { b.Step(t, Dt, 0f, 0f); m.Advance(b, Dt); }
            Assert.IsFalse(m.Calling);
            Assert.AreNotEqual(CatClip.Meow, m.Clip);
        }

        // 前足が端を踏み外す手前で「端がある」と分かる。細い割れ目は端に数えない
        [Test]
        public void EdgeAheadWarnsBeforeTheFrontPawsStepOff()
        {
            var t = Ground(x => x < 3f ? 1.5f : 0.3f);
            Assert.IsFalse(CatPilot.EdgeAhead(t, new CatBody(t, 2.5f, 2f), 1));
            Assert.IsTrue(CatPilot.EdgeAhead(t, new CatBody(t, 2.9f, 2f), 1));
            Assert.IsFalse(CatPilot.EdgeAhead(t, new CatBody(t, 2.9f, 2f), -1));
            var crack = Ground(x => x > 3f && x < 3.04f ? 0.3f : 1.5f);
            Assert.IsFalse(CatPilot.EdgeAhead(crack, new CatBody(crack, 2.9f, 2f), 1));
        }

        // 高すぎる所からは、自分から降りない
        [Test]
        public void PilotRefusesToClimbDownTooFar()
        {
            var t = Ground(x => x < 3f ? 2.5f : 0.5f);      // 2m の落差
            var b = new CatBody(t, 2.7f, 3f);
            for (float s = 0f; s < 0.3f; s += Dt) Assert.IsFalse(CatPilot.Act(t, b, Path(0.6f, 0.5f), Path(0.7f, -0.5f)));
        }

        // 狭い切れ目は、降りずに跳び越す
        [Test]
        public void PilotLeapsOverANarrowGap()
        {
            var t = Ground(x => x < 3f || x > 3.6f ? 1.5f : 0.3f);
            var b = new CatBody(t, 1.5f, 2f);
            float lowest = 9f;
            var path = Path(0.7f, -0.5f);
            for (float s = 0f; s < 6f; s += Dt)
            {
                CatPilot.Act(t, b, path, path);
                b.Step(t, Dt, 0.6f, 0f);
                lowest = System.Math.Min(lowest, b.Y);
            }
            Assert.Greater(lowest, 1.4f);
            Assert.Greater(b.X, 4f);
            Assert.AreEqual(1.5f, b.Y, 0.001f);
        }

        // 跳び越すあいだは「跳ぶ」動きを見せる。落下の動きにしない
        [Test]
        public void LeapShowsTheAirClip()
        {
            var t = Ground(x => x < 3f || x > 3.6f ? 1.5f : 0.3f);
            var b = new CatBody(t, 1.5f, 2f);
            var m = new CatMotion();
            var path = Path(0.7f, -0.5f);
            bool air = false, fall = false;
            for (float s = 0f; s < 6f; s += Dt)
            {
                CatPilot.Act(t, b, path, path);
                b.Step(t, Dt, 0.6f, 0f);
                m.Advance(b, Dt);
                air |= m.Clip == CatClip.Air;
                fall |= m.Clip == CatClip.Fall;
            }
            Assert.IsTrue(air);
            Assert.IsFalse(fall);
        }

        [Test]
        public void SqueezesUnderALowBeam()
        {
            // 地面から 20cm 上に梁。立った高さ（30cm）では通れず、低くした高さ（16cm）なら通れる
            var t = Ground(x => 0.3f, (x, y) => x > 3f && x < 4f && y > 0.5f && y < 0.7f);
            var b = new CatBody(t, 1f, 0.4f);
            bool squeezed = false;
            for (float s = 0f; s < 4f; s += Dt)
            {
                CatPilot.Act(t, b, Path(0.6f, 0.5f), Path(0.7f, -0.5f));
                b.Step(t, Dt, 1.4f, 0f);
                squeezed |= b.Squeezing;
            }
            Assert.IsTrue(squeezed);
            Assert.Greater(b.X, 4.5f);
            Assert.IsFalse(b.Squeezing);
        }

        [Test]
        public void DiggingRemovesTheGround()
        {
            var t = Ground(x => 1f);
            var b = new CatBody(t, 2f, 2f);
            Assert.Greater(t.Dig(1.5f, 0.5f, 2.5f, 1.0f), 0);
            Run(t, b, 1f, 0f);
            Assert.AreEqual(0.5f, b.Y, 0.001f);
        }

        // 歩きの絵は、時間でなく進んだ距離で進む。速さが倍になれば、同じ時間で絵は倍進む（足がすべらない）
        [Test]
        public void WalkAnimationAdvancesWithDistance()
        {
            var t = Ground(x => 1f);
            float Played(float speed)
            {
                var b = new CatBody(t, 1f, 2f);
                var m = new CatMotion { WalkNaturalSpeed = 0.25f };
                for (float s = 0f; s < 1f; s += Dt) b.Step(t, Dt, speed, 0f);      // 速さが落ち着くまで
                float start = m.Time, x0 = b.X;
                m.Advance(b, Dt);
                start = m.Time;
                x0 = b.X;
                for (float s = 0f; s < 2f; s += Dt) { b.Step(t, Dt, speed, 0f); m.Advance(b, Dt); }
                Assert.AreEqual(CatClip.Walk, m.Clip);
                Assert.AreEqual((b.X - x0) / 0.25f, m.Time - start, 0.02f);
                return m.Time - start;
            }
            Assert.AreEqual(2f, Played(0.5f) / Played(0.25f), 0.02f);
        }

        [Test]
        public void MotionShowsFallThenLanding()
        {
            var t = Ground(x => x < 3f ? 1.5f : 0.3f);
            var b = new CatBody(t, 2.5f, 2f);
            var m = new CatMotion();
            bool fell = false, landed = false;
            for (float s = 0f; s < 3f; s += Dt)
            {
                b.Step(t, Dt, 0.5f * m.SpeedScale, 0f);
                m.Advance(b, Dt);
                fell |= m.Clip == CatClip.Fall;
                landed |= m.Clip == CatClip.Land;
            }
            Assert.IsTrue(fell);
            Assert.IsTrue(landed);
            Assert.AreEqual(CatClip.Walk, m.Clip);
        }

        // 最初の 4割は足が着いたまま歩み寄る通り道
        static CatPath ApproachPath(float dy)
        {
            var p = Path(0.8f, dy);
            p.AirFrom = 0.4f;
            p.AirTo = 0.8f;
            return p;
        }

        [Test]
        public void JumpIsRefusedWhileTurning()
        {
            var t = Ground(x => 1f);
            var b = new CatBody(t, 3f, 2f);
            var m = new CatMotion();
            Assert.IsTrue(m.BeginTurn());
            Assert.IsFalse(CatPilot.Jump(b, m, 1, 0.5f));
            Assert.IsTrue(b.Grounded);
        }

        [Test]
        public void JumpIsRefusedAgainstFacing()
        {
            var t = Ground(x => 1f);
            var b = new CatBody(t, 3f, 2f);
            var m = new CatMotion();
            Assert.IsFalse(CatPilot.Jump(b, m, -1, 0.5f));   // 右を向いたまま、左を押している
            Assert.IsTrue(CatPilot.Jump(b, m, 1, 0.5f));
            Assert.Greater(b.Vx, 0f);
        }

        [Test]
        public void JumpGoesTheWayTheCatFacesWhenNothingIsHeld()
        {
            var t = Ground(x => 1f);
            var b = new CatBody(t, 5f, 2f);
            var m = new CatMotion();
            for (float s = 0f; s < 0.5f; s += Dt) { b.Step(t, Dt, -0.5f, 0f); m.Advance(b, Dt); }
            Assert.AreEqual(-1, m.Facing);
            Assert.IsTrue(CatPilot.Jump(b, m, 0, 0.5f));
            Assert.Less(b.Vx, 0f);
        }

        [Test]
        public void JumpDuringApproachLeapsOffTheStep()
        {
            // 降りる動きの歩み寄りの途中で跳ぶと、それをやめて、そのまま下の面まで跳び降りる
            var t = Ground(x => x < 5f ? 1f : 0.5f);
            var b = new CatBody(t, 4.6f, 2f);
            var m = new CatMotion();
            Assert.IsTrue(b.Begin(CatManeuver.JumpDown, ApproachPath(-0.5f), 5.4f, 0.5f));
            for (int i = 0; i < 10; i++) { b.Step(t, Dt, 0.5f, 0f); m.Advance(b, Dt); }
            Assert.AreEqual(CatManeuver.JumpDown, b.Maneuver);
            Assert.IsTrue(CatPilot.Jump(b, m, 1, 0.5f));
            Assert.AreEqual(CatManeuver.None, b.Maneuver);
            for (float s = 0f; s < 2f; s += Dt) { b.Step(t, Dt, 0f, 0f); m.Advance(b, Dt); }
            Assert.IsTrue(b.Grounded);
            Assert.AreEqual(0.5f, b.Y, 0.03f);
            Assert.Greater(b.X, 5.2f);
        }

        [Test]
        public void JumpIsRefusedOnceTheFeetHaveLeft()
        {
            var t = Ground(x => x < 5f ? 1f : 0.5f);
            var b = new CatBody(t, 4.6f, 2f);
            var m = new CatMotion();
            Assert.IsTrue(b.Begin(CatManeuver.JumpDown, ApproachPath(-0.5f), 5.4f, 0.5f));
            while (b.ManeuverProgress < 0.5f) { b.Step(t, Dt, 0.5f, 0f); m.Advance(b, Dt); }
            Assert.IsFalse(CatPilot.Jump(b, m, 1, 0.5f));
            Assert.AreEqual(CatManeuver.JumpDown, b.Maneuver);
        }

        // 高さ rise の面の前まで歩かせ、操縦が始めた動きを返す。よじ登る・届かずに落ちるの動きも渡す
        static CatManeuver ClimbAt(float rise, out CatBody b, out TerrainGrid t)
        {
            float top = 0.5f + rise;
            t = Ground(x => x < 5f ? 0.5f : top);
            b = new CatBody(t, 3.5f, 1f);
            var up = Path(0.6f, 0.5f);
            var slip = new CatPath { Duration = 1.5f, U = new float[5], V = new float[5], Lift = new[] { 0f, 0.5f, 0.9f, 0.5f, 0f } };
            for (float s = 0f; s < 6f; s += Dt)
            {
                CatPilot.Act(t, b, up, up, true, true, 1, null, true, Path(1.2f, 1.4f), slip);
                if (b.Maneuver != CatManeuver.None) return b.Maneuver;
                b.Step(t, Dt, 0.5f, 0f);
            }
            return CatManeuver.None;
        }

        [Test]
        public void ClimbChangesWithHeight()
        {
            Assert.AreEqual(CatManeuver.JumpUp, ClimbAt(1.0f, out _, out _));      // きれいに跳び乗る
            Assert.AreEqual(CatManeuver.Scramble, ClimbAt(1.5f, out _, out _));    // 前足を掛けてよじ登る
            Assert.AreEqual(CatManeuver.Slip, ClimbAt(1.9f, out _, out _));        // 跳びつくが届かない
            Assert.AreEqual(CatManeuver.None, ClimbAt(2.3f, out _, out _));        // 跳ばない
        }

        [Test]
        public void ScrambleEndsOnTopOfTheLedge()
        {
            Assert.AreEqual(CatManeuver.Scramble, ClimbAt(1.5f, out var b, out var t));
            Assert.AreEqual(5f, b.ManeuverEdgeX, 0.03f);
            Assert.AreEqual(2f, b.ManeuverEdgeY, 0.03f);
            Run(t, b, 2f, 0f);
            Assert.IsTrue(b.Grounded);
            Assert.AreEqual(2f, b.Y, 0.03f);
            Assert.AreEqual(5f + CatPilot.LandIn, b.X, 0.03f);
        }

        [Test]
        public void SlipComesBackDownWhereItStarted()
        {
            Assert.AreEqual(CatManeuver.Slip, ClimbAt(1.9f, out var b, out var t));
            float x = b.X, highest = b.Y;
            for (float s = 0f; s < 2f; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                highest = System.Math.Max(highest, b.Y);
            }
            Assert.IsTrue(b.Grounded);
            Assert.AreEqual(CatManeuver.None, b.Maneuver);
            Assert.AreEqual(x, b.X, 0.01f);
            Assert.AreEqual(0.5f, b.Y, 0.03f);
            Assert.Greater(highest, 1.2f);       // 一度は跳び上がっている
            Assert.Less(highest, 2.4f);          // 面の上には乗っていない
        }

        [Test]
        public void ClimbHeightIgnoresALowFootingInFrontOfTheWall()
        {
            // 塀の手前に、幅 5cm、高さ 40cm の土台が付いている。登る高さは、土台でなく塀の上端で決める
            var t = Ground(x => x < 5f ? 0.5f : x < 5.05f ? 0.9f : 2.0f);
            var b = new CatBody(t, 3.5f, 1f);
            var up = Path(0.6f, 0.5f);
            for (float s = 0f; s < 6f && b.Maneuver == CatManeuver.None; s += Dt)
            {
                CatPilot.Act(t, b, up, up, true, true, 1, null, true, Path(1.2f, 1.4f), null);
                if (b.Maneuver == CatManeuver.None) b.Step(t, Dt, 0.5f, 0f);
            }
            Assert.AreEqual(CatManeuver.Scramble, b.Maneuver);
            Assert.AreEqual(5.05f, b.ManeuverEdgeX, 0.03f);
            Assert.AreEqual(2f, b.ManeuverEdgeY, 0.03f);
        }

        // 跳ぶ動きの確認用の通り道。最初の 3割は足が着いている
        static CatPath BoundPath()
        {
            var p = Path(1.0f, 0f);
            p.NaturalDx = 0.3f;
            p.AirFrom = 0.3f;
            p.AirTo = 0.8f;
            p.Lift = new[] { 0f, 0f, 0.1f, 0f, 0f };
            return p;
        }

        [Test]
        public void JumpOnLevelGroundUsesTheBound()
        {
            // 平らな所では、決まった動きで跳ぶ。今いる所から動き出し、決まった距離だけ先に着く
            var t = Ground(x => 1f);
            var b = new CatBody(t, 3f, 2f);
            var m = new CatMotion();
            Assert.IsTrue(CatPilot.Jump(b, m, 1, 0.5f, t, BoundPath()));
            Assert.AreEqual(CatManeuver.JumpOver, b.Maneuver);
            Assert.AreEqual(3f, b.X, 0.001f);
            Assert.IsFalse(CatPilot.Jump(b, m, 1, 0.5f, t, BoundPath()));       // 跳んでいる間は、もう一度は跳ばない
            float last = b.X;
            for (float s = 0f; s < 2f && b.Maneuver != CatManeuver.None; s += Dt)
            {
                b.Step(t, Dt, 0.5f, 0f);
                Assert.GreaterOrEqual(b.X, last - 1e-4f);                       // 後ろへ戻らない
                last = b.X;
            }
            Assert.IsTrue(b.Grounded);
            Assert.AreEqual(3f + CatPilot.BoundLength, b.X, 0.01f);
            Assert.AreEqual(1f, b.Y, 0.01f);
        }

        [Test]
        public void JumpTowardsADropOrAWallFallsBackToTheLeap()
        {
            var drop = Ground(x => x < 5f ? 1f : 0.5f);
            var b = new CatBody(drop, 4.6f, 2f);
            Assert.IsTrue(CatPilot.Jump(b, new CatMotion(), 1, 0.5f, drop, BoundPath()));
            Assert.AreEqual(CatManeuver.None, b.Maneuver);      // 放物線で跳んだ
            Assert.IsFalse(b.Grounded);

            var wall = Ground(x => x < 5f ? 1f : 2f);
            var c = new CatBody(wall, 4.4f, 2f);
            Assert.IsTrue(CatPilot.Jump(c, new CatMotion(), 1, 0.5f, wall, BoundPath()));
            Assert.AreEqual(CatManeuver.None, c.Maneuver);
        }

        [Test]
        public void ManeuverEndsEarlyOnceSettledIfThePlayerPushesOn()
        {
            // 通り道の後ろ 4割は、着地して立っているだけ。進む入力があれば、そこで終えて歩き出す。なければ最後まで見せる
            CatPath Settling()
            {
                var p = BoundPath();
                for (int i = 0; i < p.U.Length; i++) p.U[i] = p.V[i] = System.Math.Min(1f, i / (float)(p.U.Length - 1) / 0.6f);
                p.AirTo = 0.55f;
                p.Lift = null;
                return p;
            }
            float Seconds(float speed)
            {
                var t = Ground(x => 1f);
                var b = new CatBody(t, 3f, 2f);
                Assert.IsTrue(b.Begin(CatManeuver.JumpOver, Settling(), 3.8f, 1f));
                float s = 0f;
                for (; s < 3f && b.Maneuver != CatManeuver.None; s += Dt) b.Step(t, Dt, speed, 0f);
                Assert.AreEqual(3.8f, b.X, 0.01f);
                return s;
            }
            float waiting = Seconds(0f), pushing = Seconds(0.5f);
            Assert.AreEqual(0.6f, pushing / waiting, 0.05f);
        }

        // 絵を場面の点に固定して置く動きの、確認用の通り道。U は体の横位置そのもの
        static CatPath ExactPath()
        {
            var p = BoundPath();
            p.NaturalDx = 0f;
            p.Exact = true;
            return p;
        }

        [Test]
        public void CatJumpsDownClearOfTheStepAndWalksOn()
        {
            // 低い面へは、跳び越すのと同じ動きで跳んで降りる。段に体が重ならない所に着き、そのまま歩ける
            var t = Ground(x => x < 5f ? 1f : 0.7f);
            var b = new CatBody(t, 3.5f, 2f);
            var over = ExactPath();
            for (float s = 0f; s < 6f && b.Maneuver == CatManeuver.None; s += Dt)
            {
                CatPilot.Act(t, b, over, over, true, true, 1, over);
                if (b.Maneuver == CatManeuver.None) b.Step(t, Dt, 0.5f, 0f);
            }
            Assert.AreEqual(CatManeuver.JumpOver, b.Maneuver);
            Run(t, b, 1.5f, 0.5f);
            Assert.AreEqual(CatManeuver.None, b.Maneuver);
            Assert.AreEqual(0.7f, b.Y, 0.03f);
            Assert.Greater(b.X - CatBody.Width * 0.5f, 5f + 0.1f);      // 体の後ろの端が、段から離れている
            float x = b.X;
            Run(t, b, 0.5f, 0.5f);
            Assert.Greater(b.X, x + 0.15f);
        }

        [Test]
        public void ExactPathPutsTheBodyWhereThePathSays()
        {
            var t = Ground(x => 1f);
            var b = new CatBody(t, 3f, 2f);
            var p = ExactPath();
            for (int i = 0; i < p.U.Length; i++) p.U[i] = (float)System.Math.Pow(i / (float)(p.U.Length - 1), 2);
            Assert.IsTrue(b.Begin(CatManeuver.JumpOver, p, 4f, 1f));
            while (b.ManeuverProgress < 0.5f) b.Step(t, Dt, 0f, 0f);
            Assert.AreEqual(3f + 0.25f, b.X, 0.02f);                    // 半分の時刻で、道の 0.5² の所
        }

        // 低い段を降りる動きの、確認用の通り道。端から決まった距離で始まり、段のすぐ前に着くと言っている
        static CatPath StepDownPath()
        {
            var p = ExactPath();
            p.Standoff = 0.2f;
            p.LandIn = 0.1f;
            return p;
        }

        [Test]
        public void CatStepsDownALowStepAndWalksOn()
        {
            // 低い段は、前足を下ろして降りる。端から決まった距離で始め、段に体が重ならない所に立って、そのまま歩ける
            var t = Ground(x => x < 5f ? 1f : 0.7f);
            var b = new CatBody(t, 3.5f, 2f);
            var over = ExactPath();
            for (float s = 0f; s < 6f && b.Maneuver == CatManeuver.None; s += Dt)
            {
                CatPilot.Act(t, b, over, StepDownPath(), true, true, 1, over);
                if (b.Maneuver == CatManeuver.None) b.Step(t, Dt, 0.5f, 0f);
            }
            Assert.AreEqual(CatManeuver.JumpDown, b.Maneuver);
            Assert.AreEqual(4.8f, b.X, 0.03f);                           // 端から決まった距離で始める
            Assert.AreEqual(5f, b.ManeuverEdgeX, 0.05f);
            Run(t, b, 1.5f, 0.5f);
            Assert.AreEqual(CatManeuver.None, b.Maneuver);
            Assert.AreEqual(0.7f, b.Y, 0.03f);
            Assert.GreaterOrEqual(b.X - CatBody.Width * 0.5f, 5f);       // 体が段に重ならない
            float x = b.X;
            Run(t, b, 0.5f, 0.5f);
            Assert.Greater(b.X, x + 0.15f);
        }

        [Test]
        public void CatJumpsDownAHighStepInsteadOfSteppingDown()
        {
            var t = Ground(x => x < 5f ? 1.5f : 0.6f);
            var b = new CatBody(t, 3.5f, 2f);
            var over = ExactPath();
            for (float s = 0f; s < 6f && b.Maneuver == CatManeuver.None; s += Dt)
            {
                CatPilot.Act(t, b, over, StepDownPath(), true, true, 1, over);
                if (b.Maneuver == CatManeuver.None) b.Step(t, Dt, 0.5f, 0f);
            }
            Assert.AreEqual(CatManeuver.JumpOver, b.Maneuver);
        }
        [Test]
        public void CatStartsSteppingDownAsFarFromTheEdgeAsTheClipNeeds()
        {
            // 降りる絵が、端から遠い所（体の前端より 10cm 以上先に端がある所）で始まるときも、その距離で始める。
            // 端を近くでしか探さないと、始めるのが遅れて、絵が端の先へずれる
            var t = Ground(x => x < 5f ? 1f : 0.7f);
            var b = new CatBody(t, 3.5f, 2f);
            var over = ExactPath();
            var down = StepDownPath();
            down.Standoff = 0.42f;
            for (float s = 0f; s < 6f && b.Maneuver == CatManeuver.None; s += Dt)
            {
                CatPilot.Act(t, b, over, down, true, true, 1, over);
                if (b.Maneuver == CatManeuver.None) b.Step(t, Dt, 0.5f, 0f);
            }
            Assert.AreEqual(CatManeuver.JumpDown, b.Maneuver);
            Assert.AreEqual(4.58f, b.X, 0.03f);
            Assert.AreEqual(5f, b.ManeuverEdgeX, 0.05f);
        }

        [Test]
        public void CatStillJumpsAShallowGapSeenFromFar()
        {
            // 遠くから端が見えても、向こう側に同じ高さの足場があれば、降りずに、近づいてから跳び越す
            var t = Ground(x => x < 5f || x >= 5.5f ? 1f : 0.7f);
            var b = new CatBody(t, 3.5f, 2f);
            var over = ExactPath();
            var down = StepDownPath();
            down.Standoff = 0.42f;
            for (float s = 0f; s < 6f && b.Maneuver == CatManeuver.None; s += Dt)
            {
                CatPilot.Act(t, b, over, down, true, true, 1, over);
                if (b.Maneuver == CatManeuver.None) b.Step(t, Dt, 0.5f, 0f);
            }
            Assert.AreEqual(CatManeuver.JumpOver, b.Maneuver);
            Assert.Greater(b.X, 4.65f);
        }
        // 切れ目のある塀。x < 5 と x >= far が高さ 2、その間は底（高さ 0.5）
        static TerrainGrid Gap(float far) => Ground(x => x < 5f || x >= far ? 2f : 0.5f);

        // 角をつかんだ所から続ける動き。up はよじ登る（面の上へ）、そうでなければ届かずに落ちる（元の床へ）
        static CatPath HangPath(bool up)
        {
            const int n = 21;
            var p = new CatPath { Duration = 1f, U = new float[n], V = new float[n], Exact = true, CatchAt = 0.4f, Standoff = 0.3f, LandIn = 0.2f };
            for (int i = 0; i < n; i++)
            {
                float k = i / (float)(n - 1);
                p.U[i] = up ? k : 0f;
                p.V[i] = up ? System.Math.Min(1f, k * 1.2f) : 0f;
            }
            if (!up) p.Lift = new[] { 0f, 0.6f, 1.2f, 0.6f, 0f };
            return p;
        }

        // 毎秒 1.3m、上向き 3m で跳ぶと、約0.61秒後に、0.80m 先で元の高さに戻る。前の端が、向こうの角を over だけ越える所から跳ぶ
        static CatBody LeapAcross(TerrainGrid t, float farEdge, float over)
        {
            var b = new CatBody(t, farEdge + over - CatBody.Width * 0.5f - 0.796f, 2.5f);
            Assert.IsTrue(b.Leap(1.3f, 3f));
            return b;
        }

        [Test]
        public void LeapThatOnlyGetsItsFrontOverTheFarEdgeDoesNotStandThere()
        {
            // 体の前の端だけが向こうの足場に掛かった。乗れたことにしない（前足だけで宙に立って見える）。
            // よじ登るとも落ちるとも決めなければ、角を離して、切れ目の底へ落ちる
            var t = Gap(5.8f);
            var b = LeapAcross(t, 5.8f, 0.05f);
            bool hung = false;
            for (float s = 0f; s < 2f; s += Dt)
            {
                b.Step(t, Dt, 1.3f, 0f);
                if (!b.Hanging) continue;
                hung = true;
                Assert.AreEqual(5.8f, b.HangEdgeX, 0.01f);
                Assert.AreEqual(2f, b.HangEdgeY, 0.01f);
                Assert.AreEqual(0.05f, b.HangOver, 0.04f);
                Assert.AreEqual(1, b.HangSide);
            }
            Assert.IsTrue(hung);
            Assert.IsTrue(b.Grounded);
            Assert.AreEqual(0.5f, b.Y, 0.03f);
            Assert.LessOrEqual(b.X + CatBody.Width * 0.5f, 5.8f + 1e-3f);
        }

        [Test]
        public void BarelyCaughtEdgeSlipsBackDownIntoTheGap()
        {
            var t = Gap(5.8f);
            var b = LeapAcross(t, 5.8f, 0.05f);
            bool slipped = false;
            for (float s = 0f; s < 3f; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                CatPilot.Catch(t, b, HangPath(true), HangPath(false));
                slipped |= b.Maneuver == CatManeuver.Slip;
                Assert.AreNotEqual(CatManeuver.Scramble, b.Maneuver);
                if (b.Maneuver == CatManeuver.Slip) Assert.GreaterOrEqual(b.ManeuverProgress, 0.4f - 1e-3f);    // 角をつかんだ所から始まる
            }
            Assert.IsTrue(slipped);
            Assert.IsTrue(b.Grounded);
            Assert.AreEqual(0.5f, b.Y, 0.03f);
            Assert.AreEqual(5.5f, b.X, 0.03f);       // 面から、動きの始まる距離だけ手前
        }

        [Test]
        public void WellCaughtEdgeIsScrambledUp()
        {
            var t = Gap(5.8f);
            var b = LeapAcross(t, 5.8f, 0.15f);
            bool climbed = false;
            for (float s = 0f; s < 3f; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                CatPilot.Catch(t, b, HangPath(true), HangPath(false));
                climbed |= b.Maneuver == CatManeuver.Scramble;
                Assert.AreNotEqual(CatManeuver.Slip, b.Maneuver);
            }
            Assert.IsTrue(climbed);
            Assert.IsTrue(b.Grounded);
            Assert.AreEqual(2f, b.Y, 0.03f);
            Assert.AreEqual(6f, b.X, 0.03f);
        }

        [Test]
        public void LeapThatGetsTheHindFeetAcrossLandsNormally()
        {
            var t = Gap(5.4f);
            var b = LeapAcross(t, 5.4f, 0.5f);
            for (float s = 0f; s < 2f; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                Assert.IsFalse(b.Hanging);
            }
            Assert.IsTrue(b.Grounded);
            Assert.AreEqual(2f, b.Y, 0.03f);
            Assert.Greater(b.X - CatBody.HindAt, 5.4f);
        }

        [Test]
        public void LowStepIsNotHungFrom()
        {
            // 高さ 30cm の段に、前の端だけ掛かった。ぶら下がる高さではないので、段の手前に降りる
            var t = Ground(x => x < 5f ? 1f : 1.3f);
            var b = new CatBody(t, 5.05f - CatBody.Width * 0.5f - 0.632f, 1.5f);
            Assert.IsTrue(b.Leap(1.3f, 3f));
            for (float s = 0f; s < 2f; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                Assert.IsFalse(b.Hanging);
            }
            Assert.IsTrue(b.Grounded);
            Assert.AreEqual(1f, b.Y, 0.03f);
            Assert.LessOrEqual(b.X + CatBody.Width * 0.5f, 5f + 1e-3f);
        }

        [Test]
        public void JumpDoesNotUseTheBoundWhenOnlyTheFrontHalfWouldLand()
        {
            // 決まった動きで跳ぶと、着く所に体をそのまま置く。向こうの足場に前半分しか乗らない所へは、放物線で跳ぶ
            // （届き方で、よじ登るか、落ちるかが決まる）
            var t = Gap(5.6f);
            var b = new CatBody(t, 5.65f - CatPilot.BoundLength, 2.5f);
            var m = new CatMotion();
            Assert.IsTrue(CatPilot.Jump(b, m, 1, 0.5f, t, BoundPath()));
            Assert.AreEqual(CatManeuver.None, b.Maneuver);
            Assert.IsFalse(b.Grounded);
        }
        // 向こうの面に、足元が上端より miss だけ低い高さで、前足が届く所から跳ぶ（毎秒 1.3m、上向き 3m）
        static CatBody LeapAtFace(TerrainGrid t, float face, float miss)
        {
            float time = (3f + (float)System.Math.Sqrt(9f + 19.6f * miss)) / 9.8f;
            var b = new CatBody(t, face - CatBody.PawAhead - CatBody.Width * 0.5f - 1.3f * time, 2.5f);
            Assert.IsTrue(b.Leap(1.3f, 3f));
            return b;
        }

        [Test]
        public void FaceHitJustBelowTheTopIsScrambledUpFromTheHang()
        {
            // 足元が上端に 10cm 足りない高さで、前足が面に届いた。角をつかみ、ぶら下がる所から体を引き上げる
            var t = Gap(5.8f);
            var b = LeapAtFace(t, 5.8f, 0.10f);
            float first = -1f;
            for (float s = 0f; s < 3f; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                if (b.Hanging)
                {
                    Assert.AreEqual(0.10f, b.HangShort, 0.04f);
                    Assert.AreEqual(5.8f, b.HangEdgeX, 0.01f);
                    Assert.LessOrEqual(b.X + CatBody.Width * 0.5f, 5.8f + 1e-3f);    // 体は面の中に入っていない
                }
                CatPilot.Catch(t, b, HangPath(true), HangPath(false));
                if (b.Maneuver == CatManeuver.Scramble && first < 0f) first = b.ManeuverProgress;
                Assert.AreNotEqual(CatManeuver.Slip, b.Maneuver);
            }
            Assert.AreEqual(0.4f, first, 0.02f);
            Assert.IsTrue(b.Grounded);
            Assert.AreEqual(2f, b.Y, 0.03f);
            Assert.AreEqual(6f, b.X, 0.03f);
        }

        [Test]
        public void FaceHitWellBelowTheTopSlips()
        {
            var t = Gap(5.8f);
            var b = LeapAtFace(t, 5.8f, 0.30f);
            bool slipped = false;
            for (float s = 0f; s < 3f; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                if (b.Hanging) Assert.AreEqual(0.30f, b.HangShort, 0.04f);
                CatPilot.Catch(t, b, HangPath(true), HangPath(false));
                slipped |= b.Maneuver == CatManeuver.Slip;
                Assert.AreNotEqual(CatManeuver.Scramble, b.Maneuver);
            }
            Assert.IsTrue(slipped);
            Assert.IsTrue(b.Grounded);
            Assert.AreEqual(0.5f, b.Y, 0.03f);
        }

        [Test]
        public void FaceHitFarBelowTheTopIsNotCaught()
        {
            // 前足が届かない高さ（上端より 60cm 下）で面にぶつかった。つかめずに、そのまま落ちる
            var t = Gap(5.8f);
            var b = LeapAtFace(t, 5.8f, 0.60f);
            for (float s = 0f; s < 3f; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                Assert.IsFalse(b.Hanging);
            }
            Assert.IsTrue(b.Grounded);
            Assert.AreEqual(0.5f, b.Y, 0.03f);
        }
        [Test]
        public void PawsReachTheFaceBeforeTheFeetDropBelowTheTop()
        {
            // 前足が面に届いた時は、足元がまだ上端より上にある。そのまま進み、足元が上端より下がった所でつかむ。
            // つかんだ角は面の位置（前足の先が届いている奥の位置ではない）で、ぎりぎりなので、よじ登る
            var t = Gap(5.8f);
            var b = new CatBody(t, 5.8f - CatBody.Width * 0.5f - 0.817f, 2.5f);
            Assert.IsTrue(b.Leap(1.3f, 3f));
            bool climbed = false;
            for (float s = 0f; s < 3f; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                if (b.Hanging)
                {
                    Assert.IsFalse(b.HangFromAbove);
                    Assert.AreEqual(5.8f, b.HangEdgeX, 0.01f);
                    Assert.Less(b.HangShort, 0.08f);
                }
                CatPilot.Catch(t, b, HangPath(true), HangPath(false));
                climbed |= b.Maneuver == CatManeuver.Scramble;
                Assert.AreNotEqual(CatManeuver.Slip, b.Maneuver);
            }
            Assert.IsTrue(climbed);
            Assert.AreEqual(2f, b.Y, 0.03f);
        }

        [Test]
        public void SlipLandsOnTheHighestGroundUnderTheBody()
        {
            // 面の足元が盛り上がっている（幅 10cm、高さ 30cm）。落ちた先で、体がそこに埋まらない
            var t = Ground(x => x < 5f || x >= 5.8f ? 2f : x >= 5.7f ? 0.8f : 0.5f);
            var b = LeapAtFace(t, 5.8f, 0.30f);
            bool slipped = false;
            for (float s = 0f; s < 3f; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                CatPilot.Catch(t, b, HangPath(true), HangPath(false));
                slipped |= b.Maneuver == CatManeuver.Slip;
            }
            Assert.IsTrue(slipped);
            Assert.IsTrue(b.Grounded);
            Assert.AreEqual(0.8f, b.Y, 0.03f);
        }
        [Test]
        public void ScrambleStillWorksWhenTheTopBehindTheEdgeIsSlightlyHigher()
        {
            // 上端が列ごとに 5cm 上下する塀（角と、登った先の真ん中が低い）。登った先に立てるかは、体の幅の中のいちばん高い面で見る
            // （角の高さで見ると、体が床に埋まるとみなして、よじ登れる所で落ちてしまう）
            var t = Ground(x => x < 5f ? 2f : x < 5.8f ? 0.5f : x < 5.9f ? 1.95f : x < 5.95f ? 2f : x < 6.05f ? 1.95f : 2f);
            var b = new CatBody(t, 5.8f - CatBody.Width * 0.5f - 0.817f, 2.5f);
            Assert.IsTrue(b.Leap(1.3f, 3f));
            bool climbed = false;
            for (float s = 0f; s < 3f; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                CatPilot.Catch(t, b, HangPath(true), HangPath(false));
                climbed |= b.Maneuver == CatManeuver.Scramble;
                Assert.AreNotEqual(CatManeuver.Slip, b.Maneuver);
            }
            Assert.IsTrue(climbed);
            Assert.IsTrue(b.Grounded);
            Assert.AreEqual(2f, b.Y, 0.03f);
        }
        [Test]
        public void LeapThatOnlyKeepsItsRearOnTheNearEdgeFallsIn()
        {
            // 跳んだが届かず、体の後ろの端だけが元の足場に残った。そこに立たずに、切れ目へ落ちる
            var t = Gap(6.4f);
            var b = new CatBody(t, 4.41f, 2.5f);
            Assert.IsTrue(b.Leap(1.3f, 3f));
            Run(t, b, 2f, 0f);
            Assert.IsTrue(b.Grounded);
            Assert.AreEqual(0.5f, b.Y, 0.03f);
            Assert.Greater(b.X - CatBody.Width * 0.5f, 5f - 1e-3f);
        }
        static CatMotion SittingMotion() => new CatMotion { SitDownSeconds = 1.5f, RiseSeconds = 1f, WashSeconds = 4f, SitLoopSeconds = 3f };

        [Test]
        public void StandingStillLongEnoughSitsDownAndWashesItsFace()
        {
            var t = Ground(x => 1f);
            var b = new CatBody(t, 3f, 2f);
            var m = SittingMotion();
            float satDownAt = -1f, seatedAt = -1f, washedAt = -1f, backAt = -1f;
            for (float s = 0f; s < 40f; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                m.Advance(b, Dt);
                if (m.Clip == CatClip.SitDown && satDownAt < 0f) satDownAt = s;
                if (m.Clip == CatClip.Sit && seatedAt < 0f) seatedAt = s;
                if (m.Clip == CatClip.Wash && washedAt < 0f) washedAt = s;
                if (m.Clip == CatClip.Sit && washedAt >= 0f && backAt < 0f) backAt = s;
            }
            Assert.AreEqual(CatMotion.IdleAfter + CatMotion.SitAfter, satDownAt, 0.2f);
            Assert.AreEqual(satDownAt + 1.5f, seatedAt, 0.1f);
            Assert.Greater(washedAt, seatedAt + CatMotion.WashFirst - 0.1f);
            Assert.Less(washedAt, seatedAt + CatMotion.WashFirst + 6.1f);       // 座っている絵が最初の姿勢に戻るのを待つ（最長で1往復）
            Assert.AreEqual(washedAt + 4f, backAt, 0.1f);
            Assert.IsTrue(m.Seated);
            Assert.AreEqual(3f, b.X, 1e-3f);
        }

        [Test]
        public void SeatedCatStandsUpBeforeItMoves()
        {
            var t = Ground(x => 1f);
            var b = new CatBody(t, 3f, 2f);
            var m = SittingMotion();
            for (float s = 0f; s < 10f; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                m.Advance(b, Dt);
            }
            Assert.AreEqual(CatClip.Sit, m.Clip);
            Assert.IsFalse(CatPilot.Jump(b, m, 1, 0.5f));          // 座ったままでは跳べない
            Assert.IsTrue(b.Grounded);
            Assert.IsTrue(m.BeginRise());
            float rose = 0f;
            for (float s = 0f; s < 3f && m.Seated; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                m.Advance(b, Dt);
                if (m.Seated) Assert.AreEqual(CatClip.Rise, m.Clip);
                rose = s;
            }
            Assert.AreEqual(1f, rose, 0.1f);
            Assert.AreEqual(CatClip.Walk, m.Clip);
            Assert.IsTrue(CatPilot.Jump(b, m, 1, 0.5f));
        }

        [Test]
        public void RisingPartWayThroughSittingDownTakesLessTime()
        {
            var t = Ground(x => 1f);
            var b = new CatBody(t, 3f, 2f);
            var m = SittingMotion();
            for (float s = 0f; s < 40f && m.Clip != CatClip.SitDown; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                m.Advance(b, Dt);
            }
            for (float s = 0f; s < 0.5f; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                m.Advance(b, Dt);
            }
            Assert.IsTrue(m.BeginRise());
            float rose = 0f;
            for (float s = 0f; s < 3f && m.Seated; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                m.Advance(b, Dt);
                rose = s;
            }
            Assert.AreEqual(1f / 3f, rose, 0.1f);       // 3分の1まで腰を下ろしていたので、立つ動きも3分の1だけ
        }

        [Test]
        public void WithoutSittingClipsTheCatStaysStanding()
        {
            var t = Ground(x => 1f);
            var b = new CatBody(t, 3f, 2f);
            var m = new CatMotion();
            for (float s = 0f; s < 30f; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                m.Advance(b, Dt);
            }
            Assert.AreEqual(CatClip.Idle, m.Clip);
            Assert.IsFalse(m.Seated);
        }

        static CatMotion LyingMotion()
        {
            var m = SittingMotion();
            m.LieDownSeconds = 2f;
            m.LieRiseSeconds = 1.2f;
            m.LieLoopSeconds = 4.5f;
            return m;
        }

        /// <summary>止まったまま、その動きの絵になるまで進める。なったら true。</summary>
        static bool Until(TerrainGrid t, CatBody b, CatMotion m, CatClip clip, float limit = 60f)
        {
            for (float s = 0f; s < limit && m.Clip != clip; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                m.Advance(b, Dt);
            }
            return m.Clip == clip;
        }

        [Test]
        public void SeatedLongEnoughLiesDownAndStaysLying()
        {
            var t = Ground(x => 1f);
            var b = new CatBody(t, 3f, 2f);
            var m = LyingMotion();
            float seatedAt = -1f, downAt = -1f, lyingAt = -1f, lyingTime = -1f;
            for (float s = 0f; s < 60f; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                m.Advance(b, Dt);
                if (m.Clip == CatClip.Sit && seatedAt < 0f) seatedAt = s;
                if (m.Clip == CatClip.LieDown && downAt < 0f) downAt = s;
                if (m.Clip == CatClip.Lie && lyingAt < 0f)
                {
                    lyingAt = s;
                    lyingTime = m.Time;
                }
                if (lyingAt >= 0f) Assert.AreEqual(CatClip.Lie, m.Clip);       // 寝そべったら、押されるまでそのまま
            }
            Assert.Greater(seatedAt, 0f);
            Assert.Greater(downAt, seatedAt + CatMotion.LieAfter - 0.1f);
            Assert.Less(downAt, seatedAt + CatMotion.LieAfter + 4f + 6.1f);      // 顔を洗う間（4秒）は数えず、座っている絵が最初の姿勢に戻るのを待つ
            Assert.AreEqual(downAt + 2f, lyingAt, 0.1f);
            Assert.AreEqual(4.5f, lyingTime, 0.05f);                             // 寝そべっている絵は、最後のコマから逆向きに始める
            Assert.IsTrue(m.Seated);
            Assert.AreEqual(3f, b.X, 1e-3f);
        }

        [Test]
        public void LyingCatStandsUpStraightFromLying()
        {
            var t = Ground(x => 1f);
            var b = new CatBody(t, 3f, 2f);
            var m = LyingMotion();
            Assert.IsTrue(Until(t, b, m, CatClip.Lie));
            Assert.IsFalse(CatPilot.Jump(b, m, 1, 0.5f));          // 寝そべったままでは跳べない
            Assert.IsTrue(m.BeginRise());
            Assert.IsFalse(m.BeginRise());
            float rose = 0f;
            for (float s = 0f; s < 4f && m.Seated; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                m.Advance(b, Dt);
                if (m.Seated) Assert.AreEqual(CatClip.LieRise, m.Clip);
                rose = s;
            }
            Assert.AreEqual(1.2f, rose, 0.1f);
            Assert.AreEqual(CatClip.Walk, m.Clip);
            Assert.IsTrue(CatPilot.Jump(b, m, 1, 0.5f));
        }

        [Test]
        public void PressedWhileLyingDownSitsBackUpThenStands()
        {
            var t = Ground(x => 1f);
            var b = new CatBody(t, 3f, 2f);
            var m = LyingMotion();
            Assert.IsTrue(Until(t, b, m, CatClip.LieDown));
            for (float s = 0f; s < 1f; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                m.Advance(b, Dt);
            }
            Assert.AreEqual(0.5f, m.Time, 0.02f);
            Assert.IsTrue(m.BeginRise());
            // 寝そべる絵を逆にたどって座った姿へ戻り（半分まで寝そべっていたので 1秒 ÷ 1.5）、そこから立つ（1秒）
            float back = 0f, rose = 0f, last = m.Time;
            for (float s = 0f; s < 5f && m.Seated; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                m.Advance(b, Dt);
                if (m.Clip == CatClip.LieDown)
                {
                    Assert.LessOrEqual(m.Time, last);
                    last = m.Time;
                    back = s;
                }
                else if (m.Seated) Assert.AreEqual(CatClip.Rise, m.Clip);
                rose = s;
            }
            Assert.AreEqual(1f / CatMotion.SitUpPace, back, 0.1f);
            Assert.AreEqual(1f / CatMotion.SitUpPace + 1f, rose, 0.15f);
            Assert.AreEqual(CatClip.Walk, m.Clip);
        }

        [Test]
        public void WithoutLyingClipsTheCatStaysSeated()
        {
            var t = Ground(x => 1f);
            var b = new CatBody(t, 3f, 2f);
            var m = SittingMotion();
            for (float s = 0f; s < 60f; s += Dt)
            {
                b.Step(t, Dt, 0f, 0f);
                m.Advance(b, Dt);
                Assert.AreNotEqual(CatClip.LieDown, m.Clip);
            }
            Assert.IsTrue(m.Clip == CatClip.Sit || m.Clip == CatClip.Wash);
        }
    }
}
