using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Built-in zero-asset stylized mannequin used automatically when no Humanoid FBX asset is assigned yet.
/// Builds collider-free URP primitives (head + gaze visor, torso, legs, 2-bone IK arms + hands)
/// driven by the exact same <see cref="VRAvatarIKMath"/> solver as <see cref="HumanoidVRAvatarApplier"/>.
/// </summary>
public class ProceduralVRAvatarApplier : MonoBehaviour, IVRAvatarPoseApplier
{
    private const float UpperArmLength = 0.28f;
    private const float LowerArmLength = 0.26f;
    private const float ShoulderHalfWidth = 0.19f;
    private const float NeckHeightBelowEyes = 0.14f;
    private const float TorsoLength = 0.48f;

    private Transform _rigRoot;
    private Transform _visualRoot;
    private Transform _torsoPivot;
    private Transform _headPivot;
    private Transform _visor;
    private Transform _leftUpperArm;
    private Transform _leftLowerArm;
    private Transform _leftHand;
    private Transform _rightUpperArm;
    private Transform _rightLowerArm;
    private Transform _rightHand;
    private Transform _leftLeg;
    private Transform _rightLeg;

    private readonly List<Renderer> _bodyRenderers = new List<Renderer>();
    private readonly List<Renderer> _headRenderers = new List<Renderer>();
    private readonly List<Material> _ownedMaterials = new List<Material>();

    private float _bodyYaw;
    private bool _hasBodyYaw;
    private bool _built;

    public bool IsBuilt => _built;
    public Transform VisualRoot => _visualRoot;

    public void Initialize(Transform rigRoot, Transform parentSlot)
    {
        if (_built) return;
        _rigRoot = rigRoot;
        Transform host = parentSlot != null ? parentSlot : transform;

        var rootGo = new GameObject("ProceduralVRAvatar");
        rootGo.transform.SetParent(host, false);
        rootGo.transform.localPosition = Vector3.zero;
        rootGo.transform.localRotation = Quaternion.identity;
        _visualRoot = rootGo.transform;

        Material bodyMat = CreateUrpMaterial(new Color(0.24f, 0.45f, 0.68f, 1f));
        Material accentMat = CreateUrpMaterial(new Color(0.86f, 0.89f, 0.94f, 1f));
        Material visorMat = CreateUrpMaterial(new Color(0.10f, 0.14f, 0.22f, 1f));
        Material jointMat = CreateUrpMaterial(new Color(0.85f, 0.61f, 0.32f, 1f));

        // Torso & shoulders
        _torsoPivot = new GameObject("Torso").transform;
        _torsoPivot.SetParent(_visualRoot, false);
        CreatePart("Chest", PrimitiveType.Capsule, _torsoPivot, new Vector3(0f, 0f, 0f), new Vector3(0.30f, 0.24f, 0.19f), bodyMat, isHead: false);
        CreatePart("Shoulders", PrimitiveType.Capsule, _torsoPivot, new Vector3(0f, 0.18f, 0f), new Vector3(0.11f, 0.22f, 0.11f), accentMat, isHead: false)
            .localRotation = Quaternion.Euler(0f, 0f, 90f);

        // Grounded legs
        _leftLeg = CreatePart("LeftLeg", PrimitiveType.Capsule, _visualRoot, Vector3.zero, new Vector3(0.11f, 0.42f, 0.11f), visorMat, isHead: false);
        _rightLeg = CreatePart("RightLeg", PrimitiveType.Capsule, _visualRoot, Vector3.zero, new Vector3(0.11f, 0.42f, 0.11f), visorMat, isHead: false);

        // Head + front VR visor (makes gaze direction immediately readable from PC overhead camera)
        _headPivot = new GameObject("Head").transform;
        _headPivot.SetParent(_visualRoot, false);
        CreatePart("Cranium", PrimitiveType.Sphere, _headPivot, Vector3.zero, new Vector3(0.21f, 0.24f, 0.22f), accentMat, isHead: true);
        _visor = CreatePart("Visor", PrimitiveType.Cube, _headPivot, new Vector3(0f, 0.01f, 0.095f), new Vector3(0.17f, 0.075f, 0.06f), visorMat, isHead: true);

        // Arms & hands
        _leftUpperArm = CreateLimbSegment("LeftUpperArm", UpperArmLength, 0.075f, bodyMat);
        _leftLowerArm = CreateLimbSegment("LeftLowerArm", LowerArmLength, 0.065f, accentMat);
        _leftHand = CreateHand("LeftHand", jointMat);

        _rightUpperArm = CreateLimbSegment("RightUpperArm", UpperArmLength, 0.075f, bodyMat);
        _rightLowerArm = CreateLimbSegment("RightLowerArm", LowerArmLength, 0.065f, accentMat);
        _rightHand = CreateHand("RightHand", jointMat);

        _built = true;
    }

