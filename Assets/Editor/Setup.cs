using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Window.EditorTools
{
    /// <summary>プロジェクトの設定をコードで決める。何度流しても同じ結果になる。</summary>
    public static class Setup
    {
        const string SettingsDir = "Assets/Settings";
        const string RendererPath = SettingsDir + "/Renderer.asset";
        const string PipelinePath = SettingsDir + "/Pipeline.asset";
        const string PostDataPath = "Packages/com.unity.render-pipelines.universal/Runtime/Data/PostProcessData.asset";

        public static void Run()
        {
            PlayerSettings.productName = "window";
            PlayerSettings.colorSpace = ColorSpace.Linear;

            if (!AssetDatabase.IsValidFolder(SettingsDir)) AssetDatabase.CreateFolder("Assets", "Settings");

            var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
            if (renderer == null)
            {
                renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
                renderer.postProcessData = AssetDatabase.LoadAssetAtPath<PostProcessData>(PostDataPath);
                AssetDatabase.CreateAsset(renderer, RendererPath);
            }

            var pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(PipelinePath);
            if (pipeline == null)
            {
                pipeline = UniversalRenderPipelineAsset.Create(renderer);
                AssetDatabase.CreateAsset(pipeline, PipelinePath);
            }
            pipeline.supportsCameraDepthTexture = true;
            pipeline.supportsHDR = true;
            pipeline.msaaSampleCount = 4;
            pipeline.shadowDistance = 80f;
            EditorUtility.SetDirty(pipeline);

            GraphicsSettings.defaultRenderPipeline = pipeline;
            int level = QualitySettings.GetQualityLevel();
            for (int i = 0; i < QualitySettings.names.Length; i++)
            {
                QualitySettings.SetQualityLevel(i, false);
                QualitySettings.renderPipeline = pipeline;
            }
            QualitySettings.SetQualityLevel(level, false);

            AssetDatabase.SaveAssets();
            Debug.Log("[Setup] done. pipeline=" + GraphicsSettings.defaultRenderPipeline.name
                + " colorSpace=" + PlayerSettings.colorSpace);
        }
    }
}
