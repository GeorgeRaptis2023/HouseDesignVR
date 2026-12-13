using UnityEngine;
using System;
using System.Collections.Generic;

[RequireComponent(typeof(Unity.Netcode.NetworkObject), typeof(BoxCollider))]
public class NetworkFurnitureCustomizer : Unity.Netcode.NetworkBehaviour
{
    public static readonly string[] FinishNames = { "Original", "Matte", "Gloss", "Metal" };
    public static readonly string[] TintNames = { "Original", "White", "Oak", "Charcoal", "Sage", "Navy" };
    public static readonly Color[] TintColors =
    {
        Color.white,
        new Color(0.95f, 0.93f, 0.89f, 1f),
        new Color(0.76f, 0.56f, 0.36f, 1f),
        new Color(0.24f, 0.26f, 0.29f, 1f),
        new Color(0.55f, 0.68f, 0.57f, 1f),
        new Color(0.22f, 0.32f, 0.50f, 1f)
    };

    public const float MinSize = 0.5f;
    public const float MaxSize = 2.0f;

    [SerializeField] private string _initialModelId;
    [SerializeField] private Transform _modelRoot;
    [SerializeField] private UnityEngine.Material _ropeMaterial;
    [SerializeField] private UnityEngine.Material[] _finishes;
    [SerializeField] private float _paintReach = 8f;
    [SerializeField] private float _vrCustomizeReach = 18f;
    private int _initialFinish;

    public void SetInitialModelId(string id) { _initialModelId = id; }
    public void SetInitialPinCustomization(string modelId, int finishIndex)
    {
        _initialModelId = modelId;
        _initialFinish = Mathf.Clamp(finishIndex, 0, FinishNames.Length - 1);
    }
    public UnityEngine.Material GetFinishMaterial(int finishIndex)
    {
        if (finishIndex <= 0 || _finishes == null || finishIndex > _finishes.Length) return null;
        return _finishes[finishIndex - 1];
    }
    public UnityEngine.Material RopeMaterial => _ropeMaterial;
    public int FinishCount => FinishNames.Length;
    public int TintCount => TintNames.Length;
    public int CurrentFinish => IsSpawned ? Mathf.Clamp(_settings.Value.Finish, 0, FinishNames.Length - 1) : 0;
    public string CurrentFinishName => FinishNames[CurrentFinish];
    public int CurrentTint => IsSpawned ? Mathf.Clamp(_settings.Value.Tint, 0, TintNames.Length - 1) : 0;
    public string CurrentTintName => TintNames[CurrentTint];
    public float CurrentSize => IsSpawned && _settings.Value.Size > 0.01f ? Mathf.Clamp(_settings.Value.Size, MinSize, MaxSize) : 1f;
    public string CurrentModelId => IsSpawned ? _settings.Value.Model.ToString() : (_initialModelId ?? "");
    public string CurrentModelName
    {
        get
        {
            if (Catalog != null && Catalog.TryGet(CurrentModelId, out var entry)) return entry.DisplayName;
            return string.IsNullOrEmpty(CurrentModelId) ? "Model" : CurrentModelId;
        }
    }
    public bool HasLocalPreview => _localFinishPreview.HasValue || _localTintPreview.HasValue || _localSizePreview.HasValue ||
        !string.IsNullOrEmpty(_localModelPreviewId) || Mathf.Abs(_localYawPreview) > 0.01f;

    public struct Settings : Unity.Netcode.INetworkSerializable, IEquatable<Settings>
    {
        public Unity.Collections.FixedString64Bytes Model;
        public uint Revision;
        public float Size;
        public int Finish;
        public int Tint;
        public byte Blocked;
        public void NetworkSerialize<T>(Unity.Netcode.BufferSerializer<T> s) where T : Unity.Netcode.IReaderWriter
        {
            s.SerializeValue(ref Model);
            s.SerializeValue(ref Revision);
            s.SerializeValue(ref Size);
            s.SerializeValue(ref Finish);
            s.SerializeValue(ref Tint);
            s.SerializeValue(ref Blocked);
        }
        public bool Equals(Settings b) =>
            Model.Equals(b.Model) && Revision == b.Revision && Size == b.Size &&
            Finish == b.Finish && Tint == b.Tint && Blocked == b.Blocked;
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
    private Unity.Netcode.NetworkList<PartPaint> _paints;
    private readonly List<Part> _parts = new List<Part>();
    private readonly List<FurnitureCatalog.Entry> _categoryScratch = new List<FurnitureCatalog.Entry>();
    private readonly Collider[] _overlaps = new Collider[128];
    private BoxCollider _box;
    private Unity.Netcode.Components.NetworkTransform _networkTransform;
    private Vector3 _baseScale;
    private Settings _applied;
    private bool _hasApplied;

