// Soft steam puffs carried along a baked path: the FlowBubbles mesh (one draw call, nothing on the CPU per frame), but
// drawn as blurry clouds that grow and thin out on their way instead of bubbles. Only inside _FlowSpan.
// WebGL2: vertex texture fetch with exact texel loads. Puffs overlap, so keep the count low (a few dozen per path).
Shader "Showcase/SteamPuffs"
{
    Properties
    {
        _SteamColor("Steam Color (alpha: opacity)", Color) = (0.95, 0.98, 1.0, 0.35)
        [NoScaleOffset] _DetailMap("Detail (B height)", 2D) = "gray" {}
        _DetailScale("Detail Scale", Range(0.05, 1)) = 0.22
        _Contrast("Wisp Contrast", Range(0, 4)) = 2.5
        _Growth("Growth Along The Path", Range(0, 2)) = 0.6
        _FrontFade("Front Fade (units)", Float) = 0.5

        // Driven by FlowPath and FlowBubbles
        [HideInInspector] [NoScaleOffset] _FlowLookup("Flow Lookup", 2D) = "black" {}
        [HideInInspector] _FlowLookupSize("Flow Lookup Size", Float) = 2
        [HideInInspector] _FlowLength("Flow Length", Float) = 1
        [HideInInspector] _FlowSpeed("Flow Speed", Float) = 0.6
        [HideInInspector] _FlowPhase("Flow Phase", Float) = 0
        [HideInInspector] _FlowSpan("Flow Span (tail, head)", Vector) = (-1000, 1000, 0, 0)
        [HideInInspector] _BubbleSize("Puff Size (min, max)", Vector) = (0.1, 0.3, 0, 0)
        [HideInInspector] _BubbleMotion("Puff Motion (speed variation, wobble, wobble speed)", Vector) = (0.35, 0.12, 3.14, 0)
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent+1" "IgnoreProjector" = "True" "DisableBatching" = "True" }

        Pass
        {
            Name "PuffsForward"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex PuffVertex
            #pragma fragment PuffFragment
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_DetailMap);
            SAMPLER(sampler_DetailMap);
            TEXTURE2D_FLOAT(_FlowLookup);

            CBUFFER_START(UnityPerMaterial)
                half4 _SteamColor;
                float _DetailScale;
                half  _Contrast;
                float _Growth;
                float _FrontFade;
                float _FlowLookupSize;
                float _FlowLength;
                float _FlowSpeed;
                float _FlowPhase;
                float4 _FlowSpan;
                float4 _BubbleSize;
                float4 _BubbleMotion;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;    // quad corner, -1..1
                float4 seeds      : TEXCOORD0;   // start along path, angle, distance from centre, size
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float4 uv         : TEXCOORD0;   // place on the quad, detail uv
                half2  fadeFog    : TEXCOORD1;
            };

            float4 LookupRow(int row, int texel, float blend)
            {
                return lerp(LOAD_TEXTURE2D_LOD(_FlowLookup, int2(texel, row), 0),
                            LOAD_TEXTURE2D_LOD(_FlowLookup, int2(texel + 1, row), 0), blend);
            }

            Varyings PuffVertex(Attributes input)
            {
                Varyings o = (Varyings)0;
                float4 seeds = input.seeds;

                float speed = 1.0 + (frac(seeds.y * 7.13 + seeds.w * 3.7) * 2.0 - 1.0) * _BubbleMotion.x;
                float travelled = seeds.x + (_FlowPhase + _Time.y * _FlowSpeed) * speed / _FlowLength;
                float lap = floor(travelled);
                float t = travelled - lap;

                // Invisible ones (ends of the path, not filled yet) collapse to a point: no overdraw.
                float2 inside = float2(t - _FlowSpan.x, _FlowSpan.y - t) * _FlowLength / _FrontFade;
                float toEnd = min(t, 1.0 - t) * 6.0;
                float fade = saturate(inside.x) * saturate(inside.y) * saturate(toEnd);
                if (fade <= 0.0)
                {
                    o.positionCS = float4(2, 2, 2, 1);
                    return o;
                }

                float x = t * (_FlowLookupSize - 1.0);
                int texel = (int)min(floor(x), _FlowLookupSize - 2.0);
                float blend = x - texel;
                float4 center = LookupRow(0, texel, blend);
                float3 normal = LookupRow(1, texel, blend).xyz;
                float3 binormal = LookupRow(2, texel, blend).xyz;

                // Stays inside the tube, whatever its size.
                float size = lerp(_BubbleSize.x, _BubbleSize.y, seeds.w) * (1.0 + _Growth * t);
                size = min(size, center.w * 0.8);
                // Nor past its ends, where a casing wall may be.
                size = min(size, min(t, 1.0 - t) * _FlowLength);

                float sinA, cosA;
                sincos((seeds.y + frac(lap * 0.618034)) * TWO_PI, sinA, cosA);
                float2 offset = float2(cosA, sinA) * sqrt(seeds.z);
                float wobblePhase = _Time.y * _BubbleMotion.z * (0.7 + 0.6 * seeds.z);
                offset += _BubbleMotion.y * float2(sin(wobblePhase + seeds.x * 43.0), cos(wobblePhase * 0.83 + seeds.y * 29.0));
                offset /= max(1.0, length(offset));
                offset *= center.w - size;

                float3 positionWS = TransformObjectToWorld(center.xyz + normal * offset.x + binormal * offset.y);
                float3 positionVS = TransformWorldToView(positionWS);
                size *= length(TransformObjectToWorldDir(float3(1, 0, 0), false));

                // Each puff turns slowly at its own angle.
                float sinR, cosR;
                sincos(seeds.z * TWO_PI + _Time.y * (seeds.w - 0.5) * 0.8, sinR, cosR);
                float2 corner = input.positionOS.xy;
                positionVS.xy += float2(corner.x * cosR - corner.y * sinR, corner.x * sinR + corner.y * cosR) * size;

                o.positionCS = TransformWViewToHClip(positionVS);
                o.uv = float4(corner, corner * _DetailScale + float2(seeds.y, seeds.x) * 7.0 + t * 0.25);
                o.fadeFog = half2(fade * (1.0 - 0.35 * t), ComputeFogFactor(o.positionCS.z));
                return o;
            }

            half4 PuffFragment(Varyings input) : SV_Target
            {
                half falloff = saturate(1.0h - (half)dot(input.uv.xy, input.uv.xy));
                half detail = SAMPLE_TEXTURE2D(_DetailMap, sampler_DetailMap, input.uv.zw).b;
                half wisps = saturate(0.5h + (detail - 0.5h) * _Contrast);
                half alpha = _SteamColor.a * input.fadeFog.x * falloff * falloff * (0.3h + 0.7h * wisps);
                half3 color = MixFogColor(_SteamColor.rgb * alpha, unity_FogColor.rgb * alpha, input.fadeFog.y);
                return half4(color, alpha);
            }
            ENDHLSL
        }
    }
}
