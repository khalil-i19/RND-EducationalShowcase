using UnityEditor;
using UnityEditorInternal;

/// <summary>
/// Keeps water and bubbles moving outside Play mode. The shaders animate by themselves, but the Editor only redraws
/// its views when something changes. Turn it off in Tools > Showcase > Animate Water In Edit Mode.
/// </summary>
[InitializeOnLoad]
static class WaterFlowEditPreview
{
    const string MenuPath = "Tools/Showcase/Animate Water In Edit Mode";
    const string PrefKey = "Showcase.WaterFlow.AnimateInEditMode";
    const double Interval = 1.0 / 30.0;

    static bool animate;
    static double next;

    static WaterFlowEditPreview()
    {
        animate = EditorPrefs.GetBool(PrefKey, true);
        EditorApplication.update += Tick;
    }

    static void Tick()
    {
        if (!animate || FlowRenderer.ActiveCount == 0 || EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (EditorApplication.timeSinceStartup < next || !InternalEditorUtility.isApplicationActive) return;
        next = EditorApplication.timeSinceStartup + Interval;
        EditorApplication.QueuePlayerLoopUpdate();   // Game view
        SceneView.RepaintAll();
    }

    [MenuItem(MenuPath)]
    static void Toggle()
    {
        animate = !animate;
        EditorPrefs.SetBool(PrefKey, animate);
    }

    [MenuItem(MenuPath, true)]
    static bool Validate()
    {
        Menu.SetChecked(MenuPath, animate);
        return true;
    }
}
