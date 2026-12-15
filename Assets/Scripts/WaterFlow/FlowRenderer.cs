using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Base of the two things drawn along a <see cref="FlowPath"/>. Owns a generated mesh (never saved into the scene)
/// and rebuilds it only when the path is baked or a setting changes. All animation happens in the shaders, so
/// nothing runs per frame in a build.
/// </summary>
[ExecuteAlways]
[DisallowMultipleComponent]
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public abstract class FlowRenderer : MonoBehaviour
{
    static readonly int LookupId = Shader.PropertyToID("_FlowLookup");
    static readonly int LookupSizeId = Shader.PropertyToID("_FlowLookupSize");

#if UNITY_EDITOR
    /// <summary>Enabled flow renderers, so the Editor knows whether there is anything to animate.</summary>
    public static int ActiveCount { get; private set; }
#endif

    [Tooltip("Path to follow. Empty = the FlowPath on this object or a parent.")]
    [SerializeField] FlowPath path;

    Mesh mesh;
    Texture2D lookupTexture;
    MeshRenderer meshRenderer;
    MaterialPropertyBlock block;
    FlowPath subscribed;

    public FlowPath Path => subscribed;

    /// <summary>Fills <paramref name="mesh"/> from the baked path.</summary>
    protected abstract void BuildMesh(Mesh mesh, FlowPathLookup lookup);

    /// <summary>Adds shader properties next to the shared flow ones.</summary>
    protected virtual void WriteProperties(MaterialPropertyBlock block, FlowPathLookup lookup) { }

    protected void Rebuild()
    {
        if (mesh == null || subscribed == null) return;
        FlowPathLookup lookup = subscribed.Lookup;
        if (!lookup.IsValid)
        {
            mesh.Clear();
            return;
        }
        UploadLookup(lookup);
        BuildMesh(mesh, lookup);
        ApplyProperties();
    }

    protected void ApplyProperties()
    {
        if (lookupTexture == null || subscribed == null || !subscribed.Lookup.IsValid) return;
        block.Clear();
        subscribed.WriteFlow(block);
        block.SetTexture(LookupId, lookupTexture);
        block.SetFloat(LookupSizeId, subscribed.Lookup.SampleCount);
        WriteProperties(block, subscribed.Lookup);
        meshRenderer.SetPropertyBlock(block);
    }

    void UploadLookup(FlowPathLookup lookup)
    {
        if (lookupTexture == null || lookupTexture.width != lookup.SampleCount)
        {
            DestroyGenerated(lookupTexture);
            // Full float for precision far from the origin. WebGL2 can't always filter it, so the shader reads
            // exact texels and interpolates itself.
            lookupTexture = new Texture2D(lookup.SampleCount, FlowPathLookup.RowCount, TextureFormat.RGBAFloat, false, true)
            {
                name = "FlowLookup",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave,
            };
        }
        lookupTexture.SetPixelData(lookup.Data, 0);
        lookupTexture.Apply(false, false);
    }

    protected virtual void OnEnable()
    {
#if UNITY_EDITOR
        ActiveCount++;
#endif
        meshRenderer = GetComponent<MeshRenderer>();
        block ??= new MaterialPropertyBlock();
        mesh = new Mesh { name = GetType().Name, hideFlags = HideFlags.HideAndDontSave };
        GetComponent<MeshFilter>().sharedMesh = mesh;

        subscribed = path != null ? path : GetComponentInParent<FlowPath>(true);
        if (subscribed == null)
        {
            Debug.LogWarning($"[{GetType().Name}] '{name}' has no FlowPath on itself or a parent.", this);
            return;
        }
        subscribed.Baked += Rebuild;
        subscribed.FlowChanged += ApplyProperties;
        Rebuild();
    }

    protected virtual void OnDisable()
    {
#if UNITY_EDITOR
        ActiveCount--;
#endif
        if (subscribed != null)
        {
            subscribed.Baked -= Rebuild;
            subscribed.FlowChanged -= ApplyProperties;
        }
        subscribed = null;
        DestroyGenerated(mesh);
        mesh = null;
        DestroyGenerated(lookupTexture);
        lookupTexture = null;
    }

    protected static void DestroyGenerated(Object generated)
    {
        if (generated == null) return;
        if (Application.isPlaying) Destroy(generated);
        else DestroyImmediate(generated);
    }

#if UNITY_EDITOR
    protected virtual void Reset()
    {
        var r = GetComponent<MeshRenderer>();
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        r.lightProbeUsage = LightProbeUsage.Off;
    }

    protected virtual void OnValidate()
    {
        // Not allowed to touch renderers inside OnValidate.
        UnityEditor.EditorApplication.delayCall += () =>
        {
            if (this == null || !isActiveAndEnabled) return;
            FlowPath wanted = path != null ? path : GetComponentInParent<FlowPath>(true);
            if (wanted != subscribed)
            {
                OnDisable();
                OnEnable();
            }
            else
            {
                Rebuild();
            }
        };
    }
#endif
}
