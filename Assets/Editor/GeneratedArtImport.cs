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
        void OnPreprocessTexture()
        {
            bool cat = assetPath.StartsWith("Assets/DevData/Resources/Cat/");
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
