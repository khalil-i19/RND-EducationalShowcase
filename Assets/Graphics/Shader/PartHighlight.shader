// Hover/selection highlight for interactable parts, drawn by PartHighlightFeature (not meant for renderers).
//
// Pass 0 "MaskSelected" / 1 "MaskHovered": the part's whole silhouette (no depth test, both faces) into the R / G
//      channel of a screen-sized mask texture.
// Pass 2 "Fill": optional tint on the part's visible pixels (ZTest LEqual against the camera depth).
// Pass 3 "Composite": full-screen triangle over the camera colour. Pixels within _SelectedWidth / _HoveredWidth of the
//      silhouette edge get the stroke colour: the outline is drawn INWARD with an even on-screen width whatever the
//      mesh normals or hard edges. Anti-aliased on both sides: the outer edge uses the MSAA-resolved mask coverage,
//      the inner edge a sub-pixel distance to the silhouette edge faded over one pixel. Selected wins over hovered.
//
// The mask has the camera target's size and both passes use the same camera matrices, so the composite reads it
// at its own pixel position: no UV flip issues between D3D/GL or back buffer/texture targets.
// WebGL 2 (GLSL ES 3.0 loops), RG8 render target, no stencil, no compute. Composite cost: 1 tap outside the
// silhouettes, 19 deep inside them, and the precise search (up to ~12 x (steps + 2) taps) only in the band near the edge.
Shader "Showcase/PartHighlight"
{
    Properties
    {
        [HideInInspector] _FillColor("Fill Color", Color) = (0, 0, 0, 0)
        [HideInInspector] _SelectedColor("Selected Color", Color) = (1, 0.78, 0.3, 1)
        [HideInInspector] _HoveredColor("Hovered Color", Color) = (0.55, 0.88, 1, 0.8)
        [HideInInspector] _SelectedWidth("Selected Width (px)", Float) = 4
        [HideInInspector] _HoveredWidth("Hovered Width (px)", Float) = 3
        [HideInInspector] _CutoutExempt("Cutout Exempt", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Cutout.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _FillColor;
            half4 _SelectedColor;
            half4 _HoveredColor;
            float _SelectedWidth;
            float _HoveredWidth;
            half _CutoutExempt;
        CBUFFER_END

        struct Attributes
        {
            float4 positionOS : POSITION;
        };

        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float3 positionWS : TEXCOORD0;
        };

        Varyings VertMesh(Attributes input)
        {
            Varyings o;
            o.positionWS = TransformObjectToWorld(input.positionOS.xyz);
            o.positionCS = TransformWorldToHClip(o.positionWS);
            return o;
        }

        // Same cut as the models (Showcase/UnlitModel): what is cut away isn't outlined or tinted.
        void ClipCutout(float3 positionWS)
        {
        #if defined(_SHOWCASE_CUTOUT)
            if (_CutoutExempt < 0.5h) clip(CutoutDistance(positionWS, -1));
        #endif
        }

        half4 FragOne(Varyings input) : SV_Target
        {
            ClipCutout(input.positionWS);
            return 1;
        }
        ENDHLSL

        Pass
        {
            Name "MaskSelected"
            ColorMask R
            ZWrite Off
            ZTest Always
            Cull Off

            HLSLPROGRAM
            #pragma vertex VertMesh
            #pragma fragment FragOne
            #pragma multi_compile_fragment _ _SHOWCASE_CUTOUT
            ENDHLSL
        }

        Pass
        {
            Name "MaskHovered"
            ColorMask G
            ZWrite Off
            ZTest Always
            Cull Off

            HLSLPROGRAM
            #pragma vertex VertMesh
            #pragma fragment FragOne
            #pragma multi_compile_fragment _ _SHOWCASE_CUTOUT
            ENDHLSL
        }

        Pass
        {
            Name "Fill"
            Blend SrcAlpha One
            ZWrite Off
            ZTest LEqual
            Cull Back

            HLSLPROGRAM
            #pragma vertex VertMesh
            #pragma fragment FragFill
            #pragma multi_compile_fragment _ _SHOWCASE_CUTOUT

            half4 FragFill(Varyings input) : SV_Target
            {
                ClipCutout(input.positionWS);
                return _FillColor;
            }
            ENDHLSL
        }

        Pass
        {
            Name "Composite"
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest Always
            Cull Off

            HLSLPROGRAM
            #pragma vertex VertFullScreen
            #pragma fragment FragComposite

            TEXTURE2D(_PartHighlightMask);
            SAMPLER(sampler_PartHighlightMask); // bilinear + clamp, set on the texture by PartHighlightFeature
            float4 _PartHighlightMaskSize; // xy = size in pixels, zw = 1 / size

            struct FullScreenAttributes
            {
                uint vertexID : SV_VertexID;
            };

            Varyings VertFullScreen(FullScreenAttributes input)
            {
                Varyings o = (Varyings)0;
                o.positionCS = GetFullScreenTriangleVertexPosition(input.vertexID);
                return o;
            }

            half2 MaskAt(float2 pixel)
            {
                return SAMPLE_TEXTURE2D_LOD(_PartHighlightMask, sampler_PartHighlightMask, pixel * _PartHighlightMaskSize.zw, 0).rg;
            }

            static const float2 Dirs12[12] =
            {
                float2(1, 0), float2(0.8660, 0.5), float2(0.5, 0.8660), float2(0, 1),
                float2(-0.5, 0.8660), float2(-0.8660, 0.5), float2(-1, 0), float2(-0.8660, -0.5),
                float2(-0.5, -0.8660), float2(0, -1), float2(0.5, -0.8660), float2(0.8660, -0.5),
            };

            half Channel(float2 pixel, half2 channel)
            {
                return dot(MaskAt(pixel), channel);
            }

            // Cheap test (18 taps: 12 at `radius`, 6 at half of it): is the pixel at least `radius` away from the
            // silhouette edge in every direction? True for most pixels inside a large part, which skip the precise search.
            bool IsDeepInside(float2 pixel, float radius, half2 channel)
            {
                half m = 1;
                [unroll] for (int i = 0; i < 12; i++)
                {
                    m = min(m, Channel(pixel + Dirs12[i] * radius, channel));
                    if ((i & 1) == 0) m = min(m, Channel(pixel + Dirs12[i] * (radius * 0.5), channel));
                }
                return m > 0.99;
            }

            // Distance in pixels (sub-pixel precise) from the pixel centre to the silhouette edge (mask = 0.5), searched
            // up to `range` in 12 directions: steps of at most 1.5 px, then 2 bisections + linear interpolation on the
            // bilinear (MSAA-resolved) mask.
            float EdgeDistance(float2 pixel, float range, half2 channel, half center)
            {
                if (center < 0.5) return 0; // already on the outer edge

                int steps = (int)clamp(ceil(range / 1.5), 1.0, 12.0);
                float stepLength = range / steps;
                float best = range;

                [loop] for (int i = 0; i < 12; i++)
                {
                    float2 dir = Dirs12[i];
                    float prevR = 0;
                    half prevV = center;

                    [loop] for (int s = 1; s <= steps; s++)
                    {
                        float r = s * stepLength;
                        if (r - stepLength >= best) break; // can't beat the best direction any more

                        half v = Channel(pixel + dir * r, channel);
                        if (v < 0.5)
                        {
                            float a = prevR, b = r;
                            half va = prevV, vb = v;
                            [unroll] for (int k = 0; k < 2; k++)
                            {
                                float m = (a + b) * 0.5;
                                half vm = Channel(pixel + dir * m, channel);
                                if (vm < 0.5) { b = m; vb = vm; } else { a = m; va = vm; }
                            }
                            best = min(best, lerp(a, b, saturate((va - 0.5) / max(va - vb, 1e-3))));
                            break;
                        }
                        prevR = r;
                        prevV = v;
                    }
                }
                return best;
            }

            // Stroke alpha: full within `width` of the edge, fading over the next pixel (inner edge AA), times the
            // pixel's own coverage (outer edge AA from the MSAA mask).
            half StrokeAlpha(float2 pixel, float width, half2 channel, half center)
            {
                float range = width + 0.5;
                if (center > 0.99 && IsDeepInside(pixel, range, channel)) return 0;
                float d = EdgeDistance(pixel, range, channel, center);
                return saturate(width + 0.5 - d) * center;
            }

            half4 FragComposite(Varyings input) : SV_Target
            {
                float2 pixel = input.positionCS.xy; // pixel centre
                half2 center = MaskAt(pixel);
                // Outside every highlighted silhouette: nothing to draw (the common case).
                if (max(center.r, center.g) < 0.004) discard;

                // Selected wins over hovered where both cover the pixel.
                bool selected = center.r >= 0.004;
                half2 channel = selected ? half2(1, 0) : half2(0, 1);
                float width = selected ? _SelectedWidth : _HoveredWidth;
                half4 color = selected ? _SelectedColor : _HoveredColor;

                half alpha = StrokeAlpha(pixel, width, channel, selected ? center.r : center.g);
                if (alpha <= 0.004) discard;
                return half4(color.rgb, color.a * alpha);
            }
            ENDHLSL
        }
    }

    Fallback Off
}
