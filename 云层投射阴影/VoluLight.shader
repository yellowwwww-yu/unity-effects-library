Shader "PostProcess/CloudShadow"
{
    Properties
    {
        // ── 云层形态 ──────────────────────
        [Header(Cloud Shape)]
        _CloudScale ("云层缩放 (Cloud Scale)", Range(1.0, 15.0)) = 4.5
        _CloudDensity ("云层密度阈值 (Cloud Density)", Range(0.0, 0.9)) = 0.46
        _CloudSharpness ("云层边缘锐度 (Cloud Sharpness)", Range(0.5, 10.0)) = 3.8
        _CloudDetail ("云层细节层数 (Detail)", Range(1, 4)) = 3

        // ── 云层移动 ──────────────────────
        [Header(Movement)]
        _MoveDirection ("移动方向(世界XZ) (Move Direction)", Vector) = (0.4, 0, 0.25, 0)
        _MoveSpeed ("移动速度(米/秒) (Move Speed)", Range(0.0, 10.0)) = 3.5

        // ── 阴影投射 ──────────────────────
        [Header(Shadow Casting)]
        [Toggle(_USE_MAIN_LIGHT)] _UseMainLight ("使用主光源方向 (Use Main Light)", Float) = 1
        _SunDirection ("手动太阳方向(指向太阳) (Sun Direction)", Vector) = (0.4, 0.8, 0.3, 0)
        _CloudHeight ("云层高度(世界Y) (Cloud Height)", Range(10.0, 500.0)) = 120.0
        _ShadowIntensity ("阴影强度 (Shadow Intensity)", Range(0.0, 1.0)) = 0.82
        _ShadowBandCount ("分阶数量 (Band Count)", Range(1, 6)) = 3
        _ShadowBandSmooth ("分阶平滑度 (Band Smoothness)", Range(0.0, 0.5)) = 0.06

        // ── 体积光(丁达尔光束) ───────────
        [Header(God Rays)]
        _GodRayIntensity ("体积光强度 (GodRay Intensity)", Range(0.0, 6.0)) = 3.2
        _GodRaySamples ("体积光采样数 (Samples)", Range(4, 32)) = 18
        _GodRayStepCount ("光束追踪长度 (Step Count)", Range(4, 64)) = 28
        _GodRayDecay ("光束衰减 (Decay)", Range(0.1, 5.0)) = 1.5
        _GodRayColor ("体积光颜色 (Color)", Color) = (1.0, 0.94, 0.8, 1.0)
        _GodRayEdgeBoost ("光束边缘增强 (Edge Boost)", Range(0.0, 1.0)) = 0.95
        _GodRayExposure ("光束曝光度 (Exposure)", Range(0.5, 4.0)) = 1.8

        // ── 其他 ──────────────────────────
        [Header(Other)]
        [Toggle(_ENABLE_DEPTH_FADE_ON)] _EnableDepthFade ("启用深度衰减 (Depth Fade)", Float) = 1
        _DepthFadeDistance ("深度衰减距离 (Fade Distance)", Range(10.0, 300.0)) = 140.0
    }

    SubShader
    {
        Cull Off
        ZWrite Off
        ZTest Always

        Pass
        {
            Name "CloudShadowPass"

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #pragma multi_compile_local _ _ENABLE_DEPTH_FADE_ON
            #pragma multi_compile_local _ _USE_MAIN_LIGHT

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            // ── 纹理 ────────────────────────
            TEXTURE2D_X(_BlitTexture);
            SAMPLER(sampler_BlitTexture);

            // ── 材质参数 ────────────────────
            float  _CloudScale;
            float  _CloudDensity;
            float  _CloudSharpness;
            float  _CloudDetail;

            float3 _MoveDirection;
            float  _MoveSpeed;

            float  _UseMainLight;
            float3 _SunDirection;
            float  _CloudHeight;
            float  _ShadowIntensity;
            float  _ShadowBandCount;
            float  _ShadowBandSmooth;

            float  _GodRayIntensity;
            float  _GodRaySamples;
            float  _GodRayStepCount;
            float  _GodRayDecay;
            half4  _GodRayColor;
            float  _GodRayEdgeBoost;
            float  _GodRayExposure;

            float  _EnableDepthFade;
            float  _DepthFadeDistance;

            // ── 结构体 ──────────────────────
            struct Attributes
            {
                uint vertexID : SV_VertexID;
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv          : TEXCOORD0;
            };

            // ── 获取太阳方向（指向太阳） ──
            float3 getSunDirection()
            {
                #if defined(_USE_MAIN_LIGHT)
                    Light mainLight = GetMainLight();
                    if (length(mainLight.direction) > 0.001 && mainLight.direction.y > 0.0001)
                        return normalize(mainLight.direction);
                #endif
                float3 dir = normalize(_SunDirection);
                if (dir.y <= 0.001) dir = float3(0.0, 1.0, 0.0);
                return dir;
            }

            // ── 计算太阳在屏幕空间的位置 ──
            float2 getSunScreenPos()
            {
                float3 sunDir = getSunDirection();
                float3 cameraWorldPos = _WorldSpaceCameraPos;
                // 从相机位置沿太阳方向延伸1000米，投影到屏幕
                float3 sunWorldPos = cameraWorldPos + sunDir * 1000.0;
                float4 sunClipPos = mul(UNITY_MATRIX_VP, float4(sunWorldPos, 1.0));
                // 透视除法 + NDC → UV
                float2 sunScreen = (sunClipPos.xy / max(sunClipPos.w, 0.0001)) * 0.5 + 0.5;
                return sunScreen;
            }

            // ── 简单噪声函数 ────────────────
            float hash2D(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }

            float valueNoise(float2 uv)
            {
                float2 i = floor(uv);
                float2 f = frac(uv);
                f = f * f * (3.0 - 2.0 * f);
                float a = hash2D(i);
                float b = hash2D(i + float2(1, 0));
                float c = hash2D(i + float2(0, 1));
                float d = hash2D(i + float2(1, 1));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            float fbm(float2 uv)
            {
                float value = 0.0;
                float amplitude = 1.0;
                float frequency = 1.0;
                float maxValue = 0.0;
                int octaves = (int)clamp(_CloudDetail, 1, 4);

                for (int i = 0; i < octaves; i++)
                {
                    value += amplitude * valueNoise(uv * frequency);
                    maxValue += amplitude;
                    frequency *= 2.4;
                    amplitude *= 0.48;
                }
                return value / maxValue;
            }

            // ── 云层密度采样（世界空间XZ） ──
            float sampleCloudDensity(float2 worldXZ, bool useFast)
            {
                float2 moveOffset = _MoveDirection.xz * _Time.y * _MoveSpeed;
                float2 cloudUV = worldXZ * _CloudScale * 0.01 + moveOffset;

                if (useFast)
                    return fbm(cloudUV * 0.65);
                else
                    return fbm(cloudUV);
            }

            // ── 计算世界坐标点的阴影值 ──────
            float computeShadowAtWorldPos(float3 worldPos, bool useFast)
            {
                if (worldPos.y >= _CloudHeight)
                    return 0.0;

                float3 sunDir = getSunDirection();
                if (sunDir.y <= 0.0001)
                    return 0.0;

                float distToCloud = (_CloudHeight - worldPos.y) / sunDir.y;
                float2 cloudXZ = worldPos.xz + sunDir.xz * distToCloud;

                float density = sampleCloudDensity(cloudXZ, useFast);
                float shadow = saturate((density - _CloudDensity) * _CloudSharpness + 0.5);
                shadow = smoothstep(0.2, 0.8, shadow);
                return shadow;
            }

            // ── 阴影分阶 ────────────────────
            float applyShadowBanding(float shadow)
            {
                if (_ShadowBandCount <= 1.0)
                    return shadow;

                float count = _ShadowBandCount;
                float banded = floor(shadow * count) / max(count - 1.0, 1.0);
                float frac = shadow * count - floor(shadow * count);
                float smoothTrans = smoothstep(0.0, _ShadowBandSmooth, frac);
                banded = (floor(shadow * count) + smoothTrans) / max(count - 1.0, 1.0);
                return saturate(banded);
            }

            // ── 体积光采样（Ray Marching 朝向太阳） ──
            // 返回值：0=完全遮挡，1=完全透光（可理解为该点的“光束数量”）
            float computeGodRays(float2 uv, float3 worldPos, float2 sunScreenPos)
            {
                // 从当前像素指向太阳屏幕位置的方向
                float2 toSun = sunScreenPos - uv;
                float distToSun = length(toSun);
                if (distToSun < 0.0001) return 1.0; // 已在太阳位置，完全透光

                float2 rayDir = toSun / distToSun;

                int samples = (int)clamp(_GodRaySamples, 2.0, 32.0);
                // 步进总长度 = 到太阳的距离，但限制不超过 _GodRayStepCount * 小步长
                float totalTravelUV = min(distToSun, _GodRayStepCount * 0.015); 
                float stepLength = totalTravelUV / max(float(samples), 1.0);

                float accumulated = 0.0;
                float totalWeight = 0.0;

                for (int i = 0; i < samples; i++)
                {
                    float t = (float(i) + 0.5) * stepLength;
                    float2 sampleUV = uv + rayDir * t;

                    // 边界裁剪
                    if (sampleUV.x < 0.0 || sampleUV.x > 1.0 || sampleUV.y < 0.0 || sampleUV.y > 1.0)
                        break;

                    float sampleDepth = SAMPLE_TEXTURE2D_X(_CameraDepthTexture, sampler_CameraDepthTexture, sampleUV).r;

                    float cloudShadow;
                    if (sampleDepth <= 0.0)
                    {
                        // 天空采样点：使用屏幕UV近似世界坐标来估算云层遮挡
                        // 虚拟一个远距离地面位置（世界XZ = 相机XZ + UV偏移*比例）
                        float3 virtualWorldPos = float3(
                            _WorldSpaceCameraPos.x + (sampleUV.x - 0.5) * 150.0,
                            0.0,
                            _WorldSpaceCameraPos.z + (sampleUV.y - 0.5) * 150.0
                        );
                        cloudShadow = computeShadowAtWorldPos(virtualWorldPos, true);
                    }
                    else
                    {
                        float3 sampleWorldPos = ComputeWorldSpacePosition(sampleUV, sampleDepth, UNITY_MATRIX_I_VP);
                        cloudShadow = computeShadowAtWorldPos(sampleWorldPos, true);
                    }

                    float transmittance = 1.0 - cloudShadow;
                    float weight = exp(-t * _GodRayDecay * 2.5); // 衰减系数可调
                    accumulated += transmittance * weight;
                    totalWeight += weight;

                    // 若接近太阳屏幕位置，提前终止（后续透射率变化很小）
                    if (t >= distToSun * 0.9)
                        break;
                }

                float godRay = totalWeight > 0.0 ? accumulated / totalWeight : 0.0;

                // 边缘增强：云缝边缘处散射最强
                float centerShadow = computeShadowAtWorldPos(worldPos, false);
                float edgeFactor = 1.0 - abs(centerShadow - 0.5) * 2.0;
                edgeFactor = pow(saturate(edgeFactor), 1.3);
                edgeFactor = smoothstep(0.01, 0.99, edgeFactor);
                godRay = lerp(godRay, godRay * edgeFactor, _GodRayEdgeBoost);

                // 曝光度控制
                godRay *= _GodRayExposure;

                return saturate(godRay);
            }

            // ── 顶点着色器 ──────────────────
            Varyings vert(Attributes input)
            {
                Varyings output;
                output.positionCS = GetFullScreenTriangleVertexPosition(input.vertexID);
                output.uv = GetFullScreenTriangleTexCoord(input.vertexID);
                return output;
            }

            // ── 片元着色器 ──────────────────
            half4 frag(Varyings input) : SV_Target
            {
                half4 sceneColor = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_BlitTexture, input.uv);
                float2 uv = input.uv;

                // 采样深度
                float depth = SAMPLE_TEXTURE2D_X(_CameraDepthTexture, sampler_CameraDepthTexture, uv).r;
                float linearDepth = Linear01Depth(depth, _ZBufferParams);

                // ★ 剔除天空：不处理，直接返回原始画面 ★
                if (linearDepth >= 0.9999)
                    return sceneColor;

                // 重建世界坐标
                float3 worldPos = ComputeWorldSpacePosition(uv, depth, UNITY_MATRIX_I_VP);

                // ── 1. 云层阴影 ──────────────
                float rawShadow = computeShadowAtWorldPos(worldPos, false);
                float bandedShadow = applyShadowBanding(rawShadow);
                float finalShadow = bandedShadow * _ShadowIntensity;

                #if defined(_ENABLE_DEPTH_FADE_ON)
                    if (_EnableDepthFade > 0.5)
                    {
                        float depthFactor = saturate(linearDepth * 60.0 / _DepthFadeDistance);
                        finalShadow *= depthFactor;
                    }
                #endif

                // ── 2. 体积光 ────────────────
                float godRay = 0.0;
                if (_GodRayIntensity > 0.001 && _GodRaySamples >= 2.0)
                {
                    // 计算太阳屏幕位置（每帧或每次调用可缓存，但此处直接计算）
                    float2 sunScreenPos = getSunScreenPos();
                    godRay = computeGodRays(uv, worldPos, sunScreenPos);
                }
                float finalGodRay = godRay * _GodRayIntensity;

                // ── 3. 合成到场景颜色 ────────
                // 阴影：乘法变暗
                half3 shadowedColor = sceneColor.rgb * (1.0 - finalShadow * 0.85);
                // 体积光：加法叠加（光束照亮区域）
                half3 godRayContrib = _GodRayColor.rgb * finalGodRay;
                // 阴影区域的微弱环境散射（冷色）
                half3 ambientScatter = half3(0.25, 0.35, 0.55) * finalShadow * 0.06;

                half3 finalColor = shadowedColor + godRayContrib + ambientScatter;
                return half4(finalColor, sceneColor.a);
            }
            ENDHLSL
        }
    }
    Fallback Off
}