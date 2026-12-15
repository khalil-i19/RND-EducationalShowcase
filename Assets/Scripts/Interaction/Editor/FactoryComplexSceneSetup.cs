using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

/// <summary>
/// Sets up the Factory Complex warehouse in Scenes/Main.unity (Tools > Showcase > Wire Factory Warehouse). Safe to run
/// again: it only adds what is missing and never overwrites part info, viewpoints or settings you changed.
/// - Environment/Complex/warehouse6/Interactable: one InteractablePart + BoxCollider (fitted to the mesh) per prop (group stays active;
///   Complex, off by default, gates the whole facility).
/// - HologramReveal on warehouse6 (or the props group if warehouse6 has none): Spherical, outward from the bounds bottom.
/// - ShowcaseViewable on that object: root Complex, focus the props, camera starting at warehouse6/Viewpoint (created
///   inside the building, looking down its length: move it in the Scene view to taste).
/// - Menu item "item-warehouse" (Factory Complex page): one call, ShowcaseViewable.Open. Menu, ViewControl, view camera
///   and Back are handled by ShowcaseViewer (see ShowcaseViewerSceneSetup).
/// Also runs once by itself after compiling if Library/FactoryComplexSetup.pending exists (then deletes it).
/// </summary>
static class FactoryComplexSceneSetup
{
    const string ScenePath = "Assets/Scenes/Main.unity";
    const string PendingFile = "Library/FactoryComplexSetup.pending";
    const string PropsPath = "Complex/warehouse6/Interactable";   // under the Environment root
    const string MenuItemName = "item-warehouse";
    const string ViewpointName = "Viewpoint";
    const string Log = "[FactoryComplexSetup] ";

    // Node name (without the "NN. " prefix) -> display name, category, description.
    static readonly Dictionary<string, (string name, string category, string description)> PropInfo =
        new Dictionary<string, (string, string, string)>
        {
            { "kardus", ("Cardboard Boxes", "Packaging", "Corrugated boxes for packing and shipping goods. Stack heavy boxes at the bottom and keep stacks stable and below the safe height.") },
            { "bungkus", ("Wrapped Packages", "Packaging", "Goods bundled for dispatch. Clear labelling lets them be found, moved and shipped without opening them.") },
            { "bungkus plastik", ("Plastic-Wrapped Goods", "Packaging", "Stretch or shrink film holds a load together and keeps out dust and moisture during storage and transport.") },
            { "botol", ("Bottles", "Liquids", "Bottled liquids. Store upright, away from heat, and keep chemicals separate from other goods.") },
            { "gentong", ("Storage Drum", "Liquids", "A drum for bulk liquids such as oil or chemicals. Keep it sealed and labelled, ideally over a spill tray.") },
            { "gas", ("Gas Cylinder", "Hazardous Materials", "Compressed gas under high pressure. Secure it upright, keep the valve cap on, and store it away from heat and flames.") },
            { "box besi", ("Steel Crate", "Storage", "A sturdy metal crate for heavy parts and tools. Lift with equipment rather than by hand when it is loaded.") },
            { "kyu 2", ("Timber", "Materials", "Wooden boards and beams used for building, repairs and pallets. Store flat and dry so they don't warp.") },
            { "box kayu", ("Wooden Crate", "Storage", "A timber crate that protects goods in transport and storage, and can be stacked and moved by forklift.") },
            { "ondo", ("Ladder", "Equipment", "Gives access to high shelves. Check it before use, set it on firm ground and keep three points of contact while climbing.") },
        };

