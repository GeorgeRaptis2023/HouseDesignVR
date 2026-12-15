using UnityEngine;
using System.Collections.Generic;

[RequireComponent(typeof(Unity.Netcode.NetworkObject), typeof(Unity.Netcode.Components.NetworkTransform))]
[RequireComponent(typeof(Rigidbody), typeof(BoxCollider), typeof(UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable))]
public class NetworkGrabbable : Unity.Netcode.NetworkBehaviour, UnityEngine.XR.Interaction.Toolkit.Filtering.IXRSelectFilter
{
    [Header("Grab validation")]
    [SerializeField] private float _vrGrabDistance = 8f;
    [SerializeField] private float _trackingOriginTolerance = 12f;
    [SerializeField] private float _pcGrabDistance = 40f;
    [SerializeField] private float _requestTimeout = 2f;
    [Header("Shared movement")]
    [SerializeField] private float _maxMoveSpeed = 6f;
    [SerializeField] private float _maxRotationSpeed = 90f;
    [SerializeField] private float _collisionSkin = 0.005f;
    [SerializeField] private float _targetSendInterval = 0.05f;
    private Unity.Netcode.NetworkList<ulong> _holders;
    private readonly Dictionary<ulong, GrabTarget> _targets = new Dictionary<ulong, GrabTarget>();
    private readonly List<ulong> _expired = new List<ulong>();
    private readonly RaycastHit[] _hits = new RaycastHit[128];
    private readonly Collider[] _overlaps = new Collider[128];
    private UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable _grab;
    private Rigidbody _body;
    private BoxCollider _box;
    private UnityEngine.XR.Interaction.Toolkit.Interactors.IXRSelectInteractor _requestInteractor;
    private bool _requestPending;
    private bool _pcHolding;
    private bool _pcRequestPending;
    private double _requestedAt;
    private double _pcRequestedAt;
    private double _nextSendTime;
    private Vector3 _vrOffset;
    private Quaternion _vrRotationOffset;
    private bool _originalGravity;
    private int _lastHolderCount;

    public event System.Action<int, int> HoldersChanged;

    private struct GrabTarget
    {
        public Vector3 Position;
        public Quaternion Rotation;
        public double UpdatedAt;
    }

    public bool canProcess => isActiveAndEnabled;
    public bool IsHeld => _holders != null && _holders.Count > 0;
    public int HolderCount => _holders == null ? 0 : _holders.Count;
    public bool IsLocallyHeld => IsSpawned && _holders.Contains(NetworkManager.LocalClientId);
    public bool IsPCHolding => _pcHolding && (IsLocallyHeld || _pcRequestPending);

    private void Awake()
    {
        _holders = new Unity.Netcode.NetworkList<ulong>();
        _grab = GetComponent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable>();
        _body = GetComponent<Rigidbody>();
        _box = GetComponent<BoxCollider>();
        _originalGravity = _body.useGravity;
        // XRI supplies selection and hand attachment only. All actual movement
        // is simulated once on the server, never teleported by a client.
        // VelocityTracking keeps XRGrabInteractable.SetupRigidbodyGrab from
        // flipping the VR Host's authoritative Rigidbody to kinematic.
        _grab.movementType = UnityEngine.XR.Interaction.Toolkit.Interactables.XRBaseInteractable.MovementType.VelocityTracking;
        _grab.trackPosition = false;
        _grab.trackRotation = false;
        _grab.trackScale = false;
        _grab.throwOnDetach = false;
        _grab.selectFilters.Add(this);
        _grab.selectEntered.AddListener(OnVRGrab);
        _grab.selectExited.AddListener(OnVRRelease);
    }

    public override void OnNetworkSpawn()
    {
        NetworkObject.DontDestroyWithOwner = true;
        _lastHolderCount = _holders.Count;
        _holders.OnListChanged += OnHoldersListChanged;
        if (IsServer)
        {
            if (OwnerClientId != Unity.Netcode.NetworkManager.ServerClientId) NetworkObject.RemoveOwnership();
            _body.isKinematic = false;
            _body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            NetworkManager.OnClientDisconnectCallback += OnClientDisconnected;
        }
    }

