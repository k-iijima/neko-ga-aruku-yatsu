// 3DGS の並びの途中に差し込む、板の絵（忍者など）。カメラは水平で真横を向く前提で、板は XY 面に立てる。
// 描画先は Splat.shader と同じく、sRGB の値のまま混ぜる。
Shader "Window/SplatSprite"
{
    SubShader
    {
        Pass
        {
            ZTest Always
            ZWrite Off
            Cull Off
            Blend One OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            Texture2D _SpriteTex;
            SamplerState sampler_SpriteTex;   // ぼかすかどうかは絵の側で決める（ドット絵はぼかさない、実写はぼかす）
            float3 _CamPos;
            float4x4 _WorldToView;
            float4 _Intr;
            float4 _Target;
            float3 _SpritePos;    // 足元の真ん中
            float4 _SpriteSize;   // 幅, 高さ（m）
            float4 _Tint;

            static const float2 Corners[6] =
            {
                float2(0, 0), float2(1, 0), float2(1, 1),
                float2(0, 0), float2(1, 1), float2(0, 1)
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            v2f vert(uint id : SV_VertexID)
            {
                v2f o;
                float2 c = Corners[id];
                float3 world = _SpritePos + float3((c.x - 0.5) * _SpriteSize.x, c.y * _SpriteSize.y, 0);
                float3 t = mul((float3x3)_WorldToView, world - _CamPos);
                float2 px = float2(_Intr.x * t.x / t.z + _Intr.z, _Intr.y * t.y / t.z + _Intr.w);
                float2 ndc = px / _Target.xy * 2 - 1;
                ndc.y *= _Target.z;
                o.pos = float4(ndc, 0.5, 1);
                o.uv = c;
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float4 c = _SpriteTex.Sample(sampler_SpriteTex, i.uv) * _Tint;
                return float4(c.rgb * c.a, c.a);
            }
            ENDHLSL
        }
    }
}
