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
        if (PCFurnitureMenu.IsOpen || (_noteTool != null && _noteTool.Mode != PCSceneNoteTool.ToolMode.Idle) || ScenePinTool.PCPlacementActive) return true;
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
        ShowHint($"<color={UITheme.HexGold}><b>MOVE VR</b></color>  •  Click a clear floor area");
    }
    private void StopChoosing()
    {
        if (_choosing) { Cursor.lockState = _previousLock; Cursor.visible = _previousVisible; }
        _choosing = false; _clickFrame = -1; _togglePending = false;
        PCPlacementActive = _grabSuppressed;
        NetworkUI.HideModeHint();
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
        NetworkUI.ShowModeHint(text);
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
