using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

[RequireComponent(typeof(NetworkObject))]
public class PCVRRelocator : NetworkBehaviour
{
    #region 1. Inspector & Fields

    [Header("References")]
    [SerializeField] private Camera _playerCamera;
    [SerializeField] private PCObjectGrabber _grabber;
    [SerializeField] private PCSceneNoteTool _noteTool;

    [Header("Relocation Settings")]
    [SerializeField] private float _maxReach = 80f;
    [SerializeField] private float _minimumFloorNormal = 0.9f;
    [SerializeField] private float _floorHeightTolerance = 0.15f;
    [SerializeField] private Vector2 _focusBoundsMin = new Vector2(-7.5f, -7.5f);
    [SerializeField] private Vector2 _focusBoundsMax = new Vector2(7.5f, 7.5f);

    [Header("Ghost-Carry Feel")]
    [SerializeField, Tooltip("Horizontal pickup radius around the glowing VR avatar for direct left-click dragging.")]
    private float _directGrabRadius = 0.65f;
    [SerializeField, Tooltip("How high above the floor the translucent ghost pawn hovers while PC carries it over walls.")]
    private float _ghostHoverHeight = 1.35f;
    [SerializeField] private float _ghostFollowSpeed = 18f;
    [SerializeField] private float _previewSyncInterval = 0.066f;
    [SerializeField] private float _errorHintDuration = 3.5f;

    private enum CarryMode { None, DirectDrag, ToggleM }
    private enum OwnedHintKind { None, ConsentReady, Carrying, TimedMessage }

    private InputAction _toggle, _click, _pointer, _cancel;
    private bool _togglePending, _pressPending, _releaseDropPending, _mouseHeld;
    private bool _grabSuppressed, _grabWasEnabled;
    private Vector2 _pressScreenPos;

    private CarryMode _carryMode = CarryMode.None;
    private VRHostTeleport _activeTarget;
    private bool _wasConsentActive;
    private OwnedHintKind _ownedHintKind = OwnedHintKind.None;
    private double _hintExpireTime;

    private bool _hasCarryFloorPoint;
    private Vector3 _carryFloorPoint;
    private Vector3 _smoothedGhostFloorPoint;
    private bool _carryFloorValid;
    private bool _lastSyncedValid;
    private double _nextPreviewSyncTime;

    private CursorLockMode _previousLock;
    private bool _previousVisible;
    private int _mask;
    private readonly RaycastHit[] _raycastHits = new RaycastHit[32];

    // Procedural PC Ghost-Carry Visuals
    private GameObject _ghostVisualsRoot;
    private Transform _ghostPawnRoot;
    private LineRenderer _carryArcLine;
    private LineRenderer _dropTetherLine;
    private LineRenderer _landingRingLine;
    private Material _ghostBodyMaterial;
    private Material _arcMaterial;
    private Material _ringMaterial;

    private static readonly Color ValidGhostColor = new Color(0.22f, 0.88f, 0.62f, 0.45f);
    private static readonly Color InvalidGhostColor = new Color(0.96f, 0.34f, 0.36f, 0.45f);
    private static readonly Color ValidLineColor = new Color(0.24f, 0.90f, 0.64f, 0.92f);
    private static readonly Color InvalidLineColor = new Color(0.98f, 0.36f, 0.38f, 0.92f);

    public static bool PCPlacementActive { get; private set; }
    private bool IsCarrying => _carryMode != CarryMode.None;
    private bool IsLocalPC => IsSpawned && IsOwner && OwnerClientId != NetworkManager.ServerClientId;

    #endregion

    #region 2. Lifecycle & Input Setup

