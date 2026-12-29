Shader "Custom/CylindricalSky"
{
    Properties
    {
        _MainTex ("Cylindrical Sky Texture (CIELO)", 2D) = "white" {}
        _ZenithColor ("Zenith Color (Top)", Color) = (0.52, 0.28, 0.58, 1)
        _HorizonColor ("Horizon Tint", Color) = (0.96, 0.66, 0.36, 1)
        _NadirColor ("Nadir Color (Bottom)", Color) = (0.85, 0.54, 0.34, 1)
        _TexOpacity ("Texture Blend", Range(0, 1)) = 1.0
        _TexExposure ("Texture Brightness", Range(0.5, 2.0)) = 1.05
        _TexVMin ("Cylinder Bottom Y", Range(-0.5, 0.5)) = -0.05
        _TexVMax ("Cylinder Top Y", Range(0.1, 1.0)) = 0.58
        _ZenithBlendStart ("Zenith Fade Start Y", Range(0.1, 0.9)) = 0.45
        _ZenithBlendEnd ("Zenith Fade End Y", Range(0.2, 1.0)) = 0.88
        _NadirBlendStart ("Nadir Fade Start Y", Range(-0.5, 0.1)) = -0.02
        _NadirBlendEnd ("Nadir Fade End Y", Range(-0.8, 0.0)) = -0.25
        _RotationOffset ("Rotation Offset (0-1)", Range(0, 1)) = 0.0
        _RotationSpeed ("Slow Drift Speed", Range(-0.02, 0.02)) = 0.0015
        _SunDirection ("Sun Direction", Vector) = (0.35, 0.45, 0.82, 0)
        _SunColor ("Sun Glow Color", Color) = (1.0, 0.92, 0.72, 1)
        _SunIntensity ("Sun Glow Intensity", Range(0, 1.5)) = 0.35
        _SunFocus ("Sun Focus", Range(2, 64)) = 14.0
    }

    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" "RenderPipeline"="UniversalPipeline" }
        Cull Off
        ZWrite Off
        ZTest LEqual

        Pass
        {
            Name "CylindricalSky"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 viewDirWS  : TEXCOORD0;
            };

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                half4 _ZenithColor;
                half4 _HorizonColor;
                half4 _NadirColor;
                half _TexOpacity;
                half _TexExposure;
                half _TexVMin;
                half _TexVMax;
                half _ZenithBlendStart;
                half _ZenithBlendEnd;
                half _NadirBlendStart;
                half _NadirBlendEnd;
                half _RotationOffset;
                half _RotationSpeed;
                float4 _SunDirection;
                half4 _SunColor;
                half _SunIntensity;
                half _SunFocus;
            CBUFFER_END

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.viewDirWS = input.positionOS.xyz;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 dir = normalize(input.viewDirWS);

                // Cylindrical UV around horizon
                float u = frac(atan2(dir.z, dir.x) / (2.0 * PI) + 0.5 + _RotationOffset + _Time.y * _RotationSpeed);
                float v = saturate((dir.y - _TexVMin) / max(0.001, _TexVMax - _TexVMin));

                half3 texCol = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, float2(u, v)).rgb * _TexExposure;

                // Base gradient (nadir -> horizon -> zenith)
                float upT = saturate(dir.y);
                float downT = saturate(-dir.y);
                half3 gradCol = lerp(_HorizonColor.rgb, _ZenithColor.rgb, pow(upT, 0.7));
                gradCol = lerp(gradCol, _NadirColor.rgb, pow(downT, 0.75));

                // Smoothly close top and bottom of cylinder into zenith/nadir gradients
                float topMask = 1.0 - smoothstep(_ZenithBlendStart, _ZenithBlendEnd, dir.y);
                float botMask = smoothstep(_NadirBlendEnd, _NadirBlendStart, dir.y);
                float texMask = saturate(topMask * botMask) * _TexOpacity;

                half3 sky = lerp(gradCol, texCol, texMask);

                // Subtle sun glow
                float3 sunDir = normalize(_SunDirection.xyz);
                float sunDot = saturate(dot(dir, sunDir));
                half sunGlow = pow(sunDot, _SunFocus) * _SunIntensity;
                sky += _SunColor.rgb * sunGlow;

                return half4(sky, 1.0);
            }
            ENDHLSL
        }
    }
}
