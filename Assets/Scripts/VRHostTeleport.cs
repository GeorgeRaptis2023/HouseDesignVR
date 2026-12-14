using System.Collections;
using Unity.Netcode;
using Unity.Netcode.Components;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

[RequireComponent(typeof(NetworkObject), typeof(NetworkTransform))]
public class VRHostTeleport : NetworkBehaviour
{
    [Header("Teleport Validation")]
    [SerializeField] private XROrigin _xrOrigin;
    [SerializeField] private float _clearanceRadius = 0.25f;
    [SerializeField] private float _defaultHeight = 1.8f;
    [SerializeField] private float _maximumTrackingOffset = 12f;
    [SerializeField] private float _requestTimeout = 5f;

    [Header("Raise-Hand Pickup Consent")]
    [SerializeField, Tooltip("How far above the VR headset a hand must be raised to trigger pickup consent (meters).")]
    private float _handAboveHeadOffset = 0.15f;
    [SerializeField, Tooltip("How long the hand must remain raised above the head before arming pickup consent.")]
    private float _raiseHoldDuration = 0.4f;
    [SerializeField, Tooltip("How long pickup consent stays armed while waiting for the PC player to grab the VR avatar.")]
    private float _consentDurationSeconds = 15f;
    [SerializeField] private float _gestureCooldownSeconds = 1f;

    [Header("Comfort Blink")]
    [SerializeField] private float _blinkFadeOutDuration = 0.12f;
    [SerializeField] private float _blinkHoldDarkDuration = 0.04f;
    [SerializeField] private float _blinkFadeInDuration = 0.15f;
    [SerializeField] private float _blinkFailSafeTimeout = 0.75f;

    private readonly NetworkVariable<bool> _pickupConsentActive = new NetworkVariable<bool>(
        false,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server);

    private readonly NetworkVariable<bool> _isBeingCarried = new NetworkVariable<bool>(
        false,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server);

    private readonly NetworkVariable<Vector3> _carryPreviewPoint = new NetworkVariable<Vector3>(
        Vector3.zero,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server);

    private readonly NetworkVariable<bool> _carryPreviewValid = new NetworkVariable<bool>(
        false,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server);

    private NetworkTransform _networkTransform;
    private CharacterController _controller;
    private ThreePointXRBodyPoseSource _poseSource;
    private Transform _headTransform;
    private Transform _leftHandTransform;
    private Transform _rightHandTransform;

    private InputAction _toggleConsentAction;
    private bool _toggleConsentPending;
    private bool _suppressNextConsentOffSound;

    private readonly Collider[] _overlaps = new Collider[128];
    private Vector3 _pendingDestination;
    private uint _requestId;
    private uint _preparedId;
    private uint _appliedId;
    private double _deadline;
    private double _consentExpireTime;

    private float _handRaiseTimer;
    private bool _gestureLatched;
    private double _nextGestureAllowedTime;

    // Comfort blink overlay (VR owner only)
    private GameObject _blinkQuad;
    private Material _blinkMaterial;
    private Coroutine _blinkCoroutine;
    private float _blinkAlpha;

    // Diegetic pickup beacon (both VR and PC) + grounded tether arc (VR owner only)
    private GameObject _visualsRoot;
    private LineRenderer _beaconFloorRing;
    private LineRenderer _beaconOverheadHalo;
    private LineRenderer _vrTetherArc;
    private LineRenderer _vrTargetRing;
    private Material _beaconMaterial;
    private Material _tetherMaterial;
    private Material _targetRingMaterial;

    private static readonly Color BeaconGoldColor = new Color(0.96f, 0.78f, 0.42f, 0.92f);
    private static readonly Color ValidGreenColor = new Color(0.20f, 0.85f, 0.58f, 0.92f);
    private static readonly Color InvalidRedColor = new Color(0.96f, 0.36f, 0.38f, 0.92f);

    public bool IsPickupConsentActive => IsSpawned && _pickupConsentActive.Value;
    public bool IsBeingCarried => IsSpawned && _isBeingCarried.Value;

