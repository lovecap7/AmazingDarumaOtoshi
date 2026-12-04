// だるま新聞の写真欄用 UI シェーダー。
// 墨色(#161311)と生成り(#F4E9CF)の2色調・高コントラスト・細め弱めのハーフトーン・周辺暗化ぼかしを行う。
Shader "Yurube/NewspaperPhoto"
{
    Properties
    {
        [PerRendererData] _MainTex ("Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1, 1, 1, 1)
        _ApplyFilter ("Apply Newspaper Filter", Float) = 1.0
        _BlackPoint ("Black Point", Range(0, 0.45)) = 0.12
        _WhitePoint ("White Point", Range(0.55, 1.0)) = 0.86
        _Contrast ("Contrast", Float) = 1.85
        _Brightness ("Brightness", Float) = 0.0
        _HalftoneFreq ("Halftone Frequency", Float) = 190.0
        _HalftoneStrength ("Halftone Strength", Range(0, 1)) = 0.20
        _GrainStrength ("Grain Strength", Range(0, 0.35)) = 0.05
        _VignetteStrength ("Vignette Strength", Range(0, 1)) = 0.48
        _VignetteRadius ("Vignette Radius", Range(0.2, 1.2)) = 0.64
        _DarkInk ("Dark Ink", Color) = (0.086, 0.075, 0.067, 1)
        _PaperTone ("Paper Tone", Color) = (0.955, 0.905, 0.785, 1)
        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
            "PreviewType" = "Plane"
            "CanUseSpriteAtlas" = "True"
            "RenderPipeline" = "UniversalPipeline"
        }

        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            Name "NewspaperPhoto"

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            float4 _MainTex_ST;
            float4 _MainTex_TexelSize;
            float4 _ClipRect;
            float _UIMaskSoftnessX;
            float _UIMaskSoftnessY;
            half4 _Color;
            float _ApplyFilter;
            float _BlackPoint;
            float _WhitePoint;
            float _Contrast;
            float _Brightness;
            float _HalftoneFreq;
            float _HalftoneStrength;
            float _GrainStrength;
            float _VignetteStrength;
            float _VignetteRadius;
            half4 _DarkInk;
            half4 _PaperTone;

            struct Attributes
            {
                float4 positionOS : POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
                float4 maskPos : TEXCOORD1;
            };

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            Varyings vert(Attributes input)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                o.uv = TRANSFORM_TEX(input.uv, _MainTex);
                o.color = input.color * _Color;
                o.maskPos = input.positionOS;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half4 src = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);
                half alpha = src.a * i.color.a;

                #ifdef UNITY_UI_CLIP_RECT
                float2 clipFactor = step(_ClipRect.xy, i.maskPos.xy) * step(i.maskPos.xy, _ClipRect.zw);
                alpha *= clipFactor.x * clipFactor.y;
                if (alpha <= 0.001) discard;
                #endif

                if (_ApplyFilter < 0.5)
                {
                    return half4(src.rgb * i.color.rgb, alpha);
                }

                // 周辺を軽くぼかしつつ暗く落として中央被写体を分離する
                float2 centered = i.uv * 2.0 - 1.0;
                float vigDist = length(centered * float2(0.85, 1.05));
                float vig = smoothstep(_VignetteRadius, _VignetteRadius + 0.65, vigDist);

                float2 blurStep = _MainTex_TexelSize.xy * (1.2 + vig * 3.2);
                half3 blurCol =
                    (SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv + float2(blurStep.x, 0.0)).rgb +
                     SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv - float2(blurStep.x, 0.0)).rgb +
                     SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv + float2(0.0, blurStep.y)).rgb +
                     SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv - float2(0.0, blurStep.y)).rgb) * 0.25;
                half3 mixed = lerp(src.rgb, blurCol, vig * 0.68);

                // 知覚輝度補正＋ブラックポイント引き上げ＋高コントラスト S カーブ
                float lum = pow(max(0.0, dot(mixed, float3(0.299, 0.587, 0.114))), 0.68);
                lum = saturate((lum - _BlackPoint) / max(0.05, _WhitePoint - _BlackPoint));
                float contrasted = saturate((lum - 0.5) * _Contrast + 0.5 + _Brightness);
                contrasted = lerp(contrasted, smoothstep(0.04, 0.96, contrasted), 0.45);
                contrasted *= (1.0 - vig * _VignetteStrength);

                // 黒潰れ帯は完全な墨色(0.0)を保ちつつ、中間調のみ細かく控えめな45度網点を入れる
                float aspect = (_MainTex_TexelSize.w > 0.0 && _MainTex_TexelSize.z > 0.0)
                    ? (_MainTex_TexelSize.z / _MainTex_TexelSize.w)
                    : 1.7;
                float2 st = float2(i.uv.x * aspect, i.uv.y) * _HalftoneFreq;
                float2 rotSt = float2(0.7071 * (st.x - st.y), 0.7071 * (st.x + st.y));
                float2 cell = frac(rotSt) - 0.5;
                float dist = length(cell) * 1.4142;
                float dotPattern = 1.0 - smoothstep(contrasted - 0.18, contrasted + 0.18, dist);
                float htMask = smoothstep(0.05, 0.22, contrasted) * (1.0 - smoothstep(0.84, 0.98, contrasted));
                float tone = lerp(contrasted, dotPattern, _HalftoneStrength * htMask);

                // 紙の繊細な粒状ノイズ
                float grain = (Hash21(floor(i.uv * float2(640.0, 380.0))) - 0.5) * _GrainStrength * (0.25 + 0.75 * contrasted);
                tone = saturate(tone + grain);

                // 墨色と生成りの2色調へマッピング
                half3 printed = lerp(_DarkInk.rgb, _PaperTone.rgb, tone);
                return half4(printed * i.color.rgb, alpha);
            }
            ENDHLSL
        }
    }
}
