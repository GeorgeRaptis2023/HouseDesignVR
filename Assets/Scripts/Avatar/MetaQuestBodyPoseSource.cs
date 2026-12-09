using UnityEngine;

/// <summary>
/// Built-in animation presets used when testing Phase 2 Full-Body tracking on a desktop without a VR headset.
/// </summary>
public enum VRBodySimulationPreset
{
    StandingElbowFlare = 0,
    CrouchInspect = 1,
    WalkingStepCycle = 2
}

/// <summary>
/// Phase 2 high-priority pose source reading Meta Quest 3 camera-based Inside-Out Body Tracking
/// (and optional Meta Generative Legs) from <see cref="MetaQuestBodyTrackingFeature"/>.
/// <para>
/// Uncheck <see cref="_enableQuestBodyTracking"/> at any time (even live in Play Mode) to instantly
/// revert to Phase 1 3-point IK. Enable <see cref="_simulateWithoutHeadset"/> to test the full
/// networked upper/full-body pipeline in Multiplayer Play Mode without a headset attached.
/// </para>
/// </summary>
public class MetaQuestBodyPoseSource : MonoBehaviour, IVRBodyPoseSource
{
    [Header("Master Controls (Safe Live Toggles)")]
    [SerializeField, Tooltip("Uncheck at any time to immediately turn off Quest 3 body tracking and fall back to Phase 1 3-point IK.")]
    private bool _enableQuestBodyTracking = true;

    [SerializeField, Tooltip("Use Meta Generative Legs (knees & feet) when Full Body tracking is available.")]
    private bool _useGenerativeLegs = true;

    [SerializeField, Tooltip("Keep XRI Main Camera and Controller transforms authoritative for head/hands so grabbing and painting stay 100% aligned while torso, elbows, and legs come from Quest 3 IOBT.")]
    private bool _keepXRIHeadAndHandsAuthoritative = true;

    [Header("Rig References")]
    [SerializeField] private Transform _cameraOffset;
    [SerializeField] private ThreePointXRBodyPoseSource _threePointSource;

    [Header("Priority")]
    [SerializeField] private int _priority = 100;

    [Header("No-Headset Desktop Test Simulator")]
    [SerializeField, Tooltip("Enable ONLY while testing without a Quest 3. Generates live animated Full-Body joint poses and sends them over the network to the PC Host.")]
    private bool _simulateWithoutHeadset = false;

    [SerializeField] private VRBodySimulationPreset _simulationPreset = VRBodySimulationPreset.CrouchInspect;

    [Header("Runtime Diagnostics (Read-Only)")]
    [SerializeField] private string _runtimeStatus = "Idle";

    public int Priority => _priority;
    public bool EnableQuestBodyTracking
    {
        get => _enableQuestBodyTracking;
        set => _enableQuestBodyTracking = value;
    }
    public bool UseGenerativeLegs
    {
        get => _useGenerativeLegs;
        set => _useGenerativeLegs = value;
    }
    public bool SimulateWithoutHeadset
    {
        get => _simulateWithoutHeadset;
        set => _simulateWithoutHeadset = value;
    }
    public VRBodySimulationPreset SimulationPreset
    {
        get => _simulationPreset;
        set => _simulationPreset = value;
    }
    public string RuntimeStatus => _runtimeStatus;

    public bool IsAvailable
    {
        get
        {
            if (!isActiveAndEnabled || !_enableQuestBodyTracking)
            {
                _runtimeStatus = "Disabled (using Phase 1 3-point IK)";
                return false;
            }

            if (_simulateWithoutHeadset)
            {
                _runtimeStatus = $"Simulating Quest 3 Full Body ({_simulationPreset})";
                return true;
            }

            var feature = MetaQuestBodyTrackingFeature.Instance;
            if (feature == null || !feature.enabled || !feature.IsTrackerReady)
            {
                _runtimeStatus = feature != null
                    ? $"Fallback to 3-point IK ({feature.StatusMessage})"
                    : "Fallback to 3-point IK (OpenXR body tracking feature inactive)";
                return false;
            }

            return true;
        }
    }

