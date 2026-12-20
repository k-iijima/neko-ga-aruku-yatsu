using System;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;

namespace Window.EditorTools
{
    /// <summary>
    /// 開発用の Android 版を作る。Unity を -buildTarget Android で起動して呼ぶ。
    ///   -splat 名前    Assets/DevData/名前.unity を入れる
    /// 出力は Builds/window-dev.apk。署名は Unity の開発用の鍵で、配布には使えない。
    /// </summary>
    public static class AndroidBuild
    {
        public static void Run()
        {
            string[] args = Environment.GetCommandLineArgs();
            string name = args[Array.IndexOf(args, "-splat") + 1];

            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, "dev.window.prototype");
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            // 頂点シェーダーで StructuredBuffer を読むので、Vulkan に限る
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.Vulkan });
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.LandscapeLeft;
            PlayerSettings.enableFrameTimingStats = true;

            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { $"Assets/DevData/{name}.unity" },
                locationPathName = "Builds/window-dev.apk",
                target = BuildTarget.Android,
                options = BuildOptions.Development,
            });
            Debug.Log($"[Build] {report.summary.result} {report.summary.totalSize / 1e6:F0} MB {report.summary.totalTime.TotalSeconds:F0} 秒");
            if (report.summary.result != BuildResult.Succeeded) EditorApplication.Exit(1);
        }
    }
}
