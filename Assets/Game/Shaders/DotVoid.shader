// 景色の粒がない所（壊した跡、地面の下、撮影で見えていなかった物の中）に見える、ドット絵の「裏側」。
// 忍者が走る線の奥行きにある縦の面に貼り付いているので、景色と一緒に流れる。絵は仮。
Shader "Window/DotVoid"
{
    SubShader
    {
        Pass
        {
            ZTest Always
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            float3 _CamPos;
            float4 _Intr;       // fx, fy, cx, cy（下から）
            float4 _Target;     // 幅, 高さ, 上下の反転, 0
            float _PlaneZ;      // 面の奥行き
            float _GroundY;     // 地面の高さ
            float _Cell;        // ドット1つの大きさ（m）
            float4 _VoidOrigin; // 升目の原点。掘った跡の升目とそろえる

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 pix : TEXCOORD0;
            };

            v2f vert(uint id : SV_VertexID)
            {
                v2f o;
                float2 ndc = float2(id == 1 ? 3 : -1, id == 2 ? 3 : -1);
                o.pix = (ndc * 0.5 + 0.5) * _Target.xy;
                o.pos = float4(ndc.x, ndc.y * _Target.z, 0.5, 1);
                return o;
            }

            float Hash(float2 p)
            {
                p = frac(p * float2(0.1031, 0.1030));
                p += dot(p, p.yx + 33.33);
                return frac((p.x + p.y) * p.x);
            }

            float4 frag(v2f i) : SV_Target
            {
                float depth = max(_PlaneZ - _CamPos.z, 0.5);
                float2 world = _CamPos.xy + float2((i.pix.x - _Intr.z) / _Intr.x, (i.pix.y - _Intr.w) / _Intr.y) * depth;
                float2 cell = floor((world - _VoidOrigin.xy) / _Cell);
                float n = Hash(cell);
                float3 c;
                if (world.y < _GroundY)
                {
                    // 土。深さで帯になり、ところどころに石
                    float band = floor((_GroundY - world.y) / (_Cell * 5));
                    float3 soil = lerp(float3(0.42, 0.28, 0.17), float3(0.22, 0.15, 0.11), saturate(band / 5));
                    c = soil * (0.82 + 0.3 * step(0.5, n));
                    if (n > 0.93) c = float3(0.47, 0.46, 0.44);
                    if (band < 1) c = lerp(c, float3(0.25, 0.42, 0.18), step(0.35, n));
                }
                else
                {
                    // 物の中。ずらして積んだ、暗い色の四角
                    float2 brick = floor(float2((cell.x + fmod(floor(cell.y / 2), 2) * 2) / 4, cell.y / 2));
                    float m = Hash(brick + 17);
                    c = lerp(float3(0.13, 0.14, 0.2), float3(0.2, 0.21, 0.28), m);
                    float2 edge = float2(fmod(cell.x + fmod(floor(cell.y / 2), 2) * 2 + 400, 4), fmod(cell.y + 400, 2));
                    if (edge.x < 1 || edge.y < 1) c *= 0.7;
                }
                return float4(c, 1);
            }
            ENDHLSL
        }
    }
}
