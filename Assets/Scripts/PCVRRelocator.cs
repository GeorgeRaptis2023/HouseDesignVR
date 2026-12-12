using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

[RequireComponent(typeof(NetworkObject))]
public class PCVRRelocator : NetworkBehaviour
{
    #region 1. Inspector & Fields

    [Header("References")]
    [SerializeField] private Camera _playerCamera;
    [SerializeField] private PCObjectGrabber _grabber;
    [SerializeField] private PCSceneNoteTool _noteTool;

    [Header("Relocation Settings")]
    [SerializeField] private float _maxReach = 40f;
    [SerializeField] private float _minimumFloorNormal = 0.75f;

    private InputAction _toggle, _click, _pointer, _cancel;
    private bool _togglePending, _choosing, _mouseHeld, _grabSuppressed, _grabWasEnabled;
    private int _clickFrame = -1;
    private Vector2 _clickPosition;
    private CursorLockMode _previousLock;
    private bool _previousVisible;
    private int _mask;

    public static bool PCPlacementActive { get; private set; }
    private bool IsLocalPC => IsSpawned && IsOwner && IsHost && OwnerClientId == NetworkManager.ServerClientId;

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

        int hidden = LayerMask.NameToLayer("PCInvisible");
        _mask = hidden < 0 ? ~0 : ~(1 << hidden);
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
        if (_choosing)
        {
            _clickFrame = Time.frameCount;
            _clickPosition = _pointer.ReadValue<Vector2>();
        }
    }

    private void OnRelease(InputAction.CallbackContext context) => _mouseHeld = false;

    private void OnCancel(InputAction.CallbackContext context)
    {
        if (_choosing) StopChoosing(playCancelSound: true);
    }

    #endregion

    #region 3. Relocation Logic

    private bool Busy()
    {
        if (FurnitureHandleInteractor.PCEditingActive ||
            PCFurnitureMenu.IsOpen ||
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

    private void BeginChoosing()
    {
        if (Busy() || _playerCamera == null) return;

        _choosing = true;
        PCPlacementActive = true;
        _previousLock = Cursor.lockState;
        _previousVisible = Cursor.visible;

        if (_grabber != null && !_grabSuppressed)
        {
            _grabWasEnabled = _grabber.enabled;
            _grabSuppressed = true;
            _grabber.enabled = false;
        }

        SoundEffectsManager.PlayModeToggle(true);
        ShowHint($"<color={UITheme.HexGold}><b>MOVE VR</b></color>  •  Click a clear floor area  (<color={UITheme.HexGold}><b>M / Esc</b></color> cancel)");
    }

    private void StopChoosing(bool playCancelSound = false)
    {
        if (_choosing)
        {
            Cursor.lockState = _previousLock;
            Cursor.visible = _previousVisible;
            if (playCancelSound) SoundEffectsManager.PlayModeToggle(false);
            NetworkUI.HideModeHint();
        }

        _choosing = false;
        _clickFrame = -1;
        _togglePending = false;
        PCPlacementActive = _grabSuppressed;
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

        if (_togglePending)
        {
            _togglePending = false;
            if (_choosing) StopChoosing(playCancelSound: true);
            else BeginChoosing();
        }

        if (!_choosing) return;

        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        if (_clickFrame == Time.frameCount && OverUI()) _clickFrame = -1;
        if (_clickFrame < 0 || Time.frameCount <= _clickFrame) return;

        _clickFrame = -1;
        if (OverUI() || _playerCamera == null || !_playerCamera.isActiveAndEnabled) return;

        Ray ray = _playerCamera.ScreenPointToRay(_clickPosition);
        if (!Physics.Raycast(ray, out var hit, _maxReach, _mask, QueryTriggerInteraction.Ignore) ||
            Vector3.Dot(hit.normal, Vector3.up) < _minimumFloorNormal)
        {
            SoundEffectsManager.PlayError();
            ShowHint($"<color={UITheme.HexGold}><b>MOVE VR</b></color>  •  Click the floor, not a wall  (<color={UITheme.HexGold}><b>M / Esc</b></color> cancel)");
            return;
        }

        VRHostTeleport target = null;
        ulong firstId = ulong.MaxValue;
        foreach (var client in NetworkManager.ConnectedClientsList)
        {
            if (client.ClientId == NetworkManager.ServerClientId || client.PlayerObject == null || client.ClientId >= firstId)
                continue;

            var receiver = client.PlayerObject.GetComponent<VRHostTeleport>();
            if (receiver != null)
            {
                target = receiver;
                firstId = client.ClientId;
            }
        }

        if (target == null)
        {
            SoundEffectsManager.PlayError();
            ShowHint($"<color={UITheme.HexGold}><b>MOVE VR</b></color>  •  No VR player connected  (<color={UITheme.HexGold}><b>M / Esc</b></color> cancel)");
            return;
        }

        if (target.RequestFromHost(hit.point, out string error))
        {
            SoundEffectsManager.PlayVRTeleport(hit.point);
            StopChoosing(playCancelSound: false);
        }
        else
        {
            SoundEffectsManager.PlayError();
            ShowHint($"<color={UITheme.HexGold}><b>MOVE VR</b></color>  •  {error}  (<color={UITheme.HexGold}><b>M / Esc</b></color> cancel)");
        }
    }

    private static void ShowHint(string text) => NetworkUI.ShowModeHint(text);

    #endregion

    #region 4. Cleanup & Despawn

    private void OnApplicationFocus(bool focused)
    {
        if (!focused && IsLocalPC && _choosing) StopChoosing(playCancelSound: false);
    }

    private void OnDisable()
    {
        StopChoosing(playCancelSound: false);
        _mouseHeld = false;
        RestoreGrab();
        _toggle?.Disable();
        _click?.Disable();
        _pointer?.Disable();
        _cancel?.Disable();
    }

    public override void OnNetworkDespawn()
    {
        StopChoosing(playCancelSound: false);
        _mouseHeld = false;
        RestoreGrab();
        _toggle?.Disable();
        _click?.Disable();
        _pointer?.Disable();
        _cancel?.Disable();
    }

    public override void OnDestroy()
    {
        _toggle?.Dispose();
        _click?.Dispose();
        _pointer?.Dispose();
        _cancel?.Dispose();
        base.OnDestroy();
    }

    #endregion
}