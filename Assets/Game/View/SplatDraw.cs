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
        /// <summary>粒のない所に見せる「裏側」の面の奥行きと、地面の高さ。</summary>
        public float VoidDepth, GroundHeight;
        /// <summary>掘った跡で切り取る、奥行きの帯。</summary>
        public float DigNear, DigFar;
        /// <summary>
        /// 「動かす物」（SplatCloud.Group）の今の動き。Pivot を中心に GroupRotation で回し、GroupMove だけずらす。
        /// 粒の並び順は変えないので、奥行きを大きく変える動きや、縦軸まわりの回転では前後が乱れる。
        /// </summary>
        public Vector3 GroupPivot, GroupMove;
        public Quaternion GroupRotation;
        /// <summary>
        /// 妄想の侵食。ErodeCenter から ErodeRadius（m）以内の景色を、中心ほど粗いドット絵に変える。半径 0 なら無効。
        /// ErodeDepthScale は奥行き方向の距離の倍率で、小さいほど奥と手前へ遠くまで届く。
        /// </summary>
        public Vector3 ErodeCenter;
        public float ErodeRadius, ErodeDepthScale;
        /// <summary>
        /// 塀の肌の模様（tools/wall_detail.py）。DetailDepth の奥行きの面に固定して、その近く（±DetailBand）にある
        /// 色味のない粒の明るさに掛ける。DetailStrength が 0 か、絵が null なら重ねない。
        /// </summary>
        public Texture Detail;
        public float DetailDepth, DetailBand, DetailStrength;
        /// <summary>模様の1回の繰り返しの実寸（m）。</summary>
        public Vector2 DetailSize;
        /// <summary>いちばん粗い升目の大きさ（m）。忍者のドット1つと同じにすると、景色と忍者の粗さがそろう。</summary>
        public float ErodeCell;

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

    /// <summary>
    /// 景色の中に置く板の絵。Position は足元の真ん中で、ふつうは Size の大きさで立てる。
    /// Flat が true なら、Origin を左下の角、U と V を辺とする平行四辺形として置く（地面に落ちた影など）。
    /// どちらも、Position.z の奥行きで景色の層の間に差し込む。
    /// </summary>
    public struct SplatSprite
    {
        public Texture Texture;
        public Vector3 Position;
        public Vector2 Size;
        public Color Tint;
        public bool Flat;
        public Vector3 Origin, U, V;
        /// <summary>変形して描くときの網の目と、体の部分の分け方（PoseBlend が作る）。null なら、ふつうの板。</summary>
        public Mesh Skin;
        public Vector4[] SkinBones, SkinRadii;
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
        static readonly int DetailTex = Shader.PropertyToID("_DetailTex");
        static readonly int DetailParams = Shader.PropertyToID("_Detail");
        static readonly int DetailTile = Shader.PropertyToID("_DetailTile");
        static readonly int SpriteOrigin = Shader.PropertyToID("_SpriteOrigin");
        static readonly int SpriteU = Shader.PropertyToID("_SpriteU");
        static readonly int SpriteV = Shader.PropertyToID("_SpriteV");
        static readonly int Tint = Shader.PropertyToID("_Tint");
        static readonly int SkinBones = Shader.PropertyToID("_SkinBones");
        static readonly int SkinRadii = Shader.PropertyToID("_SkinRadii");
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
        static readonly MaterialPropertyBlock VoidBlock = new MaterialPropertyBlock();
        static readonly int PlaneZ = Shader.PropertyToID("_PlaneZ");
        static readonly int GroundY = Shader.PropertyToID("_GroundY");
        static readonly int Cell = Shader.PropertyToID("_Cell");
        static readonly int VoidOrigin = Shader.PropertyToID("_VoidOrigin");
        static readonly int Erode = Shader.PropertyToID("_Erode");
        static readonly int ErodeParams = Shader.PropertyToID("_ErodeParams");
        static readonly int GroupRot = Shader.PropertyToID("_GroupRot");
        static readonly int GroupPivot = Shader.PropertyToID("_GroupPivot");
        static readonly int GroupMove = Shader.PropertyToID("_GroupMove");
        static readonly int DigTex = Shader.PropertyToID("_DigTex");
        static readonly int DigOrigin = Shader.PropertyToID("_DigOrigin");
        static readonly int DigZ = Shader.PropertyToID("_DigZ");

        /// <summary>直前の Render で描いたガウシアンの数。</summary>
        public static int LastDrawn { get; private set; }

        /// <param name="sprites">奥から手前の順（Position.z の大きい順）。</param>
        /// <param name="voidMaterial">粒のない所に見せる「裏側」（Window/DotVoid）。null なら黒。</param>
        public static void Render(SplatCloud cloud, Material splatMaterial, Material spriteMaterial,
            RenderTexture target, in SplatView view, IReadOnlyList<SplatSprite> sprites = null, Material voidMaterial = null,
            DigMask dig = null)
        {
            using var cmd = new CommandBuffer { name = "Splats" };
            cmd.SetRenderTarget(target);
            cmd.ClearRenderTarget(false, true, Color.clear);

            var targetSize = new Vector4(target.width, target.height, SystemInfo.graphicsUVStartsAtTop ? -1f : 1f, 0f);
            var intr = new Vector4(view.Fx, view.Fy, view.Cx, view.CyUp);
            if (voidMaterial != null)
            {
                VoidBlock.SetVector(CamPos, view.Position);
                VoidBlock.SetVector(Intr, intr);
                VoidBlock.SetVector(Target, targetSize);
                VoidBlock.SetFloat(PlaneZ, view.VoidDepth);
                VoidBlock.SetFloat(GroundY, view.GroundHeight);
                VoidBlock.SetFloat(Cell, dig != null ? dig.Cell : 0.06f);
                VoidBlock.SetVector(VoidOrigin, dig != null ? new Vector4(dig.OriginX, dig.OriginY, 0f, 0f) : Vector4.zero);
                cmd.DrawProcedural(Matrix4x4.identity, voidMaterial, 0, MeshTopology.Triangles, 3, 1, VoidBlock);
            }
            SplatBlock.SetBuffer(Splats, cloud.Buffer);
            SplatBlock.SetVector(CamPos, view.Position);
            SplatBlock.SetMatrix(WorldToView, view.WorldToView);
            SplatBlock.SetVector(Intr, intr);
            SplatBlock.SetVector(Target, targetSize);
            SplatBlock.SetFloat(Blur, view.ShutterTravel * view.Fx);
            if (dig != null)
            {
                dig.Upload();
                SplatBlock.SetTexture(DigTex, dig.Texture);
                SplatBlock.SetVector(DigOrigin, new Vector4(dig.OriginX, dig.OriginY, 1f / dig.Cell, 0f));
            }
            else
            {
                SplatBlock.SetTexture(DigTex, Texture2D.blackTexture);
            }
            SplatBlock.SetVector(DigZ, new Vector4(view.DigNear, view.DigFar, dig != null ? 1f : 0f, 0f));
            var rot = view.GroupRotation.x == 0f && view.GroupRotation.y == 0f && view.GroupRotation.z == 0f && view.GroupRotation.w == 0f
                ? Quaternion.identity : view.GroupRotation;
            SplatBlock.SetMatrix(GroupRot, Matrix4x4.Rotate(rot));
            SplatBlock.SetVector(GroupPivot, view.GroupPivot);
            SplatBlock.SetVector(GroupMove, view.GroupMove);
            SplatBlock.SetVector(Erode, new Vector4(view.ErodeCenter.x, view.ErodeCenter.y, view.ErodeCenter.z, view.ErodeRadius));
            SplatBlock.SetVector(ErodeParams, new Vector4(view.ErodeDepthScale, Mathf.Max(view.ErodeCell, 0.001f), 0f, 0f));
            bool grain = view.Detail != null && view.DetailStrength > 0f && view.DetailSize.x > 0f && view.DetailSize.y > 0f;
            SplatBlock.SetTexture(DetailTex, grain ? view.Detail : Texture2D.grayTexture);
            SplatBlock.SetVector(DetailParams, new Vector4(view.DetailDepth, view.DetailBand, grain ? view.DetailStrength : 0f, 0f));
            SplatBlock.SetVector(DetailTile, grain ? new Vector4(1f / view.DetailSize.x, 1f / view.DetailSize.y, 0f, 0f) : Vector4.one);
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

        static RenderTexture _far, _near;
        const float SplitGap = 1.0f;     // 板どうしの奥行きがこれより離れていたら、間の景色を挟む（m）
        const int MaxSplits = 4;
        static readonly int LayerTex = Shader.PropertyToID("_LayerTex");
        static readonly int FlipY = Shader.PropertyToID("_FlipY");

        /// <summary>
        /// 景色を低い解像度で描き、板の絵（ネコなど）は描画先の解像度で描く。近くから大きく写す構図では、粒の重なりを
        /// 塗る量が重さを決める（実機で、幅1920だと 31〜38ms、960だと 13ms）。景色の元の動画は 720p なので、
        /// 低い解像度で描いても細部はほとんど失わない。
        /// 板より奥の層 → 板 → 板より手前の層 の順に重ねるので、手前の物に板が隠れる関係は保たれる。
        /// 板は奥から手前の順に渡す。奥行きが SplitGap より離れた板は別のまとまりにして、その間の景色を挟む
        /// （屋根の上のネコは、手前の木に隠れる）。まとまりは MaxSplits まで。1つ増えるごとに、画面全体の重ね合わせが1回増える。
        /// </summary>
        /// <param name="sceneScale">景色を描く解像度の、描画先に対する割合（0.5 なら半分）。</param>
        public static void RenderSplit(SplatCloud cloud, Material splatMaterial, Material spriteMaterial, Material blitMaterial,
            RenderTexture target, in SplatView view, IReadOnlyList<SplatSprite> sprites, float sceneScale)
        {
            int w = Mathf.Max(16, Mathf.RoundToInt(target.width * sceneScale)), h = Mathf.Max(16, Mathf.RoundToInt(target.height * sceneScale));
            if (_far == null || _far.width != w || _far.height != h)
            {
                if (_far != null) _far.Release();
                if (_near != null) _near.Release();
                _far = CreateTarget(w, h);
                _near = CreateTarget(w, h);
            }
            float sx = (float)w / target.width, sy = (float)h / target.height;
            var low = view;
            low.Fx *= sx;
            low.Fy *= sy;
            low.Cx *= sx;
            low.CyUp *= sy;

            int spriteCount = sprites?.Count ?? 0;
            using var cmd = new CommandBuffer { name = "SplatsSplit" };
            float flip = SystemInfo.graphicsUVStartsAtTop ? -1f : 1f;
            var targetSize = new Vector4(target.width, target.height, flip, 0f);
            var intr = new Vector4(view.Fx, view.Fy, view.Cx, view.CyUp);
            // 奥行きの近い板をまとめ、景色をどこで切るかを先に決める。まとまりの数が上限に来たら、残りは全部ひとまとめにする
            Layers.Clear();
            float farthest = float.MaxValue;
            for (int next = 0; next < spriteCount;)
            {
                int last = next;
                while (last + 1 < spriteCount && (Layers.Count == MaxSplits - 1 || sprites[last].Position.z - sprites[last + 1].Position.z <= SplitGap)) last++;
                float cut = float.MaxValue;
                for (int i = next; i <= last; i++) cut = Mathf.Min(cut, sprites[i].Position.z);
                Layers.Add(new Layer { Near = cut, Far = farthest, FromSprite = next, ToSprite = last + 1 });
                farthest = cut;
                next = last + 1;
            }
            Layers.Add(new Layer { Near = float.MinValue, Far = farthest });

            bool pick = Lean && cloud.Picker.Fits(low, w);
            if (pick)
            {
                long began = System.Diagnostics.Stopwatch.GetTimestamp();
                cloud.Picker.Begin();
                for (int i = 0; i < Layers.Count; i++)
                {
                    var layer = Layers[i];
                    cloud.Picker.Pick(low, w, h, layer.Near, layer.Far, out layer.First, out layer.Count);
                    Layers[i] = layer;
                }
                cloud.Picker.Upload();
                LastPickMs = (System.Diagnostics.Stopwatch.GetTimestamp() - began) * 1000f / System.Diagnostics.Stopwatch.Frequency;
            }
            int drawn = 0;
            for (int g = 0; g < Layers.Count; g++)
            {
                var layer = Layers[g];
                var scene = g == 0 ? _far : _near;
                drawn += pick ? DrawPicked(cmd, cloud, splatMaterial, scene, low, layer.First, layer.Count)
                    : DrawSlabs(cmd, cloud, splatMaterial, scene, low, layer.Near, layer.Far);
                cmd.SetRenderTarget(target);
                if (g == 0) cmd.ClearRenderTarget(false, true, Color.clear);
                Blit(cmd, blitMaterial, scene, flip);
                for (int i = layer.FromSprite; i < layer.ToSprite; i++) DrawSprite(cmd, spriteMaterial, sprites[i], view, intr, targetSize);
            }
            Graphics.ExecuteCommandBuffer(cmd);
            LastDrawn = drawn;
            LastSplits = Layers.Count;
        }

        /// <summary>奥行き Near 以上 Far 未満の景色と、その手前に置く板。First と Count は、選んだ粒の列の中での範囲。</summary>
        struct Layer
        {
            public float Near, Far;
            public int FromSprite, ToSprite, First, Count;
        }

        static readonly List<Layer> Layers = new List<Layer>();

        static void Blit(CommandBuffer cmd, Material material, RenderTexture layer, float flip)
        {
            var block = new MaterialPropertyBlock();
            block.SetTexture(LayerTex, layer);
            // 層も描画先も、絵の上が「下向き」になる向きで描いてある（上下が逆の環境）。読むときは絵の上を上として読むので、
            // 書く位置のほうを同じだけ逆にする
            block.SetFloat(FlipY, flip);
            cmd.DrawProcedural(Matrix4x4.identity, material, 0, MeshTopology.Triangles, 3, 1, block);
        }

        /// <summary>画面に入る粒だけを選んで描く（false なら、横だけで省く前の描き方。比べて測るため）。</summary>
        public static bool Lean = true;
        /// <summary>直前に、粒を選ぶのにかかった時間（計測用）。</summary>
        public static float LastPickMs { get; private set; }
        /// <summary>直前の RenderSplit で、景色を何枚に分けたか。</summary>
        public static int LastSplits { get; private set; }

        /// <summary>層の中で、画面の横に入りうる範囲。層ごと描かなくてよければ false。</summary>
        internal static bool SideRange(SplatCloud cloud, in SplatCloud.Slab slab, in SplatView view, int width, out int first, out int count)
        {
            (first, count) = (slab.Start, slab.Count);
            if (view.CullSides && slab.ZFar < 1e8f)
            {
                float depth = slab.ZFar - view.Position.z;
                if (depth < 0.2f) return false;
                float margin = SideMargin + SideMarginPerDepth * depth;
                cloud.Range(slab, view.Position.x - view.Cx / view.Fx * depth - margin,
                    view.Position.x + (width - view.Cx) / view.Fx * depth + margin, out first, out count);
            }
            return count > 0;
        }

        static readonly int Picked = Shader.PropertyToID("_Picked");
        static readonly int SplatTex = Shader.PropertyToID("_SplatTex"), ColorTex = Shader.PropertyToID("_ColorTex"), PickedTex = Shader.PropertyToID("_PickedTex");

        /// <summary>選んだ粒の列の一部を、1回でまとめて描く。</summary>
        static int DrawPicked(CommandBuffer cmd, SplatCloud cloud, Material material, RenderTexture target, in SplatView view, int first, int count)
        {
            cmd.SetRenderTarget(target);
            cmd.ClearRenderTarget(false, true, Color.clear);
            if (count == 0) return 0;
            var block = new MaterialPropertyBlock();
            bool web = cloud.SplatTex != null;
            if (web)
            {
                block.SetTexture(SplatTex, cloud.SplatTex);
                block.SetTexture(ColorTex, cloud.ColorTex);
                block.SetTexture(PickedTex, cloud.Picker.Tex);
            }
            else
            {
                block.SetBuffer(Splats, cloud.Buffer);
                block.SetBuffer(Picked, cloud.Picker.List);
            }
            block.SetInteger(First, first);
            SetCamera(block, view, target);
            cmd.DrawProcedural(cloud.Picker.Quads, Matrix4x4.identity, material, web ? 0 : 1, MeshTopology.Triangles, count * 6, 1, block);
            return count;
        }

        static void SetCamera(MaterialPropertyBlock block, in SplatView view, RenderTexture target)
        {
            bool grain = view.Detail != null && view.DetailStrength > 0f && view.DetailSize.x > 0f && view.DetailSize.y > 0f;
            block.SetTexture(DetailTex, grain ? view.Detail : Texture2D.grayTexture);
            block.SetVector(DetailParams, new Vector4(view.DetailDepth, view.DetailBand, grain ? view.DetailStrength : 0f, 0f));
            block.SetVector(DetailTile, grain ? new Vector4(1f / view.DetailSize.x, 1f / view.DetailSize.y, 0f, 0f) : Vector4.one);
            block.SetVector(CamPos, view.Position);
            block.SetVector(Intr, new Vector4(view.Fx, view.Fy, view.Cx, view.CyUp));
            block.SetVector(Target, new Vector4(target.width, target.height, SystemInfo.graphicsUVStartsAtTop ? -1f : 1f, 0f));
            block.SetFloat(Blur, view.ShutterTravel * view.Fx);
        }

        /// <summary>層の真ん中の奥行きが nearest 以上 farthest 未満の層だけを、描画先に描く。描いた粒の数を返す。</summary>
        static int DrawSlabs(CommandBuffer cmd, SplatCloud cloud, Material material, RenderTexture target, in SplatView view,
            float nearest, float farthest)
        {
            cmd.SetRenderTarget(target);
            cmd.ClearRenderTarget(false, true, Color.clear);
            var block = new MaterialPropertyBlock();
            block.SetBuffer(Splats, cloud.Buffer);
            SetCamera(block, view, target);
            block.SetMatrix(WorldToView, view.WorldToView);
            block.SetTexture(DigTex, Texture2D.blackTexture);
            block.SetVector(DigZ, Vector4.zero);
            block.SetVector(Erode, Vector4.zero);
            block.SetVector(ErodeParams, new Vector4(1f, 0.001f, 0f, 0f));
            block.SetMatrix(GroupRot, Matrix4x4.identity);
            block.SetVector(GroupPivot, Vector4.zero);
            block.SetVector(GroupMove, Vector4.zero);
            block.SetBuffer(State, cloud.State);
            block.SetFloat(Now, view.Now);
            block.SetVector(BreakPush, view.BreakPush);
            block.SetFloat(BreakSpread, 2.2f);
            block.SetFloat(BreakLife, BreakLifeSeconds);
            block.SetFloat(BreakPixel, Mathf.Max(2f, Mathf.Round(target.width / 320f)));
            int drawn = 0;
            foreach (var slab in cloud.Slabs)
            {
                float mid = 0.5f * (Mathf.Max(slab.ZNear, view.Position.z) + slab.ZFar);
                if (mid < nearest || mid >= farthest || !SideRange(cloud, slab, view, target.width, out int first, out int count)) continue;
                block.SetInteger(First, first);
                cmd.DrawProcedural(Matrix4x4.identity, material, 0, MeshTopology.Triangles, count * 6, 1, block);
                drawn += count;
            }
            return drawn;
        }

        static void DrawSprite(CommandBuffer cmd, Material material, in SplatSprite s, in SplatView view, Vector4 intr, Vector4 targetSize)
        {
            SpriteBlock.SetTexture(SpriteTex, s.Texture);
            SpriteBlock.SetVector(CamPos, view.Position);
            SpriteBlock.SetMatrix(WorldToView, view.WorldToView);
            SpriteBlock.SetVector(Intr, intr);
            SpriteBlock.SetVector(Target, targetSize);
            SpriteBlock.SetVector(SpriteOrigin, s.Flat ? s.Origin : s.Position - new Vector3(s.Size.x * 0.5f, 0f, 0f));
            SpriteBlock.SetVector(SpriteU, s.Flat ? s.U : new Vector3(s.Size.x, 0f, 0f));
            SpriteBlock.SetVector(SpriteV, s.Flat ? s.V : new Vector3(0f, s.Size.y, 0f));
            SpriteBlock.SetColor(Tint, s.Tint);
            if (s.Skin != null)
            {
                SpriteBlock.SetVectorArray(SkinBones, s.SkinBones);
                SpriteBlock.SetVectorArray(SkinRadii, s.SkinRadii);
                cmd.DrawMesh(s.Skin, Matrix4x4.identity, material, 0, 1, SpriteBlock);
                return;
            }
            cmd.DrawProcedural(Matrix4x4.identity, material, 0, MeshTopology.Triangles, 6, 1, SpriteBlock);
        }
    }
}
