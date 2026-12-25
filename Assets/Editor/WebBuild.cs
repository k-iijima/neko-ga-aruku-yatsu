using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Window.App;

namespace Window.EditorTools
{
    /// <summary>
    /// ブラウザ版を作る。軽くした写しのプロジェクト（tools/web_project.py）を、-buildTarget WebGL で開いて呼ぶ。
    ///   -splat 名前    Assets/DevData/名前.unity を入れる
    ///   -out 場所      出力先のフォルダ
    ///   -tex DXT|ASTC  絵の圧縮。PC のブラウザは DXT、スマホのブラウザは ASTC しか読めないので、2回作る
    /// </summary>
    public static class WebBuild
    {
        static string Arg(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            return args[Array.IndexOf(args, name) + 1];
        }

        public static void Run()
        {
            string scenePath = $"Assets/DevData/{Arg("-splat")}.unity";
            var scene = EditorSceneManager.OpenScene(scenePath);
            // WebGL2 の頂点シェーダーはバッファを読めない
            foreach (var root in scene.GetRootGameObjects())
                foreach (var stage in root.GetComponentsInChildren<CatStage>())
                {
                    stage.splatShader = Shader.Find("Window/SplatWeb");
                    EditorUtility.SetDirty(stage);
                }
            EditorSceneManager.SaveScene(scene);

            var tex = (WebGLTextureSubtarget)Enum.Parse(typeof(WebGLTextureSubtarget), Arg("-tex"));
            EditorUserBuildSettings.webGLBuildSubtarget = tex;
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.WebGL, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.WebGL, new[] { GraphicsDeviceType.OpenGLES3 });
            PlayerSettings.SetIl2CppCodeGeneration(NamedBuildTarget.WebGL, Il2CppCodeGeneration.OptimizeSpeed);
            PlayerSettings.WebGL.template = "PROJECT:Window";
            // GitHub Pages は圧縮の印（Content-Encoding）を付けられないので、展開する側をページに入れておく
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Gzip;
            PlayerSettings.WebGL.decompressionFallback = true;
            PlayerSettings.WebGL.dataCaching = true;
            PlayerSettings.WebGL.exceptionSupport = WebGLExceptionSupport.ExplicitlyThrownExceptionsOnly;
            PlayerSettings.WebGL.initialMemorySize = 256;
            PlayerSettings.WebGL.maximumMemorySize = 2048;
            PlayerSettings.runInBackground = false;

            string output = Arg("-out");
            Directory.CreateDirectory(output);
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { scenePath }, locationPathName = output, target = BuildTarget.WebGL,
                subtarget = (int)tex,          // 渡さないと 0（DXT）で作られる
                options = BuildOptions.None,
            });
            Debug.Log($"[Build] {report.summary.result} {report.summary.totalSize / 1e6:F0} MB {report.summary.totalTime.TotalSeconds:F0} 秒");
            if (report.summary.result != BuildResult.Succeeded) EditorApplication.Exit(1);
        }
    }
}