    private void OnHoldersListChanged(Unity.Netcode.NetworkListEvent<ulong> change)
    {
        int current = _holders.Count;
        if (current == _lastHolderCount) return;
        int previous = _lastHolderCount;
        _lastHolderCount = current;
        HoldersChanged?.Invoke(previous, current);
    }

    public bool Process(UnityEngine.XR.Interaction.Toolkit.Interactors.IXRSelectInteractor interactor,
        UnityEngine.XR.Interaction.Toolkit.Interactables.IXRSelectInteractable interactable)
    {
        if (!IsSpawned || NetworkManager.LocalClientId != Unity.Netcode.NetworkManager.ServerClientId) return false;
        if (FurnitureEditSession.Instance != null && FurnitureEditSession.Instance.SelectedObject == gameObject) return false;
        var component = interactor as Component;
        if (component == null) return false;
        var player = component.GetComponentInParent<Unity.Netcode.NetworkObject>();
        if (player == null || !player.IsPlayerObject || !player.IsOwner) return false;
        if (IsLocallyHeld) return true;
        if (FurnitureHandleInteractor.ShouldBlockFurnitureGrab(interactor)) return false;
        if (!_requestPending && interactor.isSelectActive)
        {
            _requestInteractor = interactor;
            _requestPending = true;
            _requestedAt = Time.unscaledTimeAsDouble;
            RequestGrabRpc(false, component.transform.position, component.transform.forward);
        }
        return false;
    }

    private void OnVRGrab(UnityEngine.XR.Interaction.Toolkit.SelectEnterEventArgs args)
    {
        if (!IsLocallyHeld) return;
        if (IsServer && _body.isKinematic) _body.isKinematic = false;
        _requestPending = false;
        _requestInteractor = args.interactorObject;
        Transform attach = _requestInteractor.GetAttachTransform(_grab);
        _vrOffset = Quaternion.Inverse(attach.rotation) * (transform.position - attach.position);
        _vrRotationOffset = Quaternion.Inverse(attach.rotation) * transform.rotation;
        _nextSendTime = 0;
    }

    private void OnVRRelease(UnityEngine.XR.Interaction.Toolkit.SelectExitEventArgs args)
    {
        _requestInteractor = null;
        _requestPending = false;
        if (IsSpawned) ReleaseGrabRpc();
    }

    private void Update()
    {
        if (!IsSpawned) return;
        if (IsServer)
        {
            _expired.Clear();
            foreach (var entry in _targets)
                if (Time.unscaledTimeAsDouble - entry.Value.UpdatedAt > _requestTimeout) _expired.Add(entry.Key);
            foreach (ulong client in _expired) RemoveHolder(client);
        }
        if (_requestPending && (_requestInteractor == null || !_requestInteractor.isSelectActive ||
            Time.unscaledTimeAsDouble - _requestedAt > _requestTimeout))
        {
            _requestPending = false;
            _requestInteractor = null;
            ReleaseGrabRpc();
        }
        if (_pcRequestPending)
        {
            if (IsLocallyHeld) _pcRequestPending = false;
            else if (Time.unscaledTimeAsDouble - _pcRequestedAt > _requestTimeout)
            {
                _pcRequestPending = false;
                _pcHolding = false;
            }
        }
        if (IsLocallyHeld && !_pcHolding && !_grab.isSelected && !_requestPending) ReleaseGrabRpc();
    }

    private void LateUpdate()
    {
        if (!IsSpawned || !IsLocallyHeld || !_grab.isSelected || _requestInteractor == null || _pcHolding) return;
        if (Time.unscaledTimeAsDouble < _nextSendTime) return;
        _nextSendTime = Time.unscaledTimeAsDouble + _targetSendInterval;
        Transform attach = _requestInteractor.GetAttachTransform(_grab);
        UpdateTargetRpc(attach.position + attach.rotation * _vrOffset, attach.rotation * _vrRotationOffset);
    }

