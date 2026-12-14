using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

[RequireComponent(typeof(NetworkObject))]
public class ScenePinTool : NetworkBehaviour
{
    #region 1. Inspector & Fields

    [Header("Player References")]
    [SerializeField] private Camera _playerCamera;
    [SerializeField] private PCObjectGrabber _pcGrabber;
    [SerializeField] private PCSceneNoteTool _noteTool;
    [SerializeField] private VRWallPainter _wallPainter;
    [SerializeField] private NearFarInteractor _rightInteractor;
    [SerializeField] private XRRayInteractor _teleportInteractor;
    [SerializeField] private GameObject _pinPrefab;

    private InputAction _pcArm, _vrArm, _click, _trigger, _pointer, _cancel;
    private bool _armPending;
    private int _pendingFrame = -1;
    private bool _mouseHeld;
    private bool _grabSuppressed, _grabWasEnabled, _paintSuppressed, _paintWasEnabled;
    private int _restoreFrame;

    private CursorLockMode _previousCursorLock;
    private bool _previousCursorVisible;
    private GameObject _preview;
    private int _pcMask;
    private FurnitureHandleInteractor _furnitureInteractor;

    private bool IsPC => OwnerClientId != NetworkManager.ServerClientId;
    public bool IsPlacing { get; private set; }
    public static bool PCPlacementActive { get; private set; }

    #endregion

    #region 2. Lifecycle & Input Setup

    private void Awake()
    {
        _pcArm = new InputAction("Toggle PC pin", InputActionType.Button, "<Keyboard>/p");
        _vrArm = new InputAction("Toggle VR pin", InputActionType.Button, "<XRController>{RightHand}/primaryButton");
        _click = new InputAction("Place PC pin", InputActionType.Button, "<Mouse>/leftButton");
        _trigger = new InputAction("Place VR pin", InputActionType.Button, "<XRController>{RightHand}/{TriggerButton}");
        _pointer = new InputAction("Pin pointer", InputActionType.Value, "<Mouse>/position");
        _cancel = new InputAction("Cancel pin", InputActionType.Button, "<Keyboard>/escape");

        _pcArm.performed += OnArm;
        _vrArm.performed += OnArm;
        _click.performed += OnPlace;
        _trigger.performed += OnPlace;
        _click.canceled += OnMouseReleased;
        _cancel.performed += OnCancel;

        int hidden = LayerMask.NameToLayer("PCInvisible");
        _pcMask = hidden < 0 ? ~0 : ~(1 << hidden);
        _furnitureInteractor = GetComponent<FurnitureHandleInteractor>();
    }

    public override void OnNetworkSpawn()
    {
        if (IsOwner && isActiveAndEnabled) EnableInput();
    }

    private void OnEnable()
    {
        if (IsSpawned && IsOwner && _pcArm != null) EnableInput();
    }

    private void EnableInput()
    {
        if (IsPC)
        {
            _pcArm.Enable();
            _click.Enable();
            _pointer.Enable();
        }
        else
        {
            _vrArm.Enable();
            _trigger.Enable();
        }
        _cancel.Enable();

        if (_preview == null && _pinPrefab != null)
        {
            _preview = Instantiate(_pinPrefab);
            _preview.name = "LocalPinPreview";
            _preview.SetActive(false);
        }
    }

    private void OnArm(InputAction.CallbackContext context) => _armPending = true;

    private void OnPlace(InputAction.CallbackContext context)
    {
        if (IsPC) _mouseHeld = true;
        if (IsPlacing) _pendingFrame = Time.frameCount;
    }

    private void OnMouseReleased(InputAction.CallbackContext context) => _mouseHeld = false;

    private void OnCancel(InputAction.CallbackContext context)
    {
        if (IsPlacing) StopPlacement(playCancelSound: true);
    }

    #endregion

    #region 3. Placement & Raycast Logic

    private bool PCTextBusy()
    {
        if (FurnitureHandleInteractor.PCEditingActive ||
            PCFurnitureMenu.IsOpen ||
            PCVRRelocator.PCPlacementActive)
        {
            return true;
        }

        if (_noteTool != null && _noteTool.Mode != PCSceneNoteTool.ToolMode.Idle) return true;

        var system = EventSystem.current;
        return system != null &&
               system.currentSelectedGameObject != null &&
               system.currentSelectedGameObject.GetComponent<TMP_InputField>() != null;
    }

    private bool IsBlocked()
    {
        if (IsPC)
        {
            return _playerCamera == null ||
                   !_playerCamera.isActiveAndEnabled ||
                   PCTextBusy() ||
                   (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject());
        }

        if (_rightInteractor == null || !_rightInteractor.isActiveAndEnabled || _rightInteractor.hasSelection) return true;
        if (_teleportInteractor != null && _teleportInteractor.isActiveAndEnabled) return true;
        return _rightInteractor.TryGetCurrentUIRaycastResult(out var hit) && hit.gameObject != null;
    }

