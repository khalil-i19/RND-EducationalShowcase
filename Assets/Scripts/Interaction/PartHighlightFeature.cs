using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

/// <summary>
/// What to highlight this frame: written by <see cref="PartInteractionController"/>, read by <see cref="PartHighlightFeature"/>.
/// </summary>
public static class PartHighlights
{
    public static InteractablePart Selected;
    public static InteractablePart Hovered;
    public static PartInteractionController.HighlightStyle SelectedStyle;
    public static PartInteractionController.HighlightStyle HoveredStyle;

    public static bool Any => IsVisible(Selected) || IsVisible(Hovered);

    public static bool IsVisible(InteractablePart part) => part != null && part.isActiveAndEnabled;

    public static void Clear()
    {
        Selected = null;
        Hovered = null;
    }
}

/// <summary>
/// Inward outline + fill tint for the hovered/selected <see cref="InteractablePart"/> (Showcase/PartHighlight):
/// 1. Fill: tint on the part's visible pixels (camera depth test), skipped when both fill alphas are 0.
/// 2. Mask: every highlighted renderer's whole silhouette into a screen-sized RG8 texture (R = selected, G = hovered).
/// 3. Composite: full-screen pass strokes the INSIDE of each silhouette with an even pixel width.
/// Nothing is enqueued while no part is highlighted, so idle cost is zero.
///
/// Screen-space instead of stencil/inflated meshes: even width on hard-edged meshes (no normal cracks), and no stencil
/// bits (the PC renderer is Deferred, which reserves stencil bits). Add it to PC_Renderer and Mobile_Renderer.
/// WebGL 2: RG8 render target (RGBA8 fallback), 2x MSAA by default (Mask Samples), plain shaders; costs a few draws
/// per part + one full-screen pass whose heavy path only runs on pixels near a highlighted silhouette's edge.
/// </summary>
public class PartHighlightFeature : ScriptableRendererFeature
{
    [System.Serializable]
    public class Settings
    {
        [Tooltip("Material using Showcase/PartHighlight.")]
        public Material material;
        [Tooltip("After transparents: the stroke goes over everything, and before post-processing so HDR colours can bloom.")]
        public RenderPassEvent passEvent = RenderPassEvent.AfterRenderingTransparents;
        [Tooltip("MSAA samples of the silhouette mask: anti-aliases the stroke's outer edge (1 = off). Capped to what the device supports.")]
        public MaskSamples maskSamples = MaskSamples.X2;
    }

    public enum MaskSamples { Off = 1, X2 = 2, X4 = 4, X8 = 8 }

    public Settings settings = new Settings();

    HighlightPass pass;

    public override void Create()
    {
        pass = new HighlightPass();
    }

    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
    {
        if (settings.material == null || !PartHighlights.Any) return;

        var cameraType = renderingData.cameraData.cameraType;
        if (cameraType != CameraType.Game && cameraType != CameraType.SceneView) return;

        pass.Setup(settings.material, settings.passEvent, (int)settings.maskSamples);
        renderer.EnqueuePass(pass);
    }

    class HighlightPass : ScriptableRenderPass
    {
        const int PassMaskSelected = 0;
        const int PassMaskHovered = 1;
        const int PassFill = 2;
        const int PassComposite = 3;

        static readonly int FillColorId = Shader.PropertyToID("_FillColor");
        static readonly int SelectedColorId = Shader.PropertyToID("_SelectedColor");
        static readonly int HoveredColorId = Shader.PropertyToID("_HoveredColor");
        static readonly int SelectedWidthId = Shader.PropertyToID("_SelectedWidth");
        static readonly int HoveredWidthId = Shader.PropertyToID("_HoveredWidth");
        static readonly int MaskId = Shader.PropertyToID("_PartHighlightMask");
        static readonly int CutoutExemptId = Shader.PropertyToID("_CutoutExempt");
        static readonly int MaskSizeId = Shader.PropertyToID("_PartHighlightMaskSize");

        struct DrawItem
        {
            public Mesh mesh;
            public Matrix4x4 matrix;
            public int subMesh;
            public bool selected;
            public bool cutoutExempt;
        }

        class DrawPassData
        {
            public List<DrawItem> items;
            public Material material;
            public bool fill;
            public MaterialPropertyBlock selectedProps;
            public MaterialPropertyBlock hoveredProps;
            public MaterialPropertyBlock selectedExemptProps;
            public MaterialPropertyBlock hoveredExemptProps;
        }

