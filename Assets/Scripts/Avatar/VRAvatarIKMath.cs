using UnityEngine;

/// <summary>
/// Pure math utilities for 3-point VR torso estimation and 2-bone analytical arm IK.
/// Stateless and dependency-free so every calculation is deterministic and unit-testable in EditMode.
/// </summary>
public static class VRAvatarIKMath
{
    public struct TorsoSolution
    {
        public Vector3 RootPosition;
        public float BodyYaw;
        public Quaternion BodyRotation;
        public float EyeHeight;
        public float SpinePitch;
    }

    public static bool IsFinite(Vector3 value)
    {
        return !(float.IsNaN(value.x) || float.IsInfinity(value.x) ||
                 float.IsNaN(value.y) || float.IsInfinity(value.y) ||
                 float.IsNaN(value.z) || float.IsInfinity(value.z));
    }

    public static bool IsFinite(Quaternion q)
    {
        return !(float.IsNaN(q.x) || float.IsInfinity(q.x) ||
                 float.IsNaN(q.y) || float.IsInfinity(q.y) ||
                 float.IsNaN(q.z) || float.IsInfinity(q.z) ||
                 float.IsNaN(q.w) || float.IsInfinity(q.w));
    }

    /// <summary>
    /// Extracts a stable yaw angle (degrees around +Y) from a head rotation, gracefully falling back
    /// when the player looks straight down or straight up.
    /// </summary>
    public static float ExtractHeadYaw(Quaternion headRotation, float fallbackYaw)
    {
        if (!IsFinite(headRotation)) return fallbackYaw;

        Vector3 forward = headRotation * Vector3.forward;
        Vector3 flatForward = new Vector3(forward.x, 0f, forward.z);
        if (flatForward.sqrMagnitude < 0.02f)
        {
            // Head is pitched nearly straight up or down; use head up/down axis projected onto XZ.
            Vector3 up = headRotation * Vector3.up;
            Vector3 flatUp = new Vector3(up.x, 0f, up.z);
            if (flatUp.sqrMagnitude < 0.02f)
            {
                return fallbackYaw;
            }

            flatForward = forward.y > 0f ? -flatUp : flatUp;
        }

        return Mathf.Atan2(flatForward.x, flatForward.z) * Mathf.Rad2Deg;
    }

    /// <summary>
    /// Computes a floor-grounded avatar root position and smoothly following torso yaw from the head pose.
    /// </summary>
    public static TorsoSolution SolveTorsoPose(
        Pose headLocal,
        float previousBodyYaw,
        bool hasPreviousYaw,
        float deltaTime,
        float yawDeadzoneDegrees = 22f,
        float yawFollowSpeed = 8f,
        float headBackOffset = 0.06f,
        float minEyeHeight = 0.75f,
        float maxEyeHeight = 2.2f)
    {
        Vector3 headPos = IsFinite(headLocal.position) ? headLocal.position : new Vector3(0f, 1.6f, 0f);
        Quaternion headRot = IsFinite(headLocal.rotation) ? headLocal.rotation : Quaternion.identity;

        float headYaw = ExtractHeadYaw(headRot, hasPreviousYaw ? previousBodyYaw : 0f);
        float bodyYaw;

        if (!hasPreviousYaw)
        {
            bodyYaw = headYaw;
        }
        else
        {
            float deltaYaw = Mathf.DeltaAngle(previousBodyYaw, headYaw);
            float deadzone = Mathf.Max(0f, yawDeadzoneDegrees);
            if (Mathf.Abs(deltaYaw) > deadzone)
            {
                float targetYaw = headYaw - Mathf.Sign(deltaYaw) * deadzone;
                float t = deltaTime > 0f
                    ? 1f - Mathf.Exp(-Mathf.Max(0.01f, yawFollowSpeed) * deltaTime)
                    : 1f;
                bodyYaw = Mathf.LerpAngle(previousBodyYaw, targetYaw, t);
            }
            else
            {
                bodyYaw = previousBodyYaw;
            }
        }

        Quaternion bodyRot = Quaternion.Euler(0f, bodyYaw, 0f);
        Vector3 bodyForward = bodyRot * Vector3.forward;

        // Place avatar root on the rig floor directly under the neck/pelvis.
        Vector3 rootPos = new Vector3(
            headPos.x - bodyForward.x * headBackOffset,
            0f,
            headPos.z - bodyForward.z * headBackOffset);

        float clampedEyeHeight = Mathf.Clamp(headPos.y, minEyeHeight, maxEyeHeight);

        // Subtle torso forward lean when looking sharply downward.
        Vector3 headForward = headRot * Vector3.forward;
        float pitchDeg = Mathf.Asin(Mathf.Clamp(-headForward.y, -1f, 1f)) * Mathf.Rad2Deg;
        float spinePitch = Mathf.Clamp(pitchDeg * 0.2f, -12f, 18f);

        return new TorsoSolution
        {
            RootPosition = rootPos,
            BodyYaw = bodyYaw,
            BodyRotation = bodyRot,
            EyeHeight = clampedEyeHeight,
            SpinePitch = spinePitch
        };
    }