    public VRBodyPoseFidelity Fidelity
    {
        get
        {
            if (_simulateWithoutHeadset)
            {
                return _useGenerativeLegs ? VRBodyPoseFidelity.FullBodyTracked : VRBodyPoseFidelity.UpperBodyTracked;
            }

            var feature = MetaQuestBodyTrackingFeature.Instance;
            if (feature != null && feature.IsFullBodyActive && _useGenerativeLegs)
            {
                return VRBodyPoseFidelity.FullBodyTracked;
            }
            return VRBodyPoseFidelity.UpperBodyTracked;
        }
    }

    public void ConfigureReferences(Transform cameraOffset, ThreePointXRBodyPoseSource threePointSource)
    {
        _cameraOffset = cameraOffset;
        _threePointSource = threePointSource;
    }

    private void Awake()
    {
        ResolveReferences();
    }

    public bool TrySamplePose(Transform rigRoot, out VRBodyPoseSnapshot snapshot)
    {
        snapshot = default;
        if (rigRoot == null || !isActiveAndEnabled || !_enableQuestBodyTracking)
        {
            return false;
        }

        ResolveReferences();

        if (_simulateWithoutHeadset)
        {
            return SampleSimulatedFullBody(rigRoot, out snapshot);
        }

        var feature = MetaQuestBodyTrackingFeature.Instance;
        if (feature == null || !feature.TryGetLatestJoints(out Pose[] joints, out bool[] valid, out bool isFullBody))
        {
            _runtimeStatus = feature != null
                ? $"Fallback to 3-point IK ({feature.StatusMessage})"
                : "Fallback to 3-point IK";
            return false;
        }

        // Start from XRI 3-point snapshot if available so Head/Hands stay aligned with XRI interactors.
        bool hasThreePoint = _threePointSource != null && _threePointSource.TrySamplePose(rigRoot, out snapshot);

        if ((!_keepXRIHeadAndHandsAuthoritative || !hasThreePoint) && TryGetRigPose(rigRoot, joints, valid, OpenXRBodyMath.JointHead, out Pose headPose))
        {
            snapshot.HasHead = true;
            snapshot.Head = headPose;
        }

        if (!snapshot.HasHead)
        {
            return false;
        }

        if ((!_keepXRIHeadAndHandsAuthoritative || !snapshot.HasLeftHand) && TryGetRigPose(rigRoot, joints, valid, OpenXRBodyMath.JointLeftHandWrist, out Pose lHand))
        {
            snapshot.HasLeftHand = true;
            snapshot.LeftHand = lHand;
        }

        if ((!_keepXRIHeadAndHandsAuthoritative || !snapshot.HasRightHand) && TryGetRigPose(rigRoot, joints, valid, OpenXRBodyMath.JointRightHandWrist, out Pose rHand))
        {
            snapshot.HasRightHand = true;
            snapshot.RightHand = rHand;
        }

        if (TryGetRigPose(rigRoot, joints, valid, OpenXRBodyMath.JointHips, out Pose hipsPose))
        {
            snapshot.HasHips = true;
            snapshot.Hips = hipsPose;
        }

        if (TryGetRigPose(rigRoot, joints, valid, OpenXRBodyMath.JointChest, out Pose chestPose) ||
            TryGetRigPose(rigRoot, joints, valid, OpenXRBodyMath.JointSpineUpper, out chestPose))
        {
            snapshot.HasChest = true;
            snapshot.Chest = chestPose;
        }

        if (TryGetRigPose(rigRoot, joints, valid, OpenXRBodyMath.JointLeftLowerArm, out Pose leftElbow))
        {
            snapshot.HasLeftElbow = true;
            snapshot.LeftElbow = leftElbow;
        }

        if (TryGetRigPose(rigRoot, joints, valid, OpenXRBodyMath.JointRightLowerArm, out Pose rightElbow))
        {
            snapshot.HasRightElbow = true;
            snapshot.RightElbow = rightElbow;
        }

        bool fullBodyPopulated = false;
        if (isFullBody && _useGenerativeLegs && joints.Length >= OpenXRBodyMath.FullBodyJointCount)
        {
            if (TryGetRigPose(rigRoot, joints, valid, OpenXRBodyMath.JointLeftLowerLeg, out Pose lKnee))
            {
                snapshot.HasLeftKnee = true;
                snapshot.LeftKnee = lKnee;
                fullBodyPopulated = true;
            }
            if (TryGetRigPose(rigRoot, joints, valid, OpenXRBodyMath.JointRightLowerLeg, out Pose rKnee))
            {
                snapshot.HasRightKnee = true;
                snapshot.RightKnee = rKnee;
                fullBodyPopulated = true;
            }
            if (TryGetRigPose(rigRoot, joints, valid, OpenXRBodyMath.JointLeftFootAnkle, out Pose lFoot))
            {
                snapshot.HasLeftFoot = true;
                snapshot.LeftFoot = lFoot;
                fullBodyPopulated = true;
            }
            if (TryGetRigPose(rigRoot, joints, valid, OpenXRBodyMath.JointRightFootAnkle, out Pose rFoot))
            {
                snapshot.HasRightFoot = true;
                snapshot.RightFoot = rFoot;
                fullBodyPopulated = true;
            }
        }

        snapshot.Fidelity = fullBodyPopulated ? VRBodyPoseFidelity.FullBodyTracked : VRBodyPoseFidelity.UpperBodyTracked;
        _runtimeStatus = feature.StatusMessage;
        return true;
    }

