using UnityEngine;
using System;
using System.Collections.Generic;

[RequireComponent(typeof(Unity.Netcode.NetworkObject), typeof(BoxCollider))]
public class NetworkFurnitureCustomizer : Unity.Netcode.NetworkBehaviour
{
    [SerializeField] private string _initialModelId;
    [SerializeField] private Transform _modelRoot;
    [SerializeField] private GameObject _handlePrefab;
    [SerializeField] private UnityEngine.Material _ropeMaterial;
    [SerializeField] private UnityEngine.Material[] _finishes;
    [SerializeField] private TMPro.TMP_FontAsset _labelFont;
    [SerializeField] private float _restDistance = 0.36f, _switchDistance = 1.2f, _handleRadius = 0.045f, _paintReach = 8f;

    private static readonly string[] PairLabels = { "Size", "Material", "Cycle" };

    public void SetInitialModelId(string id) { _initialModelId = id; }

    public struct Settings : Unity.Netcode.INetworkSerializable, IEquatable<Settings>
    {
        public Unity.Collections.FixedString64Bytes Model;
        public uint Revision;
        public float Size;
        public int Finish;
        public byte Blocked;
        public void NetworkSerialize<T>(Unity.Netcode.BufferSerializer<T> s) where T : Unity.Netcode.IReaderWriter
        {
            s.SerializeValue(ref Model);
            s.SerializeValue(ref Revision);
            s.SerializeValue(ref Size);
            s.SerializeValue(ref Finish);
            s.SerializeValue(ref Blocked);
        }
        public bool Equals(Settings b) => Model.Equals(b.Model) && Revision == b.Revision && Size == b.Size && Finish == b.Finish && Blocked == b.Blocked;
    }

    public struct Handles : Unity.Netcode.INetworkSerializable, IEquatable<Handles>
    {
        public Vector3 Offset;
        public Unity.Collections.FixedList128Bytes<Vector3> Points;
        public Unity.Collections.FixedList64Bytes<ulong> Owners;
        public void NetworkSerialize<T>(Unity.Netcode.BufferSerializer<T> s) where T : Unity.Netcode.IReaderWriter
        {
            s.SerializeValue(ref Offset);
            byte n = (byte)Points.Length;
            s.SerializeValue(ref n);
            if (n != 0 && n != 6) throw new InvalidOperationException("Invalid handles");
            if (s.IsReader) { Points.Clear(); Owners.Clear(); }
            for (int i = 0; i < n; i++)
            {
                Vector3 p = s.IsReader ? Vector3.zero : Points[i];
                ulong o = s.IsReader ? 0 : Owners[i];
                s.SerializeValue(ref p);
                s.SerializeValue(ref o);
                if (s.IsReader) { Points.Add(p); Owners.Add(o); }
            }
        }
        public bool Equals(Handles b)
        {
            if (Offset != b.Offset || Points.Length != b.Points.Length) return false;
            for (int i = 0; i < Points.Length; i++) if (Points[i] != b.Points[i] || Owners[i] != b.Owners[i]) return false;
            return true;
        }
    }

    public struct PartPaint : Unity.Netcode.INetworkSerializable, IEquatable<PartPaint>
    {
        public int Part, Slot;
        public uint Revision;
        public Color Color;
        public void NetworkSerialize<T>(Unity.Netcode.BufferSerializer<T> s) where T : Unity.Netcode.IReaderWriter
        {
            s.SerializeValue(ref Part);
            s.SerializeValue(ref Slot);
            s.SerializeValue(ref Revision);
            s.SerializeValue(ref Color);
        }
        public bool Equals(PartPaint b) => Part == b.Part && Slot == b.Slot && Revision == b.Revision && Color.Equals(b.Color);
    }

    private class Part
    {
        public MeshRenderer Renderer;
        public UnityEngine.Material[] Original;
        public Vector3[] Vertices;
        public int[][] Triangles;
    }

