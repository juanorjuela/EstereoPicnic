Shader "Custom/FlowerConfettiParticle"
{
    Properties
    {
        _Color ("Tint Color", Color) = (1, 1, 1, 1)
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent+15"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
            "PreviewType" = "Plane"
        }

        Pass
        {
            Name "FlowerConfettiForward"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                half4  color      : COLOR;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4  color      : COLOR;
                float2 uv         : TEXCOORD0;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.color = input.color;
                output.uv = input.uv;
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                float2 p = (input.uv - 0.5) * 2.0;
                float r = length(p);
                if (r > 0.98) discard;

                float a = atan2(p.y, p.x);
                // Plump 5-petal stylized daisy/blossom silhouette
                float petalRadius = 0.58 + 0.34 * cos(5.0 * a);
                float flowerMask = 1.0 - smoothstep(petalRadius - 0.08, petalRadius + 0.04, r);
                if (flowerMask < 0.01) discard;

                // Subtle petal shading from center outward
                float petalShade = lerp(0.92, 1.04, saturate(r / max(0.01, petalRadius)));
                half3 petalCol = saturate(input.color.rgb * _Color.rgb * petalShade);

                // Warm contrasting flower center dot
                float centerMask = 1.0 - smoothstep(0.19, 0.28, r);
                float isYellowish = saturate(input.color.r * input.color.g * (1.0 - input.color.b * 0.6));
                half3 centerCol = lerp(half3(1.0, 0.86, 0.22), half3(1.0, 0.98, 0.90), isYellowish);

                half3 rgb = lerp(petalCol, centerCol, centerMask);
                half alpha = flowerMask * input.color.a * _Color.a;
                if (alpha < 0.01) discard;

                return half4(rgb, alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
