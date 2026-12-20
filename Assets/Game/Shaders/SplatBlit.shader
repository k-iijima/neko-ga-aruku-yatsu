// 低い解像度で描いた景色の層を、画面の解像度の描画先へ重ねる。色は sRGB の値のまま、アルファは乗算済み。
Shader "Window/SplatBlit"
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

            Texture2D _LayerTex;
            SamplerState sampler_linear_clamp;
            float _FlipY;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            v2f vert(uint id : SV_VertexID)
            {
                v2f o;
                float2 ndc = float2(id == 1 ? 3 : -1, id == 2 ? 3 : -1);
                o.uv = ndc * 0.5 + 0.5;
                o.pos = float4(ndc.x, ndc.y * _FlipY, 0.5, 1);
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                return _LayerTex.Sample(sampler_linear_clamp, i.uv);
            }
            ENDHLSL
        }
    }
}
