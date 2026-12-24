using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using Window.App;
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
    ///   -split 0.5               実機と同じ描き方（景色を半分の解像度、板は等倍）で撮る
    ///   -digterrain "x0,y0,x1,y1" -phys で、当たり判定だけを掘る（今の舞台にない高さの段を試す）
    ///   -jumps "3.2,7"           -phys で、その秒に跳ぶ入力を入れる
    ///   -moves "0:1,6:0,8:-1"    -phys で、その秒から進む向きを変える（右 1、左 -1、止まる 0）。なければ右へ歩き続ける
    ///   -creep "2:1,5:0"         -phys で、その秒から忍び足にする（1）、ふつうの歩きに戻す（0）
    ///   -mouse 1                 -phys で、塀にネズミを来させる。"auto,1,0.6" なら、忍び寄って捕る操縦が操作する
    ///                          （向きと、跳ぶ距離。-moves は使わない）
    ///   -skills "nose,mouth"     -mouse で、取った強化。-caught 30 は、それまでに捕った数（来る種類が変わる）
    ///   -invite "Wood,Roof+"     -mouse で、来るネズミの種類を順に決める（+ は2匹いっしょ）
    ///   -skillmap "得点,強化,…"   -stage で、強化の画面を開いて撮る
    ///   -visitor "フォルダ,屋根x"   -phys で、奥の屋根から別のネコを来させる
    ///   -hiss 3                  -phys で、その秒に声を出させる
    ///   -from 28                 -phys で、その秒までは進めるだけで、絵を書き出さない（長く止まった後の仕草を撮るとき）
    ///   -trace ファイル          -phys で、景色を描かずに、主役の絵の置き場所だけを全コマ書き出す（tools/seam_check.py が読む）
    ///   -seams 0.4               -phys で、動きが切り替わってからその秒数だけを書き出す（つなぎ目を1コマずつ見る）
    ///   -wires 1                 -phys で、描き足す電線を描く
    ///   -grain 0.5               -phys で、塀の肌の模様を重ねる（値は強さ）
    ///   -follow 0.4              写す範囲を、ネコの上下に合わせてずらす。値は、ネコの体の中心を置く画面の高さ（下から 0〜1）。
    ///                          カメラの位置と向きは変えず、写す範囲だけをなめらかに動かす
    ///   -sun "方位,高さ"         太陽の向き（度）。方位は窓の外（+Z）から進む向き（+X）へ測る。ネコの影の落ちる向きと長さが決まる
    ///   -stage                 組み立てた場面（Assets/DevData/名前.unity）を、Unity のカメラを通して撮る
    ///   -wall 1                -stage で、つながっている次の塀を撮る
    ///   -minx -4.2              -phys で、これより左へ戻れなくする
    ///   -asleep 1234            -phys で、寝ている所から始め、その得点を出す（-mouse と一緒に）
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
                StageShot(name, Arg("-size")?.Split(','));
                return;
            }
            var bytes = File.ReadAllBytes(dir + name + ".bytes");
            var native = new NativeArray<byte>(bytes, Allocator.Temp);
            // -web: ブラウザ版の描き方（粒をテクスチャに置く）で撮り、ふだんの描き方と見比べる。-split と一緒に使う
            bool web = Array.IndexOf(Environment.GetCommandLineArgs(), "-web") >= 0;
            if (web) SplatCloud.InTextures = true;
            using var cloud = new SplatCloud(native);
            native.Dispose();
            var material = new Material(Shader.Find(web ? "Window/SplatWeb" : "Window/Splat"));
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

        static Material _blitMaterial;

        static void Save(SplatCloud cloud, Material material, Material spriteMaterial, in SplatView view,
            List<SplatSprite> sprites, int w, int h, string path, bool log = true)
        {
            var rt = SplatDraw.CreateTarget(w, h);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            // -split 0.5 は、実機と同じ描き方（景色をその割合の解像度で描き、板は等倍）で撮る
            if (Arg("-split") != null)
            {
                SplatDraw.Lean = Arg("-oldsplat") == null;     // 前の描き方と見比べる
                if (_blitMaterial == null) _blitMaterial = new Material(Shader.Find("Window/SplatBlit")) { hideFlags = HideFlags.HideAndDontSave };
                SplatDraw.RenderSplit(cloud, material, spriteMaterial, _blitMaterial, rt, view, sprites, Num(Arg("-split")));
            }
            else SplatDraw.Render(cloud, material, spriteMaterial, rt, view, sprites, _voidMaterial, _dig);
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

        /// <summary>撮影用に、フォルダの連番と meta.json から動きを読む。</summary>
        static CatClipData LoadClip(string folder)
        {
            var clip = new CatClipData();
            string[] files = Directory.GetFiles(folder, "*.png");
            Array.Sort(files, StringComparer.Ordinal);
            foreach (string f in files)
            {
                var t = new Texture2D(2, 2, TextureFormat.RGBA32, false, true) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
                t.LoadImage(File.ReadAllBytes(f));
                t.name = $"{Path.GetFileName(folder)}/{Path.GetFileName(f)}";
                clip.Frames.Add(t);
            }
            clip.Meta = JsonUtility.FromJson<CatClipMeta>(File.ReadAllText(folder + "/meta.json"));
            return clip;
        }

        [Serializable]
        sealed class GrainSize { public float width_m, height_m; }

        /// <summary>ネコを物理で動かして撮る。場面の進め方は、実機と同じ CatDirector。</summary>
        static void PhysFilm(SplatCloud cloud, Material material, Material spriteMaterial, SplatView baseView, Vector3 camStart,
            float kmh, float fps, int frames, string name, float catOffset)
        {
            string[] a = Arg("-phys").Split(',');
            var terrain = TerrainGrid.FromBytes(File.ReadAllBytes($"Assets/DevData/{name}.terrain.bytes"));
            var lane = JsonUtility.FromJson<LaneData>(File.ReadAllText($"Assets/DevData/{name}.lane.json"));
            // -digterrain "x0,y0,x1,y1" は、当たり判定だけをその四角で掘る（景色は変えない）。今の舞台にない高さの段を試すのに使う
            if (Arg("-digterrain") != null)
            {
                string[] d = Arg("-digterrain").Split(',');
                terrain.Dig(Num(d[0]), Num(d[1]), Num(d[2]), Num(d[3]));
            }
            var clips = new CatClips();
            // 接頭辞が / で終わっていれば、その下の動きごとのフォルダを読む（実機用に詰めた絵。Assets/DevData/Resources/Cat/）
            foreach (var (clip, clipName) in CatClips.Names) clips.Add(clip, LoadClip(a[0].EndsWith("/") ? a[0] + clipName : $"{a[0]}_{clipName}"));
            string[] sun = (Arg("-sun") ?? "35,55").Split(',');
            var director = new CatDirector(terrain, lane, clips, new CatDirector.Settings
            {
                Mpp = Num(a[2]), Speed = kmh / 3.6f, CatOffset = catOffset, FovDeg = Num(Arg("-fov") ?? RoadSpec.HorizontalFovDeg.ToString(CultureInfo.InvariantCulture)),
                Follow = Num(Arg("-follow") ?? "-1"), ToSun = CatDirector.SunDirection(Num(sun[0]), Num(sun[1])), Start = camStart, Autopilot = true,
                Seed = (uint)Num(Arg("-seed") ?? "1"),
                // 実機の場面（CatStage）と同じく、景色のある区間の中だけを歩ける
                MinX = Mathf.Max(cloud.TrackMinX + 1.5f, Num(Arg("-minx") ?? "-999")), MaxX = cloud.TrackMaxX - 1.5f,
            });
            if (Arg("-visitor") != null)
            {
                // -visitor "絵のフォルダ,屋根のx"。フォルダの下は tools/pack_visitor.py の出力。
                // 屋根の縁は、tools/splat_roofs.py が拾った中から近い物を使う
                string[] v = Arg("-visitor").Split(',');
                var roofs = JsonUtility.FromJson<RoofData>(File.ReadAllText($"Assets/DevData/{name}.roofs.json"));
                var roof = roofs.Nearest(Num(v[1]));
                Debug.Log($"[Shot] 屋根の縁 x{roof.x:F2} 高さ{roof.y:F2} 奥行き{roof.z:F2} 勾配{roof.slope:F2}");
                director.Visitor = new CatVisitor(Array.ConvertAll(CatVisitor.Names, n => LoadClip($"{v[0]}/{n}")), Num(a[2]), roof, terrain, lane);
            }
            var log = new System.Text.StringBuilder();
            director.ClipChanged = c => log.Append($" {director.Time:F2}s {c}@x{director.Body.X:F1},y{director.Body.Y:F2}");
            // 鳴る音を記録する。tools/film_sound.py が、これを読んで動画に音を付ける。周りの音の間合いは、-seed で変わる
            // 秒は動画の時刻。跳びつく間はスローになるので、場面の時刻（director.Time）とはずれる
            var heard = new System.Text.StringBuilder();
            float filmed = 0f;
            var plan = new SoundPlan((int)Num(Arg("-seed") ?? "1"))
            {
                Play = s => heard.Append(FormattableString.Invariant($" {filmed + s.Delay:F3}/{s.Name}/{s.Volume:F3}/{s.Pitch:F3}/{s.Pan:F2}/{s.PanTo:F2}")),
            };
            director.Foley.Cue = plan.On;
            // 音楽は、大きさがコマごとに変わるので、コマごとに残す（名前/頭から鳴らした回数/大きさ）。-musicset 1 で b の組
            var music = new MusicPlan();
            var played = new System.Text.StringBuilder();
            Debug.Log($"[Shot] 等倍での速さ: 歩き {director.Motion.WalkNaturalSpeed:F2} m/s、走り {director.Motion.RunNaturalSpeed:F2} m/s。車は {kmh / 3.6f:F2} m/s");
            director.Butterfly.Happened = what => log.Append($" {director.Time:F2}s {what}");
            // -moves "0:1,6:0,7.5:-1" は、その秒から進む向き（右 1、左 -1、止まる 0）を変える。なければ右へ歩き続ける
            var moves = new List<(float time, int side)> { (0f, 1) };
            if (Arg("-moves") != null)
            {
                moves.Clear();
                foreach (string m in Arg("-moves").Split(',')) moves.Add((Num(m.Split(':')[0]), (int)Num(m.Split(':')[1])));
            }
            // -grain 0.5 は、塀の肌の模様（Assets/DevData/名前.detail.png、tools/wall_detail.py）を、その強さで塀に重ねる
            Texture2D grainTex = null;
            float grainStrength = Num(Arg("-grain") ?? "0");
            Vector2 grainSize = Vector2.one;
            if (grainStrength > 0f)
            {
                grainTex = new Texture2D(2, 2, TextureFormat.RGBA32, true, true) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear };
                grainTex.LoadImage(File.ReadAllBytes($"Assets/DevData/{name}.detail.png"));
                var size = JsonUtility.FromJson<GrainSize>(File.ReadAllText($"Assets/DevData/{name}.detail.json"));
                grainSize = new Vector2(size.width_m, size.height_m);
            }
            // -wires 1 は、描き足す電線（Assets/DevData/名前.wires.json、tools/splat_wires.py）を描く
            WireSet wires = Arg("-wires") != null && File.Exists($"Assets/DevData/{name}.wires.json")
                ? new WireSet(JsonUtility.FromJson<WireData>(File.ReadAllText($"Assets/DevData/{name}.wires.json"))) : null;
            var creeps = new List<(float time, bool on)>();
            foreach (string c in (Arg("-creep") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)) creeps.Add((Num(c.Split(':')[0]), c.Split(':')[1] == "1"));
            HuntBot bot = null;
            if (Arg("-mouse") != null)
            {
                var net = new HuntNet();
                net.Load(0, (Arg("-skills") ?? "").Split(','));
                director.Hunt = new MouseHunt(MouseArt.FromResources("Mouse"), HuntShow.FromResources("Mouse"), net, (uint)Num(Arg("-seed") ?? "1"));
                // -invite "Wood,Brown,Roof+" は、来る種類を順に決める（+ は2匹いっしょ）
                foreach (string who in (Arg("-invite") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
                    director.Hunt.Mouse.Invite((MouseKind)Enum.Parse(typeof(MouseKind), who.TrimEnd('+')), who.EndsWith("+"));
                director.Hunt.Mouse.Carry((int)Num(Arg("-caught") ?? "0"), 0, 0);
                director.Hunt.Scored = () => log.Append($" 得点+{director.Hunt.Mouse.LastPoints}（{director.Hunt.Mouse.Kind}、計{net.Points}）");
                director.Hunt.Mouse.Happened = what => log.Append($" {director.Time:F2}s {what}@x{director.Hunt.Mouse.X:F1}、主役@x{director.Body.X:F1}");
                string[] b = Arg("-mouse").Split(',');
                if (b[0] == "auto") bot = new HuntBot(b.Length > 1 ? (int)Num(b[1]) : 1, b.Length > 2 ? Num(b[2]) : 9f);
            }
            if (Arg("-asleep") != null)                    // -asleep 1234 は、寝ている所から始め、その得点を出す
            {
                director.Motion.StartAsleep();
                director.Hunt?.Gift((int)Num(Arg("-asleep")));
            }
            float hissAt = Num(Arg("-hiss") ?? "-1");      // -hiss 3 は、その秒に声を出させる（ふだんは鳴く。別のネコが近ければ威嚇）
            // -jumps "3.2,7" は、その秒に跳ぶ入力を入れる。受け付けられたかを記録する
            var jumps = new List<float>();
            if (Arg("-jumps") != null) foreach (string j in Arg("-jumps").Split(',')) jumps.Add(Num(j));
            int stuck = 0;
            var rival = RivalCat.Act.Waiting;
            float saveFrom = Num(Arg("-from") ?? "0");
            var seamClip = CatClip.Walk;
            float seamAt = -99f;
            var sprites = new List<SplatSprite>();
            var trace = Arg("-trace") != null ? new System.Text.StringBuilder("t,clip,frame,tex,x,y,w,h,a,utex,ux,uy,uw,uh,ua,bodyx,bodyy,sx,sy,pose" + string.Concat(System.Linq.Enumerable.Select(System.Linq.Enumerable.Range(0, PoseBlend.Points), k => $",x{k},y{k}")) + "\n") : null;
            for (int i = 0; i < frames; i++)
            {
                foreach (var (time, side) in moves) if (i / fps >= time) director.Move = side;
                foreach (var (time, on) in creeps) if (i / fps >= time) director.Creeping = on;
                if (bot != null && bot.Play(director, 1f / fps)) log.Append($" {director.Time:F2}s 跳びつく");
                while (jumps.Count > 0 && i / fps >= jumps[0])
                {
                    log.Append($" {director.Time:F2}s 跳ぶ入力→{(director.Jump() ? "跳んだ" : "受け付けない")}@x{director.Body.X:F1}");
                    jumps.RemoveAt(0);
                }
                if (director.Visitor != null && director.Visitor.Cat.Now != rival)
                {
                    rival = director.Visitor.Cat.Now;
                    log.Append($" {director.Time:F2}s 別のネコ:{rival}@{director.Visitor.Cat.X:F1}、主役@x{director.Body.X:F1}");
                }
                if (director.Stuck != stuck)
                {
                    stuck = director.Stuck;
                    log.Append($" {director.Time:F2}s 行けない印{(stuck != 0 ? "出る" : "消える")}@x{director.Body.X:F1}");
                }
                if (hissAt >= 0f && i / fps >= hissAt)
                {
                    director.Call();
                    hissAt = -1f;
                }
                filmed = i / fps;
                director.Advance(1f / fps);
                plan.Advance(director.Motion, 1f / fps);
                if (director.Hunt != null)
                {
                    var cue = director.Hunt.Music(director.Body);
                    cue.Round = (int)Num(Arg("-musicset") ?? "0");
                    music.Advance(cue, 1f / fps);
                    foreach (var t in music.Tracks)
                        if (t.Volume > 0f) played.Append(FormattableString.Invariant($" {i}/{t.Name}/{t.Starts}/{t.Volume:F3}"));
                }
                var view = director.View(1920, 1080, i == 0 ? 0f : 1f / fps);
                view.ShutterTravel = baseView.ShutterTravel;
                view.Now = i / fps;
                if (grainTex != null)
                {
                    view.Detail = grainTex;
                    view.DetailDepth = lane.At(director.Body.X);
                    view.DetailBand = 0.3f;
                    view.DetailStrength = grainStrength;
                    view.DetailSize = grainSize;
                }
                view.VoidDepth = baseView.VoidDepth;
                view.GroundHeight = baseView.GroundHeight;
                sprites.Clear();
                director.Sprites(sprites, view.Position.y);
                if (trace != null)
                {
                    // 場面の座標（m）と、体の位置が画面のどこに写るか（画素）
                    var d = director.Last;
                    float depth = lane.At(director.Body.X) + CatDirector.FootBack - view.Position.z;
                    float sx = view.Cx + view.Fx * (director.Body.X - view.Position.x) / depth, sy = view.CyUp + view.Fy * (director.Body.Y - view.Position.y) / depth;
                    trace.Append(FormattableString.Invariant($"{director.Time:F4},{d.Clip},{d.Frame},{d.Texture.name},{d.At.x:F5},{d.At.y:F5},{d.Size.x:F5},{d.Size.y:F5},{d.Alpha:F3},"));
                    trace.Append(FormattableString.Invariant($"{(d.Under != null ? d.Under.name : "")},{d.UnderAt.x:F5},{d.UnderAt.y:F5},{d.UnderSize.x:F5},{d.UnderSize.y:F5},{d.UnderAlpha:F3},"));
                    trace.Append(FormattableString.Invariant($"{director.Body.X:F5},{director.Body.Y:F5},{sx:F2},{sy:F2},{(director.Pose.Busy ? director.Pose.Progress : -1f):F3}"));
                    foreach (var p in director.Pose.Shape) trace.Append(director.Pose.Known ? FormattableString.Invariant($",{p.x:F5},{p.y:F5}") : ",,");
                    trace.Append('\n');
                    continue;
                }
                if (wires != null)
                {
                    wires.Sprites(sprites);
                    sprites.Sort((p, q) => q.Position.z.CompareTo(p.Position.z));
                }
                if (Arg("-roofmarks") != null)
                {
                    // 拾った屋根の縁に、赤い印（10cm 角）を描く。位置が景色の屋根に合っているかを目で確かめる
                    var marks = JsonUtility.FromJson<RoofData>(File.ReadAllText($"Assets/DevData/{name}.roofs.json"));
                    foreach (var e in marks.edges)
                        sprites.Add(new SplatSprite { Texture = Texture2D.whiteTexture, Tint = new Color(1f, 0f, 0f, 1f),
                            Position = new Vector3(e.x, e.y, e.z), Size = new Vector2(0.1f, 0.1f) });
                    sprites.Sort((p, q) => q.Position.z.CompareTo(p.Position.z));
                }
                // -seams 0.4 は、動きが切り替わってからその秒数だけを書き出す（つなぎ目を1コマずつ見る）
                if (director.Motion.Clip != seamClip)
                {
                    seamClip = director.Motion.Clip;
                    seamAt = i / fps;
                }
                if (Arg("-seams") != null && i / fps - seamAt > Num(Arg("-seams"))) continue;
                if (i / fps >= saveFrom) Save(cloud, material, spriteMaterial, view, sprites, 1920, 1080, $"shots/{name}_film/{i:0000}.png", false);
            }
            if (trace != null) File.WriteAllText(Arg("-trace"), trace.ToString());
            Debug.Log($"[Shot] 動きの移り変わり:{log}");
            Debug.Log($"[Shot] 音:{heard}");
            Debug.Log($"[Shot] 曲:{fps.ToString(CultureInfo.InvariantCulture)}{played}");
            Debug.Log($"[Shot] shots/{name}_film/ {frames} コマ");
        }

        static void StageShot(string name, string[] size)
        {
            UnityEditor.SceneManagement.EditorSceneManager.OpenScene($"Assets/DevData/{name}.unity");
            var cam = UnityEngine.Object.FindFirstObjectByType<Camera>();
            int w = size != null ? int.Parse(size[0]) : 1920, h = size != null ? int.Parse(size[1]) : 1080;
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            cam.targetTexture = rt;
            // -wall 1 は、つながっている次の塀に切り替えて撮る
            if (Arg("-wall") != null && cam.TryGetComponent(out CatStage stage))
            {
                stage.Select((int)Num(Arg("-wall")));
                stage.Restart();
                Debug.Log($"[Shot] 塀 {stage.Now.name}（全 {stage.walls.Length}）");
            }
            HuntMapView map = null;
            if (Arg("-skillmap") != null)
            {
                string[] part = Arg("-skillmap").Split(',');
                var net = new HuntNet();
                net.Load(long.Parse(part[0]), part);
                map = new HuntMapView(cam, rt.width, rt.height);
                map.Show(net);
                map.Advance(net, 0f);
                Canvas.ForceUpdateCanvases();
            }
            cam.Render();
            map?.Dispose();
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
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
