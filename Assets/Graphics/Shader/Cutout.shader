// Simple surface that CutoutVolumes cut open. Same look as Showcase/UnlitModel: unlit, with an optional camera
// headlight. Where the cut lets you see inside, back faces get one flat colour, which reads as a solid section on
// closed meshes without building any geometry.
// WebGL2: one texture sample, no keywords of its own. Clipping disables early depth rejection on mobile GPUs, so
// use it on the objects that need cutting rather than on everything.
Shader "Showcase/Cutout"
{
    Properties
    {
        [MainTexture] _BaseMap("Base Map", 2D) = "white" {}
        [MainColor] _BaseColor("Base Color", Color) = (0.8, 0.8, 0.8, 1)
        _Shading("Headlight Shading", Range(0, 1)) = 0.35
        _SectionColor("Section Color (inside)", Color) = (0.85, 0.35, 0.2, 1)
    }

    SubShader
    {
        Tags { "RenderType" = "TransparentCutout" "Queue" = "AlphaTest" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Cull Off

        HLSLINCLUDE
        #pragma target 3.0
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Cutout.hlsl"

        TEXTURE2D(_BaseMap);
        SAMPLER(sampler_BaseMap);

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            half4 _SectionColor;
            half _Shading;
        CBUFFER_END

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
            float3 positionWS : TEXCOORD0;
            half3  normalWS   : TEXCOORD1;
            float3 uvFog      : TEXCOORD2;
            UNITY_VERTEX_OUTPUT_STEREO
        };

        Varyings CutoutVertex(Attributes input)
        {
            Varyings o = (Varyings)0;
            UNITY_SETUP_INSTANCE_ID(input);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
            o.positionWS = TransformObjectToWorld(input.positionOS.xyz);
            o.normalWS = TransformObjectToWorldNormal(input.normalOS);
            o.positionCS = TransformWorldToHClip(o.positionWS);
            o.uvFog = float3(TRANSFORM_TEX(input.uv, _BaseMap), ComputeFogFactor(o.positionCS.z));
            return o;
        }
        ENDHLSL

        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForwardOnly" }

            HLSLPROGRAM
            #pragma vertex CutoutVertex
            #pragma fragment Fragment
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            half4 Fragment(Varyings input, bool front : SV_IsFrontFace) : SV_Target
            {
                half4 albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uvFog.xy) * _BaseColor;
                clip(CutoutDistance(input.positionWS, -1));

                half3 v = GetWorldSpaceNormalizeViewDir(input.positionWS);
                half facing = abs(dot(normalize(input.normalWS), v));
                half3 color = front ? albedo.rgb * lerp(1.0h - _Shading, 1.0h, facing) : _SectionColor.rgb;
                return half4(MixFog(color, input.uvFog.z), 1.0h);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ColorMask 0

            HLSLPROGRAM
            #pragma vertex ShadowVertex
            #pragma fragment Fragment
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            Varyings ShadowVertex(Attributes input)
            {
                Varyings o = CutoutVertex(input);
            #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
                float3 toLight = normalize(_LightPosition - o.positionWS);
            #else
                float3 toLight = _LightDirection;
            #endif
                o.positionCS = ApplyShadowClamping(TransformWorldToHClip(ApplyShadowBias(o.positionWS, o.normalWS, toLight)));
                return o;
            }

            half4 Fragment(Varyings input) : SV_Target
            {
                clip(CutoutDistance(input.positionWS, -1));
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ColorMask R

            HLSLPROGRAM
            #pragma vertex CutoutVertex
            #pragma fragment Fragment
            #pragma multi_compile_instancing

            half Fragment(Varyings input) : SV_Target
            {
                clip(CutoutDistance(input.positionWS, -1));
                return input.positionCS.z;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormalsOnly"
            Tags { "LightMode" = "DepthNormalsOnly" }

            HLSLPROGRAM
            #pragma vertex CutoutVertex
            #pragma fragment Fragment
            #pragma multi_compile_instancing

            half4 Fragment(Varyings input, bool front : SV_IsFrontFace) : SV_Target
            {
                clip(CutoutDistance(input.positionWS, -1));
                half3 n = normalize(input.normalWS);
                return half4(front ? n : -n, 0.0h);
            }
            ENDHLSL
        }
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
