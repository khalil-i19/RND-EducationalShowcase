using UnityEngine;

/// <summary>
/// Poses the head of the pseudo-3D avatar and keeps it inside the range the artwork was drawn for. Turning drives the
/// HeadTurn bone together with the TurnLeft/TurnRight blend shapes, which redraw the jaw, far cheek and far eye.
/// </summary>
[AddComponentMenu("Showcase/Avatar/Pseudo Avatar Head")]
[DisallowMultipleComponent]
public class PseudoAvatarHead : MonoBehaviour
{
    /// <summary>The turn the corrective blend shapes were drawn at: weight 100 means exactly this angle.</summary>
    public const float MaxYaw = 30f;
    public const float MaxPitch = 8f;
    public const float MaxRoll = 8f;

    static readonly float SinMaxYaw = Mathf.Sin(MaxYaw * Mathf.Deg2Rad);

    [Header("Pose (degrees)")]
    [Tooltip("Turn. Positive = the character's own right.")]
    [SerializeField, Range(-MaxYaw, MaxYaw)] float yaw;
    [Tooltip("Nod. Positive = down. The limit shrinks as the head turns.")]
    [SerializeField, Range(-MaxPitch, MaxPitch)] float pitch;
    [Tooltip("Sideways tilt of the whole head.")]
    [SerializeField, Range(-MaxRoll, MaxRoll)] float roll;

    [Header("Limits")]
    [Tooltip("Tighter turn limit for this avatar. Cannot go past what the artwork supports.")]
    [SerializeField, Range(0f, MaxYaw)] float yawLimit = MaxYaw;
    [Tooltip("Seconds to ease towards a new pose. 0 = immediately.")]
    [SerializeField, Min(0f)] float smoothTime = 0.15f;

    [Header("Rig")]
    [SerializeField] Transform head;
    [SerializeField] Transform headTurn;
    [SerializeField] SkinnedMeshRenderer body;
    [SerializeField, HideInInspector] Quaternion headRest = Quaternion.identity;
    [SerializeField, HideInInspector] Quaternion headTurnRest = Quaternion.identity;

    int turnLeft = -1, turnRight = -1;
    Vector3 current, velocity;   // yaw, pitch, roll

    /// <summary>The pose shown right now, after clamping and easing: yaw, pitch, roll in degrees.</summary>
    public Vector3 CurrentPose => current;

    /// <summary>Asks for a pose in degrees. Out-of-range values stop at the limit.</summary>
    public void SetPose(float newYaw, float newPitch, float newRoll = 0f)
    {
        Vector3 pose = Clamp(newYaw, newPitch, newRoll);
        yaw = pose.x;
        pitch = pose.y;
        roll = pose.z;
    }

    /// <summary>Jumps to the requested pose without easing.</summary>
    public void SnapToPose()
    {
        current = Clamp(yaw, pitch, roll);
        velocity = Vector3.zero;
        Apply();
    }

    Vector3 Clamp(float y, float p, float r)
    {
        if (float.IsNaN(y)) y = 0f;
        if (float.IsNaN(p)) p = 0f;
        if (float.IsNaN(r)) r = 0f;
        y = Mathf.Clamp(y, -yawLimit, yawLimit);
        // Full turn and full nod together stretch the face most, so the nod range narrows to half at the widest turn.
        float nod = MaxPitch * (1f - 0.5f * Mathf.Abs(y) / MaxYaw);
        return new Vector3(y, Mathf.Clamp(p, -nod, nod), Mathf.Clamp(r, -MaxRoll, MaxRoll));
    }

    void Awake()
    {
        if (body != null && body.sharedMesh != null)
        {
            turnLeft = body.sharedMesh.GetBlendShapeIndex("TurnLeft");
            turnRight = body.sharedMesh.GetBlendShapeIndex("TurnRight");
        }
        if (head == null || headTurn == null || turnLeft < 0 || turnRight < 0)
        {
            Debug.LogWarning($"{nameof(PseudoAvatarHead)} on '{name}' needs the Head and HeadTurn bones and the TurnLeft/TurnRight blend shapes.", this);
            enabled = false;
        }
    }

    void OnEnable()
    {
        if (turnLeft >= 0 && turnRight >= 0 && head != null && headTurn != null) SnapToPose();
    }

    void LateUpdate()
    {
        Vector3 target = Clamp(yaw, pitch, roll);
        if (smoothTime <= 0f) current = target;
        else if (Time.deltaTime > 0f) current = Vector3.SmoothDamp(current, target, ref velocity, smoothTime);
        Apply();
    }

    void Apply()
    {
        current = Clamp(current.x, current.y, current.z);
        head.localRotation = headRest * Quaternion.Euler(0f, 0f, current.z);
        headTurn.localRotation = headTurnRest * Quaternion.Euler(current.y, current.x, 0f);

        // The bone slides the face by sin(angle), so the correction follows the same curve.
        float weight = 100f * Mathf.Sin(current.x * Mathf.Deg2Rad) / SinMaxYaw;
        body.SetBlendShapeWeight(turnRight, Mathf.Max(0f, weight));
        body.SetBlendShapeWeight(turnLeft, Mathf.Max(0f, -weight));
    }

#if UNITY_EDITOR
    /// <summary>Finds the rig on a freshly imported model. The bones must be in their rest pose.</summary>
    void Reset()
    {
        body = GetComponentInChildren<SkinnedMeshRenderer>(true);
        foreach (Transform bone in GetComponentsInChildren<Transform>(true))
        {
            if (bone.name == "Head") { head = bone; headRest = bone.localRotation; }
            else if (bone.name == "HeadTurn") { headTurn = bone; headTurnRest = bone.localRotation; }
        }
    }
#endif
}
