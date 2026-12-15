// Steam filling a WaterTube: soft drifting wisps, densest where you look through the most of it and fading out at the
// silhouette, so the tube has no visible surface. Only the part inside _FlowSpan (FlowPath.Span) is filled.
// One transparent pass, two reads of the small water detail texture. No depth texture needed (off in Mobile_RPAsset,
// which WebGL uses). Not cut by CutoutVolumes: opening a casing is how you get to see the steam.
Shader "Showcase/SteamFlow"
{
    Properties
    {
        _SteamColor("Steam Color (alpha: opacity)", Color) = (0.93, 0.97, 1.0, 0.5)
        _ThinColor("Thin Steam Color", Color) = (0.60, 0.80, 1.0, 1)
        _Contrast("Wisp Contrast", Range(0, 4)) = 2
        _EdgeSoftness("Edge Softness", Range(0.5, 6)) = 1.6
        [NoScaleOffset] _DetailMap("Detail (B height)", 2D) = "gray" {}
        _TilesAround("Tiles Around", Range(1, 8)) = 1
        _TilesPerUnit("Tiles Per Unit Along", Float) = 0.5
        _EndFade("End Fade (units)", Float) = 0.25
        _FrontFade("Front Fade (units)", Float) = 0.5

        // Driven by FlowPath
        [HideInInspector] _FlowLength("Flow Length", Float) = 1
        [HideInInspector] _FlowSpeed("Flow Speed", Float) = 0.6
        [HideInInspector] _FlowPhase("Flow Phase", Float) = 0
        [HideInInspector] _FlowSpan("Flow Span (tail, head)", Vector) = (-1000, 1000, 0, 0)
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent" "IgnoreProjector" = "True" }

        Pass
        {
            Name "SteamForward"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex SteamVertex
            #pragma fragment SteamFragment
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_DetailMap);
            SAMPLER(sampler_DetailMap);

            CBUFFER_START(UnityPerMaterial)
                half4 _SteamColor;
                half4 _ThinColor;
                half  _Contrast;
                half  _EdgeSoftness;
                float _TilesAround;
                float _TilesPerUnit;
                float _EndFade;
                float _FrontFade;
                float _FlowLength;
                float _FlowSpeed;
                float _FlowPhase;
                float4 _FlowSpan;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float3 uv         : TEXCOORD0;   // around, along, 1 on the side (0 caps, 2+ cut surface: not drawn)
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3  normalWS   : TEXCOORD1;
                float4 uv         : TEXCOORD2;
                float2 alongFog   : TEXCOORD3;
            };

            // Whole numbers of tiles around, so the seam doesn't show.
            float2 LayerUV(float2 uv, float around, float perUnit, float speed)
            {
                float travelled = (_FlowPhase + _Time.y * _FlowSpeed) * speed;
                return float2(uv.x * around, uv.y * _FlowLength * perUnit - frac(travelled * perUnit));
            }

            Varyings SteamVertex(Attributes input)
            {
                Varyings o = (Varyings)0;
                if (abs(input.uv.z - 1.0) > 0.5)
                {
                    o.positionCS = float4(2, 2, 2, 1);
                    return o;
                }
                o.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                float around = max(1.0, round(_TilesAround));
                o.uv.xy = LayerUV(input.uv.xy, around, _TilesPerUnit, 1.0);
                o.uv.zw = LayerUV(input.uv.xy, around + 1.0, _TilesPerUnit * 1.7, 0.65) + 0.37;
                o.alongFog = float2(input.uv.y, ComputeFogFactor(o.positionCS.z));
                return o;
            }

            half4 SteamFragment(Varyings input) : SV_Target
            {
                half a = SAMPLE_TEXTURE2D(_DetailMap, sampler_DetailMap, input.uv.xy).b;
                half b = SAMPLE_TEXTURE2D(_DetailMap, sampler_DetailMap, input.uv.zw).b;
                half wisps = saturate(0.5h + (a + b - 1.0h) * _Contrast);

                float along = input.alongFog.x;
                float2 inside = float2(along - _FlowSpan.x, _FlowSpan.y - along) * _FlowLength / _FrontFade;
                float toEnd = min(along, 1.0 - along) * _FlowLength / _EndFade;
                half filled = saturate(inside.x) * saturate(inside.y) * saturate(toEnd);

                half3 v = GetWorldSpaceNormalizeViewDir(input.positionWS);
                half depth = pow(saturate(dot(normalize(input.normalWS), v)), _EdgeSoftness);

                half alpha = _SteamColor.a * filled * depth * (0.25h + 0.75h * wisps);
                half3 color = lerp(_ThinColor.rgb, _SteamColor.rgb, wisps) * alpha;
                color = MixFogColor(color, unity_FogColor.rgb * alpha, input.alongFog.y);
                return half4(color, alpha);
            }
            ENDHLSL
        }
    }
}
