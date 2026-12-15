using UnityEngine;

/// <summary>
/// Opens a machine lengthwise with a <see cref="CutoutVolume"/> box: everything on the camera's side of this object's
/// local YZ plane is cut away. Walk around to the other side and the cut follows. Parts with
/// <see cref="CutoutExempt"/> stay whole.
/// </summary>
[AddComponentMenu("Showcase/Machine/Cutaway View")]
public class CutawayView : MonoBehaviour
{
    [Tooltip("Box volume below this object, inactive in the scene. Its position and size along local Y and Z are kept; X is animated.")]
    [SerializeField] CutoutVolume volume;
    [Tooltip("Cut as well while open, where they are: clears faces inside a part that isn't modelled hollow, which would otherwise cover what it holds.")]
    [SerializeField] CutoutVolume[] hollows;
    [Tooltip("How far the cut reaches sideways from the middle: a little more than half the machine's width.")]
    [SerializeField, Min(0.01f)] float halfWidth = 1.7f;
    [SerializeField, Min(0.01f)] float seconds = 0.8f;
    [Tooltip("The camera must be this far past the middle before the cut changes sides.")]
    [SerializeField, Min(0f)] float sideMargin = 0.75f;
    [Tooltip("Empty = Camera.main (looked up once).")]
    [SerializeField] Camera viewCamera;

    float amount;
    float side = 1f;

    public bool IsOpen { get; private set; }

    public void SetOpen(bool open) => IsOpen = open;

    public void ResetInstant()
    {
        IsOpen = false;
        amount = 0f;
        Show(false);
    }

    float WantedSide()
    {
        if (viewCamera == null) viewCamera = Camera.main;
        if (viewCamera == null) return side;
        float x = transform.InverseTransformPoint(viewCamera.transform.position).x;
        return Mathf.Abs(x) < sideMargin ? side : Mathf.Sign(x);
    }

    void Update()
    {
        if (volume == null || (!IsOpen && amount <= 0f)) return;

        float wantedSide = WantedSide();
        if (amount <= 0f) side = wantedSide;
        // Closes before it opens again on the other side.
        float target = IsOpen && wantedSide == side ? 1f : 0f;
        if (amount == target) return;

        amount = Mathf.MoveTowards(amount, target, Time.deltaTime / seconds);
        float width = Mathf.SmoothStep(0f, 1f, amount) * halfWidth;

        Transform box = volume.transform;
        Vector3 position = box.localPosition, scale = box.localScale;
        position.x = side * (halfWidth - width * 0.5f);   // grows inwards from the outside
        scale.x = Mathf.Max(width, 0.001f);
        box.localPosition = position;
        box.localScale = scale;

        Show(amount > 0f);
    }

    // The main volume first: the first one enabled gives the section colour.
    void Show(bool show)
    {
        if (volume != null && volume.gameObject.activeSelf != show) volume.gameObject.SetActive(show);
        if (hollows == null) return;
        for (int i = 0; i < hollows.Length; i++)
        {
            if (hollows[i] != null && hollows[i].gameObject.activeSelf != show) hollows[i].gameObject.SetActive(show);
        }
    }

    void OnDisable() => ResetInstant();
}
