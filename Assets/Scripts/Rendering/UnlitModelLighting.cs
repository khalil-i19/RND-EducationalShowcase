using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Shows models unlit and evenly lit from every angle, without lights to place and without modifying their
/// materials: each lit source material (URP/Lit, Standard, glTF...) gets one runtime instance of
/// Showcase/UnlitModel carrying its base colour/texture, emission, alpha mode and cull mode, and renderers are
/// pointed at those instances. The source materials stay untouched, so <see cref="Revert"/> restores the
/// original look exactly.
///
/// Instances are cached per source material and shared by every renderer and model using it (one shader for
/// everything = SRP Batcher friendly). Converting allocates once per new material; nothing runs per frame.
///
/// Use <see cref="UnlitModel"/> on a model root (or the parent remote models are loaded under), or call
/// <see cref="Apply"/> from a loader once a model has been instantiated.
/// </summary>
public static class UnlitModelLighting
{
    public const string ShaderName = "Showcase/UnlitModel";
    /// <summary>Local keyword of Showcase/UnlitModel that adds the HologramReveal clip.</summary>
    public const string RevealKeyword = "_SHOWCASE_REVEAL";

    /// <summary>Shader names (prefix match) treated as lit and converted. Others are left alone (effects, UI,
    /// custom shaders...); unknown ones are reported once. Extend before loading models with other shaders.</summary>
    public static readonly List<string> LitShaderPrefixes = new List<string>
    {
        "Universal Render Pipeline/Lit",
        "Universal Render Pipeline/Simple Lit",
        "Universal Render Pipeline/Complex Lit",
        "Universal Render Pipeline/Baked Lit",
        "Universal Render Pipeline/Autodesk Interactive",
        "Standard",                      // also "Standard (Specular setup)"
        "Autodesk Interactive",
        "Legacy Shaders/",
        "Mobile/",
        "glTF/",                         // glTFast built-in / legacy
        "Shader Graphs/glTF-",           // glTFast URP shader graphs
        "UnityGLTF/",
    };

    /// <summary>Shader names (prefix match) silently left as they are.</summary>
    public static readonly List<string> IgnoredShaderPrefixes = new List<string>
    {
        ShaderName,
        "Showcase/",
        "Hidden/",
        "Shader Graphs/SurfaceGrid",     // project's grid: already unlit
        "Shader Graphs/Main-Skybox",
        "Universal Render Pipeline/Unlit",
        "Universal Render Pipeline/Particles",
        "Unlit/",
        "Sprites/",
        "UI/",
        "TextMeshPro/",
        "Skybox/",
    };

    static readonly int ShadingId = Shader.PropertyToID("_ShowcaseUnlitShading");

    static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int CutoffId = Shader.PropertyToID("_Cutoff");
    static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
    static readonly int EmissionMapId = Shader.PropertyToID("_EmissionMap");
    static readonly int SrcBlendId = Shader.PropertyToID("_SrcBlend");
    static readonly int DstBlendId = Shader.PropertyToID("_DstBlend");
    static readonly int ZWriteId = Shader.PropertyToID("_ZWrite");
    static readonly int CullId = Shader.PropertyToID("_Cull");
    static readonly int SectionFacesId = Shader.PropertyToID("_SectionFaces");

    // Source property names, first match wins: URP / Built-in Standard / glTF (glTFast, UnityGLTF) / HDRP.
    static readonly int[] SourceBaseMapIds = Ids("_BaseMap", "_MainTex", "baseColorTexture", "_BaseColorMap");
    static readonly int[] SourceBaseColorIds = Ids("_BaseColor", "_Color", "baseColorFactor");
    static readonly int[] SourceCutoffIds = Ids("_Cutoff", "alphaCutoff", "_AlphaCutoff");
    static readonly int[] SourceEmissionMapIds = Ids("_EmissionMap", "emissiveTexture", "_EmissiveColorMap");
    static readonly int[] SourceCullIds = Ids("_Cull", "_CullMode");
    static readonly int SourceAlphaClipId = Shader.PropertyToID("_AlphaClip");
    static readonly int SourceEmissiveFactorId = Shader.PropertyToID("emissiveFactor");

