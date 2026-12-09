using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Orchestrates the VR player's visible body avatar on <c>XR Origin (XR Rig)</c>.
/// <para>
/// Drop any Unity Humanoid .fbx prefab into <see cref="_avatarPrefab"/> (or nest it under
/// <see cref="_avatarModelSlot"/>) to replace the built-in procedural mannequin automatically.
/// </para>
/// </summary>
[RequireComponent(typeof(NetworkObject))]
public class VRAvatarController : NetworkBehaviour
{
    [Header("Avatar Asset Plug-In")]
    [SerializeField, Tooltip("Optional Unity Humanoid .fbx/prefab. Leave empty to use the built-in procedural mannequin.")]
    private GameObject _avatarPrefab;

    [SerializeField, Tooltip("Container transform under VRAvatarRoot where the Humanoid model or fallback mannequin lives.")]
    private Transform _avatarModelSlot;

    [Header("Dependencies")]
    [SerializeField] private VRBodyNetworkSync _networkSync;
    [SerializeField] private PlayerLocalSetup _localSetup;

    [Header("Visibility")]
    [SerializeField, Tooltip("RemoteOnly keeps the VR headset view unobstructed while showing the full avatar on PC.")]
    private VRAvatarVisibilityMode _visibilityMode = VRAvatarVisibilityMode.RemoteOnly;

    [SerializeField, Tooltip("Hides the raw floating XR controller meshes on remote views (PC) when the body avatar is active.")]
    private bool _hideRemoteControllersWhenAvatarActive = true;

    [Header("Humanoid Tuning")]
    [SerializeField] private float _yawDeadzoneDegrees = 22f;
    [SerializeField] private float _yawFollowSpeed = 8f;
    [SerializeField] private bool _autoMatchPlayerHeight = true;
    [SerializeField] private Vector3 _leftHandPositionOffset = Vector3.zero;
    [SerializeField] private Vector3 _rightHandPositionOffset = Vector3.zero;
    [SerializeField] private Vector3 _leftHandRotationOffset = Vector3.zero;
    [SerializeField] private Vector3 _rightHandRotationOffset = Vector3.zero;

    private IVRAvatarPoseApplier _activeApplier;
    private GameObject _spawnedPrefabInstance;
    private VRAvatarVisibilityMode _appliedVisibilityMode;
    private bool _hasAppliedVisibility;

    public bool HideRemoteControllersWhenAvatarActive => _hideRemoteControllersWhenAvatarActive;
    public VRAvatarVisibilityMode VisibilityMode => _visibilityMode;
    public IVRAvatarPoseApplier ActiveApplier => _activeApplier;

    public void ConfigureReferences(Transform avatarModelSlot, VRBodyNetworkSync networkSync, PlayerLocalSetup localSetup)
    {
        _avatarModelSlot = avatarModelSlot;
        _networkSync = networkSync;
        _localSetup = localSetup;
    }

    private void Awake()
    {
        ResolveReferences();
    }

    public override void OnNetworkSpawn()
    {
        ResolveReferences();
        BuildOrBindAvatar();
        ApplyVisibilityState(force: true);

        if (!IsOwner && _localSetup != null)
        {
            _localSetup.SetRemoteControllersVisible(!_hideRemoteControllersWhenAvatarActive);
        }
    }

    public override void OnNetworkDespawn()
    {
        CleanupAvatar();
    }

    public override void OnDestroy()
    {
        CleanupAvatar();
        base.OnDestroy();
    }

    private void LateUpdate()
    {
        if (!IsSpawned || _activeApplier == null || _networkSync == null) return;

        if (!_hasAppliedVisibility || _appliedVisibilityMode != _visibilityMode)
        {
            ApplyVisibilityState(force: true);
        }

        // Save headset CPU when avatar is hidden locally on the VR owner.
        if (IsOwner && _visibilityMode == VRAvatarVisibilityMode.RemoteOnly)
        {
            return;
        }

        if (_networkSync.TryGetCurrentPose(out var snapshot))
        {
            _activeApplier.ApplyPose(in snapshot, Time.deltaTime);
        }
    }

