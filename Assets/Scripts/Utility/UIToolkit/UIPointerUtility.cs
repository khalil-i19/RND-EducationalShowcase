using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// Pointer-over-UI checks for screen-space UI Toolkit documents, shared by world input handlers
/// (SceneViewController, PartInteractionController) so a press on the UI doesn't also drag or pick the 3D scene.
/// No allocations: safe to call every frame.
/// </summary>
public static class UIPointerUtility
{
    /// <summary>
    /// Is the pointer over a picked element of one of the documents (not just their full-screen root)?
    /// </summary>
    /// <param name="screenPosition">Input System screen position (bottom-left origin).</param>
    public static bool IsOverAny(UIDocument[] documents, Vector2 screenPosition)
    {
        if (documents == null) return false;

        for (int i = 0; i < documents.Length; i++)
        {
            if (IsOver(documents[i], screenPosition)) return true;
        }
        return false;
    }

    /// <inheritdoc cref="IsOverAny"/>
    public static bool IsOver(UIDocument document, Vector2 screenPosition)
    {
        if (document == null || !document.isActiveAndEnabled) return false;

        VisualElement root = document.rootVisualElement;
        IPanel panel = root?.panel;
        if (panel == null) return false;

        // Input System screen space is bottom-left based; panels are top-left based.
        Vector2 flipped = new Vector2(screenPosition.x, Screen.height - screenPosition.y);
        VisualElement picked = panel.Pick(RuntimePanelUtils.ScreenToPanel(panel, flipped));
        return picked != null && picked != root && root.Contains(picked);
    }
}