    static readonly Dictionary<Material, Material> unlitBySource = new Dictionary<Material, Material>();
    static readonly Dictionary<Material, Material> sourceByUnlit = new Dictionary<Material, Material>();
    static readonly HashSet<Shader> reportedShaders = new HashSet<Shader>();
    static readonly List<Renderer> rendererBuffer = new List<Renderer>();
    static readonly List<Material> materialBuffer = new List<Material>();
    static readonly List<HologramReveal> revealBuffer = new List<HologramReveal>();
    static readonly List<Material> purgeBuffer = new List<Material>();
    static readonly System.Func<Material, Material> toUnlit = GetUnlit;
    static readonly System.Func<Material, Material> toSource = GetSource;

    static Shader unlitShader;
    static float shading = DefaultShading;

    public const float DefaultShading = 0.35f;

    /// <summary>Showcase/UnlitModel. Set from a serialized reference (see <see cref="UnlitModel"/>) so builds include
    /// it; falls back to Shader.Find, which only works when the shader is otherwise included in the build.</summary>
    public static Shader UnlitShader
    {
        get
        {
            if (unlitShader == null) unlitShader = Shader.Find(ShaderName);
            return unlitShader;
        }
        set { if (value != null) unlitShader = value; }
    }

    /// <summary>
    /// Camera-headlight shading for every unlit model (global): 0 = pure unlit (flat colour), 1 = faces turned
    /// fully away from the camera go black. Light follows the view, so it is equal from every angle.
    /// </summary>
    public static float Shading
    {
        get => shading;
        set
        {
            shading = Mathf.Clamp01(value);
            Shader.SetGlobalFloat(ShadingId, shading);
        }
    }

    /// <summary>True for a material made by this converter (or any Showcase/UnlitModel material).</summary>
    public static bool IsUnlitMaterial(Material material)
    {
        if (material == null) return false;
        if (sourceByUnlit.ContainsKey(material)) return true;
        Shader s = material.shader;
        return s != null && (s == unlitShader || s.name == ShaderName);
    }

    /// <summary>Switches every Mesh/SkinnedMeshRenderer under <paramref name="root"/> (inactive ones included) to unlit
    /// materials, and updates any initialized <see cref="HologramReveal"/> there. Safe to call repeatedly, e.g. after
    /// more children were loaded.</summary>
    public static void Apply(GameObject root) => Swap(root, toUnlit);

    /// <summary>Puts the original materials back under <paramref name="root"/>.</summary>
    public static void Revert(GameObject root) => Swap(root, toSource);

    /// <summary>The unlit instance for <paramref name="source"/> (made on first use), or <paramref name="source"/> itself
    /// when it is not a lit material.</summary>
    public static Material GetUnlit(Material source)
    {
        if (source == null) return null;
        if (unlitBySource.TryGetValue(source, out Material unlit) && unlit != null) return unlit;
        if (sourceByUnlit.ContainsKey(source) || !IsConvertible(source.shader)) return source;

        Shader shader = UnlitShader;
        if (shader == null)
        {
            Debug.LogError($"[UnlitModelLighting] Shader '{ShaderName}' not found. Reference it from an UnlitModel component so it is included in builds.");
            return source;
        }

        unlit = CreateUnlit(source, shader);
        unlitBySource[source] = unlit;
        sourceByUnlit[unlit] = source;
        return unlit;
    }

    /// <summary>The original material behind an unlit instance, or <paramref name="material"/> itself.</summary>
    public static Material GetSource(Material material)
    {
        if (material != null && sourceByUnlit.TryGetValue(material, out Material source) && source != null) return source;
        return material;
    }

