// Splat.shader の2つ目のパスの、ブラウザ版。WebGL2 の頂点シェーダーは StructuredBuffer を読めないので、粒と、選んだ番号をテクスチャに置く。
// 絵は同じ（式は SplatLean.hlsl）。テクスチャへの詰め方は SplatCloud と SplatPicker。
Shader "Window/SplatWeb"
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
            #pragma target 3.5

            Texture2D<float4> _SplatTex;     // 粒1つに横3つ。位置 xyz + covA.x、covA.yz + covB.xy、covB.z
            Texture2D<float4> _ColorTex;     // 粒1つに1つ。0〜1
            Texture2D<float> _PickedTex;     // 選んだ粒の番号
            int _First;

            void Fetch(uint order, out float3 pos, out float3 covA, out float3 covB, out float4 color)
            {
                int n = _First + (int)order;
                int i = (int)(_PickedTex.Load(int3(n & 1023, n >> 10, 0)).r + 0.5);
                int2 at = int2(i & 1023, i >> 10);
                float4 a = _SplatTex.Load(int3(at.x * 3, at.y, 0));
                float4 b = _SplatTex.Load(int3(at.x * 3 + 1, at.y, 0));
                float4 c = _SplatTex.Load(int3(at.x * 3 + 2, at.y, 0));
                pos = a.xyz;
                covA = float3(a.w, b.xy);
                covB = float3(b.zw, c.x);
                color = _ColorTex.Load(int3(at, 0));
            }

            #include "SplatLean.hlsl"
            ENDHLSL
        }
    }
}
