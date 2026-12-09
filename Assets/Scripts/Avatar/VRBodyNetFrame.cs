using System;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Compact networked payload carrying tracked upper-body and optional Generative Legs joints
/// from the VR Client (Owner) to remote observers (PC Architect Host) via NGO.
/// Head and hand poses continue to reuse the rig's existing interpolated NetworkTransforms.
/// </summary>
public struct VRBodyNetFrame : INetworkSerializable, IEquatable<VRBodyNetFrame>
{
    public const ushort MaskHips = 1 << 0;
    public const ushort MaskChest = 1 << 1;
    public const ushort MaskLeftElbow = 1 << 2;
    public const ushort MaskRightElbow = 1 << 3;
    public const ushort MaskLeftKnee = 1 << 4;
    public const ushort MaskRightKnee = 1 << 5;
    public const ushort MaskLeftFoot = 1 << 6;
    public const ushort MaskRightFoot = 1 << 7;

    public byte Fidelity;
    public ushort JointMask;

    public Vector3 HipsPosition;
    public Quaternion HipsRotation;
    public Quaternion ChestRotation;
    public Vector3 LeftElbowPosition;
    public Vector3 RightElbowPosition;

    public Vector3 LeftKneePosition;
    public Vector3 RightKneePosition;
    public Vector3 LeftFootPosition;
    public Vector3 RightFootPosition;

    public bool IsTracked => Fidelity != (byte)VRBodyPoseFidelity.ThreePoint && JointMask != 0;

    public static VRBodyNetFrame FromSnapshot(in VRBodyPoseSnapshot snapshot)
    {
        var frame = new VRBodyNetFrame
        {
            Fidelity = (byte)snapshot.Fidelity,
            JointMask = 0,
            HipsRotation = Quaternion.identity,
            ChestRotation = Quaternion.identity
        };

        if (snapshot.Fidelity == VRBodyPoseFidelity.ThreePoint)
        {
            return frame;
        }

        if (snapshot.HasHips && VRAvatarIKMath.IsFinite(snapshot.Hips.position) && VRAvatarIKMath.IsFinite(snapshot.Hips.rotation))
        {
            frame.JointMask |= MaskHips;
            frame.HipsPosition = snapshot.Hips.position;
            frame.HipsRotation = snapshot.Hips.rotation;
        }

        if (snapshot.HasChest && VRAvatarIKMath.IsFinite(snapshot.Chest.rotation))
        {
            frame.JointMask |= MaskChest;
            frame.ChestRotation = snapshot.Chest.rotation;
        }

        if (snapshot.HasLeftElbow && VRAvatarIKMath.IsFinite(snapshot.LeftElbow.position))
        {
            frame.JointMask |= MaskLeftElbow;
            frame.LeftElbowPosition = snapshot.LeftElbow.position;
        }

        if (snapshot.HasRightElbow && VRAvatarIKMath.IsFinite(snapshot.RightElbow.position))
        {
            frame.JointMask |= MaskRightElbow;
            frame.RightElbowPosition = snapshot.RightElbow.position;
        }

        if (snapshot.Fidelity == VRBodyPoseFidelity.FullBodyTracked)
        {
            if (snapshot.HasLeftKnee && VRAvatarIKMath.IsFinite(snapshot.LeftKnee.position))
            {
                frame.JointMask |= MaskLeftKnee;
                frame.LeftKneePosition = snapshot.LeftKnee.position;
            }
            if (snapshot.HasRightKnee && VRAvatarIKMath.IsFinite(snapshot.RightKnee.position))
            {
                frame.JointMask |= MaskRightKnee;
                frame.RightKneePosition = snapshot.RightKnee.position;
            }
            if (snapshot.HasLeftFoot && VRAvatarIKMath.IsFinite(snapshot.LeftFoot.position))
            {
                frame.JointMask |= MaskLeftFoot;
                frame.LeftFootPosition = snapshot.LeftFoot.position;
            }
            if (snapshot.HasRightFoot && VRAvatarIKMath.IsFinite(snapshot.RightFoot.position))
            {
                frame.JointMask |= MaskRightFoot;
                frame.RightFootPosition = snapshot.RightFoot.position;
            }
        }

        return frame;
    }