    public Vector3 StandingFloorPosition
    {
        get
        {
            Vector3 root = transform.position;
            if (_headTransform != null)
                return new Vector3(_headTransform.position.x, root.y, _headTransform.position.z);
            if (_xrOrigin != null && _xrOrigin.Camera != null)
            {
                Vector3 camPos = _xrOrigin.Camera.transform.position;
                return new Vector3(camPos.x, root.y, camPos.z);
            }
            return root;
        }
    }

    public float StandingHeadHeight
    {
        get
        {
            Transform head = _headTransform != null
                ? _headTransform
                : (_xrOrigin != null && _xrOrigin.Camera != null ? _xrOrigin.Camera.transform : null);
            return head != null
                ? Mathf.Clamp(head.position.y - transform.position.y, 1.0f, 2.2f)
                : _defaultHeight;
        }
    }

    public static VRHostTeleport Instance { get; private set; }

    private bool IsLocalVR => IsSpawned && IsOwner && OwnerClientId == NetworkManager.ServerClientId;

    private void Awake()
    {
        _networkTransform = GetComponent<NetworkTransform>();
        _controller = GetComponent<CharacterController>();
        _poseSource = GetComponent<ThreePointXRBodyPoseSource>();

        // Conflict-free fallback button: Left Controller Y (secondaryButton) + Keyboard Y for XR Device Simulator
        _toggleConsentAction = new InputAction("Toggle VR pickup consent", InputActionType.Button);
        _toggleConsentAction.AddBinding("<XRController>{LeftHand}/secondaryButton");
        _toggleConsentAction.AddBinding("<Keyboard>/y");
        _toggleConsentAction.performed += OnToggleConsentButton;
    }

    public override void OnNetworkSpawn()
    {
        if (OwnerClientId == NetworkManager.ServerClientId)
        {
            Instance = this;
        }
        ResolveTrackedTransforms();
        _pickupConsentActive.OnValueChanged += OnConsentChanged;

        if (IsLocalVR)
        {
            _toggleConsentAction?.Enable();
            EnsureBlinkOverlay();
        }
    }

    private void OnEnable()
    {
        if (IsLocalVR)
        {
            _toggleConsentAction?.Enable();
        }
    }

    private void OnDisable()
    {
        _toggleConsentPending = false;
        _suppressNextConsentOffSound = false;
        _handRaiseTimer = 0f;
        _gestureLatched = false;
        _toggleConsentAction?.Disable();
        SetBlinkAlpha(0f);
    }

    public override void OnNetworkDespawn()
    {
        if (Instance == this) Instance = null;
        _suppressNextConsentOffSound = false;
        _pickupConsentActive.OnValueChanged -= OnConsentChanged;
        _toggleConsentAction?.Disable();
        StopBlinkRoutine();
        CleanupVisuals();
        CleanupBlinkOverlay();
    }

    public override void OnDestroy()
    {
        if (Instance == this) Instance = null;
        _toggleConsentAction?.Dispose();
        CleanupVisuals();
        CleanupBlinkOverlay();
        base.OnDestroy();
    }

    private void OnToggleConsentButton(InputAction.CallbackContext context)
    {
        _toggleConsentPending = true;
    }

    private void OnConsentChanged(bool previousValue, bool newValue)
    {
        if (!IsLocalVR) return;
        if (!newValue && _suppressNextConsentOffSound)
        {
            _suppressNextConsentOffSound = false;
            return;
        }
        SoundEffectsManager.PlayModeToggle(newValue);
    }

    private void Update()
    {
        if (!IsSpawned) return;

        if (IsServer)
        {
            UpdateServerConsentTimer();
        }

        if (IsLocalVR)
        {
            UpdateLocalVRConsentInput();
        }
    }

    private void LateUpdate()
    {
        if (!IsSpawned) return;

        if (_headTransform == null)
            ResolveTrackedTransforms();

        UpdateVisuals();
    }

    private void UpdateServerConsentTimer()
    {
        if (!_pickupConsentActive.Value)
            return;

        // Pause expiration while PC is actively carrying the ghost or a teleport blink is in flight
        if (_isBeingCarried.Value || _deadline > 0)
        {
            _consentExpireTime = Time.unscaledTimeAsDouble + _consentDurationSeconds;
            return;
        }

        if (Time.unscaledTimeAsDouble >= _consentExpireTime)
        {
            _pickupConsentActive.Value = false;
            _isBeingCarried.Value = false;
        }
    }