    private readonly Unity.Netcode.NetworkVariable<Settings> _settings = new Unity.Netcode.NetworkVariable<Settings>();
    private readonly Unity.Netcode.NetworkVariable<Handles> _handles = new Unity.Netcode.NetworkVariable<Handles>();
    private Unity.Netcode.NetworkList<PartPaint> _paints;
    private readonly List<Part> _parts = new List<Part>();
    private readonly List<FurnitureCatalog.Entry> _category = new List<FurnitureCatalog.Entry>();
    private readonly Collider[] _overlaps = new Collider[128];
    private readonly double[] _leases = new double[6];
    private BoxCollider _box;
    private Unity.Netcode.Components.NetworkTransform _networkTransform;
    private Vector3 _baseScale;
    private Settings _applied;
    private bool _hasApplied, _wasEditing;
    private GameObject _gizmo;
    private readonly List<GameObject> _spheres = new List<GameObject>();
    private readonly List<LineRenderer> _ropes = new List<LineRenderer>();
    private readonly List<TMPro.TextMeshPro> _labels = new List<TMPro.TextMeshPro>();

    private FurnitureCatalog Catalog => FurniturePaletteState.Instance != null ? FurniturePaletteState.Instance.Catalog : null;
    public bool IsEditing => FurnitureEditSession.Instance != null && FurnitureEditSession.Instance.SelectedObject == gameObject;

    private void Awake()
    {
        if (_modelRoot == null)
            foreach (Transform child in transform)
                if (child.name == "Model") { _modelRoot = child; break; }

        if (_modelRoot != null)
        {
            var visuals = new List<Transform>();
            foreach (Transform child in transform)
                if (child != _modelRoot && child.GetComponentInChildren<MeshFilter>(true) != null && child.GetComponentInChildren<Unity.Netcode.NetworkObject>(true) == null)
                    visuals.Add(child);
            foreach (var visual in visuals) visual.SetParent(_modelRoot, true);
        }

        _paints = new Unity.Netcode.NetworkList<PartPaint>();
        _box = GetComponent<BoxCollider>();
        _networkTransform = GetComponent<Unity.Netcode.Components.NetworkTransform>();
        _baseScale = transform.localScale;
        _networkTransform.SyncScaleX = _networkTransform.SyncScaleY = _networkTransform.SyncScaleZ = true;
    }

    public override void OnNetworkSpawn()
    {
        _settings.OnValueChanged += OnSettings;
        _paints.OnListChanged += OnPaints;
    }

    private void OnSettings(Settings a, Settings b) { ApplySettings(); }
    private void OnPaints(Unity.Netcode.NetworkListEvent<PartPaint> e) { ApplyPaints(); }

    private void Update()
    {
        if (!IsSpawned) return;

        if (IsServer && _settings.Value.Revision == 0 && Catalog != null)
        {
            string id = _initialModelId;
            if (string.IsNullOrEmpty(id) && _modelRoot != null && _modelRoot.childCount > 0)
                foreach (var item in Catalog.Entries)
                    if (_modelRoot.GetChild(0).name.Replace("(Clone)", "").Trim() == item.DisplayName) { id = item.Id; break; }

            if (Catalog.TryGet(id ?? "", out var entry))
            {
                GeometryClear(entry.Bounds, 1, out var position);
                _box.center = entry.Bounds.center;
                _box.size = entry.Bounds.size;
                _networkTransform.Teleport(position, transform.rotation, _baseScale);
                _settings.Value = new Settings { Model = new Unity.Collections.FixedString64Bytes(entry.Id), Revision = 1, Size = 1, Finish = 0 };
            }
        }

        if (_settings.Value.Revision > 0 && (!_hasApplied || !_applied.Equals(_settings.Value))) ApplySettings();

        bool editing = IsEditing;
        if (IsServer && editing && (!_wasEditing || _handles.Value.Points.Length != 6) && _settings.Value.Revision > 0) ResetHandles();
        if (IsServer && !editing && _wasEditing) ReleaseAllHandles();
        _wasEditing = editing;

        if (IsServer && _handles.Value.Points.Length == 6)
        {
            var h = _handles.Value;
            bool changed = false;
            for (int i = 0; i < 6; i++)
                if (h.Owners[i] != ulong.MaxValue && Time.unscaledTimeAsDouble > _leases[i]) { h.Owners[i] = ulong.MaxValue; changed = true; }
            if (changed) _handles.Value = h;
        }

        if (editing && _handles.Value.Points.Length == 6) DrawHandles();
        else if (_gizmo != null) ClearGizmo();
    }

