using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The water surface: a tube around the baked path, as thick as the path says. Use with Showcase/WaterFlow.
/// </summary>
[AddComponentMenu("Showcase/Water Flow/Water Tube")]
public class WaterTube : FlowRenderer
{
    static readonly List<Vector3> vertices = new List<Vector3>();
    static readonly List<Vector3> normals = new List<Vector3>();
    static readonly List<Vector4> tangents = new List<Vector4>();
    static readonly List<Vector3> uvs = new List<Vector3>();
    static readonly List<ushort> triangles = new List<ushort>();

    static readonly int SidesId = Shader.PropertyToID("_FlowSides");
    static readonly int MaxRadiusId = Shader.PropertyToID("_FlowMaxRadius");

    // Quads along each cube face of a cut surface: enough for a round sphere.
    const int CutGrid = 10;

    [Tooltip("Vertices around the tube.")]
    [SerializeField, Range(6, 48)] int sides = 20;
    [Tooltip("Close both ends with a disc. Ignored on closed splines.")]
    [SerializeField] bool caps = true;
    [Tooltip("Close cuts made by CutoutVolumes with a water surface. Turn off for flows that are never cut (steam): a much smaller mesh.")]
    [SerializeField] bool cutSurfaces = true;

    protected override void WriteProperties(MaterialPropertyBlock block, FlowPathLookup lookup)
    {
        block.SetFloat(SidesId, sides);
        block.SetFloat(MaxRadiusId, lookup.MaxRadius);
    }

    protected override void BuildMesh(Mesh mesh, FlowPathLookup lookup)
    {
        vertices.Clear();
        normals.Clear();
        tangents.Clear();
        uvs.Clear();
        triangles.Clear();

        // First, so the tube blends over them.
        for (int i = 0; cutSurfaces && i < CutoutVolume.MaxVolumes; i++) AddCutSurface(i);
        int firstRing = vertices.Count;

        int rings = lookup.SampleCount;
        float spacing = lookup.Length / (rings - 1);

        // uv: x = around (0..1), y = along (0..1), z = 1 on the side, 0 on the caps (no flow detail there).
        for (int i = 0; i < rings; i++)
        {
            Vector3 center = lookup.Center(i), n = lookup.Normal(i), b = lookup.Binormal(i);
            float radius = lookup.Radius(i);
            Vector3 along = Vector3.Cross(n, b);
            float slope = RadiusSlope(lookup, i, spacing);

            for (int s = 0; s <= sides; s++)
            {
                float u = (float)s / sides;
                float angle = u * Mathf.PI * 2f;
                float cos = Mathf.Cos(angle), sin = Mathf.Sin(angle);
                Vector3 radial = n * cos + b * sin;
                Vector3 around = b * cos - n * sin;
                vertices.Add(center + radial * radius);
                normals.Add((radial - along * slope).normalized);
                tangents.Add(new Vector4(around.x, around.y, around.z, 1f));
                uvs.Add(new Vector3(u, (float)i / (rings - 1), 1f));
            }
        }

        int stride = sides + 1;
        for (int i = 0; i < rings - 1; i++)
        {
            for (int s = 0; s < sides; s++)
            {
                int a = firstRing + i * stride + s;
                AddTriangle(a, a + 1, a + stride);
                AddTriangle(a + 1, a + stride + 1, a + stride);
            }
        }

        if (caps && !lookup.Closed)
        {
            AddCap(lookup, 0, false);
            AddCap(lookup, rings - 1, true);
        }

        // At most 256 rings * 49 vertices plus caps and 4 cut surfaces: always fits 16-bit indices.
        mesh.Clear();
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetTangents(tangents);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(triangles, 0, false);
        mesh.bounds = lookup.Bounds;
    }

    // Inward facing cube for one CutoutVolume. The shader puts it on the volume's surface, keeps only what lies inside
    // the water, and collapses it when there is no such volume: cutting needs no mesh work on the CPU.
    // uv: xy = place on the face (-1..1), z = 2 + volume index. normal = out of the cube, tangent = face x axis.
    static void AddCutSurface(int volume)
    {
        for (int face = 0; face < 6; face++)
        {
            Vector3 normal = Vector3.zero, tangent = Vector3.zero;
            normal[face / 2] = face % 2 == 0 ? 1f : -1f;
            tangent[(face / 2 + 1) % 3] = 1f;

            int first = vertices.Count;
            for (int y = 0; y <= CutGrid; y++)
            {
                for (int x = 0; x <= CutGrid; x++)
                {
                    vertices.Add(Vector3.zero);
                    normals.Add(normal);
                    tangents.Add(new Vector4(tangent.x, tangent.y, tangent.z, 1f));
                    uvs.Add(new Vector3(x * 2f / CutGrid - 1f, y * 2f / CutGrid - 1f, 2f + volume));
                }
            }
            for (int y = 0; y < CutGrid; y++)
            {
                for (int x = 0; x < CutGrid; x++)
                {
                    int a = first + y * (CutGrid + 1) + x;
                    int above = a + CutGrid + 1;
                    AddTriangle(a, above, a + 1);
                    AddTriangle(a + 1, above, above + 1);
                }
            }
        }
    }

    void AddCap(FlowPathLookup lookup, int ring, bool end)
    {
        Vector3 center = lookup.Center(ring), n = lookup.Normal(ring), b = lookup.Binormal(ring);
        Vector3 normal = Vector3.Cross(n, b) * (end ? 1f : -1f);
        float radius = lookup.Radius(ring);
        int first = vertices.Count;

        AddCapVertex(center, normal, n);
        for (int s = 0; s <= sides; s++)
        {
            float angle = (float)s / sides * Mathf.PI * 2f;
            AddCapVertex(center + (n * Mathf.Cos(angle) + b * Mathf.Sin(angle)) * radius, normal, n);
        }
        for (int s = 1; s <= sides; s++)
        {
            if (end) AddTriangle(first, first + s, first + s + 1);
            else AddTriangle(first, first + s + 1, first + s);
        }
    }

    static void AddCapVertex(Vector3 position, Vector3 normal, Vector3 tangent)
    {
        vertices.Add(position);
        normals.Add(normal);
        tangents.Add(new Vector4(tangent.x, tangent.y, tangent.z, 1f));
        uvs.Add(Vector3.zero);
    }

    static void AddTriangle(int a, int b, int c)
    {
        triangles.Add((ushort)a);
        triangles.Add((ushort)b);
        triangles.Add((ushort)c);
    }

    static float RadiusSlope(FlowPathLookup lookup, int i, float spacing)
    {
        int last = lookup.SampleCount - 1;
        int before = i - 1, after = i + 1;
        if (lookup.Closed)
        {
            // Sample `last` repeats sample 0.
            if (before < 0) before = last - 1;
            if (after > last) after = 1;
            return (lookup.Radius(after) - lookup.Radius(before)) / (2f * spacing);
        }
        before = Mathf.Max(before, 0);
        after = Mathf.Min(after, last);
        return (lookup.Radius(after) - lookup.Radius(before)) / ((after - before) * spacing);
    }
}
