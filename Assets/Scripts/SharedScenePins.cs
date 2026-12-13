using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

[RequireComponent(typeof(NetworkObject))]
public class SharedScenePins : NetworkBehaviour
{
    public const int MaxPinPrefabs = 7;
    public const int MaxNoteCharacters = 120;

    [SerializeField] private GameObject _pinPrefab;
    [SerializeField] private TMP_FontAsset _badgeFont;
    [SerializeField] private float _surfaceOffset = 0.03f;
    [SerializeField] private float _pcReach = 40f;
    [SerializeField] private float _vrReach = 8f;
    [SerializeField] private float _vrCommitReach = 18f;
    [SerializeField] private float _trackingTolerance = 12f;
    [SerializeField] private float _minimumInterval = 0.25f;
    [SerializeField] private int _maximumPins = 128;

    private NetworkList<PinRecord> _pins;
    private readonly Dictionary<ulong, double> _nextAllowed = new Dictionary<ulong, double>();
    private readonly Dictionary<uint, ScenePinTarget> _viewsById = new Dictionary<uint, ScenePinTarget>();
    private readonly Dictionary<uint, uint> _lastPingNonceById = new Dictionary<uint, uint>();
    private readonly HashSet<uint> _activeIdsScratch = new HashSet<uint>();
    private readonly List<uint> _staleIdsScratch = new List<uint>();
    private readonly Collider[] _commitOverlaps = new Collider[128];

    private GameObject _viewRoot;
    private uint _nextPinId = 1;
    private uint? _pcSelectedPinId;
    private uint? _pcHoveredPinId;

    public static SharedScenePins Instance { get; private set; }
    public event Action PinsChanged;
    public event Action<uint, bool, string> PinCommitReplied;

    public int PinCount => _pins == null ? 0 : _pins.Count;
    public float PCReach => _pcReach;
    public float VRReach => _vrReach;

    public struct PinRecord : INetworkSerializable, IEquatable<PinRecord>
    {
        public uint PinId;
        public Vector3 Position;
        public Vector3 Normal;
        public ulong Author;
        public uint Revision;
        public uint PingNonce;
        public FixedString128Bytes NoteText;
        public FixedString64Bytes SelectedCategory;
        public FixedList512Bytes<FixedString64Bytes> PrefabIds;

        public bool HasPrefabs => PrefabIds.Length > 0 || !SelectedCategory.IsEmpty;

        public bool ContainsPrefab(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            for (int i = 0; i < PrefabIds.Length; i++)
            {
                if (PrefabIds[i].ToString() == id) return true;
            }
            return false;
        }

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref PinId);
            serializer.SerializeValue(ref Position);
            serializer.SerializeValue(ref Normal);
            serializer.SerializeValue(ref Author);
            serializer.SerializeValue(ref Revision);
            serializer.SerializeValue(ref PingNonce);
            serializer.SerializeValue(ref NoteText);
            serializer.SerializeValue(ref SelectedCategory);