    private void LateUpdate()
    {
        if (_labels.Count == 0) return;
        Camera activeCam = Camera.main;
        if (activeCam == null) return;
        Quaternion lookRot = activeCam.transform.rotation;
        for (int i = 0; i < _labels.Count; i++)
        {
            if (_labels[i] != null) _labels[i].transform.rotation = lookRot;
        }
    }

    private void ClearGizmo()
    {
        if (_gizmo != null) Destroy(_gizmo);
        _gizmo = null;
        _spheres.Clear();
        _ropes.Clear();
        _labels.Clear();
    }

    private void BuildCategory(string id)
    {
        _category.Clear();
        if (Catalog == null || !Catalog.TryGet(id, out var current)) return;
        foreach (var item in Catalog.Entries)
            if (item.Category == current.Category) _category.Add(item);
    }

    private void ResetHandles()
    {
        BuildCategory(_settings.Value.Model.ToString());
        int index = _category.FindIndex(x => x.Id == _settings.Value.Model.ToString());
        var h = new Handles { Offset = new Vector3(0, (_box.center.y + _box.size.y * 0.5f) * transform.localScale.y + 0.3f, 0) };

        const float anchorRadius = 0.22f;
        for (int pair = 0; pair < 3; pair++)
        {
            float distance = pair == 0
                ? _restDistance * _settings.Value.Size
                : pair == 1
                    ? (_settings.Value.Finish + 0.5f) / 4f * _switchDistance
                    : Mathf.Max(0.08f, (index + 0.5f) / Mathf.Max(1, _category.Count) * _switchDistance);

            // Spawn each handle pair 120 degrees apart around the Y axis (0°: Size, 120°: Material, 240°: Cycle)
            float angleRad = pair * 120f * Mathf.Deg2Rad;
            Vector3 dir = new Vector3(Mathf.Cos(angleRad), 0f, Mathf.Sin(angleRad));

            h.Points.Add(dir * anchorRadius);
            h.Points.Add(dir * (anchorRadius + distance));
            h.Owners.Add(ulong.MaxValue);
            h.Owners.Add(ulong.MaxValue);
        }

        _handles.Value = h;
    }

    private void ReleaseAllHandles()
    {
        var h = _handles.Value;
        for (int i = 0; i < h.Owners.Length; i++) h.Owners[i] = ulong.MaxValue;
        _handles.Value = h;
    }

    public Vector3 HandleOrigin => transform.position + transform.rotation * _handles.Value.Offset;
    public Vector3 HandlePosition(int i) => transform.position + transform.rotation * (_handles.Value.Offset + _handles.Value.Points[i]);
    public bool OwnsHandle(int i) => IsSpawned && _handles.Value.Owners.Length == 6 && _handles.Value.Owners[i] == NetworkManager.LocalClientId;
    public void RequestHandle(int i, bool begin, Ray ray) { HandleRequestRpc(i, begin, ray.origin, ray.direction); }
    public void MoveHandle(int i, Vector3 world) { MoveHandleRpc(i, Quaternion.Inverse(transform.rotation) * (world - transform.position) - _handles.Value.Offset); }

