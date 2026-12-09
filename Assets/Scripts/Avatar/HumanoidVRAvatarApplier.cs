using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Drives any standard Unity Humanoid rigged model (.fbx from Mixamo, Quaternius, Robot Kyle, etc.)
/// from a <see cref="VRBodyPoseSnapshot"/> using <see cref="VRAvatarIKMath"/>.
/// <para>
/// Captures the model's bind/T-pose orientations at initialization so it works across differing
/// FBX bone-axis conventions without manual axis hacking. Automatically strips/disables all
/// colliders so PC raycasts never hit the avatar.
/// </para>
/// </summary>
public class HumanoidVRAvatarApplier : MonoBehaviour, IVRAvatarPoseApplier
{
    [Header("Torso Tuning")]
    [SerializeField] private float _yawDeadzoneDegrees = 22f;
    [SerializeField] private float _yawFollowSpeed = 8f;
    [SerializeField] private float _headBackOffset = 0.06f;

    [Header("Scale Calibration")]
    [SerializeField, Tooltip("Uniformly scales the avatar so its eye height matches the VR player's height.")]
    private bool _autoMatchPlayerHeight = true;
    [SerializeField] private float _minUniformScale = 0.2f;
    [SerializeField] private float _maxUniformScale = 2.0f;

    [Header("Hand Alignment Fine-Tuning")]
    [SerializeField] private Vector3 _leftHandPositionOffset = Vector3.zero;
    [SerializeField] private Vector3 _rightHandPositionOffset = Vector3.zero;
    [SerializeField] private Vector3 _leftHandRotationOffset = Vector3.zero;
    [SerializeField] private Vector3 _rightHandRotationOffset = Vector3.zero;

    private Transform _rigRoot;
    private Animator _animator;
    private Transform _avatarRoot;

    // Cached Humanoid bones
    private Transform _hips;
    private Transform _spine;
    private Transform _chest;
    private Transform _neck;
    private Transform _head;
    private Transform _leftUpperArm;
    private Transform _leftLowerArm;
    private Transform _leftHand;
    private Transform _rightUpperArm;
    private Transform _rightLowerArm;
    private Transform _rightHand;
    private Transform _leftUpperLeg;
    private Transform _leftLowerLeg;
    private Transform _leftFoot;
    private Transform _rightUpperLeg;
    private Transform _rightLowerLeg;
    private Transform _rightFoot;

    // Captured bind/T-pose state (measured at avatar scale = 1)
    private bool _initialized;
    private float _restHeadHeight = 1.6f;
    private float _restHipsHeight = 0.9f;
    private float _calibratedStandingEyeHeight;
    private float _restLeftUpperLen = 0.28f;
    private float _restLeftLowerLen = 0.26f;
    private float _restRightUpperLen = 0.28f;
    private float _restRightLowerLen = 0.26f;
    private float _restLeftUpperLegLen = 0.42f;
    private float _restLeftLowerLegLen = 0.42f;
    private float _restRightUpperLegLen = 0.42f;
    private float _restRightLowerLegLen = 0.42f;
    private Vector3 _restHipsLocalPos;

    private readonly Dictionary<Transform, Quaternion> _restLocalRotations = new Dictionary<Transform, Quaternion>();
    private Quaternion _restHeadRotInAvatar = Quaternion.identity;
    private Quaternion _restChestRotInAvatar = Quaternion.identity;
    private Quaternion _restHipsRotInAvatar = Quaternion.identity;
    private Quaternion _restLeftHandRotInAvatar = Quaternion.identity;
    private Quaternion _restRightHandRotInAvatar = Quaternion.identity;
    private Quaternion _leftRestToControllerRot = Quaternion.Euler(0f, 90f, 0f);
    private Quaternion _rightRestToControllerRot = Quaternion.Euler(0f, -90f, 0f);

    private Renderer[] _allRenderers = new Renderer[0];
    private float _bodyYaw;
    private bool _hasBodyYaw;

    public bool IsInitialized => _initialized;

