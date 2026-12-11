using UnityEngine;

[RequireComponent(typeof(Unity.Netcode.NetworkObject))]
public class PCKeyboardOrbit : Unity.Netcode.NetworkBehaviour
{
    [Header("Orbit")]
    [SerializeField] private Vector3 _orbitCenter = Vector3.zero;
    [SerializeField] private float _degreesPerSecond = 45f;
    [SerializeField] private Camera _playerCamera;
    [SerializeField] private PCSceneNoteTool _noteTool;
    private UnityEngine.InputSystem.InputAction _left;
    private UnityEngine.InputSystem.InputAction _right;
    private bool _leftHeld;
    private bool _rightHeld;
    private bool IsLocalPC => IsSpawned && IsOwner && OwnerClientId == Unity.Netcode.NetworkManager.ServerClientId;

    private void Awake()
    {
        _left = new UnityEngine.InputSystem.InputAction("Orbit left", UnityEngine.InputSystem.InputActionType.Button, "<Keyboard>/leftArrow");
        _right = new UnityEngine.InputSystem.InputAction("Orbit right", UnityEngine.InputSystem.InputActionType.Button, "<Keyboard>/rightArrow");
        _left.performed += OnLeftPressed;
        _left.canceled += OnLeftReleased;
        _right.performed += OnRightPressed;
        _right.canceled += OnRightReleased;
    }

    public override void OnNetworkSpawn()
    {
        if (!IsLocalPC || !isActiveAndEnabled) return;
        AimAtCenter();
        _left.Enable();
        _right.Enable();
    }

    private void OnEnable()
    {
        if (!IsLocalPC || _left == null) return;
        _left.Enable();
        _right.Enable();
    }

    private void OnLeftPressed(UnityEngine.InputSystem.InputAction.CallbackContext context) { _leftHeld = true; }
    private void OnLeftReleased(UnityEngine.InputSystem.InputAction.CallbackContext context) { _leftHeld = false; }
    private void OnRightPressed(UnityEngine.InputSystem.InputAction.CallbackContext context) { _rightHeld = true; }
    private void OnRightReleased(UnityEngine.InputSystem.InputAction.CallbackContext context) { _rightHeld = false; }

    private void Update()
    {
        if (!IsLocalPC || _playerCamera == null || !_playerCamera.isActiveAndEnabled || PCFurnitureMenu.IsOpen || PCPinPopover.IsOpen) return;
        if (_noteTool != null && _noteTool.Mode == PCSceneNoteTool.ToolMode.Editing) return;
        var system = UnityEngine.EventSystems.EventSystem.current;
        if (system != null && system.currentSelectedGameObject != null &&
            system.currentSelectedGameObject.GetComponent<TMPro.TMP_InputField>() != null) return;
        float direction = (_rightHeld ? 1f : 0f) - (_leftHeld ? 1f : 0f);
        if (direction == 0f) return;
        transform.RotateAround(_orbitCenter, Vector3.up, direction * _degreesPerSecond * Time.deltaTime);
        AimAtCenter();
    }

    private void AimAtCenter()
    {
        if (_playerCamera != null && (_orbitCenter - _playerCamera.transform.position).sqrMagnitude > 0.0001f)
            _playerCamera.transform.LookAt(_orbitCenter, Vector3.up);
    }

    private void OnDisable()
    {
        _leftHeld = _rightHeld = false;
        _left?.Disable();
        _right?.Disable();
    }

    public override void OnNetworkDespawn()
    {
        _leftHeld = _rightHeld = false;
        _left.Disable();
        _right.Disable();
    }

    public override void OnDestroy()
    {
        _left?.Dispose();
        _right?.Dispose();
        base.OnDestroy();
    }
}