    /// <summary>
    /// Computes a natural outward-backward-downward elbow pole direction in rig space.
    /// </summary>
    public static Vector3 ComputeNaturalElbowPole(Quaternion bodyRotation, bool isRightArm)
    {
        float side = isRightArm ? 1f : -1f;
        Vector3 localPole = new Vector3(side * 0.55f, -0.50f, -0.65f).normalized;
        return (bodyRotation * localPole).normalized;
    }

    /// <summary>
    /// Exact Law-of-Cosines 2-bone analytical IK solver (UpperArm -&gt; LowerArm -&gt; Hand).
    /// Safely clamps reach to prevent hyperextension snapping or NaNs.
    /// </summary>
    public static bool SolveTwoBoneIK(
        Vector3 rootPos,
        Vector3 targetPos,
        float upperLength,
        float lowerLength,
        Vector3 poleDirection,
        out Vector3 midPos,
        out Vector3 clampedTargetPos)
    {
        if (!IsFinite(rootPos) || !IsFinite(targetPos) || upperLength <= 1e-4f || lowerLength <= 1e-4f)
        {
            midPos = rootPos;
            clampedTargetPos = rootPos;
            return false;
        }

        Vector3 toTarget = targetPos - rootPos;
        float rawDist = toTarget.magnitude;

        float maxReach = (upperLength + lowerLength) * 0.999f;
        float minReach = Mathf.Max(Mathf.Abs(upperLength - lowerLength) + 1e-3f, 1e-3f);
        if (minReach > maxReach)
        {
            minReach = maxReach * 0.5f;
        }

        float clampedDist = Mathf.Clamp(rawDist, minReach, maxReach);
        Vector3 dir = rawDist > 1e-5f ? toTarget / rawDist : Vector3.down;
        clampedTargetPos = rootPos + dir * clampedDist;

        Vector3 pole = IsFinite(poleDirection) && poleDirection.sqrMagnitude > 1e-6f
            ? poleDirection.normalized
            : Vector3.back;

        // Project pole perpendicular to the root->target axis.
        Vector3 bendAxis = pole - Vector3.Dot(pole, dir) * dir;
        if (bendAxis.sqrMagnitude < 1e-6f)
        {
            Vector3 fallback = Mathf.Abs(Vector3.Dot(dir, Vector3.up)) < 0.9f ? Vector3.up : Vector3.right;
            bendAxis = Vector3.Cross(dir, fallback);
        }
        bendAxis.Normalize();

        float cosAngle = (upperLength * upperLength + clampedDist * clampedDist - lowerLength * lowerLength)
                         / (2f * upperLength * clampedDist);
        cosAngle = Mathf.Clamp(cosAngle, -1f, 1f);

        float along = upperLength * cosAngle;
        float outward = upperLength * Mathf.Sqrt(Mathf.Max(0f, 1f - cosAngle * cosAngle));
        midPos = rootPos + dir * along + bendAxis * outward;
        return true;
    }
}
