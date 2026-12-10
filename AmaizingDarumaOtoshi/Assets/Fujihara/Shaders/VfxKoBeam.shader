// 撃墜（吹っ飛び）の光の柱・光の尾のシェーダー。画像を使わず、その場で形を作る。
//  ・ふちは炎のようにゆらゆら波打ちながら流れ、中には光の筋が根元から先へ流れる
//  ・真ん中に白い芯、まわりに _Color の光、いちばん外に黒いふち（_OutlineColor）
//  ・「乗算済みアルファ」で描くので、1枚で「光を足す所」と「黒く塗る所」を両方出せる（光の所も少しだけ下を暗くして、色を濃く見せる）
//  UV：x = 太さの向き（0〜1）、y = 長さの向き（0 が根元・明るい）。_UVSwap = 1 なら入れかえる（TrailRenderer 用）
//  _T：時間（スクリプトから実時間を渡す。スロー中も同じ速さで流れるように）
Shader "Fujihara/VfxKoBeam"
{
    Properties
    {
        _Color ("光の色", Color) = (1, 0.3, 0.1, 1)
        _CoreColor ("芯の色", Color) = (1, 0.97, 0.85, 1)
        _OutlineColor ("黒いふちの色 (a = 濃さ)", Color) = (0.03, 0.02, 0.04, 0.95)
        _Intensity ("明るさ（1 より大きいとブルームでにじむ）", Float) = 2
        _Fade ("全体の濃さ", Range(0, 1)) = 1
        _T ("時間", Float) = 0
        _Seed ("ゆらぎの種", Float) = 0
        _Speed ("流れる速さ", Float) = 1
        _UVSwap ("UV を入れかえる", Float) = 0
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest ("ZTest (Always なら物に隠れない)", Float) = 8
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Name "KoBeam"
            Blend One OneMinusSrcAlpha
            ZWrite Off
            ZTest [_ZTest]
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half4 _CoreColor;
                half4 _OutlineColor;
                half _Intensity;
                half _Fade;
                float _T;
                float _Seed;
                float _Speed;
                float _UVSwap;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; half4 color : COLOR; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; half4 color : COLOR; };

            Varyings vert(Attributes input)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                o.uv = input.uv;
                o.color = input.color;
                return o;
            }

            float Hash(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            // なめらかな乱数（0〜1）
            float Noise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = Hash(i);
                float b = Hash(i + float2(1, 0));
                float c = Hash(i + float2(0, 1));
                float d = Hash(i + float2(1, 1));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            half4 frag(Varyings i) : SV_Target
            {
                float2 uv = _UVSwap > 0.5 ? i.uv.yx : i.uv;
                float t = _T * _Speed;
                float across = abs(uv.x * 2.0 - 1.0);
                float y = saturate(uv.y);

                // ふち：根元が太く先へ細る。炎のように波打ちながら先へ流れる（2つの細かさの揺れを重ねる）
                float wob = Noise(float2(y * 7.0 - t * 9.0, _Seed)) * 0.6 + Noise(float2(y * 19.0 - t * 17.0, _Seed + 7.0)) * 0.4;
                // （黒いふちが板からはみ出さないよう、いちばん太い所でも板の幅の 7 割くらいにする）
                float w = pow(1.0 - y, 0.55) * (0.62 + 0.5 * wob) * 0.68;

                // 中を流れる光の筋（太さの向きに細かく、長さの向きに長く伸びた乱数）
                float streak = Noise(float2(uv.x * 16.0 + _Seed * 3.0, y * 2.5 - t * 11.0));
                streak = 0.45 + 1.1 * streak * streak;

                float halo = smoothstep(w, w * 0.4, across);
                float core = smoothstep(w * 0.36, w * 0.1, across) * smoothstep(1.0, 0.25, y);
                float outline = smoothstep(w * 1.3 + 0.03, w * 1.02 + 0.01, across);
                float rootGlow = exp(-y * 5.0);

                half3 col = _Color.rgb * halo * streak * (1.0 + rootGlow * 1.5)
                          + _CoreColor.rgb * core * (1.2 + rootGlow * 2.0);
                col *= _Intensity;
                // 黒いふち（光の外側だけ）
                half dark = outline * (1.0 - halo) * _OutlineColor.a;
                col += _OutlineColor.rgb * dark;
                // 光の所も少しだけ下を暗くして、背景が明るくても色が濃く見えるようにする
                half a = saturate(dark + halo * 0.35);

                half fade = _Fade * i.color.a;
                return half4(col * fade, a * fade);
            }
            ENDHLSL
        }
    }
}