    public void ConfigureTuning(
        float yawDeadzoneDegrees,
        float yawFollowSpeed,
        bool autoMatchPlayerHeight,
        Vector3 leftHandPosOffset,
        Vector3 rightHandPosOffset,
        Vector3 leftHandRotOffset,
        Vector3 rightHandRotOffset)
    {
        _yawDeadzoneDegrees = yawDeadzoneDegrees;
        _yawFollowSpeed = yawFollowSpeed;
        _autoMatchPlayerHeight = autoMatchPlayerHeight;
        _leftHandPositionOffset = leftHandPosOffset;
        _rightHandPositionOffset = rightHandPosOffset;
        _leftHandRotationOffset = leftHandRotOffset;
        _rightHandRotationOffset = rightHandRotOffset;
    }

    public bool Initialize(Transform rigRoot, Animator animator)
    {
        if (rigRoot == null || animator == null || !animator.isHuman)
        {
            return false;
        }

        _rigRoot = rigRoot;
        _animator = animator;
        _avatarRoot = animator.transform;

        // If no AnimatorController is assigned, keep Animator disabled so it does not overwrite our bind pose.
        if (_animator.runtimeAnimatorController == null)
        {
            _animator.enabled = false;
        }

        StripColliders(_avatarRoot);
        _allRenderers = _avatarRoot.GetComponentsInChildren<Renderer>(true);

        _hips = _animator.GetBoneTransform(HumanBodyBones.Hips);
        _spine = _animator.GetBoneTransform(HumanBodyBones.Spine);
        _chest = _animator.GetBoneTransform(HumanBodyBones.Chest);
        _neck = _animator.GetBoneTransform(HumanBodyBones.Neck);
        _head = _animator.GetBoneTransform(HumanBodyBones.Head);

        _leftUpperArm = _animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        _leftLowerArm = _animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
        _leftHand = _animator.GetBoneTransform(HumanBodyBones.LeftHand);

        _rightUpperArm = _animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
        _rightLowerArm = _animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
        _rightHand = _animator.GetBoneTransform(HumanBodyBones.RightHand);

        _leftUpperLeg = _animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
        _leftLowerLeg = _animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
        _leftFoot = _animator.GetBoneTransform(HumanBodyBones.LeftFoot);

        _rightUpperLeg = _animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
        _rightLowerLeg = _animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
        _rightFoot = _animator.GetBoneTransform(HumanBodyBones.RightFoot);

        CaptureRestPose();
        _initialized = true;
        return true;
    }

