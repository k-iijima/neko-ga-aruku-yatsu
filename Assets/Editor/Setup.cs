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
            PlayerSettings.productName = "猫が歩くやつ";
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
            // 景色もネコも SplatDraw が自前の描画先に描き、カメラはそれを板1枚で出すだけ。立体を描かないので、
            // 深度の写し、HDR、アンチエイリアス、影はどれも画面全体の無駄になる
            pipeline.supportsCameraDepthTexture = false;
            pipeline.supportsHDR = false;
            pipeline.msaaSampleCount = 1;
            pipeline.shadowDistance = 0f;
            renderer.intermediateTextureMode = IntermediateTextureMode.Auto;
            EditorUtility.SetDirty(renderer);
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