    private void Awake()
    {
        _toggle = new InputAction("Move VR player", InputActionType.Button, "<Keyboard>/m");
        _click = new InputAction("Choose VR destination", InputActionType.Button, "<Mouse>/leftButton");
        _pointer = new InputAction("VR destination pointer", InputActionType.Value, "<Mouse>/position");
        _cancel = new InputAction("Cancel VR relocation", InputActionType.Button, "<Keyboard>/escape");

        _toggle.performed += OnToggle;
        _click.performed += OnClick;
        _click.canceled += OnRelease;
        _cancel.performed += OnCancel;

        int exclude = 0;
        int hidden = LayerMask.NameToLayer("PCInvisible");
        if (hidden >= 0) exclude |= 1 << hidden;
        int ignoreRaycast = LayerMask.NameToLayer("Ignore Raycast");
        if (ignoreRaycast >= 0) exclude |= 1 << ignoreRaycast;
        int uiLayer = LayerMask.NameToLayer("UI");
        if (uiLayer >= 0) exclude |= 1 << uiLayer;
        _mask = ~exclude;
    }

    public override void OnNetworkSpawn()
    {
        if (IsLocalPC && isActiveAndEnabled) EnableInput();
    }

    private void OnEnable()
    {
        if (IsLocalPC && _toggle != null) EnableInput();
    }

    private void EnableInput()
    {
        _toggle.Enable();
        _click.Enable();
        _pointer.Enable();
        _cancel.Enable();
    }

    private void OnToggle(InputAction.CallbackContext context) => _togglePending = true;

    private void OnClick(InputAction.CallbackContext context)
    {
        _mouseHeld = true;
        _pressScreenPos = _pointer != null ? _pointer.ReadValue<Vector2>() : Vector2.zero;
        _pressPending = true;
    }

    private void OnRelease(InputAction.CallbackContext context)
    {
        _mouseHeld = false;
        if (_carryMode == CarryMode.DirectDrag)
        {
            _releaseDropPending = true;
        }
    }

    private void OnCancel(InputAction.CallbackContext context)
    {
        if (IsCarrying) StopCarrying(playCancelSound: true);
    }

    #endregion

    #region 3. Relocation & Ghost-Carry Logic

    private bool Busy()
    {
        if (FurnitureHandleInteractor.PCEditingActive ||
            PCFurnitureMenu.IsOpen ||
            PCPinPopover.IsOpen ||
            (_noteTool != null && _noteTool.Mode != PCSceneNoteTool.ToolMode.Idle) ||
            ScenePinTool.PCPlacementActive)
        {
            return true;
        }

        var system = EventSystem.current;
        return system != null &&
               system.currentSelectedGameObject != null &&
               system.currentSelectedGameObject.GetComponent<TMP_InputField>() != null;
    }

    private static bool OverUI() =>
        EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();

    private void BeginCarrying(VRHostTeleport target, CarryMode mode)
    {
        if (target == null || !target.IsPickupConsentActive || _playerCamera == null)
            return;

        _activeTarget = target;
        _carryMode = mode;
        PCPlacementActive = true;
        _previousLock = Cursor.lockState;
        _previousVisible = Cursor.visible;

        if (_grabber != null && !_grabSuppressed)
        {
            _grabWasEnabled = _grabber.enabled;
            _grabSuppressed = true;
            _grabber.enabled = false;
        }

        Vector3 startFloor = target.StandingFloorPosition;
        _carryFloorPoint = startFloor;
        _smoothedGhostFloorPoint = startFloor;
        _hasCarryFloorPoint = true;
        _carryFloorValid = target.CanOccupyDestination(startFloor);
        _lastSyncedValid = !_carryFloorValid;
        _nextPreviewSyncTime = 0;
        _releaseDropPending = false;

        SoundEffectsManager.PlayModeToggle(true);
        string actionText = mode == CarryMode.DirectDrag
            ? "Release on green floor to drop"
            : "Click green floor to drop";
        ShowOwnedHint(
            OwnedHintKind.Carrying,
            $"<color={UITheme.HexGold}><b>CARRYING VR</b></color>  •  {actionText}  (<color={UITheme.HexGold}><b>Esc</b></color> cancel)");
    }

