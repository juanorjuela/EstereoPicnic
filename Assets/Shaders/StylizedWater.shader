Shader "Custom/StylizedWater"
{
    Properties
    {
        [Header(Colors and Transparency)]
        _ShallowColor ("Shallow Color", Color) = (0.24, 0.93, 0.85, 0.62)
        _DeepColor ("Deep Color", Color) = (0.06, 0.60, 0.88, 0.78)
        _ShoreMintColor ("Shore Mint Accent", Color) = (0.48, 0.98, 0.87, 1.0)
        _WaveHighlightColor ("Soft Wave Shimmer Color", Color) = (0.90, 1.00, 0.99, 1.0)
        _FoamColor ("Shore & Ripple Soft Mist Color", Color) = (0.98, 0.99, 1.00, 1.0)
        _SkyTintColor ("Sunset Sky Reflection Tint", Color) = (1.00, 0.80, 0.64, 1.0)

        [Header(Depth and Soft Shoreline)]
        _MaxDepth ("Color Transition Depth (m)", Range(0.05, 2.0)) = 0.46
        _FoamDepth ("Shore Fade Width (m)", Range(0.02, 0.45)) = 0.15
        _FoamStrength ("Shore Mist Opacity", Range(0.0, 1.0)) = 0.46
        _FoamNoiseScale ("Shore Soft Undulation Scale", Float) = 0.36
        _FoamNoiseAmp ("Shore Undulation Amplitude (m)", Range(0.0, 0.12)) = 0.032

        [Header(Lively Soft Waves and Procedural Noise)]
        _WaveBlendScale ("Procedural Wave Scale", Float) = 0.19
        _WaveBlendSpeed ("Procedural Wave Speed", Float) = 0.42
        _NoiseWarpStrength ("Domain Warp Strength", Range(0.0, 1.5)) = 0.58
        _WaveColorContrast ("Color Blend Contrast", Range(0.0, 0.6)) = 0.30
        _WaveHighlightStrength ("Soft Shimmer & Flecks Intensity", Range(0.0, 0.5)) = 0.24

        [Header(Vertex Motion and Fresnel)]
        _WaveAmp ("Vertex Wave Amplitude (m)", Range(0.0, 0.08)) = 0.028
        _WaveFreq ("Vertex Wave Frequency", Float) = 0.38
        _WaveSpeed ("Vertex Wave Speed", Float) = 1.45
        _FresnelPower ("Sky Fresnel Power", Range(1.0, 8.0)) = 4.0
        _SkyTintStrength ("Sky Reflection Strength", Range(0.0, 0.5)) = 0.18

        [Header(Interactive Gaussian Ripples)]
        _RippleSpeed ("Ripple Expansion Speed (m/s)", Float) = 2.65
        _RippleLifetime ("Ripple Lifetime (s)", Float) = 1.95
        _RippleRingWidth ("Ripple Soft Width (m)", Float) = 0.16
        _RippleIntensity ("Ripple Soft Opacity", Range(0.0, 1.0)) = 0.56
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "StylizedWaterForward"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            #define MAX_RIPPLES 24

            CBUFFER_START(UnityPerMaterial)
                half4 _ShallowColor;
                half4 _DeepColor;
                half4 _ShoreMintColor;
                half4 _WaveHighlightColor;
                half4 _FoamColor;
                half4 _SkyTintColor;

                float _MaxDepth;
                float _FoamDepth;
                float _FoamStrength;
                float _FoamNoiseScale;
                float _FoamNoiseAmp;

                float _WaveBlendScale;
                float _WaveBlendSpeed;
                float _NoiseWarpStrength;
                float _WaveColorContrast;
                float _WaveHighlightStrength;

                float _WaveAmp;
                float _WaveFreq;
                float _WaveSpeed;
                float _FresnelPower;
                float _SkyTintStrength;

                float _RippleSpeed;
                float _RippleLifetime;
                float _RippleRingWidth;
                float _RippleIntensity;
            CBUFFER_END

            float4 _WaterRipples[MAX_RIPPLES]; // xy = world XZ, z = startTime, w = strength
            int _WaterRippleCount;
            float _WaterRippleTime;

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float4 screenPos  : TEXCOORD1;
                float  eyeDepth   : TEXCOORD2;
                float  fogFactor  : TEXCOORD3;
            };

            float Hash21(float2 p)
            {
                return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453123);
            }

            // Smooth quintic value noise (organic, soft, zero geometric cells)
            float SmoothNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float2 u = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);

                float a = Hash21(i);
                float b = Hash21(i + float2(1.0, 0.0));
                float c = Hash21(i + float2(0.0, 1.0));
                float d = Hash21(i + float2(1.0, 1.0));

                return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
            }

            // 2-octave soft FBM for gentle organic surface texture
            float SoftFBM(float2 p)
            {
                float n1 = SmoothNoise(p);
                float n2 = SmoothNoise(p * 2.07 + float2(13.4, 7.1));
                return n1 * 0.66 + n2 * 0.34;
            }

            float EvalWaveHeight(float2 xz, float t)
            {
                float w1 = sin(xz.x * _WaveFreq + t * _WaveSpeed) * cos(xz.y * (_WaveFreq * 0.85) - t * (_WaveSpeed * 0.78));
                float w2 = sin((xz.x * 0.72 - xz.y * 0.69) * (_WaveFreq * 1.35) + t * (_WaveSpeed * 1.18));
                float w3 = cos((xz.x * 0.41 + xz.y * 0.91) * (_WaveFreq * 0.95) - t * (_WaveSpeed * 0.92));
                return (w1 * 0.50 + w2 * 0.30 + w3 * 0.20) * _WaveAmp;
            }

            Varyings vert(Attributes input)
            {
                Varyings output;
                float3 posWS = TransformObjectToWorld(input.positionOS.xyz);
                float t = _Time.y;
                posWS.y += EvalWaveHeight(posWS.xz, t);

                float3 posVS = TransformWorldToView(posWS);
                output.positionWS = posWS;
                output.positionCS = TransformWViewToHClip(posVS);
                output.screenPos = ComputeScreenPos(output.positionCS);
                output.eyeDepth = -posVS.z;
                output.fogFactor = ComputeFogFactor(output.positionCS.z);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                float t = _Time.y;
                float2 xz = input.positionWS.xz;

                // 1) Exact vertical water depth from _CameraDepthTexture
                float2 screenUV = input.screenPos.xy / max(0.0001, input.screenPos.w);
                float rawSceneDepth = SampleSceneDepth(screenUV);
                float scene01 = Linear01Depth(rawSceneDepth, _ZBufferParams);
                float sceneEyeDepth = LinearEyeDepth(rawSceneDepth, _ZBufferParams);

                float waterDepth = _MaxDepth;
                if (scene01 < 0.998)
                {
                    float3 camToWater = input.positionWS - _WorldSpaceCameraPos;
                    float ratio = sceneEyeDepth / max(0.0001, input.eyeDepth);
                    float3 scenePosWS = _WorldSpaceCameraPos + camToWater * ratio;
                    waterDepth = max(0.0, input.positionWS.y - scenePosWS.y);
                }

                // 2) Domain-warped soft procedural noise + 3 drifting wave bands (lively but soft, zero hard cells)
                float2 warpUV = xz * (_WaveBlendScale * 0.58) + float2(t * _WaveBlendSpeed * 0.45, -t * _WaveBlendSpeed * 0.38);
                float warpX = SmoothNoise(warpUV) - 0.5;
                float warpY = SmoothNoise(warpUV + float2(29.3, 17.7)) - 0.5;
                float2 warpedXZ = xz + float2(warpX, warpY) * (_NoiseWarpStrength * 4.0);

                float2 uvA = warpedXZ * _WaveBlendScale + float2(t * _WaveBlendSpeed, -t * _WaveBlendSpeed * 0.72);
                float2 uvB = warpedXZ * (_WaveBlendScale * 1.45) + float2(-t * _WaveBlendSpeed * 0.78, t * _WaveBlendSpeed * 0.95);
                float fbmA = SoftFBM(uvA);
                float fbmB = SoftFBM(uvB);

                // Three soft traveling wave layers at distinct angles & speeds
                float s1 = sin(warpedXZ.x * 0.34 + warpedXZ.y * 0.22 + t * 1.15 + fbmA * 2.4) * 0.5 + 0.5;
                float s2 = sin(warpedXZ.x * -0.21 + warpedXZ.y * 0.39 - t * 0.92 + fbmB * 2.2) * 0.5 + 0.5;
                float s3 = sin((warpedXZ.x * 0.16 - warpedXZ.y * 0.29) + t * 0.68 + (fbmA + fbmB) * 1.3) * 0.5 + 0.5;
                float waveField = s1 * 0.36 + s2 * 0.30 + s3 * 0.16 + fbmA * 0.18;

                // Cheerful aqua-to-cerulean depth blend + soft mint glow near shallow island shores
                float depthT = smoothstep(0.0, max(0.02, _MaxDepth), waterDepth);
                float colorMix = saturate(depthT + (waveField - 0.5) * _WaveColorContrast);
                half4 waterCol = lerp(_ShallowColor, _DeepColor, colorMix);

                float shoreMint = (1.0 - smoothstep(0.02, 0.22, waterDepth)) * 0.28;
                waterCol.rgb = lerp(waterCol.rgb, _ShoreMintColor.rgb, shoreMint);

                // Soft moving highlight streaks and sunlit flecks on wave crests
                float crestBand = smoothstep(0.56, 0.92, waveField);
                float fleckNoise = SmoothNoise(warpedXZ * (_WaveBlendScale * 2.6) + float2(t * _WaveBlendSpeed * 1.35, t * _WaveBlendSpeed * 0.9));
                float softFlecks = smoothstep(0.58, 0.92, fleckNoise * 0.55 + crestBand * 0.65);
                float shimmer = saturate(crestBand * 0.55 + softFlecks * 0.65) * _WaveHighlightStrength;
                waterCol.rgb = lerp(waterCol.rgb, _WaveHighlightColor.rgb, shimmer);

                // Warm sunset sky reflection tint at grazing Fresnel angles
                float3 viewDirWS = normalize(_WorldSpaceCameraPos - input.positionWS);
                float ndotv = saturate(viewDirWS.y);
                float fresnel = pow(1.0 - ndotv, _FresnelPower);
                waterCol.rgb = lerp(waterCol.rgb, _SkyTintColor.rgb, fresnel * _SkyTintStrength);

                // 3) Soft feathered shoreline foam with organic wave undulation
                float shoreNoise = SoftFBM(xz * _FoamNoiseScale + float2(t * 0.28, -t * 0.22));
                float adjDepth = max(0.0, waterDepth + (shoreNoise - 0.5) * _FoamNoiseAmp);
                float shoreNorm = adjDepth / max(0.01, _FoamDepth);
                float shoreMist = exp(-shoreNorm * shoreNorm * 1.75) * _FoamStrength;
                float edgeFeather = smoothstep(0.0, 0.045, waterDepth);
                shoreMist *= smoothstep(0.0, 0.015, waterDepth);

                // 4) Soft Gaussian interactive ripple rings (livelier than v8, still smooth)
                float nowT = (_WaterRippleTime > 0.001) ? _WaterRippleTime : t;
                float rippleFoam = 0.0;
                int count = min(_WaterRippleCount, MAX_RIPPLES);
                float invWidth = 1.0 / max(0.02, _RippleRingWidth);
                for (int i = 0; i < MAX_RIPPLES; i++)
                {
                    if (i >= count) break;
                    float4 r = _WaterRipples[i];
                    if (r.w <= 0.001) continue;

                    float age = nowT - r.z;
                    if (age <= 0.0 || age >= _RippleLifetime) continue;

                    float lifeNorm = age / _RippleLifetime;
                    float fadeIn = smoothstep(0.0, 0.07, lifeNorm);
                    float fadeOut = 1.0 - lifeNorm;
                    fadeOut = fadeOut * fadeOut * fadeOut;
                    float fade = fadeIn * fadeOut * r.w;

                    float dist = length(xz - r.xy);
                    float radius1 = age * _RippleSpeed;
                    float radius2 = max(0.0, radius1 - 0.56);

                    float d1 = (dist - radius1) * invWidth;
                    float ring1 = exp(-d1 * d1 * 2.5);

                    float ring2 = 0.0;
                    if (radius2 > 0.1)
                    {
                        float d2 = (dist - radius2) * (invWidth * 1.15);
                        ring2 = exp(-d2 * d2 * 2.5) * 0.50;
                    }

                    rippleFoam = max(rippleFoam, max(ring1, ring2) * fade);
                }
                rippleFoam = saturate(rippleFoam * _RippleIntensity);

                float totalMist = saturate(max(shoreMist, rippleFoam));
                waterCol.rgb = lerp(waterCol.rgb, _FoamColor.rgb, totalMist);
                waterCol.a = saturate(waterCol.a * edgeFeather + totalMist * 0.40);

                waterCol.rgb = MixFog(waterCol.rgb, input.fogFactor);
                return waterCol;
            }
            ENDHLSL
        }
    }
    Fallback Off
}

