using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using Window.Core;
using Window.View;

namespace Window.EditorTools
{
    /// <summary>
    /// 3DGS を撮って shots/ に置く。
    ///   -splat 名前            Assets/DevData/名前.bytes を使う
    ///   -views "0,8,16"        学習に使わなかった写真と同じ視点で撮る（写真と並べるため）
    ///   -game "x,高さ,奥行き"   ゲームの視点（真横、水平）で撮る。高さと奥行きは撮影の線からのずれ
    ///   -kmh 80 -shutter 250   ゲームの視点での速さと露光時間（1/250秒）。ぶれの長さが決まる
    ///   -fov 69 -shift 0       ゲームの視点の横の画角（度）と、画面を下へずらす量（画面の高さに対する割合）。
    ///                          カメラは水平のまま、写す範囲だけを下げる（傾けないので、縦の線は傾かない）
    ///   -ninja "x,y,z,身長"     忍者を立てる。x は画面の真ん中からのずれ、y と z は Unity の座標（m）
    ///   -art ファイルかフォルダ  キャラクターの絵（PNG）。フォルダなら中の連番を走るアニメーションとして回す（-film のとき）
    ///   -artfps 12              走るアニメーションの1秒あたりのコマ数
    ///   -acts "フォルダ@秒;..."   -film の途中で動きを切り替える（跳ぶ、着地など）。その動きを頭から1回流し、終わったら -art の走りに戻る。
    ///                           大きさは -art の絵と同じ縮尺（元の動画の1画素あたりの長さ）にそろえる
    ///   -film "秒,fps"          -game の位置から -kmh の速さで進みながら連続で撮る（shots/名前_film/）
    ///   -break "x,y,z,幅,高さ,奥行き,秒"   -film の途中の時刻に、箱の中を壊す（Unity の座標、m）。; で区切って複数
    ///   -dig "y,幅,高さ,開始秒"            -film の間、忍者の x に付いて動く四角で掘り続ける。y は四角の中心
    ///   -pit "x,幅,深さ,秒"                -film の途中の時刻に、地面に穴を掘る
    ///   -digz "手前,奥"                    掘った跡で切り取る奥行きの帯
    ///   -erode "半径,奥行きの倍率[,升目]"   キャラクターのまわりの景色をドット絵に変える（妄想の侵食）。升目（m）を省くとキャラクターのドット1つと同じ
    ///   -move "x,y,z,幅,高さ,奥行き,跳ねる高さ,傾き"   箱の中の粒を1つの物にして、カメラと並んで跳ねながら進ませる
    ///   -void "奥行き,地面の高さ"          粒のない所に、ドット絵の裏側を見せる
    ///   -phys "接頭辞,奥行き,画素あたりm"  -film で、ネコを物理で動かす。当たり判定は Assets/DevData/名前.terrain.bytes、
    ///                          動きは 接頭辞_walk、_run、_air、_fall、_land、_squeeze のフォルダ。跳ぶ時は確認用の操縦が決める。
    ///                          車（カメラ）は -kmh で進み、ネコは -ninja の x のずれの位置を保とうとして追いかける
    ///   -follow 0.4              写す範囲を、ネコの上下に合わせてずらす。値は、ネコの体の中心を置く画面の高さ（下から 0〜1）。
    ///                          カメラの位置と向きは変えず、写す範囲だけをなめらかに動かす
    ///   -sun "方位,高さ"         太陽の向き（度）。方位は窓の外（+Z）から進む向き（+X）へ測る。ネコの影の落ちる向きと長さが決まる
    ///   -stage                 組み立てた場面（Assets/DevData/名前.unity）を、Unity のカメラを通して撮る
    /// </summary>
    public static class Shot
    {
        [Serializable] class ViewList { public ViewJson[] views; }
        [Serializable] class ViewJson
        {
            public string image;
            public int w, h;
            public float fx, fy, cx, cyUp;
            public float[] pos;
            public float[] worldToView;
        }

        static Material _voidMaterial;
        static DigMask _dig;