    private int? _localFinishPreview;
    private int? _localTintPreview;
    private float? _localSizePreview;
    private string _localModelPreviewId;
    private float _localYawPreview;
    private GameObject _previewModelInstance;
    private readonly List<Part> _previewModelParts = new List<Part>();
    private readonly List<GameObject> _hiddenRealChildren = new List<GameObject>();

    private FurnitureCatalog Catalog => FurniturePaletteState.Instance != null ? FurniturePaletteState.Instance.Catalog : null;

    private void Awake()
    {
        if (_modelRoot == null)
        {
            foreach (Transform child in transform)
            {
                if (child.name == "Model") { _modelRoot = child; break; }
            }
        }
        if (_modelRoot != null)
        {
            var visuals = new List<Transform>();
            foreach (Transform child in transform)
            {
                if (child != _modelRoot &&
                    child.GetComponentInChildren<MeshFilter>(true) != null &&
                    child.GetComponentInChildren<Unity.Netcode.NetworkObject>(true) == null)
                {
                    visuals.Add(child);
                }
            }
            foreach (var visual in visuals) visual.SetParent(_modelRoot, true);
        }
        _paints = new Unity.Netcode.NetworkList<PartPaint>();
        _box = GetComponent<BoxCollider>();
        _networkTransform = GetComponent<Unity.Netcode.Components.NetworkTransform>();
        _baseScale = transform.localScale;
        if (_networkTransform != null)
        {
            _networkTransform.SyncScaleX = _networkTransform.SyncScaleY = _networkTransform.SyncScaleZ = true;
        }
    }

    public override void OnNetworkSpawn()
    {
        _settings.OnValueChanged += OnSettings;
        _paints.OnListChanged += OnPaints;
    }

    private void OnSettings(Settings a, Settings b)
    {
        if (_localSizePreview.HasValue && Mathf.Abs(a.Size - b.Size) > 0.0001f)
        {
            _localSizePreview = null;
            ResetModelRootTransform();
        }
        if (!string.IsNullOrEmpty(_localModelPreviewId) && !a.Model.Equals(b.Model))
        {
            ClearLocalModelAndRotationPreview();
        }
        ApplySettings();
    }

    private void OnPaints(Unity.Netcode.NetworkListEvent<PartPaint> e) { ApplyPaints(); }

    private void Update()
    {
        if (!IsSpawned) return;
        if (IsServer && _settings.Value.Revision == 0 && Catalog != null)
        {
            string id = _initialModelId;
            if (string.IsNullOrEmpty(id) && _modelRoot != null && _modelRoot.childCount > 0)
            {
                foreach (var item in Catalog.Entries)
                {
                    if (_modelRoot.GetChild(0).name.Replace("(Clone)", "").Trim() == item.DisplayName)
                    {
                        id = item.Id;
                        break;
                    }
                }
            }
            if (Catalog.TryGet(id ?? "", out var entry))
            {
                GeometryClear(entry.Bounds, 1, transform.rotation, out var position);
                _box.center = entry.Bounds.center;
                _box.size = entry.Bounds.size;
                _networkTransform.Teleport(position, transform.rotation, _baseScale);
                _settings.Value = new Settings
                {
                    Model = new Unity.Collections.FixedString64Bytes(entry.Id),
                    Revision = 1,
                    Size = 1,
                    Finish = Mathf.Clamp(_initialFinish, 0, FinishNames.Length - 1),
                    Tint = 0
                };
            }
        }
        if (_settings.Value.Revision > 0 && (!_hasApplied || !_applied.Equals(_settings.Value))) ApplySettings();
    }

    public IPullStringParameter CreateFinishParameter() => new FinishParameter(this);
    public IContinuousPullParameter CreateSizeParameter() => new SizeParameter(this);

    /// <summary>
    /// Populates a symmetric window of same-category furniture models around the current model
    /// (up to maxPerSide models to the left and right, wrapping cleanly without duplicates).
    /// </summary>
    public void GetCategoryModelWindow(
        int maxPerSide,
        List<FurnitureCatalog.Entry> leftModels,
        List<FurnitureCatalog.Entry> rightModels,
        out FurnitureCatalog.Entry currentEntry)
    {
        leftModels.Clear();
        rightModels.Clear();
        currentEntry = null;

        string id = CurrentModelId;
        if (Catalog == null || !Catalog.TryGet(id, out currentEntry)) return;

        _categoryScratch.Clear();
        foreach (var item in Catalog.Entries)
        {
            if (item.Category == currentEntry.Category) _categoryScratch.Add(item);
        }
        int total = _categoryScratch.Count;
        if (total <= 1) return;

        int currentIdx = _categoryScratch.FindIndex(x => x.Id == id);
        if (currentIdx < 0) currentIdx = 0;

        int availableOthers = total - 1;
        int leftCount = Mathf.Min(maxPerSide, availableOthers / 2);
        int rightCount = Mathf.Min(maxPerSide, availableOthers - leftCount);

        for (int s = 1; s <= leftCount; s++)
        {
            int idx = (currentIdx - s % total + total) % total;
            leftModels.Add(_categoryScratch[idx]);
        }
        for (int s = 1; s <= rightCount; s++)
        {
            int idx = (currentIdx + s) % total;
            rightModels.Add(_categoryScratch[idx]);
        }
    }

