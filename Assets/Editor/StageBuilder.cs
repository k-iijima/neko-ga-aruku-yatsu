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

        static float Num(string s) => float.Parse(s, CultureInfo.InvariantCulture);

        static string Arg(string key)
        {
            string[] args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, key);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }
    }
}
