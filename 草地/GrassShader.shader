Shader "Custom/GrassInstancedShadow"
{
    Properties
    {
        _BaseColor ("根部颜色", Color) = (0.35, 0.75, 0.25, 1)
        _TipColor  ("尖端颜色", Color) = (0.55, 0.9, 0.4, 1)
        _ColorRandomness ("颜色随机度", Range(0, 1)) = 0.15
        _GrassHeight ("草高度", Float) = 1.2
        _GrassWidth  ("草宽度", Float) = 0.15
        _AlphaClipThreshold ("Alpha裁剪阈值", Range(0, 1)) = 0.5
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "AlphaTest"
        }

        // ═══════════════════════════════════
        // Pass 0：Forward（颜色 + 接收阴影）
        // ═══════════════════════════════════
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            Cull Off
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 4.5

            // URP 核心
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _SHADOWS_SOFT
            #pragma multi_compile_fog

            #pragma vertex   GrassVertex
            #pragma fragment GrassFragment

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            // ── Compute Buffer 数据 ──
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
            float _GrassHeight;
            float _GrassWidth;
            float _ColorRandomness;

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                float4 _TipColor;
                float  _AlphaClipThreshold;
            CBUFFER_END

            // ── 用四元数旋转向量 ──
            float3 QuaternionRotate(float4 q, float3 v)
            {
                return v + 2.0 * cross(q.xyz, cross(q.xyz, v) + q.w * v);
            }

            // ── 顶点输入/输出 ──
            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
                float3 normalOS   : NORMAL;
                uint   instanceID : SV_InstanceID;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float3 positionWS : TEXCOORD1;   // 世界坐标（用于阴影采样）
                float  fade       : TEXCOORD2;
                float3 normalWS   : TEXCOORD3;
            };

            Varyings GrassVertex(Attributes input)
            {
                Varyings output;

                GrassBlade blade = _BladesBuffer[input.instanceID];

                float uvY = input.uv.y;
                float halfW = _GrassWidth + blade.width;
                float totalH = _GrassHeight + blade.height;

                // ★ 关键修改：用四元数旋转"上方向"，得到倾斜后的朝向
                float3 tiltedUp = QuaternionRotate(blade.quaternion, float3(0, 1, 0));

                // ★ 防止完全水平或反向（极端情况保护）
                float tiltAmount = length(float3(tiltedUp.x, 0, tiltedUp.z));
                tiltAmount = clamp(tiltAmount, 0.0, 0.99);   // 限制最大弯曲

                // 弯曲方向（水平面投影）
                float3 bendDirWS;
                if (tiltAmount > 0.001)
                    bendDirWS = normalize(float3(tiltedUp.x, 0, tiltedUp.z));
                else
                    bendDirWS = float3(1, 0, 0);

                // ★ 朝向旋转（blade.dir）
                float rad = blade.dir * 3.14159265 / 180.0;
                float3 faceRight = float3(cos(rad), 0, sin(rad));
                float3 faceNormal = float3(-sin(rad), 0, cos(rad));

                // ★ 构建顶点：沿倾斜方向生长
                float3 pivotWS = blade.position;
                float3 vertexWS = pivotWS
                    + tiltedUp * (uvY * totalH)                   // 高度沿倾斜方向
                    + faceRight * (input.positionOS.x * halfW * 2.0); // 宽度沿面朝方向

                // 近似法线
                float3 normalWS = normalize(cross(faceRight, tiltedUp));

                output.positionWS = vertexWS;
                output.positionCS = TransformWorldToHClip(vertexWS);
                output.uv = input.uv;
                output.fade = blade.fade;
                output.normalWS = normalWS;

                return output;
            }

            float4 GrassFragment(Varyings input) : SV_Target
            {
                // 根部 -> 尖端颜色渐变
                float t = input.uv.y;
                float4 col = lerp(_BaseColor, _TipColor, t);

                // 随机变暗
                col.rgb *= input.fade;

                // ═══════════════════════════════
                // ★ 关键：接收主灯光阴影
                // ═══════════════════════════════
                float4 shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                float shadowAtten = mainLight.shadowAttenuation;

                // Lambert 漫反射
                float3 N = normalize(input.normalWS);
                float3 L = normalize(mainLight.direction);
                float NdotL = saturate(dot(N, L)) * 0.5 + 0.5; // 半兰伯特，让背面不会全黑

                float3 ambient = float3(0.15, 0.2, 0.12);       // 简单环境光
                float3 litColor = col.rgb * mainLight.color * NdotL * shadowAtten + col.rgb * ambient;

                return float4(litColor, 1.0);
            }
            ENDHLSL
        }

        // ═══════════════════════════════════
        // Pass 1：Shadow Caster（投射阴影）
        // ═══════════════════════════════════
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            Cull Off
            ColorMask 0

            HLSLPROGRAM
            #pragma target 4.5

            #pragma vertex   ShadowVertex
            #pragma fragment ShadowFragment

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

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
            float _GrassHeight;
            float _GrassWidth;

            float3 QuaternionRotate(float4 q, float3 v)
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
            };

            Varyings ShadowVertex(Attributes input)
            {
                Varyings output;

                GrassBlade blade = _BladesBuffer[input.instanceID];

                float uvY = input.uv.y;
                float halfW = _GrassWidth + blade.width;
                float totalH = _GrassHeight + blade.height;

                float3 tiltedUp = QuaternionRotate(blade.quaternion, float3(0, 1, 0));

                float rad = blade.dir * 3.14159265 / 180.0;
                float3 faceRight = float3(cos(rad), 0, sin(rad));

                float3 vertexWS = blade.position
                    + tiltedUp * (uvY * totalH)
                    + faceRight * (input.positionOS.x * halfW * 2.0);

                output.positionCS = TransformWorldToHClip(vertexWS);
                return output;
            }

            float4 ShadowFragment(Varyings input) : SV_Target
            {
                return 0; // Shadow Caster 不需要输出颜色
            }
            ENDHLSL
        }
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}