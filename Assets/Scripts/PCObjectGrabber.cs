using UnityEngine;

[RequireComponent(typeof(Unity.Netcode.NetworkObject))]
public class PCObjectGrabber : Unity.Netcode.NetworkBehaviour
{
    [Header("PC grabbing")]
    [SerializeField] private Camera _playerCamera;
    [SerializeField] private PCFurnitureMenu _furnitureMenu;
    [SerializeField] private float _maxGrabDistance = 40f;
    private UnityEngine.InputSystem.InputAction _click;
    private UnityEngine.InputSystem.InputAction _pointer;
    private NetworkGrabbable _held;
    private Plane _dragPlane;
    private Vector3 _offset;
    private Vector3 _targetPosition;
    private int _pressFrame = -1;
    private bool _buttonHeld;
    private int _rayMask;
    private uint? _hoveredPinId;
    private bool _showingPinHoverHint;

    private void Awake()
    {
        if (_furnitureMenu == null) _furnitureMenu = GetComponent<PCFurnitureMenu>();
        _click = new UnityEngine.InputSystem.InputAction("PC Grab", UnityEngine.InputSystem.InputActionType.Button, "<Mouse>/leftButton");
        _pointer = new UnityEngine.InputSystem.InputAction("PC Grab Pointer", UnityEngine.InputSystem.InputActionType.Value, "<Mouse>/position");
        _click.performed += OnPress;
        _click.canceled += OnRelease;
        int invisibleLayer = LayerMask.NameToLayer("PCInvisible");
        _rayMask = invisibleLayer >= 0 ? ~(1 << invisibleLayer) : ~0;
    }

    private bool IsLocalPC => IsSpawned && IsOwner && OwnerClientId == Unity.Netcode.NetworkManager.ServerClientId;

    public override void OnNetworkSpawn()
    {
        if (IsLocalPC && isActiveAndEnabled) { _click.Enable(); _pointer.Enable(); }
    }

    private void OnEnable()
    {
        if (IsLocalPC && _click != null) { _click.Enable(); _pointer.Enable(); }
    }

    private void OnPress(UnityEngine.InputSystem.InputAction.CallbackContext context)
    {
        _buttonHeld = true;
        _pressFrame = Time.frameCount;
    }

    private void OnRelease(UnityEngine.InputSystem.InputAction.CallbackContext context)
    {
        _buttonHeld = false;
        _pressFrame = -1;
        Drop();
    }

    private bool PointerOverUI()
    {
        return UnityEngine.EventSystems.EventSystem.current != null &&
            UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject();
    }

    private void LateUpdate()
    {
        if (!IsLocalPC || _playerCamera == null || !_playerCamera.isActiveAndEnabled)
        {
            ClearPinHover();
            return;
        }
        if (_pressFrame >= 0 && PointerOverUI()) _pressFrame = -1;
        Ray ray = _playerCamera.ScreenPointToRay(_pointer.ReadValue<Vector2>());

        UpdatePinHover(ray);

        // Wait until UI press dispatch has completed before consuming a mouse press.
        if (_pressFrame >= 0 && Time.frameCount > _pressFrame)
        {
            _pressFrame = -1;
            if (_buttonHeld && _held == null && !PointerOverUI() &&
                Physics.Raycast(ray, out var hit, _maxGrabDistance, _rayMask, QueryTriggerInteraction.Ignore))
            {
                var pinTarget = hit.collider.GetComponentInParent<ScenePinTarget>();
                if (pinTarget != null && _furnitureMenu != null)
                {
                    ClearPinHover();
                    if (_furnitureMenu.OpenPinPopover(pinTarget.PinId, pinTarget.transform.position, _playerCamera))
                    {
                        SoundEffectsManager.PlayUIClick();
                        return;
                    }
                }

                var target = hit.collider.GetComponentInParent<NetworkGrabbable>();
                if (target != null && target.TryBeginPCGrab(ray))
                {
                    ClearPinHover();
                    _held = target;
                    _dragPlane = new Plane(Vector3.up, target.transform.position);
                    _targetPosition = target.transform.position;
                    _offset = _dragPlane.Raycast(ray, out float distance)
                        ? target.transform.position - ray.GetPoint(distance) : Vector3.zero;
                }
            }
        }
        if (_held == null) return;
        if (!_buttonHeld || !_held.IsPCHolding || !Application.isFocused) { Drop(); return; }
        if (_dragPlane.Raycast(ray, out float rayDistance)) _targetPosition = ray.GetPoint(rayDistance) + _offset;
    }

    private void UpdatePinHover(Ray ray)
    {
        bool canHover = _held == null &&
                        !PointerOverUI() &&
                        !PCFurnitureMenu.IsOpen &&
                        !PCPinPopover.IsOpen &&
                        !ScenePinTool.PCPlacementActive &&
                        !PCVRRelocator.PCPlacementActive &&
                        !PCSceneNoteTool.PCPlacementActive;

        if (!canHover)
        {
            ClearPinHover();
            return;
        }

        if (Physics.Raycast(ray, out var hit, _maxGrabDistance, _rayMask, QueryTriggerInteraction.Ignore))
        {
            var pin = hit.collider.GetComponentInParent<ScenePinTarget>();
            if (pin != null)
            {
                if (_hoveredPinId != pin.PinId)
                {
                    _hoveredPinId = pin.PinId;
                    SharedScenePins.Instance?.SetPCHoveredPin(pin.PinId);
                }
                if (!_showingPinHoverHint)
                {
                    _showingPinHoverHint = true;
                    NetworkUI.ShowModeHint($"<color={UITheme.HexGold}><b>PIN</b></color>  •  Click to add note, assign prefabs, or delete");
                }
                return;
            }
        }

        ClearPinHover();
    }

    private void ClearPinHover()
    {
        if (_hoveredPinId.HasValue)
        {
            _hoveredPinId = null;
            SharedScenePins.Instance?.SetPCHoveredPin(null);
        }
        if (_showingPinHoverHint)
        {
            _showingPinHoverHint = false;
            if (!ScenePinTool.PCPlacementActive && !PCVRRelocator.PCPlacementActive && !PCSceneNoteTool.PCPlacementActive)
            {
                NetworkUI.HideModeHint();
            }
        }
    }

    private void FixedUpdate()
    {
        if (_held != null && _held.IsPCHolding) _held.MovePCGrab(_targetPosition);
    }

    private void Drop()
    {
        if (_held != null) _held.EndPCGrab();
        _held = null;
    }

    private void OnApplicationFocus(bool hasFocus)
    {
        if (!hasFocus) { _buttonHeld = false; _pressFrame = -1; Drop(); }
    }

    private void OnDisable()
    {
        ClearPinHover();
        _buttonHeld = false;
        _pressFrame = -1;
        Drop();
        _click?.Disable();
        _pointer?.Disable();
    }

    public override void OnNetworkDespawn()
    {
        ClearPinHover();
        Drop();
        _click.Disable();
        _pointer.Disable();
    }

    public override void OnDestroy()
    {
        Drop();
        _click?.Dispose();
        _pointer?.Dispose();
        base.OnDestroy();
    }
}
