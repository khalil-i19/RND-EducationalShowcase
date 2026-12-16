using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Tools > Showcase > Add Corner Effect / Add Ring Effect: adds a <see cref="ShowcaseEffect"/> next to the scene's
/// <see cref="ShowcaseViewer"/> with its material set up. Does nothing if there already is one.
/// </summary>
static class ShowcaseEffectSetup
{
    const string TextureFolder = "Assets/Graphics/Texture/Effect/";
    const string MaterialFolder = "Assets/Graphics/Material/Effect";
    const string Log = "[ShowcaseEffectSetup] ";

    [MenuItem("Tools/Showcase/Add Corner Effect")]
    static void AddCornerEffect()
    {
        Material material = GetMaterial("CornerBracket", "path6.png");
        GameObject go = Create<ShowcaseCornerEffect>("Corner Effect", material);
        if (go == null) return;
        go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);   // the particles align to it: lying flat
        SetUpParticles(go.GetComponent<ParticleSystem>(), material);
    }

    [MenuItem("Tools/Showcase/Add Ring Effect")]
    static void AddRingEffect()
    {
        Material material = GetMaterial("Ring", "path16.png");
        GameObject go = Create<ShowcaseRingEffect>("Ring Effect", material);
        if (go == null) return;
        var so = new SerializedObject(go.GetComponent<ShowcaseRingEffect>());
        so.FindProperty("material").objectReferenceValue = material;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>Null if it can't be added or already exists.</summary>
    static GameObject Create<T>(string name, Material material) where T : ShowcaseEffect
    {
        if (material == null) return null;

        var viewer = Object.FindAnyObjectByType<ShowcaseViewer>(FindObjectsInactive.Include);
        if (viewer == null) { Debug.LogError(Log + "Needs a ShowcaseViewer in the scene."); return null; }

        var existing = Object.FindAnyObjectByType<T>(FindObjectsInactive.Include);
        if (existing != null) { Debug.Log(Log + $"{name}: already in the scene.", existing); return null; }

        MarkEnvironments();

        var go = new GameObject(name);
        Undo.RegisterCreatedObjectUndo(go, "Add " + name);
        go.transform.SetParent(viewer.transform.parent, false);

        var so = new SerializedObject(go.AddComponent<T>());
        so.FindProperty("viewer").objectReferenceValue = viewer;
        so.ApplyModifiedPropertiesWithoutUndo();

        EditorSceneManager.MarkSceneDirty(go.scene);
        Selection.activeGameObject = go;
        Debug.Log(Log + $"{name} added.", go);
        return go;
    }

    /// <summary>Viewables that start at a viewpoint are seen from inside (buildings): no effects around them.</summary>
    static void MarkEnvironments()
    {
        foreach (var viewable in Object.FindObjectsByType<ShowcaseViewable>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (viewable.Viewpoint == null || viewable.IsEnvironment) continue;
            var so = new SerializedObject(viewable);
            so.FindProperty("isEnvironment").boolValue = true;
            so.ApplyModifiedProperties();
            Debug.Log(Log + $"\"{viewable.name}\" marked as an environment.", viewable);
        }
    }

    static Material GetMaterial(string name, string textureName)
    {
        string path = $"{MaterialFolder}/{name}.mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material != null) return material;

        Shader shader = Shader.Find("Showcase/CornerBracket");
        var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(TextureFolder + textureName);
        if (shader == null || texture == null) { Debug.LogError(Log + $"Missing the CornerBracket shader or {TextureFolder}{textureName}."); return null; }

        if (!AssetDatabase.IsValidFolder(MaterialFolder)) AssetDatabase.CreateFolder("Assets/Graphics/Material", "Effect");
        material = new Material(shader);
        material.SetTexture("_MainTex", texture);
        AssetDatabase.CreateAsset(material, path);
        return material;
    }

    static void SetUpParticles(ParticleSystem particles, Material material)
    {
        ParticleSystem.MainModule main = particles.main;
        main.loop = true;
        main.playOnAwake = true;
        main.startLifetime = 2.6f;
        main.startSpeed = 0f;
        main.maxParticles = 16;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Local;

        ParticleSystem.EmissionModule emission = particles.emission;
        emission.enabled = false;   // ShowcaseCornerEffect emits
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.enabled = false;

        // Drops fast, then slows down. Multiplies the speed the script gives.
        ParticleSystem.VelocityOverLifetimeModule velocity = particles.velocityOverLifetime;
        velocity.enabled = true;
        velocity.space = ParticleSystemSimulationSpace.World;
        velocity.speedModifier = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
            new Keyframe(0f, 1f, 0f, -0.4f), new Keyframe(1f, 0.1f, -1.2f, 0f)));

        var fade = new Gradient();
        fade.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.08f), new GradientAlphaKey(0f, 1f) });
        ParticleSystem.ColorOverLifetimeModule color = particles.colorOverLifetime;
        color.enabled = true;
        color.color = fade;

        var renderer = particles.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = material;
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.alignment = ParticleSystemRenderSpace.Local;
        renderer.maxParticleSize = 10f;   // no clamping to a fraction of the screen
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
    }
}
