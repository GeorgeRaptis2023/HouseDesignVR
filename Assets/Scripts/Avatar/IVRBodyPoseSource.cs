using UnityEngine;

/// <summary>
/// Abstraction for anything that supplies a VR player's body pose in rig-root-local space.
/// Phase 1 uses <see cref="ThreePointXRBodyPoseSource"/> (headset + L/R controllers).
/// Phase 2 can add a higher-priority MetaMovementBodyPoseSource backed by Quest 3 OVRBody / IOBT
/// without changing the avatar controller or Humanoid rig.
/// </summary>
public interface IVRBodyPoseSource
{
    /// <summary>Higher priority sources take precedence when multiple sources are active (e.g., IOBT &gt; 3-point).</summary>
    int Priority { get; }

    /// <summary>True when this source currently has valid tracking data to report.</summary>
    bool IsAvailable { get; }

    /// <summary>Tracking fidelity supplied by this source.</summary>
    VRBodyPoseFidelity Fidelity { get; }

    /// <summary>
    /// Samples the current pose expressed in <paramref name="rigRoot"/> local space.
    /// </summary>
    bool TrySamplePose(Transform rigRoot, out VRBodyPoseSnapshot snapshot);
}