    private void FixedUpdate()
    {
        if (!IsSpawned || !IsServer || _targets.Count == 0) return;
        Vector3 position = Vector3.zero;
        Quaternion rotation = Quaternion.identity;
        int count = 0;
        foreach (var target in _targets.Values)
        {
            position += target.Position;
            rotation = count == 0 ? target.Rotation : Quaternion.Slerp(rotation, target.Rotation, 1f / (count + 1));
            count++;
        }
        position /= count;
        if (_body.isKinematic) _body.isKinematic = false;
        Vector3 step = Vector3.ClampMagnitude(position - _body.position, _maxMoveSpeed * Time.fixedDeltaTime);
        step = GrabCollisionUtility.ConstrainTranslation(_box, step, _collisionSkin, _hits);
        _body.linearVelocity = step / Time.fixedDeltaTime;
        Quaternion nextRotation = Quaternion.RotateTowards(_body.rotation, rotation, _maxRotationSpeed * Time.fixedDeltaTime);
        if (GrabCollisionUtility.CanRotate(_box, nextRotation, _collisionSkin, _overlaps))
        {
            Quaternion delta = nextRotation * Quaternion.Inverse(_body.rotation);
            delta.ToAngleAxis(out float angle, out Vector3 axis);
            if (angle > 180f) angle -= 360f;
            _body.angularVelocity = Mathf.Abs(angle) > 0.001f && IsFinite(axis)
                ? axis.normalized * (angle * Mathf.Deg2Rad / Time.fixedDeltaTime) : Vector3.zero;
        }
        else _body.angularVelocity = Vector3.zero;
    }

    public bool TryBeginPCGrab(Ray ray)
    {
        if (!IsSpawned || IsServer || _pcHolding || _pcRequestPending) return false;
        _pcHolding = true;
        _pcRequestPending = true;
        _pcRequestedAt = Time.unscaledTimeAsDouble;
        _nextSendTime = 0;
        RequestGrabRpc(true, ray.origin, ray.direction);
        return true;
    }

    public void MovePCGrab(Vector3 position)
    {
        if (!IsSpawned || !_pcHolding || !IsLocallyHeld || Time.unscaledTimeAsDouble < _nextSendTime) return;
        _nextSendTime = Time.unscaledTimeAsDouble + _targetSendInterval;
        UpdateTargetRpc(position, transform.rotation);
    }

    public void EndPCGrab()
    {
        if (!_pcHolding && !_pcRequestPending) return;
        _pcHolding = false;
        _pcRequestPending = false;
        if (IsSpawned) ReleaseGrabRpc();
    }

    [Unity.Netcode.Rpc(Unity.Netcode.SendTo.Server, RequireOwnership = false)]
    private void RequestGrabRpc(bool pc, Vector3 origin, Vector3 direction, Unity.Netcode.RpcParams rpcParams = default)
    {
        ulong sender = rpcParams.Receive.SenderClientId;
        if (FurnitureEditSession.Instance != null && FurnitureEditSession.Instance.SelectedObject == gameObject)
        {
            if (pc) RejectPCGrabRpc(sender);
            return;
        }
        if (_targets.ContainsKey(sender) || !NetworkManager.ConnectedClients.TryGetValue(sender, out var client) || client.PlayerObject == null)
        {
            if (pc) RejectPCGrabRpc(sender);
            return;
        }
        if (pc != (sender != Unity.Netcode.NetworkManager.ServerClientId) || !IsFinite(origin) || !IsFinite(direction))
        {
            if (pc) RejectPCGrabRpc(sender);
            return;
        }
        if (Vector3.Distance(origin, client.PlayerObject.transform.position) > _trackingOriginTolerance)
        {
            if (pc) RejectPCGrabRpc(sender);
            return;
        }
        if (pc)
        {
            int invisibleLayer = LayerMask.NameToLayer("PCInvisible");
            int mask = invisibleLayer >= 0 ? ~(1 << invisibleLayer) : ~0;
            if (!Physics.Raycast(origin, direction, out var hit, _pcGrabDistance, mask, QueryTriggerInteraction.Ignore) ||
                hit.collider.GetComponentInParent<NetworkGrabbable>() != this)
            {
                RejectPCGrabRpc(sender);
                return;
            }
        }
        else if (Vector3.Distance(origin, transform.position) > _vrGrabDistance) return;
        _targets.Add(sender, new GrabTarget { Position = _body.position, Rotation = _body.rotation, UpdatedAt = Time.unscaledTimeAsDouble });
        _holders.Add(sender);
        _body.useGravity = false;
        _body.WakeUp();
    }

