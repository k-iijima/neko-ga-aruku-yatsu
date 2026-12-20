using System.Collections.Generic;
using UnityEngine;
using Window.Core;
using Window.View;

namespace Window.App
{
    /// <summary>
    /// 車窓の1場面を進める。車（カメラ）は一定の速さで横へ進み、ネコは当たり判定の上を物理で動く。
    /// 体の状態から動きの絵を選び、写す範囲をネコの上下左右に付いていかせ、影と一緒に板として並べる。
    /// 実機の場面（CatStage）と撮影の道具（Shot）の両方が、これを使う。
    /// </summary>
    public sealed class CatDirector
    {
        public const float Step = 1f / 120f;          // 物理を進める刻み（秒）
        const float ShadowLift = 1.5f;
        const float FootSink = 0.012f, FootBack = 0.05f;

        public struct Settings
        {
            public float Mpp;             // 基準の動きの絵の、1画素あたりの長さ（m）
            public float Speed;           // 車の速さ（m/s）
            public float CatOffset;       // ネコを置く位置の、カメラからの横のずれ（m）
            public float FovDeg;          // 写す範囲の横の画角
            public float Follow;          // ネコの体の中心を置く画面の高さ（下から 0〜1）。負なら追わない
            public Vector3 ToSun;         // 太陽のある向き
            public Vector3 Start;         // カメラの最初の位置
            public bool Autopilot;        // 確認用の操縦に、跳ぶ・降りるを任せる
        }

        public CatBody Body { get; }
        public CatMotion Motion { get; }
        public float Time { get; private set; }
        public Vector3 CameraPosition => _s.Start + new Vector3(_s.Speed * Time, 0f, 0f);
        /// <summary>動きが切り替わるたびに呼ぶ（記録用）。</summary>
        public System.Action<CatClip> ClipChanged;

        readonly TerrainGrid _terrain;
        readonly LaneData _lane;
        readonly CatClips _clips;
        readonly Settings _s;
        readonly CatPath _up, _down;
        readonly float _centreHeight;
        float _leftover, _centreUp, _centreX, _shiftVelocity, _shiftVelocityX, _followX = -1f;
        bool _viewStarted;
        CatClip _last = CatClip.Walk;
        Texture2D _blob;

        public CatDirector(TerrainGrid terrain, LaneData lane, CatClips clips, Settings settings)
        {
            _terrain = terrain;
            _lane = lane;
            _clips = clips;
            _s = settings;
            _up = clips[CatClip.JumpUp].Path(settings.Mpp);
            _down = clips[CatClip.JumpDown].Path(settings.Mpp);
            // 歩くときの重心の高さ。空中の動きは、重心がこの高さに来るように置く
            _centreHeight = clips[CatClip.Walk].Meta.cy * clips[CatClip.Walk].Mpp(settings.Mpp);
            Body = new CatBody(terrain, settings.Start.x + settings.CatOffset, settings.Start.y + 3f);
            // 絵を等倍（1秒24コマ）で回したときに体が進む速さ。着いている足が絵の中で後ろへ動く速さから決まる
            Motion = new CatMotion
            {
                WalkNaturalSpeed = clips[CatClip.Walk].Meta.ground_px_per_frame * clips[CatClip.Walk].Mpp(settings.Mpp) * 24f,
                RunNaturalSpeed = clips[CatClip.Run].Meta.ground_px_per_frame * clips[CatClip.Run].Mpp(settings.Mpp) * 24f,
            };
        }

        /// <summary>人の入力で跳ぶ。跳べたら true。</summary>
        public bool Jump()
        {
            if (!Body.Grounded || Body.Maneuver != CatManeuver.None) return false;
            const float vy = 3.0f;
            return Body.Leap(Mathf.Max(Body.Vx, _s.Speed) + 0.8f, vy);
        }

        public void Advance(float dt)
        {
            _leftover += dt;
            while (_leftover >= Step)
            {
                _leftover -= Step;
                Time += Step;
                float want = CameraPosition.x + _s.CatOffset;
                // 遅れを取り戻す速さは、歩きのまま出せる範囲に抑える。今の走りの絵は全力の走りで、少し急ぐだけの速さには合わない
                float target = Mathf.Min(_s.Speed + Mathf.Clamp((want - Body.X) * 1.5f, -_s.Speed * 0.6f, _s.Speed * 1.5f),
                    Mathf.Max(_s.Speed, CatMotion.RunAbove - 0.05f));
                if (_s.Autopilot) CatPilot.Act(_terrain, Body, _up, _down);
                Body.Step(_terrain, Step, target * Motion.SpeedScale, 0f);
                Motion.Advance(Body, Step);
                if (Motion.Clip == _last) continue;
                _last = Motion.Clip;
                ClipChanged?.Invoke(_last);
            }
        }

        /// <summary>今の写す範囲。dt は、前に呼んでからの秒数（追従のなめらかさに使う）。</summary>
        public SplatView View(int width, int height, float dt)
        {
            var view = SplatView.Level(CameraPosition, _s.FovDeg, width, height);
            if (_s.Follow < 0f) return view;
            float depth = Mathf.Max(0.5f, _lane.At(Body.X) - view.Position.z);
            if (_followX < 0f) _followX = (_s.CatOffset * view.Fx / Mathf.Max(0.5f, _lane.At(_s.Start.x) - _s.Start.z) + view.Cx) / width;
            // 跳ぶ・落ちる間は速く追う。少し先の位置を見て追うと、遅れが目立たない
            float ahead = Body.Grounded ? 0f : Body.Vy * 0.08f;
            float wantY = _s.Follow * height - view.Fy * (Body.Y + ahead + _centreHeight - view.Position.y) / depth;
            // 横も、ネコが画面の決めた位置から外れないように追う。車は一定の速さで進むので、遅れたネコは写す範囲のほうを寄せて残す
            float wantX = _followX * width - view.Fx * (Body.X - view.Position.x) / depth;
            if (!_viewStarted || dt <= 0f)
            {
                _centreUp = wantY;
                _centreX = wantX;
                _viewStarted = true;
            }
            else
            {
                _centreUp = Mathf.SmoothDamp(_centreUp, wantY, ref _shiftVelocity, Body.Grounded ? 0.3f : 0.1f, Mathf.Infinity, dt);
                _centreX = Mathf.SmoothDamp(_centreX, wantX, ref _shiftVelocityX, 0.25f, Mathf.Infinity, dt);
            }
            view.CyUp = _centreUp;
            view.Cx = _centreX;
            return view;
        }