    /// <summary>
    /// Populates a symmetric window of color tint presets around the current tint.
    /// </summary>
    public void GetTintWindow(int maxPerSide, List<int> leftTints, List<int> rightTints)
    {
        leftTints.Clear();
        rightTints.Clear();
        int total = TintNames.Length;
        if (total <= 1) return;
        int current = CurrentTint;
        int available = total - 1;
        int leftCount = Mathf.Min(maxPerSide, available / 2);
        int rightCount = Mathf.Min(maxPerSide, available - leftCount);
        for (int s = 1; s <= leftCount; s++) leftTints.Add((current - s % total + total) % total);
        for (int s = 1; s <= rightCount; s++) rightTints.Add((current + s) % total);
    }

    /// <summary>
    /// Unified live preview for any combination of Finish, Tint, Model, Size, and Yaw Rotation
    /// (covering D, C, DD, DC, CD, CDD, and DDD) with independent per-axis GeometryClear checking.
    /// </summary>
    public bool TrySetLocalCompositePreview(
        int? finishIndex,
        int? tintIndex,
        string modelId,
        float? targetSize,
        float yawDeltaDegrees,
        out float appliedSize,
        out bool sizeBlocked,
        out bool modelBlocked,
        out bool rotationBlocked)
    {
        sizeBlocked = false;
        modelBlocked = false;
        rotationBlocked = false;

        float committedSize = CurrentSize;
        float desiredSize = targetSize.HasValue ? Mathf.Clamp(targetSize.Value, MinSize, MaxSize) : committedSize;
        appliedSize = desiredSize;

        string currentId = CurrentModelId;
        bool wantsModel = !string.IsNullOrEmpty(modelId) && modelId != currentId;
        bool wantsRotation = Mathf.Abs(yawDeltaDegrees) > 0.01f;
        bool wantsGrow = targetSize.HasValue && desiredSize > committedSize + 0.001f;

        FurnitureCatalog.Entry targetEntry = null;
        if (wantsModel && (Catalog == null || !Catalog.TryGet(modelId, out targetEntry)))
        {
            wantsModel = false;
        }

        Bounds currentBounds = _box != null ? new Bounds(_box.center, _box.size) : new Bounds(Vector3.zero, Vector3.one);
        Bounds modelBounds = wantsModel ? targetEntry.Bounds : currentBounds;
        Quaternion candidateRot = wantsRotation
            ? transform.rotation * Quaternion.Euler(0f, yawDeltaDegrees, 0f)
            : transform.rotation;

        // 1. Validate Size growth first (binary search cap right up to obstacles)
        if (wantsGrow && !GeometryClear(currentBounds, desiredSize, transform.rotation, out _))
        {
            sizeBlocked = true;
            float low = Mathf.Min(_localSizePreview ?? committedSize, desiredSize);
            if (low > committedSize && !GeometryClear(currentBounds, low, transform.rotation, out _)) low = committedSize;
            float high = desiredSize;
            for (int i = 0; i < 6; i++)
            {
                float mid = (low + high) * 0.5f;
                if (GeometryClear(currentBounds, mid, transform.rotation, out _)) low = mid;
                else high = mid;
            }
            appliedSize = low;
        }

        // 2. Validate Model & Rotation independently at appliedSize
        if (wantsModel && wantsRotation)
        {
            if (!GeometryClear(modelBounds, appliedSize, candidateRot, out _))
            {
                bool modelAlone = GeometryClear(modelBounds, appliedSize, transform.rotation, out _);
                bool rotAlone = GeometryClear(currentBounds, appliedSize, candidateRot, out _);
                if (modelAlone && !rotAlone)
                {
                    rotationBlocked = true;
                    yawDeltaDegrees = 0f;
                }
                else if (!modelAlone && rotAlone)
                {
                    modelBlocked = true;
                    wantsModel = false;
                    targetEntry = null;
                }
                else
                {
                    modelBlocked = true;
                    rotationBlocked = true;
                    wantsModel = false;
                    targetEntry = null;
                    yawDeltaDegrees = 0f;
                }
            }
        }
        else if (wantsModel)
        {
            if (!GeometryClear(modelBounds, appliedSize, transform.rotation, out _))
            {
                modelBlocked = true;
                wantsModel = false;
                targetEntry = null;
            }
        }
        else if (wantsRotation)
        {
            if (!GeometryClear(currentBounds, appliedSize, candidateRot, out _))
            {
                rotationBlocked = true;
                yawDeltaDegrees = 0f;
            }
        }

        // 3. Apply local Finish & Tint state
        int? clampedFinish = finishIndex.HasValue ? Mathf.Clamp(finishIndex.Value, 0, FinishNames.Length - 1) : (int?)null;
        int? clampedTint = tintIndex.HasValue ? Mathf.Clamp(tintIndex.Value, 0, TintNames.Length - 1) : (int?)null;
        bool finishChanged = _localFinishPreview != clampedFinish;
        bool tintChanged = _localTintPreview != clampedTint;
        _localFinishPreview = clampedFinish;
        _localTintPreview = clampedTint;

        // 4. Swap local preview model if needed
        string desiredPreviewId = wantsModel ? targetEntry.Id : null;
        bool modelPreviewChanged = _localModelPreviewId != desiredPreviewId;
        if (modelPreviewChanged) SwapLocalPreviewModel(targetEntry);

        // 5. Apply combined local Scale + Model bottom alignment + Rotation on _modelRoot
        _localSizePreview = targetSize.HasValue ? appliedSize : (float?)null;
        _localYawPreview = yawDeltaDegrees;
        ApplyCompositeModelRootTransform(targetEntry, appliedSize, yawDeltaDegrees);

        // 6. Refresh materials & tint/paints
        if (finishChanged || modelPreviewChanged)
        {
            EnsurePartsCached();
            ApplyFinishMaterials();
        }
        if (finishChanged || tintChanged || modelPreviewChanged)
        {
            EnsurePartsCached();
            ApplyPaints();
        }

        return !sizeBlocked && !modelBlocked && !rotationBlocked;
    }