        public static void Run()
        {
            string name = Arg("-splat");
            string dir = "Assets/DevData/";
            Directory.CreateDirectory("shots");
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-stage") >= 0)
            {
                StageShot(name);
                return;
            }
            var bytes = File.ReadAllBytes(dir + name + ".bytes");
            var native = new NativeArray<byte>(bytes, Allocator.Temp);
            using var cloud = new SplatCloud(native);
            native.Dispose();
            var material = new Material(Shader.Find("Window/Splat"));
            var spriteMaterial = new Material(Shader.Find("Window/SplatSprite"));
            _voidMaterial = Arg("-void") != null ? new Material(Shader.Find("Window/DotVoid")) : null;
            Directory.CreateDirectory("shots");
            Debug.Log($"[Shot] {name}: {cloud.Count} 個");

            string views = Arg("-views");
            if (views != null)
            {
                var list = JsonUtility.FromJson<ViewList>(File.ReadAllText(dir + name + ".views.json"));
                foreach (string s in views.Split(','))
                {
                    var v = list.views[int.Parse(s)];
                    var m = Matrix4x4.identity;
                    for (int r = 0; r < 3; r++)
                        for (int c = 0; c < 3; c++)
                            m[r, c] = v.worldToView[r * 3 + c];
                    var view = new SplatView
                    {
                        Position = new Vector3(v.pos[0], v.pos[1], v.pos[2]), WorldToView = m,
                        Fx = v.fx, Fy = v.fy, Cx = v.cx, CyUp = v.cyUp,
                    };
                    Save(cloud, material, spriteMaterial, view, null, v.w, v.h, $"shots/{name}_view{s}.png");
                }
            }

            string game = Arg("-game");
            if (game != null)
            {
                string[] p = game.Split(',');
                var pos = new Vector3(Num(p[0]), cloud.TrackHeight + Num(p[1]), cloud.TrackDepth + Num(p[2]));
                var view = SplatView.Level(pos, Num(Arg("-fov") ?? RoadSpec.HorizontalFovDeg.ToString(CultureInfo.InvariantCulture)), 1920, 1080);
                view.CyUp += Num(Arg("-shift") ?? "0") * 1080f;
                float kmh = Num(Arg("-kmh") ?? "0");
                float shutter = Num(Arg("-shutter") ?? "250");
                view.ShutterTravel = kmh / 3.6f / shutter;
                if (_voidMaterial != null)
                {
                    string[] vd = Arg("-void").Split(',');
                    view.VoidDepth = Num(vd[0]);
                    view.GroundHeight = Num(vd[1]);
                }
                string ninja = Arg("-ninja");
                Texture2D tex;
                var run = new List<Texture2D>();
                string art = Arg("-art");
                if (art != null)
                {
                    string[] files = Directory.Exists(art) ? Directory.GetFiles(art, "*.png") : new[] { art };
                    Array.Sort(files, StringComparer.Ordinal);
                    foreach (string f in files)
                    {
                        var t = new Texture2D(2, 2, TextureFormat.RGBA32, false, true) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                        t.LoadImage(File.ReadAllBytes(f));
                        run.Add(t);
                    }
                    // PixelLab の連番は先頭（_00）が元の止め絵なので、走りの回しからは外す
                    if (run.Count > 2 && files[0].EndsWith("_00.png")) run.RemoveAt(0);
                    Trim(run);
                    tex = run[0];
                }
                else
                {
                    tex = PlaceholderNinja.Create();
                }
                // 途中で切り替える動き。開始の秒と、そのコマ
                var acts = new List<(float start, List<Texture2D> frames)>();
                foreach (string a in (Arg("-acts") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] part = a.Split('@');
                    string[] actFiles = Directory.GetFiles(part[0], "*.png");
                    Array.Sort(actFiles, StringComparer.Ordinal);
                    var list = new List<Texture2D>();
                    foreach (string f in actFiles)
                    {
                        var t = new Texture2D(2, 2, TextureFormat.RGBA32, false, true) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
                        t.LoadImage(File.ReadAllBytes(f));
                        list.Add(t);
                    }
                    acts.Add((Num(part[1]), list));
                }
                int baseHeight = tex.height;
                float artFps = Num(Arg("-artfps") ?? "12");
                string[] erode = Arg("-erode")?.Split(',');
                List<SplatSprite> Sprites(float camX)
                {
                    if (ninja == null) return null;
                    string[] q = ninja.Split(',');
                    float tall = Num(q[3]);
                    if (run.Count > 1) tex = run[Mathf.FloorToInt(view.Now * artFps) % run.Count];
                    foreach (var act in acts)
                    {
                        int frame = Mathf.FloorToInt((view.Now - act.start) * artFps);
                        if (frame < 0 || frame >= act.frames.Count) continue;
                        tex = act.frames[frame];
                        tall = Num(q[3]) * tex.height / baseHeight;
                    }
                    if (erode != null)
                    {
                        view.ErodeCenter = new Vector3(camX + Num(q[0]), Num(q[1]) + tall * 0.5f, Num(q[2]));
                        view.ErodeRadius = Num(erode[0]);
                        view.ErodeDepthScale = Num(erode[1]);
                        view.ErodeCell = erode.Length > 2 ? Num(erode[2]) : tall / tex.height;
                    }
                    return new List<SplatSprite>
                    {
                        new SplatSprite
                        {
                            Texture = tex, Tint = Color.white,
                            Position = new Vector3(camX + Num(q[0]), Num(q[1]), Num(q[2])),
                            Size = new Vector2(tall * tex.width / tex.height, tall),
                        },
                    };
                }

                string film = Arg("-film");
                if (film != null)
                {
                    string[] f = film.Split(',');
                    float fps = Num(f[1]);
                    int frames = Mathf.RoundToInt(Num(f[0]) * fps);
                    Directory.CreateDirectory($"shots/{name}_film");
                    var breaks = new List<(Bounds box, float time)>();
                    foreach (string b in (Arg("-break") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
                    {
                        string[] v = b.Split(',');
                        breaks.Add((new Bounds(new Vector3(Num(v[0]), Num(v[1]), Num(v[2])), new Vector3(Num(v[3]), Num(v[4]), Num(v[5]))), Num(v[6])));
                    }
                    view.BreakPush = new Vector3(Num(Arg("-push") ?? "0"), 1.5f, 0f);
                    if (Arg("-phys") != null)
                    {
                        PhysFilm(cloud, material, spriteMaterial, view, pos, kmh, fps, frames, name, Num(ninja.Split(',')[0]));
                        return;
                    }
                    string[] dig = Arg("-dig")?.Split(',');
                    string[] pit = Arg("-pit")?.Split(',');
                    string[] nin = ninja?.Split(',');
                    string[] move = Arg("-move")?.Split(',');
                    if (move != null)
                    {
                        var box = new Bounds(new Vector3(Num(move[0]), Num(move[1]), Num(move[2])), new Vector3(Num(move[3]), Num(move[4]), Num(move[5])));
                        Debug.Log($"[Shot] {cloud.Group(box)} 個を1つの物にした");
                        view.GroupPivot = new Vector3(box.center.x, box.min.y, box.center.z);
                    }
                    string[] digz = (Arg("-digz") ?? "0,0").Split(',');
                    view.DigNear = Num(digz[0]);
                    view.DigFar = Num(digz[1]);
                    _dig = new DigMask(cloud.TrackMinX - 20f, cloud.TrackMaxX + 20f, view.GroundHeight - 3f, view.GroundHeight + 9f, 0.06f);
                    for (int i = 0; i < frames; i++)
                    {
                        view.Now = i / fps;
                        for (int k = breaks.Count - 1; k >= 0; k--)
                        {
                            if (breaks[k].time > view.Now) continue;
                            Debug.Log($"[Shot] {breaks[k].time:F2} 秒: {cloud.Break(breaks[k].box, breaks[k].time)} 個を壊した");
                            breaks.RemoveAt(k);
                        }
                        view.Position = pos + new Vector3(i * kmh / 3.6f / fps, 0f, 0f);
                        if (move != null)
                        {
                            float phase = view.Now * 2.6f * Mathf.PI;
                            view.GroupMove = new Vector3(view.Position.x - pos.x, Mathf.Abs(Mathf.Sin(phase)) * Num(move[6]), 0f);
                            view.GroupRotation = Quaternion.Euler(0f, 0f, -Num(move[7]) + Mathf.Sin(phase * 2f) * 4f);
                        }
                        float zMid = 0.5f * (view.DigNear + view.DigFar), zSize = view.DigFar - view.DigNear;
                        if (dig != null && view.Now >= Num(dig[3]))
                        {
                            float nx = view.Position.x + (nin != null ? Num(nin[0]) : 0f);
                            var area = new Rect(nx - Num(dig[1]) * 0.5f, Num(dig[0]) - Num(dig[2]) * 0.5f, Num(dig[1]), Num(dig[2]));
                            if (_dig.Dig(area) > 0)
                                cloud.Break(new Bounds(new Vector3(area.center.x, area.center.y, zMid), new Vector3(area.width, area.height, zSize)), view.Now);
                        }
                        if (pit != null && view.Now >= Num(pit[3]))
                        {
                            var area = new Rect(Num(pit[0]) - Num(pit[1]) * 0.5f, view.GroundHeight - Num(pit[2]), Num(pit[1]), Num(pit[2]) + 0.15f);
                            if (_dig.Dig(area) > 0)
                                cloud.Break(new Bounds(new Vector3(area.center.x, area.center.y, zMid), new Vector3(area.width, area.height, zSize)), view.Now);
                        }
                        var filmSprites = Sprites(view.Position.x);
                        Save(cloud, material, spriteMaterial, view, filmSprites, 1920, 1080, $"shots/{name}_film/{i:0000}.png", false);
                    }
                    Debug.Log($"[Shot] shots/{name}_film/ {frames} コマ");
                    return;
                }
                string tag = Arg("-tag") ?? $"{p[0]}_{p[1]}_{p[2]}";
                var stillSprites = Sprites(pos.x);
                Save(cloud, material, spriteMaterial, view, stillSprites, 1920, 1080, $"shots/{name}_game_{tag}.png");
            }
        }

        static void Save(SplatCloud cloud, Material material, Material spriteMaterial, in SplatView view,
            List<SplatSprite> sprites, int w, int h, string path, bool log = true)
        {
            var rt = SplatDraw.CreateTarget(w, h);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            SplatDraw.Render(cloud, material, spriteMaterial, rt, view, sprites, _voidMaterial, _dig);
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            RenderTexture.active = prev;
            var px = tex.GetRawTextureData<Color32>();
            for (int i = 0; i < px.Length; i++)
            {
                var c = px[i];
                c.a = 255;
                px[i] = c;
            }
            File.WriteAllBytes(path, tex.EncodeToPNG());
            if (log) Debug.Log($"[Shot] {path} {watch.ElapsedMilliseconds} ms、描いた数 {SplatDraw.LastDrawn}");
            UnityEngine.Object.DestroyImmediate(tex);
            rt.Release();
        }

        const float ShadowLift = 1.5f;
        const float FootSink = 0.012f, FootBack = 0.05f;
        static Texture2D _blob;

        /// <summary>ふちがぼけた丸。足元を暗くするのに使う。</summary>
        static Texture2D SoftBlob()
        {
            if (_blob != null) return _blob;
            const int n = 32;
            _blob = new Texture2D(n, n, TextureFormat.RGBA32, false, true) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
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

        sealed class Clip
        {
            public List<Texture2D> Frames = new List<Texture2D>();
            public float Cx, Cy, GroundPxPerFrame, MppScale = 1f;
            public ClipMeta Meta;

            /// <summary>体の通り道（跳び乗る、降りる）。mpp は、この動きの絵の1画素あたりの m。</summary>
            public CatPath Path(float mpp) => new CatPath
            {
                Duration = Meta.duration, NaturalDx = Meta.dx_px * mpp, NaturalDy = Meta.dy_px * mpp, U = Meta.path_u, V = Meta.path_v,
            };
        }

        [Serializable] class ClipMeta
        {
            public float cx, cy, fps, ground_px_per_frame, mpp_scale = 1f, dx_px, dy_px, duration;
            public float[] path_u, path_v, foot_px;
        }
        [Serializable] class Lane
        {
            public float x0, step;
            public float[] z;

            public float At(float x)
            {
                float f = Mathf.Clamp((x - x0) / step, 0f, z.Length - 1.001f);
                int i = Mathf.FloorToInt(f);
                return Mathf.Lerp(z[i], z[i + 1], f - i);
            }
        }

        static Clip LoadClip(string folder)
        {
            var clip = new Clip();
            string[] files = Directory.GetFiles(folder, "*.png");
            Array.Sort(files, StringComparer.Ordinal);
            foreach (string f in files)
            {
                var t = new Texture2D(2, 2, TextureFormat.RGBA32, false, true) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
                t.LoadImage(File.ReadAllBytes(f));
                clip.Frames.Add(t);
            }
            var meta = JsonUtility.FromJson<ClipMeta>(File.ReadAllText(folder + "/meta.json"));
            clip.Cx = meta.cx;
            clip.Cy = meta.cy;
            clip.GroundPxPerFrame = meta.ground_px_per_frame;
            clip.MppScale = meta.mpp_scale > 0f ? meta.mpp_scale : 1f;
            clip.Meta = meta;
            return clip;
        }

        /// <summary>ネコを物理で動かして撮る。体の状態から動きを選び、絵の重心を体の位置に合わせて置く。</summary>
        static void PhysFilm(SplatCloud cloud, Material material, Material spriteMaterial, SplatView view, Vector3 camStart,
            float kmh, float fps, int frames, string name, float catOffset)
        {
            string[] a = Arg("-phys").Split(',');
            float mpp = Num(a[2]);
            var terrain = TerrainGrid.FromBytes(File.ReadAllBytes($"Assets/DevData/{name}.terrain.bytes"));
            var lane = JsonUtility.FromJson<Lane>(File.ReadAllText($"Assets/DevData/{name}.lane.json"));
            string[] sun = (Arg("-sun") ?? "35,55").Split(',');
            float az = Num(sun[0]) * Mathf.Deg2Rad, el = Num(sun[1]) * Mathf.Deg2Rad;
            var toSun = new Vector3(Mathf.Cos(el) * Mathf.Sin(az), Mathf.Sin(el), Mathf.Cos(el) * Mathf.Cos(az));
            var clips = new Dictionary<CatClip, Clip>
            {
                { CatClip.Walk, LoadClip(a[0] + "_walk") }, { CatClip.Run, LoadClip(a[0] + "_run") },
                { CatClip.Air, LoadClip(a[0] + "_air") }, { CatClip.Fall, LoadClip(a[0] + "_fall") },
                { CatClip.Land, LoadClip(a[0] + "_land") }, { CatClip.Squeeze, LoadClip(a[0] + "_squeeze") },
                { CatClip.JumpUp, LoadClip(a[0] + "_jumpup") }, { CatClip.JumpDown, LoadClip(a[0] + "_jumpdown") },
            };
            var upPath = clips[CatClip.JumpUp].Path(mpp * clips[CatClip.JumpUp].MppScale);
            var downPath = clips[CatClip.JumpDown].Path(mpp * clips[CatClip.JumpDown].MppScale);
            Debug.Log($"[Shot] 跳び乗る動き: 上へ {upPath.NaturalDy:F2} m、前へ {upPath.NaturalDx:F2} m、{upPath.Duration:F2} 秒。"
                + $"降りる動き: 下へ {-downPath.NaturalDy:F2} m、前へ {downPath.NaturalDx:F2} m、{downPath.Duration:F2} 秒");
            // 歩くときの重心の高さ。空中の動きは、重心がこの高さに来るように置く
            float centreHeight = clips[CatClip.Walk].Cy * mpp * clips[CatClip.Walk].MppScale;
            float speed = kmh / 3.6f;
            var body = new CatBody(terrain, camStart.x + catOffset, camStart.y + 3f);
            // 絵を等倍（1秒24コマ）で回したときに体が進む速さ。着いている足が絵の中で後ろへ動く速さから決まる
            var motion = new CatMotion
            {
                WalkNaturalSpeed = clips[CatClip.Walk].GroundPxPerFrame * mpp * clips[CatClip.Walk].MppScale * 24f,
                RunNaturalSpeed = clips[CatClip.Run].GroundPxPerFrame * mpp * clips[CatClip.Run].MppScale * 24f,
            };
            Debug.Log($"[Shot] 等倍での速さ: 歩き {motion.WalkNaturalSpeed:F2} m/s、走り {motion.RunNaturalSpeed:F2} m/s。車は {speed:F2} m/s");
            const int Sub = 4;
            float follow = Num(Arg("-follow") ?? "-1");
            float centreUp = view.CyUp, shiftVelocity = 0f, centreX = view.Cx, shiftVelocityX = 0f;
            float followX = (catOffset * view.Fx / Mathf.Max(0.5f, lane.At(camStart.x) - camStart.z) + view.Cx) / 1920f;
            var log = new System.Text.StringBuilder();
            CatClip last = CatClip.Walk;
            for (int i = 0; i < frames; i++)
            {
                for (int k = 0; k < Sub; k++)
                {
                    float t = (i + k / (float)Sub) / fps, dt = 1f / (fps * Sub);
                    float want = camStart.x + speed * t + catOffset;
                    // 遅れを取り戻す速さは、歩きのまま出せる範囲に抑える。今の走りの絵は全力の走りで、少し急ぐだけの速さには合わない
                    float target = Mathf.Min(speed + Mathf.Clamp((want - body.X) * 1.5f, -speed * 0.6f, speed * 1.5f),
                        Mathf.Max(speed, CatMotion.RunAbove - 0.05f));
                    CatPilot.Act(terrain, body, upPath, downPath);
                    body.Step(terrain, dt, target * motion.SpeedScale, 0f);
                    motion.Advance(body, dt);
                    if (motion.Clip != last)
                    {
                        log.Append($" {t:F2}s {motion.Clip}@x{body.X:F1},y{body.Y:F2}");
                        last = motion.Clip;
                    }
                }
                view.Now = i / fps;
                view.Position = camStart + new Vector3(speed * i / fps, 0f, 0f);
                var clip = clips[motion.Clip];
                bool path = motion.Clip == CatClip.JumpUp || motion.Clip == CatClip.JumpDown;
                bool once = motion.Clip == CatClip.Air || motion.Clip == CatClip.Land || path;
                float cm = mpp * clip.MppScale;
                int n = clip.Frames.Count;
                int frame = once ? Mathf.Min(n - 1, Mathf.FloorToInt(motion.Time * (n - 1))) : Mathf.FloorToInt(motion.Time * 24f) % n;
                var tex = clip.Frames[frame];
                bool air = motion.Clip == CatClip.Air || motion.Clip == CatClip.Fall || path;
                float w = tex.width * cm, h = tex.height * cm;
                float left = body.X - clip.Cx * cm;
                float bottom = air ? body.Y + centreHeight - clip.Cy * cm : body.Y;
                if (path && clip.Meta.foot_px != null && clip.Meta.foot_px.Length == n)
                {
                    // 動きの始めと終わりは足が着いている。その間は、重心でなく、いちばん下の足を面の高さに合わせる
                    float planted = Mathf.Max(1f - Mathf.InverseLerp(0.2f, 0.3f, motion.Time), Mathf.InverseLerp(0.85f, 0.95f, motion.Time));
                    float onFeet = body.Y + clip.Meta.foot_px[frame] * cm - clip.Cy * cm;
                    bottom = Mathf.Lerp(bottom, onFeet, planted);
                }
                float lineZ = lane.At(body.X);
                if (follow >= 0f)
                {
                    // ネコの体の中心が、画面の決めた高さに来るように、写す範囲を上下にずらす。急に動かすと酔うので、ばねで追う
                    // 跳ぶ・落ちる間は速く追う。少し先の位置を見て追うと、遅れが目立たない
                    float ahead = body.Grounded ? 0f : body.Vy * 0.08f;
                    float want = follow * 1080f - view.Fy * (body.Y + ahead + centreHeight - view.Position.y) / (lineZ - view.Position.z);
                    centreUp = i == 0 ? want : Mathf.SmoothDamp(centreUp, want, ref shiftVelocity, body.Grounded ? 0.3f : 0.1f, Mathf.Infinity, 1f / fps);
                    view.CyUp = centreUp;
                    // 横も、ネコが画面の決めた位置から外れないように追う。車は一定の速さで進むので、着地で遅れたネコは
                    // 写す範囲のほうを寄せて画面に残す
                    float wantX = followX * 1920f - view.Fx * (body.X - view.Position.x) / (lineZ - view.Position.z);
                    centreX = i == 0 ? wantX : Mathf.SmoothDamp(centreX, wantX, ref shiftVelocityX, 0.25f, Mathf.Infinity, 1f / fps);
                    view.Cx = centreX;
                }
                var sprites = new List<SplatSprite>();

                // 影。足の下の面が目より十分低ければ、その面に体の形の影を落とす（太陽と反対の向きへ、高さに応じて伸びる）。
                // 目の高さに近い面（塀の上）は上面がほとんど見えないので、足元を暗くするだけにする
                float floor = terrain.GroundBelow(body.X, body.Y + 0.05f);
                if (floor < view.Position.y - 0.3f)
                {
                    Vector3 Drop(Vector3 p) => p - toSun * ((p.y - floor) / toSun.y) + new Vector3(0f, 0.01f, 0f);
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
                        Position = new Vector3(body.X, body.Y - 0.02f, lineZ + 0.01f), Size = new Vector2(w * 0.6f, 0.045f),
                    });
                }
                // 当たり判定の上端は、見た目の上端より 1〜2cm 高く出る（升目の刻みと、ふちの粒のにじみ）。そのぶん体を下げ、
                // 塀の手前の面より少し奥に立たせる。こうすると、塀のふちが足の先を隠して、乗っているように見える
                sprites.Add(new SplatSprite { Texture = tex, Tint = Color.white, Position = new Vector3(left + w * 0.5f, bottom - FootSink, lineZ + FootBack), Size = new Vector2(w, h) });
                sprites.Sort((p, q) => q.Position.z.CompareTo(p.Position.z));
                Save(cloud, material, spriteMaterial, view, sprites, 1920, 1080, $"shots/{name}_film/{i:0000}.png", false);
            }
            Debug.Log($"[Shot] 動きの移り変わり:{log}");
            Debug.Log($"[Shot] shots/{name}_film/ {frames} コマ");
        }

        static void StageShot(string name)
        {
            UnityEditor.SceneManagement.EditorSceneManager.OpenScene($"Assets/DevData/{name}.unity");
            var cam = UnityEngine.Object.FindFirstObjectByType<Camera>();
            var rt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            cam.targetTexture = rt;
            cam.Render();
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(1920, 1080, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, 1920, 1080), 0, 0);
            RenderTexture.active = prev;
            cam.targetTexture = null;
            string path = $"shots/{name}_stage.png";
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Debug.Log("[Shot] " + path);
        }

