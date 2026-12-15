using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Splines;

/// <summary>GameObject > Showcase > Water Flow: a straight cylinder of water with bubbles, ready to bend.</summary>
static class WaterFlowMenu
{
    const string MaterialFolder = "Assets/Graphics/Material/Water/";
    const string DetailPath = "Assets/Graphics/Texture/Water/WaterDetail.png";

    [MenuItem("GameObject/Showcase/Water Flow", false, 10)]
    static void Create(MenuCommand command)
    {
        Material water = GetMaterial("WaterFlow", "Showcase/WaterFlow");
        Material bubbles = GetMaterial("FlowBubbles", "Showcase/FlowBubbles");
        if (water == null || bubbles == null) return;

        // Inactive until complete, so the parts only start once their path exists.
        var root = new GameObject("Water Flow");
        root.SetActive(false);
        GameObjectUtility.SetParentAndAlign(root, command.context as GameObject);

        Spline spline = root.AddComponent<SplineContainer>().Spline;
        spline.Clear();
        spline.Add(new float3(-1.5f, 0f, 0f), TangentMode.AutoSmooth);
        spline.Add(new float3(1.5f, 0f, 0f), TangentMode.AutoSmooth);
        root.AddComponent<FlowPath>();
        Setup(root.AddComponent<WaterTube>(), water);

        var child = new GameObject("Bubbles");
        child.transform.SetParent(root.transform, false);
        child.layer = root.layer;
        Setup(child.AddComponent<FlowBubbles>(), bubbles);

        root.SetActive(true);
        Undo.RegisterCreatedObjectUndo(root, "Create Water Flow");
        Selection.activeGameObject = root;
    }

    static void Setup(FlowRenderer flow, Material material)
    {
        var renderer = flow.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
    }

    static Material GetMaterial(string materialName, string shaderName)
    {
        string path = MaterialFolder + materialName + ".mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material != null) return material;

        Shader shader = Shader.Find(shaderName);
        if (shader == null)
        {
            Debug.LogError($"[WaterFlowMenu] Shader '{shaderName}' not found.");
            return null;
        }
        material = new Material(shader);
        if (material.HasProperty("_DetailMap"))
            material.SetTexture("_DetailMap", AssetDatabase.LoadAssetAtPath<Texture2D>(DetailPath));
        System.IO.Directory.CreateDirectory(MaterialFolder);
        AssetDatabase.CreateAsset(material, path);
        return material;
    }
}
