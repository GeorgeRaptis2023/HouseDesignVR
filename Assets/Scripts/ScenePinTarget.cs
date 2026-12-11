using System.Collections.Generic;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Attached to each instantiated spatial pin view. Turns a basic ScenePin into an interactive
/// furniture placeholder beacon with a selection collider, floor ring, ping shockwave, and
/// floating status/note badge.
/// </summary>
public class ScenePinTarget : MonoBehaviour
{
    private const float RingInnerRadius = 0.24f;
    private const float RingOuterRadius = 0.32f;
    private const float RingThickness = 0.008f;
    private const int RingSegments = 36;
    private const float PulseDuration = 1.4f;
    private const int PulseWaves = 2;

    private static readonly Color EmptyVRColor = new Color(0.56f, 0.62f, 0.68f, 1f);
    private static readonly Color EmptyPCColor = new Color(0.42f, 0.64f, 0.84f, 1f);
    private static readonly Color ReadyGoldColor = UITheme.SunflowerGold;
    private static readonly Color ReadyEmeraldColor = new Color(0.30f, 0.85f, 0.55f, 1f);
    private static readonly Color PCSelectedColor = new Color(0.24f, 0.86f, 1f, 1f);
    private static readonly Color PCHoverColor = new Color(0.99f, 0.82f, 0.36f, 1f);

    private readonly List<MeshRenderer> _pinMeshRenderers = new List<MeshRenderer>();
    private MaterialPropertyBlock _propBlock;
    private Mesh _ringMesh;
    private Material _ringMaterial;
    private Material _pulseMaterial;

    private GameObject _floorRingObj;
    private MeshRenderer _floorRingRenderer;
    private GameObject _pulseRingObj;
    private MeshRenderer _pulseRingRenderer;
    private TextMeshPro _statusBadge;
    private Camera _viewerCamera;

    private SharedScenePins.PinRecord _record;
    private bool _isBuilt;
    private bool _isSelectedByPC;
    private bool _isHoveredByPC;
    private bool _hiddenForPreview;
    private float _pulseElapsed = -1f;

    public uint PinId => _record.PinId;
    public SharedScenePins.PinRecord Record => _record;
    public bool HasPrefabs => _record.HasPrefabs;
    public bool IsPCAuthor => _record.Author == NetworkManager.ServerClientId;
    public bool IsSelectedByPC => _isSelectedByPC;

    public void Initialize(SharedScenePins.PinRecord record, TMP_FontAsset font)
    {
        EnsureBeaconBuilt(font);
        ApplyRecord(record, triggerPing: false);
    }

    public void ApplyRecord(SharedScenePins.PinRecord record, bool triggerPing)
    {
        _record = record;
        RefreshBadgeText();
        RefreshVisualColors();
        if (triggerPing) TriggerPing();
    }

    public void SetPCSelected(bool selected)
    {
        if (_isSelectedByPC == selected) return;
        _isSelectedByPC = selected;
        RefreshVisualColors();
    }

    public void SetPCHovered(bool hovered)
    {
        if (_isHoveredByPC == hovered) return;
        _isHoveredByPC = hovered;
        RefreshVisualColors();
    }

    public void SetVisualHiddenForPreview(bool hidden)
    {
        if (_hiddenForPreview == hidden) return;
        _hiddenForPreview = hidden;
        for (int i = 0; i < _pinMeshRenderers.Count; i++)
        {
            if (_pinMeshRenderers[i] != null) _pinMeshRenderers[i].enabled = !hidden;
        }
        if (_statusBadge != null) _statusBadge.gameObject.SetActive(!hidden);
        RefreshVisualColors();
    }

    public void TriggerPing()
    {
        _pulseElapsed = 0f;
        if (_pulseRingObj != null) _pulseRingObj.SetActive(true);
    }