    private void ResolveReferences()
    {
        if (_networkSync == null) _networkSync = GetComponent<VRBodyNetworkSync>();
        if (_localSetup == null) _localSetup = GetComponent<PlayerLocalSetup>();

        if (_avatarModelSlot == null)
        {
            Transform root = transform.Find("VRAvatarRoot");
            if (root == null)
            {
                var rootGo = new GameObject("VRAvatarRoot");
                rootGo.transform.SetParent(transform, false);
                root = rootGo.transform;
            }

            _avatarModelSlot = root.Find("AvatarModelSlot");
            if (_avatarModelSlot == null)
            {
                var slotGo = new GameObject("AvatarModelSlot");
                slotGo.transform.SetParent(root, false);
                _avatarModelSlot = slotGo.transform;
            }
        }
    }

    private void BuildOrBindAvatar()
    {
        CleanupAvatar();

        // 1. Check if a custom IVRAvatarPoseApplier (e.g., future Meta Movement SDK retargeter) already lives under the slot.
        var existingCustom = _avatarModelSlot.GetComponentInChildren<IVRAvatarPoseApplier>(true);
        if (existingCustom != null && !(existingCustom is HumanoidVRAvatarApplier) && !(existingCustom is ProceduralVRAvatarApplier))
        {
            _activeApplier = existingCustom;
            return;
        }

        // 2. Check for an already-nested Humanoid Animator inside AvatarModelSlot, or instantiate _avatarPrefab.
        Animator humanoidAnimator = FindHumanoidAnimator(_avatarModelSlot);
        if (humanoidAnimator == null && _avatarPrefab != null)
        {
            _spawnedPrefabInstance = Instantiate(_avatarPrefab, _avatarModelSlot, false);
            _spawnedPrefabInstance.transform.localPosition = Vector3.zero;
            _spawnedPrefabInstance.transform.localRotation = Quaternion.identity;
            humanoidAnimator = FindHumanoidAnimator(_spawnedPrefabInstance.transform);

            if (humanoidAnimator == null)
            {
                Debug.LogWarning(
                    $"[VRAvatarController] Assigned avatar prefab '{_avatarPrefab.name}' does not have a Humanoid Animator. " +
                    "Set the model's Rig -> Animation Type to Humanoid. Falling back to procedural avatar.",
                    this);
                Destroy(_spawnedPrefabInstance);
                _spawnedPrefabInstance = null;
            }
        }

        if (humanoidAnimator != null)
        {
            var humanoidApplier = humanoidAnimator.GetComponent<HumanoidVRAvatarApplier>();
            if (humanoidApplier == null)
            {
                humanoidApplier = humanoidAnimator.gameObject.AddComponent<HumanoidVRAvatarApplier>();
            }

            humanoidApplier.ConfigureTuning(
                _yawDeadzoneDegrees,
                _yawFollowSpeed,
                _autoMatchPlayerHeight,
                _leftHandPositionOffset,
                _rightHandPositionOffset,
                _leftHandRotationOffset,
                _rightHandRotationOffset);

            if (humanoidApplier.Initialize(transform, humanoidAnimator))
            {
                _activeApplier = humanoidApplier;
                return;
            }
        }

        // 3. Fallback: zero-asset procedural mannequin so VR -> PC body sync works immediately.
        var procedural = _avatarModelSlot.GetComponent<ProceduralVRAvatarApplier>();
        if (procedural == null)
        {
            procedural = _avatarModelSlot.gameObject.AddComponent<ProceduralVRAvatarApplier>();
        }
        procedural.Initialize(transform, _avatarModelSlot);
        _activeApplier = procedural;
    }

    private void ApplyVisibilityState(bool force)
    {
        if (_activeApplier == null) return;
        if (!force && _hasAppliedVisibility && _appliedVisibilityMode == _visibilityMode) return;

        _activeApplier.SetVisibility(_visibilityMode, IsOwner);
        _appliedVisibilityMode = _visibilityMode;
        _hasAppliedVisibility = true;
    }

    private void CleanupAvatar()
    {
        if (_activeApplier != null)
        {
            _activeApplier.Cleanup();
            _activeApplier = null;
        }

        if (_spawnedPrefabInstance != null)
        {
            if (Application.isPlaying) Destroy(_spawnedPrefabInstance);
            else DestroyImmediate(_spawnedPrefabInstance);
            _spawnedPrefabInstance = null;
        }

        _hasAppliedVisibility = false;
    }

    private static Animator FindHumanoidAnimator(Transform searchRoot)
    {
        if (searchRoot == null) return null;
        var animators = searchRoot.GetComponentsInChildren<Animator>(true);
        for (int i = 0; i < animators.Length; i++)
        {
            if (animators[i] != null && animators[i].isHuman)
            {
                return animators[i];
            }
        }
        return null;
    }
}
