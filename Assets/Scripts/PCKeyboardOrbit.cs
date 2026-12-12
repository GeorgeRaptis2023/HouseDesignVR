using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

[RequireComponent(typeof(Unity.Netcode.NetworkObject))]
public class PCKeyboardOrbit : Unity.Netcode.NetworkBehaviour
{
    [Header("Orbit")]
    [SerializeField] private Vector3 _orbitCenter = Vector3.zero;
    [SerializeField] private float _degreesPerSecond = 45f;
    [SerializeField] private Camera _playerCamera;
    [SerializeField] private PCSceneNoteTool _noteTool;

    [Header("Pitch (Up / Down Orbit)")]
    [SerializeField, Tooltip("When enabled, the spawned camera pitch is used as both the default angle and the minimum pitch limit (no jump on spawn).")]
    private bool _useSpawnAngleAsMinimum = true;
    [SerializeField, Range(10f, 90f)] private float _minPitchDegrees = 60f;
    [SerializeField, Range(10f, 90f)] private float _maxPitchDegrees = 90f;
    [SerializeField] private float _pitchDegreesPerSecond = 45f;

    [Header("Zoom (Scroll Wheel)")]
    [SerializeField] private float _minZoomDistance = 4f;
    [SerializeField] private float _maxZoomDistance = 24f;
    [SerializeField] private float _zoomStep = 1.5f;

    [Header("Floor Focus (Right-Click)")]
    [SerializeField, Tooltip("Minimum (X, Z) world coordinates allowed for the focus point inside the room floor.")]
    private Vector2 _focusBoundsMin = new Vector2(-7.5f, -7.5f);
    [SerializeField, Tooltip("Maximum (X, Z) world coordinates allowed for the focus point inside the room floor.")]
    private Vector2 _focusBoundsMax = new Vector2(7.5f, 7.5f);
    [SerializeField] private float _maxRaycastDistance = 200f;
    [SerializeField] private float _minimumFloorNormal = 0.9f;
    [SerializeField] private float _floorHeightTolerance = 0.15f;
    [SerializeField, Tooltip("When enabled, right-clicking on walls also checks for the room floor behind them.")]
    private bool _allowClickThroughWalls = true;

    [Header("Smoothing")]
    [SerializeField] private float _focusSmoothTime = 0.14f;
    [SerializeField] private float _zoomSmoothTime = 0.12f;
    [SerializeField] private float _yawSmoothTime = 0.08f;
    [SerializeField] private float _pitchSmoothTime = 0.08f;

    private InputAction _left;
    private InputAction _right;
    private InputAction _up;
    private InputAction _down;
    private InputAction _reset;
    private InputAction _rightClick;
    private InputAction _pointer;
    private InputAction _scroll;

    private bool _leftHeld;
    private bool _rightHeld;
    private bool _upHeld;
    private bool _downHeld;

    private bool _resetPending;
    private bool _rightClickPending;
    private Vector2 _rightClickScreenPos;

    private Vector3 _defaultOrbitCenter;
    private float _defaultDistance;
    private float _defaultYaw;
    private float _defaultPitch;
    private float _effectiveMinPitch;

    private Vector3 _currentOrbitCenter;
    private Vector3 _targetOrbitCenter;
    private Vector3 _focusVelocity;

    private float _currentDistance;
    private float _targetDistance;
    private float _zoomVelocity;

    private float _currentYaw;
    private float _targetYaw;
    private float _yawVelocity;

    private float _currentPitch;
    private float _targetPitch;
    private float _pitchVelocity;

    private int _clickRaycastMask;
    private readonly RaycastHit[] _raycastHits = new RaycastHit[32];
    private bool _isInitialized;

    private bool IsLocalPC => IsSpawned && IsOwner && OwnerClientId == Unity.Netcode.NetworkManager.ServerClientId;