    public void MergeIntoSnapshot(ref VRBodyPoseSnapshot snapshot)
    {
        if (!IsTracked) return;

        snapshot.Fidelity = (VRBodyPoseFidelity)Fidelity;

        if ((JointMask & MaskHips) != 0)
        {
            snapshot.HasHips = true;
            snapshot.Hips = new Pose(HipsPosition, SanitizeQuaternion(HipsRotation));
        }

        if ((JointMask & MaskChest) != 0)
        {
            snapshot.HasChest = true;
            snapshot.Chest = new Pose(Vector3.zero, SanitizeQuaternion(ChestRotation));
        }

        if ((JointMask & MaskLeftElbow) != 0)
        {
            snapshot.HasLeftElbow = true;
            snapshot.LeftElbow = new Pose(LeftElbowPosition, Quaternion.identity);
        }

        if ((JointMask & MaskRightElbow) != 0)
        {
            snapshot.HasRightElbow = true;
            snapshot.RightElbow = new Pose(RightElbowPosition, Quaternion.identity);
        }

        if ((JointMask & MaskLeftKnee) != 0)
        {
            snapshot.HasLeftKnee = true;
            snapshot.LeftKnee = new Pose(LeftKneePosition, Quaternion.identity);
        }

        if ((JointMask & MaskRightKnee) != 0)
        {
            snapshot.HasRightKnee = true;
            snapshot.RightKnee = new Pose(RightKneePosition, Quaternion.identity);
        }

        if ((JointMask & MaskLeftFoot) != 0)
        {
            snapshot.HasLeftFoot = true;
            snapshot.LeftFoot = new Pose(LeftFootPosition, Quaternion.identity);
        }

        if ((JointMask & MaskRightFoot) != 0)
        {
            snapshot.HasRightFoot = true;
            snapshot.RightFoot = new Pose(RightFootPosition, Quaternion.identity);
        }
    }

    public static VRBodyNetFrame Lerp(in VRBodyNetFrame from, in VRBodyNetFrame to, float t)
    {
        t = Mathf.Clamp01(t);
        if (!from.IsTracked || from.Fidelity != to.Fidelity)
        {
            return to;
        }

        var result = to;
        if ((from.JointMask & MaskHips) != 0 && (to.JointMask & MaskHips) != 0)
        {
            result.HipsPosition = Vector3.Lerp(from.HipsPosition, to.HipsPosition, t);
            result.HipsRotation = Quaternion.Slerp(SanitizeQuaternion(from.HipsRotation), SanitizeQuaternion(to.HipsRotation), t);
        }
        if ((from.JointMask & MaskChest) != 0 && (to.JointMask & MaskChest) != 0)
        {
            result.ChestRotation = Quaternion.Slerp(SanitizeQuaternion(from.ChestRotation), SanitizeQuaternion(to.ChestRotation), t);
        }
        if ((from.JointMask & MaskLeftElbow) != 0 && (to.JointMask & MaskLeftElbow) != 0)
        {
            result.LeftElbowPosition = Vector3.Lerp(from.LeftElbowPosition, to.LeftElbowPosition, t);
        }
        if ((from.JointMask & MaskRightElbow) != 0 && (to.JointMask & MaskRightElbow) != 0)
        {
            result.RightElbowPosition = Vector3.Lerp(from.RightElbowPosition, to.RightElbowPosition, t);
        }
        if ((from.JointMask & MaskLeftKnee) != 0 && (to.JointMask & MaskLeftKnee) != 0)
        {
            result.LeftKneePosition = Vector3.Lerp(from.LeftKneePosition, to.LeftKneePosition, t);
        }
        if ((from.JointMask & MaskRightKnee) != 0 && (to.JointMask & MaskRightKnee) != 0)
        {
            result.RightKneePosition = Vector3.Lerp(from.RightKneePosition, to.RightKneePosition, t);
        }
        if ((from.JointMask & MaskLeftFoot) != 0 && (to.JointMask & MaskLeftFoot) != 0)
        {
            result.LeftFootPosition = Vector3.Lerp(from.LeftFootPosition, to.LeftFootPosition, t);
        }
        if ((from.JointMask & MaskRightFoot) != 0 && (to.JointMask & MaskRightFoot) != 0)
        {
            result.RightFootPosition = Vector3.Lerp(from.RightFootPosition, to.RightFootPosition, t);
        }

        return result;
    }

