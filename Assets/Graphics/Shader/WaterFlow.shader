// Flowing water on a WaterTube: tinted body, rippling highlights and reflections, caustic streaks, bright rim.
// One transparent pass with two reads of one small texture and one of the reflection cubemap. Needs no depth or
// opaque texture (both off in Mobile_RPAsset, which WebGL uses), so there is no real refraction.
//
// CutoutVolumes cut the water open, and the cut is closed with a water surface: the tube mesh carries an inward facing
// cube per volume (WaterTube.AddCutSurface) that is moved onto the volume here, and only its pixels inside the baked
// path are kept. Same draw call, no stencil, no CPU work.
Shader "Showcase/WaterFlow"
{
    Properties
    {
        _WaterColor("Water Color (alpha: opacity)", Color) = (0.10, 0.45, 0.65, 0.35)
        _RimColor("Rim Color (alpha: opacity)", Color) = (0.65, 0.90, 1.0, 0.75)
        _RimPower("Rim Power", Range(0.5, 8)) = 2.5

        [NoScaleOffset] _DetailMap("Detail (RG slope, B height, A caustics)", 2D) = "gray" {}
        _TilesAround("Tiles Around", Range(1, 8)) = 2
        _TilesPerUnit("Tiles Per Unit Along", Float) = 0.8
        _RippleStrength("Ripple Strength", Range(0, 1)) = 0.35

        _CausticColor("Caustic Color", Color) = (0.75, 0.95, 1.0, 1)
        _CausticStrength("Caustic Strength", Range(0, 2)) = 0.35

        _SpecularStrength("Sun Highlight", Range(0, 4)) = 1
        _SpecularPower("Sun Highlight Sharpness", Range(8, 256)) = 90
        _ReflectionStrength("Environment Reflection", Range(0, 1)) = 0.35

        [ToggleUI] _ReceiveCutout("Cut By Cutout Volumes", Float) = 1

        // Driven by FlowPath and WaterTube
        [HideInInspector] [NoScaleOffset] _FlowLookup("Flow Lookup", 2D) = "black" {}
        [HideInInspector] _FlowLookupSize("Flow Lookup Size", Float) = 2
        [HideInInspector] _FlowSides("Flow Sides", Float) = 20
        [HideInInspector] _FlowMaxRadius("Flow Max Radius", Float) = 0.25
        [HideInInspector] _FlowLength("Flow Length", Float) = 1
        [HideInInspector] _FlowSpeed("Flow Speed", Float) = 0.6
        [HideInInspector] _FlowPhase("Flow Phase", Float) = 0
        [HideInInspector] _FlowClosed("Flow Closed", Float) = 0
    }

    SubShader
    {
        // Bubbles draw at Transparent-10, so the water tints them.
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent" "IgnoreProjector" = "True" }

        Pass
        {
            Name "WaterForward"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha   // premultiplied: highlights stay bright where the water is clear
            ZWrite Off
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex WaterVertex
            #pragma fragment WaterFragment
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Cutout.hlsl"

            TEXTURE2D(_DetailMap);
            SAMPLER(sampler_DetailMap);
            TEXTURE2D_FLOAT(_FlowLookup);

            CBUFFER_START(UnityPerMaterial)
                half4 _WaterColor;
                half4 _RimColor;
                half  _RimPower;
                float _TilesAround;
                float _TilesPerUnit;
                half  _RippleStrength;
                half4 _CausticColor;
                half  _CausticStrength;
                half  _SpecularStrength;
                half  _SpecularPower;
                half  _ReflectionStrength;
                float _FlowLength;
                float _FlowSpeed;
                float _FlowPhase;
                float _FlowClosed;
                float _ReceiveCutout;
                float _FlowLookupSize;
                float _FlowSides;
                float _FlowMaxRadius;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                float3 uv         : TEXCOORD0;   // around, along, detail mask (2+: cut surface)
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3  normalWS   : TEXCOORD1;
                half3  tangentWS  : TEXCOORD2;
                float4 uv         : TEXCOORD3;   // two detail layers; cut surface: place in units, place -1..1
                float3 maskFogCut : TEXCOORD4;   // detail mask, fog, volume index of a cut surface (-1 = tube)
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            // Whole numbers of tiles in both directions, so neither the seam nor a closed loop shows.
            float2 LayerUV(float2 uv, float2 tiles, float speed)
            {
                float travelled = (_FlowPhase + _Time.y * _FlowSpeed) * speed;
                float alongTiles = max(1.0, round(_FlowLength * tiles.y));
                return float2(uv.x * max(1.0, round(tiles.x)),
                              uv.y * alongTiles - frac(travelled / _FlowLength * alongTiles));
            }

            // Moves a cut surface vertex onto its volume.
            void PlaceCutSurface(Attributes input, inout Varyings o)
            {
                int volume = (int)(input.uv.z - 1.5);
                o.maskFogCut.z = volume;
                if (_ReceiveCutout < 0.5 || volume >= (int)_CutoutCount)
                {
                    o.positionCS = float4(2, 2, 2, 1);   // all in one point: nothing drawn
                    return;
                }

                float2 face = input.uv.xy;
                face.x *= GetOddNegativeScale();   // a mirrored tube has its culling flipped
                float3 faceX = input.tangentOS.xyz;
                float3 faceY = cross(input.normalOS, faceX);
                float3 cube = input.normalOS + faceX * face.x + faceY * face.y;
                float4 shape = _CutoutShape[volume];
                bool sphere = shape.w > 0.5;
                float3 outward = sphere ? normalize(cube) : input.normalOS;
                // Slightly larger: flat facets lie inside the true sphere, which would leave a hairline gap at the cut.
                float3 local = sphere ? outward * 1.006 : cube;

                o.positionWS = mul(_CutoutLocalToWorld[volume], float4(local * 0.5, 1.0)).xyz;
                o.positionCS = TransformWorldToHClip(o.positionWS);
                float3 normalWS = -normalize(mul(outward, (float3x3)_CutoutWorldToLocal[volume]));
                float3 aroundWS = mul((float3x3)_CutoutLocalToWorld[volume], faceX);
                o.normalWS = normalWS;
                o.tangentWS = normalize(aroundWS - normalWS * dot(aroundWS, normalWS));

                // In the tube's own units, like the pattern on its outside.
                float scale = max(length(TransformObjectToWorldDir(float3(1, 0, 0), false)), 1e-5);
                float2 size = float2(dot(shape.xyz, abs(faceX)), dot(shape.xyz, abs(faceY)));
                o.uv = float4(face * size * 0.5 / scale, face);
                // The pattern doesn't continue across the cube edges: the fragment fades it out there on a sphere.
                o.maskFogCut.x = sphere ? 0.0 : 1.0;
                o.maskFogCut.y = ComputeFogFactor(o.positionCS.z);
            }

            float4 LookupRow(int row, int texel, float blend)
            {
                return lerp(LOAD_TEXTURE2D_LOD(_FlowLookup, int2(texel, row), 0),
                            LOAD_TEXTURE2D_LOD(_FlowLookup, int2(texel + 1, row), 0), blend);
            }

            // Finds the water around a point: false outside. wall = 0 in the middle of the tube, 1 at its surface.
            // Exact against the tube mesh, flat sides included, so the cut face meets it without a gap.
            bool FindFlow(float3 positionOS, out float3 direction, out float wall)
            {
                int last = (int)_FlowLookupSize - 1;
                float spacing = _FlowLength / last;
                float nearest = 1e6, found = -1.0;

                int i = 0;
                for (int n = 0; n < 256; n++)
                {
                    if (i >= last) break;
                    float4 a = LOAD_TEXTURE2D_LOD(_FlowLookup, int2(i, 0), 0);
                    // Samples are evenly spaced, so everything too far away to matter can be jumped over.
                    float gap = (distance(positionOS, a.xyz) - _FlowMaxRadius) / spacing;
                    if (gap >= 1.0)
                    {
                        i += (int)gap;
                    }
                    else
                    {
                        float4 b = LOAD_TEXTURE2D_LOD(_FlowLookup, int2(i + 1, 0), 0);
                        float3 ab = b.xyz - a.xyz;
                        float h = dot(positionOS - a.xyz, ab) / max(dot(ab, ab), 1e-12);
                        bool pastEnd = _FlowClosed < 0.5 && ((i == 0 && h < 0.0) || (i == last - 1 && h > 1.0));
                        h = saturate(h);
                        float outside = distance(positionOS, a.xyz + ab * h) - lerp(a.w, b.w, h);
                        if (!pastEnd && outside < nearest)
                        {
                            nearest = outside;
                            found = i + h;
                        }
                        i++;
                    }
                }

                direction = float3(0, 0, 0);
                wall = 0.0;
                if (found < 0.0) return false;

                int texel = min((int)found, last - 1);
                float blend = found - texel;
                float4 center = LookupRow(0, texel, blend);
                float3 normal = LookupRow(1, texel, blend).xyz;
                float3 binormal = LookupRow(2, texel, blend).xyz;
                direction = cross(normal, binormal);

                float3 offset = positionOS - center.xyz;
                float side = TWO_PI / _FlowSides;
                float angle = atan2(dot(offset, binormal), dot(offset, normal) + 1e-7) / side;
                float flatRadius = center.w * cos(side * 0.5) / cos((frac(angle) - 0.5) * side);
                wall = length(offset) / flatRadius;
                return wall < 1.0;
            }

            Varyings WaterVertex(Attributes input)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                if (input.uv.z > 1.5)
                {
                    PlaceCutSurface(input, o);
                    return o;
                }

                o.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                o.tangentWS = TransformObjectToWorldDir(input.tangentOS.xyz);

                float2 tiles = float2(_TilesAround, _TilesPerUnit);
                o.uv.xy = LayerUV(input.uv.xy, tiles, 1.0);
                // Second layer: finer, slower and half a tile off, so the pattern keeps changing.
                o.uv.zw = LayerUV(input.uv.xy, float2(round(_TilesAround) + 1.0, _TilesPerUnit * 1.6), 0.7) + 0.5;
                o.maskFogCut = float3(input.uv.z, ComputeFogFactor(o.positionCS.z), -1.0);
                return o;
            }

            half4 WaterFragment(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                half mask = input.maskFogCut.x;
                int volume = (int)round(input.maskFogCut.z);
                half3 n = normalize(input.normalWS);
                half3 around = normalize(input.tangentWS);
                half3 along = cross(around, n);

                float4 uv = input.uv;
                half2 weight = half2(0.5h, 0.5h);
                half wallRim = 0.0h;
                float keep = _ReceiveCutout > 0.5 ? CutoutDistance(input.positionWS, volume) : 1.0;

                if (volume >= 0)
                {
                    float3 direction;
                    float wall;
                    if (!FindFlow(TransformWorldToObject(input.positionWS), direction, wall)) keep = -1.0;
                    wallRim = pow(saturate(wall), 8.0);

                    // The pattern follows the flow as far as it runs along the cut. That differs per pixel, so each
                    // layer drifts for a while and restarts while it is faded out.
                    direction = SafeNormalize(TransformObjectToWorldDir(direction, false));
                    float2 velocity = float2(dot(direction, around), dot(direction, along)) * _FlowSpeed;
                    float clock = _Time.y * 0.5 + 0.3 * sin(dot(input.uv.xy, float2(3.1, 2.3)));
                    float2 phase = frac(float2(clock, clock + 0.5));
                    uv.xy = (input.uv.xy - velocity * (phase.x - 0.5) * 2.0) * _TilesPerUnit;
                    uv.zw = (input.uv.xy - velocity * (phase.y - 0.5) * 2.0) * _TilesPerUnit * 1.6 + 0.5;
                    weight = 1.0 - abs(phase * 2.0 - 1.0);

                    half edge = max(abs(input.uv.z), abs(input.uv.w));
                    mask = max(mask, saturate((1.0h - edge) * 5.0h));
                }

                half4 a = SAMPLE_TEXTURE2D(_DetailMap, sampler_DetailMap, uv.xy);
                half4 b = SAMPLE_TEXTURE2D(_DetailMap, sampler_DetailMap, uv.zw);
                clip(keep);

                half2 slope = ((a.rg - 0.5h) * weight.x + (b.rg - 0.5h) * weight.y) * 2.0h * _RippleStrength * mask;
                half3 rippled = normalize(n - around * slope.x - along * slope.y);

                half3 v = GetWorldSpaceNormalizeViewDir(input.positionWS);
                half rim = max(pow(1.0h - saturate(dot(rippled, v)), _RimPower), wallRim);

                // Streaks only where both layers agree: they break up and re-form instead of sliding rigidly.
                half caustic = saturate(a.a * b.b * 1.6h) * _CausticStrength * mask * (4.0h * weight.x * weight.y);

                half4 body = lerp(_WaterColor, _RimColor, rim);
                half3 color = (body.rgb + _CausticColor.rgb * caustic) * body.a;

                half3 reflected = GlossyEnvironmentReflection(reflect(-v, rippled), 0.1h, 1.0h);
                color += reflected * _ReflectionStrength * (0.15h + 0.85h * rim);

                Light sun = GetMainLight();
                half3 h = SafeNormalize(float3(sun.direction) + float3(v));
                color += sun.color * (pow(saturate(dot(rippled, h)), _SpecularPower) * _SpecularStrength);

                half alpha = saturate(body.a + caustic * 0.25h);
                color = MixFogColor(color, unity_FogColor.rgb * alpha, input.maskFogCut.y);
                return half4(color, alpha);
            }
            ENDHLSL
        }
    }
}
