using UnityEngine;
using System;
using System.Collections.Generic;

[RequireComponent(typeof(Unity.Netcode.NetworkObject))]
public class SharedScenePins : Unity.Netcode.NetworkBehaviour
{
    [SerializeField] private GameObject _pinPrefab;
    [SerializeField] private float _surfaceOffset = 0.03f;
    [SerializeField] private float _pcReach = 40f;
    [SerializeField] private float _vrReach = 8f;
    [SerializeField] private float _trackingTolerance = 12f;
    [SerializeField] private float _minimumInterval = 0.25f;
    [SerializeField] private int _maximumPins = 128;
    private Unity.Netcode.NetworkList<PinRecord> _pins;
    private readonly Dictionary<ulong, double> _nextAllowed = new Dictionary<ulong, double>();
    private readonly List<GameObject> _views = new List<GameObject>();
    private GameObject _viewRoot;
    public static SharedScenePins Instance { get; private set; }
    public int PinCount => _pins == null ? 0 : _pins.Count;
    public float PCReach => _pcReach;
    public float VRReach => _vrReach;

    public struct PinRecord : Unity.Netcode.INetworkSerializable, IEquatable<PinRecord>
    {
        public Vector3 Position;
        public Vector3 Normal;
        public ulong Author;
        public void NetworkSerialize<T>(Unity.Netcode.BufferSerializer<T> serializer) where T : Unity.Netcode.IReaderWriter
        {
            serializer.SerializeValue(ref Position);
            serializer.SerializeValue(ref Normal);
            serializer.SerializeValue(ref Author);
        }
        public bool Equals(PinRecord other) => Position.Equals(other.Position) && Normal.Equals(other.Normal) && Author == other.Author;
    }

    private void Awake() { _pins = new Unity.Netcode.NetworkList<PinRecord>(); }
    public override void OnNetworkSpawn()
    {
        Instance = this;
        _pins.OnListChanged += OnPinsChanged;
        ReplayPins();
        if (IsServer) NetworkManager.OnClientDisconnectCallback += OnDisconnected;
    }
    public void RequestPin(Ray ray)
    {
        if (IsSpawned) PlacePinRpc(ray.origin, ray.direction);
    }
    public static bool IsValidRay(Vector3 origin, Vector3 direction) => NetworkWallPaintState.IsFinite(origin) &&
        NetworkWallPaintState.IsFinite(direction) && direction.sqrMagnitude > 0.9f && direction.sqrMagnitude < 1.1f;

    [Unity.Netcode.Rpc(Unity.Netcode.SendTo.Server, RequireOwnership = false)]
    private void PlacePinRpc(Vector3 origin, Vector3 direction, Unity.Netcode.RpcParams rpcParams = default)
    {
        ulong sender = rpcParams.Receive.SenderClientId;
        if (!IsServer || !IsSpawned || _pins.Count >= _maximumPins || !IsValidRay(origin, direction)) return;
        if (!NetworkManager.ConnectedClients.TryGetValue(sender, out var client) || client.PlayerObject == null) return;
        if (Vector3.Distance(origin, client.PlayerObject.transform.position) > _trackingTolerance) return;
        double now = Time.unscaledTimeAsDouble;
        if (_nextAllowed.TryGetValue(sender, out double next) && now < next) return;
        bool pc = sender == Unity.Netcode.NetworkManager.ServerClientId;
        int hidden = LayerMask.NameToLayer("PCInvisible");
        int mask = pc && hidden >= 0 ? ~(1 << hidden) : ~0;
        if (!Physics.Raycast(origin, direction, out var hit, pc ? _pcReach : _vrReach, mask, QueryTriggerInteraction.Ignore)) return;
        _nextAllowed[sender] = now + _minimumInterval;
        _pins.Add(new PinRecord { Position = hit.point, Normal = hit.normal, Author = sender });
    }

    private void OnPinsChanged(Unity.Netcode.NetworkListEvent<PinRecord> change)
    {
        ReplayPins();
        if (change.Type == Unity.Netcode.NetworkListEvent<PinRecord>.EventType.Add)
        {
            SoundEffectsManager.PlayPinPlace(change.Value.Position);
        }
    }
    private void ReplayPins()
    {
        if (_pinPrefab == null) return;
        if (_viewRoot == null) _viewRoot = new GameObject("SharedScenePins");
        while (_views.Count < _pins.Count)
        {
            var pin = _pins[_views.Count];
            var view = Instantiate(_pinPrefab, pin.Position + pin.Normal * _surfaceOffset,
                Quaternion.FromToRotation(Vector3.up, pin.Normal), _viewRoot.transform);
            _views.Add(view);
        }
    }
    private void OnDisconnected(ulong client) { _nextAllowed.Remove(client); }
    public override void OnNetworkDespawn()
    {
        _pins.OnListChanged -= OnPinsChanged;
        if (IsServer && NetworkManager != null) NetworkManager.OnClientDisconnectCallback -= OnDisconnected;
        if (Instance == this) Instance = null;
        if (_viewRoot != null) Destroy(_viewRoot);
        _viewRoot = null; _views.Clear(); _nextAllowed.Clear();
    }
    public override void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (_viewRoot != null) Destroy(_viewRoot);
        _pins?.Dispose();
        base.OnDestroy();
    }
}
