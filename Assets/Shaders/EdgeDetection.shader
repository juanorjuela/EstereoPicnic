Shader "Hidden/EdgeDetection"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _EdgeColor ("Edge Color", Color) = (0, 0, 0, 1)
        _EdgeThickness ("Edge Thickness", Range(0, 5)) = 1.0
        _DepthThreshold ("Depth Threshold", Range(0, 1)) = 0.01
        _NormalThreshold ("Normal Threshold", Range(0, 1)) = 0.4
        _EdgeIntensity ("Edge Intensity", Range(0, 1)) = 1.0
        [Toggle] _UseDepth ("Use Depth", Float) = 1
        [Toggle] _UseNormal ("Use Normal", Float) = 1
        _FadeStart ("Distance Fade Start (m)", Float) = 7.0
        _FadeEnd ("Distance Fade End (m)", Float) = 38.0
        _MinDistanceIntensity ("Min Distance Intensity", Range(0, 1)) = 0.08
        _MinDistanceThickness ("Min Distance Thickness", Range(0.2, 1)) = 0.55
        _CloudOutlineMinY ("Cloud Outline Min World Y (m)", Float) = 17.5
        _CloudOutlineIntensity ("Cloud Outline Intensity", Range(0, 1)) = 0.72
        _BlurStart ("Background Blur Start (m)", Float) = 50.0
        _BlurEnd ("Background Blur End (m)", Float) = 150.0
        _BlurRadius ("Background Blur Radius (px)", Range(0, 4)) = 1.8
        _BlurStrength ("Background Blur Strength", Range(0, 1)) = 0.65
    }
    
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        LOD 100
        ZWrite Off
        Cull Off
        ZTest Always

        Pass
        {
            Name "EdgeDetection"
            
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareNormalsTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"

            struct Attributes
            {
                uint vertexID : SV_VertexID;
            };

            struct Varyings
            {
                float2 uv : TEXCOORD0;
                float4 positionCS : SV_POSITION;
            };

            TEXTURE2D_X(_BlitTexture);
            SAMPLER(sampler_BlitTexture);
            
            CBUFFER_START(UnityPerMaterial)
                float4 _EdgeColor;
                float _EdgeThickness;
                float _DepthThreshold;
                float _NormalThreshold;
                float _EdgeIntensity;
                float _UseDepth;
                float _UseNormal;
                float _DebugShowDepth;
                float _FadeStart;
                float _FadeEnd;
                float _MinDistanceIntensity;
                float _MinDistanceThickness;
                float _CloudOutlineMinY;
                float _CloudOutlineIntensity;
                float _BlurStart;
                float _BlurEnd;
                float _BlurRadius;
                float _BlurStrength;
            CBUFFER_END

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = GetFullScreenTriangleVertexPosition(input.vertexID);
                output.uv = GetFullScreenTriangleTexCoord(input.vertexID);
                return output;
            }

            float SampleDepth(float2 uv)
            {
                return SampleSceneDepth(uv);
            }

            float3 SampleNormal(float2 uv)
            {
                return SampleSceneNormals(uv);
            }

            float SobelDepth(float2 uv, float thickness)
            {
                float2 texelSize = 1.0 / _ScreenParams.xy * thickness;

                float depthLeft = SampleDepth(uv - float2(texelSize.x, 0));
                float depthRight = SampleDepth(uv + float2(texelSize.x, 0));
                float depthUp = SampleDepth(uv - float2(0, texelSize.y));
                float depthDown = SampleDepth(uv + float2(0, texelSize.y));

                float linearLeft = Linear01Depth(depthLeft, _ZBufferParams);
                float linearRight = Linear01Depth(depthRight, _ZBufferParams);
                float linearUp = Linear01Depth(depthUp, _ZBufferParams);
                float linearDown = Linear01Depth(depthDown, _ZBufferParams);

                float depthHorizontal = abs(linearRight - linearLeft);
                float depthVertical = abs(linearDown - linearUp);

                return max(depthHorizontal, depthVertical);
            }

            float SobelNormal(float2 uv, float thickness)
            {
                float2 texelSize = 1.0 / _ScreenParams.xy * thickness;
                
                float3 normalLeft = SampleNormal(uv - float2(texelSize.x, 0));
                float3 normalRight = SampleNormal(uv + float2(texelSize.x, 0));
                float3 normalUp = SampleNormal(uv - float2(0, texelSize.y));
                float3 normalDown = SampleNormal(uv + float2(0, texelSize.y));
                
                float3 normalHorizontal = abs(normalRight - normalLeft);
                float3 normalVertical = abs(normalDown - normalUp);
                
                float edgeHorizontal = dot(normalHorizontal, normalHorizontal);
                float edgeVertical = dot(normalVertical, normalVertical);
                
                return max(edgeHorizontal, edgeVertical);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                if (_DebugShowDepth > 0.5)
                {
                    float depth = SampleDepth(input.uv);
                    if (depth <= 0.0001 || depth >= 0.9999)
                    {
                        return half4(1, 0, 0, 1);
                    }
                    float linearDepth = Linear01Depth(depth, _ZBufferParams);
                    return half4(linearDepth, linearDepth, linearDepth, 1.0);
                }
                
                half4 color = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_BlitTexture, input.uv);
                
                float rawCenterDepth = SampleDepth(input.uv);
                float linear01Center = Linear01Depth(rawCenterDepth, _ZBufferParams);
                float eyeDepth = LinearEyeDepth(rawCenterDepth, _ZBufferParams);
                float distT = saturate((eyeDepth - _FadeStart) / max(0.001, _FadeEnd - _FadeStart));
                float distFade = (linear01Center >= 0.999) ? 0.0 : lerp(1.0, _MinDistanceIntensity, distT);
                // Refine sampling radius with distance so thin stems in middle ground do not merge into thick black bars
                float effectiveThickness = _EdgeThickness * lerp(1.0, _MinDistanceThickness, distT);

                // Keep crisp cartoon outlines on the high-altitude 3D cloud layer (Y >= 19m) without affecting distant terrain
                if (linear01Center < 0.999 && _CloudOutlineIntensity > 0.001)
                {
                    float3 worldPos = ComputeWorldSpacePosition(input.uv, rawCenterDepth, UNITY_MATRIX_I_VP);
                    float isCloud = smoothstep(_CloudOutlineMinY, _CloudOutlineMinY + 2.0, worldPos.y);
                    float cloudFarFade = lerp(1.0, 0.55, saturate((eyeDepth - 70.0) / 110.0));
                    distFade = lerp(distFade, _CloudOutlineIntensity * cloudFarFade, isCloud);
                    effectiveThickness = lerp(effectiveThickness, _EdgeThickness, isCloud);
                }

                float depthEdge = 0.0;
                float normalEdge = 0.0;
                
                if (_UseDepth > 0.5)
                {
                    depthEdge = SobelDepth(input.uv, effectiveThickness);
                    depthEdge = step(_DepthThreshold, depthEdge);
                }
                
                if (_UseNormal > 0.5)
                {
                    normalEdge = SobelNormal(input.uv, effectiveThickness);
                    normalEdge = step(_NormalThreshold, normalEdge);
                }
                
                float edge = max(depthEdge, normalEdge) * _EdgeIntensity * distFade;
                
                // Subtle depth-aware background blur (far background only, no foreground bleed)
                if (_BlurStrength > 0.001 && linear01Center < 0.999 && eyeDepth > _BlurStart)
                {
                    float blurT = saturate((eyeDepth - _BlurStart) / max(0.001, _BlurEnd - _BlurStart)) * _BlurStrength;
                    float2 bOff = (_BlurRadius / _ScreenParams.xy);
                    half4 bSum = color;
                    float bWeight = 1.0;
                    float2 offsets[4] = {
                        float2(bOff.x, bOff.y),
                        float2(-bOff.x, bOff.y),
                        float2(bOff.x, -bOff.y),
                        float2(-bOff.x, -bOff.y)
                    };
                    [unroll]
                    for (int k = 0; k < 4; k++)
                    {
                        float2 suv = input.uv + offsets[k];
                        float sRaw = SampleDepth(suv);
                        float sEye = LinearEyeDepth(sRaw, _ZBufferParams);
                        float sFar = step(_BlurStart * 0.85, sEye);
                        bSum += SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_BlitTexture, suv) * sFar;
                        bWeight += sFar;
                    }
                    half4 blurred = bSum / max(1.0, bWeight);
                    color = lerp(color, blurred, blurT);
                }
                return lerp(color, _EdgeColor, edge);
            }
            ENDHLSL
        }
    }
}

