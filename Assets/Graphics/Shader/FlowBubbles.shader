// Air bubbles carried along a baked path (see FlowBubbles / FlowPathLookup). Every quad finds its own place in the
// vertex shader: position along the path from its seed and time, then centre, radius and frame from the lookup.
// WebGL2: plain vertex texture fetch with exact texel loads, no compute, no instancing, no float filtering.
Shader "Showcase/FlowBubbles"
{
    Properties
    {
        _BodyColor("Body Color (alpha: opacity)", Color) = (0.75, 0.92, 1.0, 0.10)
        _RimColor("Rim Color (alpha: opacity)", Color) = (0.90, 0.98, 1.0, 0.85)
        _RimPower("Rim Power", Range(0.5, 8)) = 2.2
        _Highlight("Highlight", Range(0, 2)) = 1
        [ToggleUI] _ReceiveCutout("Cut By Cutout Volumes", Float) = 1

        // Driven by FlowPath and FlowBubbles
        [HideInInspector] [NoScaleOffset] _FlowLookup("Flow Lookup", 2D) = "black" {}
        [HideInInspector] _FlowLookupSize("Flow Lookup Size", Float) = 2
        [HideInInspector] _FlowLength("Flow Length", Float) = 1
        [HideInInspector] _FlowSpeed("Flow Speed", Float) = 0.6
        [HideInInspector] _FlowPhase("Flow Phase", Float) = 0
        [HideInInspector] _FlowClosed("Flow Closed", Float) = 0
        [HideInInspector] _BubbleSize("Bubble Size (min, max)", Vector) = (0.008, 0.035, 0, 0)
        [HideInInspector] _BubbleMotion("Bubble Motion (speed variation, wobble, wobble speed)", Vector) = (0.35, 0.12, 3.14, 0)
    }

    SubShader
    {
        // Before the water surface (Transparent), which then tints them.
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent-10" "IgnoreProjector" = "True" "DisableBatching" = "True" }

        Pass
        {
            Name "BubblesForward"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex BubbleVertex
            #pragma fragment BubbleFragment
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Cutout.hlsl"

            TEXTURE2D_FLOAT(_FlowLookup);

            CBUFFER_START(UnityPerMaterial)
                half4 _BodyColor;
                half4 _RimColor;
                half  _RimPower;
                half  _Highlight;
                float _ReceiveCutout;
                float _FlowLookupSize;
                float _FlowLength;
                float _FlowSpeed;
                float _FlowPhase;
                float _FlowClosed;
                float4 _BubbleSize;
                float4 _BubbleMotion;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;    // quad corner, -1..1
                float4 seeds      : TEXCOORD0;   // start along path, angle, distance from centre, size
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half3  uvFog      : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float4 LookupRow(int row, int texel, float blend)
            {
                return lerp(LOAD_TEXTURE2D_LOD(_FlowLookup, int2(texel, row), 0),
                            LOAD_TEXTURE2D_LOD(_FlowLookup, int2(texel + 1, row), 0), blend);
            }

            Varyings BubbleVertex(Attributes input)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float4 seeds = input.seeds;
                float sizeSeed = seeds.w * seeds.w;   // mostly small ones

                // On a closed path everything wraps invisibly. On an open one each lap takes another angle, so
                // the same bubbles don't visibly repeat.
                float speed = 1.0 + (frac(seeds.y * 7.13 + seeds.w * 3.7) * 2.0 - 1.0) * _BubbleMotion.x;
                float travelled = seeds.x + (_FlowPhase + _Time.y * _FlowSpeed) * speed / _FlowLength;
                float lap = floor(travelled);
                float t = travelled - lap;
                float angleSeed = seeds.y + (_FlowClosed > 0.5 ? 0.0 : frac(lap * 0.618034));

                float x = t * (_FlowLookupSize - 1.0);
                int texel = (int)min(floor(x), _FlowLookupSize - 2.0);
                float blend = x - texel;
                float4 center = LookupRow(0, texel, blend);
                float3 normal = LookupRow(1, texel, blend).xyz;
                float3 binormal = LookupRow(2, texel, blend).xyz;

                float size = min(lerp(_BubbleSize.x, _BubbleSize.y, sizeSeed), center.w * 0.45);

                // Grow in and shrink out at open ends instead of popping (and never poke through the caps).
                float toEnd = min(t, 1.0 - t) * _FlowLength;
                size *= _FlowClosed > 0.5 ? 1.0 : saturate(toEnd / max(size * 4.0, 1e-5));

                float sinA, cosA;
                sincos((angleSeed) * TWO_PI, sinA, cosA);
                float2 offset = float2(cosA, sinA) * sqrt(seeds.z);
                float wobblePhase = _Time.y * _BubbleMotion.z * (0.7 + 0.6 * seeds.z);
                offset += _BubbleMotion.y * float2(sin(wobblePhase + seeds.x * 43.0), cos(wobblePhase * 0.83 + seeds.y * 29.0));
                offset /= max(1.0, length(offset));   // stay inside the unit disc
                offset *= center.w - size;

                float3 positionOS = center.xyz + normal * offset.x + binormal * offset.y;
                float3 positionWS = TransformObjectToWorld(positionOS);
                float3 positionVS = TransformWorldToView(positionWS);
                float objectScale = length(TransformObjectToWorldDir(float3(1, 0, 0), false));
                size *= objectScale;

                // Shrink away at a cut, so bubbles never stick out of the cut face.
                if (_ReceiveCutout > 0.5) size = min(size, max(0.0, CutoutDistance(positionWS, -1)));
                positionVS.xy += input.positionOS.xy * size;

                o.positionCS = TransformWViewToHClip(positionVS);
                o.uvFog = half3(input.positionOS.xy, ComputeFogFactor(o.positionCS.z));
                return o;
            }

            half4 BubbleFragment(Varyings input) : SV_Target
            {
                half2 uv = input.uvFog.xy;
                half r = length(uv);
                half pixel = max(fwidth(r), 1e-3h);
                half coverage = saturate((1.0h - r) / pixel);

                // The quad stands in for a sphere seen from the front.
                half z = sqrt(saturate(1.0h - r * r));
                half rim = pow(1.0h - z, _RimPower);
                half4 color = lerp(_BodyColor, _RimColor, rim);
                color.rgb *= color.a;

                // Window glint top left, and its weaker refraction on the opposite side.
                half3 n = half3(uv, z);
                half glint = pow(saturate(dot(n, half3(-0.40h, 0.56h, 0.725h))), 60.0h)
                           + 0.35h * pow(saturate(dot(n, half3(0.45h, -0.60h, 0.661h))), 14.0h);
                color += half4(glint.xxx, glint * 0.6h) * _Highlight;
                color.a = saturate(color.a);

                color.rgb = MixFogColor(color.rgb, unity_FogColor.rgb * color.a, input.uvFog.z);
                return color * coverage;
            }
            ENDHLSL
        }
    }
}