    private void OnValidate()
    {
        _minPitchDegrees = Mathf.Clamp(_minPitchDegrees, 10f, 90f);
        _maxPitchDegrees = Mathf.Clamp(_maxPitchDegrees, _minPitchDegrees, 90f);
        _minZoomDistance = Mathf.Max(0.5f, _minZoomDistance);
        _maxZoomDistance = Mathf.Max(_minZoomDistance, _maxZoomDistance);
        _focusSmoothTime = Mathf.Max(0f, _focusSmoothTime);
        _zoomSmoothTime = Mathf.Max(0f, _zoomSmoothTime);
        _yawSmoothTime = Mathf.Max(0f, _yawSmoothTime);
        _pitchSmoothTime = Mathf.Max(0f, _pitchSmoothTime);

        if (_focusBoundsMax.x < _focusBoundsMin.x) _focusBoundsMax.x = _focusBoundsMin.x;
        if (_focusBoundsMax.y < _focusBoundsMin.y) _focusBoundsMax.y = _focusBoundsMin.y;
    }

    private void Awake()
    {
        if (_playerCamera == null)
            _playerCamera = GetComponentInChildren<Camera>();

        _clickRaycastMask = BuildClickRaycastMask();

        _left = new InputAction("Orbit left", InputActionType.Button, "<Keyboard>/leftArrow");
        _right = new InputAction("Orbit right", InputActionType.Button, "<Keyboard>/rightArrow");
        _up = new InputAction("Orbit up", InputActionType.Button, "<Keyboard>/upArrow");
        _down = new InputAction("Orbit down", InputActionType.Button, "<Keyboard>/downArrow");
        _reset = new InputAction("Reset camera view", InputActionType.Button, "<Keyboard>/r");
        _rightClick = new InputAction("Recenter camera on floor", InputActionType.Button, "<Mouse>/rightButton");
        _pointer = new InputAction("Camera pointer", InputActionType.Value, "<Mouse>/position");
        _scroll = new InputAction("Zoom camera", InputActionType.Value, "<Mouse>/scroll");

        _left.performed += OnLeftPressed;
        _left.canceled += OnLeftReleased;
        _right.performed += OnRightPressed;
        _right.canceled += OnRightReleased;
        _up.performed += OnUpPressed;
        _up.canceled += OnUpReleased;
        _down.performed += OnDownPressed;
        _down.canceled += OnDownReleased;
        _reset.performed += OnResetPressed;
        _rightClick.performed += OnRightClickPressed;
    }

    public override void OnNetworkSpawn()
    {
        if (!IsLocalPC || !isActiveAndEnabled) return;
        CaptureDefaultPoseFromSpawn();
        EnableInputs();
    }

    private void OnEnable()
    {
        if (!IsLocalPC || _left == null) return;
        if (!_isInitialized)
            CaptureDefaultPoseFromSpawn();
        EnableInputs();
    }

    private void OnLeftPressed(InputAction.CallbackContext context) { _leftHeld = true; }
    private void OnLeftReleased(InputAction.CallbackContext context) { _leftHeld = false; }
    private void OnRightPressed(InputAction.CallbackContext context) { _rightHeld = true; }
    private void OnRightReleased(InputAction.CallbackContext context) { _rightHeld = false; }
    private void OnUpPressed(InputAction.CallbackContext context) { _upHeld = true; }
    private void OnUpReleased(InputAction.CallbackContext context) { _upHeld = false; }
    private void OnDownPressed(InputAction.CallbackContext context) { _downHeld = true; }
    private void OnDownReleased(InputAction.CallbackContext context) { _downHeld = false; }
    private void OnResetPressed(InputAction.CallbackContext context) { _resetPending = true; }

    private void OnRightClickPressed(InputAction.CallbackContext context)
    {
        _rightClickScreenPos = _pointer != null ? _pointer.ReadValue<Vector2>() : Vector2.zero;
        _rightClickPending = true;
    }

    /// <summary>
    /// Smoothly returns the camera to its default centered view, angle, and zoom distance.
    /// </summary>
    public void ResetToDefaultView()
    {
        if (!_isInitialized) return;

        _targetOrbitCenter = _defaultOrbitCenter;
        _targetYaw = _defaultYaw;
        _targetPitch = _defaultPitch;
        _targetDistance = _defaultDistance;
    }