        class CompositePassData
        {
            public Material material;
            public TextureHandle mask;
            public MaterialPropertyBlock props;
        }

        // Reused every frame: no per-frame allocations once warmed up.
        readonly List<DrawItem> items = new List<DrawItem>();
        readonly MaterialPropertyBlock selectedProps = new MaterialPropertyBlock();
        readonly MaterialPropertyBlock hoveredProps = new MaterialPropertyBlock();
        // The same for renderers that CutoutVolumes leave whole (CutoutExempt).
        readonly MaterialPropertyBlock selectedExemptProps = new MaterialPropertyBlock();
        readonly MaterialPropertyBlock hoveredExemptProps = new MaterialPropertyBlock();
        readonly MaterialPropertyBlock compositeProps = new MaterialPropertyBlock();
        Material material;
        int maskSamples = 1;
        int supportedSamplesFor = -1;
        int supportedSamples = 1;
        GraphicsFormat maskFormat = GraphicsFormat.None;

        public HighlightPass()
        {
            profilingSampler = new ProfilingSampler("Part Highlight");
        }

        public void Setup(Material highlightMaterial, RenderPassEvent passEvent, int samples)
        {
            material = highlightMaterial;
            renderPassEvent = passEvent;
            maskSamples = Mathf.Max(1, samples);
        }

        GraphicsFormat GetMaskFormat()
        {
            if (maskFormat != GraphicsFormat.None) return maskFormat;
            maskFormat = SystemInfo.IsFormatSupported(GraphicsFormat.R8G8_UNorm, GraphicsFormatUsage.Render)
                ? GraphicsFormat.R8G8_UNorm
                : GraphicsFormat.R8G8B8A8_UNorm;
            return maskFormat;
        }

        void Collect()
        {
            items.Clear();
            InteractablePart selected = PartHighlights.Selected;
            InteractablePart hovered = PartHighlights.Hovered;
            if (PartHighlights.IsVisible(selected)) Collect(selected, true);
            if (PartHighlights.IsVisible(hovered) && hovered != selected) Collect(hovered, false);
        }

