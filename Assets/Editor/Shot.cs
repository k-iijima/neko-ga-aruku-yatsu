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
    ///   -ninja "x,y,z,身長"     仮の忍者を立てる。x は画面の真ん中からのずれ、y と z は Unity の座標（m）
    ///   -film "秒,fps"          -game の位置から -kmh の速さで進みながら連続で撮る（shots/名前_film/）
    ///   -break "x,y,z,幅,高さ,奥行き,秒"   -film の途中の時刻に、箱の中を壊す（Unity の座標、m）。; で区切って複数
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
                var view = SplatView.Level(pos, RoadSpec.HorizontalFovDeg, 1920, 1080);
                float kmh = Num(Arg("-kmh") ?? "0");
                float shutter = Num(Arg("-shutter") ?? "250");
                view.ShutterTravel = kmh / 3.6f / shutter;
                string ninja = Arg("-ninja");
                var tex = PlaceholderNinja.Create();
                List<SplatSprite> Sprites(float camX)
                {
                    if (ninja == null) return null;
                    string[] q = ninja.Split(',');
                    float tall = Num(q[3]);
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
                        Save(cloud, material, spriteMaterial, view, Sprites(view.Position.x), 1920, 1080, $"shots/{name}_film/{i:0000}.png", false);
                    }
                    Debug.Log($"[Shot] shots/{name}_film/ {frames} コマ");
                    return;
                }
                string tag = Arg("-tag") ?? $"{p[0]}_{p[1]}_{p[2]}";
                Save(cloud, material, spriteMaterial, view, Sprites(pos.x), 1920, 1080, $"shots/{name}_game_{tag}.png");
            }
        }

        static void Save(SplatCloud cloud, Material material, Material spriteMaterial, in SplatView view,
            List<SplatSprite> sprites, int w, int h, string path, bool log = true)
        {
            var rt = SplatDraw.CreateTarget(w, h);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            SplatDraw.Render(cloud, material, spriteMaterial, rt, view, sprites);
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

        static float Num(string s) => float.Parse(s, CultureInfo.InvariantCulture);

        static string Arg(string key)
        {
            string[] args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, key);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }
    }
}