    private void UpdateLocalVRConsentInput()
    {
        if (_headTransform == null)
            ResolveTrackedTransforms();

        // Fallback button (Left Y / Simulator Y)
        if (_toggleConsentPending)
        {
            _toggleConsentPending = false;
            if (!IsTypingInUI() && _blinkCoroutine == null)
            {
                bool nextState = !_pickupConsentActive.Value;
                SetPickupConsentServerRpc(nextState);
                _nextGestureAllowedTime = Time.unscaledTimeAsDouble + _gestureCooldownSeconds;
            }
        }

        if (_headTransform == null || _blinkCoroutine != null)
            return;

        float thresholdY = _headTransform.position.y + _handAboveHeadOffset;
        bool leftRaised = _leftHandTransform != null && _leftHandTransform.gameObject.activeInHierarchy &&
                          _leftHandTransform.position.y >= thresholdY;
        bool rightRaised = _rightHandTransform != null && _rightHandTransform.gameObject.activeInHierarchy &&
                           _rightHandTransform.position.y >= thresholdY;
        bool anyHandRaised = leftRaised || rightRaised;

        if (!anyHandRaised)
        {
            _handRaiseTimer = 0f;
            _gestureLatched = false;
            return;
        }

        if (_gestureLatched || Time.unscaledTimeAsDouble < _nextGestureAllowedTime)
            return;

        _handRaiseTimer += Time.unscaledDeltaTime;
        if (_handRaiseTimer >= _raiseHoldDuration)
        {
            _gestureLatched = true;
            _handRaiseTimer = 0f;
            _nextGestureAllowedTime = Time.unscaledTimeAsDouble + _gestureCooldownSeconds;

            // Raising hand arms pickup consent (or cancels if already armed and not mid-carry)
            bool nextState = !_pickupConsentActive.Value;
            SetPickupConsentServerRpc(nextState);
        }
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
    private void SetPickupConsentServerRpc(bool active, RpcParams rpcParams = default)
    {
        if (rpcParams.Receive.SenderClientId != OwnerClientId) return;

        if (active)
        {
            _pickupConsentActive.Value = true;
            _consentExpireTime = Time.unscaledTimeAsDouble + _consentDurationSeconds;
        }
        else
        {
            _pickupConsentActive.Value = false;
            _isBeingCarried.Value = false;
        }
    }

    public bool CanOccupyDestination(Vector3 floorPoint)
    {
        return NetworkWallPaintState.IsFinite(floorPoint) && CanOccupy(floorPoint, _defaultHeight);
    }

    public void SetCarryPreviewFromHost(bool active, Vector3 floorPoint, bool isValid)
    {
        if (!IsSpawned || OwnerClientId != NetworkManager.ServerClientId)
            return;

        if (IsServer)
        {
            ApplyCarryPreviewOnServer(active, floorPoint, isValid);
        }
        else
        {
            SetCarryPreviewFromPCRpc(active, floorPoint, isValid);
        }
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    private void SetCarryPreviewFromPCRpc(bool active, Vector3 floorPoint, bool isValid, RpcParams rpcParams = default)
    {
        if (!IsSpawned || !IsServer || rpcParams.Receive.SenderClientId == NetworkManager.ServerClientId)
            return;

        ApplyCarryPreviewOnServer(active, floorPoint, isValid);
    }

    private void ApplyCarryPreviewOnServer(bool active, Vector3 floorPoint, bool isValid)
    {
        if (active && !_pickupConsentActive.Value)
            active = false;

        if (_isBeingCarried.Value != active)
            _isBeingCarried.Value = active;

        if (active && NetworkWallPaintState.IsFinite(floorPoint))
        {
            if ((_carryPreviewPoint.Value - floorPoint).sqrMagnitude > 0.0004f)
                _carryPreviewPoint.Value = floorPoint;

            if (_carryPreviewValid.Value != isValid)
                _carryPreviewValid.Value = isValid;

            _consentExpireTime = Time.unscaledTimeAsDouble + _consentDurationSeconds;
        }
    }

    public bool RequestFromHost(Vector3 destination, out string error)
    {
        error = "";
        if (!IsSpawned || OwnerClientId != NetworkManager.ServerClientId)
        {
            error = "A connected VR player is required.";
            return false;
        }

        if (!_pickupConsentActive.Value)
        {
            error = "VR player must raise a hand above their head (or press Y) to allow pickup.";
            return false;
        }

        if (!NetworkWallPaintState.IsFinite(destination) || !CanOccupy(destination, _defaultHeight))
        {
            error = "Choose a clear floor area, away from walls and furniture.";
            return false;
        }

        if (IsServer)
        {
            BeginServerTeleport(destination);
        }
        else
        {
            RequestTeleportFromPCRpc(destination);
        }
        return true;
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    private void RequestTeleportFromPCRpc(Vector3 destination, RpcParams rpcParams = default)
    {
        if (!IsSpawned || !IsServer || rpcParams.Receive.SenderClientId == NetworkManager.ServerClientId)
            return;
        if (!_pickupConsentActive.Value)
            return;
        if (!NetworkWallPaintState.IsFinite(destination) || !CanOccupy(destination, _defaultHeight))
            return;

        BeginServerTeleport(destination);
    }

    private void BeginServerTeleport(Vector3 destination)
    {
        _isBeingCarried.Value = false;
        _pendingDestination = destination;
        _requestId++;
        _deadline = Time.unscaledTimeAsDouble + _requestTimeout;
        PrepareOwnerRpc(destination, _requestId);
    }

    public static Vector3 CalculateRootDestination(Vector3 floorPoint, Vector3 rootPosition, Vector3 cameraPosition)
    {
        Vector3 offset = cameraPosition - rootPosition;
        return floorPoint - new Vector3(offset.x, 0f, offset.z);
    }

    private bool CanOccupy(Vector3 floor, float height)
    {
        float radius = _clearanceRadius;
        height = Mathf.Max(height, radius * 2f);
        Vector3 bottom = floor + Vector3.up * (radius + 0.02f);
        Vector3 top = floor + Vector3.up * (height - radius + 0.02f);
        int count = Physics.OverlapCapsuleNonAlloc(bottom, top, radius, _overlaps, ~0, QueryTriggerInteraction.Ignore);
        if (count == _overlaps.Length) return false;
        for (int i = 0; i < count; i++)
            if (_overlaps[i] != null && !_overlaps[i].transform.IsChildOf(transform)) return false;
        return true;
    }

    [Rpc(SendTo.Owner)]
    private void PrepareOwnerRpc(Vector3 destination, uint requestId, RpcParams rpcParams = default)
    {
        if (rpcParams.Receive.SenderClientId != NetworkManager.ServerClientId || !IsOwner || _xrOrigin == null || _xrOrigin.Camera == null)
            return;

        _preparedId = requestId;
        StopBlinkRoutine();
        _blinkCoroutine = StartCoroutine(ComfortBlinkAndConfirmRoutine(destination, requestId));
    }

    private IEnumerator ComfortBlinkAndConfirmRoutine(Vector3 destination, uint requestId)
    {
        EnsureBlinkOverlay();

        // 1. Smoothly fade VR view to black before teleporting (zero visual-vestibular shock)
        yield return FadeBlinkRoutine(_blinkAlpha, 1f, _blinkFadeOutDuration);

        // 2. Sample fresh HMD offset while dark and confirm with Server
        if (_xrOrigin != null && _xrOrigin.Camera != null)
        {
            Vector3 rootPosition = transform.position;
            Vector3 cameraPosition = _xrOrigin.Camera.transform.position;
            Vector3 newRoot = CalculateRootDestination(destination, rootPosition, cameraPosition);
            float height = Mathf.Clamp(cameraPosition.y - rootPosition.y, 1f, 2.5f);
            ConfirmRootRpc(newRoot, height, requestId);
        }

        // 3. Wait for ApplyOwnerRpc (with fail-safe timeout so VR can never get stuck dark)
        double waitDeadline = Time.unscaledTimeAsDouble + _blinkFailSafeTimeout;
        while (_appliedId != requestId && Time.unscaledTimeAsDouble < waitDeadline)
        {
            yield return null;
        }

        // 4. Brief dark hold so first frame in the new room is crisp, then fade back in
        if (_blinkHoldDarkDuration > 0f)
        {
            float holdElapsed = 0f;
            while (holdElapsed < _blinkHoldDarkDuration)
            {
                holdElapsed += Time.unscaledDeltaTime;
                yield return null;
            }
        }

        yield return FadeBlinkRoutine(_blinkAlpha, 0f, _blinkFadeInDuration);
        _blinkCoroutine = null;
    }

    private IEnumerator FadeBlinkRoutine(float fromAlpha, float toAlpha, float duration)
    {
        if (duration <= 0.001f)
        {
            SetBlinkAlpha(toAlpha);
            yield break;
        }

        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            SetBlinkAlpha(Mathf.Lerp(fromAlpha, toAlpha, t));
            yield return null;
        }

        SetBlinkAlpha(toAlpha);
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
    private void ConfirmRootRpc(Vector3 rootPosition, float height, uint requestId, RpcParams rpcParams = default)
    {
        if (_deadline <= 0 || rpcParams.Receive.SenderClientId != OwnerClientId || requestId != _requestId || Time.unscaledTimeAsDouble > _deadline)
            return;
        if (!NetworkWallPaintState.IsFinite(rootPosition) || float.IsNaN(height) || float.IsInfinity(height))
            return;
        if (Vector3.Distance(rootPosition, _pendingDestination) > _maximumTrackingOffset || Mathf.Abs(rootPosition.y - _pendingDestination.y) > 0.01f)
            return;
        if (!CanOccupy(_pendingDestination, Mathf.Clamp(height, 1f, 2.5f)))
        {
            _deadline = 0;
            Debug.LogWarning("VR teleport rejected: the player's standing space is blocked.", this);
            return;
        }

        _deadline = 0;
        _suppressNextConsentOffSound = true;
        _pickupConsentActive.Value = false;
        _isBeingCarried.Value = false;

        if (_networkTransform.AuthorityMode == NetworkTransform.AuthorityModes.Server)
            _networkTransform.Teleport(rootPosition, transform.rotation, transform.localScale);

        ApplyOwnerRpc(rootPosition, requestId);
        PlayRemoteTeleportAudioRpc(rootPosition);
    }

    [Rpc(SendTo.NotOwner)]
    private void PlayRemoteTeleportAudioRpc(Vector3 rootPosition)
    {
        SoundEffectsManager.PlayVRTeleport(rootPosition);
    }

    [Rpc(SendTo.Owner)]
    private void ApplyOwnerRpc(Vector3 rootPosition, uint requestId, RpcParams rpcParams = default)
    {
        if (rpcParams.Receive.SenderClientId != NetworkManager.ServerClientId || !IsOwner || requestId != _preparedId)
            return;

        bool controllerEnabled = _controller != null && _controller.enabled;
        if (controllerEnabled) _controller.enabled = false;

        if (_networkTransform.AuthorityMode == NetworkTransform.AuthorityModes.Owner)
            _networkTransform.Teleport(rootPosition, transform.rotation, transform.localScale);
        else
            transform.position = rootPosition;

        if (controllerEnabled) _controller.enabled = true;

        _appliedId = requestId;
        SoundEffectsManager.PlayVRTeleport(rootPosition);
    }

    private void ResolveTrackedTransforms()
    {
        if (_poseSource == null)
            _poseSource = GetComponent<ThreePointXRBodyPoseSource>();

        if (_poseSource != null)
        {
            _poseSource.TryAutoResolveTransforms();
            _headTransform = _poseSource.HeadTransform;
            _leftHandTransform = _poseSource.LeftHandTransform;
            _rightHandTransform = _poseSource.RightHandTransform;
        }

        if (_headTransform == null && _xrOrigin != null && _xrOrigin.Camera != null)
            _headTransform = _xrOrigin.Camera.transform;

        if (_leftHandTransform == null)
            _leftHandTransform = FindChildByName(transform, "Left Controller") ?? FindChildByName(transform, "Left Controller Network Pose");

        if (_rightHandTransform == null)
            _rightHandTransform = FindChildByName(transform, "Right Controller") ?? FindChildByName(transform, "Right Controller Network Pose");
    }

    private static Transform FindChildByName(Transform root, string targetName)
    {
        foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
        {
            if (child.name == targetName) return child;
        }
        return null;
    }

    private static bool IsTypingInUI()
    {
        var system = EventSystem.current;
        return system != null &&
               system.currentSelectedGameObject != null &&
               system.currentSelectedGameObject.GetComponent<TMPro.TMP_InputField>() != null;
    }

    private void EnsureBlinkOverlay()
    {
        if (_blinkQuad != null || _xrOrigin == null || _xrOrigin.Camera == null)
            return;

        _blinkQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        _blinkQuad.name = "VRComfortBlinkOverlay";
        Destroy(_blinkQuad.GetComponent<Collider>());

        _blinkQuad.transform.SetParent(_xrOrigin.Camera.transform, false);
        float zDist = Mathf.Max(0.08f, _xrOrigin.Camera.nearClipPlane + 0.05f);
        _blinkQuad.transform.localPosition = new Vector3(0f, 0f, zDist);
        _blinkQuad.transform.localRotation = Quaternion.identity;
        _blinkQuad.transform.localScale = new Vector3(2.2f, 2.2f, 1f);

        _blinkMaterial = CreateTransparentUnlitMaterial(new Color(0f, 0f, 0f, 0f), renderQueue: 4000);
        var renderer = _blinkQuad.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = _blinkMaterial;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;

        _blinkQuad.SetActive(false);
    }

    private void SetBlinkAlpha(float alpha)
    {
        _blinkAlpha = Mathf.Clamp01(alpha);
        if (_blinkMaterial != null)
        {
            var col = new Color(0f, 0f, 0f, _blinkAlpha);
            SetMaterialColor(_blinkMaterial, col);
        }

        if (_blinkQuad != null)
        {
            bool visible = _blinkAlpha > 0.001f;
            if (_blinkQuad.activeSelf != visible)
                _blinkQuad.SetActive(visible);
        }
    }

    private void StopBlinkRoutine()
    {
        if (_blinkCoroutine != null)
        {
            StopCoroutine(_blinkCoroutine);
            _blinkCoroutine = null;
        }
        SetBlinkAlpha(0f);
    }

    private void CleanupBlinkOverlay()
    {
        if (_blinkQuad != null)
        {
            Destroy(_blinkQuad);
            _blinkQuad = null;
        }
        if (_blinkMaterial != null)
        {
            Destroy(_blinkMaterial);
            _blinkMaterial = null;
        }
    }

    private void EnsureVisuals()
    {
        if (_visualsRoot != null) return;

        _visualsRoot = new GameObject("VRPickupBeaconVisuals");

        _beaconMaterial = CreateTransparentUnlitMaterial(BeaconGoldColor, renderQueue: 3100);
        _tetherMaterial = CreateTransparentUnlitMaterial(ValidGreenColor, renderQueue: 3100);
        _targetRingMaterial = CreateTransparentUnlitMaterial(ValidGreenColor, renderQueue: 3100);

        _beaconFloorRing = CreateRingRenderer("PickupFloorRing", _visualsRoot.transform, _beaconMaterial, 0.045f, 48);
        _beaconOverheadHalo = CreateRingRenderer("PickupOverheadHalo", _visualsRoot.transform, _beaconMaterial, 0.04f, 32);
        _vrTetherArc = CreateArcRenderer("VRTetherArc", _visualsRoot.transform, _tetherMaterial, 0.035f, 24);
        _vrTargetRing = CreateRingRenderer("VRTargetRing", _visualsRoot.transform, _targetRingMaterial, 0.04f, 36);
    }

    private void UpdateVisuals()
    {
        bool showBeacon = _pickupConsentActive.Value;
        bool showVrTether = IsLocalVR && _isBeingCarried.Value;

        if (!showBeacon && !showVrTether)
        {
            if (_visualsRoot != null && _visualsRoot.activeSelf)
                _visualsRoot.SetActive(false);
            return;
        }

        EnsureVisuals();
        if (!_visualsRoot.activeSelf)
            _visualsRoot.SetActive(true);

        Vector3 floorAnchor = StandingFloorPosition;
        float headHeight = StandingHeadHeight;
        float pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 5.5f);

        // Beacon floor ring + overhead halo (visible to PC and VR when pickup consent is armed)
        _beaconFloorRing.enabled = showBeacon;
        _beaconOverheadHalo.enabled = showBeacon && !IsLocalVR; // Overhead halo is mainly for PC dollhouse visibility

        if (showBeacon)
        {
            Color gold = BeaconGoldColor;
            gold.a = Mathf.Lerp(0.55f, 0.98f, pulse);
            SetMaterialColor(_beaconMaterial, gold);

            float floorRadius = Mathf.Lerp(0.48f, 0.58f, pulse);
            UpdateRingPoints(_beaconFloorRing, floorAnchor + Vector3.up * 0.04f, floorRadius);

            if (_beaconOverheadHalo.enabled)
            {
                float haloHeight = headHeight + 0.35f + Mathf.Sin(Time.unscaledTime * 4f) * 0.06f;
                UpdateRingPoints(_beaconOverheadHalo, floorAnchor + Vector3.up * haloHeight, 0.32f);
            }
        }

        // Grounded VR tether arc (VR stays planted on floor and sees where PC is carrying their ghost)
        _vrTetherArc.enabled = showVrTether;
        _vrTargetRing.enabled = showVrTether;

        if (showVrTether)
        {
            Vector3 dest = _carryPreviewPoint.Value;
            Color stateColor = _carryPreviewValid.Value ? ValidGreenColor : InvalidRedColor;
            SetMaterialColor(_tetherMaterial, stateColor);
            SetMaterialColor(_targetRingMaterial, stateColor);

            UpdateParabolicArc(_vrTetherArc, floorAnchor + Vector3.up * 0.12f, dest + Vector3.up * 0.05f, 1.6f);
            UpdateRingPoints(_vrTargetRing, dest + Vector3.up * 0.04f, Mathf.Lerp(0.35f, 0.42f, pulse));
        }
    }

    private void CleanupVisuals()
    {
        if (_visualsRoot != null)
        {
            Destroy(_visualsRoot);
            _visualsRoot = null;
        }
        if (_beaconMaterial != null) { Destroy(_beaconMaterial); _beaconMaterial = null; }
        if (_tetherMaterial != null) { Destroy(_tetherMaterial); _tetherMaterial = null; }
        if (_targetRingMaterial != null) { Destroy(_targetRingMaterial); _targetRingMaterial = null; }
    }

    private static LineRenderer CreateRingRenderer(string name, Transform parent, Material mat, float width, int segments)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.useWorldSpace = true;
        lr.loop = true;
        lr.positionCount = segments;
        lr.startWidth = width;
        lr.endWidth = width;
        lr.sharedMaterial = mat;
        lr.shadowCastingMode = ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.numCornerVertices = 2;
        return lr;
    }

    private static LineRenderer CreateArcRenderer(string name, Transform parent, Material mat, float width, int segments)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.useWorldSpace = true;
        lr.loop = false;
        lr.positionCount = segments;
        lr.startWidth = width;
        lr.endWidth = width * 0.85f;
        lr.sharedMaterial = mat;
        lr.shadowCastingMode = ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.numCapVertices = 4;
        return lr;
    }

