// 物の大きさ(m)に合わせて模様と凹凸を貼る不透明のシェーダー(URP)。木・布・鉄板・じゅうたんなどに使う
//  ・UV を使わず、3方向から模様を貼って混ぜる。引き伸ばした箱や円柱でも、模様の大きさが変わらない
//  ・_World = 0: 物の向きに合わせる(回る物でも模様が一緒に回る) / 1: ワールド座標で貼る(分かれた床どうしで模様がつながる)
//  ・_Grain = 1: 模様の横(U)の向きを、面の長い方に合わせる(木目が板の長い向きに流れる)
//  ・_Sheen: 浅い角度で見たときに明るくなる色(布・じゅうたんの毛羽)
Shader "Nakagawa/SurfaceDetail"
{
    Properties
    {
        [MainColor] _BaseColor("色", Color) = (1, 1, 1, 1)
        [MainTexture] _BaseMap("模様(色に掛ける)", 2D) = "white" {}
        [Normal] _BumpMap("凹凸", 2D) = "bump" {}
        _BumpScale("凹凸の強さ", Range(0.0, 3.0)) = 1
        _Scale("模様1枚の大きさ(m)", Float) = 8
        _Gain("模様の明るさの倍率", Range(0.0, 4.0)) = 1
        _Smoothness("つや", Range(0.0, 1.0)) = 0.3
        _SmoothnessVariation("模様の暗い所のつやを落とす割合", Range(0.0, 1.0)) = 0
        _Metallic("金属", Range(0.0, 1.0)) = 0
        _Sheen("毛羽の色", Color) = (0, 0, 0, 1)
        _World("ワールド座標で貼る", Range(0.0, 1.0)) = 0
        _Grain("長い方に模様を流す", Range(0.0, 1.0)) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            half _BumpScale;
            float _Scale;
            half _Gain;
            half _Smoothness;
            half _SmoothnessVariation;
            half _Metallic;
            half4 _Sheen;
            half _World;
            half _Grain;
        CBUFFER_END
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap);
            SAMPLER(sampler_BumpMap);

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float3 positionP : TEXCOORD2;   // 模様を貼る座標(m)
                float3 normalP : TEXCOORD3;     // 模様を貼る座標での法線
                float fogCoord : TEXCOORD4;
            };

            // 物の拡大率(各軸)
            float3 ObjectScale()
            {
                float4x4 m = UNITY_MATRIX_M;
                return max(float3(length(m._m00_m10_m20), length(m._m01_m11_m21), length(m._m02_m12_m22)), 0.00001);
            }

            Varyings Vert(Attributes input)
            {
                Varyings output;
                float3 scale = ObjectScale();
                output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                bool world = _World > 0.5;
                output.positionP = world ? output.positionWS : input.positionOS.xyz * scale;
                output.normalP = world ? output.normalWS : normalize(input.normalOS / scale);
                output.fogCoord = ComputeFogFactor(output.positionCS.z);
                return output;
            }

            // 1方向から貼る。a・b は面の横と縦の軸。色は w を掛けて足し、凹凸は法線のずれとして足す
            void SamplePlane(float3 p, float3 a, float3 b, half w, inout half3 color, inout float3 offset)
            {
                if (w < 0.01) return;
                float2 uv = float2(dot(p, a), dot(p, b)) / max(_Scale, 0.01);
                color += SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv).rgb * w;
                half3 t = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, uv), _BumpScale);
                offset += (a * t.x + b * t.y) * w;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 n = normalize(input.normalP);
                float3 w = pow(abs(n), 6.0);
                w /= max(w.x + w.y + w.z, 0.0001);

                bool world = _World > 0.5;
                float3 scale = ObjectScale();
                float3 X = float3(1, 0, 0), Y = float3(0, 1, 0), Z = float3(0, 0, 1);
                bool grain = _Grain > 0.5 && !world;
                bool zx = grain && scale.z > scale.x, yx = grain && scale.y > scale.x, yz = grain && scale.y > scale.z;
                half3 pattern = 0;
                float3 offset = 0;
                SamplePlane(input.positionP, zx ? Z : X, zx ? X : Z, w.y, pattern, offset);
                SamplePlane(input.positionP, yx ? Y : X, yx ? X : Y, w.z, pattern, offset);
                SamplePlane(input.positionP, yz ? Y : Z, yz ? Z : Y, w.x, pattern, offset);

                // 模様の座標での法線を、ワールドの向きに直す
                float3 bent = n + offset;
                float4x4 m = UNITY_MATRIX_M;
                float3 normalWS = world ? bent : mul((float3x3)m, bent / scale);
                normalWS = normalize(normalWS);
                float3 viewWS = GetWorldSpaceNormalizeViewDir(input.positionWS);

                InputData inputData = (InputData)0;
                inputData.positionWS = input.positionWS;
                inputData.positionCS = input.positionCS;
                inputData.normalWS = normalWS;
                inputData.viewDirectionWS = viewWS;
                inputData.shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                inputData.fogCoord = input.fogCoord;
                inputData.bakedGI = SampleSH(normalWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                inputData.shadowMask = half4(1, 1, 1, 1);

                half lum = saturate(dot(pattern, half3(0.3, 0.6, 0.1)) * _Gain);
                half rim = pow(1.0 - saturate(dot(normalWS, viewWS)), 3.0);

                SurfaceData surface = (SurfaceData)0;
                surface.albedo = saturate(_BaseColor.rgb * pattern * _Gain + _Sheen.rgb * rim);
                surface.metallic = _Metallic;
                surface.smoothness = _Smoothness * lerp(1.0, lum, _SmoothnessVariation);
                surface.occlusion = 1.0;
                surface.alpha = 1.0;
                surface.normalTS = half3(0, 0, 1);

                half4 color = UniversalFragmentPBR(inputData, surface);
                color.rgb = MixFog(color.rgb, inputData.fogCoord);
                color.a = 1.0;
                return color;
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            float4 Vert(Attributes input) : SV_POSITION
            {
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);
            #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
                float3 lightDirection = normalize(_LightPosition - positionWS);
            #else
                float3 lightDirection = _LightDirection;
            #endif
                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirection));
            #if UNITY_REVERSED_Z
                positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
            #else
                positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
            #endif
                return positionCS;
            }

            half4 Frag() : SV_Target
            {
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            float4 Vert(float4 positionOS : POSITION) : SV_POSITION
            {
                return TransformObjectToHClip(positionOS.xyz);
            }

            half Frag(float4 positionCS : SV_POSITION) : SV_Target
            {
                return positionCS.z;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                return half4(NormalizeNormalPerPixel(input.normalWS), 0.0);
            }
            ENDHLSL
        }
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
