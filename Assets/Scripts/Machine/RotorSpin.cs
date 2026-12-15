using UnityEngine;

/// <summary>
/// Turns parts around a common shaft axis, speeding up and coasting down. The parts may have any pivots and stay where
/// they are in the hierarchy. Their current pose is angle 0 when the rotor starts from standstill; it writes their
/// transforms only while turning, so something else (<see cref="DisassemblySequence"/>) may move them at rest.
/// </summary>
[AddComponentMenu("Showcase/Machine/Rotor Spin")]
public class RotorSpin : MonoBehaviour
{
    [Tooltip("On the shaft, pointing along it (blue axis).")]
    [SerializeField] Transform axis;
    [SerializeField] Transform[] parts;
    [Tooltip("Degrees per second at full speed. Much slower than a real turbine: near the frame rate, blades seem to stand still or turn backwards.")]
    [SerializeField] float fullSpeed = 300f;
    [SerializeField, Min(0.1f)] float spinUpSeconds = 5f;
    [SerializeField, Min(0.1f)] float spinDownSeconds = 4f;

    Vector3[] startPositions;
    Quaternion[] startRotations;
    Vector3 axisPoint, axisDirection;
    float speed, angle;   // speed as a fraction of fullSpeed
    bool wanted, turning;

    public bool IsStopped => !turning;
    public bool IsAtFullSpeed => turning && speed >= 1f;

    public void Spin(bool on)
    {
        wanted = on;
        if (on && !turning) Begin();
    }

    /// <summary>Stops dead and puts the parts back where they were when the rotor started.</summary>
    public void ResetInstant()
    {
        wanted = false;
        if (!turning) return;
        turning = false;
        speed = 0f;
        angle = 0f;
        Apply();
    }

    void Begin()
    {
        if (axis == null || parts == null) return;
        if (startPositions == null || startPositions.Length != parts.Length)
        {
            startPositions = new Vector3[parts.Length];
            startRotations = new Quaternion[parts.Length];
        }
        for (int i = 0; i < parts.Length; i++)
        {
            if (parts[i] != null) parts[i].GetPositionAndRotation(out startPositions[i], out startRotations[i]);
        }
        axisPoint = axis.position;
        axisDirection = axis.forward;
        angle = 0f;
        turning = true;
    }

    void Apply()
    {
        Quaternion turn = Quaternion.AngleAxis(angle, axisDirection);
        for (int i = 0; i < parts.Length; i++)
        {
            if (parts[i] == null) continue;
            parts[i].SetPositionAndRotation(axisPoint + turn * (startPositions[i] - axisPoint), turn * startRotations[i]);
        }
    }

    void Update()
    {
        if (!turning) return;

        speed = Mathf.MoveTowards(speed, wanted ? 1f : 0f, Time.deltaTime / (wanted ? spinUpSeconds : spinDownSeconds));
        angle = Mathf.Repeat(angle + Mathf.SmoothStep(0f, 1f, speed) * fullSpeed * Time.deltaTime, 360f);
        Apply();
        if (!wanted && speed <= 0f) turning = false;
    }
}
