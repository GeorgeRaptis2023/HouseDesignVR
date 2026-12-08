using UnityEngine;

[RequireComponent(typeof(Unity.Netcode.NetworkObject))]
public class ScenePinTool : Unity.Netcode.NetworkBehaviour
{
    [Header("Player references")]
    [SerializeField] private Camera _playerCamera;
    [SerializeField] private PCObjectGrabber _pcGrabber;
    [SerializeField] private PCSceneNoteTool _noteTool;
    [SerializeField] private VRWallPainter _wallPainter;
    [SerializeField] private UnityEngine.XR.Interaction.Toolkit.Interactors.NearFarInteractor _rightInteractor;
    [SerializeField] private UnityEngine.XR.Interaction.Toolkit.Interactors.XRRayInteractor _teleportInteractor;
    [SerializeField] private GameObject _pinPrefab;
    [SerializeField] private TMPro.TMP_FontAsset _hintFont;
    private UnityEngine.InputSystem.InputAction _pcArm, _vrArm, _click, _trigger, _pointer, _cancel;
    private bool _armPending;
    private int _pendingFrame = -1;
    private bool _mouseHeld;
    private bool _grabSuppressed, _grabWasEnabled, _paintSuppressed, _paintWasEnabled;
    private int _restoreFrame;
    private CursorLockMode _previousCursorLock;
    private bool _previousCursorVisible;
    private GameObject _preview, _hintRoot;
    private TMPro.TextMeshProUGUI _hint;
    private int _pcMask;
    private bool IsPC => OwnerClientId == Unity.Netcode.NetworkManager.ServerClientId;
    public bool IsPlacing { get; private set; }
    public static bool PCPlacementActive { get; private set; }