    [InitializeOnLoadMethod]
    static void RunPending()
    {
        if (!File.Exists(PendingFile)) return;
        EditorApplication.delayCall += () =>
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling) return;
            if (SceneManager.GetActiveScene().path != ScenePath)
            {
                Debug.LogWarning(Log + $"Open {ScenePath} and run Tools > Showcase > Wire Factory Warehouse.");
                return;
            }
            File.Delete(PendingFile);
            Run(save: true);
        };
    }

    [MenuItem("Tools/Showcase/Wire Factory Warehouse")]
    static void RunFromMenu()
    {
        if (SceneManager.GetActiveScene().path != ScenePath)
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene(ScenePath);
        }
        Run(save: false);
    }

    static void Run(bool save)
    {
        var report = new StringBuilder(Log + "Done.\n");
        Scene scene = SceneManager.GetActiveScene();
        Undo.SetCurrentGroupName("Wire Factory Warehouse");
        int undoGroup = Undo.GetCurrentGroup();

        MenuController menu = Object.FindAnyObjectByType<MenuController>(FindObjectsInactive.Include);
        Transform environment = FindRoot(scene, "Environment");
        Transform props = environment != null ? environment.Find(PropsPath) : null;
        if (menu == null || props == null)
        {
            Debug.LogError(Log + $"Missing: {(menu == null ? "MenuController " : "")}{(props == null ? "Environment/" + PropsPath : "")}");
            return;
        }
        Transform complex = ComplexRoot(environment, props);

        // --- Props: InteractablePart + collider -----------------------------------------------------------------
        report.AppendLine("Parts:");
        for (int i = 0; i < props.childCount; i++)
        {
            Transform child = props.GetChild(i);
            if (!child.TryGetComponent(out MeshRenderer renderer) || !child.TryGetComponent(out MeshFilter filter)) continue;

            InteractablePart part = child.GetComponent<InteractablePart>();
            if (part == null) part = Undo.AddComponent<InteractablePart>(child.gameObject);

            string key = StripNumber(child.name);
            PropInfo.TryGetValue(key, out var info);
            var so = new SerializedObject(part);
            // InteractablePart.Reset() pre-fills the GameObject name: treat that as "not set yet" too.
            SetStringIfDefault(so, "partName", info.name ?? key, child.name);
            SetStringIfDefault(so, "category", info.category ?? "Warehouse", null);
            SetStringIfDefault(so, "description", info.description ?? "", null);
            // Explicit renderer: HologramReveal adds hologram copies under each prop at runtime, which must not be outlined.
            SerializedProperty renderers = so.FindProperty("renderers");
            if (renderers.arraySize == 0)
            {
                renderers.arraySize = 1;
                renderers.GetArrayElementAtIndex(0).objectReferenceValue = renderer;
            }
            so.ApplyModifiedProperties();

            if (child.GetComponent<Collider>() == null && filter.sharedMesh != null)
            {
                InteractablePart.FitBoxCollider(Undo.AddComponent<BoxCollider>(child.gameObject), filter.sharedMesh);
            }
            if (renderer.gameObject.isStatic)
            {
                report.AppendLine($"  ! {child.name} is marked Static: untick Batching Static or the outline/hologram will be wrong");
            }
            report.AppendLine($"  + {child.name} -> \"{part.PartName}\" [{part.Category}]");
        }

        // --- Spherical reveal -----------------------------------------------------------------------------------
        // On the facility (warehouse6) when it has one, so the whole building reveals with its props.
        HologramReveal reveal = props.GetComponentInParent<HologramReveal>(true);
        bool newReveal = reveal == null;
        if (newReveal) reveal = Undo.AddComponent<HologramReveal>(props.gameObject);
        {
            var so = new SerializedObject(reveal);
            if (newReveal)
            {
                // Same materials as an existing reveal (e.g. the Steam Turbine's).
                foreach (HologramReveal other in Object.FindObjectsByType<HologramReveal>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    var template = new SerializedObject(other);
                    if (other == reveal || template.FindProperty("hologramMaterial").objectReferenceValue == null) continue;
                    so.FindProperty("hologramMaterial").objectReferenceValue = template.FindProperty("hologramMaterial").objectReferenceValue;
                    so.FindProperty("revealLitShader").objectReferenceValue = template.FindProperty("revealLitShader").objectReferenceValue;
                    break;
                }
                so.FindProperty("duration").floatValue = 2.5f;
            }
            so.FindProperty("shape").enumValueIndex = (int)HologramRevealShape.Spherical;
            so.FindProperty("range").enumValueIndex = (int)HologramRevealRange.Bounds;
            so.FindProperty("sphereDirection").enumValueIndex = (int)HologramRevealSphereDirection.Outward;
            so.FindProperty("sphereCenter").enumValueIndex = (int)HologramRevealSphereCenter.BoundsBottom;
            so.ApplyModifiedProperties();
        }
        report.AppendLine($"~ HologramReveal on {reveal.name}: Spherical, outward from bounds bottom{(newReveal ? " (added)" : "")}");

        // --- Viewable + camera start inside -----------------------------------------------------------------------
        GameObject facility = reveal.gameObject;
        ShowcaseViewable viewable = facility.GetComponent<ShowcaseViewable>();
        if (viewable == null) viewable = Undo.AddComponent<ShowcaseViewable>(facility);
        {
            var so = new SerializedObject(viewable);
            SetRefIfEmpty(so, "reveal", reveal);
            if (complex != null) SetRefIfEmpty(so, "root", complex.gameObject);
            SetRefIfEmpty(so, "focusTarget", props);

            if (so.FindProperty("viewpoint").objectReferenceValue == null)
            {
                Transform viewpoint = facility.transform.Find(ViewpointName);
                float pivotDistance;
                if (viewpoint == null) viewpoint = CreateViewpoint(facility.transform, props, out pivotDistance, report);
                else pivotDistance = so.FindProperty("viewpointPivotDistance").floatValue;
                so.FindProperty("viewpoint").objectReferenceValue = viewpoint;
                so.FindProperty("viewpointPivotDistance").floatValue = pivotDistance;
            }
            so.ApplyModifiedProperties();
        }
        report.AppendLine($"~ ShowcaseViewable on {facility.name}: root {(complex != null ? complex.name : "-")}, focus {props.name}, camera starts at {ViewpointName}");

        // --- Menu item: one call ----------------------------------------------------------------------------------
        Undo.RecordObject(menu, "Wire menu");
        if (ItemIndex(menu, MenuItemName) < 0)
        {
            var so = new SerializedObject(menu);
            SerializedProperty items = so.FindProperty("items");
            items.arraySize++;
            SerializedProperty entry = items.GetArrayElementAtIndex(items.arraySize - 1);
            entry.FindPropertyRelative("buttonName").stringValue = MenuItemName;
            entry.FindPropertyRelative("onSelected.m_PersistentCalls.m_Calls").arraySize = 0;
            so.ApplyModifiedProperties();
            report.AppendLine($"+ Menu item \"{MenuItemName}\"");
        }
        MenuController.MenuItem item = FindItem(menu, MenuItemName);
        if (item.onSelected.GetPersistentEventCount() == 0)
        {
            UnityEventTools.AddVoidPersistentListener(item.onSelected, viewable.Open);
            EditorUtility.SetDirty(menu);
            report.AppendLine($"~ {MenuItemName}: {facility.name}.Open");
        }
        else if (!HasCall(item.onSelected, viewable, nameof(ShowcaseViewable.Open)))
        {
            report.AppendLine($"! {MenuItemName} has other calls: run Tools > Showcase > Wire Showcase Viewer to convert them to Open");
        }

        // --- Start state ----------------------------------------------------------------------------------------
        if (!props.gameObject.activeSelf)
        {
            Undo.RecordObject(props.gameObject, "Props active");
            props.gameObject.SetActive(true);
            report.AppendLine($"~ {props.name}: active (Complex gates it)");
        }

        Undo.CollapseUndoOperations(undoGroup);
        EditorSceneManager.MarkSceneDirty(scene);
        if (save) EditorSceneManager.SaveScene(scene);
        report.AppendLine(save ? "Scene saved." : "Scene marked dirty: save it to keep the changes.");
        Debug.Log(report.ToString());
    }

    #region HELPERS
    /// <summary>
    /// A viewpoint inside the building: near one end of its longest horizontal axis, a third of the way up, looking
    /// down the length toward the props. Child of the facility so it moves with it.
    /// </summary>
    static Transform CreateViewpoint(Transform facility, Transform props, out float pivotDistance, StringBuilder report)
    {
        Bounds building = MeasureBounds(facility, out bool anyBuilding);
        Bounds stuff = MeasureBounds(props, out bool anyProps);
        if (!anyBuilding) building = new Bounds(facility.position, Vector3.one * 10f);
        if (!anyProps) stuff = building;

        bool alongX = building.size.x >= building.size.z;
        float length = alongX ? building.size.x : building.size.z;
        Vector3 position = building.center;
        position.y = building.min.y + building.size.y * 0.35f;
        if (alongX) position.x = building.min.x + length * 0.08f;
        else position.z = building.min.z + length * 0.08f;

        Vector3 lookAt = new Vector3(stuff.center.x, stuff.min.y + stuff.size.y * 0.3f, stuff.center.z);
        Vector3 direction = lookAt - position;
        if (direction.sqrMagnitude < 1e-4f) direction = alongX ? Vector3.right : Vector3.forward;

        var go = new GameObject(ViewpointName);
        Undo.RegisterCreatedObjectUndo(go, "Create viewpoint");
        go.transform.SetParent(facility, false);
        go.transform.SetPositionAndRotation(position, Quaternion.LookRotation(direction, Vector3.up));

        pivotDistance = Mathf.Max(1f, direction.magnitude * 0.5f);
        report.AppendLine($"+ {facility.name}/{ViewpointName} inside the building at {position} (move it to taste)");
        return go.transform;
    }

    static Bounds MeasureBounds(Transform root, out bool any)
    {
        any = false;
        Bounds bounds = default;
        foreach (MeshRenderer r in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            MeshFilter f = r.GetComponent<MeshFilter>();
            if (f == null || f.sharedMesh == null) continue;
            // Mesh bounds in world space: renderer.bounds is empty for objects that are inactive in the editor.
            Bounds local = f.sharedMesh.bounds;
            Matrix4x4 m = r.transform.localToWorldMatrix;
            for (int i = 0; i < 8; i++)
            {
                Vector3 e = local.extents;
                Vector3 corner = m.MultiplyPoint3x4(local.center + new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z));
                if (!any) { bounds = new Bounds(corner, Vector3.zero); any = true; }
                else bounds.Encapsulate(corner);
            }
        }
        return bounds;
    }

    static Transform FindRoot(Scene scene, string name)
    {
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.name == name) return root.transform;
        }
        return null;
    }

    /// <summary>The props' ancestor directly under Environment ("Complex").</summary>
    static Transform ComplexRoot(Transform environment, Transform props)
    {
        Transform t = props;
        while (t.parent != null && t.parent != environment) t = t.parent;
        return t.parent == environment ? t : null;
    }

    static List<MenuController.MenuItem> Items(MenuController menu)
    {
        FieldInfo field = typeof(MenuController).GetField("items", BindingFlags.Instance | BindingFlags.NonPublic);
        return field?.GetValue(menu) as List<MenuController.MenuItem>;
    }

    static MenuController.MenuItem FindItem(MenuController menu, string buttonName) => Items(menu)?.Find(i => i.buttonName == buttonName);

    static int ItemIndex(MenuController menu, string buttonName) => Items(menu)?.FindIndex(i => i.buttonName == buttonName) ?? -1;

    static bool HasCall(UnityEventBase evt, Object target, string method)
    {
        for (int i = 0; i < evt.GetPersistentEventCount(); i++)
        {
            if (evt.GetPersistentTarget(i) == target && evt.GetPersistentMethodName(i) == method) return true;
        }
        return false;
    }

    static void SetRefIfEmpty(SerializedObject so, string field, Object value)
    {
        SerializedProperty p = so.FindProperty(field);
        if (p.objectReferenceValue == null) p.objectReferenceValue = value;
    }

    static void SetStringIfDefault(SerializedObject so, string field, string value, string defaultValue)
    {
        SerializedProperty p = so.FindProperty(field);
        if (string.IsNullOrEmpty(p.stringValue) || p.stringValue == defaultValue) p.stringValue = value;
    }

    /// <summary>"09. kardus" -> "kardus".</summary>
    static string StripNumber(string nodeName)
    {
        int dot = nodeName.IndexOf(". ", StringComparison.Ordinal);
        return (dot >= 0 ? nodeName.Substring(dot + 2) : nodeName).Trim();
    }
    #endregion
}
