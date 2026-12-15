using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// One-off scene clean-ups for the WebGL/mobile target (Tools > Showcase > Mobile). They work on the open scenes, can be
/// undone, and only mark the scenes dirty: save to keep the changes.
/// - Replace Mesh Colliders: every MeshCollider becomes a BoxCollider fitted to its mesh (no cooking hitch, cheap
///   raycasts on high-poly parts). Trigger flag, physic material and enabled state are kept.
/// - Disable Light Shadows: every Light stops casting shadows (models are shown unlit, so the shadow map only costs a
///   second draw of the whole scene).
/// </summary>
static class MobileOptimizationTools
{
    const string Log = "[MobileOptimization] ";
    const string ScenePath = "Assets/Scenes/Main.unity";
    const string PendingFile = "Library/MobileOptimization.pending";

    /// <summary>
    /// Runs both clean-ups on Scenes/Main.unity, saves it and turns Development Build off, once, after compiling if
    /// Library/MobileOptimization.pending exists (then deletes it). Same pattern as the scene setup scripts.
    /// </summary>
    [InitializeOnLoadMethod]
    static void RunPending()
    {
        if (!System.IO.File.Exists(PendingFile)) return;
        EditorApplication.delayCall += () =>
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling) return;
            System.IO.File.Delete(PendingFile);

            EditorUserBuildSettings.development = false;
            Debug.Log(Log + "Development Build turned off.");

            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                Debug.LogWarning(Log + $"Open {ScenePath} and run Tools > Showcase > Mobile > Replace Mesh Colliders / Disable Light Shadows.");
                return;
            }
            ReplaceMeshColliders();
            DisableLightShadows();
            EditorSceneManager.SaveScene(scene);
            Debug.Log(Log + "Scene saved.");
        };
    }

    [MenuItem("Tools/Showcase/Mobile/Replace Mesh Colliders With Box Colliders")]
    static void ReplaceMeshColliders()
    {
        int undoGroup = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Replace Mesh Colliders With Box Colliders");

        var report = new StringBuilder();
        int replaced = 0;
        foreach (MeshCollider meshCollider in FindInOpenScenes<MeshCollider>())
        {
            Mesh mesh = meshCollider.sharedMesh;
            if (mesh == null && meshCollider.TryGetComponent(out MeshFilter filter)) mesh = filter.sharedMesh;

            GameObject go = meshCollider.gameObject;
            bool isTrigger = meshCollider.isTrigger;
            bool enabled = meshCollider.enabled;
            PhysicsMaterial material = meshCollider.sharedMaterial;

            Undo.DestroyObjectImmediate(meshCollider);
            if (go.TryGetComponent(out BoxCollider box))
            {
                report.AppendLine($"  = {go.name}: already has a BoxCollider, kept it");
            }
            else
            {
                box = Undo.AddComponent<BoxCollider>(go);
                if (mesh != null) InteractablePart.FitBoxCollider(box, mesh);
                box.isTrigger = isTrigger;
                box.enabled = enabled;
                box.sharedMaterial = material;
                report.AppendLine($"  + {go.name}{(mesh == null ? " (no mesh: default size)" : "")}");
            }
            replaced++;
            EditorSceneManager.MarkSceneDirty(go.scene);
        }

        Undo.CollapseUndoOperations(undoGroup);
        Debug.Log(Log + $"{replaced} MeshCollider(s) replaced. Save the scene to keep the changes.\n{report}");
    }

    [MenuItem("Tools/Showcase/Mobile/Disable Light Shadows")]
    static void DisableLightShadows()
    {
        int undoGroup = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Disable Light Shadows");

        int changed = 0;
        foreach (Light light in FindInOpenScenes<Light>())
        {
            if (light.shadows == LightShadows.None) continue;
            Undo.RecordObject(light, "Disable Light Shadows");
            light.shadows = LightShadows.None;
            EditorSceneManager.MarkSceneDirty(light.gameObject.scene);
            changed++;
        }

        Undo.CollapseUndoOperations(undoGroup);
        Debug.Log(Log + $"Shadows turned off on {changed} light(s). Save the scene to keep the changes.");
    }

    /// <summary>Components of type T in the loaded scenes, inactive objects included (no prefab assets).</summary>
    static T[] FindInOpenScenes<T>() where T : Component
    {
        var found = new System.Collections.Generic.List<T>();
        for (int s = 0; s < SceneManager.sceneCount; s++)
        {
            Scene scene = SceneManager.GetSceneAt(s);
            if (!scene.isLoaded) continue;
            foreach (GameObject root in scene.GetRootGameObjects())
                found.AddRange(root.GetComponentsInChildren<T>(true));
        }
        return found.ToArray();
    }
}