    public void ClearLocalCompositePreview()
    {
        bool hadVisualChange = _localFinishPreview.HasValue || _localTintPreview.HasValue;
        _localFinishPreview = null;
        _localTintPreview = null;
        _localSizePreview = null;
        ClearLocalModelAndRotationPreview();
        ResetModelRootTransform();
        if (hadVisualChange)
        {
            EnsurePartsCached();
            ApplyFinishMaterials();
            ApplyPaints();
        }
    }

    public bool TrySetLocalTriplePreview(int? finishIndex, string modelId, float yawDeltaDegrees, out bool modelBlocked, out bool rotationBlocked)
    {
        return TrySetLocalCompositePreview(finishIndex, null, modelId, null, yawDeltaDegrees, out _, out _, out modelBlocked, out rotationBlocked);
    }

    public void ClearLocalTriplePreview() => ClearLocalCompositePreview();

    /// <summary>
    /// Atomically commits any combination of Finish, Tint, Model, Size, and Yaw Rotation from VR.
    /// </summary>
    public void RequestApplyComposite(int? finishIndex, int? tintIndex, string modelId, float? targetSize, float yawDeltaDegrees, bool snapYaw)
    {
        int sendFinish = finishIndex.HasValue ? Mathf.Clamp(finishIndex.Value, 0, FinishNames.Length - 1) : -1;
        int sendTint = tintIndex.HasValue ? Mathf.Clamp(tintIndex.Value, 0, TintNames.Length - 1) : -1;
        string sendModel = modelId ?? "";
        float sendSize = targetSize.HasValue ? Mathf.Clamp(targetSize.Value, MinSize, MaxSize) : -1f;
        float sendYaw = snapYaw
            ? Mathf.Clamp(Mathf.Round(yawDeltaDegrees / 45f) * 45f, -180f, 180f)
            : Mathf.Clamp(yawDeltaDegrees, -180f, 180f);

        bool noSizeChange = sendSize < 0f || Mathf.Abs(sendSize - CurrentSize) < 0.002f;
        if (sendFinish < 0 && sendTint < 0 && string.IsNullOrEmpty(sendModel) && noSizeChange && Mathf.Abs(sendYaw) < 0.01f)
        {
            ClearLocalCompositePreview();
            return;
        }

        if (IsSpawned)
        {
            ApplyCompositeRpc(sendFinish, sendTint, new Unity.Collections.FixedString64Bytes(sendModel),
                noSizeChange ? -1f : sendSize, sendYaw, snapYaw);
        }

        ClearLocalModelAndRotationPreview();
        _localFinishPreview = null;
        _localTintPreview = null;
        if (noSizeChange)
        {
            _localSizePreview = null;
            ResetModelRootTransform();
        }
        else
        {
            _localSizePreview = sendSize;
            ApplyCompositeModelRootTransform(null, sendSize, 0f);
        }
    }

