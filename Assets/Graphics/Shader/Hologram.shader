// Additive hologram with fresnel rim, world-space scanlines, flicker and a glowing leading edge.
// Visible only inside the band between the solid front and the hologram front: past _SolidFront and not
// past _HoloFront along world Y (vertical) or the distance to _RevealCenter (spherical), or between
// the _HoloCone and _SolidCone scan surfaces (cone). See RevealShape.hlsl. The true material (RevealLit) shows
// behind the band and nothing shows ahead of it. The band reaches _RevealBlend past the solid front and fades
// out there while the true material fades in (cross-fade, see RevealSolidCoverage).
Shader "Showcase/Hologram"
{
    Properties
    {
        [HDR] _HoloColor("Hologram Color", Color) = (0.15, 0.75, 1.6, 1)
        _BaseOpacity("Base Opacity", Range(0, 1)) = 0.12
        _FresnelPower("Fresnel Power", Range(0.5, 8)) = 2.5
        _FresnelStrength("Fresnel Strength", Range(0, 4)) = 1.4

        _ScanlineDensity("Scanlines Per Unit", Float) = 30
        _ScanlineSpeed("Scanline Speed", Float) = 0.6
        _ScanlineStrength("Scanline Strength", Range(0, 1)) = 0.6

        _FlickerSpeed("Flicker Speed", Float) = 18
        _FlickerStrength("Flicker Strength", Range(0, 1)) = 0.15

        [HDR] _EdgeColor("Leading Edge Color", Color) = (1.2, 2.4, 3.2, 1)
        _EdgeWidth("Leading Edge Width", Float) = 0.05

        // Driven by HologramReveal
        _HoloFront("Holo Front", Float) = 100000
        _SolidFront("Solid Front", Float) = -100000
        _RevealDir("Reveal Direction (+1 up/outward, -1 down/inward)", Float) = 1
        _RevealCenter("Reveal Center (xyz, w: 0 vertical, 1 spherical, 2 cone)", Vector) = (0, 0, 0, 0)
        _RevealNoise("Reveal Edge Noise (scale, amplitude, speed)", Vector) = (1.5, 0, 0.4, 0)
        _RevealAxis("Reveal Cone Axis (toward the sweep start)", Vector) = (0, 1, 0, 0)
        _HoloCone("Holo Cone (cos, sin, offset)", Vector) = (-1, 0, 100000, 0)
        _SolidCone("Solid Cone (cos, sin, offset)", Vector) = (1, 0, -100000, 0)
        _RevealBlend("Real Material Blend Width", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _HoloColor;
            half  _BaseOpacity;
            half  _FresnelPower;
            half  _FresnelStrength;
            float _ScanlineDensity;
            float _ScanlineSpeed;
            half  _ScanlineStrength;
            float _FlickerSpeed;
            half  _FlickerStrength;
            half4 _EdgeColor;
            float _EdgeWidth;
            float _HoloFront;
            float _SolidFront;
            float _RevealDir;
            float4 _RevealCenter;
            float4 _RevealNoise;
            float4 _RevealAxis;
            float4 _HoloCone;
            float4 _SolidCone;
            float _RevealBlend;
        CBUFFER_END

        #include "RevealShape.hlsl"

        struct Attributes
        {
            float4 positionOS : POSITION;
            float3 normalOS   : NORMAL;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float3 positionWS : TEXCOORD0;
            half3  normalWS   : TEXCOORD1;
            UNITY_VERTEX_INPUT_INSTANCE_ID
            UNITY_VERTEX_OUTPUT_STEREO
        };

        Varyings HoloVertex(Attributes input)
        {
            Varyings o = (Varyings)0;
            UNITY_SETUP_INSTANCE_ID(input);
            UNITY_TRANSFER_INSTANCE_ID(input, o);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
            o.positionWS = TransformObjectToWorld(input.positionOS.xyz);
            o.normalWS = TransformObjectToWorldNormal(input.normalOS);
            o.positionCS = TransformWorldToHClip(o.positionWS);
            return o;
        }

        // Clips everything outside the hologram band and returns how far the pixel is behind the hologram
        // front (>= 0, world units for spherical/cone): 0 = right on the leading edge.
        // fade: 1 in the band, falling to 0 across the blend zone where the true material takes over.
        float ClipToBand(float3 positionWS, out half fade)
        {
            float n = RevealEdgeNoise(positionWS, _RevealNoise, _Time.y);
            float behindHolo = -(RevealOffset(positionWS, _RevealCenter, _RevealDir, _HoloFront, _RevealAxis, _HoloCone) + n);
            float behindSolid = -(RevealOffset(positionWS, _RevealCenter, _RevealDir, _SolidFront, _RevealAxis, _SolidCone) + n);
            fade = (half)(1.0 - RevealSolidCoverage(behindSolid, _RevealBlend));
            clip(behindHolo);
            clip(fade > 0.0h ? 1.0 : -1.0);
            return behindHolo;
        }
        ENDHLSL

        // Optional depth prepass: hides the hologram's own back/inner faces for a cleaner shell.
        // HologramReveal toggles it with Material.SetShaderPassEnabled("SRPDefaultUnlit", ...).
        Pass
        {
            Name "HoloDepth"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            ZWrite On
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex HoloVertex
            #pragma fragment HoloDepthFragment
            #pragma multi_compile_instancing

            half4 HoloDepthFragment(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                half fade;
                ClipToBand(input.positionWS, fade);
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "HoloForward"
            Tags { "LightMode" = "UniversalForward" }
            Blend One One
            ZWrite Off
            ZTest LEqual
            Cull Back

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex HoloVertex
            #pragma fragment HoloFragment
            #pragma multi_compile_instancing

            half4 HoloFragment(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                half fade;
                float behindHolo = ClipToBand(input.positionWS, fade);

                half3 n = normalize(input.normalWS);
                half3 v = GetWorldSpaceNormalizeViewDir(input.positionWS);
                half fresnel = pow(1.0h - saturate(dot(n, v)), _FresnelPower) * _FresnelStrength;

                float scanPhase = input.positionWS.y * _ScanlineDensity - _Time.y * _ScanlineSpeed;
                half scan = 0.5h + 0.5h * sin(scanPhase * 6.2831853);
                half scanMask = lerp(1.0h, scan, _ScanlineStrength);

                // Stepped hash noise: cheap, deterministic per time slice.
                float flickerSeed = floor(_Time.y * _FlickerSpeed);
                half flicker = 1.0h - _FlickerStrength * frac(sin(flickerSeed * 12.9898) * 43758.5453);

                half edge = 1.0h - saturate(behindHolo / max(_EdgeWidth, 1e-4));
                edge *= edge;

                half3 col = _HoloColor.rgb * (_BaseOpacity + fresnel) * scanMask * flicker
                          + _EdgeColor.rgb * edge;
                return half4(col * fade, 1.0h);
            }
            ENDHLSL
        }
    }
}
