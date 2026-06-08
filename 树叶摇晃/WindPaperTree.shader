Shader "Custom/WindPaperTree"
{
    Properties
    {
        [MainTexture] _BaseMap("Base Texture", 2D) = "white" {}
        [MainColor] _BaseColor("Base Color", Color) = (1, 1, 1, 1)
        _Cutoff("Alpha Cutoff", Range(0.0, 1.0)) = 0.5
        [Toggle(_ALPHATEST_ON)] _AlphaClip("Alpha Clipping", Float) = 0

        // ---- Wind - Local (改用注释代替 [Header]，避免可能的解析问题) ----
        _WindStrength("Wind Strength Multiplier", Range(0, 2)) = 1.0
        _WindBaseY("Wind Base Y (local)", Float) = 0.0
        _WindMaxY("Wind Max Y (local)", Float) = 5.0
        _WindPhaseScale("Phase Scale", Range(0.1, 5)) = 1.0
        _WindGustResponse("Gust Response", Range(0, 1)) = 0.3
        _WindMicroAmp("Micro Tremble Amp", Range(0, 0.5)) = 0.08
        _WindMicroFreq("Micro Tremble Freq", Range(1, 10)) = 4.5

        // ---- Rendering ----
        [Enum(Off,0,Front,1,Back,2)] _Cull("Cull Mode", Float) = 2   // 改用自定义枚举，避免依赖外部类型
        [Toggle] _ReceiveShadows("Receive Shadows", Float) = 1
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "TransparentCutout"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "AlphaTest"
            "IgnoreProjector" = "True"
        }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

        // ========== CBUFFER for SRP Batcher ==========
        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            half _Cutoff;
            half _WindStrength;
            float _WindBaseY;
            float _WindMaxY;
            half _WindPhaseScale;
            half _WindGustResponse;
            half _WindMicroAmp;
            half _WindMicroFreq;
            float _Cull;
        CBUFFER_END

        // ========== Global Wind (set via C# Shader.SetGlobal...) ==========
        float4 _GlobalWindParams;   // x = dirX, y = dirZ, z = strength, w = frequency
        float  _GlobalWindGust;     // gust factor 0~1

        // ========== Shared Wind Animation Function ==========
        void ApplyWindAnimation(inout float3 worldPos, float localY)
        {
            float2 windDir = normalize(_GlobalWindParams.xy);
            if (length(_GlobalWindParams.xy) < 0.0001)
                windDir = float2(1, 0);

            float heightRange = max(_WindMaxY - _WindBaseY, 0.001);
            float t = saturate((localY - _WindBaseY) / heightRange);
            float heightWeight = t * t * (3.0 - 2.0 * t);

            float globalStrength = _GlobalWindParams.z;
            float globalFreq     = _GlobalWindParams.w;
            float gust           = _GlobalWindGust;

            float effectiveStrength = _WindStrength * max(globalStrength, 0.001) * (1.0 + _WindGustResponse * gust);
            float effectiveFreq     = max(globalFreq, 0.3);

            float phase = dot(worldPos.xz, float2(0.37, 0.73)) * _WindPhaseScale;
            float timeScaled = _Time.y * effectiveFreq;
            float swing = sin(timeScaled + phase) * effectiveStrength * heightWeight;
            float micro = sin(timeScaled * _WindMicroFreq + phase * 2.17) * _WindMicroAmp * heightWeight;
            swing += micro;
            swing += sin(timeScaled * 2.3 + phase * 1.61) * effectiveStrength * heightWeight * 0.25;

            worldPos.xz += windDir * swing;
        }

        // ========== Structures ==========
        struct Attributes
        {
            float4 positionOS   : POSITION;
            float3 normalOS     : NORMAL;
            float2 uv           : TEXCOORD0;
            float4 color        : COLOR;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        struct VaryingsForward
        {
            float4 positionCS   : SV_POSITION;
            float2 uv           : TEXCOORD0;
            float3 positionWS   : TEXCOORD1;
            float3 normalWS     : TEXCOORD2;
            float4 shadowCoord  : TEXCOORD3;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        struct VaryingsShadow
        {
            float4 positionCS   : SV_POSITION;
            float2 uv           : TEXCOORD0;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };
        ENDHLSL

        // =====================================================
        // PASS 1: Forward (Main Lighting + Shadows Receive)
        // =====================================================
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            Cull [_Cull]
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex ForwardVert
            #pragma fragment ForwardFrag

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _SHADOWS_SOFT
            #pragma multi_compile _ _ALPHATEST_ON
            #pragma multi_compile_instancing

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            VaryingsForward ForwardVert(Attributes input)
            {
                VaryingsForward output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);

                float3 worldPos = TransformObjectToWorld(input.positionOS.xyz);
                ApplyWindAnimation(worldPos, input.positionOS.y);

                output.positionWS = worldPos;
                output.positionCS = TransformWorldToHClip(worldPos);
                output.normalWS   = TransformObjectToWorldNormal(input.normalOS);
                output.uv         = TRANSFORM_TEX(input.uv, _BaseMap);

                #if defined(_MAIN_LIGHT_SHADOWS) || defined(_MAIN_LIGHT_SHADOWS_CASCADE)
                    output.shadowCoord = TransformWorldToShadowCoord(worldPos);
                #else
                    output.shadowCoord = float4(0,0,0,0);
                #endif

                return output;
            }

            half4 ForwardFrag(VaryingsForward input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);

                half4 texColor = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                half4 color = texColor * _BaseColor;

                #if defined(_ALPHATEST_ON)
                    clip(color.a - _Cutoff);
                #endif

                float3 normalWS = normalize(input.normalWS);
                Light mainLight = GetMainLight();
                #if defined(_MAIN_LIGHT_SHADOWS) || defined(_MAIN_LIGHT_SHADOWS_CASCADE)
                    mainLight = GetMainLight(input.shadowCoord);
                #endif

                float NdotL = saturate(dot(normalWS, mainLight.direction));
                float halfLambert = NdotL * 0.5 + 0.5;
                half3 diffuse = mainLight.color * (halfLambert * 0.8 + 0.2) * mainLight.shadowAttenuation;
                half3 ambient = SampleSH(normalWS) * 0.6;
                half3 finalColor = color.rgb * (diffuse + ambient);

                return half4(finalColor, color.a);
            }
            ENDHLSL
        }

        // =====================================================
        // PASS 2: Shadow Caster (Project Shadows)
        // =====================================================
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag

            #pragma multi_compile _ _ALPHATEST_ON
            #pragma multi_compile_instancing

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            VaryingsShadow ShadowVert(Attributes input)
            {
                VaryingsShadow output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);

                float3 worldPos = TransformObjectToWorld(input.positionOS.xyz);
                ApplyWindAnimation(worldPos, input.positionOS.y);

                output.positionCS = TransformWorldToHClip(worldPos);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                return output;
            }

            half4 ShadowFrag(VaryingsShadow input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                #if defined(_ALPHATEST_ON)
                    half alpha = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a * _BaseColor.a;
                    clip(alpha - _Cutoff);
                #endif
                return 0;
            }
            ENDHLSL
        }

        // =====================================================
        // PASS 3: Depth Only
        // =====================================================
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask 0
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex DepthVert
            #pragma fragment DepthFrag

            #pragma multi_compile _ _ALPHATEST_ON
            #pragma multi_compile_instancing

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            VaryingsShadow DepthVert(Attributes input)
            {
                VaryingsShadow output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);

                float3 worldPos = TransformObjectToWorld(input.positionOS.xyz);
                ApplyWindAnimation(worldPos, input.positionOS.y);

                output.positionCS = TransformWorldToHClip(worldPos);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                return output;
            }

            half4 DepthFrag(VaryingsShadow input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                #if defined(_ALPHATEST_ON)
                    half alpha = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a * _BaseColor.a;
                    clip(alpha - _Cutoff);
                #endif
                return 0;
            }
            ENDHLSL
        }
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
    CustomEditor "UnityEditor.Rendering.Universal.ShaderGUI.LitShaderGUI"
}