    private void EnsureBeaconBuilt(TMP_FontAsset font)
    {
        if (_isBuilt) return;
        _isBuilt = true;
        _propBlock = new MaterialPropertyBlock();

        // Capture original ScenePin meshes (Head + Stem) before adding procedural beacon children.
        _pinMeshRenderers.Clear();
        GetComponentsInChildren(true, _pinMeshRenderers);

        // Selection collider for PC left-click and VR Right-B aiming.
        var collider = GetComponent<CapsuleCollider>();
        if (collider == null) collider = gameObject.AddComponent<CapsuleCollider>();
        collider.isTrigger = false;
        collider.radius = 0.22f;
        collider.height = 0.48f;
        collider.center = new Vector3(0f, 0.22f, 0f);

        _ringMesh = CreateRingMesh(RingInnerRadius, RingOuterRadius, RingThickness, RingSegments);

        Shader unlit = Shader.Find("Universal Render Pipeline/Unlit");
        if (unlit == null) unlit = Shader.Find("Unlit/Color");
        if (unlit == null) unlit = Shader.Find("Sprites/Default");

        _ringMaterial = new Material(unlit) { name = "PinFloorRingMat" };
        ConfigureTransparentMaterial(_ringMaterial);

        _pulseMaterial = new Material(unlit) { name = "PinPulseRingMat" };
        ConfigureTransparentMaterial(_pulseMaterial);

        // 1. Floor placeholder ring
        _floorRingObj = new GameObject("FloorRing", typeof(MeshFilter), typeof(MeshRenderer));
        _floorRingObj.transform.SetParent(transform, false);
        _floorRingObj.transform.localPosition = new Vector3(0f, 0.015f, 0f);
        _floorRingObj.GetComponent<MeshFilter>().sharedMesh = _ringMesh;
        _floorRingRenderer = _floorRingObj.GetComponent<MeshRenderer>();
        _floorRingRenderer.sharedMaterial = _ringMaterial;
        _floorRingRenderer.shadowCastingMode = ShadowCastingMode.Off;
        _floorRingRenderer.receiveShadows = false;

        // 2. Expanding ping shockwave ring
        _pulseRingObj = new GameObject("PulseRing", typeof(MeshFilter), typeof(MeshRenderer));
        _pulseRingObj.transform.SetParent(transform, false);
        _pulseRingObj.transform.localPosition = new Vector3(0f, 0.02f, 0f);
        _pulseRingObj.GetComponent<MeshFilter>().sharedMesh = _ringMesh;
        _pulseRingRenderer = _pulseRingObj.GetComponent<MeshRenderer>();
        _pulseRingRenderer.sharedMaterial = _pulseMaterial;
        _pulseRingRenderer.shadowCastingMode = ShadowCastingMode.Off;
        _pulseRingRenderer.receiveShadows = false;
        _pulseRingObj.SetActive(false);

        // 3. World-space billboarded status/note badge
        var badgeGo = new GameObject("StatusBadge", typeof(RectTransform));
        badgeGo.transform.SetParent(transform, false);
        badgeGo.transform.localPosition = new Vector3(0f, 0.46f, 0f);

        _statusBadge = badgeGo.AddComponent<TextMeshPro>();
        if (font != null) _statusBadge.font = font;
        else if (TMP_Settings.defaultFontAsset != null) _statusBadge.font = TMP_Settings.defaultFontAsset;
        _statusBadge.fontSize = 1.45f;
        _statusBadge.fontStyle = FontStyles.Bold;
        _statusBadge.alignment = TextAlignmentOptions.Center;
        _statusBadge.textWrappingMode = TextWrappingModes.Normal;
        _statusBadge.overflowMode = TextOverflowModes.Overflow;
        _statusBadge.rectTransform.sizeDelta = new Vector2(1.8f, 0.65f);
        _statusBadge.richText = true;
        var badgeRenderer = _statusBadge.GetComponent<MeshRenderer>();
        if (badgeRenderer != null) badgeRenderer.shadowCastingMode = ShadowCastingMode.Off;
    }