    public void ApplyPose(in VRBodyPoseSnapshot snapshot, float deltaTime)
    {
        if (!_initialized || !snapshot.IsValid || _rigRoot == null || _avatarRoot == null)
        {
            return;
        }

        RestoreBindLocalRotations();

        // 1. Solve floor-grounded root position and torso yaw (or use tracked hips from Phase 2 IOBT).
        var torso = VRAvatarIKMath.SolveTorsoPose(
            snapshot.Head,
            _bodyYaw,
            _hasBodyYaw,
            deltaTime,
            _yawDeadzoneDegrees,
            _yawFollowSpeed,
            _headBackOffset);

        _bodyYaw = torso.BodyYaw;
        _hasBodyYaw = true;

        Vector3 rootLocalPos = torso.RootPosition;
        Quaternion rootLocalRot = torso.BodyRotation;

        if (snapshot.HasHips && VRAvatarIKMath.IsFinite(snapshot.Hips.position))
        {
            rootLocalPos = new Vector3(snapshot.Hips.position.x, 0f, snapshot.Hips.position.z);
            float trackedYaw = VRAvatarIKMath.ExtractHeadYaw(snapshot.Hips.rotation, torso.BodyYaw);
            rootLocalRot = Quaternion.Euler(0f, trackedYaw, 0f);
            _bodyYaw = trackedYaw;
        }

        // Uniform height calibration: in Full Body mode, preserve the player's standing height so
        // crouching lowers the pelvis and bends the knees instead of shrinking the character.
        bool hasFullBodyLegs = snapshot.Fidelity == VRBodyPoseFidelity.FullBodyTracked &&
                               snapshot.HasLeftFoot && snapshot.HasRightFoot &&
                               _leftUpperLeg != null && _rightUpperLeg != null;

        if (torso.EyeHeight > _calibratedStandingEyeHeight)
        {
            _calibratedStandingEyeHeight = torso.EyeHeight;
        }

        float referenceEyeHeight = hasFullBodyLegs && _calibratedStandingEyeHeight > 0.5f
            ? _calibratedStandingEyeHeight
            : torso.EyeHeight;

        float scale = 1f;
        if (_autoMatchPlayerHeight && _restHeadHeight > 0.3f)
        {
            scale = Mathf.Clamp(referenceEyeHeight / _restHeadHeight, _minUniformScale, _maxUniformScale);
        }

        _avatarRoot.position = _rigRoot.TransformPoint(rootLocalPos);
        _avatarRoot.rotation = _rigRoot.rotation * rootLocalRot;
        _avatarRoot.localScale = Vector3.one * scale;

        // 2. Apply tracked hips position/rotation and chest rotation when Phase 2 IOBT supplies them.
        if (_hips != null)
        {
            _hips.localPosition = _restHipsLocalPos;

            if (snapshot.HasHips && VRAvatarIKMath.IsFinite(snapshot.Hips.position))
            {
                if (hasFullBodyLegs)
                {
                    float targetHipY = Mathf.Clamp(snapshot.Hips.position.y, 0.30f, _restHipsHeight * scale * 1.15f);
                    Vector3 hipWorld = _rigRoot.TransformPoint(new Vector3(snapshot.Hips.position.x, targetHipY, snapshot.Hips.position.z));
                    _hips.position = hipWorld;
                }

                if (VRAvatarIKMath.IsFinite(snapshot.Hips.rotation))
                {
                    _hips.rotation = _rigRoot.rotation * snapshot.Hips.rotation * _restHipsRotInAvatar;
                }
            }
        }

        if (snapshot.HasChest && _chest != null && VRAvatarIKMath.IsFinite(snapshot.Chest.rotation))
        {
            _chest.rotation = _rigRoot.rotation * snapshot.Chest.rotation * _restChestRotInAvatar;
        }
        else if (_spine != null && Mathf.Abs(torso.SpinePitch) > 0.01f)
        {
            Quaternion pitchWorld = Quaternion.AngleAxis(torso.SpinePitch, _avatarRoot.right);
            _spine.rotation = pitchWorld * _spine.rotation;
        }

        // 3. Orient head directly toward VR headset rotation using the captured bind-pose basis.
        if (_head != null && VRAvatarIKMath.IsFinite(snapshot.Head.rotation))
        {
            _head.rotation = _rigRoot.rotation * snapshot.Head.rotation * _restHeadRotInAvatar;
        }

        // 4. Solve Left & Right 2-bone analytical arm IK.
        if (snapshot.HasLeftHand)
        {
            Vector3 poleLocal = snapshot.HasLeftElbow && _leftUpperArm != null
                ? (snapshot.LeftElbow.position - _rigRoot.InverseTransformPoint(_leftUpperArm.position))
                : VRAvatarIKMath.ComputeNaturalElbowPole(rootLocalRot, isRightArm: false);

            SolveHumanoidArm(
                _leftUpperArm,
                _leftLowerArm,
                _leftHand,
                _restLeftUpperLen * scale,
                _restLeftLowerLen * scale,
                snapshot.LeftHand,
                poleLocal,
                _restLeftHandRotInAvatar,
                _leftRestToControllerRot,
                _leftHandPositionOffset,
                _leftHandRotationOffset);
        }

        if (snapshot.HasRightHand)
        {
            Vector3 poleLocal = snapshot.HasRightElbow && _rightUpperArm != null
                ? (snapshot.RightElbow.position - _rigRoot.InverseTransformPoint(_rightUpperArm.position))
                : VRAvatarIKMath.ComputeNaturalElbowPole(rootLocalRot, isRightArm: true);

            SolveHumanoidArm(
                _rightUpperArm,
                _rightLowerArm,
                _rightHand,
                _restRightUpperLen * scale,
                _restRightLowerLen * scale,
                snapshot.RightHand,
                poleLocal,
                _restRightHandRotInAvatar,
                _rightRestToControllerRot,
                _rightHandPositionOffset,
                _rightHandRotationOffset);
        }

        // 5. Solve Left & Right 2-bone Generative Legs IK when Full Body tracking is active.
        if (hasFullBodyLegs)
        {
            Vector3 defaultKneePole = rootLocalRot * Vector3.forward;

            Vector3 leftKneePole = snapshot.HasLeftKnee && _leftUpperLeg != null
                ? (snapshot.LeftKnee.position - _rigRoot.InverseTransformPoint(_leftUpperLeg.position))
                : defaultKneePole;
            SolveHumanoidLeg(
                _leftUpperLeg,
                _leftLowerLeg,
                _leftFoot,
                _restLeftUpperLegLen * scale,
                _restLeftLowerLegLen * scale,
                snapshot.LeftFoot.position,
                leftKneePole);

            Vector3 rightKneePole = snapshot.HasRightKnee && _rightUpperLeg != null
                ? (snapshot.RightKnee.position - _rigRoot.InverseTransformPoint(_rightUpperLeg.position))
                : defaultKneePole;
            SolveHumanoidLeg(
                _rightUpperLeg,
                _rightLowerLeg,
                _rightFoot,
                _restRightUpperLegLen * scale,
                _restRightLowerLegLen * scale,
                snapshot.RightFoot.position,
                rightKneePole);
        }
    }

