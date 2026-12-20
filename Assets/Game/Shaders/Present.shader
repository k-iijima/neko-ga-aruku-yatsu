// SplatDraw の描画先（sRGB の値のまま）を、画面いっぱいに出す。カメラの位置や画角には依らない。
Shader "Window/Present"
{
    Properties { _MainTex ("", 2D) = "black" {} }
    SubShader
    {
        Tags { "Queue" = "Background" }
        Pass
        {
            ZTest Always
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            Texture2D _MainTex;
            SamplerState sampler_linear_clamp;
            float4 _ProjectionParams;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            v2f vert(float4 vertex : POSITION)
            {
                v2f o;
                float2 p = vertex.xy * 2;     // 組み込みの Quad は ±0.5
                o.pos = float4(p.x, p.y * _ProjectionParams.x, 0.5, 1);
                o.uv = p * 0.5 + 0.5;
                return o;
            }

            float3 ToLinear(float3 c)
            {
                return c <= 0.04045 ? c / 12.92 : pow((c + 0.055) / 1.055, 2.4);
            }

            float4 frag(v2f i) : SV_Target
            {
                float3 c = _MainTex.Sample(sampler_linear_clamp, i.uv).rgb;
            #ifdef UNITY_COLORSPACE_GAMMA
                return float4(c, 1);
            #else
                return float4(ToLinear(c), 1);
            #endif
            }
            ENDHLSL
        }
    }
}
