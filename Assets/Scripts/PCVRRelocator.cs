using UnityEngine;

[RequireComponent(typeof(Unity.Netcode.NetworkObject))]
public class PCVRRelocator : Unity.Netcode.NetworkBehaviour
{
    [SerializeField] private Camera _playerCamera;
    [SerializeField] private PCObjectGrabber _grabber;
    [SerializeField] private PCSceneNoteTool _noteTool;
    [SerializeField] private TMPro.TMP_FontAsset _hintFont;
    [SerializeField] private float _maxReach = 40f;
    [SerializeField] private float _minimumFloorNormal = 0.75f;
    private UnityEngine.InputSystem.InputAction _toggle, _click, _pointer, _cancel;
    private bool _togglePending, _choosing, _mouseHeld, _grabSuppressed, _grabWasEnabled;
    private int _clickFrame = -1;
    private Vector2 _clickPosition;
    private CursorLockMode _previousLock;
    private bool _previousVisible;
    private int _mask;
    private GameObject _hintRoot;
    private TMPro.TextMeshProUGUI _hint;
    public static bool PCPlacementActive { get; private set; }
    private bool IsLocalPC => IsSpawned && IsOwner && IsHost && OwnerClientId == Unity.Netcode.NetworkManager.ServerClientId;

    private void Awake()
    {
        _toggle = new UnityEngine.InputSystem.InputAction("Move VR player", UnityEngine.InputSystem.InputActionType.Button, "<Keyboard>/m");
        _click = new UnityEngine.InputSystem.InputAction("Choose VR destination", UnityEngine.InputSystem.InputActionType.Button, "<Mouse>/leftButton");
        _pointer = new UnityEngine.InputSystem.InputAction("VR destination pointer", UnityEngine.InputSystem.InputActionType.Value, "<Mouse>/position");
        _cancel = new UnityEngine.InputSystem.InputAction("Cancel VR relocation", UnityEngine.InputSystem.InputActionType.Button, "<Keyboard>/escape");
        _toggle.performed += OnToggle; _click.performed += OnClick; _click.canceled += OnRelease; _cancel.performed += OnCancel;
        int hidden = LayerMask.NameToLayer("PCInvisible"); _mask = hidden < 0 ? ~0 : ~(1 << hidden);
    }
    public override void OnNetworkSpawn() { if (IsLocalPC && isActiveAndEnabled) EnableInput(); }
    private void OnEnable() { if (IsLocalPC && _toggle != null) EnableInput(); }
    private void EnableInput() { _toggle.Enable(); _click.Enable(); _pointer.Enable(); _cancel.Enable(); }
    private void OnToggle(UnityEngine.InputSystem.InputAction.CallbackContext context) { _togglePending = true; }
    private void OnClick(UnityEngine.InputSystem.InputAction.CallbackContext context)
    { _mouseHeld = true; if (_choosing) { _clickFrame = Time.frameCount; _clickPosition = _pointer.ReadValue<Vector2>(); } }
    private void OnRelease(UnityEngine.InputSystem.InputAction.CallbackContext context) { _mouseHeld = false; }
    private void OnCancel(UnityEngine.InputSystem.InputAction.CallbackContext context) { if (_choosing) StopChoosing(); }

