using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Moves the menu/view switching of Scenes/Main.unity into one <see cref="ShowcaseViewer"/>
/// (Tools > Showcase > Wire Showcase Viewer). Safe to run again.
/// - Handlers/Viewer (ShowcaseViewer): menu, ViewControl, view camera and view objects (toolbar, interaction), read
///   from the existing menu items.
/// - Each menu item that shows a HologramReveal becomes one call, ShowcaseViewable.Open; the ShowcaseViewable (added
///   on the reveal's object) gets the item's focus target and the root it turned on (Machine, Complex...).
/// - The reveals' On Hide Complete lose their menu/view-camera/root calls, and ViewControl's OnExitRequested becomes
///   ShowcaseViewer.Close (other calls you added there are kept).
/// Also runs once by itself after compiling if Library/ShowcaseViewerSetup.pending exists (then deletes it).
/// </summary>
static class ShowcaseViewerSceneSetup
{
    const string ScenePath = "Assets/Scenes/Main.unity";
    const string PendingFile = "Library/ShowcaseViewerSetup.pending";
    const string Log = "[ShowcaseViewerSetup] ";

    [InitializeOnLoadMethod]
    static void RunPending()
    {
        if (!File.Exists(PendingFile)) return;
        EditorApplication.delayCall += () =>
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling) return;
            if (SceneManager.GetActiveScene().path != ScenePath)
            {
                Debug.LogWarning(Log + $"Open {ScenePath} and run Tools > Showcase > Wire Showcase Viewer.");
                return;
            }
            File.Delete(PendingFile);
            Run(save: true);
        };
    }

    [MenuItem("Tools/Showcase/Wire Showcase Viewer")]
    static void RunFromMenu()
    {
        if (SceneManager.GetActiveScene().path != ScenePath)
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene(ScenePath);
        }
        Run(save: false);
    }

    struct Call
    {
        public Object target;
        public string method;
        public bool boolArg;
        public Object objectArg;
    }

    static void Run(bool save)
    {
        var report = new StringBuilder(Log + "Done.\n");
        Scene scene = SceneManager.GetActiveScene();
        Undo.SetCurrentGroupName("Wire Showcase Viewer");
        int undoGroup = Undo.GetCurrentGroup();

        MenuController menu = Object.FindAnyObjectByType<MenuController>(FindObjectsInactive.Include);
        SceneViewController view = Object.FindAnyObjectByType<SceneViewController>(FindObjectsInactive.Include);
        if (menu == null || view == null)
        {
            Debug.LogError(Log + "Needs a MenuController and a SceneViewController (ViewControl) in the scene.");
            return;
        }

        // --- Viewer -----------------------------------------------------------------------------------------------
        ShowcaseViewer viewer = Object.FindAnyObjectByType<ShowcaseViewer>(FindObjectsInactive.Include);
        if (viewer == null)
        {
            var go = new GameObject("Viewer");
            Undo.RegisterCreatedObjectUndo(go, "Create Viewer");
            Transform handlers = FindRoot(scene, "Handlers");
            if (handlers != null) go.transform.SetParent(handlers, false);
            viewer = Undo.AddComponent<ShowcaseViewer>(go);
            report.AppendLine($"+ {(handlers != null ? "Handlers/" : "")}Viewer (ShowcaseViewer)");
        }

        var viewerSo = new SerializedObject(viewer);
        SetRefIfEmpty(viewerSo, "menu", menu.gameObject);
        SetRefIfEmpty(viewerSo, "view", view);
        viewerSo.ApplyModifiedProperties();

        // --- Menu items -------------------------------------------------------------------------------------------
        var roots = new HashSet<GameObject>();
        var viewables = new List<ShowcaseViewable>();
        var menuSo = new SerializedObject(menu);
        SerializedProperty items = menuSo.FindProperty("items");
        Undo.RecordObject(menu, "Convert menu items");

        for (int i = 0; i < items.arraySize; i++)
        {
            SerializedProperty entry = items.GetArrayElementAtIndex(i);
            string buttonName = entry.FindPropertyRelative("buttonName").stringValue;
            SerializedProperty calls = entry.FindPropertyRelative("onSelected.m_PersistentCalls.m_Calls");
            List<Call> list = ReadCalls(calls);

            HologramReveal reveal = null;
            foreach (Call c in list)
            {
                if (c.target is HologramReveal r && c.method == nameof(HologramReveal.Show)) { reveal = r; break; }
            }
            if (reveal == null)
            {
                foreach (Call c in list)
                {
                    if (c.target is ShowcaseViewable v)
                    {
                        if (!viewables.Contains(v)) viewables.Add(v);
                        if (v.Root != null) roots.Add(v.Root);
                    }
                }
                continue;   // already converted, or an item that doesn't open a model
            }

            ShowcaseViewable viewable = reveal.GetComponent<ShowcaseViewable>();
            if (viewable == null) viewable = Undo.AddComponent<ShowcaseViewable>(reveal.gameObject);
            var vso = new SerializedObject(viewable);
            SetRefIfEmpty(vso, "reveal", reveal);

            foreach (Call c in list)
            {
                if (c.method == "set_FocusTarget" && c.objectArg is Transform focus) SetRefIfEmpty(vso, "focusTarget", focus);
                if (c.method != "SetActive" || !(c.target is GameObject go) || !c.boolArg) continue;

                if (reveal.transform.IsChildOf(go.transform))
                {
                    SetRefIfEmpty(vso, "root", go);   // Machine, Complex...
                    roots.Add(go);
                }
                else if (go == view.gameObject || go == menu.gameObject) { }
                else if (go.GetComponent("CinemachineCamera") != null) SetRefIfEmpty(viewerSo, "viewCamera", go);
                else AddToArray(viewerSo, "viewObjects", go);   // toolbar, interaction...
            }
            vso.ApplyModifiedProperties();
            viewerSo.ApplyModifiedProperties();
            viewables.Add(viewable);

            // Replace the item's calls with the single Open: clear through serialization, add on the live object,
            // then re-read so the serialized view sees it.
            calls.arraySize = 0;
            menuSo.ApplyModifiedProperties();
            UnityEventTools.AddVoidPersistentListener(LiveItems(menu)[i].onSelected, viewable.Open);
            menuSo.Update();
            report.AppendLine($"~ {buttonName}: {viewable.name}.Open (root {(viewable.Root != null ? viewable.Root.name : "-")}, focus {viewable.FocusTarget.name})");
        }
        EditorUtility.SetDirty(menu);

        viewerSo.Update();
        Object viewCamera = viewerSo.FindProperty("viewCamera").objectReferenceValue;
        if (viewCamera == null) report.AppendLine("! View camera not found: assign ShowcaseViewer > View Camera (VCam - View)");

        // --- Reveals: drop the menu/camera/root switching ---------------------------------------------------------
        foreach (ShowcaseViewable v in viewables)
        {
            HologramReveal r = v.Reveal != null ? v.Reveal : v.GetComponent<HologramReveal>();
            if (r == null) continue;
            int removed = RemoveCalls(r, "OnHideComplete", c =>
                c.method == "SetActive" && (c.target == menu.gameObject || c.target == viewCamera || c.target is GameObject g && roots.Contains(g)));
            if (removed > 0) report.AppendLine($"~ {r.name} On Hide Complete: {removed} menu/camera call(s) removed (ShowcaseViewer does it)");
        }

        // --- Back -------------------------------------------------------------------------------------------------
        var viewObjects = new HashSet<Object>();
        SerializedProperty objs = viewerSo.FindProperty("viewObjects");
        for (int i = 0; i < objs.arraySize; i++) viewObjects.Add(objs.GetArrayElementAtIndex(i).objectReferenceValue);

        Undo.RecordObject(view, "Back to viewer");
        int dropped = RemoveCalls(view, "OnExitRequested", c =>
            c.target == null
            || c.target is HologramReveal
            || c.method == "SetActive" && (c.target == view.gameObject || c.target == menu.gameObject || c.target == viewCamera || viewObjects.Contains(c.target) || c.target is GameObject g && roots.Contains(g)));
        if (!HasCall(view.OnExitRequested, viewer, nameof(ShowcaseViewer.Close)))
        {
            UnityEventTools.AddVoidPersistentListener(view.OnExitRequested, viewer.Close);
        }
        EditorUtility.SetDirty(view);
        report.AppendLine($"~ ViewControl OnExitRequested: ShowcaseViewer.Close ({dropped} per-object call(s) removed)");

        Undo.CollapseUndoOperations(undoGroup);
        EditorSceneManager.MarkSceneDirty(scene);
        if (save) EditorSceneManager.SaveScene(scene);
        report.AppendLine(save ? "Scene saved." : "Scene marked dirty: save it to keep the changes.");
        Debug.Log(report.ToString());
    }

    #region HELPERS
    static List<MenuController.MenuItem> LiveItems(MenuController menu) =>
        (List<MenuController.MenuItem>)typeof(MenuController)
            .GetField("items", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .GetValue(menu);

    static List<Call> ReadCalls(SerializedProperty calls)
    {
        var list = new List<Call>();
        for (int i = 0; i < calls.arraySize; i++) list.Add(ReadCall(calls.GetArrayElementAtIndex(i)));
        return list;
    }

    static Call ReadCall(SerializedProperty call) => new Call
    {
        target = call.FindPropertyRelative("m_Target").objectReferenceValue,
        method = call.FindPropertyRelative("m_MethodName").stringValue,
        boolArg = call.FindPropertyRelative("m_Arguments.m_BoolArgument").boolValue,
        objectArg = call.FindPropertyRelative("m_Arguments.m_ObjectArgument").objectReferenceValue,
    };

    static int RemoveCalls(Object owner, string eventPath, System.Predicate<Call> match)
    {
        var so = new SerializedObject(owner);
        SerializedProperty calls = so.FindProperty(eventPath + ".m_PersistentCalls.m_Calls");
        int removed = 0;
        for (int i = calls.arraySize - 1; i >= 0; i--)
        {
            if (!match(ReadCall(calls.GetArrayElementAtIndex(i)))) continue;
            calls.DeleteArrayElementAtIndex(i);
            removed++;
        }
        so.ApplyModifiedProperties();
        return removed;
    }

    static bool HasCall(UnityEngine.Events.UnityEventBase evt, Object target, string method)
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

    static void AddToArray(SerializedObject so, string field, Object value)
    {
        SerializedProperty array = so.FindProperty(field);
        for (int i = 0; i < array.arraySize; i++)
        {
            if (array.GetArrayElementAtIndex(i).objectReferenceValue == value) return;
        }
        array.InsertArrayElementAtIndex(array.arraySize);
        array.GetArrayElementAtIndex(array.arraySize - 1).objectReferenceValue = value;
    }

    static Transform FindRoot(Scene scene, string name)
    {
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.name == name) return root.transform;
        }
        return null;
    }
    #endregion
}