    [Unity.Netcode.Rpc(Unity.Netcode.SendTo.Server, RequireOwnership = false)]
    private void HandleRequestRpc(int i, bool begin, Vector3 origin, Vector3 direction, Unity.Netcode.RpcParams rpc = default)
    {
        ulong sender = rpc.Receive.SenderClientId;
        var h = _handles.Value;
        if (i < 0 || i >= 6 || h.Points.Length != 6 || ((i % 2 == 0) != (sender == Unity.Netcode.NetworkManager.ServerClientId))) return;
        if (!begin) { if (h.Owners[i] == sender) { h.Owners[i] = ulong.MaxValue; _handles.Value = h; } return; }
        if (!IsEditing || h.Owners[i] != ulong.MaxValue || !SharedScenePins.IsValidRay(origin, direction)) return;
        if (!NetworkManager.ConnectedClients.TryGetValue(sender, out var client) || client.PlayerObject == null || Vector3.Distance(origin, client.PlayerObject.transform.position) > 12) return;

        Vector3 target = HandlePosition(i);
        float along = Vector3.Dot(target - origin, direction);
        float reach = sender == 0 ? 40 : 8;
        float hitTolerance = (i % 2 == 0) ? _handleRadius * 3f + 0.12f : _handleRadius + 0.115f;
        if (along < 0 || along > reach || Vector3.Distance(origin + direction * along, target) > hitTolerance) return;

        int hiddenLayer = LayerMask.NameToLayer("PCInvisible");
        int mask = sender == Unity.Netcode.NetworkManager.ServerClientId && hiddenLayer >= 0 ? ~(1 << hiddenLayer) : ~0;
        if (Physics.Raycast(origin, direction, out var hit, along - 0.1f, mask, QueryTriggerInteraction.Ignore)) return;

        h.Owners[i] = sender;
        _leases[i] = Time.unscaledTimeAsDouble + 2;
        _handles.Value = h;
    }

    [Unity.Netcode.Rpc(Unity.Netcode.SendTo.Server, RequireOwnership = false)]
    private void MoveHandleRpc(int i, Vector3 point, Unity.Netcode.RpcParams rpc = default)
    {
        var h = _handles.Value;
        if (!IsEditing || i < 0 || i >= 6 || h.Owners.Length != 6 || h.Owners[i] != rpc.Receive.SenderClientId || !NetworkWallPaintState.IsFinite(point) || point.magnitude > 3) return;
        h.Points[i] = point;
        _leases[i] = Time.unscaledTimeAsDouble + 2;
        _handles.Value = h;
        ApplyDistance(i / 2);
    }

    private bool GeometryClear(Bounds bounds, float factor, out Vector3 position)
    {
        Vector3 oldScale = transform.localScale, newScale = _baseScale * factor;
        Vector3 center = transform.position + transform.rotation * Vector3.Scale(_box.center, oldScale);
        float bottom = transform.position.y + (_box.center.y - _box.size.y * 0.5f) * oldScale.y;
        position = center - transform.rotation * Vector3.Scale(bounds.center, newScale);
        position.y = bottom - (bounds.center.y - bounds.extents.y) * newScale.y;

        var half = Vector3.Scale(bounds.extents, newScale);
        int n = Physics.OverlapBoxNonAlloc(position + transform.rotation * Vector3.Scale(bounds.center, newScale), Vector3.Max(half - Vector3.one * 0.01f, Vector3.one * 0.001f), _overlaps, transform.rotation, ~0, QueryTriggerInteraction.Ignore);
        if (n == _overlaps.Length) return false;
        for (int i = 0; i < n; i++) if (!_overlaps[i].transform.IsChildOf(transform)) return false;

        Vector3 gizmo = position + transform.rotation * new Vector3(0, (bounds.center.y + bounds.extents.y) * newScale.y + 0.3f, 0);
        n = Physics.OverlapSphereNonAlloc(gizmo, 0.06f, _overlaps, ~0, QueryTriggerInteraction.Ignore);
        if (n == _overlaps.Length) return false;
        for (int i = 0; i < n; i++) if (!_overlaps[i].transform.IsChildOf(transform)) return false;
        return true;
    }