    private void StopCarrying(bool playCancelSound, bool restoreConsentHint = true)
    {
        if (_activeTarget != null)
        {
            _activeTarget.SetCarryPreviewFromHost(false, Vector3.zero, false);
        }

        if (IsCarrying)
        {
            Cursor.lockState = _previousLock;
            Cursor.visible = _previousVisible;
            if (playCancelSound) SoundEffectsManager.PlayModeToggle(false);
        }

        _carryMode = CarryMode.None;
        _pressPending = false;
        _releaseDropPending = false;
        _togglePending = false;
        _hasCarryFloorPoint = false;

        HideGhostVisuals();

        if (_ownedHintKind == OwnedHintKind.Carrying)
        {
            if (restoreConsentHint && _activeTarget != null && _activeTarget.IsPickupConsentActive && !Busy())
            {
                ShowConsentReadyBanner();
            }
            else
            {
                ClearOwnedHint();
            }
        }

        _activeTarget = null;
        PCPlacementActive = _grabSuppressed;
    }

    private void RestoreGrab()
    {
        if (!_grabSuppressed || _mouseHeld) return;
        if (_grabber != null) _grabber.enabled = _grabWasEnabled;
        _grabSuppressed = false;
        if (!IsCarrying) PCPlacementActive = false;
    }

    private void LateUpdate()
    {
        if (!IsLocalPC) return;

        if (!IsCarrying) RestoreGrab();

        VRHostTeleport vrTarget = FindConnectedVRTarget();
        bool consentNow = vrTarget != null && vrTarget.IsPickupConsentActive;

        UpdateConsentNotification(consentNow);
        UpdateTimedHintExpiry(consentNow);

        // 1. Handle M key toggle
        if (_togglePending)
        {
            _togglePending = false;
            if (IsCarrying)
            {
                StopCarrying(playCancelSound: true);
            }
            else if (!Busy())
            {
                if (vrTarget == null)
                {
                    SoundEffectsManager.PlayError();
                    ShowTimedHint($"<color={UITheme.HexGold}><b>MOVE VR</b></color>  •  No VR player connected");
                }
                else if (!vrTarget.IsPickupConsentActive)
                {
                    SoundEffectsManager.PlayError();
                    ShowTimedHint($"<color={UITheme.HexGold}><b>MOVE VR</b></color>  •  VR player must raise a hand above their head (or press <color={UITheme.HexGold}><b>Y</b></color>) to allow pickup");
                }
                else
                {
                    BeginCarrying(vrTarget, CarryMode.ToggleM);
                }
            }
        }

        // 2. Handle Left-Click (Direct Drag on glowing VR avatar, OR click-to-drop in ToggleM mode)
        if (_pressPending)
        {
            _pressPending = false;
            if (IsCarrying && _carryMode == CarryMode.ToggleM)
            {
                if (!OverUI()) TryCompleteDrop();
            }
            else if (!IsCarrying && consentNow && !Busy() && !OverUI() &&
                     _playerCamera != null && _playerCamera.isActiveAndEnabled)
            {
                Ray pressRay = _playerCamera.ScreenPointToRay(_pressScreenPos);
                if (IsRayHittingVRAvatar(pressRay, vrTarget))
                {
                    BeginCarrying(vrTarget, CarryMode.DirectDrag);
                }
            }
        }

        if (!IsCarrying) return;

        // 3. Abort gracefully if VR disconnected, cancelled consent, or camera disabled
        if (_activeTarget == null || !_activeTarget.IsSpawned || !_activeTarget.IsPickupConsentActive ||
            _playerCamera == null || !_playerCamera.isActiveAndEnabled)
        {
            StopCarrying(playCancelSound: false, restoreConsentHint: false);
            return;
        }

        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        // 4. Update floor target under cursor (passes through walls & furniture)
        Vector2 pointerPos = _pointer != null ? _pointer.ReadValue<Vector2>() : Vector2.zero;
        if (!OverUI() && TryRaycastCarryFloor(pointerPos, out Vector3 floorHit))
        {
            _carryFloorPoint = ClampToHouseBounds(floorHit);
            _hasCarryFloorPoint = true;
            _carryFloorValid = _activeTarget.CanOccupyDestination(_carryFloorPoint);
        }
        else
        {
            _carryFloorValid = false;
        }

        // 5. Update lifted PC ghost visuals & sync throttled preview to VR
        UpdateGhostVisuals();
        SyncCarryPreviewToVR();

        // 6. Complete DirectDrag on mouse button release
        if (_releaseDropPending && _carryMode == CarryMode.DirectDrag)
        {
            _releaseDropPending = false;
            TryCompleteDrop();
        }
    }

