Shader "Custom/CartoonCloud3D"
{
    Properties
    {
        _TopColor ("Top Bright Color", Color) = (1.0, 0.96, 0.92, 1)
        _MidColor ("Mid Cloud Color", Color) = (0.99, 0.85, 0.82, 1)
        _BottomColor ("Underside Warm Tint", Color) = (0.93, 0.64, 0.67, 1)
        _RimColor ("Warm Rim Highlight", Color) = (1.0, 0.95, 0.85, 1)
        _RimStrength ("Rim Strength", Range(0, 1)) = 0.25
        _OutlineColor ("Cartoon Outline Color", Color) = (0.06, 0.04, 0.08, 1)
        _OutlineWidth ("Outline Width (px)", Range(0, 5)) = 1.8
        _OutlineIntensity ("Outline Intensity", Range(0, 1)) = 0.82
        _OutlineFarFadeStart ("Outline Far Soften Start (m)", Float) = 60.0
        _OutlineFarFadeEnd ("Outline Far Soften End (m)", Float) = 170.0
        _OutlineFarMinIntensity ("Outline Far Min Intensity", Range(0, 1)) = 0.42
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" "RenderPipeline"="UniversalPipeline" }
        LOD 100

        // Main stylized cartoon cloud fill pass
        Pass
        {
            Name "CartoonCloud3D"
            Tags { "LightMode"="UniversalForward" }
            Cull Back
            ZWrite On

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS   : TEXCOORD0;
                float3 viewDirWS  : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _TopColor;
                half4 _MidColor;
                half4 _BottomColor;
                half4 _RimColor;
                half _RimStrength;
                half4 _OutlineColor;
                float _OutlineWidth;
                half _OutlineIntensity;
                float _OutlineFarFadeStart;
                float _OutlineFarFadeEnd;
                half _OutlineFarMinIntensity;
            CBUFFER_END

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);

                float3 posWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(posWS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.viewDirWS = GetWorldSpaceViewDir(posWS);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);

                float3 n = normalize(input.normalWS);
                float3 v = normalize(input.viewDirWS);

                float up = saturate(n.y * 0.5 + 0.5);
                half3 col = lerp(_BottomColor.rgb, _MidColor.rgb, smoothstep(0.0, 0.52, up));
                col = lerp(col, _TopColor.rgb, smoothstep(0.45, 0.92, up));

                float rim = pow(1.0 - saturate(dot(n, v)), 2.5) * _RimStrength;
                col += _RimColor.rgb * rim;

                return half4(col, 1.0);
            }
            ENDHLSL
        }

        // Inverted-hull screen-space cartoon outline pass (renders automatically in URP Opaque pass)
        Pass
        {
            Name "CartoonCloudOutline"
            Tags { "LightMode"="SRPDefaultUnlit" }
            Cull Front
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex VertOutline
            #pragma fragment FragOutline
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float eyeDepth    : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _TopColor;
                half4 _MidColor;
                half4 _BottomColor;
                half4 _RimColor;
                half _RimStrength;
                half4 _OutlineColor;
                float _OutlineWidth;
                half _OutlineIntensity;
                float _OutlineFarFadeStart;
                float _OutlineFarFadeEnd;
                half _OutlineFarMinIntensity;
            CBUFFER_END

            Varyings VertOutline(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);

                float3 posWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 normalWS = normalize(TransformObjectToWorldNormal(input.normalOS));
                float3 posVS = TransformWorldToView(posWS);
                float4 clipPos = TransformWViewToHClip(posVS);

                float3 normalCS = mul((float3x3)UNITY_MATRIX_VP, normalWS);
                float2 nxy = normalCS.xy;
                float len = max(1e-5, length(nxy));
                float2 offsetNDC = (nxy / len) * (_OutlineWidth / _ScreenParams.xy) * 2.0 * clipPos.w;
                clipPos.xy += offsetNDC;

                output.positionCS = clipPos;
                output.eyeDepth = -posVS.z;
                return output;
            }

            half4 FragOutline(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                float t = saturate((input.eyeDepth - _OutlineFarFadeStart) / max(0.001, _OutlineFarFadeEnd - _OutlineFarFadeStart));
                half effIntensity = _OutlineIntensity * lerp(1.0h, _OutlineFarMinIntensity, (half)t);
                half3 col = lerp(_MidColor.rgb, _OutlineColor.rgb, effIntensity);
                return half4(col, 1.0h);
            }
            ENDHLSL
        }

        // DepthOnly pass so URP depth texture sees the 3D clouds
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ZWrite On
            ColorMask R
            Cull Back

            HLSLPROGRAM
            #pragma vertex VertDepth
            #pragma fragment FragDepth
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings VertDepth(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                return output;
            }

            half FragDepth(Varyings input) : SV_Target
            {
                return input.positionCS.z;
            }
            ENDHLSL
        }

        // DepthNormals pass so URP normals texture sees the 3D clouds
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode"="DepthNormals" }
            ZWrite On
            Cull Back

            HLSLPROGRAM
            #pragma vertex VertDN
            #pragma fragment FragDN
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS   : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings VertDN(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.normalWS = NormalizeNormalPerVertex(TransformObjectToWorldNormal(input.normalOS));
                return output;
            }

            half4 FragDN(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                return half4(NormalizeNormalPerPixel(input.normalWS), 0.0);
            }
            ENDHLSL
        }
    }
}

