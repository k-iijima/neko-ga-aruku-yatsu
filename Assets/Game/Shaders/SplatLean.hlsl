// 選んだ粒だけを、頂点4つの四角で描く式。真横を水平に見るときだけ使える。
// 読み込む側は、先に Fetch（並びの order 番目の粒を読む）を定義しておく。Splat.shader はバッファから、SplatWeb.shader はテクスチャから読む。
float3 _CamPos;
float4 _Intr, _Target, _Detail, _DetailTile;
Texture2D _DetailTex;
SamplerState sampler_linear_repeat;
float _Blur;

struct v2f
{
    float4 pos : SV_POSITION;
    float2 local : TEXCOORD0;
    nointerpolation half4 color : COLOR0;
    nointerpolation half detail : TEXCOORD1;
};

v2f vert(uint id : SV_VertexID)
{
    v2f o;
    o.pos = float4(0, 0, 2, 1);
    o.local = 0;
    o.color = 0;
    o.detail = 0;
    float3 pos, covA, covB;
    float4 color;
    Fetch(id >> 2, pos, covA, covB, color);
    uint k = id & 3;
    float2 corner = float2(k == 1 || k == 2 ? 1 : -1, k >= 2 ? 1 : -1);

    float3 t = pos - _CamPos;
    float iz = 1 / t.z;
    float2 f = _Intr.xy * iz;
    float2 lim = 1.3 * max(_Intr.zw, _Target.xy - _Intr.zw) / _Intr.xy;
    float2 u = clamp(t.xy * iz, -lim, lim);

    // 共分散を画面へ移す。回転がないので、ヤコビアンを展開した形
    float a = f.x * f.x * (covA.x - 2 * u.x * covA.z + u.x * u.x * covB.z);
    float d = f.y * f.y * (covB.x - 2 * u.y * covB.y + u.y * u.y * covB.z);
    float b = f.x * f.y * (covA.y - u.x * covB.y - u.y * covA.z + u.x * u.y * covB.z);
    float det0 = a * d - b * b;
    float streak = _Blur * iz;
    a += 0.3 + streak * streak / 12.0;
    d += 0.3;
    float det1 = a * d - b * b;
    if (det1 <= 0) return o;
    color.a *= sqrt(max(det0 / det1, 0));
    // 1/255 より薄くなる所は描いても変わらない。薄い粒ほど、四角を小さくできる
    if (color.a * 255 <= 1) return o;
    float extent = min(3, sqrt(2 * log(color.a * 255)));

    float mid = 0.5 * (a + d);
    float disc = sqrt(max(mid * mid - det1, 1e-6));
    float l1 = mid + disc;
    float l2 = max(mid - disc, 0.05);
    float2 v1 = abs(b) < 1e-6 ? (a >= d ? float2(1, 0) : float2(0, 1)) : normalize(float2(b, l1 - a));
    float2 r = min(3 * sqrt(float2(l1, l2)), 4096) * (extent / 3);
    float2 px = _Intr.xy * t.xy * iz + _Intr.zw + corner.x * r.x * v1 + corner.y * r.y * float2(-v1.y, v1.x);
    float2 ndc = px / _Target.xy * 2 - 1;
    o.pos = float4(ndc.x, ndc.y * _Target.z, 0.5, 1);
    o.local = corner * extent;
    o.color = color;
    float hi = max(color.r, max(color.g, color.b)), lo = min(color.r, min(color.g, color.b));
    o.detail = (_Detail.z > 0 && abs(pos.z - _Detail.x) < _Detail.y && hi - lo < 0.16 * hi) ? 1 : 0;
    return o;
}

half4 frag(v2f i) : SV_Target
{
    half alpha = min(0.999, i.color.a * (half)exp(-0.5 * dot(i.local, i.local)));
    if (alpha < 1.0 / 255.0) discard;
    half3 rgb = i.color.rgb;
    if (i.detail > 0.5)
    {
        float2 world = _CamPos.xy + (i.pos.xy - _Intr.zw) / _Intr.xy * (_Detail.x - _CamPos.z);
        half grain = _DetailTex.Sample(sampler_linear_repeat, world * _DetailTile.xy).r;
        rgb *= 1 + (grain - 0.5) * 2 * _Detail.z;
    }
    return half4(rgb * alpha, alpha);
}