    private void TryCompleteDrop()
    {
        if (_activeTarget == null)
        {
            StopCarrying(playCancelSound: false, restoreConsentHint: false);
            return;
        }

        if (!_hasCarryFloorPoint || !_carryFloorValid)
        {
            SoundEffectsManager.PlayError();
            if (_carryMode == CarryMode.DirectDrag)
            {
                StopCarrying(playCancelSound: false, restoreConsentHint: false);
                ShowTimedHint($"<color={UITheme.HexGold}><b>MOVE VR</b></color>  •  Drop on a clear green floor area (away from walls and furniture)");
            }
            else
            {
                ShowOwnedHint(
                    OwnedHintKind.Carrying,
                    $"<color={UITheme.HexGold}><b>CARRYING VR</b></color>  •  Choose a clear green floor area  (<color={UITheme.HexGold}><b>Esc</b></color> cancel)");
            }
            return;
        }

        if (_activeTarget.RequestFromHost(_carryFloorPoint, out string error))
        {
            // Το teleport SFX παίζει αυτόματα μέσω VRHostTeleport.PlayRemoteTeleportAudioRpc
            StopCarrying(playCancelSound: false, restoreConsentHint: false);
            ClearOwnedHint();
        }
        else
        {
            SoundEffectsManager.PlayError();
            StopCarrying(playCancelSound: false, restoreConsentHint: false);
            ShowTimedHint($"<color={UITheme.HexGold}><b>MOVE VR</b></color>  •  {error}");
        }
    }

    private void UpdateConsentNotification(bool consentNow)
    {
        bool becameActive = consentNow && !_wasConsentActive;
        bool becameInactive = !consentNow && _wasConsentActive;
        _wasConsentActive = consentNow;

        if (becameActive)
        {
            SoundEffectsManager.PlaySendToVR();
            if (!IsCarrying && !Busy())
            {
                ShowConsentReadyBanner();
            }
        }
        else if (becameInactive)
        {
            if (IsCarrying)
                StopCarrying(playCancelSound: false, restoreConsentHint: false);

            if (_ownedHintKind == OwnedHintKind.ConsentReady)
                ClearOwnedHint();
        }
        else if (consentNow && !IsCarrying && !Busy() && _ownedHintKind == OwnedHintKind.None)
        {
            ShowConsentReadyBanner();
        }
        else if (Busy() && _ownedHintKind == OwnedHintKind.ConsentReady)
        {
            // Yield HUD hint cleanly if another PC tool opens
            _ownedHintKind = OwnedHintKind.None;
        }
    }

    private void UpdateTimedHintExpiry(bool consentNow)
    {
        if (_ownedHintKind != OwnedHintKind.TimedMessage) return;
        if (Time.unscaledTimeAsDouble < _hintExpireTime) return;

        if (consentNow && !IsCarrying && !Busy())
            ShowConsentReadyBanner();
        else
            ClearOwnedHint();
    }

    private void ShowConsentReadyBanner()
    {
        ShowOwnedHint(
            OwnedHintKind.ConsentReady,
            $"<color={UITheme.HexGold}><b>PICKUP REQUESTED</b></color>  •  Drag the glowing VR avatar (or press <color={UITheme.HexGold}><b>M</b></color>) to move them");
    }

    private void ShowTimedHint(string text)
    {
        _hintExpireTime = Time.unscaledTimeAsDouble + _errorHintDuration;
        ShowOwnedHint(OwnedHintKind.TimedMessage, text);
    }

    private void ShowOwnedHint(OwnedHintKind kind, string text)
    {
        _ownedHintKind = kind;
        NetworkUI.ShowModeHint(text);
    }

    private void ClearOwnedHint()
    {
        if (_ownedHintKind == OwnedHintKind.None) return;
        _ownedHintKind = OwnedHintKind.None;
        NetworkUI.HideModeHint();
    }