    public void CancelPlacementFromExternalTool()
    {
        if (IsPlacing || _armPending)
        {
            StopPlacement(playCancelSound: false);
        }
    }

    private void StartPlacement()
    {
        if (SharedScenePins.Instance == null || !SharedScenePins.Instance.IsSpawned || (IsPC && PCTextBusy())) return;
        if (!IsPC)
        {
            if (_furnitureInteractor == null) _furnitureInteractor = GetComponent<FurnitureHandleInteractor>();
            if (_furnitureInteractor != null && (_furnitureInteractor.IsCardOpen || FurnitureHandleInteractor.VRCardActive))
            {
                _furnitureInteractor.DismissCardForExternalTool();
            }

            if (IsBlocked()) return;
        }

        IsPlacing = true;
        SoundEffectsManager.PlayPinModeToggle(true);

        if (IsPC)
        {
            _previousCursorLock = Cursor.lockState;
            _previousCursorVisible = Cursor.visible;
            PCPlacementActive = true;

            if (_pcGrabber != null && !_grabSuppressed)
            {
                _grabWasEnabled = _pcGrabber.enabled;
                _grabSuppressed = true;
                _pcGrabber.enabled = false;
            }

            NetworkUI.ShowModeHint($"<color={UITheme.HexGold}><b>PIN</b></color>  •  Click a surface to place a pin  (<color={UITheme.HexGold}><b>P / Esc</b></color> cancel)");
        }
        else if (_wallPainter != null && !_paintSuppressed)
        {
            _paintWasEnabled = _wallPainter.enabled;
            _paintSuppressed = true;
            _wallPainter.enabled = false;
        }
    }

    private void StopPlacement(bool playCancelSound = false)
    {
        if (IsPlacing && playCancelSound)
        {
            SoundEffectsManager.PlayPinModeToggle(false);
        }

        if (IsPlacing && IsPC)
        {
            Cursor.lockState = _previousCursorLock;
            Cursor.visible = _previousCursorVisible;
            NetworkUI.HideModeHint();
        }

        IsPlacing = false;
        _pendingFrame = -1;
        _armPending = false;
        _restoreFrame = Time.frameCount + 1;

        if (IsPC) PCPlacementActive = _grabSuppressed;
        if (_preview != null) _preview.SetActive(false);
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
            if (IsPlacing) StopPlacement(playCancelSound: true);
            else StartPlacement();
        }

        if (!IsPlacing) return;

        if (IsPC)
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        bool blocked = IsBlocked();
        if (_pendingFrame == Time.frameCount && blocked) _pendingFrame = -1;

        var state = SharedScenePins.Instance;
        bool valid = false;
        Ray ray = new Ray();
        RaycastHit surface = new RaycastHit();

        if (!blocked && state != null && state.IsSpawned)
        {
            if (IsPC)
            {
                ray = _playerCamera.ScreenPointToRay(_pointer.ReadValue<Vector2>());
            }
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
            if (valid)
            {
                _preview.transform.SetPositionAndRotation(
                    surface.point + surface.normal * 0.03f,
                    Quaternion.FromToRotation(Vector3.up, surface.normal));
            }
        }

        if (_pendingFrame < 0 || Time.frameCount <= _pendingFrame) return;
        _pendingFrame = -1;

        if (valid)
        {
            state.RequestPin(ray);
            StopPlacement(playCancelSound: false);
        }
        else if (IsPC && !blocked)
        {
            SoundEffectsManager.PlayError();
        }
    }

    #endregion

    #region 4. Cleanup & Despawn

    private void OnDisable()
    {
        StopPlacement(playCancelSound: false);
        _mouseHeld = false;
        RestoreInteractions();
        _pcArm?.Disable();
        _vrArm?.Disable();
        _click?.Disable();
        _trigger?.Disable();
        _pointer?.Disable();
        _cancel?.Disable();
    }

    public override void OnNetworkDespawn()
    {
        StopPlacement(playCancelSound: false);
        _mouseHeld = false;
        RestoreInteractions();
        _pcArm?.Disable();
        _vrArm?.Disable();
        _click?.Disable();
        _trigger?.Disable();
        _pointer?.Disable();
        _cancel?.Disable();

        if (_preview != null) Destroy(_preview);
        _preview = null;
    }

    public override void OnDestroy()
    {
        if (_preview != null) Destroy(_preview);
        _pcArm?.Dispose();
        _vrArm?.Dispose();
        _click?.Dispose();
        _trigger?.Dispose();
        _pointer?.Dispose();
        _cancel?.Dispose();
        base.OnDestroy();
    }

    #endregion
}