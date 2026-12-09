using UnityEngine;

/// <summary>
/// Pure math and OpenXR joint index constants for Meta Quest 3 Inside-Out Body Tracking
/// (<c>XR_FB_body_tracking</c> and <c>XR_META_body_tracking_full_body</c>).
/// </summary>
public static class OpenXRBodyMath
{
    public const int UpperBodyJointCount = 70; // XR_BODY_JOINT_COUNT_FB
    public const int FullBodyJointCount = 84;  // XR_FULL_BODY_JOINT_COUNT_META

    // Core upper-body joint indices (XrBodyJointFB / XrFullBodyJointMETA 0..69)
    public const int JointRoot = 0;
    public const int JointHips = 1;
    public const int JointSpineLower = 2;
    public const int JointSpineMiddle = 3;
    public const int JointSpineUpper = 4;
    public const int JointChest = 5;
    public const int JointNeck = 6;
    public const int JointHead = 7;
    public const int JointLeftShoulder = 8;
    public const int JointLeftUpperArm = 10;
    public const int JointLeftLowerArm = 11; // Elbow
    public const int JointRightShoulder = 13;
    public const int JointRightUpperArm = 15;
    public const int JointRightLowerArm = 16; // Elbow
    public const int JointLeftHandWrist = 19;
    public const int JointRightHandWrist = 45;

    // Generative Legs joint indices (XR_META_body_tracking_full_body 70..83)
    public const int JointLeftUpperLeg = 70;
    public const int JointLeftLowerLeg = 71;  // Knee
    public const int JointLeftFootAnkle = 73;
    public const int JointRightUpperLeg = 77;
    public const int JointRightLowerLeg = 78; // Knee
    public const int JointRightFootAnkle = 80;

    /// <summary>
    /// Converts a right-handed OpenXR position (+X right, +Y up, -Z forward) into
    /// Unity's left-handed coordinate system (+X right, +Y up, +Z forward).
    /// </summary>
    public static Vector3 ToUnityPosition(float x, float y, float z)
    {
        return new Vector3(x, y, -z);
    }

    /// <summary>
    /// Converts a right-handed OpenXR quaternion into Unity's left-handed coordinate system.
    /// </summary>
    public static Quaternion ToUnityRotation(float x, float y, float z, float w)
    {
        var q = new Quaternion(-x, -y, z, w);
        float sqrMag = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
        if (sqrMag < 1e-8f || float.IsNaN(sqrMag) || float.IsInfinity(sqrMag))
        {
            return Quaternion.identity;
        }
        return Quaternion.Normalize(q);
    }

    /// <summary>
    /// Converts an OpenXR pose into a Unity <see cref="Pose"/>.
    /// </summary>
    public static Pose ToUnityPose(float px, float py, float pz, float qx, float qy, float qz, float qw)
    {
        return new Pose(ToUnityPosition(px, py, pz), ToUnityRotation(qx, qy, qz, qw));
    }
}