    private void Update()
    {
        if (!IsLocalPC || _playerCamera == null || !_playerCamera.isActiveAndEnabled)
        {
            ClearPendingOneShots();
            return;
        }

        if (!_isInitialized)
            CaptureDefaultPoseFromSpawn();

        if (IsInputBlocked())
        {
            ClearPendingOneShots();
            return;
        }

        if (_resetPending)
        {
            _resetPending = false;
            _rightClickPending = false;
            ResetToDefaultView();
            return;
        }

        // Left / Right orbit (same direction as original RotateAround)
        float yawDirection = (_rightHeld ? 1f : 0f) - (_leftHeld ? 1f : 0f);
        if (yawDirection != 0f)
        {
            _targetYaw += yawDirection * _degreesPerSecond * Time.deltaTime;
        }

        // Up / Down pitch orbit clamped between default lower angle and 90 degrees (straight overhead)
        float pitchDirection = (_upHeld ? 1f : 0f) - (_downHeld ? 1f : 0f);
        if (pitchDirection != 0f)
        {
            _targetPitch = Mathf.Clamp(
                _targetPitch + pitchDirection * _pitchDegreesPerSecond * Time.deltaTime,
                _effectiveMinPitch,
                _maxPitchDegrees);
        }

        bool overUI = IsPointerOverUI();

        // Scroll wheel zoom
        if (!overUI && _scroll != null)
        {
            float scrollY = _scroll.ReadValue<Vector2>().y;
            if (Mathf.Abs(scrollY) > 0.001f)
            {
                float notches = Mathf.Abs(scrollY) > 10f ? scrollY / 120f : scrollY;
                _targetDistance = Mathf.Clamp(_targetDistance - notches * _zoomStep, _minZoomDistance, _maxZoomDistance);
            }
        }

        // Single right-click on room floor: translate focus point and camera together
        if (_rightClickPending)
        {
            _rightClickPending = false;
            if (!overUI)
            {
                TryRecenterOnFloor(_rightClickScreenPos);
            }
        }
    }

    private void LateUpdate()
    {
        if (!IsLocalPC || !_isInitialized || _playerCamera == null || !_playerCamera.isActiveAndEnabled)
            return;

        _currentOrbitCenter = SmoothDampVector(_currentOrbitCenter, _targetOrbitCenter, ref _focusVelocity, _focusSmoothTime);
        _currentDistance = SmoothDampScalar(_currentDistance, _targetDistance, ref _zoomVelocity, _zoomSmoothTime);
        _currentYaw = SmoothDampAngle(_currentYaw, _targetYaw, ref _yawVelocity, _yawSmoothTime);
        _currentPitch = SmoothDampScalar(_currentPitch, _targetPitch, ref _pitchVelocity, _pitchSmoothTime);

        ApplyRigPose();
    }

    private void CaptureDefaultPoseFromSpawn()
    {
        if (_playerCamera == null) return;

        _defaultOrbitCenter = _orbitCenter;
        Vector3 initialOffset = _playerCamera.transform.position - _defaultOrbitCenter;

        float rawDistance = initialOffset.magnitude;
        _defaultDistance = rawDistance > 0.01f
            ? Mathf.Clamp(rawDistance, _minZoomDistance, _maxZoomDistance)
            : Mathf.Clamp(14.72f, _minZoomDistance, _maxZoomDistance);

        float horizontalDistance = new Vector2(initialOffset.x, initialOffset.z).magnitude;
        float spawnPitch = horizontalDistance > 0.001f || Mathf.Abs(initialOffset.y) > 0.001f
            ? Mathf.Atan2(initialOffset.y, horizontalDistance) * Mathf.Rad2Deg
            : _minPitchDegrees;

        _effectiveMinPitch = _useSpawnAngleAsMinimum
            ? Mathf.Clamp(spawnPitch, 10f, _maxPitchDegrees)
            : Mathf.Clamp(_minPitchDegrees, 10f, _maxPitchDegrees);

        _defaultPitch = Mathf.Clamp(spawnPitch, _effectiveMinPitch, _maxPitchDegrees);
        _defaultYaw = horizontalDistance > 0.001f
            ? Mathf.Atan2(-initialOffset.x, -initialOffset.z) * Mathf.Rad2Deg
            : 0f;

        _currentOrbitCenter = _targetOrbitCenter = _defaultOrbitCenter;
        _currentDistance = _targetDistance = _defaultDistance;
        _currentYaw = _targetYaw = _defaultYaw;
        _currentPitch = _targetPitch = _defaultPitch;

        _focusVelocity = Vector3.zero;
        _zoomVelocity = 0f;
        _yawVelocity = 0f;
        _pitchVelocity = 0f;

        _isInitialized = true;
        ApplyRigPose();
    }

