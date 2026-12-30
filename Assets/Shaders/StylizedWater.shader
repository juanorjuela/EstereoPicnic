Shader "Custom/StylizedWater"
{
    Properties
    {
        [Header(Colors)]
        _ShallowColor ("Shallow Color", Color) = (0.18, 0.88, 0.82, 0.84)
        _DeepColor ("Deep Color", Color) = (0.05, 0.56, 0.74, 0.94)
        _CausticColor ("Caustic Highlight Color", Color) = (0.76, 1.0, 0.97, 1.0)
        _FoamColor ("Shore & Ripple Foam Color", Color) = (0.99, 0.98, 0.96, 1.0)
        _SkyTintColor ("Sunset Sky Reflection Tint", Color) = (1.0, 0.74, 0.60, 1.0)

        [Header(Depth and Shoreline)]
        _MaxDepth ("Color Transition Depth (m)", Range(0.05, 2.0)) = 0.36
        _FoamDepth ("Shore Foam Depth (m)", Range(0.01, 0.5)) = 0.14
        _FoamNoiseScale ("Shore Noise Scale", Float) = 0.65
        _FoamNoiseAmp ("Shore Noise Amplitude (m)", Range(0.0, 0.2)) = 0.045
        _ShoreWaveFreq ("Shore Secondary Ring Freq", Float) = 24.0
        _ShoreWaveSpeed ("Shore Secondary Ring Speed", Float) = 2.6

        [Header(Procedural Caustics and Toon Bands)]
        _CausticScale ("Caustic Cell Scale", Float) = 0.36
        _CausticSpeed ("Caustic Drift Speed", Float) = 0.32
        _CausticStrength ("Caustic Intensity", Range(0.0, 1.0)) = 0.34
        _ToonBands ("Toon Color Bands", Range(2, 8)) = 4

        [Header(Waves and Fresnel)]
        _WaveAmp ("Vertex Wave Amplitude (m)", Range(0.0, 0.12)) = 0.025
        _WaveFreq ("Vertex Wave Frequency", Float) = 0.42
        _WaveSpeed ("Vertex Wave Speed", Float) = 1.35
        _FresnelPower ("Sky Fresnel Power", Range(1.0, 8.0)) = 4.5
        _SkyTintStrength ("Sky Reflection Strength", Range(0.0, 0.75)) = 0.16

        [Header(Interactive Ripples)]
        _RippleSpeed ("Ripple Expansion Speed (m/s)", Float) = 2.6
        _RippleLifetime ("Ripple Lifetime (s)", Float) = 1.85
        _RippleRingWidth ("Ripple Ring Width (m)", Float) = 0.24
        _RippleIntensity ("Ripple Foam Intensity", Range(0.0, 1.5)) = 1.15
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
                half4 _CausticColor;
                half4 _FoamColor;
                half4 _SkyTintColor;

                float _MaxDepth;
                float _FoamDepth;
                float _FoamNoiseScale;
                float _FoamNoiseAmp;
                float _ShoreWaveFreq;
                float _ShoreWaveSpeed;

                float _CausticScale;
                float _CausticSpeed;
                float _CausticStrength;
                float _ToonBands;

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

            float2 Hash22(float2 p)
            {
                p = float2(dot(p, float2(127.1, 311.7)), dot(p, float2(269.5, 183.3)));
                return frac(sin(p) * 43758.5453);
            }

            float Hash21(float2 p)
            {
                return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453123);
            }

            float ValueNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float2 u = f * f * (3.0 - 2.0 * f);

                float a = Hash21(i);
                float b = Hash21(i + float2(1.0, 0.0));
                float c = Hash21(i + float2(0.0, 1.0));
                float d = Hash21(i + float2(1.0, 1.0));

                return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
            }

            // Smooth organic Voronoi edge (F2 - F1)
            float VoronoiEdge(float2 uv, float phase)
            {
                float2 g = floor(uv);
                float2 f = frac(uv);
                float minDist1 = 8.0;
                float minDist2 = 8.0;

                [unroll]
                for (int y = -1; y <= 1; y++)
                {
                    [unroll]
                    for (int x = -1; x <= 1; x++)
                    {
                        float2 lattice = float2(x, y);
                        float2 rnd = Hash22(g + lattice);
                        float2 offset = 0.5 + 0.40 * sin(phase + 6.2831 * rnd);
                        float2 diff = lattice + offset - f;
                        float dist = length(diff);
                        if (dist < minDist1)
                        {
                            minDist2 = minDist1;
                            minDist1 = dist;
                        }
                        else if (dist < minDist2)
                        {
                            minDist2 = dist;
                        }
                    }
                }
                return minDist2 - minDist1;
            }

            float EvalWaveHeight(float2 xz, float t)
            {
                float w1 = sin(xz.x * _WaveFreq + t * _WaveSpeed) * cos(xz.y * (_WaveFreq * 0.85) - t * (_WaveSpeed * 0.8));
                float w2 = sin((xz.x * 0.7 - xz.y * 0.7) * (_WaveFreq * 1.45) + t * (_WaveSpeed * 1.25));
                return (w1 * 0.65 + w2 * 0.35) * _WaveAmp;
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

                // 1) Exact angle-independent vertical water depth from _CameraDepthTexture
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

                // 2) Shallow-to-deep vibrant lagoon color with gentle procedural toon banding
                float nFlowA = ValueNoise(xz * 0.22 + float2(t * 0.16, -t * 0.12));
                float nFlowB = ValueNoise(xz * 0.45 + float2(-t * 0.13, t * 0.18));
                float2 warp = float2(nFlowA - 0.5, nFlowB - 0.5) * 0.95;

                float depthT = saturate((waterDepth + (nFlowA - 0.5) * 0.08) / max(0.01, _MaxDepth));
                float bandedDepthT = floor(depthT * _ToonBands + 0.5) / max(1.0, _ToonBands);
                float smoothBandedT = lerp(depthT, bandedDepthT, 0.45);

                half4 waterCol = lerp(_ShallowColor, _DeepColor, smoothBandedT);

                // 3) Organic domain-warped procedural Voronoi caustic web (curvy, Wind Waker style)
                float2 cUV1 = xz * _CausticScale + warp + float2(t * _CausticSpeed * 0.22, t * _CausticSpeed * 0.15);
                float2 cUV2 = xz * (_CausticScale * 1.38) - warp * 0.7 + float2(-t * _CausticSpeed * 0.18, t * _CausticSpeed * 0.21);
                float edge1 = VoronoiEdge(cUV1, t * _CausticSpeed * 2.1);
                float edge2 = VoronoiEdge(cUV2, -t * _CausticSpeed * 1.5);
                float line1 = 1.0 - smoothstep(0.02, 0.11, edge1);
                float line2 = 1.0 - smoothstep(0.02, 0.10, edge2);
                float causticWeb = saturate(max(line1, line2 * 0.72));
                // Softly quantized cartoon highlight
                float causticMask = smoothstep(0.28, 0.58, causticWeb) * _CausticStrength * lerp(1.0, 0.72, depthT);
                waterCol.rgb = lerp(waterCol.rgb, _CausticColor.rgb, causticMask);

                // 4) Subtle sunset sky reflection toward horizon (keeps foreground lagoon vivid turquoise)
                float eps = 0.25;
                float hC = EvalWaveHeight(xz, t);
                float hX = EvalWaveHeight(xz + float2(eps, 0.0), t);
                float hZ = EvalWaveHeight(xz + float2(0.0, eps), t);
                float3 normalWS = normalize(float3(hC - hX, eps * 0.35, hC - hZ));
                float3 viewDirWS = normalize(_WorldSpaceCameraPos - input.positionWS);
                float fresnel = pow(1.0 - saturate(dot(normalWS, viewDirWS)), _FresnelPower);
                waterCol.rgb = lerp(waterCol.rgb, _SkyTintColor.rgb, fresnel * _SkyTintStrength);

                // 5) Shoreline toon foam around islands
                float shoreNoise = ValueNoise(xz * _FoamNoiseScale + float2(t * 0.35, -t * 0.28)) - 0.5;
                float perturbedDepth = waterDepth + shoreNoise * _FoamNoiseAmp;
                float primaryFoam = 1.0 - smoothstep(_FoamDepth * 0.50, _FoamDepth, perturbedDepth);
                float shoreBandMask = (1.0 - smoothstep(_FoamDepth, _FoamDepth * 2.5, waterDepth)) * smoothstep(0.01, _FoamDepth * 0.65, waterDepth);
                float secondaryWave = step(0.55, sin(waterDepth * _ShoreWaveFreq - t * _ShoreWaveSpeed + shoreNoise * 4.0)) * shoreBandMask * 0.62;
                float shoreFoam = saturate(max(primaryFoam, secondaryWave));

                // 6) Interactive concentric ripples from player & friends
                float rippleFoam = 0.0;
                float nowT = _WaterRippleTime;
                int count = min(_WaterRippleCount, MAX_RIPPLES);
                for (int i = 0; i < MAX_RIPPLES; i++)
                {
                    if (i >= count) break;
                    float4 r = _WaterRipples[i];
                    if (r.w <= 0.001) continue;

                    float age = nowT - r.z;
                    if (age <= 0.0 || age >= _RippleLifetime) continue;

                    float lifeNorm = age / _RippleLifetime;
                    float fade = (1.0 - lifeNorm);
                    fade = fade * fade * r.w;

                    float dist = length(xz - r.xy);
                    float radius1 = age * _RippleSpeed;
                    float radius2 = max(0.0, radius1 - 0.68);
                    float radius3 = max(0.0, radius1 - 1.32);

                    float ring1 = 1.0 - smoothstep(0.0, _RippleRingWidth, abs(dist - radius1));
                    float ring2 = (radius2 > 0.08) ? (1.0 - smoothstep(0.0, _RippleRingWidth * 0.88, abs(dist - radius2))) * 0.72 : 0.0;
                    float ring3 = (radius3 > 0.08) ? (1.0 - smoothstep(0.0, _RippleRingWidth * 0.75, abs(dist - radius3))) * 0.42 : 0.0;

                    float combined = max(ring1, max(ring2, ring3));
                    combined = lerp(combined, step(0.32, combined), 0.60);
                    rippleFoam = max(rippleFoam, combined * fade);
                }
                rippleFoam = saturate(rippleFoam * _RippleIntensity);

                float totalFoam = saturate(max(shoreFoam, rippleFoam));
                waterCol.rgb = lerp(waterCol.rgb, _FoamColor.rgb, totalFoam);
                waterCol.a = saturate(max(waterCol.a, totalFoam * 0.97));

                float edgeFeather = smoothstep(0.0, 0.025, waterDepth);
                waterCol.a *= lerp(0.85, 1.0, edgeFeather);

                waterCol.rgb = MixFog(waterCol.rgb, input.fogFactor);
                return waterCol;
            }
            ENDHLSL
        }
    }
    Fallback Off
}