    /// <summary>Destroys cached unlit instances whose source material is gone (e.g. an unloaded remote model).
    /// Called by <see cref="Apply"/>; call it after unloading models to free memory sooner.</summary>
    public static void PurgeDestroyed()
    {
        purgeBuffer.Clear();
        foreach (var pair in unlitBySource)
        {
            // Unity null: the source was destroyed (the dictionary still holds the dead C# object).
            if (pair.Key == null) purgeBuffer.Add(pair.Key);
        }
        for (int i = 0; i < purgeBuffer.Count; i++)
        {
            Material deadSource = purgeBuffer[i];
            if (unlitBySource.TryGetValue(deadSource, out Material unlit))
            {
                unlitBySource.Remove(deadSource);
                if (!ReferenceEquals(unlit, null))
                {
                    sourceByUnlit.Remove(unlit);
                    if (unlit != null) Object.Destroy(unlit);
                }
            }
        }
        purgeBuffer.Clear();
    }

    /// <summary>Called by <see cref="CutoutVolume"/> when cutting starts or stops.</summary>
    internal static void UpdateSections()
    {
        foreach (var pair in sourceByUnlit)
        {
            if (pair.Key != null && pair.Key.GetFloat(SectionFacesId) > 0.5f) UpdateSection(pair.Key);
        }
    }

    static void UpdateSection(Material unlit) =>
        unlit.SetFloat(CullId, (float)(CutoutVolume.IsCutting ? CullMode.Off : CullMode.Back));

    static void Swap(GameObject root, System.Func<Material, Material> map)
    {
        if (root == null) return;
        if (map == toUnlit) PurgeDestroyed();

        root.GetComponentsInChildren(true, rendererBuffer);
        for (int r = 0; r < rendererBuffer.Count; r++)
        {
            Renderer renderer = rendererBuffer[r];
            // Particles, lines, trails, sprites... keep their own look.
            if (!(renderer is MeshRenderer) && !(renderer is SkinnedMeshRenderer)) continue;

            renderer.GetSharedMaterials(materialBuffer);
            bool changed = false;
            for (int i = 0; i < materialBuffer.Count; i++)
            {
                Material mapped = map(materialBuffer[i]);
                if (mapped == materialBuffer[i]) continue;
                materialBuffer[i] = mapped;
                changed = true;
            }
            if (changed) renderer.SetSharedMaterials(materialBuffer);
        }
        rendererBuffer.Clear();
        materialBuffer.Clear();

        // HologramReveal keeps its own copy of the "real" materials and swaps them back after a transition.
        root.GetComponentsInChildren(true, revealBuffer);
        for (int i = 0; i < revealBuffer.Count; i++) revealBuffer[i].RemapMaterials(map);
        revealBuffer.Clear();
    }

    static bool IsConvertible(Shader shader)
    {
        if (shader == null) return false;
        string shaderName = shader.name;
        if (StartsWithAny(shaderName, IgnoredShaderPrefixes)) return false;
        if (StartsWithAny(shaderName, LitShaderPrefixes)) return true;

        if (reportedShaders.Add(shader))
            Debug.LogWarning($"[UnlitModelLighting] Shader '{shaderName}' is not in LitShaderPrefixes: its materials are left as they are.");
        return false;
    }

    static bool StartsWithAny(string value, List<string> prefixes)
    {
        for (int i = 0; i < prefixes.Count; i++)
        {
            if (value.StartsWith(prefixes[i], System.StringComparison.Ordinal)) return true;
        }
        return false;
    }

