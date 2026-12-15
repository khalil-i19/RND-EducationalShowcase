// Photo studio skybox: seamless backdrop (floor -> wall -> ceiling), an even glow around the horizon, and two
// rectangular softboxes (key + fill). The backdrop is the same from every angle; only the softboxes have a direction.
//
// Bake-safe (Tools/Rendering/Bake Skybox To Cubemap, reflection probes, ambient): the colour depends only on the
// view direction. No time, camera position, screen size, scene light or depth input, so every cubemap face lines up
// and a bake matches the live sky. Keep it at one pass: Unity draws a 6-pass skybox as a 6-sided one.
// An LDR (PNG) bake clips values above 1; use the baker's HDR option to keep softbox intensities for reflections.
//
// WebGL 2: target 2.0, no textures, no keywords. Softbox axes are computed per vertex.
Shader "Skybox/Photo Studio"
{
    Properties
    {
        [Header(Backdrop)]
        _FloorColor("Floor", Color) = (0.50, 0.51, 0.53, 1)
        _WallColor("Wall", Color) = (0.80, 0.81, 0.83, 1)
        _CeilingColor("Ceiling", Color) = (0.36, 0.37, 0.40, 1)
        _Horizon("Horizon Height", Range(-0.5, 0.5)) = -0.05
        _Sweep("Floor To Wall Softness", Range(0.01, 1)) = 0.35

        [Header(Horizon Glow)]
        _GlowColor("Color", Color) = (1, 1, 1, 1)
        _GlowIntensity("Intensity", Range(0, 2)) = 0.2
        _GlowSize("Size", Range(0.05, 1)) = 0.35

        [Header(Key Softbox)]
        _KeyColor("Color", Color) = (1, 0.98, 0.95, 1)
        _KeyIntensity("Intensity", Range(0, 10)) = 1.5
        _KeyYaw("Yaw", Range(-180, 180)) = -40
        _KeyPitch("Pitch", Range(-90, 90)) = 50
        _KeyWidth("Width", Range(0.01, 2)) = 0.45
        _KeyHeight("Height", Range(0.01, 2)) = 0.3

        [Header(Fill Softbox)]
        _FillColor("Color", Color) = (0.92, 0.96, 1, 1)
        _FillIntensity("Intensity", Range(0, 10)) = 0.8
        _FillYaw("Yaw", Range(-180, 180)) = 130
        _FillPitch("Pitch", Range(-90, 90)) = 45
        _FillWidth("Width", Range(0.01, 2)) = 0.2
        _FillHeight("Height", Range(0.01, 2)) = 0.45

        [Header(Output)]
        _SoftboxSoftness("Softbox Edge Softness", Range(0.005, 1)) = 0.08
        _Exposure("Exposure", Range(0, 8)) = 1
        _Rotation("Rotation", Range(0, 360)) = 0
        _Dither("Dither (hides 8-bit banding)", Range(0, 2)) = 1
    }

    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Cull Off
        ZWrite Off

        Pass
        {
            Name "PhotoStudioSkybox"

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _FloorColor;
                half4 _WallColor;
                half4 _CeilingColor;
                half4 _GlowColor;
                half4 _KeyColor;
                half4 _FillColor;
                float _Horizon;
                float _Sweep;
                float _GlowIntensity;
                float _GlowSize;
                float _KeyIntensity;
                float _KeyYaw;
                float _KeyPitch;
                float _KeyWidth;
                float _KeyHeight;
                float _FillIntensity;
                float _FillYaw;
                float _FillPitch;
                float _FillWidth;
                float _FillHeight;
                float _SoftboxSoftness;
                float _Exposure;
                float _Rotation;
                float _Dither;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 direction : TEXCOORD0; // not normalized
                float3 keyLocal : TEXCOORD1;  // direction in softbox space: right, up, forward
                float3 fillLocal : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            // Linear in dir, so it interpolates exactly and the fragment shader needs no trigonometry.
            float3 ToSoftboxSpace(float3 dir, float yaw, float pitch)
            {
                float sy, cy, sp, cp;
                sincos(radians(yaw), sy, cy);
                sincos(radians(pitch), sp, cp);
                float3 right = float3(cy, 0.0, -sy);
                float3 up = float3(-sp * sy, cp, -sp * cy);
                float3 forward = float3(sy * cp, sp, cy * cp);
                return float3(dot(dir, right), dot(dir, up), dot(dir, forward));
            }

            // Rectangle on the plane facing the softbox, with soft edges. Half size in tangent units (1 = 45 degrees).
            half Softbox(float3 local, float2 halfSize)
            {
                float2 p = abs(local.xy) / max(local.z, 1e-4);
                float2 q = p - halfSize;
                float dist = length(max(q, 0.0)) + min(max(q.x, q.y), 0.0);
                float mask = 1.0 - smoothstep(-_SoftboxSoftness, _SoftboxSoftness, dist);
                // Nothing behind the plane.
                return (half)(mask * step(1e-4, local.z));
            }

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                float3 pos = input.positionOS.xyz;
                output.positionCS = TransformObjectToHClip(pos);

                // Same direction of rotation as Skybox/Cubemap.
                float s, c;
                sincos(radians(_Rotation), s, c);
                float3 dir = float3(c * pos.x + s * pos.z, pos.y, c * pos.z - s * pos.x);

                output.direction = dir;
                output.keyLocal = ToSoftboxSpace(dir, _KeyYaw, _KeyPitch);
                output.fillLocal = ToSoftboxSpace(dir, _FillYaw, _FillPitch);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float height = normalize(input.direction).y - _Horizon;

                float3 color = lerp(_FloorColor.rgb, _WallColor.rgb, smoothstep(-_Sweep, _Sweep, height));
                color = lerp(color, _CeilingColor.rgb, smoothstep(0.0, 1.0 - _Horizon, height));

                float glow = height / _GlowSize;
                color += _GlowColor.rgb * (_GlowIntensity * exp2(-glow * glow));

                color += _KeyColor.rgb * (_KeyIntensity * Softbox(input.keyLocal, float2(_KeyWidth, _KeyHeight)));
                color += _FillColor.rgb * (_FillIntensity * Softbox(input.fillLocal, float2(_FillWidth, _FillHeight)));
                color *= _Exposure;

                // About one 8-bit step of noise, added in approximate sRGB (gamma 2) so it is even in darks and lights.
                float noise = InterleavedGradientNoise(input.positionCS.xy, 0) - 0.5;
                color = max(sqrt(max(color, 0.0)) + noise * _Dither / 255.0, 0.0);
                return half4(color * color, 1.0);
            }
            ENDHLSL
        }
    }

    Fallback Off
}
