using UnityEngine;

[RequireComponent(typeof(Unity.Netcode.NetworkObject), typeof(Unity.Netcode.Components.NetworkTransform))]
public class VRHostTeleport : Unity.Netcode.NetworkBehaviour
{
    [SerializeField] private Unity.XR.CoreUtils.XROrigin _xrOrigin;
    [SerializeField] private float _clearanceRadius = 0.25f;
    [SerializeField] private float _defaultHeight = 1.8f;
    [SerializeField] private float _maximumTrackingOffset = 12f;
    [SerializeField] private float _requestTimeout = 5f;
    private Unity.Netcode.Components.NetworkTransform _networkTransform;
    private CharacterController _controller;
    private readonly Collider[] _overlaps = new Collider[128];
    private Vector3 _pendingDestination;
    private uint _requestId;
    private uint _preparedId;
    private double _deadline;

    private void Awake()
    {
        _networkTransform = GetComponent<Unity.Netcode.Components.NetworkTransform>();
        _controller = GetComponent<CharacterController>();
    }

    public bool RequestFromHost(Vector3 destination, out string error)
    {
        error = "";
        if (!IsSpawned || !IsServer || OwnerClientId == Unity.Netcode.NetworkManager.ServerClientId)
        { error = "A connected VR player is required."; return false; }
        if (!NetworkWallPaintState.IsFinite(destination) || !CanOccupy(destination, _defaultHeight))
        { error = "Choose a clear floor area, away from walls and furniture."; return false; }
        _pendingDestination = destination;
        _requestId++;
        _deadline = Time.unscaledTimeAsDouble + _requestTimeout;
        PrepareOwnerRpc(destination, _requestId);
        return true;
    }

    public static Vector3 CalculateRootDestination(Vector3 floorPoint, Vector3 rootPosition, Vector3 cameraPosition)
    {
        Vector3 offset = cameraPosition - rootPosition;
        return floorPoint - new Vector3(offset.x, 0f, offset.z);
    }

    private bool CanOccupy(Vector3 floor, float height)
    {
        float radius = _clearanceRadius;
        height = Mathf.Max(height, radius * 2f);
        Vector3 bottom = floor + Vector3.up * (radius + 0.02f);
        Vector3 top = floor + Vector3.up * (height - radius + 0.02f);
        int count = Physics.OverlapCapsuleNonAlloc(bottom, top, radius, _overlaps, ~0, QueryTriggerInteraction.Ignore);
        if (count == _overlaps.Length) return false;
        for (int i = 0; i < count; i++)
            if (_overlaps[i] != null && !_overlaps[i].transform.IsChildOf(transform)) return false;
        return true;
    }

    [Unity.Netcode.Rpc(Unity.Netcode.SendTo.Owner)]
    private void PrepareOwnerRpc(Vector3 destination, uint requestId, Unity.Netcode.RpcParams rpcParams = default)
    {
        if (rpcParams.Receive.SenderClientId != Unity.Netcode.NetworkManager.ServerClientId || !IsOwner || _xrOrigin == null || _xrOrigin.Camera == null) return;
        _preparedId = requestId;
        Vector3 rootPosition = transform.position;
        Vector3 cameraPosition = _xrOrigin.Camera.transform.position;
        Vector3 newRoot = CalculateRootDestination(destination, rootPosition, cameraPosition);
        float height = Mathf.Clamp(cameraPosition.y - rootPosition.y, 1f, 2.5f);
        ConfirmRootRpc(newRoot, height, requestId);
    }

    [Unity.Netcode.Rpc(Unity.Netcode.SendTo.Server, RequireOwnership = true)]
    private void ConfirmRootRpc(Vector3 rootPosition, float height, uint requestId, Unity.Netcode.RpcParams rpcParams = default)
    {
        if (_deadline <= 0 || rpcParams.Receive.SenderClientId != OwnerClientId || requestId != _requestId || Time.unscaledTimeAsDouble > _deadline) return;
        if (!NetworkWallPaintState.IsFinite(rootPosition) || float.IsNaN(height) || float.IsInfinity(height)) return;
        if (Vector3.Distance(rootPosition, _pendingDestination) > _maximumTrackingOffset || Mathf.Abs(rootPosition.y - _pendingDestination.y) > 0.01f) return;
        if (!CanOccupy(_pendingDestination, Mathf.Clamp(height, 1f, 2.5f)))
        { Debug.LogWarning("VR teleport rejected: the player's standing space is blocked.", this); return; }
        _deadline = 0;
        if (_networkTransform.AuthorityMode == Unity.Netcode.Components.NetworkTransform.AuthorityModes.Server)
            _networkTransform.Teleport(rootPosition, transform.rotation, transform.localScale);
        if (!IsOwner) SoundEffectsManager.PlayVRTeleport(rootPosition);
        ApplyOwnerRpc(rootPosition, requestId);
    }

    [Unity.Netcode.Rpc(Unity.Netcode.SendTo.Owner)]
    private void ApplyOwnerRpc(Vector3 rootPosition, uint requestId, Unity.Netcode.RpcParams rpcParams = default)
    {
        if (rpcParams.Receive.SenderClientId != Unity.Netcode.NetworkManager.ServerClientId || !IsOwner || requestId != _preparedId) return;
        bool controllerEnabled = _controller != null && _controller.enabled;
        if (controllerEnabled) _controller.enabled = false;
        if (_networkTransform.AuthorityMode == Unity.Netcode.Components.NetworkTransform.AuthorityModes.Owner)
            _networkTransform.Teleport(rootPosition, transform.rotation, transform.localScale);
        else transform.position = rootPosition;
        if (controllerEnabled) _controller.enabled = true;
        SoundEffectsManager.PlayVRTeleport(rootPosition);
    }
}