    private void ApplyDistance(int pair)
    {
        var h = _handles.Value;
        float distance = Vector3.Distance(h.Points[pair * 2], h.Points[pair * 2 + 1]);
        var next = _settings.Value;
        bool allowed = true;
        Vector3 position = transform.position;

        if (pair == 0)
        {
            float factor = Mathf.Clamp(distance / _restDistance, 0.25f, 3f);
            allowed = GeometryClear(new Bounds(_box.center, _box.size), factor, out position);
            if (allowed)
            {
                next.Size = factor;
                _networkTransform.Teleport(position, transform.rotation, _baseScale * factor);
            }
        }
        else if (pair == 1)
        {
            next.Finish = Mathf.Clamp(Mathf.FloorToInt(distance / _switchDistance * 4), 0, 3);
        }
        else
        {
            BuildCategory(next.Model.ToString());
            if (_category.Count == 0) return;
            int index = Mathf.Clamp(Mathf.FloorToInt(distance / _switchDistance * _category.Count), 0, _category.Count - 1);
            var item = _category[index];
            if (item.Id != next.Model.ToString())
            {
                allowed = GeometryClear(item.Bounds, next.Size, out position);
                if (allowed)
                {
                    next.Model = new Unity.Collections.FixedString64Bytes(item.Id);
                    next.Revision++;
                    _box.center = item.Bounds.center;
                    _box.size = item.Bounds.size;
                    _networkTransform.Teleport(position, transform.rotation, _baseScale * next.Size);
                    _paints.Clear();
                }
            }
        }

        if (allowed && pair != 1)
        {
            var updated = _handles.Value;
            updated.Offset = new Vector3(0, (_box.center.y + _box.size.y * 0.5f) * (_baseScale.y * next.Size) + 0.3f, 0);
            _handles.Value = updated;
        }

        next.Blocked = allowed ? (byte)(next.Blocked & ~(1 << pair)) : (byte)(next.Blocked | (1 << pair));
        _settings.Value = next;
    }

    private void ApplySettings()
    {
        var state = _settings.Value;
        if (state.Revision == 0 || Catalog == null || !Catalog.TryGet(state.Model.ToString(), out var entry) || _modelRoot == null) return;

        bool modelChanged = !_hasApplied || !_applied.Model.Equals(state.Model);
        if (modelChanged)
        {
            for (int i = _modelRoot.childCount - 1; i >= 0; i--)
            {
                var old = _modelRoot.GetChild(i).gameObject;
                old.SetActive(false);
                old.transform.SetParent(null, true);
                Destroy(old);
            }
            Instantiate(entry.PreviewPrefab, _modelRoot, false);
            _box.center = entry.Bounds.center;
            _box.size = entry.Bounds.size;
        }

        if (!_hasApplied || modelChanged)
        {
            _parts.Clear();
            var renderers = _modelRoot.GetComponentsInChildren<MeshRenderer>(true);
            Array.Sort(renderers, (a, b) => string.CompareOrdinal(Path(a.transform), Path(b.transform)));
            foreach (var renderer in renderers)
            {
                var filter = renderer.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null) continue;
                var mesh = filter.sharedMesh;
                var part = new Part { Renderer = renderer, Original = renderer.sharedMaterials };
                if (mesh.isReadable)
                {
                    part.Vertices = mesh.vertices;
                    part.Triangles = new int[mesh.subMeshCount][];
                    for (int s = 0; s < mesh.subMeshCount; s++) part.Triangles[s] = mesh.GetTriangles(s);
                }
                _parts.Add(part);
            }
        }

        foreach (var part in _parts)
        {
            var materials = (UnityEngine.Material[])part.Original.Clone();
            if (state.Finish > 0 && _finishes != null && _finishes.Length >= state.Finish)
                for (int i = 0; i < materials.Length; i++) materials[i] = _finishes[state.Finish - 1];
            part.Renderer.sharedMaterials = materials;
        }

