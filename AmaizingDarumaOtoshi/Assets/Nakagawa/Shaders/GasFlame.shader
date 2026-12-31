// ガスの火(URP)。Stage18 お好み焼き屋の、鉄板の溝の下に並ぶ火
//  ・火1つが四角1枚。カメラの方を向き、火の形(しずく形)と色はここで計算する。ゆらぎも時間から作るので、スクリプトは要らない
//  ・メッシュは BackdropBuilder.Shops.cs の BuildGasFlames が作る
//      UV0 = 四角の中の位置(x は -1〜1、y は根元 0〜先 1)、UV1 = (幅の半分, 高さ, ゆらぎのずれ)
//    頂点は火の根元からの位置(x * 幅, y * 高さ)に置いてあるので、引くと根元の位置に戻る
Shader "Nakagawa/GasFlame"
{
    Properties
    {
        [HDR] _BaseColor("外側の炎の色", Color) = (0.1, 0.32, 1.0, 1)
        [HDR] _CoreColor("内側の炎の色", Color) = (0.55, 0.9, 1.0, 1)
        _Core("内側の炎の強さ", Range(0.0, 1.0)) = 1.0
        _Flicker("ゆらぎの大きさ", Range(0.0, 1.0)) = 0.35
        _Speed("ゆらぎの速さ", Float) = 1.0
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent-70" "IgnoreProjector" = "True" }

        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha One
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half4 _CoreColor;
                half _Core;
                half _Flicker;
                float _Speed;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                float3 flame : TEXCOORD1;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 uv : TEXCOORD0; // z = ゆらぎのずれ
            };

            Varyings Vert(Attributes input)
            {
                Varyings o;
                float halfWidth = input.flame.x, height = input.flame.y, phase = input.flame.z;
                float3 baseWS = TransformObjectToWorld(input.positionOS.xyz - float3(input.uv.x * halfWidth, input.uv.y * height, 0.0));
                float3 upWS = TransformObjectToWorldDir(float3(0.0, 1.0, 0.0), false);
                float scale = max(length(upWS), 1e-5);

                // 上から見下ろしてもつぶれないよう、火の上の向きを画面の上へ少し寄せる
                float3 viewDir = GetWorldSpaceNormalizeViewDir(baseWS);
                float3 up = normalize(lerp(upWS / scale, UNITY_MATRIX_V[1].xyz, 0.45));
                float3 right = normalize(cross(up, viewDir));

                float t = _Time.y * _Speed;
                float wave = 0.6 * sin(t * 9.0 + phase * 6.2832) + 0.4 * sin(t * 17.0 + phase * 31.0);
                float sway = sin(t * 6.0 + phase * 19.0) * input.uv.y * input.uv.y * halfWidth * _Flicker;
                height *= 1.0 + wave * 0.5 * _Flicker;

                float3 positionWS = baseWS + (right * (input.uv.x * halfWidth + sway) + up * (input.uv.y * height)) * scale;
                o.positionCS = TransformWorldToHClip(positionWS);
                o.uv = float3(input.uv, phase);
                return o;
            }

            // しずく形の内側ほど 1 に近い値。根元は丸く、先はとがる
            half Drop(float x, float y)
            {
                float halfWidth = sqrt(saturate(y * 5.0)) * pow(saturate(1.0 - y), 1.15);
                return saturate(1.0 - abs(x) / max(halfWidth, 1e-3));
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float x = input.uv.x, y = input.uv.y;
                // 先へ行くほど、輪郭が細かくゆれる
                x += sin(y * 9.0 - _Time.y * _Speed * 14.0 + input.uv.z * 40.0) * 0.12 * y * _Flicker;

                half body = smoothstep(0.0, 1.0, Drop(x, y)) * (1.0 - 0.7 * y);
                // 内側の炎は根元に短く。先へ行くほど外側の色に溶ける
                half core = smoothstep(0.0, 1.0, Drop(x * 1.7, saturate(y * 1.7))) * saturate(1.0 - y * 1.8) * _Core;
                half3 color = lerp(_BaseColor.rgb, _CoreColor.rgb, core);
                half alpha = saturate(body * _BaseColor.a + core * 0.2);
                return half4(color, alpha);
            }
            ENDHLSL
        }
    }

    FallBack Off
}
