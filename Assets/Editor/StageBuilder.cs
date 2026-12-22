using System;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Window.App;

namespace Window.EditorTools
{
    /// <summary>
    /// 3DGS 1つから、再生できる場面を組み立てる。場面は手で直さず、ここを直して組み立て直す。
    ///   -splat 名前          Assets/DevData/名前.bytes
    ///   -line "高さ,奥行き"   忍者が走る線（Unity の座標、m）
    ///   -eye "高さ,奥行き"    見る位置の、撮影の線からのずれ（m）
    ///   -startX x            最初の位置
    ///   -art ファイル         忍者の絵（Assets/Generated/icon/ の PNG）。なければ仮の絵
    ///   -cat                 ネコの場面（CatStage）を組む。当たり判定（名前.terrain.bytes）、塀の奥行き（名前.lane.json）、
    ///                        ネコの動き（Assets/DevData/Resources/Cat、tools/pack_cat.py が作る）が要る。
    ///                        -startX、-kmh、-fov、-follow、-offset、-grain（塀の肌の強さ）で場面の設定を変えられる。
    ///                        名前.detail.png、名前.wires.json、名前.roofs.json があれば、塀の肌、電線、別のネコも入れる
    /// 出力は Assets/DevData/名前.unity。
    /// </summary>
    public static class StageBuilder
    {
        public static void Run()
        {
            string name = Arg("-splat");
            string[] line = (Arg("-line") ?? "1.5,17").Split(',');
            string[] eye = (Arg("-eye") ?? "0,0").Split(',');
            AssetDatabase.Refresh();

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var go = new GameObject("Window");
            var cam = go.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-cat") >= 0)
            {
                var cat = go.AddComponent<CatStage>();
                cat.enabled = false;
                cat.splatData = AssetDatabase.LoadAssetAtPath<TextAsset>($"Assets/DevData/{name}.bytes");
                cat.terrainData = AssetDatabase.LoadAssetAtPath<TextAsset>($"Assets/DevData/{name}.terrain.bytes");
                cat.laneData = AssetDatabase.LoadAssetAtPath<TextAsset>($"Assets/DevData/{name}.lane.json");
                if (cat.splatData == null || cat.terrainData == null || cat.laneData == null)
                    throw new FileNotFoundException($"Assets/DevData/{name} の景色、当たり判定、塀の奥行きのどれかがない");
                cat.splatShader = Shader.Find("Window/Splat");
                cat.spriteShader = Shader.Find("Window/SplatSprite");
                cat.presentShader = Shader.Find("Window/Present");
                cat.blitShader = Shader.Find("Window/SplatBlit");
                cat.sounds = Array.ConvertAll(AssetDatabase.FindAssets("t:AudioClip", new[] { "Assets/Art/Audio" }),
                    id => AssetDatabase.LoadAssetAtPath<AudioClip>(AssetDatabase.GUIDToAssetPath(id)));
                // 屋根の縁（tools/splat_roofs.py）があれば、別のネコを出す。絵は tools/pack_visitor.py が Resources/Visitor に置く
                cat.roofData = AssetDatabase.LoadAssetAtPath<TextAsset>($"Assets/DevData/{name}.roofs.json");
                // 塀の肌の模様（tools/wall_detail.py）と、描き足す電線（tools/splat_wires.py）。なければ使わない
                cat.wallDetail = AssetDatabase.LoadAssetAtPath<Texture2D>($"Assets/DevData/{name}.detail.png");
                var detailSize = AssetDatabase.LoadAssetAtPath<TextAsset>($"Assets/DevData/{name}.detail.json");
                if (detailSize != null)
                {
                    var size = JsonUtility.FromJson<DetailSize>(detailSize.text);
                    cat.wallDetailSize = new Vector2(size.width_m, size.height_m);
                }
                cat.wallDetailStrength = Num(Arg("-grain") ?? "0.5");
                cat.wireData = AssetDatabase.LoadAssetAtPath<TextAsset>($"Assets/DevData/{name}.wires.json");
                cat.sceneScale = Num(Arg("-scale") ?? "0.5");
                cat.startX = Num(Arg("-startX") ?? "0");
                cat.kmh = Num(Arg("-kmh") ?? "1.8");
                cat.fovDeg = Num(Arg("-fov") ?? "40");
                cat.follow = Num(Arg("-follow") ?? "0.36");
                cat.catOffset = Num(Arg("-offset") ?? "-0.35");
                cat.enabled = true;
                go.AddComponent<FrameProbe>();
                string catPath = $"Assets/DevData/{name}.unity";
                EditorSceneManager.SaveScene(scene, catPath);
                Debug.Log("[Stage] " + catPath);
                return;
            }
            var stage = go.AddComponent<RoadStage>();
            stage.enabled = false;
            stage.splatData = AssetDatabase.LoadAssetAtPath<TextAsset>($"Assets/DevData/{name}.bytes");
            if (stage.splatData == null) throw new FileNotFoundException($"Assets/DevData/{name}.bytes");
            stage.splatShader = Shader.Find("Window/Splat");
            stage.spriteShader = Shader.Find("Window/SplatSprite");
            stage.presentShader = Shader.Find("Window/Present");
            stage.lineHeight = Num(line[0]);
            stage.lineDepth = Num(line[1]);
            stage.eyeHeightOffset = Num(eye[0]);
            stage.eyeDepthOffset = Num(eye[1]);
            stage.startX = Num(Arg("-startX") ?? "0");
            if (Arg("-art") != null) stage.ninjaArt = AssetDatabase.LoadAssetAtPath<Texture2D>(Arg("-art"));
            stage.enabled = true;
            go.AddComponent<FrameProbe>();

            string path = $"Assets/DevData/{name}.unity";
            EditorSceneManager.SaveScene(scene, path);
            Debug.Log("[Stage] " + path);
        }

        [Serializable]
        sealed class DetailSize { public float width_m, height_m; }

        static float Num(string s) => float.Parse(s, CultureInfo.InvariantCulture);

        static string Arg(string key)
        {
            string[] args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, key);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }
    }
}
