using System.Collections;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

/// <summary>
/// Wires part interaction into Scenes/Main.unity (Tools > Showcase > Wire Part Interaction). Safe to run again:
/// it only fills what is missing and never overwrites part info you typed.
/// - Handlers/Interaction (PartInteractionController): pointer blockers, starts inactive, and is
///   turned on/off with the View mode (menu item that enables ViewControl / SceneViewController.OnExitRequested).
/// - UI/PartInfoPanel (prefab instance) linked to the controller, and added to SceneViewController's pointer blockers.
/// - Steam Turbine: one InteractablePart per top-level group of the model, BoxColliders fitted to its meshes.
/// Also runs once by itself after compiling if Library/PartInteractionSetup.pending exists (then deletes it).
/// </summary>
static class PartInteractionSceneSetup
{
    const string ScenePath = "Assets/Scenes/Main.unity";
    const string PendingFile = "Library/PartInteractionSetup.pending";
    const string PanelPrefabPath = "Assets/Prefabs/UI/PartInfoPanel.prefab";
    const string Log = "[PartInteractionSetup] ";

    [InitializeOnLoadMethod]
    static void RunPending()
    {
        if (!File.Exists(PendingFile)) return;
        EditorApplication.delayCall += () =>
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling) return;
            if (SceneManager.GetActiveScene().path != ScenePath)
            {
                Debug.LogWarning(Log + $"Open {ScenePath} and run Tools > Showcase > Wire Part Interaction.");
                return;
            }
            File.Delete(PendingFile);
            Run(save: true);
        };
    }

    [MenuItem("Tools/Showcase/Wire Part Interaction")]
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
        Undo.SetCurrentGroupName("Wire Part Interaction");
        int undoGroup = Undo.GetCurrentGroup();

        PartInteractionController controller = Object.FindAnyObjectByType<PartInteractionController>(FindObjectsInactive.Include);
        SceneViewController view = Object.FindAnyObjectByType<SceneViewController>(FindObjectsInactive.Include);
        ViewToolbar toolbar = Object.FindAnyObjectByType<ViewToolbar>(FindObjectsInactive.Include);
        MenuController menu = Object.FindAnyObjectByType<MenuController>(FindObjectsInactive.Include);

        if (controller == null)
        {
            Debug.LogError(Log + "No PartInteractionController in the scene (expected Handlers/Interaction).");
            return;
        }

        // --- Info panel -------------------------------------------------------------------------------------
        PartInfoPanel panel = Object.FindAnyObjectByType<PartInfoPanel>(FindObjectsInactive.Include);
        if (panel == null)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PanelPrefabPath);
            GameObject uiRoot = GameObject.Find("UI");
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            if (uiRoot != null) instance.transform.SetParent(uiRoot.transform, false);
            Undo.RegisterCreatedObjectUndo(instance, "Add PartInfoPanel");
            panel = instance.GetComponent<PartInfoPanel>();
            report.AppendLine("+ PartInfoPanel prefab under UI");
        }
        SetRef(panel, "controller", controller);
        UIDocument panelDoc = panel.GetComponent<UIDocument>();
        UIDocument toolbarDoc = toolbar != null ? toolbar.GetComponent<UIDocument>() : null;

        // --- Controller -------------------------------------------------------------------------------------
        if (Camera.main != null) SetRefIfEmpty(controller, "targetCamera", Camera.main);
        AddToArray(controller, "pointerBlockers", toolbarDoc);
        AddToArray(controller, "pointerBlockers", panelDoc);
        report.AppendLine("~ PartInteractionController: pointer blockers (toolbar, info panel)");

        if (view != null)
        {
            AddToArray(view, "pointerBlockers", panelDoc);
            report.AppendLine("~ SceneViewController: info panel added to pointer blockers");
        }

        // --- Only active in View mode ----------------------------------------------------------------------
        GameObject interactionGo = controller.gameObject;
        if (view != null)
        {
            GameObject viewGo = view.gameObject;
            bool hooked = false;
            if (menu != null)
            {
                foreach (UnityEvent evt in MenuItemEvents(menu))
                {
                    if (!HasCall(evt, viewGo, "SetActive")) continue;
                    if (!HasCall(evt, interactionGo, "SetActive"))
                    {
                        Undo.RecordObject(menu, "Hook interaction");
                        UnityEventTools.AddBoolPersistentListener(evt, interactionGo.SetActive, true);
                        EditorUtility.SetDirty(menu);
                    }
                    hooked = true;
                }
            }
            if (!HasCall(view.OnExitRequested, interactionGo, "SetActive"))
            {
                Undo.RecordObject(view, "Hook interaction");
                UnityEventTools.AddBoolPersistentListener(view.OnExitRequested, interactionGo.SetActive, false);
                EditorUtility.SetDirty(view);
            }

            if (hooked)
            {
                Undo.RecordObject(interactionGo, "Hook interaction");
                interactionGo.SetActive(false);
                report.AppendLine("~ Interaction: starts inactive; menu item that opens the View enables it, Back disables it");
            }
            else
            {
                report.AppendLine("! No menu item enables ViewControl: Interaction left active (hover works on every screen)");
            }
        }

        // --- Turbine parts ---------------------------------------------------------------------------------
        Transform model = view != null && view.FocusTarget != null ? view.FocusTarget : GameObject.Find("Steam Turbine")?.transform;
        if (model == null)
        {
            report.AppendLine("! Model not found (SceneViewController focus target / \"Steam Turbine\")");
        }
        else
        {
            report.AppendLine("Model hierarchy:");
            AppendHierarchy(report, model, 1);

            // A part is a group node that directly holds meshes (Mesin, Mesin_Turbin_Atas, Pipa...). Nodes holding
            // only other groups (the model root, Mesin_Turbin) are containers: recurse into them instead.
            var groups = new System.Collections.Generic.List<Transform>();
            var containers = new System.Collections.Generic.List<Transform>();
            CollectPartGroups(model, groups, containers);

            // Containers that were made parts are kept: they hold the groups below them as sub-parts.
            foreach (Transform container in containers)
            {
                if (container.TryGetComponent(out InteractablePart _))
                    report.AppendLine($"  = {container.name}: container, already a part holding the groups below it");
            }

            report.AppendLine("Parts:");
            foreach (Transform group in groups)
            {
                InteractablePart part = group.GetComponent<InteractablePart>();
                if (part == null) part = Undo.AddComponent<InteractablePart>(group.gameObject);

                var so = new SerializedObject(part);
                // InteractablePart.Reset() pre-fills the GameObject name: treat that as "not set yet" too.
                SetStringIfDefault(so, "partName", ReadableName(group.name), group.name);
                SetStringIfDefault(so, "category", CategoryFor(group.name), null);
                so.ApplyModifiedProperties();

                int colliders = 0;
                foreach (MeshFilter filter in group.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (filter.sharedMesh == null || filter.GetComponent<Collider>() != null) continue;
                    InteractablePart.FitBoxCollider(Undo.AddComponent<BoxCollider>(filter.gameObject), filter.sharedMesh);
                    colliders++;
                }
                report.AppendLine($"  + {group.name} -> \"{part.PartName}\" [{part.Category}], {colliders} collider(s) added");
            }
        }

        Undo.CollapseUndoOperations(undoGroup);
        EditorSceneManager.MarkSceneDirty(scene);
        if (save) EditorSceneManager.SaveScene(scene);
        report.AppendLine(save ? "Scene saved." : "Scene marked dirty: save it to keep the changes.");
        Debug.Log(report.ToString());
    }

    #region HELPERS
    static IEnumerable MenuItemEvents(MenuController menu)
    {
        FieldInfo itemsField = typeof(MenuController).GetField("items", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        if (!(itemsField?.GetValue(menu) is IEnumerable items)) yield break;
        foreach (object item in items)
        {
            if (item is MenuController.MenuItem menuItem && menuItem.onSelected != null) yield return menuItem.onSelected;
        }
    }

    static bool HasCall(UnityEventBase evt, Object target, string method)
    {
        for (int i = 0; i < evt.GetPersistentEventCount(); i++)
        {
            if (evt.GetPersistentTarget(i) == target && evt.GetPersistentMethodName(i) == method) return true;
        }
        return false;
    }

    static void SetRef(Object owner, string field, Object value)
    {
        var so = new SerializedObject(owner);
        so.FindProperty(field).objectReferenceValue = value;
        so.ApplyModifiedProperties();
    }

    static void SetRefIfEmpty(Object owner, string field, Object value)
    {
        var so = new SerializedObject(owner);
        SerializedProperty p = so.FindProperty(field);
        if (p.objectReferenceValue == null) p.objectReferenceValue = value;
        so.ApplyModifiedProperties();
    }

    static void AddToArray(Object owner, string field, Object value)
    {
        if (value == null) return;
        var so = new SerializedObject(owner);
        SerializedProperty array = so.FindProperty(field);
        for (int i = 0; i < array.arraySize; i++)
        {
            if (array.GetArrayElementAtIndex(i).objectReferenceValue == value) return;
        }
        array.InsertArrayElementAtIndex(array.arraySize);
        array.GetArrayElementAtIndex(array.arraySize - 1).objectReferenceValue = value;
        so.ApplyModifiedProperties();
    }

    static void SetStringIfDefault(SerializedObject so, string field, string value, string defaultValue)
    {
        SerializedProperty p = so.FindProperty(field);
        if (string.IsNullOrEmpty(p.stringValue) || p.stringValue == defaultValue) p.stringValue = value;
    }

    static bool HasDirectMesh(Transform node)
    {
        if (node.GetComponent<MeshRenderer>() != null) return true;
        for (int i = 0; i < node.childCount; i++)
        {
            if (node.GetChild(i).GetComponent<MeshRenderer>() != null) return true;
        }
        return false;
    }

    static void CollectPartGroups(Transform node, System.Collections.Generic.List<Transform> groups, System.Collections.Generic.List<Transform> containers)
    {
        for (int i = 0; i < node.childCount; i++)
        {
            Transform child = node.GetChild(i);
            if (child.GetComponentInChildren<MeshRenderer>(true) == null) continue;

            if (HasDirectMesh(child))
            {
                groups.Add(child);
            }
            else
            {
                containers.Add(child);
                CollectPartGroups(child, groups, containers);
            }
        }
    }

    static void AppendHierarchy(StringBuilder sb, Transform t, int depth)
    {
        sb.Append(' ', depth * 2).Append(t.name);
        if (t.GetComponent<MeshRenderer>() != null) sb.Append(" (mesh)");
        sb.AppendLine();
        for (int i = 0; i < t.childCount; i++) AppendHierarchy(sb, t.GetChild(i), depth + 1);
    }

    /// <summary>"Steam_Turbine:Mesin_Turbin_Atas" -> "Machine Turbine Upper" style English name from the Indonesian node names.</summary>
    static string ReadableName(string nodeName)
    {
        int colon = nodeName.LastIndexOf(':');
        string bare = colon >= 0 ? nodeName.Substring(colon + 1) : nodeName;
        string[] tokens = bare.Split('_', ' ');

        var words = new System.Collections.Generic.List<string>();
        string number = null;
        string position = null;
        foreach (string token in tokens)
        {
            if (token.Length == 0) continue;
            if (int.TryParse(token, out _)) { number = token; continue; }
            switch (token.ToLowerInvariant())
            {
                case "atas": position = "Upper"; break;
                case "bawh":
                case "bawah": position = "Lower"; break;
                case "mesin": words.Add("Machine"); break;
                case "turbin": words.Add("Turbine"); break;
                case "tabung": words.Add("Cylinder"); break;
                case "pipa": words.Add("Pipe"); break;
                case "tutup": words.Add("Cover"); break;
                default: words.Add(char.ToUpperInvariant(token[0]) + token.Substring(1)); break;
            }
        }
        // "Machine Turbine" reads better as "Turbine"; "Machine Cylinder" as "Cylinder".
        if (words.Count > 1 && words[0] == "Machine") words.RemoveAt(0);

        string name = string.Join(" ", words);
        if (position != null) name = position + " " + name;
        if (number != null) name += " " + number;
        return name;
    }

    static string CategoryFor(string nodeName)
    {
        string n = nodeName.ToLowerInvariant();
        if (n.Contains("pipa")) return "Piping";
        if (n.Contains("turbin")) return "Turbine";
        if (n.Contains("tabung")) return "Cylinder";
        if (n.Contains("tutup")) return "Housing";
        return "Machinery";
    }
    #endregion
}
