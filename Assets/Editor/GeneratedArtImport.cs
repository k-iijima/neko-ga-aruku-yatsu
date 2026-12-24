using UnityEditor;
using UnityEngine;

namespace Window.EditorTools
{
    /// <summary>
    /// 生成したドット絵（Assets/Generated/icon）の取り込み方をそろえる。
    /// 景色と同じ描画先に sRGB の値のまま描くので、色の変換をせず、ぼかさず、圧縮しない。
    /// </summary>
    public sealed class GeneratedArtImport : AssetPostprocessor
    {
        /// <summary>音は、場面を読むときに全部読んでおく（初めて鳴らすときに遅れない）。長い音だけ、圧縮したまま持つ。</summary>
        void OnPreprocessAudio()
        {
            if (!assetPath.StartsWith("Assets/Art/Audio/")) return;
            var audio = (AudioImporter)assetImporter;
            var settings = audio.defaultSampleSettings;
            settings.preloadAudioData = true;
            settings.loadType = assetPath.Contains("/amb_town") || assetPath.Contains("/amb_car") || assetPath.Contains("/music_sneak") || assetPath.Contains("/music_face") ? AudioClipLoadType.CompressedInMemory : AudioClipLoadType.DecompressOnLoad;
            audio.defaultSampleSettings = settings;
        }

        void OnPreprocessTexture()
        {
            if (assetPath.StartsWith("Assets/DevData/") && assetPath.EndsWith(".detail.png"))
            {
                // 塀の肌の模様。くり返して貼り、遠くでちらつかないように縮小版を持つ。色は変換しない
                var detail = (TextureImporter)assetImporter;
                detail.textureType = TextureImporterType.Default;
                detail.sRGBTexture = false;
                detail.mipmapEnabled = true;
                detail.filterMode = FilterMode.Trilinear;
                detail.wrapMode = TextureWrapMode.Repeat;
                detail.npotScale = TextureImporterNPOTScale.None;
                detail.textureCompression = TextureImporterCompression.Uncompressed;
                return;
            }
            bool cat = assetPath.StartsWith("Assets/DevData/Resources/Cat/") || assetPath.StartsWith("Assets/DevData/Resources/Visitor/")
                || assetPath.StartsWith("Assets/DevData/Resources/Mouse/");
            if (!cat && !assetPath.StartsWith("Assets/Generated/icon/")) return;
            var importer = (TextureImporter)assetImporter;
            if (cat)
            {
                // 実写のネコの連番。枚数が多いので、実機では圧縮する。ぼかしてよい（ドット絵ではない）
                importer.textureType = TextureImporterType.Default;
                importer.sRGBTexture = false;
                importer.alphaIsTransparency = true;
                importer.mipmapEnabled = false;
                importer.filterMode = FilterMode.Bilinear;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.npotScale = TextureImporterNPOTScale.None;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.SetPlatformTextureSettings(new TextureImporterPlatformSettings
                {
                    name = "Android", overridden = true, format = TextureImporterFormat.ASTC_4x4, maxTextureSize = 2048,
                });
                // ブラウザ版は、PC 向け（DXT）とスマホ向け（ASTC）を作り分ける（WebBuild）
                importer.SetPlatformTextureSettings(new TextureImporterPlatformSettings
                {
                    name = "WebGL", overridden = true, format = TextureImporterFormat.Automatic,
                    textureCompression = TextureImporterCompression.Compressed, maxTextureSize = 2048,
                });
                return;
            }
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = false;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.filterMode = FilterMode.Point;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
        }
    }
}
