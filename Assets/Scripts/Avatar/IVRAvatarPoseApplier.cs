/// <summary>
/// Abstraction for rendering/posing a VR player's body from a <see cref="VRBodyPoseSnapshot"/>.
/// Implemented by <see cref="HumanoidVRAvatarApplier"/> (any Unity Humanoid FBX) and
/// <see cref="ProceduralVRAvatarApplier"/> (built-in zero-asset fallback).
/// A future Meta Movement SDK retargeter can also implement this interface directly.
/// </summary>
public interface IVRAvatarPoseApplier
{
    /// <summary>Applies the latest rig-root-local body snapshot to the visual avatar.</summary>
    void ApplyPose(in VRBodyPoseSnapshot snapshot, float deltaTime);

    /// <summary>Updates renderer visibility according to ownership and visibility policy.</summary>
    void SetVisibility(VRAvatarVisibilityMode mode, bool isOwner);

    /// <summary>Cleans up any procedurally created objects or materials.</summary>
    void Cleanup();
}
