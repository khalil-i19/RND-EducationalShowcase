// Unlit replacement for model materials (URP/Lit, Standard, glTF...), applied at runtime by UnlitModelLighting so a
// model looks the same from every angle without placing lights. The source materials are never modified: the
// converter makes one instance of this shader per source material and copies colour, texture, alpha and cull mode.
//
// Colour = base map * base colour (+ emission), times an optional camera "headlight" term (global
// _ShowcaseUnlitShading, 0 = pure unlit): faces turned away from the view get darker so flat-coloured CAD parts
// keep their shape. It follows the camera, so it is equal everywhere and needs no light placement.
//
// _SHOWCASE_REVEAL adds the HologramReveal clip + edge glow (same as Hidden/Showcase/RevealLit), so the reveal
// transition stays unlit too. Keywords are multi_compile (not shader_feature) because every material using this
// shader is created at runtime: shader_feature variants would be stripped from builds.
// _SHOWCASE_CUTOUT (global keyword, on while a CutoutVolume is active) cuts the model open. A keyword rather than a
// branch, because clip() costs early depth rejection on mobile GPUs: models pay nothing while nothing cuts.
// SRP Batcher compatible (all per-material values in UnityPerMaterial). WebGL 2: target 2.0, one or two samples.
Shader "Showcase/UnlitModel"
{
    Properties
    {
        [MainTexture] _BaseMap("Base Map", 2D) = "white" {}
        [MainColor] _BaseColor("Base Color", Color) = (1,1,1,1)
        _Cutoff("Alpha Cutoff", Range(0.0, 1.0)) = 0.5
        [HDR] _EmissionColor("Emission Color", Color) = (0,0,0,0)
        _EmissionMap("Emission Map", 2D) = "white" {}

        [HideInInspector] _SrcBlend("__src", Float) = 1.0
        [HideInInspector] _DstBlend("__dst", Float) = 0.0
        [HideInInspector] _ZWrite("__zw", Float) = 1.0
        [HideInInspector] _Cull("__cull", Float) = 2.0
        // 1 = back faces are only drawn while cutting, as a flat section colour (set by UnlitModelLighting)
        [HideInInspector] _SectionFaces("__section", Float) = 0.0
        // 1 = stays whole (set per renderer by CutoutExempt)
        [HideInInspector] _CutoutExempt("__exempt", Float) = 0.0

        // Reveal (driven by HologramReveal, only read with _SHOWCASE_REVEAL)
        _RevealFront("Reveal Front", Float) = 100000
        _RevealDir("Reveal Direction (+1 up/outward, -1 down/inward)", Float) = 1
        _RevealCenter("Reveal Center (xyz, w: 0 vertical, 1 spherical, 2 cone)", Vector) = (0, 0, 0, 0)
        _RevealNoise("Reveal Edge Noise (scale, amplitude, speed)", Vector) = (1.5, 0, 0.4, 0)
        _RevealAxis("Reveal Cone Axis (toward the sweep start)", Vector) = (0, 1, 0, 0)
        _RevealCone("Reveal Cone (cos, sin, offset)", Vector) = (-1, 0, 100000, 0)
        [HDR] _RevealEdgeColor("Reveal Edge Color", Color) = (0.6, 1.6, 2.4, 1)
        _RevealEdgeWidth("Reveal Edge Width", Float) = 0.03
        _RevealBlend("Reveal Blend Width", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "UniversalMaterialType" = "Unlit" "IgnoreProjector" = "True" }
        LOD 100

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            half4 _EmissionColor;
            half _Cutoff;
            float _RevealFront;
            float _RevealDir;
            float4 _RevealCenter;
            float4 _RevealNoise;
            half4 _RevealEdgeColor;
            float _RevealEdgeWidth;
            float4 _RevealAxis;
            float4 _RevealCone;
            float _RevealBlend;
            half _SectionFaces;
            half _CutoutExempt;
        CBUFFER_END

        // Global, set by UnlitModelLighting.Shading. Never set = 0 = pure unlit.
        half _ShowcaseUnlitShading;
        // Global, set by CutoutVolume.
        half4 _CutoutSectionColor;

        // Declares _BaseMap / _EmissionMap (+ samplers), Alpha() and SampleAlbedoAlpha().
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/SurfaceInput.hlsl"
        #include "RevealShape.hlsl"
        #include "Cutout.hlsl"

        // How far a pixel is behind the reveal front (>= 0 = revealed).
        #define RevealBehind(positionWS) (-(RevealOffset((positionWS), _RevealCenter, _RevealDir, _RevealFront, _RevealAxis, _RevealCone) + RevealEdgeNoise((positionWS), _RevealNoise, _Time.y)))

        // pixel = SV_POSITION.xy, for the blend dither (see RevealClipSolid).
        inline void ClipReveal(float3 positionWS, float2 pixel)
        {
        #if defined(_SHOWCASE_REVEAL)
            RevealClipSolid(RevealBehind(positionWS), _RevealBlend, pixel);
        #endif
        }

        inline void ClipCutout(float3 positionWS)
        {
        #if defined(_SHOWCASE_CUTOUT)
            if (_CutoutExempt < 0.5h) clip(CutoutDistance(positionWS, -1));
        #endif
        }

        inline void ClipAlpha(float2 uv)
        {
        #if defined(_ALPHATEST_ON)
            Alpha(SampleAlbedoAlpha(uv, TEXTURE2D_ARGS(_BaseMap, sampler_BaseMap)).a, _BaseColor, _Cutoff);
        #endif
        }

        // Depth / depth-normals share one vertex program.
        struct DepthAttributes
        {
            float4 positionOS : POSITION;
            float3 normalOS   : NORMAL;
            float2 texcoord   : TEXCOORD0;
        };

        struct DepthVaryings
        {
            float2 uv         : TEXCOORD0;
            float3 positionWS : TEXCOORD1;
            half3  normalWS   : TEXCOORD2;
            float4 positionCS : SV_POSITION;
        };

        DepthVaryings DepthVertex(DepthAttributes input)
        {
            DepthVaryings o = (DepthVaryings)0;
            o.uv = TRANSFORM_TEX(input.texcoord, _BaseMap);
            o.positionWS = TransformObjectToWorld(input.positionOS.xyz);
            o.normalWS = TransformObjectToWorldNormal(input.normalOS);
            o.positionCS = TransformWorldToHClip(o.positionWS);
            return o;
        }
        ENDHLSL

        Pass
        {
            Name "Unlit"
            // ForwardOnly: drawn by Forward, Forward+ and (as a forward object) Deferred renderers.
            Tags { "LightMode" = "UniversalForwardOnly" }

            Blend [_SrcBlend] [_DstBlend]
            ZWrite [_ZWrite]
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex UnlitVertex
            #pragma fragment UnlitFragment
            #pragma multi_compile_local _ _ALPHATEST_ON
            #pragma multi_compile_local _ _SHOWCASE_REVEAL
            #pragma multi_compile_fragment _ _SHOWCASE_CUTOUT
            #pragma multi_compile_fog

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 texcoord   : TEXCOORD0;
            };

            struct Varyings
            {
                float2 uv         : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                half3  normalWS   : TEXCOORD2;
                half   fogFactor  : TEXCOORD3;
                float4 positionCS : SV_POSITION;
            };

            Varyings UnlitVertex(Attributes input)
            {
                Varyings o;
                o.uv = TRANSFORM_TEX(input.texcoord, _BaseMap);
                o.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.fogFactor = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 UnlitFragment(Varyings input
            #if defined(_SHOWCASE_CUTOUT)
                , bool front : SV_IsFrontFace
            #endif
            ) : SV_Target
            {
            #if defined(_SHOWCASE_REVEAL)
                float revealBehind = RevealBehind(input.positionWS);
                RevealClipSolid(revealBehind, _RevealBlend, input.positionCS.xy);
            #endif

                half4 albedo = SampleAlbedoAlpha(input.uv, TEXTURE2D_ARGS(_BaseMap, sampler_BaseMap)) * _BaseColor;
            #if defined(_ALPHATEST_ON)
                clip(albedo.a - _Cutoff);
            #endif
                ClipCutout(input.positionWS);

                // Camera headlight: abs() so flipped normals / double-sided faces of unknown remote meshes shade
                // the same as front faces. Uniform branch: no cost when shading is off.
                half shade = 1.0h;
                if (_ShowcaseUnlitShading > 0.0h)
                {
                    half3 n = NormalizeNormalPerPixel(input.normalWS);
                    half3 v = (half3)GetWorldSpaceNormalizeViewDir(input.positionWS);
                    shade = lerp(1.0h - _ShowcaseUnlitShading, 1.0h, abs(dot(n, v)));
                }

                half3 color = albedo.rgb * shade;
                color += SAMPLE_TEXTURE2D(_EmissionMap, sampler_EmissionMap, input.uv).rgb * _EmissionColor.rgb;

            #if defined(_SHOWCASE_CUTOUT)
                if (!front && _SectionFaces > 0.5h && _CutoutExempt < 0.5h) color = _CutoutSectionColor.rgb;
            #endif

            #if defined(_SHOWCASE_REVEAL)
                half edge = 1.0h - saturate(revealBehind / max(_RevealEdgeWidth, 1e-4));
                color += _RevealEdgeColor.rgb * (edge * edge);
            #endif

                color = MixFog(color, input.fogFactor);
                return half4(color, albedo.a);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex UnlitShadowVertex
            #pragma fragment UnlitShadowFragment
            #pragma multi_compile_local _ _ALPHATEST_ON
            #pragma multi_compile_local _ _SHOWCASE_REVEAL
            #pragma multi_compile_fragment _ _SHOWCASE_CUTOUT
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            // Attributes + GetShadowPositionHClip (shadow bias), reads _BaseMap_ST/_BaseColor/_Cutoff from above.
            #include "Packages/com.unity.render-pipelines.universal/Shaders/ShadowCasterPass.hlsl"

            struct ShadowVaryings
            {
                float2 uv         : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float4 positionCS : SV_POSITION;
            };

            ShadowVaryings UnlitShadowVertex(Attributes input)
            {
                ShadowVaryings o;
                o.uv = TRANSFORM_TEX(input.texcoord, _BaseMap);
                o.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                o.positionCS = GetShadowPositionHClip(input);
                return o;
            }

            half4 UnlitShadowFragment(ShadowVaryings input) : SV_TARGET
            {
                ClipReveal(input.positionWS, input.positionCS.xy);
                ClipAlpha(input.uv);
                ClipCutout(input.positionWS);
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask R
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex DepthVertex
            #pragma fragment DepthFragment
            #pragma multi_compile_local _ _ALPHATEST_ON
            #pragma multi_compile_local _ _SHOWCASE_REVEAL
            #pragma multi_compile_fragment _ _SHOWCASE_CUTOUT

            half DepthFragment(DepthVaryings input) : SV_TARGET
            {
                ClipReveal(input.positionWS, input.positionCS.xy);
                ClipAlpha(input.uv);
                ClipCutout(input.positionWS);
                return input.positionCS.z;
            }
            ENDHLSL
        }

        Pass
        {
            // Same name/tag as URP/Unlit: picked up by the depth-normals prepass (SSAO etc.) in every rendering mode.
            Name "DepthNormalsOnly"
            Tags { "LightMode" = "DepthNormalsOnly" }

            ZWrite On
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex DepthVertex
            #pragma fragment DepthNormalsFragment
            #pragma multi_compile_local _ _ALPHATEST_ON
            #pragma multi_compile_local _ _SHOWCASE_REVEAL
            #pragma multi_compile_fragment _ _SHOWCASE_CUTOUT

            half4 DepthNormalsFragment(DepthVaryings input) : SV_TARGET
            {
                ClipReveal(input.positionWS, input.positionCS.xy);
                ClipAlpha(input.uv);
                ClipCutout(input.positionWS);
                return half4(NormalizeNormalPerPixel(input.normalWS), 0.0);
            }
            ENDHLSL
        }
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
