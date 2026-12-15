// Global "replacement" hologram for SphereTransitionFeature.
// The feature redraws every opaque renderer on its layer mask with this material as an override,
// right after the opaque pass. Because it is the same geometry it lands at the same depth
// (ZTest LEqual), so on the hologram side of the sphere it paints over the real material and
// on the other side it is clipped away. No per-object setup, works with any mesh/material/hierarchy.
//
// Sphere state is global (set by SphereTransition):
//   _SphereTransition        xyz = world center, w = radius
//   _SphereTransitionInvert  0 = hologram inside the sphere, 1 = hologram outside it
//
// Output is premultiplied (Blend One OneMinusSrcAlpha):
//   hologram side -> alpha = _Cover (1 hides the real material completely)
//   edge band     -> alpha = 0, additive glow on whichever material is underneath
Shader "Showcase/SphereTransitionHologram"
{
    Properties
    {
        _FillColor("Fill Color", Color) = (0.01, 0.03, 0.06, 1)
        _Cover("Cover (1 = hide real material)", Range(0, 1)) = 1

        [HDR] _HoloColor("Hologram Color", Color) = (0.15, 0.75, 1.6, 1)
        _BaseOpacity("Base Opacity", Range(0, 1)) = 0.12
        _FresnelPower("Fresnel Power", Range(0.5, 8)) = 2.5
        _FresnelStrength("Fresnel Strength", Range(0, 4)) = 1.4

        _ScanlineDensity("Scanlines Per Unit", Float) = 30
        _ScanlineSpeed("Scanline Speed", Float) = 0.6
        _ScanlineStrength("Scanline Strength", Range(0, 1)) = 0.6

        _FlickerSpeed("Flicker Speed", Float) = 18
        _FlickerStrength("Flicker Strength", Range(0, 1)) = 0.15

        [HDR] _EdgeColor("Edge Color", Color) = (1.2, 2.4, 3.2, 1)
        _EdgeWidth("Edge Width (world units)", Float) = 0.35
        _EdgeNoiseScale("Edge Noise Scale", Float) = 0.6
        _EdgeNoiseAmplitude("Edge Noise Amplitude (world units)", Float) = 0.8
        _EdgeNoiseSpeed("Edge Noise Speed", Float) = 0.4

        [Enum(UnityEngine.Rendering.CullMode)] _Cull("Cull", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }

        Pass
        {
            Name "SphereTransitionHologram"

            Blend One OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            // Off by default so double-sided originals (planes, foliage cards) are covered from behind too.
            // Hidden back faces are still rejected by the depth test before shading.
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _FillColor;
                half  _Cover;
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
                float _EdgeNoiseScale;
                float _EdgeNoiseAmplitude;
                float _EdgeNoiseSpeed;
                float _Cull;
            CBUFFER_END

            // Globals (outside UnityPerMaterial, so the SRP Batcher is unaffected).
            float4 _SphereTransition;
            float  _SphereTransitionInvert;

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

            Varyings Vert(Attributes input)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                // Same transform path as URP Lit/Unlit, so the depth matches the original draw exactly.
                VertexPositionInputs pos = GetVertexPositionInputs(input.positionOS.xyz);
                o.positionWS = pos.positionWS;
                o.positionCS = pos.positionCS;
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return o;
            }

            float Hash13(float3 p)
            {
                p = frac(p * 0.1031);
                p += dot(p, p.zyx + 31.32);
                return frac((p.x + p.y) * p.z);
            }

            // Cheap 3D value noise, 0..1 (ALU only, no textures).
            float ValueNoise(float3 p)
            {
                float3 i = floor(p);
                float3 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = lerp(Hash13(i),                    Hash13(i + float3(1, 0, 0)), f.x);
                float b = lerp(Hash13(i + float3(0, 1, 0)), Hash13(i + float3(1, 1, 0)), f.x);
                float c = lerp(Hash13(i + float3(0, 0, 1)), Hash13(i + float3(1, 0, 1)), f.x);
                float d = lerp(Hash13(i + float3(0, 1, 1)), Hash13(i + float3(1, 1, 1)), f.x);
                return lerp(lerp(a, b, f.y), lerp(c, d, f.y), f.z);
            }

            half4 Frag(Varyings input, FRONT_FACE_TYPE face : FRONT_FACE_SEMANTIC) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                float3 p = input.positionWS;
                float radius = _SphereTransition.w;

                // Noisy front: two octaves, centered on 0. Amplitude fades in while the sphere is tiny so
                // the noise does not spawn blobs away from the origin at the start.
                float3 np = p * _EdgeNoiseScale + _Time.y * _EdgeNoiseSpeed;
                float n = ValueNoise(np) * 0.65 + ValueNoise(np * 2.13 + 17.0) * 0.35 - 0.5;
                float amp = _EdgeNoiseAmplitude * saturate(radius / max(_EdgeNoiseAmplitude * 2.0, 1e-4));

                // s > 0 : hologram side, s < 0 : real side (distance in world units from the front).
                float s = (radius + n * 2.0 * amp) - distance(p, _SphereTransition.xyz);
                s *= 1.0 - 2.0 * _SphereTransitionInvert;

                float edgeWidth = max(_EdgeWidth, 1e-4);
                clip(s + edgeWidth);   // real side beyond the edge glow: keep the original pixel untouched

                half edge = 1.0h - saturate(abs(s) / edgeWidth);
                edge *= edge;
                half cover = (s >= 0.0) ? _Cover : 0.0h;

                half3 n3 = normalize(input.normalWS);
                n3 = IS_FRONT_VFACE(face, n3, -n3);
                half3 v = GetWorldSpaceNormalizeViewDir(p);
                half fresnel = pow(1.0h - saturate(dot(n3, v)), _FresnelPower) * _FresnelStrength;

                float scanPhase = p.y * _ScanlineDensity - _Time.y * _ScanlineSpeed;
                half scan = 0.5h + 0.5h * sin(scanPhase * 6.2831853);
                half scanMask = lerp(1.0h, scan, _ScanlineStrength);

                float flickerSeed = floor(_Time.y * _FlickerSpeed);
                half flicker = 1.0h - _FlickerStrength * frac(sin(flickerSeed * 12.9898) * 43758.5453);

                half3 holo = _FillColor.rgb + _HoloColor.rgb * (_BaseOpacity + fresnel) * scanMask * flicker;
                half3 col = holo * cover + _EdgeColor.rgb * edge;
                return half4(col, cover);
            }
            ENDHLSL
        }
    }
}
