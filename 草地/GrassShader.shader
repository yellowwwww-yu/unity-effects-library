Shader "Custom/GrassInstancedOptimized"
{
    Properties
    {
        _BaseColor ("Base Color", Color) = (0.35, 0.75, 0.25, 1)
        _TipColor  ("Tip Color", Color) = (0.55, 0.9, 0.4, 1)
        _GrassHeight ("Grass Height", Float) = 1.2
        _GrassWidth  ("Grass Width", Float) = 0.15
        _ColorRandomness ("Color Randomness", Range(0,1)) = 0.15
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            Cull Off
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 4.5
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _SHADOWS_SOFT
            #pragma multi_compile_fog

            #pragma vertex GrassVertex
            #pragma fragment GrassFragment

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            struct GrassBlade
            {
                float3 position;
                float  height;
                float  width;
                float  dir;
                float  fade;
                float  pad0;
                float4 quaternion;
            };

            StructuredBuffer<GrassBlade> _BladesBuffer;
            StructuredBuffer<uint> _VisibleIndices;

            float _GrassHeight;
            float _GrassWidth;
            float _ColorRandomness;

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                float4 _TipColor;
            CBUFFER_END

            float3 QuatRotate(float4 q, float3 v)
            {
                return v + 2.0 * cross(q.xyz, cross(q.xyz, v) + q.w * v);
            }

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
                uint   instanceID : SV_InstanceID;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float  fade       : TEXCOORD2;
                float3 normalWS   : TEXCOORD3;
                float  regionShift : TEXCOORD4;   // ★ 区域颜色偏移
            };

            Varyings GrassVertex(Attributes input)
            {
                Varyings output;

                uint visibleIndex = _VisibleIndices[input.instanceID];
                GrassBlade blade = _BladesBuffer[visibleIndex];

                float uvY = input.uv.y;
                float halfW = _GrassWidth + blade.width;
                float totalH = _GrassHeight + blade.height;

                float3 tiltedUp = QuatRotate(blade.quaternion, float3(0, 1, 0));

                float rad = blade.dir * 3.14159265 / 180.0;
                float3 faceRight = float3(cos(rad), 0, sin(rad));
                float3 normalWS = normalize(cross(faceRight, tiltedUp));

                float3 vertexWS = blade.position
                                + tiltedUp * (uvY * totalH)
                                + faceRight * (input.positionOS.x * halfW * 2.0);

                output.positionWS = vertexWS;
                output.positionCS = TransformWorldToHClip(vertexWS);
                output.uv = input.uv;
                output.fade = blade.fade;
                output.normalWS = normalWS;
                output.regionShift = blade.pad0;   // ★ 传递区域颜色偏移
                return output;
            }

            float4 GrassFragment(Varyings input) : SV_Target
            {
                float t = input.uv.y;
                float4 col = lerp(_BaseColor, _TipColor, t);

                // ── 区域颜色偏移 ──
                float regionShift = input.regionShift;
                // 正 → 偏黄/亮，负 → 偏深/冷
                float3 warmShift = float3(0.12, 0.04, -0.08) * regionShift;
                float3 coolShift = float3(-0.04, 0.06, 0.04) * (-regionShift);
                col.rgb += warmShift + coolShift;
                col.rgb = saturate(col.rgb);

                col.rgb *= input.fade;

                float4 shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                float shadowAtten = mainLight.shadowAttenuation;

                float3 N = normalize(input.normalWS);
                float3 L = normalize(mainLight.direction);
                float NdotL = saturate(dot(N, L)) * 0.5 + 0.5;

                float3 ambient = float3(0.15, 0.2, 0.12);
                float3 litColor = col.rgb * mainLight.color * NdotL * shadowAtten + col.rgb * ambient;

                return float4(litColor, 1.0);
            }
            ENDHLSL
        }
    }
}