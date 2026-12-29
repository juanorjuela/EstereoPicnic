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
        _FadeStart ("Distance Fade Start (m)", Float) = 18.0
        _FadeEnd ("Distance Fade End (m)", Float) = 85.0
        _MinDistanceIntensity ("Min Distance Intensity", Range(0, 1)) = 0.08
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
            
            // _CameraDepthTexture is already declared by DeclareDepthTexture.hlsl
            // We'll set it via material.SetTexture, but it uses the same global name
            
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
                float _BlurStart;
                float _BlurEnd;
                float _BlurRadius;
                float _BlurStrength;
            CBUFFER_END

            Varyings Vert(Attributes input)
            {
                Varyings output;
                // Generate fullscreen triangle from vertex ID (for DrawProcedural)
                output.positionCS = GetFullScreenTriangleVertexPosition(input.vertexID);
                output.uv = GetFullScreenTriangleTexCoord(input.vertexID);
                return output;
            }

            float SampleDepth(float2 uv)
            {
                // Use SampleSceneDepth which accesses _CameraDepthTexture
                // The texture is set via material.SetTexture in the render pass
                // but SampleSceneDepth will use the global _CameraDepthTexture
                return SampleSceneDepth(uv);
            }

            float3 SampleNormal(float2 uv)
            {
                return SampleSceneNormals(uv);
            }

            float SobelDepth(float2 uv)
            {
                float2 texelSize = 1.0 / _ScreenParams.xy * _EdgeThickness;

                float depthCenter = SampleDepth(uv);
                float depthLeft = SampleDepth(uv - float2(texelSize.x, 0));
                float depthRight = SampleDepth(uv + float2(texelSize.x, 0));
                float depthUp = SampleDepth(uv - float2(0, texelSize.y));
                float depthDown = SampleDepth(uv + float2(0, texelSize.y));

                // Convert to linear depth for more stable edge detection.
                float linearCenter = Linear01Depth(depthCenter, _ZBufferParams);
                float linearLeft = Linear01Depth(depthLeft, _ZBufferParams);
                float linearRight = Linear01Depth(depthRight, _ZBufferParams);
                float linearUp = Linear01Depth(depthUp, _ZBufferParams);
                float linearDown = Linear01Depth(depthDown, _ZBufferParams);

                float depthHorizontal = abs(linearRight - linearLeft);
                float depthVertical = abs(linearDown - linearUp);

                return max(depthHorizontal, depthVertical);
            }

            float SobelNormal(float2 uv)
            {
                float2 texelSize = 1.0 / _ScreenParams.xy * _EdgeThickness;
                
                float3 normalCenter = SampleNormal(uv);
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
                // Debug: Show depth visualization
                if (_DebugShowDepth > 0.5)
                {
                    float depth = SampleDepth(input.uv);
                    // If depth is 0 or 1, texture might not be accessible - show red
                    if (depth <= 0.0001 || depth >= 0.9999)
                    {
                        return half4(1, 0, 0, 1); // Red = depth texture not accessible or all same value
                    }
                    float linearDepth = Linear01Depth(depth, _ZBufferParams);
                    return half4(linearDepth, linearDepth, linearDepth, 1.0);
                }
                
                half4 color = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_BlitTexture, input.uv);
                
                float depthEdge = 0.0;
                float normalEdge = 0.0;
                
                if (_UseDepth > 0.5)
                {
                    depthEdge = SobelDepth(input.uv);
                    depthEdge = step(_DepthThreshold, depthEdge);
                }
                
                if (_UseNormal > 0.5)
                {
                    normalEdge = SobelNormal(input.uv);
                    normalEdge = step(_NormalThreshold, normalEdge);
                }
                
                float rawCenterDepth = SampleDepth(input.uv);
                float linear01Center = Linear01Depth(rawCenterDepth, _ZBufferParams);
                float eyeDepth = LinearEyeDepth(rawCenterDepth, _ZBufferParams);
                float distT = saturate((eyeDepth - _FadeStart) / max(0.001, _FadeEnd - _FadeStart));
                float distFade = (linear01Center >= 0.999) ? 0.0 : lerp(1.0, _MinDistanceIntensity, distT);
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