    private bool SampleSimulatedFullBody(Transform rigRoot, out VRBodyPoseSnapshot snapshot)
    {
        snapshot = default;
        if (_threePointSource != null)
        {
            _threePointSource.TrySamplePose(rigRoot, out snapshot);
        }

        float t = Time.unscaledTime;
        float crouch = 0f;
        float torsoLeanDeg = 0f;
        float torsoTwistDeg = 0f;
        float elbowFlare = 0f;
        float leftStepZ = 0f;
        float rightStepZ = 0f;
        float leftFootLift = 0f;
        float rightFootLift = 0f;

        switch (_simulationPreset)
        {
            case VRBodySimulationPreset.StandingElbowFlare:
                elbowFlare = 0.25f * Mathf.Sin(t * 2.2f);
                torsoTwistDeg = 16f * Mathf.Sin(t * 1.1f);
                break;

            case VRBodySimulationPreset.CrouchInspect:
                float cPhase = 0.5f - 0.5f * Mathf.Cos(t * 1.6f);
                crouch = 0.34f * cPhase;
                torsoLeanDeg = 22f * cPhase;
                elbowFlare = 0.14f;
                break;

            case VRBodySimulationPreset.WalkingStepCycle:
                float w = t * 3.0f;
                leftStepZ = 0.22f * Mathf.Sin(w);
                rightStepZ = -leftStepZ;
                leftFootLift = Mathf.Max(0f, Mathf.Cos(w)) * 0.10f;
                rightFootLift = Mathf.Max(0f, -Mathf.Cos(w)) * 0.10f;
                crouch = 0.04f * Mathf.Abs(Mathf.Sin(w));
                torsoTwistDeg = 10f * Mathf.Sin(w);
                break;
        }

        Vector3 baseHeadPos = snapshot.HasHead ? snapshot.Head.position : new Vector3(0f, 1.65f, 0f);
        Quaternion baseHeadRot = snapshot.HasHead ? snapshot.Head.rotation : Quaternion.identity;
        float yaw = VRAvatarIKMath.ExtractHeadYaw(baseHeadRot, 0f);
        Quaternion yawRot = Quaternion.Euler(0f, yaw, 0f);
        Vector3 rootXZ = new Vector3(baseHeadPos.x, 0f, baseHeadPos.z);

        float eyeY = Mathf.Clamp(baseHeadPos.y - crouch, 0.95f, 2.0f);
        snapshot.HasHead = true;
        snapshot.Head = new Pose(new Vector3(baseHeadPos.x, eyeY, baseHeadPos.z), baseHeadRot);

        if (!snapshot.HasLeftHand || _simulationPreset == VRBodySimulationPreset.StandingElbowFlare)
        {
            snapshot.HasLeftHand = true;
            snapshot.LeftHand = new Pose(
                rootXZ + yawRot * new Vector3(-0.28f, eyeY - 0.36f + 0.08f * Mathf.Sin(t * 2.2f), 0.36f),
                yawRot);
        }

        if (!snapshot.HasRightHand || _simulationPreset == VRBodySimulationPreset.StandingElbowFlare)
        {
            snapshot.HasRightHand = true;
            snapshot.RightHand = new Pose(
                rootXZ + yawRot * new Vector3(0.28f, eyeY - 0.36f + 0.08f * Mathf.Cos(t * 2.2f), 0.36f),
                yawRot);
        }

        float hipY = Mathf.Max(0.45f, eyeY - 0.78f);
        Quaternion hipsRot = yawRot * Quaternion.Euler(torsoLeanDeg * 0.35f, torsoTwistDeg * 0.5f, 0f);
        Quaternion chestRot = yawRot * Quaternion.Euler(torsoLeanDeg, torsoTwistDeg, 0f);

        snapshot.HasHips = true;
        snapshot.Hips = new Pose(rootXZ + new Vector3(0f, hipY, 0f) + yawRot * new Vector3(0f, 0f, -0.05f), hipsRot);

        snapshot.HasChest = true;
        snapshot.Chest = new Pose(rootXZ + new Vector3(0f, hipY + 0.35f, 0f), chestRot);

        // Elbows flare outward/upward visibly so PC clearly shows tracked elbow posture
        snapshot.HasLeftElbow = true;
        snapshot.LeftElbow = new Pose(
            rootXZ + yawRot * new Vector3(-0.36f - Mathf.Abs(elbowFlare), eyeY - 0.42f + elbowFlare * 0.6f, 0.02f),
            Quaternion.identity);

        snapshot.HasRightElbow = true;
        snapshot.RightElbow = new Pose(
            rootXZ + yawRot * new Vector3(0.36f + Mathf.Abs(elbowFlare), eyeY - 0.42f + elbowFlare * 0.6f, 0.02f),
            Quaternion.identity);

        if (_useGenerativeLegs)
        {
            float kneeY = Mathf.Max(0.22f, hipY * 0.52f);
            float kneeForward = 0.08f + crouch * 0.55f;

            snapshot.HasLeftKnee = true;
            snapshot.LeftKnee = new Pose(rootXZ + yawRot * new Vector3(-0.12f, kneeY, kneeForward + leftStepZ * 0.5f), Quaternion.identity);

            snapshot.HasRightKnee = true;
            snapshot.RightKnee = new Pose(rootXZ + yawRot * new Vector3(0.12f, kneeY, kneeForward + rightStepZ * 0.5f), Quaternion.identity);

            snapshot.HasLeftFoot = true;
            snapshot.LeftFoot = new Pose(rootXZ + yawRot * new Vector3(-0.12f, 0.04f + leftFootLift, leftStepZ), yawRot);

            snapshot.HasRightFoot = true;
            snapshot.RightFoot = new Pose(rootXZ + yawRot * new Vector3(0.12f, 0.04f + rightFootLift, rightStepZ), yawRot);

            snapshot.Fidelity = VRBodyPoseFidelity.FullBodyTracked;
        }
        else
        {
            snapshot.Fidelity = VRBodyPoseFidelity.UpperBodyTracked;
        }

        _runtimeStatus = $"Simulating Quest 3 {( _useGenerativeLegs ? "Full Body" : "Upper Body" )} ({_simulationPreset})";
        return true;
    }

