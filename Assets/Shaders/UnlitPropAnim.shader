Shader "Custom/UnlitPropAnim"
{
    Properties
    {
        _BaseMap ("Base Map", 2D) = "white" {}
        _BaseColor ("Base Color", Color) = (1, 1, 1, 1)
        [KeywordEnum(None, Bob, Sway, Spin)] _Anim ("Animation Mode", Float) = 0
        _AnimSpeed ("Animation Speed (rad/s)", Float) = 2.0
        _AnimAmplitude ("Amplitude (m)", Float) = 0.15
        _SpeedVariation ("Per-Instance Speed Variation", Range(0, 0.6)) = 0.25
        _BaseHeight ("Sway Base Local Z", Float) = 0.0
        _MaxHeight ("Sway Top Local Z", Float) = 9.75
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" "RenderPipeline"="UniversalPipeline" }
        LOD 100
        Cull Back
        ZWrite On

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        TEXTURE2D(_BaseMap);
        SAMPLER(sampler_BaseMap);

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            float _AnimSpeed;
            float _AnimAmplitude;
            float _SpeedVariation;
            float _BaseHeight;
            float _MaxHeight;
        CBUFFER_END

        // Driven per-renderer via MaterialPropertyBlock by PinwheelProximityManager
        float _SpinAngle;
        float _UseExternalAngle;

        void ApplyPropAnim(inout float3 posOS, inout float3 normalOS, out float3 posWS)
        {
            float3 objOrigin = float3(UNITY_MATRIX_M._m03, UNITY_MATRIX_M._m13, UNITY_MATRIX_M._m23);
            float hash1 = frac(sin(dot(objOrigin.xz, float2(12.9898, 78.233))) * 43758.5453);
            float hash2 = frac(sin(dot(objOrigin.xz, float2(39.346, 11.135))) * 24634.6345);
            float phase = hash1 * 6.2831853;
            float speedVar = lerp(1.0 - _SpeedVariation, 1.0 + _SpeedVariation, hash2);
            float t = _Time.y * _AnimSpeed * speedVar + phase;

            #if defined(_ANIM_SPIN)
                // Continuous 360-degree fan spin around local X axle (blades lie in local YZ plane centered at 0,0)
                // Uses accumulated _SpinAngle from PinwheelProximityManager when present so speed changes never pop.
                float spinAngle = (_UseExternalAngle > 0.5) ? _SpinAngle : t;
                float s, c;
                sincos(spinAngle, s, c);
                float py = posOS.y;
                float pz = posOS.z;
                posOS.y = py * c - pz * s;
                posOS.z = py * s + pz * c;
                float ny = normalOS.y;
                float nz = normalOS.z;
                normalOS.y = ny * c - nz * s;
                normalOS.z = ny * s + nz * c;
                posWS = TransformObjectToWorld(posOS);
            #elif defined(_ANIM_SWAY)
                // Gentle wind oscillation for thin-stem mushrooms (pivot pinned at base Z <= _BaseHeight)
                float h = saturate((posOS.z - _BaseHeight) / max(0.001, _MaxHeight - _BaseHeight));
                float bend = h * h;
                posWS = TransformObjectToWorld(posOS);
                posWS.x += sin(t) * _AnimAmplitude * bend;
                posWS.z += cos(t * 0.73 + phase * 0.5) * (_AnimAmplitude * 0.65) * bend;
            #elif defined(_ANIM_BOB)
                // Gentle vertical bob for white daisies; dampens cleanly to 0 when pooled flowers shrink to scale 0
                float scaleFactor = saturate(length(float3(UNITY_MATRIX_M._m00, UNITY_MATRIX_M._m10, UNITY_MATRIX_M._m20)) * 5.0);
                posWS = TransformObjectToWorld(posOS);
                posWS.y += sin(t) * _AnimAmplitude * scaleFactor;
            #else
                posWS = TransformObjectToWorld(posOS);
            #endif
        }
        ENDHLSL

        Pass
        {
            Name "UnlitPropAnim"
            Tags { "LightMode"="UniversalForward" }

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile_local _ANIM_NONE _ANIM_BOB _ANIM_SWAY _ANIM_SPIN

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);

                float3 posOS = input.positionOS.xyz;
                float3 normalOS = input.normalOS;
                float3 posWS;
                ApplyPropAnim(posOS, normalOS, posWS);

                output.positionCS = TransformWorldToHClip(posWS);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                half4 texCol = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                return texCol * _BaseColor;
            }
            ENDHLSL
        }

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
            #pragma multi_compile_local _ANIM_NONE _ANIM_BOB _ANIM_SWAY _ANIM_SPIN

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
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

                float3 posOS = input.positionOS.xyz;
                float3 normalOS = input.normalOS;
                float3 posWS;
                ApplyPropAnim(posOS, normalOS, posWS);

                output.positionCS = TransformWorldToHClip(posWS);
                return output;
            }

            half FragDepth(Varyings input) : SV_Target
            {
                return input.positionCS.z;
            }
            ENDHLSL
        }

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
            #pragma multi_compile_local _ANIM_NONE _ANIM_BOB _ANIM_SWAY _ANIM_SPIN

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

                float3 posOS = input.positionOS.xyz;
                float3 normalOS = input.normalOS;
                float3 posWS;
                ApplyPropAnim(posOS, normalOS, posWS);

                output.positionCS = TransformWorldToHClip(posWS);
                output.normalWS = NormalizeNormalPerVertex(TransformObjectToWorldNormal(normalOS));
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

