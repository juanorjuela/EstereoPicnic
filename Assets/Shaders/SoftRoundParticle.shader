Shader "Custom/SoftRoundParticle"
{
    Properties
    {
        _Color ("Tint Color", Color) = (1, 1, 1, 1)
        _SoftInner ("Soft Edge Inner Radius", Range(0.0, 0.95)) = 0.25
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent+10"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
            "PreviewType" = "Plane"
        }

        Pass
        {
            Name "SoftRoundParticleForward"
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
                float _SoftInner;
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
                if (r >= 1.0) discard;

                float edge = 1.0 - smoothstep(_SoftInner, 1.0, r);
                float alpha = edge * edge * input.color.a * _Color.a;
                if (alpha < 0.005) discard;

                half3 rgb = input.color.rgb * _Color.rgb;
                return half4(rgb, alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