    private VRHostTeleport FindConnectedVRTarget()
    {
        if (NetworkManager == null) return null;

        if (VRHostTeleport.Instance != null &&
            VRHostTeleport.Instance.IsSpawned &&
            VRHostTeleport.Instance.OwnerClientId == NetworkManager.ServerClientId)
        {
            return VRHostTeleport.Instance;
        }

        if (NetworkManager.SpawnManager != null)
        {
            foreach (var netObj in NetworkManager.SpawnManager.SpawnedObjectsList)
            {
                if (netObj == null || netObj.OwnerClientId != NetworkManager.ServerClientId) continue;
                var receiver = netObj.GetComponent<VRHostTeleport>();
                if (receiver != null) return receiver;
            }
        }
        return null;
    }

    private bool IsRayHittingVRAvatar(Ray ray, VRHostTeleport vr)
    {
        Vector3 segA = vr.StandingFloorPosition;
        Vector3 segB = segA + Vector3.up * (vr.StandingHeadHeight + 0.35f);
        float dist = DistanceRayToSegment(ray, segA, segB);
        return dist <= _directGrabRadius;
    }

    private static float DistanceRayToSegment(Ray ray, Vector3 segA, Vector3 segB)
    {
        Vector3 u = ray.direction.normalized;
        Vector3 v = segB - segA;
        Vector3 w0 = ray.origin - segA;

        float a = Vector3.Dot(u, u);
        float b = Vector3.Dot(u, v);
        float c = Vector3.Dot(v, v);
        float d = Vector3.Dot(u, w0);
        float e = Vector3.Dot(v, w0);
        float denom = a * c - b * b;

        float s, t;
        if (denom < 1e-5f)
        {
            // Ray nearly parallel to vertical avatar segment (e.g. straight top-down 90° view)
            t = 0.5f;
            s = Mathf.Max(0f, Vector3.Dot(u, (segA + v * t) - ray.origin));
        }
        else
        {
            s = (b * e - c * d) / denom;
            t = (a * e - b * d) / denom;
            t = Mathf.Clamp01(t);
            s = Mathf.Max(0f, Vector3.Dot(u, (segA + v * t) - ray.origin));
            t = c > 1e-5f ? Mathf.Clamp01(Vector3.Dot(v, (ray.origin + u * s) - segA) / c) : 0f;
            s = Mathf.Max(0f, Vector3.Dot(u, (segA + v * t) - ray.origin));
        }

        Vector3 closestRayPt = ray.origin + u * s;
        Vector3 closestSegPt = segA + v * t;
        return Vector3.Distance(closestRayPt, closestSegPt);
    }

    private bool TryRaycastCarryFloor(Vector2 screenPosition, out Vector3 floorPoint)
    {
        floorPoint = Vector3.zero;
        if (_playerCamera == null) return false;

        Ray ray = _playerCamera.ScreenPointToRay(screenPosition);
        int hitCount = Physics.RaycastNonAlloc(ray, _raycastHits, _maxReach, _mask, QueryTriggerInteraction.Ignore);
        if (hitCount <= 0) return false;

        float floorY = _activeTarget != null ? _activeTarget.transform.position.y : 0f;
        bool found = false;
        float closestDist = float.MaxValue;

        for (int i = 0; i < hitCount; i++)
        {
            RaycastHit hit = _raycastHits[i];
            if (hit.collider == null || hit.transform.IsChildOf(transform))
                continue;

            // Pass through walls, furniture, pins, edit handles, and player avatars to hit the room floor
            if (hit.collider.GetComponentInParent<PaintableWall>() != null) continue;
            if (hit.collider.GetComponentInParent<NetworkGrabbable>() != null) continue;
            if (hit.collider.GetComponentInParent<ScenePinTarget>() != null) continue;
            if (hit.collider.GetComponentInParent<FurnitureControlHandle>() != null) continue;
            if (hit.collider.GetComponentInParent<PlayerLocalSetup>() != null) continue;

            if (Vector3.Dot(hit.normal, Vector3.up) < _minimumFloorNormal) continue;
            if (Mathf.Abs(hit.point.y - floorY) > _floorHeightTolerance) continue;

            if (hit.distance < closestDist)
            {
                closestDist = hit.distance;
                floorPoint = new Vector3(hit.point.x, floorY, hit.point.z);
                found = true;
            }
        }

        return found;
    }