    private void TryRecenterOnFloor(Vector2 screenPosition)
    {
        if (_playerCamera == null) return;

        Ray ray = _playerCamera.ScreenPointToRay(screenPosition);
        int hitCount = Physics.RaycastNonAlloc(
            ray,
            _raycastHits,
            _maxRaycastDistance,
            _clickRaycastMask,
            QueryTriggerInteraction.Ignore);

        if (hitCount <= 0) return;

        bool foundFloor = false;
        RaycastHit closestFloorHit = default;
        float closestFloorDistance = float.MaxValue;
        float closestWallDistance = float.MaxValue;

        for (int i = 0; i < hitCount; i++)
        {
            RaycastHit candidate = _raycastHits[i];
            if (candidate.collider == null || candidate.transform.IsChildOf(transform))
                continue;

            if (!_allowClickThroughWalls && candidate.collider.GetComponentInParent<PaintableWall>() != null)
            {
                if (candidate.distance < closestWallDistance)
                    closestWallDistance = candidate.distance;
                continue;
            }

            if (IsRoomFloorHit(candidate) && candidate.distance < closestFloorDistance)
            {
                closestFloorDistance = candidate.distance;
                closestFloorHit = candidate;
                foundFloor = true;
            }
        }

        if (!foundFloor || closestFloorDistance >= closestWallDistance) return;

        _targetOrbitCenter = ClampFocusPoint(closestFloorHit.point);
    }

    private bool IsRoomFloorHit(RaycastHit hit)
    {
        Collider col = hit.collider;
        if (col == null) return false;

        // Ignore walls, furniture/grabbables, pins, edit handles, and player avatars
        if (col.GetComponentInParent<PaintableWall>() != null) return false;
        if (col.GetComponentInParent<NetworkGrabbable>() != null) return false;
        if (col.GetComponentInParent<ScenePinTarget>() != null) return false;
        if (col.GetComponentInParent<FurnitureControlHandle>() != null) return false;
        if (col.GetComponentInParent<PlayerLocalSetup>() != null) return false;

        // Must be a flat upward-facing surface at room floor elevation
        if (Vector3.Dot(hit.normal, Vector3.up) < _minimumFloorNormal) return false;
        if (Mathf.Abs(hit.point.y - _defaultOrbitCenter.y) > _floorHeightTolerance) return false;

        return true;
    }

    private Vector3 ClampFocusPoint(Vector3 point)
    {
        return new Vector3(
            Mathf.Clamp(point.x, _focusBoundsMin.x, _focusBoundsMax.x),
            _defaultOrbitCenter.y,
            Mathf.Clamp(point.z, _focusBoundsMin.y, _focusBoundsMax.y));
    }

    private void ApplyRigPose()
    {
        // Pure offset from _currentOrbitCenter: shifting focus translates both focus and camera
        // by the exact same world displacement without rotating the camera toward the new spot.
        Quaternion rootRotation = Quaternion.Euler(0f, _currentYaw, 0f);
        Quaternion pitchRotation = Quaternion.Euler(_currentPitch, 0f, 0f);
        Quaternion fullOrbitRotation = rootRotation * pitchRotation;

        Vector3 desiredCameraWorldPos = _currentOrbitCenter + fullOrbitRotation * (Vector3.back * _currentDistance);
        Vector3 cameraLocalOffset = _playerCamera.transform.localPosition;

        transform.SetPositionAndRotation(desiredCameraWorldPos - (rootRotation * cameraLocalOffset), rootRotation);
        _playerCamera.transform.localRotation = pitchRotation;
    }