        /// <summary>
        /// 絵のまわりの透明な余白を切り落とす。段階ごとに余白の広さが違うと、同じ身長を指定しても大きさがそろわないため。
        /// 連番は、どのコマでも同じ枠で切る（コマごとに切ると走りが揺れる）。
        /// </summary>
        static void Trim(List<Texture2D> frames)
        {
            int w = frames[0].width, h = frames[0].height;
            int x0 = w, y0 = h, x1 = -1, y1 = -1;
            foreach (var t in frames)
            {
                var px = t.GetPixels32();
                for (int y = 0; y < h; y++)
                {
                    for (int x = 0; x < w; x++)
                    {
                        if (px[y * w + x].a < 16) continue;
                        if (x < x0) x0 = x;
                        if (x > x1) x1 = x;
                        if (y < y0) y0 = y;
                        if (y > y1) y1 = y;
                    }
                }
            }
            if (x1 < x0) return;
            int cw = x1 - x0 + 1, ch = y1 - y0 + 1;
            for (int i = 0; i < frames.Count; i++)
            {
                var cut = new Texture2D(cw, ch, TextureFormat.RGBA32, false, true)
                {
                    filterMode = cw > 256 ? FilterMode.Bilinear : FilterMode.Point, wrapMode = TextureWrapMode.Clamp,
                };
                cut.SetPixels(frames[i].GetPixels(x0, y0, cw, ch));
                cut.Apply(false);
                frames[i] = cut;
            }
        }

        static float Num(string s) => float.Parse(s, CultureInfo.InvariantCulture);

        static string Arg(string key)
        {
            string[] args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, key);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }
    }
}