    private static void UpdateRingPoints(LineRenderer lr, Vector3 center, float radius)
    {
        int count = lr.positionCount;
        float step = (Mathf.PI * 2f) / count;
        for (int i = 0; i < count; i++)
        {
            float angle = i * step;
            lr.SetPosition(i, new Vector3(
                center.x + Mathf.Cos(angle) * radius,
                center.y,
                center.z + Mathf.Sin(angle) * radius));
        }
    }

    private static void UpdateParabolicArc(LineRenderer lr, Vector3 start, Vector3 end, float arcHeight)
    {
        int count = lr.positionCount;
        for (int i = 0; i < count; i++)
        {
            float t = count > 1 ? (float)i / (count - 1) : 0f;
            Vector3 p = Vector3.Lerp(start, end, t);
            p.y += 4f * arcHeight * t * (1f - t);
            lr.SetPosition(i, p);
        }
    }

    private static Material CreateTransparentUnlitMaterial(Color color, int renderQueue)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null) shader = Shader.Find("Sprites/Default");
        if (shader == null) shader = Shader.Find("Unlit/Color");

        var mat = new Material(shader);
        if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
        if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 0f);
        if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
        if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", (float)CullMode.Off);
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.renderQueue = renderQueue;
        SetMaterialColor(mat, color);
        return mat;
    }

    private static void SetMaterialColor(Material mat, Color color)
    {
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
        if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
    }
}