    [Unity.Netcode.Rpc(Unity.Netcode.SendTo.Server, InvokePermission = Unity.Netcode.RpcInvokePermission.Everyone)]
    private void ApplyCompositeRpc(
        int finishIndex, int tintIndex, Unity.Collections.FixedString64Bytes modelId,
        float targetSize, float yawDeltaDegrees, bool snapYaw, Unity.Netcode.RpcParams rpc = default)
    {
        ulong sender = rpc.Receive.SenderClientId;
        if (sender != Unity.Netcode.NetworkManager.ServerClientId) return;
        if (_settings.Value.Revision == 0) return;
        if (!NetworkManager.ConnectedClients.TryGetValue(sender, out var client) || client.PlayerObject == null) return;
        if (Vector3.Distance(client.PlayerObject.transform.position, transform.position) > _vrCustomizeReach) return;
        var grab = GetComponent<NetworkGrabbable>();
        if (grab != null && grab.IsHeld) return;

        var next = _settings.Value;
        bool settingsChanged = false;

        if (finishIndex >= 0 && finishIndex < FinishNames.Length && finishIndex != next.Finish)
        {
            next.Finish = finishIndex;
            settingsChanged = true;
        }

        if (tintIndex >= 0 && tintIndex < TintNames.Length && tintIndex != next.Tint)
        {
            next.Tint = tintIndex;
            settingsChanged = true;
        }

        // Resolve geometry candidates
        float finalSize = CurrentSize;
        bool wantsSize = targetSize > 0f && !float.IsNaN(targetSize) && !float.IsInfinity(targetSize);
        if (wantsSize)
        {
            float clampedSize = Mathf.Clamp(targetSize, MinSize, MaxSize);
            if (clampedSize <= finalSize || GeometryClear(new Bounds(_box.center, _box.size), clampedSize, transform.rotation, out _))
            {
                finalSize = clampedSize;
                next.Size = finalSize;
                settingsChanged = true;
            }
            else
            {
                wantsSize = false;
            }
        }

        string requestedModel = modelId.ToString();
        bool wantsModel = !string.IsNullOrEmpty(requestedModel) && requestedModel != next.Model.ToString();
        FurnitureCatalog.Entry targetEntry = null;
        if (wantsModel)
        {
            if (Catalog != null &&
                Catalog.TryGet(next.Model.ToString(), out var currentEntry) &&
                Catalog.TryGet(requestedModel, out var candidate) &&
                candidate.Category == currentEntry.Category)
            {
                targetEntry = candidate;
            }
            else
            {
                wantsModel = false;
            }
        }

        float finalYaw = (float.IsNaN(yawDeltaDegrees) || float.IsInfinity(yawDeltaDegrees))
            ? 0f
            : snapYaw
                ? Mathf.Clamp(Mathf.Round(yawDeltaDegrees / 45f) * 45f, -180f, 180f)
                : Mathf.Clamp(yawDeltaDegrees, -180f, 180f);
        bool wantsRotation = Mathf.Abs(finalYaw) > 0.01f;

        if (wantsSize || wantsModel || wantsRotation)
        {
            Bounds targetBounds = wantsModel ? targetEntry.Bounds : new Bounds(_box.center, _box.size);
            Quaternion targetRot = wantsRotation
                ? transform.rotation * Quaternion.Euler(0f, finalYaw, 0f)
                : transform.rotation;

            bool needsClearCheck = wantsModel || wantsRotation || finalSize > CurrentSize;
            Vector3 targetPos;
            bool clear = GeometryClear(targetBounds, finalSize, targetRot, out targetPos);
            if (!needsClearCheck || clear)
            {
                if (wantsModel)
                {
                    next.Model = new Unity.Collections.FixedString64Bytes(targetEntry.Id);
                    next.Revision++;
                    _box.center = targetEntry.Bounds.center;
                    _box.size = targetEntry.Bounds.size;
                    _paints.Clear();
                    settingsChanged = true;
                }
                _networkTransform.Teleport(targetPos, targetRot, _baseScale * finalSize);
            }
            else if (wantsSize && GeometryClear(new Bounds(_box.center, _box.size), finalSize, transform.rotation, out var sizeOnlyPos))
            {
                _networkTransform.Teleport(sizeOnlyPos, transform.rotation, _baseScale * finalSize);
            }
        }

        if (settingsChanged)
        {
            next.Blocked = 0;
            _settings.Value = next;
        }
    }

    public void RequestApplyTripleDiscrete(int? finishIndex, string modelId, float yawDeltaDegrees)
    {
        RequestApplyComposite(finishIndex, null, modelId, null, yawDeltaDegrees, snapYaw: true);
    }

    public void SetLocalFinishPreview(int? finishIndex)
    {
        int? clamped = finishIndex.HasValue ? Mathf.Clamp(finishIndex.Value, 0, FinishNames.Length - 1) : (int?)null;
        if (_localFinishPreview == clamped) return;
        _localFinishPreview = clamped;
        EnsurePartsCached();
        ApplyFinishMaterials();
        ApplyPaints();
    }

