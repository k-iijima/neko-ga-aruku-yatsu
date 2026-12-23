// 3DGS の並びの途中に差し込む、板の絵（ネコなど）。板は、左下の角と、横と縦の2本の辺で決まる平行四辺形。
// 立てた板（キャラクター）にも、地面に寝かせた板（落ちた影）にも使う。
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
            float3 _SpriteOrigin;   // 左下の角
            float3 _SpriteU;        // 横の辺
            float3 _SpriteV;        // 縦の辺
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
                float3 world = _SpriteOrigin + c.x * _SpriteU + c.y * _SpriteV;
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

        // 動きのつなぎ目で、前の姿勢から次の姿勢へ変形する絵（PoseBlend）。網の目は、奥の脚、しっぽ、胴、手前の脚の順に重ねてある。
        // どの部分の網も絵の全体を引けるので、変形する前の位置がいちばん近い部分の画素だけを描く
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
            SamplerState sampler_SpriteTex;
            float3 _CamPos;
            float4x4 _WorldToView;
            float4 _Intr;
            float4 _Target;
            float4 _Tint;
            float4 _SkinBones[14];    // 骨の両端（変形する前の場面の x, y）
            float4 _SkinRadii[14];    // 両端の太さの半分、どの部分か

            struct appdata
            {
                float3 world : POSITION;
                float4 from : TEXCOORD0;
                float2 part : TEXCOORD1;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float4 from : TEXCOORD0;
                nointerpolation float part : TEXCOORD1;
            };

            v2f vert(appdata v)
            {
                v2f o;
                float3 t = mul((float3x3)_WorldToView, v.world - _CamPos);
                float2 px = float2(_Intr.x * t.x / t.z + _Intr.z, _Intr.y * t.y / t.z + _Intr.w);
                float2 ndc = px / _Target.xy * 2 - 1;
                ndc.y *= _Target.z;
                o.pos = float4(ndc, 0.5, 1);
                o.from = v.from;
                o.part = v.part.x;
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                clip(float4(i.from.xy, 1 - i.from.xy));
                float mine = 1, other = 1;
                for (int k = 0; k < 14; k++)
                {
                    float2 a = _SkinBones[k].xy, ab = _SkinBones[k].zw - a, ap = i.from.zw - a;
                    float t = saturate(dot(ap, ab) / max(dot(ab, ab), 1e-8));
                    float d = length(ap - ab * t) - lerp(_SkinRadii[k].x, _SkinRadii[k].y, t);
                    if (abs(_SkinRadii[k].z - i.part) < 0.5) mine = min(mine, d);
                    else other = min(other, d);
                }
                // 部分の境目は 1cm ほど重ねて、動いたときのすき間を防ぐ
                float4 c = _SpriteTex.Sample(sampler_SpriteTex, i.from.xy) * _Tint;
                c.a *= saturate((other - mine) / 0.008 + 1.3);
                return float4(c.rgb * c.a, c.a);
            }
            ENDHLSL
        }
    }
}