        _applied = state;
        _hasApplied = true;
        ApplyPaints();
    }

    private string Path(Transform t)
    {
        string p = t.name;
        while (t.parent != null && t.parent != _modelRoot) { t = t.parent; p = t.name + "/" + p; }
        return p;
    }

    private void ApplyPaints()
    {
        foreach (var part in _parts)
            for (int s = 0; s < part.Renderer.sharedMaterials.Length; s++) part.Renderer.SetPropertyBlock(null, s);

        foreach (var paint in _paints)
            if (paint.Revision == _settings.Value.Revision && paint.Part >= 0 && paint.Part < _parts.Count && paint.Slot >= 0 && paint.Slot < _parts[paint.Part].Renderer.sharedMaterials.Length)
            {
                var block = new MaterialPropertyBlock();
                block.SetColor("_BaseColor", paint.Color);
                block.SetColor("_Color", paint.Color);
                _parts[paint.Part].Renderer.SetPropertyBlock(block, paint.Slot);
            }
    }

    private void DrawHandles()
    {
        if (_handlePrefab == null || _ropeMaterial == null) return;

        if (_gizmo == null)
        {
            _gizmo = new GameObject("FurnitureEditHandles");
            for (int i = 0; i < 6; i++)
            {
                bool isBluePC = (i % 2 == 0);
                float scaleMultiplier = isBluePC ? 3f : 1f;

                var sphere = Instantiate(_handlePrefab, _gizmo.transform);
                sphere.transform.localScale = Vector3.one * (_handleRadius * 2f * scaleMultiplier);
                sphere.AddComponent<SphereCollider>().isTrigger = true;
                sphere.AddComponent<FurnitureControlHandle>().Initialize(NetworkObject, i);

                var block = new MaterialPropertyBlock();
                block.SetColor("_BaseColor", isBluePC ? new Color(0.15f, 0.5f, 1f) : new Color(1f, 0.45f, 0.1f));
                sphere.GetComponent<MeshRenderer>().SetPropertyBlock(block);
                _spheres.Add(sphere);
            }

            for (int pair = 0; pair < 3; pair++)
            {
                var go = new GameObject("ControlRope");
                go.transform.SetParent(_gizmo.transform, false);
                var line = go.AddComponent<LineRenderer>();
                line.sharedMaterial = _ropeMaterial;
                line.positionCount = 2;
                line.useWorldSpace = true;
                line.alignment = LineAlignment.View;
                line.startWidth = line.endWidth = 1;
                _ropes.Add(line);

                var labelGo = new GameObject("HandleLabel_" + PairLabels[pair]);
                labelGo.transform.SetParent(_gizmo.transform, false);
                var tmp = labelGo.AddComponent<TMPro.TextMeshPro>();
                if (_labelFont != null) tmp.font = _labelFont;
                tmp.text = PairLabels[pair];
                tmp.fontSize = 1.6f;
                tmp.alignment = TMPro.TextAlignmentOptions.Center;
                tmp.color = Color.white;
                tmp.outlineWidth = 0.2f;
                tmp.outlineColor = Color.black;
                tmp.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
                _labels.Add(tmp);
            }
        }

        for (int i = 0; i < 6; i++) _spheres[i].transform.position = HandlePosition(i);

        for (int pair = 0; pair < 3; pair++)
        {
            var line = _ropes[pair];
            Vector3 a = HandlePosition(pair * 2), b = HandlePosition(pair * 2 + 1);
            line.SetPosition(0, a);
            line.SetPosition(1, b);
            line.widthMultiplier = Math.Max(0.002f, 0.012f / (1 + Vector3.Distance(a, b)));
            var block = new MaterialPropertyBlock();
            block.SetColor("_BaseColor", (_settings.Value.Blocked & (1 << pair)) != 0 ? Color.red : pair == 0 ? Color.green : pair == 1 ? Color.cyan : Color.magenta);
            line.SetPropertyBlock(block);

            if (pair < _labels.Count && _labels[pair] != null)
            {
                Vector3 midpoint = (a + b) * 0.5f;
                _labels[pair].transform.position = midpoint + Vector3.up * 0.16f;
            }
        }
    }

    public void RequestPaint(Ray ray, Color color) { PaintRpc(ray.origin, ray.direction, color); }

    [Unity.Netcode.Rpc(Unity.Netcode.SendTo.Server, RequireOwnership = false)]
    private void PaintRpc(Vector3 origin, Vector3 direction, Color color, Unity.Netcode.RpcParams rpc = default)
    {
        ulong sender = rpc.Receive.SenderClientId;
        if (sender == 0 || !SharedScenePins.IsValidRay(origin, direction) || !NetworkManager.ConnectedClients.TryGetValue(sender, out var client) || client.PlayerObject == null || Vector3.Distance(origin, client.PlayerObject.transform.position) > 12) return;
        if (!NetworkWallPaintState.IsFinite(new Vector3(color.r, color.g, color.b)) || float.IsNaN(color.a) || float.IsInfinity(color.a)) return;
        if (!Physics.Raycast(origin, direction, out var hit, _paintReach, ~0, QueryTriggerInteraction.Ignore) || hit.collider.GetComponentInParent<NetworkFurnitureCustomizer>() != this) return;
        if (!PaintHit(origin, direction, out int part, out int slot)) return;

        var paint = new PartPaint { Part = part, Slot = slot, Revision = _settings.Value.Revision, Color = new Color(Mathf.Clamp01(color.r), Mathf.Clamp01(color.g), Mathf.Clamp01(color.b), 1) };
        for (int i = 0; i < _paints.Count; i++)
            if (_paints[i].Part == part && _paints[i].Slot == slot) { _paints[i] = paint; return; }
        _paints.Add(paint);
    }

    private bool PaintHit(Vector3 origin, Vector3 direction, out int partIndex, out int slot)
    {
        partIndex = -1;
        slot = -1;
        float nearest = _paintReach;
        for (int p = 0; p < _parts.Count; p++)
        {
            var part = _parts[p];
            if (part.Vertices == null) continue;
            var t = part.Renderer.transform;
            Vector3 o = t.InverseTransformPoint(origin), d = t.InverseTransformVector(direction);
            for (int s = 0; s < part.Triangles.Length; s++)
                for (int i = 0; i < part.Triangles[s].Length; i += 3)
                {
                    var tris = part.Triangles[s];
                    Vector3 a = part.Vertices[tris[i]], e1 = part.Vertices[tris[i + 1]] - a, e2 = part.Vertices[tris[i + 2]] - a;
                    Vector3 h = Vector3.Cross(d, e2);
                    float det = Vector3.Dot(e1, h);
                    if (Mathf.Abs(det) < 0.000001f) continue;
                    float inv = 1 / det;
                    Vector3 q = o - a;
                    float u = Vector3.Dot(q, h) * inv;
                    if (u < 0 || u > 1) continue;
                    Vector3 cross = Vector3.Cross(q, e1);
                    float v = Vector3.Dot(d, cross) * inv;
                    if (v < 0 || u + v > 1) continue;
                    float distance = Vector3.Dot(e2, cross) * inv;
                    if (distance >= 0 && distance < nearest)
                    {
                        nearest = distance;
                        partIndex = p;
                        slot = Mathf.Min(s, part.Original.Length - 1);
                    }
                }
        }
        return partIndex >= 0 && slot >= 0;
    }

    public override void OnNetworkDespawn()
    {
        _settings.OnValueChanged -= OnSettings;
        _paints.OnListChanged -= OnPaints;
        ClearGizmo();
    }

    public override void OnDestroy()
    {
        ClearGizmo();
        _paints?.Dispose();
        base.OnDestroy();
    }
}