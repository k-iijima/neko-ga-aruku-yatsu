// 3DGS を、並べ替えずに描く。ガウシアンは奥から手前の順に入っている前提（tools/splat_export.py）。
// 色は学習と同じく sRGB の値のまま混ぜるので、sRGB 変換をしない描画先に描く。
Shader "Window/Splat"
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
            #pragma target 4.5

            struct SplatData
            {
                float3 pos;
                float3 covA;   // xx, xy, xz
                float3 covB;   // yy, yz, zz
                uint color;    // r | g << 8 | b << 16 | a << 24
            };

            StructuredBuffer<SplatData> _Splats;
            StructuredBuffer<float> _State;   // 壊れた時刻（秒）。壊れていなければ大きな値。-1 は「動かす物」の粒
            float4x4 _GroupRot;      // 動かす物の回転
            float3 _GroupPivot;      // 回転の中心
            float3 _GroupMove;       // 動かす量（m）
            float _Now;
            float3 _BreakPush;       // 壊れた破片が持っていかれる速さ（m/s）。忍者の進む向き
            float _BreakSpread;      // 破片が散る速さ（m/s）
            float _BreakLife;        // 破片が消えるまで（秒）
            float _BreakPixel;       // 破片の1粒の大きさ（画素）。ドット絵に合わせる
            Texture2D _DigTex;       // 掘った升目（DigMask）。面は x と高さ
            SamplerState sampler_point_clamp;
            float4 _DigOrigin;       // 面の原点 x, y、升目の大きさの逆数、0
            float4 _DigZ;            // 切り取る奥行きの帯 手前, 奥、有効なら z = 1
            float4 _Erode;           // 妄想の侵食の中心 xyz と半径（m）。半径 0 なら無効
            float4 _ErodeParams;     // 奥行き方向の距離の倍率、いちばん粗い升目の大きさ（中心の奥行きでの m）、0、0
            float3 _CamPos;
            float4x4 _WorldToView;   // 回転だけ。行 = 右、上、前
            float4 _Intr;            // fx, fy, cx, cy（cy は下から。単位は画素）
            float4 _Target;          // 幅, 高さ, 上下の反転(+1/-1), 0
            Texture2D _DetailTex;    // 塀の肌の模様（灰色。0.5 が「変えない」）
            SamplerState sampler_linear_repeat;
            float4 _Detail;          // 塀の面の奥行き、帯の半幅（m）、強さ、0。強さ 0 なら無効
            float4 _DetailTile;      // 模様の1回の繰り返しの逆数（横、縦。1/m）
            uint _First;             // このうち何個目から描くか
            float _Blur;             // 露光のあいだに進む距離 × fx。奥行きで割ると、横に流れる画素数になる

            static const float Extent = 3.0;     // 何σまで描くか
            static const float LowPass = 0.3;    // 学習時と同じ、画素でのぼかし
            static const float2 Corners[6] =
            {
                float2(-1, -1), float2(1, -1), float2(1, 1),
                float2(-1, -1), float2(1, 1), float2(-1, 1)
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 local : TEXCOORD0;   // xy = ガウスの中での位置、z = 破片なら 1
                float depth : TEXCOORD1;    // 掘った跡で切り取る粒なら視点からの奥行き、切り取らないなら 0
                float4 toLocal : TEXCOORD2; // 画素のずれを local のずれに直す行列（2行）
                float cell : TEXCOORD3;     // ドット絵にする粒なら升目の大きさ（中心の奥行きでの m）、しないなら 0
                float detail : TEXCOORD4;   // 塀の粒なら 1（肌の模様を重ねる）
                float4 color : COLOR0;
            };

            // 番号から決まる、ばらばらの向き。毎回同じ値になる
            float3 Scatter(uint n)
            {
                n = (n ^ 61u) ^ (n >> 16); n *= 9u; n ^= n >> 4; n *= 0x27d4eb2du; n ^= n >> 15;
                uint a = n * 1664525u + 1013904223u;
                uint b = a * 1664525u + 1013904223u;
                return float3(n & 1023u, a & 1023u, b & 1023u) / 511.5 - 1.0;
            }

            v2f vert(uint id : SV_VertexID)
            {
                v2f o;
                o.pos = float4(0, 0, 2, 1);   // 見えない所。捨てるときはこのまま返す
                o.local = 0;
                o.color = 0;
                o.depth = 0;
                o.toLocal = 0;
                o.cell = 0;
                o.detail = 0;

                uint index = _First + id / 6;
                SplatData s = _Splats[index];
                float2 corner = Corners[id % 6];
                float3x3 w = (float3x3)_WorldToView;

                // 粒のかたまりを1つの物として動かす。位置は回して足し、広がり（共分散）は回す
                float state = _State[index];
                bool moved = state < -0.5;
                float3x3 groupRot = (float3x3)_GroupRot;
                if (moved) s.pos = _GroupPivot + mul(groupRot, s.pos - _GroupPivot) + _GroupMove;

                float age = moved ? -1 : _Now - state;
                if (age > 0)
                {
                    // 壊れた物は、景色の粒をやめて、ドット絵の四角い破片として飛ぶ
                    if (age > _BreakLife) return o;
                    float3 dir = Scatter(index);
                    float3 p = s.pos + (_BreakPush * (0.4 + 0.6 * abs(dir.z)) + dir * _BreakSpread) * age
                        + float3(0, -4.9 * age * age, 0);
                    float3 tb = mul(w, p - _CamPos);
                    if (tb.z < 0.2) return o;
                    float2 c = float2(_Intr.x * tb.x / tb.z + _Intr.z, _Intr.y * tb.y / tb.z + _Intr.w);
                    c = (floor(c / _BreakPixel) + 0.5) * _BreakPixel;
                    float2 q = (c + corner * _BreakPixel * 0.5) / _Target.xy * 2 - 1;
                    q.y *= _Target.z;
                    float fade = 1 - age / _BreakLife;
                    // 元の粒は重なり合って1つの面を作っているので、全部を四角にすると濃すぎる。番号で間引く
                    float keep = step(0.72, frac(index * 0.6180339887));
                    o.pos = float4(q, 0.5, 1);
                    o.local = float3(0, 0, 1);
                    o.color = float4((s.color & 255) / 255.0, ((s.color >> 8) & 255) / 255.0, ((s.color >> 16) & 255) / 255.0,
                        keep * step(0.25, fade) * step(0.3, ((s.color >> 24) & 255) / 255.0));
                    return o;
                }

                float3 t = mul(w, s.pos - _CamPos);
                if (t.z < 0.2) return o;

                float fx = _Intr.x, fy = _Intr.y;
                float2 centre = float2(fx * t.x / t.z + _Intr.z, fy * t.y / t.z + _Intr.w);
                // 画面の外に大きく出た物は、ヤコビアンが暴れないように端で止める（INRIA の実装と同じ）
                float2 lim = 1.3 * float2(max(_Intr.z, _Target.x - _Intr.z) / fx, max(_Intr.w, _Target.y - _Intr.w) / fy);
                float2 txy = clamp(t.xy / t.z, -lim, lim) * t.z;

                float3x3 sigma = float3x3(
                    s.covA.x, s.covA.y, s.covA.z,
                    s.covA.y, s.covB.x, s.covB.y,
                    s.covA.z, s.covB.y, s.covB.z);
                if (moved) sigma = mul(groupRot, mul(sigma, transpose(groupRot)));
                float3x3 j = float3x3(
                    fx / t.z, 0, -fx * txy.x / (t.z * t.z),
                    0, fy / t.z, -fy * txy.y / (t.z * t.z),
                    0, 0, 0);
                float3x3 m = mul(j, w);
                float3x3 cov = mul(m, mul(sigma, transpose(m)));

                float a = cov[0][0], b = cov[0][1], d = cov[1][1];
                float det0 = a * d - b * b;
                // 横に流れる長さ L の箱ぼかしを、同じ分散（L²/12）のガウスで近似して足す
                float streak = _Blur / t.z;
                a += LowPass + streak * streak / 12.0;
                d += LowPass;
                float det1 = a * d - b * b;
                if (det1 <= 0) return o;
                float mid = 0.5 * (a + d);
                float disc = sqrt(max(mid * mid - det1, 1e-6));
                float l1 = mid + disc;
                float l2 = max(mid - disc, 0.05);
                float2 v1 = abs(b) < 1e-6 ? (a >= d ? float2(1, 0) : float2(0, 1)) : normalize(float2(b, l1 - a));
                float2 v2 = float2(-v1.y, v1.x);

                float2 r = Extent * sqrt(float2(l1, l2));
                r = min(r, 4096);

                // 妄想の侵食: 中心に近い粒ほど粗い升目のドット絵にする。升目は 2 倍ずつなので、境目で升目がそろう
                float cellSize = 0;
                if (_Erode.w > 0)
                {
                    float3 away = (s.pos - _Erode.xyz) * float3(1, 1, _ErodeParams.x);
                    float near = 1 - length(away) / _Erode.w;
                    if (near > 0) cellSize = _ErodeParams.y * (near > 0.45 ? 1 : near > 0.25 ? 0.5 : 0.25);
                }
                float cellPx = cellSize * fx / max(_Erode.z - _CamPos.z, 0.2);
                o.cell = cellSize;
                o.toLocal = float4(v1 * Extent / r.x, v2 * Extent / r.y);
                // 升目の真ん中で粒の濃さを読むので、板を升目の半分だけ外へ広げておく
                float2 grow = (r + cellPx * 0.75) / r;
                float2 px = centre + corner.x * r.x * grow.x * v1 + corner.y * r.y * grow.y * v2;
                float2 ndc = px / _Target.xy * 2 - 1;
                ndc.y *= _Target.z;

                float alpha = ((s.color >> 24) & 255) / 255.0 * sqrt(max(det0 / det1, 0));
                o.pos = float4(ndc, 0.5, 1);
                o.local = float3(corner * Extent * grow, 0);
                o.depth = (!moved && _DigZ.z > 0.5 && s.pos.z >= _DigZ.x && s.pos.z <= _DigZ.y) ? t.z : 0;
                o.color = float4((s.color & 255) / 255.0, ((s.color >> 8) & 255) / 255.0, ((s.color >> 16) & 255) / 255.0, alpha);
                // 塀の面の近くにある、色味のない粒（コンクリート）にだけ、肌の模様を重ねる。葉や家には重ねない
                float hi = max(o.color.r, max(o.color.g, o.color.b)), lo = min(o.color.r, min(o.color.g, o.color.b));
                o.detail = (_Detail.z > 0 && !moved && abs(s.pos.z - _Detail.x) < _Detail.y && hi - lo < 0.16 * hi) ? 1 : 0;
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                if (i.depth > 0)
                {
                    // この画素が、粒の奥行きの所で面のどの升目に当たるか。掘ってあれば描かない
                    float2 world = _CamPos.xy + (i.pos.xy - _Intr.zw) / _Intr.xy * i.depth;
                    float2 cell = (world - _DigOrigin.xy) * _DigOrigin.z;
                    float w, h;
                    _DigTex.GetDimensions(w, h);
                    if (cell.x >= 0 && cell.y >= 0 && cell.x < w && cell.y < h
                        && _DigTex.Sample(sampler_point_clamp, (floor(cell) + 0.5) / float2(w, h)).r > 0.5) discard;
                }
                float2 local = i.local.xy;
                float3 rgb = i.color.rgb;
                if (i.cell > 0)
                {
                    // この画素が入る升目の真ん中で、粒の濃さを読む。升目は侵食の中心（忍者の走る線）の奥行きに立てた
                    // 1枚の面に貼り付いているので、線の上の景色と一緒に流れる（画面に貼り付いたモザイクにはならない）。
                    // 升目を1枚の面にそろえるのは、層ごとにずれた升目が重なるとふちがぼやけるため
                    float zr = max(_Erode.z - _CamPos.z, 0.2);
                    float2 world = _CamPos.xy + (i.pos.xy - _Intr.zw) / _Intr.xy * zr;
                    float2 snapped = (floor(world / i.cell) + 0.5) * i.cell;
                    float2 shift = (snapped - world) * _Intr.xy / zr;
                    local += float2(dot(i.toLocal.xy, shift), dot(i.toLocal.zw, shift));
                    rgb = floor(rgb * 12 + 0.5) / 12;     // 色の段を少し減らす
                }
                if (i.detail > 0.5)
                {
                    // 景色は動画から作った粒で、動画にない細部（ブロックの細かい凹凸）は出ない。画像から取った肌の模様を、
                    // 塀の面の位置に固定して明るさに掛ける。どの粒も同じ面の同じ位置を読むので、重なってもぼけない
                    float2 world = _CamPos.xy + (i.pos.xy - _Intr.zw) / _Intr.xy * (_Detail.x - _CamPos.z);
                    float grain = _DetailTex.Sample(sampler_linear_repeat, world * _DetailTile.xy).r;
                    rgb *= 1 + (grain - 0.5) * 2 * _Detail.z;
                }
                float alpha = i.local.z > 0.5 ? i.color.a : min(0.999, i.color.a * exp(-0.5 * dot(local, local)));
                if (alpha < 1.0 / 255.0) discard;
                return float4(rgb * alpha, alpha);
            }
            ENDHLSL
        }

        // 実機用の軽い描き方。選んだ粒だけを（SplatPicker）、頂点4つの四角で描く。真横を水平に見るときだけ使える。
        // 絵は1つ目のパスと同じで、掘る、壊す、動かす、ドット絵にする仕組みだけを省いてある。式を変えるときは、両方をそろえる
        Pass
        {
            ZTest Always
            ZWrite Off
            Cull Off
            Blend One OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5

            struct SplatData
            {
                float3 pos;
                float3 covA;   // xx, xy, xz
                float3 covB;   // yy, yz, zz
                uint color;
            };

            StructuredBuffer<SplatData> _Splats;
            StructuredBuffer<uint> _Picked;
            uint _First;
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
                SplatData s = _Splats[_Picked[_First + (id >> 2)]];
                uint k = id & 3;
                float2 corner = float2(k == 1 || k == 2 ? 1 : -1, k >= 2 ? 1 : -1);

                float3 t = s.pos - _CamPos;
                float iz = 1 / t.z;
                float2 f = _Intr.xy * iz;
                float2 lim = 1.3 * max(_Intr.zw, _Target.xy - _Intr.zw) / _Intr.xy;
                float2 u = clamp(t.xy * iz, -lim, lim);

                // 共分散を画面へ移す。回転がないので、ヤコビアンを展開した形
                float a = f.x * f.x * (s.covA.x - 2 * u.x * s.covA.z + u.x * u.x * s.covB.z);
                float d = f.y * f.y * (s.covB.x - 2 * u.y * s.covB.y + u.y * u.y * s.covB.z);
                float b = f.x * f.y * (s.covA.y - u.x * s.covB.y - u.y * s.covA.z + u.x * u.y * s.covB.z);
                float det0 = a * d - b * b;
                float streak = _Blur * iz;
                a += 0.3 + streak * streak / 12.0;
                d += 0.3;
                float det1 = a * d - b * b;
                if (det1 <= 0) return o;
                float4 color = float4(s.color & 255, (s.color >> 8) & 255, (s.color >> 16) & 255, s.color >> 24) / 255.0;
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
                o.detail = (_Detail.z > 0 && abs(s.pos.z - _Detail.x) < _Detail.y && hi - lo < 0.16 * hi) ? 1 : 0;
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
            ENDHLSL
        }
    }
}