    public bool IsSignificantlyDifferentFrom(in VRBodyNetFrame other, float posThreshold = 0.005f, float rotThresholdDeg = 1.0f)
    {
        if (Fidelity != other.Fidelity || JointMask != other.JointMask) return true;
        if (!IsTracked) return false;

        float posSqr = posThreshold * posThreshold;
        if ((JointMask & MaskHips) != 0)
        {
            if ((HipsPosition - other.HipsPosition).sqrMagnitude > posSqr) return true;
            if (Quaternion.Angle(SanitizeQuaternion(HipsRotation), SanitizeQuaternion(other.HipsRotation)) > rotThresholdDeg) return true;
        }
        if ((JointMask & MaskChest) != 0 &&
            Quaternion.Angle(SanitizeQuaternion(ChestRotation), SanitizeQuaternion(other.ChestRotation)) > rotThresholdDeg) return true;
        if ((JointMask & MaskLeftElbow) != 0 && (LeftElbowPosition - other.LeftElbowPosition).sqrMagnitude > posSqr) return true;
        if ((JointMask & MaskRightElbow) != 0 && (RightElbowPosition - other.RightElbowPosition).sqrMagnitude > posSqr) return true;
        if ((JointMask & MaskLeftKnee) != 0 && (LeftKneePosition - other.LeftKneePosition).sqrMagnitude > posSqr) return true;
        if ((JointMask & MaskRightKnee) != 0 && (RightKneePosition - other.RightKneePosition).sqrMagnitude > posSqr) return true;
        if ((JointMask & MaskLeftFoot) != 0 && (LeftFootPosition - other.LeftFootPosition).sqrMagnitude > posSqr) return true;
        if ((JointMask & MaskRightFoot) != 0 && (RightFootPosition - other.RightFootPosition).sqrMagnitude > posSqr) return true;

        return false;
    }

    public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
    {
        serializer.SerializeValue(ref Fidelity);
        serializer.SerializeValue(ref JointMask);

        if ((JointMask & MaskHips) != 0)
        {
            serializer.SerializeValue(ref HipsPosition);
            serializer.SerializeValue(ref HipsRotation);
        }
        if ((JointMask & MaskChest) != 0)
        {
            serializer.SerializeValue(ref ChestRotation);
        }
        if ((JointMask & MaskLeftElbow) != 0)
        {
            serializer.SerializeValue(ref LeftElbowPosition);
        }
        if ((JointMask & MaskRightElbow) != 0)
        {
            serializer.SerializeValue(ref RightElbowPosition);
        }
        if ((JointMask & MaskLeftKnee) != 0)
        {
            serializer.SerializeValue(ref LeftKneePosition);
        }
        if ((JointMask & MaskRightKnee) != 0)
        {
            serializer.SerializeValue(ref RightKneePosition);
        }
        if ((JointMask & MaskLeftFoot) != 0)
        {
            serializer.SerializeValue(ref LeftFootPosition);
        }
        if ((JointMask & MaskRightFoot) != 0)
        {
            serializer.SerializeValue(ref RightFootPosition);
        }
    }

    public bool Equals(VRBodyNetFrame other)
    {
        return Fidelity == other.Fidelity &&
               JointMask == other.JointMask &&
               HipsPosition == other.HipsPosition &&
               HipsRotation == other.HipsRotation &&
               ChestRotation == other.ChestRotation &&
               LeftElbowPosition == other.LeftElbowPosition &&
               RightElbowPosition == other.RightElbowPosition &&
               LeftKneePosition == other.LeftKneePosition &&
               RightKneePosition == other.RightKneePosition &&
               LeftFootPosition == other.LeftFootPosition &&
               RightFootPosition == other.RightFootPosition;
    }

    public override bool Equals(object obj) => obj is VRBodyNetFrame other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Fidelity, JointMask, HipsPosition, LeftElbowPosition, RightElbowPosition);

    private static Quaternion SanitizeQuaternion(Quaternion q)
    {
        float sqr = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
        if (sqr < 1e-6f || float.IsNaN(sqr) || float.IsInfinity(sqr)) return Quaternion.identity;
        return Quaternion.Normalize(q);
    }
}