        /// <summary>ネコと影を、奥から手前の順に並べて足す。</summary>
        public void Sprites(List<SplatSprite> sprites, float eyeHeight)
        {
            var clip = _clips[Motion.Clip];
            bool path = Motion.Clip == CatClip.JumpUp || Motion.Clip == CatClip.JumpDown;
            bool once = Motion.Clip == CatClip.Air || Motion.Clip == CatClip.Land || path;
            float cm = clip.Mpp(_s.Mpp);
            int n = clip.Frames.Count;
            int frame = once ? Mathf.Min(n - 1, Mathf.FloorToInt(Motion.Time * (n - 1))) : Mathf.FloorToInt(Motion.Time * 24f) % n;
            var tex = clip.Frames[frame];
            bool air = Motion.Clip == CatClip.Air || Motion.Clip == CatClip.Fall || path;
            float w = tex.width * cm, h = tex.height * cm;
            float left = Body.X - clip.Meta.cx * cm;
            float bottom = air ? Body.Y + _centreHeight - clip.Meta.cy * cm : Body.Y;
            if (path && clip.Meta.foot_px != null && clip.Meta.foot_px.Length == n)
            {
                // 動きの始めと終わりは足が着いている。その間は、重心でなく、いちばん下の足を面の高さに合わせる
                float planted = Mathf.Max(1f - Mathf.InverseLerp(0.2f, 0.3f, Motion.Time), Mathf.InverseLerp(0.85f, 0.95f, Motion.Time));
                bottom = Mathf.Lerp(bottom, Body.Y + clip.Meta.foot_px[frame] * cm - clip.Meta.cy * cm, planted);
            }
            float lineZ = _lane.At(Body.X);
            int first = sprites.Count;

            // 影。足の下の面が目より十分低ければ、その面に体の形の影を落とす（太陽と反対の向きへ、高さに応じて伸びる）。
            // 目の高さに近い面（塀の上）は上面がほとんど見えないので、足元を暗くするだけにする
            float floor = _terrain.GroundBelow(Body.X, Body.Y + 0.05f);
            if (floor < eyeHeight - 0.3f)
            {
                Vector3 Drop(Vector3 p) => p - _s.ToSun * ((p.y - floor) / _s.ToSun.y) + new Vector3(0f, 0.01f, 0f);
                var bl = Drop(new Vector3(left, bottom, lineZ));
                var br = Drop(new Vector3(left + w, bottom, lineZ));
                var tl = Drop(new Vector3(left, bottom + h, lineZ));
                sprites.Add(new SplatSprite
                {
                    Texture = tex, Tint = new Color(0f, 0f, 0f, 0.42f), Flat = true, Origin = bl, U = br - bl, V = tl - bl,
                    // 路面は大きな粒でできていて、粒の中心が影より手前にある物も多い。影の奥行きで差し込むと、
                    // その粒に上から塗りつぶされる。影は路面より後に描きたいので、手前へずらして差し込む
                    Position = new Vector3(0f, 0f, Mathf.Min(bl.z, tl.z) - ShadowLift),
                });
            }
            else if (!air)
            {
                sprites.Add(new SplatSprite
                {
                    Texture = SoftBlob(), Tint = new Color(0f, 0f, 0f, 0.3f),
                    Position = new Vector3(Body.X, Body.Y - 0.02f, lineZ + 0.01f), Size = new Vector2(w * 0.6f, 0.045f),
                });
            }
            // 当たり判定の上端は、見た目の上端より 1〜2cm 高く出る（升目の刻みと、ふちの粒のにじみ）。そのぶん体を下げ、
            // 塀の手前の面より少し奥に立たせる。こうすると、塀のふちが足の先を隠して、乗っているように見える
            sprites.Add(new SplatSprite
            {
                Texture = tex, Tint = Color.white, Position = new Vector3(left + w * 0.5f, bottom - FootSink, lineZ + FootBack), Size = new Vector2(w, h),
            });
            sprites.Sort(first, sprites.Count - first, Comparer<SplatSprite>.Create((p, q) => q.Position.z.CompareTo(p.Position.z)));
        }

        /// <summary>ふちがぼけた丸。足元を暗くするのに使う。</summary>
        Texture2D SoftBlob()
        {
            if (_blob != null) return _blob;
            const int n = 32;
            _blob = new Texture2D(n, n, TextureFormat.RGBA32, false, true)
            {
                filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave,
            };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                    float a = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(a * a * 255f));
                }
            }
            _blob.SetPixels32(px);
            _blob.Apply(false);
            return _blob;
        }

        public static Vector3 SunDirection(float azimuthDeg, float elevationDeg)
        {
            float az = azimuthDeg * Mathf.Deg2Rad, el = elevationDeg * Mathf.Deg2Rad;
            return new Vector3(Mathf.Cos(el) * Mathf.Sin(az), Mathf.Sin(el), Mathf.Cos(el) * Mathf.Cos(az));
        }
    }
}