    public void ApplyPose(in VRBodyPoseSnapshot snapshot, float deltaTime)
    {
        if (!_built || !snapshot.IsValid || _rigRoot == null || _visualRoot == null) return;

        var torso = VRAvatarIKMath.SolveTorsoPose(
            snapshot.Head,
            _bodyYaw,
            _hasBodyYaw,
            deltaTime);

        _bodyYaw = torso.BodyYaw;
        _hasBodyYaw = true;

        Vector3 rootLocal = torso.RootPosition;
        Quaternion bodyRotLocal = torso.BodyRotation;

        if (snapshot.HasHips && VRAvatarIKMath.IsFinite(snapshot.Hips.position))
        {
            rootLocal = new Vector3(snapshot.Hips.position.x, 0f, snapshot.Hips.position.z);
            float trackedYaw = VRAvatarIKMath.ExtractHeadYaw(snapshot.Hips.rotation, torso.BodyYaw);
            bodyRotLocal = Quaternion.Euler(0f, trackedYaw, 0f);
            _bodyYaw = trackedYaw;
        }

        float eyeY = torso.EyeHeight;
        float shoulderY = Mathf.Max(0.45f, eyeY - NeckHeightBelowEyes - 0.06f);
        float torsoCenterY = Mathf.Max(0.32f, shoulderY - TorsoLength * 0.42f);
        float hipY = Mathf.Max(0.20f, torsoCenterY - TorsoLength * 0.45f);

        _visualRoot.position = _rigRoot.position;
        _visualRoot.rotation = _rigRoot.rotation;

        // Torso
        _torsoPivot.localPosition = new Vector3(rootLocal.x, torsoCenterY, rootLocal.z);
        _torsoPivot.localRotation = bodyRotLocal * Quaternion.Euler(torso.SpinePitch, 0f, 0f);

        // Legs (stretch cleanly between hip height and floor y = 0)
        float legHalfHeight = Mathf.Max(0.1f, hipY * 0.5f);
        Vector3 bodyRight = bodyRotLocal * Vector3.right;
        PositionLeg(_leftLeg, rootLocal - bodyRight * 0.095f, hipY, legHalfHeight, bodyRotLocal);
        PositionLeg(_rightLeg, rootLocal + bodyRight * 0.095f, hipY, legHalfHeight, bodyRotLocal);

        // Head
        _headPivot.localPosition = snapshot.Head.position;
        _headPivot.localRotation = snapshot.Head.rotation;

        // Arms (2-bone IK in rig-local space)
        Vector3 shoulderCenterLocal = new Vector3(rootLocal.x, shoulderY, rootLocal.z);
        Vector3 leftShoulderLocal = shoulderCenterLocal - bodyRight * ShoulderHalfWidth;
        Vector3 rightShoulderLocal = shoulderCenterLocal + bodyRight * ShoulderHalfWidth;

        if (snapshot.HasLeftHand)
        {
            Vector3 pole = snapshot.HasLeftElbow
                ? (snapshot.LeftElbow.position - leftShoulderLocal)
                : VRAvatarIKMath.ComputeNaturalElbowPole(bodyRotLocal, isRightArm: false);

            ApplyProceduralArm(leftShoulderLocal, snapshot.LeftHand, pole, _leftUpperArm, _leftLowerArm, _leftHand);
        }

        if (snapshot.HasRightHand)
        {
            Vector3 pole = snapshot.HasRightElbow
                ? (snapshot.RightElbow.position - rightShoulderLocal)
                : VRAvatarIKMath.ComputeNaturalElbowPole(bodyRotLocal, isRightArm: true);

            ApplyProceduralArm(rightShoulderLocal, snapshot.RightHand, pole, _rightUpperArm, _rightLowerArm, _rightHand);
        }
    }

    public void SetVisibility(VRAvatarVisibilityMode mode, bool isOwner)
    {
        bool showBody = !isOwner || mode != VRAvatarVisibilityMode.RemoteOnly;
        bool showHead = showBody && !(isOwner && mode == VRAvatarVisibilityMode.HideHeadOnOwner);

        for (int i = 0; i < _bodyRenderers.Count; i++)
        {
            if (_bodyRenderers[i] != null) _bodyRenderers[i].enabled = showBody;
        }

        for (int i = 0; i < _headRenderers.Count; i++)
        {
            if (_headRenderers[i] != null) _headRenderers[i].enabled = showHead;
        }
    }