    public void SetVisibility(VRAvatarVisibilityMode mode, bool isOwner)
    {
        bool showBody = !isOwner || mode != VRAvatarVisibilityMode.RemoteOnly;
        bool hideHead = isOwner && mode == VRAvatarVisibilityMode.HideHeadOnOwner;

        for (int i = 0; i < _allRenderers.Length; i++)
        {
            var r = _allRenderers[i];
            if (r == null) continue;

            if (!showBody)
            {
                r.enabled = false;
            }
            else if (hideHead && _head != null && r.transform.IsChildOf(_head))
            {
                r.enabled = false;
            }
            else
            {
                r.enabled = true;
            }
        }
    }

    public void Cleanup()
    {
        _restLocalRotations.Clear();
        _initialized = false;
    }

    private void CaptureRestPose()
    {
        _restLocalRotations.Clear();
        Vector3 savedScale = _avatarRoot.localScale;
        _avatarRoot.localScale = Vector3.one;

        RecordBone(_hips);
        RecordBone(_spine);
        RecordBone(_chest);
        RecordBone(_neck);
        RecordBone(_head);
        RecordBone(_leftUpperArm);
        RecordBone(_leftLowerArm);
        RecordBone(_leftHand);
        RecordBone(_rightUpperArm);
        RecordBone(_rightLowerArm);
        RecordBone(_rightHand);
        RecordBone(_leftUpperLeg);
        RecordBone(_leftLowerLeg);
        RecordBone(_leftFoot);
        RecordBone(_rightUpperLeg);
        RecordBone(_rightLowerLeg);
        RecordBone(_rightFoot);

        Quaternion invAvatarRot = Quaternion.Inverse(_avatarRoot.rotation);
        if (_head != null)
        {
            _restHeadRotInAvatar = invAvatarRot * _head.rotation;
            float headHeight = _avatarRoot.InverseTransformPoint(_head.position).y;
            if (headHeight > 0.1f)
            {
                _restHeadHeight = headHeight;
            }
        }

        if (_hips != null)
        {
            _restHipsRotInAvatar = invAvatarRot * _hips.rotation;
            _restHipsLocalPos = _hips.localPosition;
            float hipsHeight = _avatarRoot.InverseTransformPoint(_hips.position).y;
            if (hipsHeight > 0.1f) _restHipsHeight = hipsHeight;
        }
        if (_chest != null) _restChestRotInAvatar = invAvatarRot * _chest.rotation;
        if (_leftHand != null) _restLeftHandRotInAvatar = invAvatarRot * _leftHand.rotation;
        if (_rightHand != null) _restRightHandRotInAvatar = invAvatarRot * _rightHand.rotation;

        _leftRestToControllerRot = ComputeBindArmToControllerForward(_leftLowerArm, _leftHand, isRightArm: false);
        _rightRestToControllerRot = ComputeBindArmToControllerForward(_rightLowerArm, _rightHand, isRightArm: true);

        if (_leftUpperArm != null && _leftLowerArm != null)
        {
            float d = Vector3.Distance(_leftUpperArm.position, _leftLowerArm.position);
            if (d > 0.05f) _restLeftUpperLen = d;
        }
        if (_leftLowerArm != null && _leftHand != null)
        {
            float d = Vector3.Distance(_leftLowerArm.position, _leftHand.position);
            if (d > 0.05f) _restLeftLowerLen = d;
        }
        if (_rightUpperArm != null && _rightLowerArm != null)
        {
            float d = Vector3.Distance(_rightUpperArm.position, _rightLowerArm.position);
            if (d > 0.05f) _restRightUpperLen = d;
        }
        if (_rightLowerArm != null && _rightHand != null)
        {
            float d = Vector3.Distance(_rightLowerArm.position, _rightHand.position);
            if (d > 0.05f) _restRightLowerLen = d;
        }
        if (_leftUpperLeg != null && _leftLowerLeg != null)
        {
            float d = Vector3.Distance(_leftUpperLeg.position, _leftLowerLeg.position);
            if (d > 0.05f) _restLeftUpperLegLen = d;
        }
        if (_leftLowerLeg != null && _leftFoot != null)
        {
            float d = Vector3.Distance(_leftLowerLeg.position, _leftFoot.position);
            if (d > 0.05f) _restLeftLowerLegLen = d;
        }
        if (_rightUpperLeg != null && _rightLowerLeg != null)
        {
            float d = Vector3.Distance(_rightUpperLeg.position, _rightLowerLeg.position);
            if (d > 0.05f) _restRightUpperLegLen = d;
        }
        if (_rightLowerLeg != null && _rightFoot != null)
        {
            float d = Vector3.Distance(_rightLowerLeg.position, _rightFoot.position);
            if (d > 0.05f) _restRightLowerLegLen = d;
        }

        _avatarRoot.localScale = savedScale;
    }