    private bool TryGetRigPose(Transform rigRoot, Pose[] appSpaceJoints, bool[] valid, int index, out Pose rigLocalPose)
    {
        rigLocalPose = default;
        if (appSpaceJoints == null || valid == null || index < 0 || index >= appSpaceJoints.Length || !valid[index])
        {
            return false;
        }

        Pose appPose = appSpaceJoints[index];
        if (!VRAvatarIKMath.IsFinite(appPose.position) || !VRAvatarIKMath.IsFinite(appPose.rotation))
        {
            return false;
        }

        if (_cameraOffset != null)
        {
            Vector3 worldPos = _cameraOffset.TransformPoint(appPose.position);
            Quaternion worldRot = _cameraOffset.rotation * appPose.rotation;
            rigLocalPose = new Pose(
                rigRoot.InverseTransformPoint(worldPos),
                Quaternion.Inverse(rigRoot.rotation) * worldRot);
        }
        else
        {
            rigLocalPose = appPose;
        }

        return true;
    }

    private void ResolveReferences()
    {
        if (_cameraOffset == null)
        {
            foreach (Transform child in GetComponentsInChildren<Transform>(true))
            {
                if (child.name == "Camera Offset")
                {
                    _cameraOffset = child;
                    break;
                }
            }
        }

        if (_threePointSource == null)
        {
            _threePointSource = GetComponent<ThreePointXRBodyPoseSource>();
        }
    }
}