    [Unity.Netcode.Rpc(Unity.Netcode.SendTo.ClientsAndHost)]
    private void RejectPCGrabRpc(ulong targetClientId)
    {
        if (NetworkManager == null || NetworkManager.LocalClientId != targetClientId) return;
        _pcHolding = false;
        _pcRequestPending = false;
    }

    [Unity.Netcode.Rpc(Unity.Netcode.SendTo.Server, RequireOwnership = false)]
    private void UpdateTargetRpc(Vector3 position, Quaternion rotation, Unity.Netcode.RpcParams rpcParams = default)
    {
        ulong sender = rpcParams.Receive.SenderClientId;
        if (!_targets.ContainsKey(sender) || !IsFinite(position) || !IsFinite(new Vector3(rotation.x, rotation.y, rotation.z)) ||
            float.IsNaN(rotation.w) || float.IsInfinity(rotation.w)) return;
        if (!NetworkManager.ConnectedClients.TryGetValue(sender, out var client) || client.PlayerObject == null) return;
        float reach = sender != Unity.Netcode.NetworkManager.ServerClientId ? _pcGrabDistance : _vrGrabDistance + _trackingOriginTolerance;
        if (Vector3.Distance(position, client.PlayerObject.transform.position) > reach) return;
        if (rotation.x * rotation.x + rotation.y * rotation.y + rotation.z * rotation.z + rotation.w * rotation.w < 0.001f) return;
        _targets[sender] = new GrabTarget { Position = position, Rotation = rotation.normalized, UpdatedAt = Time.unscaledTimeAsDouble };
    }

    [Unity.Netcode.Rpc(Unity.Netcode.SendTo.Server, RequireOwnership = false)]
    private void ReleaseGrabRpc(Unity.Netcode.RpcParams rpcParams = default) => RemoveHolder(rpcParams.Receive.SenderClientId);

    private void RemoveHolder(ulong client)
    {
        _targets.Remove(client);
        if (_holders.Contains(client)) _holders.Remove(client);
        if (_targets.Count == 0) _body.useGravity = _originalGravity;
        // Releasing one player's grip must not release the other player's hold.
    }

    private void OnClientDisconnected(ulong clientId) => RemoveHolder(clientId);
    private static bool IsFinite(Vector3 value) => !float.IsNaN(value.x) && !float.IsNaN(value.y) && !float.IsNaN(value.z) &&
        !float.IsInfinity(value.x) && !float.IsInfinity(value.y) && !float.IsInfinity(value.z);

    private void OnDisable()
    {
        EndPCGrab();
        if (IsSpawned && IsLocallyHeld) ReleaseGrabRpc();
    }

    public override void OnNetworkDespawn()
    {
        _holders.OnListChanged -= OnHoldersListChanged;
        if (_lastHolderCount > 0)
        {
            int previous = _lastHolderCount;
            _lastHolderCount = 0;
            HoldersChanged?.Invoke(previous, 0);
        }
        if (IsServer && NetworkManager != null) NetworkManager.OnClientDisconnectCallback -= OnClientDisconnected;
        _targets.Clear();
        _requestPending = false;
        _requestInteractor = null;
        _pcHolding = false;
        _pcRequestPending = false;
        _body.useGravity = _originalGravity;
    }

    public override void OnDestroy()
    {
        if (_grab != null)
        {
            _grab.selectFilters.Remove(this);
            _grab.selectEntered.RemoveListener(OnVRGrab);
            _grab.selectExited.RemoveListener(OnVRRelease);
        }
        _holders?.Dispose();
        base.OnDestroy();
    }
}
