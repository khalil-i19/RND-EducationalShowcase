using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Air bubbles carried along the path, always inside the tube. Use with Showcase/FlowBubbles.
///
/// All bubbles are one mesh of camera-facing quads (one draw call). The vertex shader places each one from its
/// random seeds and the baked path (a small float texture, see FlowRenderer); the CPU does nothing per frame.
/// </summary>
[AddComponentMenu("Showcase/Water Flow/Flow Bubbles")]
public class FlowBubbles : FlowRenderer
{
    static readonly int SizeId = Shader.PropertyToID("_BubbleSize");
    static readonly int MotionId = Shader.PropertyToID("_BubbleMotion");

    [SerializeField, Range(1, 2000)] int count = 150;
    [Tooltip("Radius of the smallest and biggest bubbles. Small ones are more common. They shrink where the tube is too narrow.")]
    [SerializeField] Vector2 size = new Vector2(0.008f, 0.035f);
    [Tooltip("How much bubbles differ in speed. 0 = all move exactly with the water.")]
    [SerializeField, Range(0f, 0.9f)] float speedVariation = 0.35f;
    [Tooltip("Sideways drift, as a fraction of the tube radius.")]
    [SerializeField, Range(0f, 0.5f)] float wobble = 0.12f;
    [Tooltip("Drift cycles per second.")]
    [SerializeField, Min(0f)] float wobbleSpeed = 0.5f;
    [Tooltip("Another seed gives another arrangement.")]
    [SerializeField, Min(1)] int seed = 1;

    struct Vertex
    {
        public Vector3 corner;
        public Vector4 seeds;   // start along path, angle, distance from centre, size
    }

    static readonly VertexAttributeDescriptor[] layout =
    {
        new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
        new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 4),
    };

    int builtCount, builtSeed;

    protected override void OnEnable()
    {
        builtCount = 0;
        base.OnEnable();
    }

    protected override void BuildMesh(Mesh mesh, FlowPathLookup lookup)
    {
        // The quads only hold seeds, so a new path shape doesn't need new quads.
        if (builtCount != count || builtSeed != seed)
        {
            BuildQuads(mesh);
            builtCount = count;
            builtSeed = seed;
        }

        // The shader moves the quads, so culling needs the bounds of the whole tube.
        mesh.bounds = lookup.Bounds;
    }

    protected override void WriteProperties(MaterialPropertyBlock block, FlowPathLookup lookup)
    {
        float min = Mathf.Max(0f, Mathf.Min(size.x, size.y));
        block.SetVector(SizeId, new Vector4(min, Mathf.Max(min, Mathf.Max(size.x, size.y)), 0f, 0f));
        block.SetVector(MotionId, new Vector4(speedVariation, wobble, wobbleSpeed * Mathf.PI * 2f, 0f));
    }

    void BuildQuads(Mesh mesh)
    {
        var random = new Unity.Mathematics.Random((uint)Mathf.Max(1, seed) * 7919u);
        var vertices = new NativeArray<Vertex>(count * 4, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
        var indices = new NativeArray<ushort>(count * 6, Allocator.Temp, NativeArrayOptions.UninitializedMemory);

        for (int i = 0; i < count; i++)
        {
            // Evenly spread starts, jittered: no clumps and no gaps.
            var seeds = new Vector4((i + random.NextFloat()) / count, random.NextFloat(), random.NextFloat(), random.NextFloat());
            int v = i * 4, t = i * 6;
            vertices[v] = new Vertex { corner = new Vector3(-1f, -1f, 0f), seeds = seeds };
            vertices[v + 1] = new Vertex { corner = new Vector3(-1f, 1f, 0f), seeds = seeds };
            vertices[v + 2] = new Vertex { corner = new Vector3(1f, 1f, 0f), seeds = seeds };
            vertices[v + 3] = new Vertex { corner = new Vector3(1f, -1f, 0f), seeds = seeds };
            indices[t] = (ushort)v;
            indices[t + 1] = (ushort)(v + 1);
            indices[t + 2] = (ushort)(v + 2);
            indices[t + 3] = (ushort)v;
            indices[t + 4] = (ushort)(v + 2);
            indices[t + 5] = (ushort)(v + 3);
        }

        mesh.Clear();
        mesh.SetVertexBufferParams(vertices.Length, layout);
        mesh.SetVertexBufferData(vertices, 0, 0, vertices.Length);
        mesh.SetIndexBufferParams(indices.Length, IndexFormat.UInt16);
        mesh.SetIndexBufferData(indices, 0, 0, indices.Length);
        const MeshUpdateFlags noChecks = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices;
        mesh.subMeshCount = 1;
        mesh.SetSubMesh(0, new SubMeshDescriptor(0, indices.Length), noChecks);
        vertices.Dispose();
        indices.Dispose();
    }
}
