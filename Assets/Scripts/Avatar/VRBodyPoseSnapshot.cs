using UnityEngine;

/// <summary>
/// Describes how much body tracking data is contained in a <see cref="VRBodyPoseSnapshot"/>.
/// Phase 1 uses <see cref="ThreePoint"/> (HMD + controllers).
/// Phase 2 (Meta Quest 3 Inside-Out Body Tracking) uses <see cref="UpperBodyTracked"/> or
/// <see cref="FullBodyTracked"/> (with Meta Generative Legs).
/// </summary>
public enum VRBodyPoseFidelity : byte
{
    ThreePoint = 0,
    UpperBodyTracked = 1,
    FullBodyTracked = 2
}

/// <summary>
/// Controls how the VR avatar mesh is rendered for the local VR owner versus remote observers (PC Host).
/// </summary>
public enum VRAvatarVisibilityMode : byte
{
    /// <summary>Hidden for the local VR owner; visible for remote peers such as the PC Host.</summary>
    RemoteOnly = 0,
    /// <summary>Visible on remote peers; locally hides only head/neck renderers if configured.</summary>
    HideHeadOnOwner = 1,
    /// <summary>Always rendered on both owner and remote peers.</summary>
    AlwaysVisible = 2
}

/// <summary>
/// Rig-root-relative body pose contract shared between pose sources (3-point XR or Quest 3 OpenXR IOBT),
/// network sync, and avatar pose appliers (Humanoid FBX or procedural fallback).
/// All positions and rotations are expressed in the VR rig root's local space (floor at y = 0).
/// </summary>
public struct VRBodyPoseSnapshot
{
    public VRBodyPoseFidelity Fidelity;

    public bool HasHead;
    public Pose Head;

    public bool HasLeftHand;
    public Pose LeftHand;

    public bool HasRightHand;
    public Pose RightHand;

    // Upper-body joints (Quest 3 Inside-Out Body Tracking)
    public bool HasHips;
    public Pose Hips;

    public bool HasChest;
    public Pose Chest;

    public bool HasLeftElbow;
    public Pose LeftElbow;

    public bool HasRightElbow;
    public Pose RightElbow;

    // Lower-body joints (Quest 3 Meta Generative Legs)
    public bool HasLeftKnee;
    public Pose LeftKnee;

    public bool HasRightKnee;
    public Pose RightKnee;

    public bool HasLeftFoot;
    public Pose LeftFoot;

    public bool HasRightFoot;
    public Pose RightFoot;

    public bool IsValid => HasHead;
}