    public void RequestSetFinish(int finishIndex) => RequestApplyComposite(finishIndex, null, null, null, 0f, true);

    public bool IsSizeClear(float targetSize, out Vector3 position)
    {
        if (_box == null) { position = transform.position; return true; }
        return GeometryClear(new Bounds(_box.center, _box.size), targetSize, transform.rotation, out position);
    }

    public bool TrySetLocalSizePreview(float targetSize, out float appliedSize, out bool blocked)
    {
        return TrySetLocalCompositePreview(null, null, null, targetSize, 0f, out appliedSize, out blocked, out _, out _);
    }

    public void ClearLocalSizePreview()
    {
        _localSizePreview = null;
        ResetModelRootTransform();
    }

    public void RequestSetSize(float targetSize) => RequestApplyComposite(null, null, null, targetSize, 0f, true);

    private void SwapLocalPreviewModel(FurnitureCatalog.Entry entry)
    {
        if (_previewModelInstance != null)
        {
            _previewModelInstance.SetActive(false);
            Destroy(_previewModelInstance);
            _previewModelInstance = null;
        }
        _previewModelParts.Clear();

        if (entry == null || entry.PreviewPrefab == null || _modelRoot == null)
        {
            RestoreHiddenRealChildren();
            _localModelPreviewId = null;
            return;
        }

        if (_hiddenRealChildren.Count == 0)
        {
            for (int i = 0; i < _modelRoot.childCount; i++)
            {
                var child = _modelRoot.GetChild(i).gameObject;
                if (child.activeSelf)
                {
                    child.SetActive(false);
                    _hiddenRealChildren.Add(child);
                }
            }
        }

        _previewModelInstance = Instantiate(entry.PreviewPrefab, _modelRoot, false);
        _previewModelInstance.name = "LocalModelPreview";
        _localModelPreviewId = entry.Id;

        var renderers = _previewModelInstance.GetComponentsInChildren<MeshRenderer>(true);
        foreach (var renderer in renderers)
        {
            var filter = renderer.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null) continue;
            _previewModelParts.Add(new Part { Renderer = renderer, Original = renderer.sharedMaterials });
        }
    }

    private void RestoreHiddenRealChildren()
    {
        for (int i = 0; i < _hiddenRealChildren.Count; i++)
        {
            if (_hiddenRealChildren[i] != null) _hiddenRealChildren[i].SetActive(true);
        }
        _hiddenRealChildren.Clear();
    }

    private void ApplyCompositeModelRootTransform(FurnitureCatalog.Entry previewEntry, float previewSize, float yawDeltaDegrees)
    {
        if (_modelRoot == null || _box == null) return;
        float committed = CurrentSize;
        float ratio = committed > 0.001f ? previewSize / committed : previewSize;
        bool isIdentity = previewEntry == null && Mathf.Abs(ratio - 1f) < 0.0005f && Mathf.Abs(yawDeltaDegrees) < 0.01f;
        if (isIdentity)
        {
            ResetModelRootTransform();
            return;
        }

        Quaternion q = Quaternion.Euler(0f, yawDeltaDegrees, 0f);
        Vector3 currentPivot = new Vector3(_box.center.x, 0f, _box.center.z);
        float currentBottom = _box.center.y - _box.size.y * 0.5f;

        Bounds activeBounds = previewEntry != null ? previewEntry.Bounds : new Bounds(_box.center, _box.size);
        Vector3 activePivot = new Vector3(activeBounds.center.x, 0f, activeBounds.center.z);
        float activeBottom = activeBounds.center.y - activeBounds.size.y * 0.5f;

        _modelRoot.localScale = Vector3.one * ratio;
        _modelRoot.localRotation = q;
        _modelRoot.localPosition = currentPivot - q * (activePivot * ratio) + new Vector3(0f, currentBottom - activeBottom * ratio, 0f);
    }

    private void ResetModelRootTransform()
    {
        if (_modelRoot == null) return;
        _modelRoot.localScale = Vector3.one;
        _modelRoot.localRotation = Quaternion.identity;
        _modelRoot.localPosition = Vector3.zero;
    }

    private void ClearLocalModelAndRotationPreview()
    {
        if (_previewModelInstance != null)
        {
            _previewModelInstance.SetActive(false);
            Destroy(_previewModelInstance);
            _previewModelInstance = null;
        }
        _previewModelParts.Clear();
        RestoreHiddenRealChildren();
        _localModelPreviewId = null;
        _localYawPreview = 0f;
    }