        void Collect(InteractablePart part, bool selected)
        {
            int count = part.GetHighlightTargets(out MeshRenderer[] renderers, out Mesh[] meshes);
            for (int i = 0; i < count; i++)
            {
                MeshRenderer target = renderers[i];
                Mesh mesh = meshes[i];
                // Hidden renderers (e.g. not revealed yet by the hologram transition) get no highlight either.
                if (target == null || mesh == null || !target.enabled || !target.gameObject.activeInHierarchy) continue;

                Matrix4x4 matrix = target.localToWorldMatrix;
                bool exempt = CutoutExempt.Contains(target.transform);
                for (int sub = 0; sub < mesh.subMeshCount; sub++)
                {
                    items.Add(new DrawItem { mesh = mesh, matrix = matrix, subMesh = sub, selected = selected, cutoutExempt = exempt });
                }
            }
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            Collect();
            if (items.Count == 0) return;

            var resourceData = frameData.Get<UniversalResourceData>();
            var cameraData = frameData.Get<UniversalCameraData>();

            PartInteractionController.HighlightStyle selectedStyle = PartHighlights.SelectedStyle;
            PartInteractionController.HighlightStyle hoveredStyle = PartHighlights.HoveredStyle;
            selectedProps.SetColor(FillColorId, selectedStyle.fillColor);
            hoveredProps.SetColor(FillColorId, hoveredStyle.fillColor);
            selectedExemptProps.SetColor(FillColorId, selectedStyle.fillColor);
            hoveredExemptProps.SetColor(FillColorId, hoveredStyle.fillColor);
            selectedExemptProps.SetFloat(CutoutExemptId, 1f);
            hoveredExemptProps.SetFloat(CutoutExemptId, 1f);

            // 1. Fill: visible pixels only.
            if (selectedStyle.fillColor.a > 0f || hoveredStyle.fillColor.a > 0f)
            {
                using (var builder = renderGraph.AddRasterRenderPass<DrawPassData>("Part Highlight Fill", out var data, profilingSampler))
                {
                    SetDrawData(data, fill: true);
                    builder.SetRenderAttachment(resourceData.activeColorTexture, 0, AccessFlags.Write);
                    builder.SetRenderAttachmentDepth(resourceData.activeDepthTexture, AccessFlags.Read);
                    builder.SetRenderFunc(static (DrawPassData d, RasterGraphContext ctx) => Draw(d, ctx.cmd));
                }
            }

            // 2. Silhouette mask, same size and camera matrices as the colour target.
            RenderTextureDescriptor desc = cameraData.cameraTargetDescriptor;
            desc.graphicsFormat = GetMaskFormat();
            desc.depthStencilFormat = GraphicsFormat.None;
            desc.useMipMap = false;
            desc.autoGenerateMips = false;
            // MSAA gives fractional coverage on silhouette edges once resolved (RenderGraph resolves it when the
            // composite reads it, since bindMS is false). WebGL 2 supports multisampled RG8/RGBA8 render buffers.
            desc.bindMS = false;
            desc.msaaSamples = 1;
            if (maskSamples > 1)
            {
                // Queried once per requested count, not every frame.
                if (supportedSamplesFor != maskSamples)
                {
                    supportedSamplesFor = maskSamples;
                    supportedSamples = Mathf.Max(1, SystemInfo.GetRenderTextureSupportedMSAASampleCount(WithSamples(desc, maskSamples)));
                }
                desc.msaaSamples = Mathf.Min(maskSamples, supportedSamples);
            }
            TextureHandle mask = UniversalRenderer.CreateRenderGraphTexture(renderGraph, desc, "_PartHighlightMask", true,
                FilterMode.Bilinear, TextureWrapMode.Clamp);

            using (var builder = renderGraph.AddRasterRenderPass<DrawPassData>("Part Highlight Mask", out var data, profilingSampler))
            {
                SetDrawData(data, fill: false);
                builder.SetRenderAttachment(mask, 0, AccessFlags.Write);
                builder.SetRenderFunc(static (DrawPassData d, RasterGraphContext ctx) => Draw(d, ctx.cmd));
            }

            // 3. Inward stroke over the camera colour.
            compositeProps.SetColor(SelectedColorId, selectedStyle.outlineColor);
            compositeProps.SetColor(HoveredColorId, hoveredStyle.outlineColor);
            compositeProps.SetFloat(SelectedWidthId, Mathf.Max(selectedStyle.outlineWidth, 0f));
            compositeProps.SetFloat(HoveredWidthId, Mathf.Max(hoveredStyle.outlineWidth, 0f));
            compositeProps.SetVector(MaskSizeId, new Vector4(desc.width, desc.height, 1f / desc.width, 1f / desc.height));

            using (var builder = renderGraph.AddRasterRenderPass<CompositePassData>("Part Highlight Outline", out var data, profilingSampler))
            {
                data.material = material;
                data.mask = mask;
                data.props = compositeProps;
                builder.UseTexture(mask, AccessFlags.Read);
                builder.SetRenderAttachment(resourceData.activeColorTexture, 0, AccessFlags.Write);
                builder.SetRenderFunc(static (CompositePassData d, RasterGraphContext ctx) =>
                {
                    RTHandle maskHandle = d.mask;
                    d.props.SetTexture(MaskId, (Texture)maskHandle);
                    ctx.cmd.DrawProcedural(Matrix4x4.identity, d.material, PassComposite, MeshTopology.Triangles, 3, 1, d.props);
                });
            }
        }

        static RenderTextureDescriptor WithSamples(RenderTextureDescriptor desc, int samples)
        {
            desc.msaaSamples = samples;
            return desc;
        }

        void SetDrawData(DrawPassData data, bool fill)
        {
            data.items = items;
            data.material = material;
            data.fill = fill;
            data.selectedProps = selectedProps;
            data.hoveredProps = hoveredProps;
            data.selectedExemptProps = selectedExemptProps;
            data.hoveredExemptProps = hoveredExemptProps;
        }

        static void Draw(DrawPassData data, RasterCommandBuffer cmd)
        {
            List<DrawItem> list = data.items;
            for (int i = 0; i < list.Count; i++)
            {
                DrawItem item = list[i];
                int shaderPass = data.fill ? PassFill : item.selected ? PassMaskSelected : PassMaskHovered;
                MaterialPropertyBlock props = item.cutoutExempt
                    ? (item.selected ? data.selectedExemptProps : data.hoveredExemptProps)
                    : (item.selected ? data.selectedProps : data.hoveredProps);
                cmd.DrawMesh(item.mesh, item.matrix, data.material, item.subMesh, shaderPass, props);
            }
        }
    }
}
