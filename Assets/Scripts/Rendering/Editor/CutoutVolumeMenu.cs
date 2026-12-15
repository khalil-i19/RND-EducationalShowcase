using UnityEditor;
using UnityEngine;

/// <summary>GameObject > Showcase > Cutout Volume.</summary>
static class CutoutVolumeMenu
{
    [MenuItem("GameObject/Showcase/Cutout Volume", false, 11)]
    static void Create(MenuCommand command)
    {
        var volume = new GameObject("Cutout Volume", typeof(CutoutVolume));
        GameObjectUtility.SetParentAndAlign(volume, command.context as GameObject);
        Undo.RegisterCreatedObjectUndo(volume, "Create Cutout Volume");
        Selection.activeGameObject = volume;
    }
}