            byte count = (byte)PrefabIds.Length;
            serializer.SerializeValue(ref count);
            if (count > MaxPinPrefabs) throw new InvalidOperationException("Invalid pin prefab shortlist length.");
            if (serializer.IsReader) PrefabIds.Clear();
            for (int i = 0; i < count; i++)
            {
                var id = serializer.IsReader ? default(FixedString64Bytes) : PrefabIds[i];
                serializer.SerializeValue(ref id);
                if (serializer.IsReader) PrefabIds.Add(id);
            }
        }

        public bool Equals(PinRecord other)
        {
            if (PinId != other.PinId ||
                !Position.Equals(other.Position) ||
                !Normal.Equals(other.Normal) ||
                Author != other.Author ||
                Revision != other.Revision ||
                PingNonce != other.PingNonce ||
                !NoteText.Equals(other.NoteText) ||
                !SelectedCategory.Equals(other.SelectedCategory) ||
                PrefabIds.Length != other.PrefabIds.Length)
            {
                return false;
            }

            for (int i = 0; i < PrefabIds.Length; i++)
            {
                if (!PrefabIds[i].Equals(other.PrefabIds[i])) return false;
            }
            return true;
        }
    }

    private void Awake()
    {
        _pins = new NetworkList<PinRecord>();
    }

    public override void OnNetworkSpawn()
    {
        Instance = this;
        _pins.OnListChanged += OnPinsChanged;
        SyncViews(playEvents: false);
        if (IsServer) NetworkManager.OnClientDisconnectCallback += OnDisconnected;
    }

    public void RequestPin(Ray ray)
    {
        if (IsSpawned) PlacePinRpc(ray.origin, ray.direction);
    }

    public static bool IsValidRay(Vector3 origin, Vector3 direction) =>
        NetworkWallPaintState.IsFinite(origin) &&
        NetworkWallPaintState.IsFinite(direction) &&
        direction.sqrMagnitude > 0.9f && direction.sqrMagnitude < 1.1f;

    public static bool TrySanitizePinNote(string raw, out string clean, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            clean = string.Empty;
            return true;
        }

        var builder = new StringBuilder(raw.Length);
        foreach (char c in raw)
        {
            builder.Append(char.IsControl(c) ? ' ' : c);
        }
        clean = builder.ToString().Trim();

        if (clean.Length > MaxNoteCharacters)
        {
            error = $"Note must be {MaxNoteCharacters} characters or fewer.";
            return false;
        }
        if (Encoding.UTF8.GetByteCount(clean) > new FixedString128Bytes().Capacity)
        {
            error = "Note is too long to sync.";
            return false;
        }
        return true;
    }

    public static int GetPinPrefabCount(PinRecord pin, FurnitureCatalog catalog)
    {
        if (pin.PrefabIds.Length > 0) return pin.PrefabIds.Length;
        if (pin.SelectedCategory.IsEmpty || catalog == null) return 0;

        string cat = pin.SelectedCategory.ToString();
        int count = 0;
        var entries = catalog.Entries;
        for (int i = 0; i < entries.Count; i++)
        {
            if (string.Equals(entries[i].Category, cat, StringComparison.OrdinalIgnoreCase))
            {
                count++;
            }
        }
        return count;
    }

    public static void CollectPinPrefabs(PinRecord pin, FurnitureCatalog catalog, List<FurnitureCatalog.Entry> output)
    {
        output.Clear();
        if (catalog == null) return;

        if (pin.PrefabIds.Length > 0)
        {
            for (int i = 0; i < pin.PrefabIds.Length; i++)
            {
                if (catalog.TryGet(pin.PrefabIds[i].ToString(), out var entry))
                {
                    output.Add(entry);
                }
            }
            return;
        }

        if (!pin.SelectedCategory.IsEmpty)
        {
            string cat = pin.SelectedCategory.ToString();
            var entries = catalog.Entries;
            for (int i = 0; i < entries.Count; i++)
            {
                if (string.Equals(entries[i].Category, cat, StringComparison.OrdinalIgnoreCase))
                {
                    output.Add(entries[i]);
                }
            }
        }
    }

    public static bool PinAllowsPrefab(PinRecord pin, string prefabId, FurnitureCatalog catalog)
    {
        if (string.IsNullOrEmpty(prefabId) || catalog == null) return false;
        if (pin.PrefabIds.Length > 0) return pin.ContainsPrefab(prefabId);
        if (pin.SelectedCategory.IsEmpty) return false;
        return catalog.TryGet(prefabId, out var entry) &&
               string.Equals(entry.Category, pin.SelectedCategory.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    public static void CollectCatalogCategories(FurnitureCatalog catalog, List<string> output)
    {
        output.Clear();
        if (catalog == null) return;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var entries = catalog.Entries;
        for (int i = 0; i < entries.Count; i++)
        {
            string cat = entries[i].Category != null ? entries[i].Category.Trim() : string.Empty;
            if (!string.IsNullOrEmpty(cat) && seen.Add(cat))
            {
                output.Add(cat);
            }
        }
        output.Sort(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Computes the upright floor-grounded spawn pose for a furniture catalog entry placed at a pin.
    /// Non-floor pins project downward onto the floor beneath them when available.
    /// </summary>
    public static void ComputeFurniturePose(
        FurnitureCatalog.Entry entry,
        Vector3 pinPosition,
        Vector3 pinNormal,
        float worldYawDegrees,
        out Vector3 position,
        out Quaternion rotation)
    {
        Vector3 groundPoint = pinPosition;
        if (Vector3.Dot(pinNormal, Vector3.up) < 0.75f)
        {
            Vector3 probeOrigin = pinPosition + pinNormal.normalized * 0.15f + Vector3.up * 0.25f;
            if (RaycastIgnoringPins(new Ray(probeOrigin, Vector3.down), 6f, ~0, out var floorHit) &&
                Vector3.Dot(floorHit.normal, Vector3.up) >= 0.75f)
            {
                groundPoint = floorHit.point;
            }
        }

        rotation = Quaternion.Euler(0f, worldYawDegrees, 0f);
        Vector3 center = Vector3.Scale(entry.Bounds.center, entry.Scale);
        Vector3 half = Vector3.Scale(entry.Bounds.extents, entry.Scale);
        position = groundPoint - rotation * new Vector3(center.x, 0f, center.z);
        position.y = groundPoint.y - (center.y - half.y) + 0.03f;
    }

    /// <summary>
    /// Validates that a candidate furniture pose at a pin does not overlap walls, players, or
    /// other furniture (while ignoring pin placeholder colliders).
    /// </summary>
    public static bool IsFurniturePoseClear(
        FurnitureCatalog.Entry entry,
        Vector3 position,
        Quaternion rotation,
        Collider[] overlaps,
        Transform ignorePin = null)
    {
        if (entry == null || overlaps == null || overlaps.Length == 0) return false;
        Vector3 center = Vector3.Scale(entry.Bounds.center, entry.Scale);
        Vector3 half = Vector3.Scale(entry.Bounds.extents, entry.Scale);
        Vector3 boxCenter = position + rotation * center;
        Vector3 boxHalf = Vector3.Max(half - Vector3.one * 0.01f, Vector3.one * 0.001f);

        int count = Physics.OverlapBoxNonAlloc(boxCenter, boxHalf, overlaps, rotation, ~0, QueryTriggerInteraction.Ignore);
        if (count >= overlaps.Length) return false;

        int spawnLayer = entry.SpawnPrefab != null ? entry.SpawnPrefab.layer : 0;
        for (int i = 0; i < count; i++)
        {
            var col = overlaps[i];
            if (col == null) continue;
            if (ignorePin != null && col.transform.IsChildOf(ignorePin)) continue;
            if (col.GetComponentInParent<ScenePinTarget>() != null) continue;
            if (!Physics.GetIgnoreLayerCollision(spawnLayer, col.gameObject.layer)) return false;
        }
        return true;
    }

    /// <summary>
    /// Raycasts against world geometry while ignoring ScenePinTarget selection colliders.
    /// </summary>
    public static bool RaycastIgnoringPins(Ray ray, float maxDistance, int layerMask, out RaycastHit nearestHit)
    {
        nearestHit = default;
        var hits = Physics.RaycastAll(ray, maxDistance, layerMask, QueryTriggerInteraction.Ignore);
        float bestDist = float.PositiveInfinity;
        bool found = false;
        for (int i = 0; i < hits.Length; i++)
        {
            if (hits[i].collider == null) continue;
            if (hits[i].collider.GetComponentInParent<ScenePinTarget>() != null) continue;
            if (hits[i].distance < bestDist)
            {
                bestDist = hits[i].distance;
                nearestHit = hits[i];
                found = true;
            }
        }
        return found;
    }

    public bool TryGetPin(uint pinId, out PinRecord record)
    {
        record = default;
        if (_pins == null) return false;
        for (int i = 0; i < _pins.Count; i++)
        {
            if (_pins[i].PinId == pinId)
            {
                record = _pins[i];
                return true;
            }
        }
        return false;
    }

    public bool TryGetPinView(uint pinId, out ScenePinTarget target)
    {
        if (_viewsById.TryGetValue(pinId, out target) && target != null) return true;
        target = null;
        return false;
    }

    public void SetPCSelectedPin(uint? pinId)
    {
        if (_pcSelectedPinId == pinId) return;
        if (_pcSelectedPinId.HasValue && TryGetPinView(_pcSelectedPinId.Value, out var prev))
            prev.SetPCSelected(false);
        _pcSelectedPinId = pinId;
        if (_pcSelectedPinId.HasValue && TryGetPinView(_pcSelectedPinId.Value, out var next))
            next.SetPCSelected(true);
    }

    public void SetPCHoveredPin(uint? pinId)
    {
        if (_pcHoveredPinId == pinId) return;
        if (_pcHoveredPinId.HasValue && TryGetPinView(_pcHoveredPinId.Value, out var prev))
            prev.SetPCHovered(false);
        _pcHoveredPinId = pinId;
        if (_pcHoveredPinId.HasValue && TryGetPinView(_pcHoveredPinId.Value, out var next))
            next.SetPCHovered(true);
    }

    /// <summary>
    /// PC client assigns 1-7 furniture prefabs and an optional text note to a pin, auto-pinging VR.
    /// </summary>
    public bool AssignPinContent(uint pinId, IReadOnlyList<string> prefabIds, string noteText, out string error)
    {
        error = string.Empty;
        if (!IsSpawned || !IsClient || IsServer)
        {
            error = "Only the PC client can assign prefabs to a pin.";
            return false;
        }
        if (prefabIds == null || prefabIds.Count < 1 || prefabIds.Count > MaxPinPrefabs)
        {
            error = $"Select 1–{MaxPinPrefabs} furniture items.";
            return false;
        }
        if (!TrySanitizePinNote(noteText, out string cleanNote, out error))
        {
            return false;
        }

        var catalog = FurniturePaletteState.Instance != null ? FurniturePaletteState.Instance.Catalog : null;
        if (catalog == null)
        {
            error = "Furniture catalog is unavailable.";
            return false;
        }

        int index = FindPinIndex(pinId);
        if (index < 0)
        {
            error = "That pin no longer exists.";
            return false;
        }

        var payload = new PinContentUpdate
        {
            PinId = pinId,
            NoteText = new FixedString128Bytes(cleanNote)
        };
        for (int i = 0; i < prefabIds.Count; i++)
        {
            string id = prefabIds[i];
            if (payload.ContainsPrefab(id) || !catalog.TryGet(id, out _))
            {
                error = "Invalid or duplicate furniture item.";
                return false;
            }
            payload.PrefabIds.Add(new FixedString64Bytes(id));
        }

        AssignPinContentRpc(payload);
        return true;
    }

    private struct PinContentUpdate : INetworkSerializable
    {
        public uint PinId;
        public FixedString128Bytes NoteText;
        public FixedList512Bytes<FixedString64Bytes> PrefabIds;

        public bool ContainsPrefab(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            for (int i = 0; i < PrefabIds.Length; i++)
            {
                if (PrefabIds[i].ToString() == id) return true;
            }
            return false;
        }

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref PinId);
            serializer.SerializeValue(ref NoteText);
            byte count = (byte)PrefabIds.Length;
            serializer.SerializeValue(ref count);
            if (count > MaxPinPrefabs) throw new InvalidOperationException("Invalid pin prefab shortlist length.");
            if (serializer.IsReader) PrefabIds.Clear();
            for (int i = 0; i < count; i++)
            {
                var id = serializer.IsReader ? default(FixedString64Bytes) : PrefabIds[i];
                serializer.SerializeValue(ref id);
                if (serializer.IsReader) PrefabIds.Add(id);
            }
        }
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    private void AssignPinContentRpc(PinContentUpdate payload, RpcParams rpcParams = default)
    {
        if (!IsSpawned || !IsServer || rpcParams.Receive.SenderClientId == NetworkManager.ServerClientId) return;
        if (payload.PrefabIds.Length < 1 || payload.PrefabIds.Length > MaxPinPrefabs) return;
        if (!TrySanitizePinNote(payload.NoteText.ToString(), out string cleanNote, out _)) return;

        var catalog = FurniturePaletteState.Instance != null ? FurniturePaletteState.Instance.Catalog : null;
        if (catalog == null) return;

        int index = FindPinIndex(payload.PinId);
        if (index < 0) return;

        var updated = _pins[index];
        updated.PrefabIds.Clear();
        updated.SelectedCategory = default;
        for (int i = 0; i < payload.PrefabIds.Length; i++)
        {
            string id = payload.PrefabIds[i].ToString();
            if (updated.ContainsPrefab(id) || !catalog.TryGet(id, out _)) return;
            updated.PrefabIds.Add(new FixedString64Bytes(id));
        }

        updated.NoteText = new FixedString128Bytes(cleanNote);
        updated.Revision++;
        updated.PingNonce++;
        _pins[index] = updated;
    }

    /// <summary>
    /// PC client updates or clears a pin's text note (works even on empty pins with 0 prefabs).
    /// </summary>
    public bool UpdatePinNote(uint pinId, string noteText, out string error)
    {
        error = string.Empty;
        if (!IsSpawned || !IsClient || IsServer)
        {
            error = "Only the PC client can edit pin notes.";
            return false;
        }
        if (!TrySanitizePinNote(noteText, out string cleanNote, out error))
        {
            return false;
        }

        int index = FindPinIndex(pinId);
        if (index < 0)
        {
            error = "That pin no longer exists.";
            return false;
        }

        UpdatePinNoteRpc(pinId, new FixedString128Bytes(cleanNote));
        return true;
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    private void UpdatePinNoteRpc(uint pinId, FixedString128Bytes noteText, RpcParams rpcParams = default)
    {
        if (!IsSpawned || !IsServer || rpcParams.Receive.SenderClientId == NetworkManager.ServerClientId) return;
        if (!TrySanitizePinNote(noteText.ToString(), out string cleanNote, out _)) return;

        int index = FindPinIndex(pinId);
        if (index < 0) return;

        var updated = _pins[index];
        updated.NoteText = new FixedString128Bytes(cleanNote);
        updated.Revision++;
        if (!string.IsNullOrEmpty(cleanNote)) updated.PingNonce++;
        _pins[index] = updated;
    }

    /// <summary>
    /// VR client selects a furniture category on an empty pin, dynamically populating all items
    /// of that category for the DDC pull-string.
    /// </summary>
    public void RequestVRSelectCategory(uint pinId, uint expectedRevision, string category)
    {
        if (!IsSpawned || string.IsNullOrWhiteSpace(category)) return;
        SelectPinCategoryRpc(pinId, expectedRevision, new FixedString64Bytes(category.Trim()));
    }

    /// <summary>
    /// VR client deletes a pin (triggered by palm-up gesture on "None" in the empty-pin D-string).
    /// </summary>
    public void RequestVRDeletePin(uint pinId)
    {
        if (!IsSpawned) return;
        DeletePinFromVRRpc(pinId);
    }

    /// <summary>
    /// PC client sends a visual pulse + spatial audio ping on an existing pin to draw VR attention.
    /// </summary>
    public bool PingPin(uint pinId)
    {
        if (!IsSpawned || !IsClient || IsServer) return false;
        if (FindPinIndex(pinId) < 0) return false;

        PingPinRpc(pinId);
        return true;
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    private void PingPinRpc(uint pinId, RpcParams rpcParams = default)
    {
        if (!IsSpawned || !IsServer || rpcParams.Receive.SenderClientId == NetworkManager.ServerClientId) return;
        int index = FindPinIndex(pinId);
        if (index < 0) return;

        var updated = _pins[index];
        updated.PingNonce++;
        _pins[index] = updated;
    }

    /// <summary>
    /// PC client deletes an unwanted pin.
    /// </summary>
    public bool DeletePin(uint pinId)
    {
        if (!IsSpawned || !IsClient || IsServer) return false;
        if (FindPinIndex(pinId) < 0) return false;

        DeletePinFromPCRpc(pinId);
        return true;
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    private void DeletePinFromPCRpc(uint pinId, RpcParams rpcParams = default)
    {
        if (!IsSpawned || !IsServer || rpcParams.Receive.SenderClientId == NetworkManager.ServerClientId) return;
        int index = FindPinIndex(pinId);
        if (index < 0) return;

        _pins.RemoveAt(index);
    }

    /// <summary>
    /// VR client commits their DDC pull-string choice on a pin, converting it into real furniture.
    /// </summary>
    public void RequestCommitPinSelection(uint pinId, uint expectedRevision, string prefabId, float worldYawDegrees, int finishIndex)
    {
        if (!IsSpawned || string.IsNullOrEmpty(prefabId)) return;
        CommitPinSelectionRpc(pinId, expectedRevision, new FixedString64Bytes(prefabId), worldYawDegrees, finishIndex);
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    private void PlacePinRpc(Vector3 origin, Vector3 direction, RpcParams rpcParams = default)
    {
        ulong sender = rpcParams.Receive.SenderClientId;
        if (!IsServer || !IsSpawned || _pins.Count >= _maximumPins || !IsValidRay(origin, direction)) return;
        if (!NetworkManager.ConnectedClients.TryGetValue(sender, out var client) || client.PlayerObject == null) return;
        if (Vector3.Distance(origin, client.PlayerObject.transform.position) > _trackingTolerance) return;

        double now = Time.unscaledTimeAsDouble;
        if (_nextAllowed.TryGetValue(sender, out double next) && now < next) return;

        bool pc = sender != NetworkManager.ServerClientId;
        int hidden = LayerMask.NameToLayer("PCInvisible");
        int mask = pc && hidden >= 0 ? ~(1 << hidden) : ~0;
        if (!RaycastIgnoringPins(new Ray(origin, direction), pc ? _pcReach : _vrReach, mask, out var hit)) return;

        _nextAllowed[sender] = now + _minimumInterval;
        uint pinId = _nextPinId++;
        _pins.Add(new PinRecord
        {
            PinId = pinId,
            Position = hit.point,
            Normal = hit.normal,
            Author = sender,
            Revision = 0,
            PingNonce = 0
        });
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    private void CommitPinSelectionRpc(
        uint pinId,
        uint expectedRevision,
        FixedString64Bytes prefabId,
        float worldYawDegrees,
        int finishIndex,
        RpcParams rpcParams = default)
    {
        ulong sender = rpcParams.Receive.SenderClientId;
        if (!IsServer || !IsSpawned || sender != NetworkManager.ServerClientId) return;

        if (!NetworkManager.ConnectedClients.TryGetValue(sender, out var client) || client.PlayerObject == null)
        {
            SendCommitReply(sender, pinId, false, "VR player not connected.");
            return;
        }

        int index = FindPinIndex(pinId);
        if (index < 0)
        {
            SendCommitReply(sender, pinId, false, "Pin no longer exists.");
            return;
        }

        PinRecord pin = _pins[index];
        if (Vector3.Distance(client.PlayerObject.transform.position, pin.Position) > _vrCommitReach)
        {
            SendCommitReply(sender, pinId, false, "Move closer to the pin.");
            return;
        }

        if (pin.Revision != expectedRevision)
        {
            SendCommitReply(sender, pinId, false, "PC updated pin items.");
            return;
        }

        string id = prefabId.ToString();
        var catalog = FurniturePaletteState.Instance != null ? FurniturePaletteState.Instance.Catalog : null;
        if (catalog == null || !PinAllowsPrefab(pin, id, catalog) || !catalog.TryGet(id, out var entry) || entry.SpawnPrefab == null)
        {
            SendCommitReply(sender, pinId, false, "Item not available on this pin.");
            return;
        }

        if (float.IsNaN(worldYawDegrees) || float.IsInfinity(worldYawDegrees))
        {
            SendCommitReply(sender, pinId, false, "Invalid rotation.");
            return;
        }

        int clampedFinish = Mathf.Clamp(finishIndex, 0, NetworkFurnitureCustomizer.FinishNames.Length - 1);
        ComputeFurniturePose(entry, pin.Position, pin.Normal, worldYawDegrees, out Vector3 spawnPos, out Quaternion spawnRot);

        Transform ignorePinTransform = TryGetPinView(pinId, out var pinView) ? pinView.transform : null;
        if (!IsFurniturePoseClear(entry, spawnPos, spawnRot, _commitOverlaps, ignorePinTransform))
        {
            SendCommitReply(sender, pinId, false, "Space blocked by wall or object.");
            return;
        }

        GameObject spawned = null;
        try
        {
            spawned = Instantiate(entry.SpawnPrefab, spawnPos, spawnRot);
            var customizer = spawned.GetComponent<NetworkFurnitureCustomizer>();
            if (customizer != null)
            {
                customizer.SetInitialPinCustomization(entry.Id, clampedFinish);
            }

            var netObj = spawned.GetComponent<NetworkObject>();
            netObj.Spawn();

            // Consume the pin now that the real furniture object has replaced it.
            int removeIdx = FindPinIndex(pinId);
            if (removeIdx >= 0) _pins.RemoveAt(removeIdx);

            PinSpawnedAudioRpc(spawnPos);
            SendCommitReply(sender, pinId, true, string.Empty);
        }
        catch (Exception e)
        {
            if (spawned != null)
            {
                spawned.SetActive(false);
                Destroy(spawned);
            }
            Debug.LogException(e);
            SendCommitReply(sender, pinId, false, "Spawn failed.");
        }
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    private void SelectPinCategoryRpc(uint pinId, uint expectedRevision, FixedString64Bytes category, RpcParams rpcParams = default)
    {
        ulong sender = rpcParams.Receive.SenderClientId;
        if (!IsServer || !IsSpawned || sender != NetworkManager.ServerClientId) return;
        if (!NetworkManager.ConnectedClients.TryGetValue(sender, out var client) || client.PlayerObject == null) return;

        int index = FindPinIndex(pinId);
        if (index < 0) return;

        PinRecord pin = _pins[index];
        if (pin.HasPrefabs || pin.Revision != expectedRevision) return;
        if (Vector3.Distance(client.PlayerObject.transform.position, pin.Position) > _vrCommitReach) return;

        var catalog = FurniturePaletteState.Instance != null ? FurniturePaletteState.Instance.Catalog : null;
        if (catalog == null) return;

        string requested = category.ToString().Trim();
        string canonical = null;
        var entries = catalog.Entries;
        for (int i = 0; i < entries.Count; i++)
        {
            if (string.Equals(entries[i].Category, requested, StringComparison.OrdinalIgnoreCase))
            {
                canonical = entries[i].Category;
                break;
            }
        }
        if (string.IsNullOrEmpty(canonical)) return;

        pin.PrefabIds.Clear();
        pin.SelectedCategory = new FixedString64Bytes(canonical);
        pin.Revision++;
        pin.PingNonce++;
        _pins[index] = pin;
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    private void DeletePinFromVRRpc(uint pinId, RpcParams rpcParams = default)
    {
        ulong sender = rpcParams.Receive.SenderClientId;
        if (!IsServer || !IsSpawned || sender != NetworkManager.ServerClientId) return;
        if (!NetworkManager.ConnectedClients.TryGetValue(sender, out var client) || client.PlayerObject == null) return;

        int index = FindPinIndex(pinId);
        if (index < 0) return;

        if (Vector3.Distance(client.PlayerObject.transform.position, _pins[index].Position) > _vrCommitReach) return;
        _pins.RemoveAt(index);
    }

    private void SendCommitReply(ulong targetClientId, uint pinId, bool success, string message)
    {
        PinCommitReplyRpc(targetClientId, pinId, success, new FixedString128Bytes(message ?? string.Empty));
    }

    [Rpc(SendTo.ClientsAndHost)]
    private void PinCommitReplyRpc(ulong targetClientId, uint pinId, bool success, FixedString128Bytes message)
    {
        if (NetworkManager == null || NetworkManager.LocalClientId != targetClientId) return;
        PinCommitReplied?.Invoke(pinId, success, message.ToString());
    }

    [Rpc(SendTo.ClientsAndHost)]
    private void PinSpawnedAudioRpc(Vector3 position)
    {
        SoundEffectsManager.PlayPlace(position);
    }

    private int FindPinIndex(uint pinId)
    {
        if (_pins == null) return -1;
        for (int i = 0; i < _pins.Count; i++)
        {
            if (_pins[i].PinId == pinId) return i;
        }
        return -1;
    }

    private void OnPinsChanged(NetworkListEvent<PinRecord> change)
    {
        SyncViews(playEvents: true);
        if (change.Type == NetworkListEvent<PinRecord>.EventType.Add)
        {
            SoundEffectsManager.PlayPinPlace(change.Value.Position);
        }
        PinsChanged?.Invoke();
    }

    private void SyncViews(bool playEvents)
    {
        if (_pinPrefab == null || _pins == null) return;
        if (_viewRoot == null) _viewRoot = new GameObject("SharedScenePins");

        _activeIdsScratch.Clear();
        for (int i = 0; i < _pins.Count; i++)
        {
            PinRecord pin = _pins[i];
            _activeIdsScratch.Add(pin.PinId);

            if (!_viewsById.TryGetValue(pin.PinId, out var target) || target == null)
            {
                Quaternion rot = Quaternion.FromToRotation(Vector3.up, pin.Normal);
                var view = Instantiate(_pinPrefab, pin.Position + pin.Normal * _surfaceOffset, rot, _viewRoot.transform);
                view.name = "ScenePin_" + pin.PinId;
                target = view.GetComponent<ScenePinTarget>();
                if (target == null) target = view.AddComponent<ScenePinTarget>();
                target.Initialize(pin, ResolveBadgeFont());
                _viewsById[pin.PinId] = target;
                _lastPingNonceById[pin.PinId] = pin.PingNonce;

                if (_pcSelectedPinId.HasValue && _pcSelectedPinId.Value == pin.PinId) target.SetPCSelected(true);
                if (_pcHoveredPinId.HasValue && _pcHoveredPinId.Value == pin.PinId) target.SetPCHovered(true);
            }
            else
            {
                bool pinged = playEvents &&
                              _lastPingNonceById.TryGetValue(pin.PinId, out uint prevNonce) &&
                              pin.PingNonce > prevNonce;
                _lastPingNonceById[pin.PinId] = pin.PingNonce;
                target.ApplyRecord(pin, triggerPing: pinged);
                if (pinged)
                {
                    SoundEffectsManager.PlayPinPlace(pin.Position);
                }
            }
        }

        _staleIdsScratch.Clear();
        foreach (var pair in _viewsById)
        {
            if (!_activeIdsScratch.Contains(pair.Key))
            {
                _staleIdsScratch.Add(pair.Key);
            }
        }

        for (int i = 0; i < _staleIdsScratch.Count; i++)
        {
            uint staleId = _staleIdsScratch[i];
            if (_viewsById.TryGetValue(staleId, out var view) && view != null)
            {
                Destroy(view.gameObject);
            }
            _viewsById.Remove(staleId);
            _lastPingNonceById.Remove(staleId);
            if (_pcSelectedPinId == staleId) _pcSelectedPinId = null;
            if (_pcHoveredPinId == staleId) _pcHoveredPinId = null;
        }
    }

    private TMP_FontAsset ResolveBadgeFont()
    {
        if (_badgeFont != null) return _badgeFont;
        return TMP_Settings.defaultFontAsset;
    }

    private void OnDisconnected(ulong client)
    {
        _nextAllowed.Remove(client);
    }

    public override void OnNetworkDespawn()
    {
        _pins.OnListChanged -= OnPinsChanged;
        if (IsServer && NetworkManager != null) NetworkManager.OnClientDisconnectCallback -= OnDisconnected;
        if (Instance == this) Instance = null;
        if (_viewRoot != null) Destroy(_viewRoot);
        _viewRoot = null;
        _viewsById.Clear();
        _lastPingNonceById.Clear();
        _nextAllowed.Clear();
        _pcSelectedPinId = null;
        _pcHoveredPinId = null;
    }

    public override void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (_viewRoot != null) Destroy(_viewRoot);
        _pins?.Dispose();
        base.OnDestroy();
    }
}
