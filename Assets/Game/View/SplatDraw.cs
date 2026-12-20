using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Window.View
{
    /// <summary>見る位置と向き、レンズ。向きの行は 右、上、前。</summary>
    public struct SplatView
    {
        public Vector3 Position;
        public Matrix4x4 WorldToView;
        public float Fx, Fy, Cx, CyUp;
        /// <summary>露光のあいだに横へ進む距離（m）。0 ならぶれない。</summary>
        public float ShutterTravel;

        /// <summary>真横（+Z）を水平に見る、ゲームの視点。</summary>
        public static SplatView Level(Vector3 position, float horizontalFovDeg, int width, int height)
        {
            float f = width * 0.5f / Mathf.Tan(horizontalFovDeg * 0.5f * Mathf.Deg2Rad);
            return new SplatView
            {
                Position = position, WorldToView = Matrix4x4.identity,
                Fx = f, Fy = f, Cx = width * 0.5f, CyUp = height * 0.5f,
            };
        }
    }

    /// <summary>景色の中に立てる板の絵。Position は足元の真ん中。</summary>
    public struct SplatSprite
    {
        public Texture Texture;
        public Vector3 Position;
        public Vector2 Size;
        public Color Tint;
    }

    /// <summary>
    /// 3DGS と板の絵を、奥から手前へ1枚の描画先に重ねる。色は sRGB の値のまま入る（描画先は sRGB 変換なしで作る）。
    /// ガウシアンは奥行きの順に並んでいるので、板の奥行きの所で列を切って間に板を描けば、
    /// 手前の柱や葉には隠れ、奥の景色は隠す。深度バッファも並べ替えも要らない。
    /// </summary>
    public static class SplatDraw
    {
        static readonly int Splats = Shader.PropertyToID("_Splats");
        static readonly int CamPos = Shader.PropertyToID("_CamPos");
        static readonly int WorldToView = Shader.PropertyToID("_WorldToView");
        static readonly int Intr = Shader.PropertyToID("_Intr");
        static readonly int Target = Shader.PropertyToID("_Target");
        static readonly int First = Shader.PropertyToID("_First");
        static readonly int Blur = Shader.PropertyToID("_Blur");
        static readonly int SpriteTex = Shader.PropertyToID("_SpriteTex");
        static readonly int SpritePos = Shader.PropertyToID("_SpritePos");
        static readonly int SpriteSize = Shader.PropertyToID("_SpriteSize");
        static readonly int Tint = Shader.PropertyToID("_Tint");

        public static RenderTexture CreateTarget(int width, int height)
        {
            return new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
            {
                filterMode = FilterMode.Bilinear,
            };
        }

        /// <param name="sprites">奥から手前の順（Position.z の大きい順）。</param>
        public static void Render(SplatCloud cloud, Material splatMaterial, Material spriteMaterial,
            RenderTexture target, in SplatView view, IReadOnlyList<SplatSprite> sprites = null)
        {
            using var cmd = new CommandBuffer { name = "Splats" };
            cmd.SetRenderTarget(target);
            cmd.ClearRenderTarget(false, true, Color.clear);

            var targetSize = new Vector4(target.width, target.height, SystemInfo.graphicsUVStartsAtTop ? -1f : 1f, 0f);
            var intr = new Vector4(view.Fx, view.Fy, view.Cx, view.CyUp);
            int first = 0;
            int spriteCount = sprites?.Count ?? 0;
            for (int i = 0; i <= spriteCount; i++)
            {
                int end = i < spriteCount ? cloud.CountBehind(sprites[i].Position.z) : cloud.Count;
                if (end > first)
                {
                    var block = new MaterialPropertyBlock();
                    block.SetBuffer(Splats, cloud.Buffer);
                    block.SetVector(CamPos, view.Position);
                    block.SetMatrix(WorldToView, view.WorldToView);
                    block.SetVector(Intr, intr);
                    block.SetVector(Target, targetSize);
                    block.SetInteger(First, first);
                    block.SetFloat(Blur, view.ShutterTravel * view.Fx);
                    cmd.DrawProcedural(Matrix4x4.identity, splatMaterial, 0, MeshTopology.Triangles, (end - first) * 6, 1, block);
                    first = end;
                }
                if (i < spriteCount)
                {
                    var s = sprites[i];
                    var block = new MaterialPropertyBlock();
                    block.SetTexture(SpriteTex, s.Texture);
                    block.SetVector(CamPos, view.Position);
                    block.SetMatrix(WorldToView, view.WorldToView);
                    block.SetVector(Intr, intr);
                    block.SetVector(Target, targetSize);
                    block.SetVector(SpritePos, s.Position);
                    block.SetVector(SpriteSize, s.Size);
                    block.SetColor(Tint, s.Tint);
                    cmd.DrawProcedural(Matrix4x4.identity, spriteMaterial, 0, MeshTopology.Triangles, 6, 1, block);
                }
            }
            Graphics.ExecuteCommandBuffer(cmd);
        }
    }
}
