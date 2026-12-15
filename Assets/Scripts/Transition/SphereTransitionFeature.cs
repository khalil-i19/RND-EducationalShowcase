using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

/// <summary>
/// URP stand-in for a Built-in "replacement shader": redraws every opaque renderer on
/// <see cref="Settings.layerMask"/> with one override material (Showcase/SphereTransitionHologram)
/// right after the opaque pass. The material clips itself to the global sphere set by
/// <see cref="SphereTransition"/>, so it needs nothing per object.
///
/// The pass is only enqueued while a hologram is actually visible (<see cref="SphereTransition.HologramVisible"/>),
/// so idle cost is zero. While visible it costs one extra draw per sub-mesh on the mask.
/// Add it to every URP Renderer that should show the effect (PC_Renderer and Mobile_Renderer).
/// </summary>
public class SphereTransitionFeature : ScriptableRendererFeature
{
    [System.Serializable]
    public class Settings
    {
        [Tooltip("Material using Showcase/SphereTransitionHologram.")]
        public Material hologramMaterial;
        [Tooltip("Layers that take part in the transition (e.g. an 'Environment' layer).")]
        public LayerMask layerMask = ~0;
        [Tooltip("Keep at AfterRenderingOpaques: the overlay needs the opaque depth and must come before transparents.")]
        public RenderPassEvent passEvent = RenderPassEvent.AfterRenderingOpaques;
    }

    public Settings settings = new Settings();

    SphereTransitionPass pass;

    public override void Create()
    {
        pass = new SphereTransitionPass();
    }

    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
    {
        if (!SphereTransition.HologramVisible || settings.hologramMaterial == null) return;

        var cameraType = renderingData.cameraData.cameraType;
        if (cameraType == CameraType.Preview || cameraType == CameraType.Reflection) return;

        pass.Setup(settings.hologramMaterial, settings.layerMask, settings.passEvent);
        renderer.EnqueuePass(pass);
    }

    class SphereTransitionPass : ScriptableRenderPass
    {
        // Same tags as URP's RenderObjects feature: picks up Lit, Unlit, Shader Graph and most custom shaders.
        static readonly List<ShaderTagId> ShaderTags = new List<ShaderTagId>
        {
            new ShaderTagId("SRPDefaultUnlit"),
            new ShaderTagId("UniversalForward"),
            new ShaderTagId("UniversalForwardOnly"),
        };

        class PassData
        {
            public RendererListHandle rendererList;
        }

        Material material;
        LayerMask layerMask;

        public SphereTransitionPass()
        {
            profilingSampler = new ProfilingSampler("Sphere Transition Hologram");
        }

        public void Setup(Material overrideMaterial, LayerMask mask, RenderPassEvent passEvent)
        {
            material = overrideMaterial;
            layerMask = mask;
            renderPassEvent = passEvent;
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            var resourceData = frameData.Get<UniversalResourceData>();
            var renderingData = frameData.Get<UniversalRenderingData>();
            var cameraData = frameData.Get<UniversalCameraData>();
            var lightData = frameData.Get<UniversalLightData>();

            var drawing = RenderingUtils.CreateDrawingSettings(ShaderTags, renderingData, cameraData, lightData,
                cameraData.defaultOpaqueSortFlags);
            drawing.overrideMaterial = material;
            drawing.overrideMaterialPassIndex = 0;
            drawing.perObjectData = PerObjectData.None;   // unlit overlay: no probes/lightmaps needed

            var filtering = new FilteringSettings(RenderQueueRange.opaque, layerMask);
            var listParams = new RendererListParams(renderingData.cullResults, drawing, filtering);

            using (var builder = renderGraph.AddRasterRenderPass<PassData>("Sphere Transition Hologram", out var passData, profilingSampler))
            {
                passData.rendererList = renderGraph.CreateRendererList(listParams);
                builder.UseRendererList(passData.rendererList);
                builder.SetRenderAttachment(resourceData.activeColorTexture, 0, AccessFlags.Write);
                builder.SetRenderAttachmentDepth(resourceData.activeDepthTexture, AccessFlags.Read);
                // Static lambda: no closure allocation per frame.
                builder.SetRenderFunc(static (PassData data, RasterGraphContext ctx) => ctx.cmd.DrawRendererList(data.rendererList));
            }
        }
    }
}