    private void RecordBone(Transform bone)
    {
        if (bone != null && !_restLocalRotations.ContainsKey(bone))
        {
            _restLocalRotations.Add(bone, bone.localRotation);
        }
    }

    private void RestoreBindLocalRotations()
    {
        foreach (var pair in _restLocalRotations)
        {
            if (pair.Key != null)
            {
                pair.Key.localRotation = pair.Value;
            }
        }
    }

    private Quaternion ComputeBindArmToControllerForward(Transform lowerArm, Transform hand, bool isRightArm)
    {
        if (lowerArm == null || hand == null || _avatarRoot == null)
        {
            return Quaternion.Euler(0f, isRightArm ? -90f : 90f, 0f);
        }

        Vector3 restArmDir = _avatarRoot.InverseTransformDirection(hand.position - lowerArm.position);
        if (restArmDir.sqrMagnitude < 1e-5f)
        {
            return Quaternion.Euler(0f, isRightArm ? -90f : 90f, 0f);
        }

        return Quaternion.FromToRotation(restArmDir.normalized, Vector3.forward);
    }

    private void SolveHumanoidArm(
        Transform upperArm,
        Transform lowerArm,
        Transform hand,
        float upperLen,
        float lowerLen,
        Pose handPoseLocal,
        Vector3 poleLocal,
        Quaternion restHandRotInAvatar,
        Quaternion restToControllerRot,
        Vector3 handPosOffset,
        Vector3 handRotOffsetEuler)
    {
        if (upperArm == null || lowerArm == null || hand == null) return;
        if (!VRAvatarIKMath.IsFinite(handPoseLocal.position) || !VRAvatarIKMath.IsFinite(handPoseLocal.rotation)) return;

        Vector3 targetLocal = handPoseLocal.position + handPoseLocal.rotation * handPosOffset;
        Vector3 shoulderWorld = upperArm.position;
        Vector3 targetWorld = _rigRoot.TransformPoint(targetLocal);
        Vector3 poleWorld = _rigRoot.TransformDirection(poleLocal);

        if (!VRAvatarIKMath.SolveTwoBoneIK(
                shoulderWorld,
                targetWorld,
                upperLen,
                lowerLen,
                poleWorld,
                out Vector3 elbowWorld,
                out Vector3 clampedTargetWorld))
        {
            return;
        }

        // Aim UpperArm -> Elbow
        Vector3 curUpperDir = (lowerArm.position - upperArm.position).normalized;
        Vector3 desiredUpperDir = (elbowWorld - upperArm.position).normalized;
        if (curUpperDir.sqrMagnitude > 1e-5f && desiredUpperDir.sqrMagnitude > 1e-5f)
        {
            upperArm.rotation = Quaternion.FromToRotation(curUpperDir, desiredUpperDir) * upperArm.rotation;
        }

        // Aim LowerArm -> Hand target
        Vector3 curLowerDir = (hand.position - lowerArm.position).normalized;
        Vector3 desiredLowerDir = (clampedTargetWorld - lowerArm.position).normalized;
        if (curLowerDir.sqrMagnitude > 1e-5f && desiredLowerDir.sqrMagnitude > 1e-5f)
        {
            lowerArm.rotation = Quaternion.FromToRotation(curLowerDir, desiredLowerDir) * lowerArm.rotation;
        }

        // Align captured bind hand orientation (T-pose, A-pose, or arms-down) to XR controller (+Z forward).
        Quaternion userOffset = Quaternion.Euler(handRotOffsetEuler);
        hand.rotation = _rigRoot.rotation * handPoseLocal.rotation * userOffset * restToControllerRot * restHandRotInAvatar;
    }