    private bool GeometryClear(Bounds bounds, float factor, Quaternion targetRotation, out Vector3 position)
    {
        Vector3 oldScale = transform.localScale, newScale = _baseScale * factor;
        Vector3 center = transform.position + transform.rotation * Vector3.Scale(_box.center, oldScale);
        float bottom = transform.position.y + (_box.center.y - _box.size.y * 0.5f) * oldScale.y;
        position = center - targetRotation * Vector3.Scale(bounds.center, newScale);
        position.y = bottom - (bounds.center.y - bounds.extents.y) * newScale.y;
        var half = Vector3.Scale(bounds.extents, newScale);
        int n = Physics.OverlapBoxNonAlloc(position + targetRotation * Vector3.Scale(bounds.center, newScale),
            Vector3.Max(half - Vector3.one * 0.01f, Vector3.one * 0.001f), _overlaps, targetRotation, ~0, QueryTriggerInteraction.Ignore);
        if (n == _overlaps.Length) return false;
        for (int i = 0; i < n; i++) if (!_overlaps[i].transform.IsChildOf(transform)) return false;
        return true;
    }

    private void EnsurePartsCached()
    {
        if (_parts.Count > 0 || _modelRoot == null) return;
        RebuildParts();
    }

    private void RebuildParts()
    {
        _parts.Clear();
        if (_modelRoot == null) return;
        var renderers = _modelRoot.GetComponentsInChildren<MeshRenderer>(true);
        Array.Sort(renderers, (a, b) => string.CompareOrdinal(Path(a.transform), Path(b.transform)));
        foreach (var renderer in renderers)
        {
            if (_previewModelInstance != null && renderer.transform.IsChildOf(_previewModelInstance.transform)) continue;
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

    private void ApplyFinishMaterials()
    {
        int activeFinish = _localFinishPreview ?? _settings.Value.Finish;
        ApplyFinishToParts(_parts, activeFinish);
        if (_previewModelParts.Count > 0) ApplyFinishToParts(_previewModelParts, activeFinish);
    }

    private void ApplyFinishToParts(List<Part> list, int activeFinish)
    {
        foreach (var part in list)
        {
            if (part.Renderer == null || part.Original == null) continue;
            var materials = (UnityEngine.Material[])part.Original.Clone();
            if (activeFinish > 0 && _finishes != null && _finishes.Length >= activeFinish)
            {
                for (int i = 0; i < materials.Length; i++) materials[i] = _finishes[activeFinish - 1];
            }
            part.Renderer.sharedMaterials = materials;
        }
    }

    private void ApplySettings()
    {
        var state = _settings.Value;
        if (state.Revision == 0 || Catalog == null || !Catalog.TryGet(state.Model.ToString(), out var entry) || _modelRoot == null) return;
        bool modelChanged = !_hasApplied || !_applied.Model.Equals(state.Model);
        if (modelChanged)
        {
            ClearLocalModelAndRotationPreview();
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
        if (!_hasApplied || modelChanged) RebuildParts();
        ApplyFinishMaterials();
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
        int activeTint = _localTintPreview ?? _settings.Value.Tint;
        MaterialPropertyBlock tintBlock = null;
        if (activeTint > 0 && activeTint < TintColors.Length)
        {
            tintBlock = new MaterialPropertyBlock();
            tintBlock.SetColor("_BaseColor", TintColors[activeTint]);
            tintBlock.SetColor("_Color", TintColors[activeTint]);
        }

        ApplyTintToParts(_parts, tintBlock);
        if (_previewModelParts.Count > 0) ApplyTintToParts(_previewModelParts, tintBlock);

        if (_paints == null) return;
        foreach (var paint in _paints)
        {
            if (paint.Revision == _settings.Value.Revision &&
                paint.Part >= 0 && paint.Part < _parts.Count &&
                paint.Slot >= 0 && paint.Slot < _parts[paint.Part].Renderer.sharedMaterials.Length)
            {
                var block = new MaterialPropertyBlock();
                block.SetColor("_BaseColor", paint.Color);
                block.SetColor("_Color", paint.Color);
                _parts[paint.Part].Renderer.SetPropertyBlock(block, paint.Slot);
            }
        }
    }

    private static void ApplyTintToParts(List<Part> list, MaterialPropertyBlock tintBlock)
    {
        foreach (var part in list)
        {
            if (part.Renderer == null) continue;
            for (int s = 0; s < part.Renderer.sharedMaterials.Length; s++)
            {
                part.Renderer.SetPropertyBlock(tintBlock, s);
            }
        }
    }

    public void RequestPaint(Ray ray, Color color) { PaintRpc(ray.origin, ray.direction, color); }

    [Unity.Netcode.Rpc(Unity.Netcode.SendTo.Server, RequireOwnership = false)]
    private void PaintRpc(Vector3 origin, Vector3 direction, Color color, Unity.Netcode.RpcParams rpc = default)
    {
        ulong sender = rpc.Receive.SenderClientId;
        if (sender != Unity.Netcode.NetworkManager.ServerClientId || !SharedScenePins.IsValidRay(origin, direction) ||
            !NetworkManager.ConnectedClients.TryGetValue(sender, out var client) || client.PlayerObject == null ||
            Vector3.Distance(origin, client.PlayerObject.transform.position) > 12) return;
        if (!NetworkWallPaintState.IsFinite(new Vector3(color.r, color.g, color.b)) || float.IsNaN(color.a) || float.IsInfinity(color.a)) return;
        if (!Physics.Raycast(origin, direction, out var hit, _paintReach, ~0, QueryTriggerInteraction.Ignore) ||
            hit.collider.GetComponentInParent<NetworkFurnitureCustomizer>() != this) return;
        if (!PaintHit(origin, direction, out int part, out int slot)) return;
        var paint = new PartPaint
        {
            Part = part,
            Slot = slot,
            Revision = _settings.Value.Revision,
            Color = new Color(Mathf.Clamp01(color.r), Mathf.Clamp01(color.g), Mathf.Clamp01(color.b), 1)
        };
        for (int i = 0; i < _paints.Count; i++)
        {
            if (_paints[i].Part == part && _paints[i].Slot == slot) { _paints[i] = paint; return; }
        }
        _paints.Add(paint);
    }

    private bool PaintHit(Vector3 origin, Vector3 direction, out int partIndex, out int slot)
    {
        partIndex = -1; slot = -1; float nearest = _paintReach;
        for (int p = 0; p < _parts.Count; p++)
        {
            var part = _parts[p]; if (part.Vertices == null) continue;
            var t = part.Renderer.transform;
            Vector3 o = t.InverseTransformPoint(origin), d = t.InverseTransformVector(direction);
            for (int s = 0; s < part.Triangles.Length; s++)
            {
                var tris = part.Triangles[s];
                for (int i = 0; i < tris.Length; i += 3)
                {
                    Vector3 a = part.Vertices[tris[i]], e1 = part.Vertices[tris[i + 1]] - a, e2 = part.Vertices[tris[i + 2]] - a;
                    Vector3 h = Vector3.Cross(d, e2); float det = Vector3.Dot(e1, h);
                    if (Mathf.Abs(det) < 0.000001f) continue;
                    float inv = 1 / det; Vector3 q = o - a; float u = Vector3.Dot(q, h) * inv;
                    if (u < 0 || u > 1) continue;
                    Vector3 cross = Vector3.Cross(q, e1); float v = Vector3.Dot(d, cross) * inv;
                    if (v < 0 || u + v > 1) continue;
                    float distance = Vector3.Dot(e2, cross) * inv;
                    if (distance >= 0 && distance < nearest) { nearest = distance; partIndex = p; slot = Mathf.Min(s, part.Original.Length - 1); }
                }
            }
        }
        return partIndex >= 0 && slot >= 0;
    }

    public override void OnNetworkDespawn()
    {
        _settings.OnValueChanged -= OnSettings;
        _paints.OnListChanged -= OnPaints;
        ClearLocalCompositePreview();
    }

    public override void OnDestroy()
    {
        if (_previewModelInstance != null) Destroy(_previewModelInstance);
        _paints?.Dispose();
        base.OnDestroy();
    }

    private sealed class FinishParameter : IPullStringParameter
    {
        private readonly NetworkFurnitureCustomizer _customizer;
        public FinishParameter(NetworkFurnitureCustomizer customizer) { _customizer = customizer; }
        public string Title => "FINISH";
        public bool IsDiscrete => true;
        public int OptionCount => FinishNames.Length;
        public int CurrentIndex => _customizer != null ? _customizer.CurrentFinish : 0;
        public string GetOptionLabel(int index) => index >= 0 && index < FinishNames.Length ? FinishNames[index] : string.Empty;
        public void ApplyPreview(int index) { if (_customizer != null) _customizer.SetLocalFinishPreview(index); }
        public void ClearPreview() { if (_customizer != null) _customizer.SetLocalFinishPreview(null); }
        public void Commit(int index) { if (_customizer != null) _customizer.RequestSetFinish(index); }
    }

    private sealed class SizeParameter : IContinuousPullParameter
    {
        private readonly NetworkFurnitureCustomizer _customizer;
        public SizeParameter(NetworkFurnitureCustomizer customizer) { _customizer = customizer; }
        public string Title => "SIZE";
        public float MinValue => MinSize;
        public float MaxValue => MaxSize;
        public float CurrentValue => _customizer != null ? _customizer.CurrentSize : 1f;
        public bool TryApplyPreview(float targetValue, out float appliedValue, out bool blocked)
        {
            if (_customizer == null) { appliedValue = 1f; blocked = false; return true; }
            return _customizer.TrySetLocalSizePreview(targetValue, out appliedValue, out blocked);
        }
        public void ClearPreview() { if (_customizer != null) _customizer.ClearLocalSizePreview(); }
        public void Commit(float value) { if (_customizer != null) _customizer.RequestSetSize(value); }
    }
}
