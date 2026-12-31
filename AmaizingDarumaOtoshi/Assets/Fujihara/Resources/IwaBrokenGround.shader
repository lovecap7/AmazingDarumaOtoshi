// いわだるの必殺技「巨岩墜落」の跡：床板が砕けて、割れ目の奥に溶岩が見え、だんだん冷えて黒くなる
// ・割れ目の奥は、見る角度でずらして描く（板1枚なのに深さがあるように見える）
// ・床そのものの色は塗りつぶさず、暗く・明るくするだけなので、どのステージの床でもなじむ
// ・床のある所にだけ描く（SwampGroundClip と同じ。ステージの外へはみ出さない）
// uv は、当たりの半径を 1 とした中心からの位置。Shader.Find で使うので、ビルドに入るよう Resources に置いている
Shader "Fujihara/IwaBrokenGround"
{
    Properties
    {
        _Seed ("模様の種", Float) = 0
        _Grow ("割れの広がり", Range(0, 1)) = 1
        _Heat ("溶岩の熱さ", Range(0, 1)) = 1
        _Fade ("濃さ", Range(0, 1)) = 1
        _Depth ("割れ目の深さ（半径に対する割合）", Float) = 0.1
        _MaxDrop ("描いてよい床の低さ(m)", Float) = 0.3
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent-10" "IgnoreProjector" = "True" }
        // 暗くするのと光らせるのを1回で描くため、色はアルファを掛けた値で出す
        Blend One OneMinusSrcAlpha
        ZWrite Off
        Cull Off

        Pass
        {
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _Seed;
                float _Grow;
                float _Heat;
                float _Fade;
                float _Depth;
                float _MaxDrop;
            CBUFFER_END

            #define CELLS 4.6       // 半径あたりの床板の数
            #define SPOKES 9.0      // 外へ走る大きな亀裂の本数

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float3 positionWS : TEXCOORD1; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.uv = v.uv;
                return o;
            }

            float Hash1(float n) { return frac(sin(n * 12.9898 + _Seed) * 43758.5453); }
            float Hash21(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7)) + _Seed) * 43758.5453); }
            float2 Hash22(float2 p) { return float2(Hash21(p), Hash21(p + 57.3)); }

            float Noise1(float x) { float i = floor(x); return lerp(Hash1(i), Hash1(i + 1.0), frac(x)); }   // かくかくした線になるよう、なめらかにしない

            float Noise2(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(Hash21(i), Hash21(i + float2(1, 0)), f.x), lerp(Hash21(i + float2(0, 1)), Hash21(i + float2(1, 1)), f.x), f.y);
            }

            // 床板1枚の情報
            struct Plate
            {
                float edge;      // 板のふちまでの距離
                float2 toEdge;   // 一番近いふちの向き
                float2 center;   // 板の中心（半径 1 の位置）
                float id;        // 板ごとの乱数
            };

            Plate GetPlate(float2 p)
            {
                float2 x = p * CELLS;
                float2 n = floor(x), f = x - n;
                float2 bestG = 0, bestR = 0;
                float best = 8.0;
                for (int j = -1; j <= 1; j++)
                    for (int i = -1; i <= 1; i++)
                    {
                        float2 g = float2(i, j);
                        float2 r = g + 0.12 + 0.76 * Hash22(n + g) - f;
                        float d = dot(r, r);
                        if (d < best) { best = d; bestR = r; bestG = g; }
                    }
                Plate o;
                o.edge = 8.0;
                o.toEdge = float2(0, 1);
                for (int j2 = -2; j2 <= 2; j2++)
                    for (int i2 = -2; i2 <= 2; i2++)
                    {
                        float2 g = bestG + float2(i2, j2);
                        float2 r = g + 0.12 + 0.76 * Hash22(n + g) - f;
                        float2 dir = r - bestR;
                        if (dot(dir, dir) < 1e-4) continue;
                        dir = normalize(dir);
                        float d = dot(0.5 * (bestR + r), dir);
                        if (d < o.edge) { o.edge = d; o.toEdge = dir; }
                    }
                o.center = (x + bestR) / CELLS;
                o.id = Hash21(n + bestG + 13.7);
                return o;
            }

            // 割れて開いている所か（0 より大きければ穴・割れ目。単位は板1枚の大きさ）
            float OpenAt(float2 p, Plate pl)
            {
                float grow = max(_Grow, 0.02);
                float r = length(p) / grow;
                float rc = length(pl.center) / grow;
                // 真ん中の板は、無くなって穴になる
                float o = rc < 0.24 + 0.16 * pl.id ? pl.edge + 0.05 : -1.0;
                // 板と板のすき間：真ん中ほど広い
                float gap = 0.13 * (1.0 - smoothstep(0.3, 0.98, r + (pl.id - 0.5) * 0.22));
                if (gap > 0.004) o = max(o, gap - pl.edge);
                // 外へ走る大きな亀裂
                float a = (atan2(p.y, p.x) / 6.2831853 + 0.5) * SPOKES;
                float k = floor(a);
                float reach = 0.95 + 0.42 * Hash1(k + 3.0);
                float off = frac(a) - 0.5 - (Hash1(k + 21.0) - 0.5) * 0.35 - (Noise1(r * 8.0 + k * 17.0) - 0.5) * 0.42;
                float dist = abs(off) / SPOKES * 6.2831853 * length(p) * CELLS;
                float w = 0.15 * saturate(1.0 - r / reach);
                if (w > 0.002) o = max(o, w - dist);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                // 床が無い・低い所には描かない
                float2 screenUV = GetNormalizedScreenSpaceUV(i.positionCS);
                float depth = SampleSceneDepth(screenUV);
                #if !UNITY_REVERSED_Z
                    depth = lerp(UNITY_NEAR_CLIP_VALUE, 1.0, depth);
                #endif
                float3 scenePos = ComputeWorldSpacePosition(screenUV, depth, UNITY_MATRIX_I_VP);
                clip(scenePos.y - (i.positionWS.y - _MaxDrop));

                float2 p = i.uv;
                float r = length(p);
                float px = max(length(fwidth(p)) * CELLS, 1e-4);
                float3 V = normalize(GetCameraPositionWS() - i.positionWS);

                Plate pl = GetPlate(p);
                float open = saturate(OpenAt(p, pl) / px + 0.5);

                // ---- 床板の上面：焦げ・傾き・ふちの光と影 ----
                float rough = Noise2(p * 7.0) * 0.6 + Noise2(p * 19.0) * 0.4;
                float broken = 1.0 - smoothstep(0.55, 1.0, length(pl.center) / max(_Grow, 0.02) + (pl.id - 0.5) * 0.3);
                float scorch = 0.72 * (1.0 - smoothstep(0.15, 1.08, r / max(_Grow, 0.02) + (rough - 0.5) * 0.4));
                float tilt = (frac(pl.id * 7.31) * 2.0 - 1.0) * broken;
                float2 sun = normalize(float2(-0.5, 0.85));
                float bevel = (1.0 - smoothstep(0.0, 0.17, pl.edge)) * broken;
                float facing = dot(pl.toEdge, sun);

                float dark = saturate(scorch + max(0.0, -tilt) * 0.28 + max(0.0, -facing) * bevel * 0.5);
                float3 col = float3(0.045, 0.035, 0.032) * dark;
                float alpha = dark;
                float light = max(0.0, tilt) * 0.14 + max(0.0, facing) * bevel * 0.38;
                col = lerp(col, float3(0.82, 0.76, 0.70), light);
                alpha = lerp(alpha, 1.0, light);
                // 割れ目のそばの板は、下から照らされて赤くなる
                float heatHere = _Heat * saturate(1.25 - r);
                col += float3(1.0, 0.26, 0.05) * exp(-max(pl.edge - 0.06, 0.0) * 13.0) * broken * heatHere * 0.6;

                // ---- 割れ目の奥 ----
                float2 deepP = p - V.xz / max(V.y, 0.3) * _Depth;
                float deepOpen = saturate(OpenAt(deepP, GetPlate(deepP)) / (px * 2.0) + 0.5);
                float flow = Noise2(deepP * 9.0 + _Time.y * 0.12) * 0.6 + Noise2(deepP * 21.0 - _Time.y * 0.17) * 0.4;
                float vein = pow(saturate(1.0 - abs(flow * 2.0 - 1.0)), 3.0);
                float hot = saturate(_Heat * (0.45 + 0.9 * vein) * saturate(1.45 - r * 0.75));
                float3 lava = lerp(float3(0.05, 0.022, 0.02), float3(0.85, 0.09, 0.02), smoothstep(0.08, 0.38, hot));
                lava = lerp(lava, float3(1.0, 0.46, 0.06), smoothstep(0.35, 0.7, hot));
                lava = lerp(lava, float3(1.25, 0.98, 0.45), smoothstep(0.72, 1.0, hot));
                float3 wall = lerp(float3(0.075, 0.055, 0.05), float3(0.42, 0.10, 0.03), _Heat * 0.8) * (0.7 + 0.6 * rough);
                float3 deep = lerp(wall, lava, deepOpen);

                col = lerp(col, deep, open);
                alpha = lerp(alpha, 1.0, open);
                return half4(col, alpha) * _Fade;
            }
            ENDHLSL
        }
    }
}
