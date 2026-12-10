// 撃墜（吹っ飛び）の、放射状にとがったトゲが飛び出す「バースト」のシェーダー。画像を使わず、その場で形を作る。
//  ・トゲの長さは角度ごとにばらばらで、とがった先まで黒いふちが付く。トゲのギザギザは時間でうごめく
//  ・真ん中は白い芯（_CoreColor）、トゲは _Color、中を外向きに光の筋が流れる
//  ・「乗算済みアルファ」で描く（光を足す所と、黒く塗る所を1枚で出す）
//  _Grow：大きさ（0〜1。板の半分の大きさに対する割合）、_T：時間（スクリプトから実時間を渡す）
Shader "Fujihara/VfxKoBurst"
{
    Properties
    {
        _Color ("トゲの色", Color) = (1, 0.3, 0.1, 1)
        _CoreColor ("芯の色", Color) = (1, 0.97, 0.85, 1)
        _OutlineColor ("黒いふちの色 (a = 濃さ)", Color) = (0.03, 0.02, 0.04, 0.95)
        _Intensity ("明るさ", Float) = 2
        _Fade ("全体の濃さ", Range(0, 1)) = 1
        _Grow ("大きさ", Range(0, 1)) = 1
        _Spikes ("トゲの数", Float) = 18
        _T ("時間", Float) = 0
        _Seed ("ゆらぎの種", Float) = 0
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest ("ZTest (Always なら物に隠れない)", Float) = 8
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Name "KoBurst"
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
                float _Grow;
                float _Spikes;
                float _T;
                float _Seed;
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

            float Hash1(float n) { return frac(sin(n * 127.1 + _Seed * 311.7) * 43758.5453); }

            float Hash2(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float Noise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(Hash2(i), Hash2(i + float2(1, 0)), f.x), lerp(Hash2(i + float2(0, 1)), Hash2(i + float2(1, 1)), f.x), f.y);
            }

            // 角度 a（0〜1）でのトゲの外側の半径（0〜1）。トゲごとに長さがちがい、先がとがる
            float SpikeRadius(float a, float n, float t)
            {
                float x = a * n;
                float idx = floor(x);
                float f = frac(x);
                float len = Hash1(fmod(idx, n));
                len = 0.45 + 0.55 * len * len;
                // トゲの長さが時間で少し伸び縮みする
                len *= 0.88 + 0.12 * sin(t * 30.0 + idx * 2.3);
                float tri = 1.0 - abs(f * 2.0 - 1.0);   // トゲの真ん中で 1、境目で 0
                return lerp(0.32, len, pow(tri, 2.2));
            }

            half4 frag(Varyings i) : SV_Target
            {
                float2 p = i.uv * 2.0 - 1.0;
                float r = length(p);
                float a = atan2(p.y, p.x) / (2.0 * PI) + 0.5;
                float n = max(3.0, floor(_Spikes));
                float g = max(0.001, _Grow);

                float R = SpikeRadius(a, n, _T) * g;
                float inside = smoothstep(R, R - 0.03, r);
                float outline = smoothstep(R + 0.07 * g + 0.01, R + 0.025 * g, r);
                // 白い芯は小さめにして、トゲの色（プレイヤーの色）を濃く見せる
                float core = smoothstep(0.24 * g, 0.06 * g, r);

                // トゲの中を外向きに流れる光の筋
                float streak = Noise(float2(a * 80.0, r * 4.0 - _T * 9.0));
                streak = 0.5 + 1.0 * streak * streak;

                half3 col = _Color.rgb * inside * streak + _CoreColor.rgb * core;
                col *= _Intensity;
                half dark = outline * (1.0 - inside) * _OutlineColor.a;
                col += _OutlineColor.rgb * dark;
                // トゲの中は下を半分くらい暗くして、明るい床の上でも色が濃く見えるようにする
                half alpha = saturate(dark + inside * 0.55);

                half fade = _Fade * i.color.a;
                return half4(col * fade, alpha * fade);
            }
            ENDHLSL
        }
    }
}