    private void RefreshBadgeText()
    {
        if (_statusBadge == null) return;
        string note = _record.NoteText.ToString().Trim();
        var catalog = FurniturePaletteState.Instance != null ? FurniturePaletteState.Instance.Catalog : null;
        int count = SharedScenePins.GetPinPrefabCount(_record, catalog);

        string countLine;
        if (count > 0)
        {
            string itemWord = count == 1 ? "item" : "items";
            countLine = $"<color=#FCBF49>{count} {itemWord} • Select</color>";
        }
        else
        {
            countLine = IsPCAuthor
                ? "<color=#A9D1EC>PC Pin • No prefabs</color>"
                : "<color=#C7D2DC>No prefabs</color>";
        }

        if (!string.IsNullOrEmpty(note))
        {
            string safeNote = note.Replace("<", "&lt;").Replace(">", "&gt;");
            if (safeNote.Length > 52) safeNote = safeNote.Substring(0, 49) + "...";
            _statusBadge.text = $"<i><color=#FFFFFF>{safeNote}</color></i>\n{countLine}";
        }
        else
        {
            _statusBadge.text = countLine;
        }
    }

    private void RefreshVisualColors()
    {
        if (!_isBuilt) return;

        Color basePinColor = _record.HasPrefabs
            ? ReadyGoldColor
            : (IsPCAuthor ? EmptyPCColor : EmptyVRColor);

        Color activePinColor = _isSelectedByPC
            ? PCSelectedColor
            : _isHoveredByPC
                ? PCHoverColor
                : basePinColor;

        for (int i = 0; i < _pinMeshRenderers.Count; i++)
        {
            var r = _pinMeshRenderers[i];
            if (r == null) continue;
            _propBlock.Clear();
            _propBlock.SetColor("_BaseColor", activePinColor);
            _propBlock.SetColor("_Color", activePinColor);
            r.SetPropertyBlock(_propBlock);
        }

        if (_floorRingRenderer != null)
        {
            Color ringColor = activePinColor;
            ringColor.a = _hiddenForPreview ? 0.35f : (_record.HasPrefabs || _isSelectedByPC || _isHoveredByPC ? 0.85f : 0.45f);
            SetMaterialColor(_floorRingRenderer, ringColor);
        }
    }

    private void LateUpdate()
    {
        if (!_isBuilt) return;

        // Gentle breathing pulse on floor ring when prefabs are ready or selected by PC.
        if (_floorRingObj != null && !_hiddenForPreview)
        {
            if (_record.HasPrefabs || _isSelectedByPC)
            {
                float wave = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 3.4f);
                float scale = Mathf.Lerp(0.96f, 1.09f, wave);
                _floorRingObj.transform.localScale = new Vector3(scale, 1f, scale);

                if (_record.HasPrefabs && !_isSelectedByPC && !_isHoveredByPC)
                {
                    Color blended = Color.Lerp(ReadyGoldColor, ReadyEmeraldColor, wave * 0.45f);
                    blended.a = Mathf.Lerp(0.68f, 0.94f, wave);
                    SetMaterialColor(_floorRingRenderer, blended);
                }
            }
            else
            {
                _floorRingObj.transform.localScale = Vector3.one;
            }
        }
        else if (_floorRingObj != null)
        {
            _floorRingObj.transform.localScale = Vector3.one;
        }

        // Expanding ping shockwave animation.
        if (_pulseElapsed >= 0f && _pulseRingObj != null)
        {
            _pulseElapsed += Time.unscaledDeltaTime;
            if (_pulseElapsed >= PulseDuration)
            {
                _pulseElapsed = -1f;
                _pulseRingObj.SetActive(false);
            }
            else
            {
                float waveProgress = (_pulseElapsed / (PulseDuration / PulseWaves)) % 1f;
                float eased = 1f - (1f - waveProgress) * (1f - waveProgress);
                float scale = Mathf.Lerp(1.0f, 3.6f, eased);
                _pulseRingObj.transform.localScale = new Vector3(scale, 1f, scale);

                Color c = _record.HasPrefabs ? ReadyGoldColor : PCSelectedColor;
                c.a = Mathf.Lerp(0.88f, 0f, eased);
                SetMaterialColor(_pulseRingRenderer, c);
            }
        }

