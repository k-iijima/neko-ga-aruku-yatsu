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
            if (!assetPath.StartsWith("Assets/Generated/icon/")) return;
            var importer = (TextureImporter)assetImporter;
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