    private Vector3 ClampToHouseBounds(Vector3 point)
    {
        return new Vector3(
            Mathf.Clamp(point.x, _focusBoundsMin.x, _focusBoundsMax.x),
            point.y,
            Mathf.Clamp(point.z, _focusBoundsMin.y, _focusBoundsMax.y));
    }

    private void SyncCarryPreviewToVR()
    {
        if (_activeTarget == null || !_hasCarryFloorPoint) return;

        double now = Time.unscaledTimeAsDouble;
        if (now >= _nextPreviewSyncTime || _carryFloorValid != _lastSyncedValid)
        {
            _nextPreviewSyncTime = now + _previewSyncInterval;
            _lastSyncedValid = _carryFloorValid;
            _activeTarget.SetCarryPreviewFromHost(true, _carryFloorPoint, _carryFloorValid);
        }
    }

    #endregion

    #region 4. Procedural PC Ghost-Carry Visuals

    private void EnsureGhostVisuals()
    {
        if (_ghostVisualsRoot != null) return;

        _ghostVisualsRoot = new GameObject("PCVRCarryGhostVisuals");
        _ghostBodyMaterial = CreateTransparentUnlitMaterial(ValidGhostColor, renderQueue: 3200);
        _arcMaterial = CreateTransparentUnlitMaterial(ValidLineColor, renderQueue: 3200);
        _ringMaterial = CreateTransparentUnlitMaterial(ValidLineColor, renderQueue: 3200);

        // Translucent stylized holographic ghost pawn (torso capsule + head sphere, no colliders)
        var pawnObj = new GameObject("GhostPawn");
        pawnObj.transform.SetParent(_ghostVisualsRoot.transform, false);
        _ghostPawnRoot = pawnObj.transform;

        var body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        body.name = "GhostBody";
        Destroy(body.GetComponent<Collider>());
        body.transform.SetParent(_ghostPawnRoot, false);
        body.transform.localPosition = new Vector3(0f, 0.55f, 0f);
        body.transform.localScale = new Vector3(0.46f, 0.52f, 0.46f);
        ConfigureMeshRenderer(body.GetComponent<MeshRenderer>(), _ghostBodyMaterial);

        var head = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        head.name = "GhostHead";
        Destroy(head.GetComponent<Collider>());
        head.transform.SetParent(_ghostPawnRoot, false);
        head.transform.localPosition = new Vector3(0f, 1.32f, 0f);
        head.transform.localScale = new Vector3(0.32f, 0.32f, 0.32f);
        ConfigureMeshRenderer(head.GetComponent<MeshRenderer>(), _ghostBodyMaterial);

        _carryArcLine = CreateLineRenderer("PCCarryArc", _ghostVisualsRoot.transform, _arcMaterial, 0.045f, 24, loop: false);
        _dropTetherLine = CreateLineRenderer("PCDropTether", _ghostVisualsRoot.transform, _ringMaterial, 0.028f, 2, loop: false);
        _landingRingLine = CreateLineRenderer("PCLandingRing", _ghostVisualsRoot.transform, _ringMaterial, 0.045f, 48, loop: true);
    }