    private bool Busy()
    {
        if (FurnitureHandleInteractor.PCEditingActive || PCFurnitureMenu.IsOpen || (_noteTool != null && _noteTool.Mode != PCSceneNoteTool.ToolMode.Idle) || ScenePinTool.PCPlacementActive) return true;
        var system = UnityEngine.EventSystems.EventSystem.current;
        return system != null && system.currentSelectedGameObject != null && system.currentSelectedGameObject.GetComponent<TMPro.TMP_InputField>() != null;
    }
    private bool OverUI() => UnityEngine.EventSystems.EventSystem.current != null && UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject();
    private void BeginChoosing()
    {
        if (Busy() || _playerCamera == null) return;
        _choosing = true; PCPlacementActive = true;
        _previousLock = Cursor.lockState; _previousVisible = Cursor.visible;
        if (_grabber != null && !_grabSuppressed) { _grabWasEnabled = _grabber.enabled; _grabSuppressed = true; _grabber.enabled = false; }
        ShowHint("MOVE VR: click a clear floor area.  M / Esc: cancel");
    }
    private void StopChoosing()
    {
        if (_choosing) { Cursor.lockState = _previousLock; Cursor.visible = _previousVisible; }
        _choosing = false; _clickFrame = -1; _togglePending = false;
        PCPlacementActive = _grabSuppressed;
        if (_hintRoot != null) _hintRoot.SetActive(false);
    }
    private void RestoreGrab()
    {
        if (!_grabSuppressed || _mouseHeld) return;
        if (_grabber != null) _grabber.enabled = _grabWasEnabled;
        _grabSuppressed = false;
        if (!_choosing) PCPlacementActive = false;
    }
    private void LateUpdate()
    {
        if (!IsLocalPC) return;
        if (!_choosing) RestoreGrab();
        if (_togglePending) { _togglePending = false; if (_choosing) StopChoosing(); else BeginChoosing(); }
        if (!_choosing) return;
        Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
        if (_clickFrame == Time.frameCount && OverUI()) _clickFrame = -1;
        if (_clickFrame < 0 || Time.frameCount <= _clickFrame) return;
        _clickFrame = -1;
        if (OverUI() || _playerCamera == null || !_playerCamera.isActiveAndEnabled) return;
        Ray ray = _playerCamera.ScreenPointToRay(_clickPosition);
        if (!Physics.Raycast(ray, out var hit, _maxReach, _mask, QueryTriggerInteraction.Ignore) || Vector3.Dot(hit.normal, Vector3.up) < _minimumFloorNormal)
        { ShowHint("Click the floor, not a wall.  M / Esc: cancel"); return; }
        VRHostTeleport target = null;
        ulong firstId = ulong.MaxValue;
        foreach (var client in NetworkManager.ConnectedClientsList)
        {
            if (client.ClientId == Unity.Netcode.NetworkManager.ServerClientId || client.PlayerObject == null || client.ClientId >= firstId) continue;
            var receiver = client.PlayerObject.GetComponent<VRHostTeleport>();
            if (receiver != null) { target = receiver; firstId = client.ClientId; }
        }
        if (target == null) { ShowHint("No VR player connected.  M / Esc: cancel"); return; }
        if (target.RequestFromHost(hit.point, out string error)) StopChoosing();
        else ShowHint(error + "  M / Esc: cancel");
    }
    private void ShowHint(string text)
    {
        if (_hintRoot == null && _hintFont != null)
        {
            _hintRoot = new GameObject("PCVRRelocationHint", typeof(RectTransform), typeof(Canvas), typeof(UnityEngine.UI.CanvasScaler));
            _hintRoot.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = _hintRoot.GetComponent<UnityEngine.UI.CanvasScaler>(); scaler.uiScaleMode = UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920,1080); scaler.matchWidthOrHeight = 0.5f;
            var label = new GameObject("Hint", typeof(RectTransform)); label.transform.SetParent(_hintRoot.transform, false);
            _hint = label.AddComponent<TMPro.TextMeshProUGUI>(); _hint.font = _hintFont; _hint.fontSize = 18; _hint.enableAutoSizing = false;
            _hint.color = new Color(0.08f,0.12f,0.18f); _hint.raycastTarget = false; _hint.alignment = TMPro.TextAlignmentOptions.Center;
            var rect = _hint.rectTransform; rect.anchorMin = rect.anchorMax = new Vector2(0.5f,1); rect.pivot = new Vector2(0.5f,1);
            rect.anchoredPosition = new Vector2(0,-20); rect.sizeDelta = new Vector2(900,42);
        }
        if (_hint != null) _hint.text = text;
        if (_hintRoot != null) _hintRoot.SetActive(true);
    }
    private void OnApplicationFocus(bool focused) { if (!focused && IsLocalPC && _choosing) StopChoosing(); }
    private void OnDisable()
    {
        StopChoosing(); _mouseHeld = false; RestoreGrab();
        _toggle?.Disable(); _click?.Disable(); _pointer?.Disable(); _cancel?.Disable();
    }
    public override void OnNetworkDespawn()
    {
        StopChoosing(); _mouseHeld = false; RestoreGrab();
        _toggle.Disable(); _click.Disable(); _pointer.Disable(); _cancel.Disable();
        if (_hintRoot != null) Destroy(_hintRoot); _hintRoot = null;
    }
    public override void OnDestroy()
    {
        if (_hintRoot != null) Destroy(_hintRoot);
        _toggle?.Dispose(); _click?.Dispose(); _pointer?.Dispose(); _cancel?.Dispose();
        base.OnDestroy();
    }
}