    private void SolveHumanoidLeg(
        Transform upperLeg,
        Transform lowerLeg,
        Transform foot,
        float upperLen,
        float lowerLen,
        Vector3 footPosLocal,
        Vector3 kneePoleLocal)
    {
        if (upperLeg == null || lowerLeg == null || foot == null) return;
        if (!VRAvatarIKMath.IsFinite(footPosLocal)) return;

        // Clamp foot target above floor so Generative Legs never sink below y = 0.
        Vector3 clampedFootLocal = new Vector3(footPosLocal.x, Mathf.Max(0.02f, footPosLocal.y), footPosLocal.z);
        Vector3 hipWorld = upperLeg.position;
        Vector3 footWorld = _rigRoot.TransformPoint(clampedFootLocal);
        Vector3 poleWorld = _rigRoot.TransformDirection(kneePoleLocal);

        if (!VRAvatarIKMath.SolveTwoBoneIK(
                hipWorld,
                footWorld,
                upperLen,
                lowerLen,
                poleWorld,
                out Vector3 kneeWorld,
                out Vector3 clampedFootWorld))
        {
            return;
        }

        Vector3 curUpperDir = (lowerLeg.position - upperLeg.position).normalized;
        Vector3 desiredUpperDir = (kneeWorld - upperLeg.position).normalized;
        if (curUpperDir.sqrMagnitude > 1e-5f && desiredUpperDir.sqrMagnitude > 1e-5f)
        {
            upperLeg.rotation = Quaternion.FromToRotation(curUpperDir, desiredUpperDir) * upperLeg.rotation;
        }

        Vector3 curLowerDir = (foot.position - lowerLeg.position).normalized;
        Vector3 desiredLowerDir = (clampedFootWorld - lowerLeg.position).normalized;
        if (curLowerDir.sqrMagnitude > 1e-5f && desiredLowerDir.sqrMagnitude > 1e-5f)
        {
            lowerLeg.rotation = Quaternion.FromToRotation(curLowerDir, desiredLowerDir) * lowerLeg.rotation;
        }
    }

    private static void StripColliders(Transform root)
    {
        var colliders = root.GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < colliders.Length; i++)
        {
            if (colliders[i] == null) continue;
            colliders[i].enabled = false;
            if (Application.isPlaying)
            {
                Destroy(colliders[i]);
            }
        }
    }
}
