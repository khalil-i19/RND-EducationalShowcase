// Thin line art around the showcased object (see ShowcaseCornerEffect and ShowcaseRingEffect). Only the texture's alpha is used; colour comes from the material
// and the vertices (particles). WebGL2: one transparent pass, one texture sample, no keywords.
Shader "Showcase/CornerBracket"
{
    Properties
    {
        [NoScaleOffset] _MainTex("Texture (alpha)", 2D) = "white" {}
        _BaseColor("Color", Color) = (0.05, 0.07, 0.10, 1)
        _LineStrength("Line Strength", Range(0.5, 8)) = 1.5
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest("Depth Test", Float) = 4
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent+50" "IgnoreProjector" = "True" "PreviewType" = "Plane" }

        Pass
        {
            Name "Bracket"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            ZTest [_ZTest]
            Cull Off

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex BracketVertex
            #pragma fragment BracketFragment

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            // The texture's own import settings: clamp (the lines touch its border and would wrap to the other side), and
            // trilinear + anisotropic for seeing it at a low angle. Inline samplers can't be relied on in WebGL.
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_TexelSize;
                half4 _BaseColor;
                half  _LineStrength;
                float _ZTest;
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

            Varyings BracketVertex(Attributes input)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                o.color = input.color * _BaseColor;
                // A little empty margin, so the border lines get a smooth outer edge.
                o.uv = (input.uv - 0.5) * 1.04 + 0.5;
                return o;
            }

            half4 BracketFragment(Varyings input) : SV_Target
            {
                // The lines are ~1.5 texels wide. Minified, the mips average them out by as many texels as a pixel spans:
                // multiply that back in, so they stay about a pixel wide however small or tilted the bracket is.
                float2 pixel = max(fwidth(input.uv), 1e-5);
                float2 texels = pixel * _MainTex_TexelSize.zw;
                half minified = clamp(max(texels.x, texels.y), 1.0, 24.0);
                half coverage = saturate(SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv).a * _LineStrength * minified);

                float2 edge = (0.5 - abs(input.uv - 0.5)) / pixel + 0.5;
                coverage *= saturate(edge.x) * saturate(edge.y);

                half alpha = coverage * input.color.a;
                return half4(input.color.rgb * alpha, alpha);
            }
            ENDHLSL
        }
    }
}