    private void UpdateGhostVisuals()
    {
        if (!_hasCarryFloorPoint || _activeTarget == null)
        {
            HideGhostVisuals();
            return;
        }

        EnsureGhostVisuals();
        if (!_ghostVisualsRoot.activeSelf)
            _ghostVisualsRoot.SetActive(true);

        float lerpT = 1f - Mathf.Exp(-_ghostFollowSpeed * Time.unscaledDeltaTime);
        _smoothedGhostFloorPoint = Vector3.Lerp(_smoothedGhostFloorPoint, _carryFloorPoint, lerpT);

        float bob = Mathf.Sin(Time.unscaledTime * 4.5f) * 0.08f;
        Vector3 ghostPos = _smoothedGhostFloorPoint + Vector3.up * (_ghostHoverHeight + bob);
        _ghostPawnRoot.position = ghostPos;

        Color ghostCol = _carryFloorValid ? ValidGhostColor : InvalidGhostColor;
        Color lineCol = _carryFloorValid ? ValidLineColor : InvalidLineColor;
        SetMaterialColor(_ghostBodyMaterial, ghostCol);
        SetMaterialColor(_arcMaterial, lineCol);
        SetMaterialColor(_ringMaterial, lineCol);

        // Smooth parabolic carry arc from VR's standing position over walls to the lifted ghost
        Vector3 origin = _activeTarget.StandingFloorPosition + Vector3.up * 0.25f;
        Vector3 arcEnd = ghostPos + Vector3.up * 0.35f;
        float horizDist = Vector2.Distance(new Vector2(origin.x, origin.z), new Vector2(arcEnd.x, arcEnd.z));
        float arcLift = Mathf.Clamp(1.1f + horizDist * 0.14f, 1.1f, 2.8f);
        UpdateParabolicArc(_carryArcLine, origin, arcEnd, arcLift);

        // Vertical drop tether straight down from lifted ghost to landing ring center
        _dropTetherLine.SetPosition(0, ghostPos);
        _dropTetherLine.SetPosition(1, _smoothedGhostFloorPoint + Vector3.up * 0.04f);

        // Pulsing floor landing ring
        float pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 6f);
        float ringRadius = Mathf.Lerp(0.34f, 0.41f, pulse);
        UpdateRingPoints(_landingRingLine, _smoothedGhostFloorPoint + Vector3.up * 0.04f, ringRadius);
    }

    private void HideGhostVisuals()
    {
        if (_ghostVisualsRoot != null && _ghostVisualsRoot.activeSelf)
            _ghostVisualsRoot.SetActive(false);
    }

    private void CleanupGhostVisuals()
    {
        if (_ghostVisualsRoot != null)
        {
            Destroy(_ghostVisualsRoot);
            _ghostVisualsRoot = null;
        }
        if (_ghostBodyMaterial != null) { Destroy(_ghostBodyMaterial); _ghostBodyMaterial = null; }
        if (_arcMaterial != null) { Destroy(_arcMaterial); _arcMaterial = null; }
        if (_ringMaterial != null) { Destroy(_ringMaterial); _ringMaterial = null; }
    }

    private static void ConfigureMeshRenderer(MeshRenderer mr, Material mat)
    {
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;
    }

    private static LineRenderer CreateLineRenderer(string name, Transform parent, Material mat, float width, int segments, bool loop)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.useWorldSpace = true;
        lr.loop = loop;
        lr.positionCount = segments;
        lr.startWidth = width;
        lr.endWidth = width;
        lr.sharedMaterial = mat;
        lr.shadowCastingMode = ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.numCapVertices = 4;
        lr.numCornerVertices = 2;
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

    #endregion

    #region 5. Cleanup & Despawn

    private void OnApplicationFocus(bool focused)
    {
        if (!focused && IsLocalPC && IsCarrying)
            StopCarrying(playCancelSound: false);
    }

    private void OnDisable()
    {
        StopCarrying(playCancelSound: false, restoreConsentHint: false);
        ClearOwnedHint();
        _mouseHeld = false;
        _wasConsentActive = false;
        RestoreGrab();
        _toggle?.Disable();
        _click?.Disable();
        _pointer?.Disable();
        _cancel?.Disable();
    }

    public override void OnNetworkDespawn()
    {
        StopCarrying(playCancelSound: false, restoreConsentHint: false);
        ClearOwnedHint();
        _mouseHeld = false;
        _wasConsentActive = false;
        RestoreGrab();
        CleanupGhostVisuals();
        _toggle?.Disable();
        _click?.Disable();
        _pointer?.Disable();
        _cancel?.Disable();
    }

    public override void OnDestroy()
    {
        CleanupGhostVisuals();
        _toggle?.Dispose();
        _click?.Dispose();
        _pointer?.Dispose();
        _cancel?.Dispose();
        base.OnDestroy();
    }

    #endregion
}