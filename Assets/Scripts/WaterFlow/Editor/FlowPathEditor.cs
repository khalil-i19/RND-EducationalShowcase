using UnityEditor;
using UnityEngine;
using UnityEngine.Splines;

/// <summary>
/// FlowPath Inspector and Scene handles: one dot per knot on the edge of the tube, drag it to change the thickness
/// there. Move, add and remove knots with the Splines package's own tools.
/// </summary>
[CustomEditor(typeof(FlowPath))]
class FlowPathEditor : Editor
{
    static readonly Color HandleColor = new Color(0.35f, 0.85f, 1f);
    static readonly Color RingColor = new Color(0.35f, 0.85f, 1f, 0.6f);

    static bool showKnots = true;

    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();

        var path = (FlowPath)target;
        Spline spline = path.Spline;
        if (spline == null || spline.Count < 2)
        {
            EditorGUILayout.HelpBox("The first spline needs at least two knots.", MessageType.Warning);
            return;
        }
        if (path.Container.Splines.Count > 1)
            EditorGUILayout.HelpBox("Only the first spline of the container is used.", MessageType.Info);

        EditorGUILayout.Space();
        showKnots = EditorGUILayout.BeginFoldoutHeaderGroup(showKnots, "Thickness Per Knot (x Radius)");
        if (showKnots)
        {
            for (int i = 0; i < spline.Count; i++)
            {
                EditorGUI.BeginChangeCheck();
                float value = EditorGUILayout.Slider($"Knot {i}", path.GetThickness(i), 0.05f, 4f);
                if (EditorGUI.EndChangeCheck()) SetThickness(path, i, value);
            }
            if (GUILayout.Button("Reset To Cylinder"))
            {
                Undo.RecordObject(path.Container, "Reset Flow Thickness");
                path.ResetThickness();
                Changed(path);
            }
        }
        EditorGUILayout.EndFoldoutHeaderGroup();

        EditorGUILayout.Space();
        FlowPathLookup lookup = path.Lookup;
        EditorGUILayout.HelpBox(lookup.IsValid
            ? $"Baked: {lookup.SampleCount} samples, length {lookup.Length:0.##}{(lookup.Closed ? ", closed" : "")}. Updates by itself."
            : "Not baked yet.", MessageType.None);
        if (lookup.IsValid && lookup.HasFold(out float at))
            EditorGUILayout.HelpBox($"The tube folds into itself at {at * 100f:0}% of the path: it is thicker than the bend is wide. Widen the bend or reduce the thickness there.", MessageType.Warning);
        if (GUILayout.Button("Bake Now")) path.Bake();
    }

    void OnSceneGUI()
    {
        var path = (FlowPath)target;
        Spline spline = path.Spline;
        FlowPathLookup lookup = path.Lookup;
        if (spline == null || spline.Count < 2 || !lookup.IsValid || !path.isActiveAndEnabled) return;

        Camera camera = Camera.current;
        if (camera == null) return;

        using (new Handles.DrawingScope(HandleColor, path.transform.localToWorldMatrix))
        {
            Vector3 cameraForward = path.transform.InverseTransformDirection(camera.transform.forward);
            for (int i = 0; i < spline.Count; i++)
            {
                float t = spline.ConvertIndexUnit(i, PathIndexUnit.Knot, PathIndexUnit.Normalized);
                lookup.Evaluate(t, out _, out _, out Vector3 normal, out Vector3 binormal);
                Vector3 center = spline[i].Position;
                Vector3 tangent = Vector3.Cross(normal, binormal);
                float radius = path.Radius * path.GetThickness(i);

                Handles.color = RingColor;
                Handles.DrawWireDisc(center, tangent, radius, 2f);

                // On the silhouette of the tube as seen from the current view.
                Vector3 side = Vector3.Cross(tangent, cameraForward);
                side = side.sqrMagnitude > 1e-4f ? side.normalized : normal;
                Vector3 position = center + side * radius;

                Handles.color = HandleColor;
                EditorGUI.BeginChangeCheck();
                Vector3 moved = Handles.Slider(position, side, HandleUtility.GetHandleSize(position) * 0.07f, Handles.DotHandleCap, 0f);
                if (EditorGUI.EndChangeCheck())
                {
                    float newRadius = Mathf.Max(0.001f, Vector3.Dot(moved - center, side));
                    SetThickness(path, i, newRadius / path.Radius);
                }
            }
        }
    }

    static void SetThickness(FlowPath path, int knot, float value)
    {
        Undo.RecordObject(path.Container, "Change Flow Thickness");
        path.SetThickness(knot, value);
        Changed(path);
    }

    static void Changed(FlowPath path)
    {
        EditorUtility.SetDirty(path.Container);
        PrefabUtility.RecordPrefabInstancePropertyModifications(path.Container);
    }
}