        BillboardBadge();
    }

    private void BillboardBadge()
    {
        if (_statusBadge == null || !_statusBadge.gameObject.activeSelf) return;

        if (_viewerCamera == null || !_viewerCamera.isActiveAndEnabled)
        {
            _viewerCamera = null;
            var nm = NetworkManager.Singleton;
            if (nm != null && nm.LocalClient != null && nm.LocalClient.PlayerObject != null)
            {
                var setup = nm.LocalClient.PlayerObject.GetComponent<PlayerLocalSetup>();
                if (setup != null) _viewerCamera = setup.playerCamera;
            }
            if (_viewerCamera == null) _viewerCamera = Camera.main;
        }

        if (_viewerCamera == null || !_viewerCamera.isActiveAndEnabled) return;
        Vector3 dir = _statusBadge.transform.position - _viewerCamera.transform.position;
        if (dir.sqrMagnitude > 0.0001f)
        {
            _statusBadge.transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
        }
    }

    private void SetMaterialColor(MeshRenderer renderer, Color color)
    {
        if (renderer == null) return;
        _propBlock.Clear();
        _propBlock.SetColor("_BaseColor", color);
        _propBlock.SetColor("_Color", color);
        renderer.SetPropertyBlock(_propBlock);
    }

    private static void ConfigureTransparentMaterial(Material mat)
    {
        if (mat == null) return;
        mat.SetFloat("_Surface", 1f);
        mat.SetFloat("_Blend", 0f);
        mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        mat.SetFloat("_ZWrite", 0f);
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.renderQueue = (int)RenderQueue.Transparent;
        mat.SetColor("_BaseColor", Color.white);
        mat.SetColor("_Color", Color.white);
    }

    public static Mesh CreateRingMesh(float innerRadius, float outerRadius, float thickness, int segments)
    {
        segments = Mathf.Max(8, segments);
        float halfH = thickness * 0.5f;
        var verts = new List<Vector3>(segments * 4);
        var normals = new List<Vector3>(segments * 4);
        var tris = new List<int>(segments * 12);

        // Top annulus + bottom annulus so visible from above and below.
        for (int i = 0; i < segments; i++)
        {
            float a = (float)i / segments * Mathf.PI * 2f;
            float cos = Mathf.Cos(a);
            float sin = Mathf.Sin(a);

            verts.Add(new Vector3(cos * innerRadius, halfH, sin * innerRadius));
            normals.Add(Vector3.up);
            verts.Add(new Vector3(cos * outerRadius, halfH, sin * outerRadius));
            normals.Add(Vector3.up);

            verts.Add(new Vector3(cos * innerRadius, -halfH, sin * innerRadius));
            normals.Add(Vector3.down);
            verts.Add(new Vector3(cos * outerRadius, -halfH, sin * outerRadius));
            normals.Add(Vector3.down);
        }

        for (int i = 0; i < segments; i++)
        {
            int cur = i * 4;
            int next = ((i + 1) % segments) * 4;

            // Top face (+Y)
            tris.Add(cur);
            tris.Add(next + 1);
            tris.Add(cur + 1);

            tris.Add(cur);
            tris.Add(next);
            tris.Add(next + 1);

            // Bottom face (-Y)
            tris.Add(cur + 2);
            tris.Add(cur + 3);
            tris.Add(next + 3);

            tris.Add(cur + 2);
            tris.Add(next + 3);
            tris.Add(next + 2);
        }

        var mesh = new Mesh { name = "PinFloorRingMesh" };
        mesh.SetVertices(verts);
        mesh.SetNormals(normals);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    private void OnDestroy()
    {
        if (_ringMesh != null) Destroy(_ringMesh);
        if (_ringMaterial != null) Destroy(_ringMaterial);
        if (_pulseMaterial != null) Destroy(_pulseMaterial);
    }
}