    static Material CreateUnlit(Material source, Shader shader)
    {
        var unlit = new Material(shader)
        {
            name = source.name + " (Unlit)",
            hideFlags = HideFlags.DontSave,
        };

        // Base colour / texture (tiling and offset come along).
        if (TryFind(source, SourceBaseMapIds, out int baseMapId))
        {
            unlit.SetTexture(BaseMapId, source.GetTexture(baseMapId));
            unlit.SetTextureScale(BaseMapId, source.GetTextureScale(baseMapId));
            unlit.SetTextureOffset(BaseMapId, source.GetTextureOffset(baseMapId));
        }
        Color baseColor = TryFind(source, SourceBaseColorIds, out int baseColorId) ? source.GetColor(baseColorId) : Color.white;
        unlit.SetColor(BaseColorId, baseColor);

        // Emission: URP/Standard only emit with the _EMISSION keyword on; glTF always applies emissiveFactor.
        bool emissive = source.IsKeywordEnabled("_EMISSION") || source.HasProperty(SourceEmissiveFactorId);
        if (emissive)
        {
            Color emission = source.HasProperty(EmissionColorId) ? source.GetColor(EmissionColorId)
                : source.GetColor(SourceEmissiveFactorId);
            unlit.SetColor(EmissionColorId, emission);
            if (TryFind(source, SourceEmissionMapIds, out int emissionMapId) && source.GetTexture(emissionMapId) != null)
                unlit.SetTexture(EmissionMapId, source.GetTexture(emissionMapId));
        }
        else
        {
            unlit.SetColor(EmissionColorId, Color.clear);
        }

        // Alpha: cutout and/or blended, detected the same way for URP, Standard and glTF materials.
        bool alphaTest = source.IsKeywordEnabled("_ALPHATEST_ON")
            || (source.HasProperty(SourceAlphaClipId) && source.GetFloat(SourceAlphaClipId) > 0.5f);
        if (alphaTest)
        {
            unlit.EnableKeyword("_ALPHATEST_ON");
            unlit.SetFloat(CutoffId, TryFind(source, SourceCutoffIds, out int cutoffId) ? source.GetFloat(cutoffId) : 0.5f);
        }

        int queue = source.renderQueue;
        bool transparent = queue >= (int)RenderQueue.Transparent;
        if (transparent)
        {
            unlit.SetFloat(SrcBlendId, (float)BlendMode.SrcAlpha);
            unlit.SetFloat(DstBlendId, (float)BlendMode.OneMinusSrcAlpha);
            unlit.SetFloat(ZWriteId, 0f);
            unlit.SetOverrideTag("RenderType", "Transparent");
            // Not in the depth / depth-normals textures, like URP/Lit transparents.
            unlit.SetShaderPassEnabled("DepthOnly", false);
            unlit.SetShaderPassEnabled("DepthNormalsOnly", false);
        }
        else if (alphaTest)
        {
            unlit.SetOverrideTag("RenderType", "TransparentCutout");
        }
        unlit.renderQueue = queue;

        // Cull mode (glTF double-sided materials use _CullMode or the _DOUBLESIDED_ON keyword).
        float cull = (float)CullMode.Back;
        if (TryFind(source, SourceCullIds, out int cullId)) cull = source.GetFloat(cullId);
        else if (source.IsKeywordEnabled("_DOUBLESIDED_ON")) cull = (float)CullMode.Off;
        unlit.SetFloat(CullId, cull);

        // Solid single-sided surfaces show their back faces as a section while a CutoutVolume cuts.
        if (!transparent && cull == (float)CullMode.Back)
        {
            unlit.SetFloat(SectionFacesId, 1f);
            UpdateSection(unlit);
        }

        return unlit;
    }

    static bool TryFind(Material material, int[] ids, out int found)
    {
        for (int i = 0; i < ids.Length; i++)
        {
            if (material.HasProperty(ids[i])) { found = ids[i]; return true; }
        }
        found = 0;
        return false;
    }

    static int[] Ids(params string[] names)
    {
        var ids = new int[names.Length];
        for (int i = 0; i < names.Length; i++) ids[i] = Shader.PropertyToID(names[i]);
        return ids;
    }

    // Static state survives "Enter Play Mode without domain reload": start clean each session.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetState()
    {
        unlitBySource.Clear();
        sourceByUnlit.Clear();
        reportedShaders.Clear();
        Shading = DefaultShading;
    }
}