    private bool IsInputBlocked()
    {
        if (PCFurnitureMenu.IsOpen || PCPinPopover.IsOpen) return true;
        if (_noteTool != null && _noteTool.Mode == PCSceneNoteTool.ToolMode.Editing) return true;

        var system = EventSystem.current;
        if (system != null && system.currentSelectedGameObject != null &&
            system.currentSelectedGameObject.GetComponent<TMPro.TMP_InputField>() != null)
        {
            return true;
        }

        return false;
    }

    private static bool IsPointerOverUI()
    {
        return EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
    }

    private static int BuildClickRaycastMask()
    {
        int exclude = 0;

        int pcInvisibleLayer = LayerMask.NameToLayer("PCInvisible");
        if (pcInvisibleLayer >= 0) exclude |= 1 << pcInvisibleLayer;

        int ignoreRaycastLayer = LayerMask.NameToLayer("Ignore Raycast");
        if (ignoreRaycastLayer >= 0) exclude |= 1 << ignoreRaycastLayer;

        int uiLayer = LayerMask.NameToLayer("UI");
        if (uiLayer >= 0) exclude |= 1 << uiLayer;

        return ~exclude;
    }

    private static Vector3 SmoothDampVector(Vector3 current, Vector3 target, ref Vector3 velocity, float smoothTime)
    {
        if (smoothTime <= 0.0001f)
        {
            velocity = Vector3.zero;
            return target;
        }
        return Vector3.SmoothDamp(current, target, ref velocity, smoothTime);
    }

    private static float SmoothDampScalar(float current, float target, ref float velocity, float smoothTime)
    {
        if (smoothTime <= 0.0001f)
        {
            velocity = 0f;
            return target;
        }
        return Mathf.SmoothDamp(current, target, ref velocity, smoothTime);
    }

    private static float SmoothDampAngle(float current, float target, ref float velocity, float smoothTime)
    {
        if (smoothTime <= 0.0001f)
        {
            velocity = 0f;
            return target;
        }
        return Mathf.SmoothDampAngle(current, target, ref velocity, smoothTime);
    }

    private void EnableInputs()
    {
        _left?.Enable();
        _right?.Enable();
        _up?.Enable();
        _down?.Enable();
        _reset?.Enable();
        _rightClick?.Enable();
        _pointer?.Enable();
        _scroll?.Enable();
    }

    private void DisableInputs()
    {
        _leftHeld = _rightHeld = _upHeld = _downHeld = false;
        ClearPendingOneShots();

        _left?.Disable();
        _right?.Disable();
        _up?.Disable();
        _down?.Disable();
        _reset?.Disable();
        _rightClick?.Disable();
        _pointer?.Disable();
        _scroll?.Disable();
    }

    private void ClearPendingOneShots()
    {
        _resetPending = false;
        _rightClickPending = false;
    }

    private void OnDisable()
    {
        DisableInputs();
    }

    public override void OnNetworkDespawn()
    {
        DisableInputs();
        _isInitialized = false;
    }

    public override void OnDestroy()
    {
        _left?.Dispose();
        _right?.Dispose();
        _up?.Dispose();
        _down?.Dispose();
        _reset?.Dispose();
        _rightClick?.Dispose();
        _pointer?.Dispose();
        _scroll?.Dispose();
        base.OnDestroy();
    }

    private void OnDrawGizmosSelected()
    {
        float y = _isInitialized ? _defaultOrbitCenter.y : _orbitCenter.y;
        Vector3 center = new Vector3(
            (_focusBoundsMin.x + _focusBoundsMax.x) * 0.5f,
            y,
            (_focusBoundsMin.y + _focusBoundsMax.y) * 0.5f);
        Vector3 size = new Vector3(
            _focusBoundsMax.x - _focusBoundsMin.x,
            0.05f,
            _focusBoundsMax.y - _focusBoundsMin.y);

        Gizmos.color = new Color(0.2f, 0.8f, 1f, 0.7f);
        Gizmos.DrawWireCube(center, size);

        Gizmos.color = Color.yellow;
        Gizmos.DrawSphere(_isInitialized ? _currentOrbitCenter : _orbitCenter, 0.25f);
    }
}
