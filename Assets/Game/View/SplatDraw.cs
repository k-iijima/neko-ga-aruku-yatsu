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
        /// <summary>画面の横に入らないガウシアンを省く。真横を水平に見るときだけ正しい。</summary>
        public bool CullSides;
        /// <summary>今の時刻（秒）。壊れた物の破片の動きを決める。</summary>
        public float Now;
        /// <summary>破片が持っていかれる速さ（m/s）。</summary>
        public Vector3 BreakPush;

        /// <summary>真横（+Z）を水平に見る、ゲームの視点。</summary>
        public static SplatView Level(Vector3 position, float horizontalFovDeg, int width, int height)
        {
            float f = width * 0.5f / Mathf.Tan(horizontalFovDeg * 0.5f * Mathf.Deg2Rad);
            return new SplatView
            {
                Position = position, WorldToView = Matrix4x4.identity,
                Fx = f, Fy = f, Cx = width * 0.5f, CyUp = height * 0.5f, CullSides = true,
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
    /// ガウシアンは奥行きの層の順に並んでいるので、板の奥行きの所で層の列を切って間に板を描けば、
    /// 手前の柱や葉には隠れ、奥の景色は隠す。深度バッファも並べ替えも要らない。
    /// 板の奥行きが層の境目にあれば正確で、層の中にあるときは層の厚さ（奥行きの約1%）だけずれうる。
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
        static readonly int State = Shader.PropertyToID("_State");
        static readonly int Now = Shader.PropertyToID("_Now");
        static readonly int BreakPush = Shader.PropertyToID("_BreakPush");
        static readonly int BreakSpread = Shader.PropertyToID("_BreakSpread");
        static readonly int BreakLife = Shader.PropertyToID("_BreakLife");
        static readonly int BreakPixel = Shader.PropertyToID("_BreakPixel");

        /// <summary>破片が消えるまでの秒数。この間は、壊れた物が画面の外へ飛んでも描く範囲に入れておく。</summary>
        public const float BreakLifeSeconds = 0.9f;

        public static RenderTexture CreateTarget(int width, int height)
        {
            return new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
            {
                filterMode = FilterMode.Bilinear,
            };
        }

        // 画面の端から、ガウシアンの広がりのぶんだけ余分に取る（m と、奥行きに対する割合）
        const float SideMargin = 1.5f;
        const float SideMarginPerDepth = 0.08f;

        static readonly MaterialPropertyBlock SplatBlock = new MaterialPropertyBlock();
        static readonly MaterialPropertyBlock SpriteBlock = new MaterialPropertyBlock();

        /// <summary>直前の Render で描いたガウシアンの数。</summary>
        public static int LastDrawn { get; private set; }

        /// <param name="sprites">奥から手前の順（Position.z の大きい順）。</param>
        public static void Render(SplatCloud cloud, Material splatMaterial, Material spriteMaterial,
            RenderTexture target, in SplatView view, IReadOnlyList<SplatSprite> sprites = null)
        {
            using var cmd = new CommandBuffer { name = "Splats" };
            cmd.SetRenderTarget(target);
            cmd.ClearRenderTarget(false, true, Color.clear);

            var targetSize = new Vector4(target.width, target.height, SystemInfo.graphicsUVStartsAtTop ? -1f : 1f, 0f);
            var intr = new Vector4(view.Fx, view.Fy, view.Cx, view.CyUp);
            SplatBlock.SetBuffer(Splats, cloud.Buffer);
            SplatBlock.SetVector(CamPos, view.Position);
            SplatBlock.SetMatrix(WorldToView, view.WorldToView);
            SplatBlock.SetVector(Intr, intr);
            SplatBlock.SetVector(Target, targetSize);
            SplatBlock.SetFloat(Blur, view.ShutterTravel * view.Fx);
            SplatBlock.SetBuffer(State, cloud.State);
            SplatBlock.SetFloat(Now, view.Now);
            SplatBlock.SetVector(BreakPush, view.BreakPush);
            SplatBlock.SetFloat(BreakSpread, 2.2f);
            SplatBlock.SetFloat(BreakLife, BreakLifeSeconds);
            SplatBlock.SetFloat(BreakPixel, Mathf.Max(2f, Mathf.Round(target.width / 320f)));

            float leftPerDepth = view.Cx / view.Fx;
            float rightPerDepth = (target.width - view.Cx) / view.Fx;
            int spriteCount = sprites?.Count ?? 0;
            int nextSprite = 0;
            int drawn = 0;
            foreach (var slab in cloud.Slabs)
            {
                // この層の真ん中より奥にある板は、この層より先に描く
                float mid = 0.5f * (Mathf.Max(slab.ZNear, view.Position.z) + slab.ZFar);
                while (nextSprite < spriteCount && sprites[nextSprite].Position.z >= mid)
                    DrawSprite(cmd, spriteMaterial, sprites[nextSprite++], view, intr, targetSize);

                float depth = slab.ZFar - view.Position.z;
                int first = slab.Start, count = slab.Count;
                if (view.CullSides && slab.ZFar < 1e8f)
                {
                    if (depth < 0.2f) continue;
                    float margin = SideMargin + SideMarginPerDepth * depth;
                    cloud.Range(slab, view.Position.x - leftPerDepth * depth - margin,
                        view.Position.x + rightPerDepth * depth + margin, out first, out count);
                }
                if (count <= 0) continue;
                SplatBlock.SetInteger(First, first);
                cmd.DrawProcedural(Matrix4x4.identity, splatMaterial, 0, MeshTopology.Triangles, count * 6, 1, SplatBlock);
                drawn += count;
            }
            while (nextSprite < spriteCount)
                DrawSprite(cmd, spriteMaterial, sprites[nextSprite++], view, intr, targetSize);
            LastDrawn = drawn;
            Graphics.ExecuteCommandBuffer(cmd);
        }

        static void DrawSprite(CommandBuffer cmd, Material material, in SplatSprite s, in SplatView view, Vector4 intr, Vector4 targetSize)
        {
            SpriteBlock.SetTexture(SpriteTex, s.Texture);
            SpriteBlock.SetVector(CamPos, view.Position);
            SpriteBlock.SetMatrix(WorldToView, view.WorldToView);
            SpriteBlock.SetVector(Intr, intr);
            SpriteBlock.SetVector(Target, targetSize);
            SpriteBlock.SetVector(SpritePos, s.Position);
            SpriteBlock.SetVector(SpriteSize, s.Size);
            SpriteBlock.SetColor(Tint, s.Tint);
            cmd.DrawProcedural(Matrix4x4.identity, material, 0, MeshTopology.Triangles, 6, 1, SpriteBlock);
        }
    }
}