    private void Awake()
    {
        _pcArm = new UnityEngine.InputSystem.InputAction("Toggle PC pin", UnityEngine.InputSystem.InputActionType.Button, "<Keyboard>/p");
        _vrArm = new UnityEngine.InputSystem.InputAction("Toggle VR pin", UnityEngine.InputSystem.InputActionType.Button, "<XRController>{RightHand}/secondaryButton");
        _click = new UnityEngine.InputSystem.InputAction("Place PC pin", UnityEngine.InputSystem.InputActionType.Button, "<Mouse>/leftButton");
        _trigger = new UnityEngine.InputSystem.InputAction("Place VR pin", UnityEngine.InputSystem.InputActionType.Button, "<XRController>{RightHand}/{TriggerButton}");
        _pointer = new UnityEngine.InputSystem.InputAction("Pin pointer", UnityEngine.InputSystem.InputActionType.Value, "<Mouse>/position");
        _cancel = new UnityEngine.InputSystem.InputAction("Cancel pin", UnityEngine.InputSystem.InputActionType.Button, "<Keyboard>/escape");
        _pcArm.performed += OnArm; _vrArm.performed += OnArm;
        _click.performed += OnPlace; _trigger.performed += OnPlace;
        _click.canceled += OnMouseReleased; _cancel.performed += OnCancel;
        int hidden = LayerMask.NameToLayer("PCInvisible");
        _pcMask = hidden < 0 ? ~0 : ~(1 << hidden);
    }
    public override void OnNetworkSpawn() { if (IsOwner && isActiveAndEnabled) EnableInput(); }
    private void OnEnable() { if (IsSpawned && IsOwner && _pcArm != null) EnableInput(); }
    private void EnableInput()
    {
        if (IsPC) { _pcArm.Enable(); _click.Enable(); _pointer.Enable(); }
        else { _vrArm.Enable(); _trigger.Enable(); }
        _cancel.Enable();
        if (_preview == null && _pinPrefab != null) { _preview = Instantiate(_pinPrefab); _preview.name = "LocalPinPreview"; _preview.SetActive(false); }
        if (IsPC && _hintRoot == null && _hintFont != null)
        {
            _hintRoot = new GameObject("PCPinHint", typeof(RectTransform), typeof(Canvas), typeof(UnityEngine.UI.CanvasScaler));
            _hintRoot.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = _hintRoot.GetComponent<UnityEngine.UI.CanvasScaler>();
            scaler.uiScaleMode = UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920,1080); scaler.matchWidthOrHeight = 0.5f;
            var label = new GameObject("PinHint", typeof(RectTransform)); label.transform.SetParent(_hintRoot.transform, false);
            _hint = label.AddComponent<TMPro.TextMeshProUGUI>(); _hint.font = _hintFont; _hint.fontSize = 18;
            _hint.enableAutoSizing = false; _hint.color = new Color(0.08f,0.12f,0.18f); _hint.raycastTarget = false;
            _hint.alignment = TMPro.TextAlignmentOptions.Center; _hint.text = "Click to pin or use Esc";
            var rect = _hint.rectTransform; rect.anchorMin = rect.anchorMax = new Vector2(0.5f,1);
            rect.pivot = new Vector2(0.5f,1); rect.anchoredPosition = new Vector2(0,-20); rect.sizeDelta = new Vector2(620,40);
            _hintRoot.SetActive(false);
        }
    }
    private void OnArm(UnityEngine.InputSystem.InputAction.CallbackContext context) { _armPending = true; }
    private void OnPlace(UnityEngine.InputSystem.InputAction.CallbackContext context)
    {
        if (IsPC) _mouseHeld = true;
        if (IsPlacing) _pendingFrame = Time.frameCount;
    }
    private void OnMouseReleased(UnityEngine.InputSystem.InputAction.CallbackContext context) { _mouseHeld = false; }
    private void OnCancel(UnityEngine.InputSystem.InputAction.CallbackContext context) { if (IsPlacing) StopPlacement(); }
    private bool PCTextBusy()
    {
        if (FurnitureHandleInteractor.PCEditingActive || PCFurnitureMenu.IsOpen || PCVRRelocator.PCPlacementActive) return true;
        if (_noteTool != null && _noteTool.Mode != PCSceneNoteTool.ToolMode.Idle) return true;
        var system = UnityEngine.EventSystems.EventSystem.current;
        return system != null && system.currentSelectedGameObject != null &&
            system.currentSelectedGameObject.GetComponent<TMPro.TMP_InputField>() != null;
    }
    private bool IsBlocked()
    {
        if (IsPC) return _playerCamera == null || !_playerCamera.isActiveAndEnabled || PCTextBusy() ||
            (UnityEngine.EventSystems.EventSystem.current != null && UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject());
        if (_rightInteractor == null || !_rightInteractor.isActiveAndEnabled || _rightInteractor.hasSelection) return true;
        if (_teleportInteractor != null && _teleportInteractor.isActiveAndEnabled) return true;
        return _rightInteractor.TryGetCurrentUIRaycastResult(out var hit) && hit.gameObject != null;
    }
    private void StartPlacement()
    {
        if (SharedScenePins.Instance == null || !SharedScenePins.Instance.IsSpawned || (IsPC && PCTextBusy())) return;
        if (!IsPC && IsBlocked()) return;
        IsPlacing = true;
        if (IsPC)
        {
            _previousCursorLock = Cursor.lockState;
            _previousCursorVisible = Cursor.visible;
            PCPlacementActive = true;
            if (_pcGrabber != null && !_grabSuppressed){ _grabWasEnabled = _pcGrabber.enabled; _grabSuppressed = true; _pcGrabber.enabled = false; }
            if (_hintRoot != null) _hintRoot.SetActive(true);
        }
        else if (_wallPainter != null && !_paintSuppressed)
        {
            _paintWasEnabled = _wallPainter.enabled; _paintSuppressed = true; _wallPainter.enabled = false;
        }
    }
    private void StopPlacement()
    {
        if (IsPlacing && IsPC) { Cursor.lockState = _previousCursorLock; Cursor.visible = _previousCursorVisible; }
        IsPlacing = false; _pendingFrame = -1; _armPending = false; _restoreFrame = Time.frameCount + 1;
        if (IsPC) PCPlacementActive = _grabSuppressed;
        if (_preview != null) _preview.SetActive(false);
        if (_hintRoot != null) _hintRoot.SetActive(false);
    }
    private void RestoreInteractions()
    {
        if (_grabSuppressed && !_mouseHeld)
        {
            if (_pcGrabber != null) _pcGrabber.enabled = _grabWasEnabled;
            _grabSuppressed = false;
            if (IsPC && !IsPlacing) PCPlacementActive = false;
        }
        if (_paintSuppressed)
        {
            if (_wallPainter != null) _wallPainter.enabled = _paintWasEnabled;
            _paintSuppressed = false;
        }
    }
    private void LateUpdate()
    {
        if (!IsSpawned || !IsOwner) return;
        if (!IsPlacing && Time.frameCount >= _restoreFrame) RestoreInteractions();
        if (_armPending)
        {
            _armPending = false;
            if (IsPlacing) StopPlacement(); else StartPlacement();
        }
        if (!IsPlacing) return;
        if (IsPC) { Cursor.lockState = CursorLockMode.None; Cursor.visible = true; }
        bool blocked = IsBlocked();
        if (_pendingFrame == Time.frameCount && blocked) _pendingFrame = -1;
        var state = SharedScenePins.Instance;
        bool valid = false;
        Ray ray = new Ray();
        RaycastHit surface = new RaycastHit();
        if (!blocked && state != null && state.IsSpawned)
        {
            if (IsPC) ray = _playerCamera.ScreenPointToRay(_pointer.ReadValue<Vector2>());
            else
            {
                var origin = _rightInteractor.curveOrigin != null ? _rightInteractor.curveOrigin : _rightInteractor.transform;
                ray = new Ray(origin.position, origin.forward);
            }
            valid = Physics.Raycast(ray, out surface, IsPC ? state.PCReach : state.VRReach, IsPC ? _pcMask : ~0, QueryTriggerInteraction.Ignore);
        }
        if (_preview != null)
        {
            _preview.SetActive(valid);
            if (valid) _preview.transform.SetPositionAndRotation(surface.point + surface.normal * 0.03f, Quaternion.FromToRotation(Vector3.up, surface.normal));
        }
        if (_pendingFrame < 0 || Time.frameCount <= _pendingFrame) return;
        _pendingFrame = -1;
        if (valid) { state.RequestPin(ray); StopPlacement(); }
    }
    private void OnDisable()
    {
        StopPlacement(); _mouseHeld = false; RestoreInteractions();
        _pcArm?.Disable(); _vrArm?.Disable(); _click?.Disable(); _trigger?.Disable(); _pointer?.Disable(); _cancel?.Disable();
    }
    public override void OnNetworkDespawn()
    {
        StopPlacement(); _mouseHeld = false; RestoreInteractions();
        _pcArm.Disable(); _vrArm.Disable(); _click.Disable(); _trigger.Disable(); _pointer.Disable(); _cancel.Disable();
        if (_preview != null) Destroy(_preview); if (_hintRoot != null) Destroy(_hintRoot);
        _preview = _hintRoot = null;
    }
    public override void OnDestroy()
    {
        if (_preview != null) Destroy(_preview); if (_hintRoot != null) Destroy(_hintRoot);
        _pcArm?.Dispose(); _vrArm?.Dispose(); _click?.Dispose(); _trigger?.Dispose(); _pointer?.Dispose(); _cancel?.Dispose();
        base.OnDestroy();
    }
}