    public void Cleanup()
    {
        if (_visualRoot != null)
        {
            if (Application.isPlaying) Destroy(_visualRoot.gameObject);
            else DestroyImmediate(_visualRoot.gameObject);
            _visualRoot = null;
        }

        for (int i = 0; i < _ownedMaterials.Count; i++)
        {
            if (_ownedMaterials[i] != null)
            {
                if (Application.isPlaying) Destroy(_ownedMaterials[i]);
                else DestroyImmediate(_ownedMaterials[i]);
            }
        }
        _ownedMaterials.Clear();
        _bodyRenderers.Clear();
        _headRenderers.Clear();
        _built = false;
    }

    private void OnDestroy()
    {
        Cleanup();
    }

    private void PositionLeg(Transform leg, Vector3 hipXZOnFloor, float hipY, float halfHeight, Quaternion bodyRot)
    {
        if (leg == null) return;
        leg.localPosition = new Vector3(hipXZOnFloor.x, hipY * 0.5f, hipXZOnFloor.z);
        leg.localRotation = bodyRot;
        leg.localScale = new Vector3(0.11f, halfHeight, 0.11f);
    }

    private static void ApplyProceduralArm(
        Vector3 shoulderLocal,
        Pose handLocal,
        Vector3 poleLocal,
        Transform upperSegment,
        Transform lowerSegment,
        Transform handTransform)
    {
        if (!VRAvatarIKMath.SolveTwoBoneIK(
                shoulderLocal,
                handLocal.position,
                UpperArmLength,
                LowerArmLength,
                poleLocal,
                out Vector3 elbowLocal,
                out Vector3 clampedWristLocal))
        {
            return;
        }

        PlaceSegment(upperSegment, shoulderLocal, elbowLocal);
        PlaceSegment(lowerSegment, elbowLocal, clampedWristLocal);

        if (handTransform != null)
        {
            handTransform.localPosition = clampedWristLocal;
            handTransform.localRotation = handLocal.rotation;
        }
    }

    private static void PlaceSegment(Transform segment, Vector3 start, Vector3 end)
    {
        if (segment == null) return;
        Vector3 delta = end - start;
        float len = delta.magnitude;
        segment.localPosition = (start + end) * 0.5f;
        if (len > 1e-4f)
        {
            segment.localRotation = Quaternion.FromToRotation(Vector3.up, delta / len);
        }
        Vector3 s = segment.localScale;
        segment.localScale = new Vector3(s.x, Mathf.Max(0.02f, len * 0.5f), s.z);
    }

    private Transform CreateLimbSegment(string partName, float length, float thickness, Material mat)
    {
        return CreatePart(partName, PrimitiveType.Capsule, _visualRoot, Vector3.zero, new Vector3(thickness, length * 0.5f, thickness), mat, isHead: false);
    }

    private Transform CreateHand(string partName, Material mat)
    {
        return CreatePart(partName, PrimitiveType.Cube, _visualRoot, Vector3.zero, new Vector3(0.08f, 0.045f, 0.12f), mat, isHead: false);
    }

    private Transform CreatePart(string partName, PrimitiveType type, Transform parent, Vector3 localPos, Vector3 localScale, Material mat, bool isHead)
    {
        var go = GameObject.CreatePrimitive(type);
        go.name = partName;
        go.layer = 0; // Default layer (visible to PC camera)
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localScale = localScale;

        // Never leave colliders on the avatar so PC raycasts & VRHostTeleport ignore it completely.
        var col = go.GetComponent<Collider>();
        if (col != null)
        {
            col.enabled = false;
            if (Application.isPlaying) Destroy(col);
            else DestroyImmediate(col);
        }

        var renderer = go.GetComponent<Renderer>();
        if (renderer != null)
        {
            if (mat != null) renderer.sharedMaterial = mat;
            if (isHead) _headRenderers.Add(renderer);
            else _bodyRenderers.Add(renderer);
        }

        return go.transform;
    }

    private Material CreateUrpMaterial(Color color)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit")
                        ?? Shader.Find("Universal Render Pipeline/Simple Lit")
                        ?? Shader.Find("Standard");
        if (shader == null) return null;

        var mat = new Material(shader) { color = color };
        if (mat.HasProperty("_BaseColor"))
        {
            mat.SetColor("_BaseColor", color);
        }
        _ownedMaterials.Add(mat);
        return mat;
    }
}
