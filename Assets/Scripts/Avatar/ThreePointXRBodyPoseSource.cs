using UnityEngine;

/// <summary>
/// Phase 1 pose source: reads the VR rig's existing Main Camera and Left/Right Controller Network Pose
/// transforms into rig-root-local space. Works identically on the VR Owner (live XR tracking)
/// and on remote peers such as the PC Host (NGO-interpolated NetworkTransforms).
/// </summary>
public class ThreePointXRBodyPoseSource : MonoBehaviour, IVRBodyPoseSource
{
    [Header("Tracked Rig Transforms")]
    [SerializeField] private Transform _headTransform;
    [SerializeField] private Transform _leftHandTransform;
    [SerializeField] private Transform _rightHandTransform;

    [Header("Priority")]
    [SerializeField, Tooltip("Lower priority than future full/upper-body tracking sources (e.g., Meta Quest 3 IOBT).")]
    private int _priority = 10;

    public int Priority => _priority;
    public bool IsAvailable => isActiveAndEnabled && _headTransform != null;
    public VRBodyPoseFidelity Fidelity => VRBodyPoseFidelity.ThreePoint;

    public Transform HeadTransform => _headTransform;
    public Transform LeftHandTransform => _leftHandTransform;
    public Transform RightHandTransform => _rightHandTransform;

    public void ConfigureTransforms(Transform head, Transform leftHand, Transform rightHand)
    {
        _headTransform = head;
        _leftHandTransform = leftHand;
        _rightHandTransform = rightHand;
    }

    private void Awake()
    {
        TryAutoResolveTransforms();
    }

    public void TryAutoResolveTransforms()
    {
        if (_headTransform == null)
        {
            var cam = GetComponentInChildren<Camera>(true);
            if (cam != null) _headTransform = cam.transform;
        }

        if (_leftHandTransform == null)
        {
            _leftHandTransform = FindChildByName(transform, "Left Controller Network Pose")
                                 ?? FindChildByName(transform, "Left Controller");
        }

        if (_rightHandTransform == null)
        {
            _rightHandTransform = FindChildByName(transform, "Right Controller Network Pose")
                                  ?? FindChildByName(transform, "Right Controller");
        }
    }

    public bool TrySamplePose(Transform rigRoot, out VRBodyPoseSnapshot snapshot)
    {
        snapshot = default;
        if (rigRoot == null) return false;
        if (_headTransform == null) TryAutoResolveTransforms();
        if (_headTransform == null) return false;

        snapshot.Fidelity = VRBodyPoseFidelity.ThreePoint;
        snapshot.HasHead = true;
        snapshot.Head = ToRigLocalPose(rigRoot, _headTransform);

        if (_leftHandTransform != null)
        {
            snapshot.HasLeftHand = true;
            snapshot.LeftHand = ToRigLocalPose(rigRoot, _leftHandTransform);
        }

        if (_rightHandTransform != null)
        {
            snapshot.HasRightHand = true;
            snapshot.RightHand = ToRigLocalPose(rigRoot, _rightHandTransform);
        }

        return true;
    }

    private static Pose ToRigLocalPose(Transform rigRoot, Transform tracked)
    {
        Vector3 localPos = rigRoot.InverseTransformPoint(tracked.position);
        Quaternion localRot = Quaternion.Inverse(rigRoot.rotation) * tracked.rotation;
        return new Pose(localPos, localRot);
    }

    private static Transform FindChildByName(Transform root, string targetName)
    {
        if (root == null) return null;
        foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
        {
            if (child.name == targetName) return child;
        }
        return null;
    }
}
