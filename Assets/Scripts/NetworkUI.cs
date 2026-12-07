using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

public class NetworkUI : MonoBehaviour
{
    [Header("Menu Styling")]
    [SerializeField] private TMP_FontAsset _titleFont;
    [SerializeField] private TMP_FontAsset _uiFont;
    [SerializeField] private Color _menuBackgroundColor = new Color(0.96f, 0.94f, 0.88f, 1f);
    [SerializeField] private Color _subtitleColor = new Color(0.95f, 0.96f, 0.98f, 1f);

    [Header("Sprite Overrides (Προαιρετικά)")]
    [SerializeField] private Sprite _titleLogoOverride;
    [SerializeField] private Vector2 _titleLogoSize = new Vector2(820f, 125f);
    [SerializeField] private Sprite _hostButtonOverride;
    [SerializeField] private Sprite _clientButtonOverride;

    [Header("Role Cards & Subtitle Layout")]
    [SerializeField] private Vector2 _roleCardSize = new Vector2(470f, 150f);
    [SerializeField] private float _roleCardGap = 420f;
    [SerializeField] private float _roleCardBottomMargin = 100f;
    [SerializeField] private float _subtitleBottomOffset = 225f;

    [SerializeField] private float _subtitleFontSize = 15.5f;

    private const float PreviewRadius = 12.5f;
    private const float PreviewHeight = 11.5f;
    private const float PreviewOrbitSpeed = 6f;
    private static readonly Vector3 PreviewTarget = new Vector3(0f, 0.5f, 0f);

    private static readonly Color HudBgColor = new Color(0.07f, 0.09f, 0.14f, 0.84f);
    private static readonly Color AccentColor = new Color(0.92f, 0.58f, 0.16f, 1f);
    private static readonly Color VrAccentColor = new Color(0.24f, 0.58f, 0.96f, 1f);

    private static readonly Color RoleCardNormal = new Color(0.09f, 0.11f, 0.16f, 0.93f);
    private static readonly Color RoleCardHover = new Color(0.14f, 0.18f, 0.26f, 0.98f);
    private static readonly Color RoleCardPressed = new Color(0.05f, 0.07f, 0.11f, 1f);

    private static readonly Color SpriteButtonNormal = Color.white;
    private static readonly Color SpriteButtonHover = new Color(0.92f, 0.92f, 0.92f, 1f);
    private static readonly Color SpriteButtonPressed = new Color(0.80f, 0.80f, 0.80f, 1f);

    private static readonly Color TextPrimary = new Color(0.95f, 0.96f, 0.98f, 1f);
    private static readonly Color TextMuted = new Color(0.72f, 0.77f, 0.85f, 1f);

    private static readonly Color StatusConnected = new Color(0.30f, 0.85f, 0.55f, 1f);
    private static readonly Color StatusWaiting = new Color(0.95f, 0.66f, 0.29f, 1f);

    private Canvas _canvas;
    private GameObject _startOverlay;
    private GameObject _hudRoot;
    private GameObject _hotkeyExpanded;
    private GameObject _hotkeyCollapsed;
    private Image _statusDot;
    private TextMeshProUGUI _statusLabel;

    private Texture2D _roundedTexture;
    private Sprite _roundedSprite;

    private Camera _previewCamera;
    private bool _previewConfigured;
    private float _previewAngle = -25f;

    private InputAction _toggleHudAction;
    private bool _hudExpanded = true;
    private string _lastStatusText;
    private bool _lastVrConnected;

    private void Awake()
    {
        _roundedSprite = CreateRoundedSprite(64, 16, out _roundedTexture);
        BuildUI();

        _toggleHudAction = new InputAction("Toggle HUD", InputActionType.Button, "<Keyboard>/h");
        _toggleHudAction.performed += OnToggleHud;
    }

    private void OnEnable()
    {
        _toggleHudAction?.Enable();
    }

    private void OnDisable()
    {
        _toggleHudAction?.Disable();
    }

    private void OnDestroy()
    {
        if (_toggleHudAction != null)
        {
            _toggleHudAction.performed -= OnToggleHud;
            _toggleHudAction.Dispose();
        }
        if (_canvas != null) Destroy(_canvas.gameObject);
        if (_roundedSprite != null) Destroy(_roundedSprite);
        if (_roundedTexture != null) Destroy(_roundedTexture);
    }

    private void OnToggleHud(InputAction.CallbackContext context)
    {
        var manager = NetworkManager.Singleton;
        if (manager == null || !manager.IsHost || !manager.IsListening) return;
        if (IsTypingInInputField()) return;

        _hudExpanded = !_hudExpanded;
        ApplyHudCollapseState();
    }

    private static bool IsTypingInInputField()
    {
        var system = EventSystem.current;
        return system != null &&
               system.currentSelectedGameObject != null &&
               system.currentSelectedGameObject.GetComponent<TMP_InputField>() != null;
    }

    private void Update()
    {
        var manager = NetworkManager.Singleton;
        bool connected = manager != null && (manager.IsClient || manager.IsServer);

        if (_startOverlay != null && _startOverlay.activeSelf == connected)
        {
            _startOverlay.SetActive(!connected);
        }

        if (!connected)
        {
            UpdatePreviewCamera();
        }

        bool showPcHud = manager != null && manager.IsHost && manager.IsListening;
        if (_hudRoot != null)
        {
            if (_hudRoot.activeSelf != showPcHud)
            {
                _hudRoot.SetActive(showPcHud);
                if (showPcHud) ApplyHudCollapseState();
            }

            if (showPcHud)
            {
                UpdatePcStatus(manager);
            }
        }
    }

    private void UpdatePreviewCamera()
    {
        if (_previewCamera == null)
        {
            var mainGo = GameObject.Find("Main Camera");
            if (mainGo != null) _previewCamera = mainGo.GetComponent<Camera>();
            if (_previewCamera == null) _previewCamera = Camera.main;
        }
        if (_previewCamera == null || !_previewCamera.isActiveAndEnabled) return;

        if (!_previewConfigured)
        {
            int invisibleLayer = LayerMask.NameToLayer("PCInvisible");
            if (invisibleLayer >= 0)
            {
                _previewCamera.cullingMask &= ~(1 << invisibleLayer);
            }
            _previewCamera.clearFlags = CameraClearFlags.SolidColor;
            _previewConfigured = true;
        }

        _previewCamera.backgroundColor = _menuBackgroundColor;

        _previewAngle += PreviewOrbitSpeed * Time.unscaledDeltaTime;
        float rad = _previewAngle * Mathf.Deg2Rad;
        Vector3 pos = new Vector3(
            Mathf.Sin(rad) * PreviewRadius,
            PreviewHeight,
            -Mathf.Cos(rad) * PreviewRadius);
        _previewCamera.transform.position = pos;
        _previewCamera.transform.LookAt(PreviewTarget, Vector3.up);
    }

    private void UpdatePcStatus(NetworkManager manager)
    {
        bool vrConnected = manager.ConnectedClientsList != null && manager.ConnectedClientsList.Count > 1;
        string modeSuffix = "";
        if (ScenePinTool.PCPlacementActive) modeSuffix = "  •  Pin Mode (Esc)";
        else if (PCVRRelocator.PCPlacementActive) modeSuffix = "  •  Move VR (Esc)";

        string statusText = vrConnected
            ? "PC Architect  •  VR Connected" + modeSuffix
            : "PC Architect  •  Waiting for VR" + modeSuffix;

        if (statusText != _lastStatusText)
        {
            _lastStatusText = statusText;
            if (_statusLabel != null) _statusLabel.text = statusText;
        }

        if (_statusDot != null && (vrConnected != _lastVrConnected || _statusDot.color == Color.clear))
        {
            _lastVrConnected = vrConnected;
            _statusDot.color = vrConnected ? StatusConnected : StatusWaiting;
        }
    }

    private void ApplyHudCollapseState()
    {
        if (_hotkeyExpanded != null) _hotkeyExpanded.SetActive(_hudExpanded);
        if (_hotkeyCollapsed != null) _hotkeyCollapsed.SetActive(!_hudExpanded);
    }

    private void BuildUI()
    {
        var root = new GameObject("HouseDesignUI", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        _canvas = root.GetComponent<Canvas>();
        _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        _canvas.sortingOrder = 50;

        var scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        BuildStartOverlay(root.transform);
        BuildPcHud(root.transform);
    }

    private void BuildStartOverlay(Transform canvasRoot)
    {
        _startOverlay = new GameObject("StartOverlay", typeof(RectTransform));
        _startOverlay.transform.SetParent(canvasRoot, false);
        StretchFull(_startOverlay.GetComponent<RectTransform>());

        // --- TOP HEADER ---
        if (_titleLogoOverride != null)
        {
            var logoGo = new GameObject("TitleLogo", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            logoGo.transform.SetParent(_startOverlay.transform, false);
            var img = logoGo.GetComponent<Image>();
            img.sprite = _titleLogoOverride;
            img.preserveAspect = true;
            img.raycastTarget = false;
            PlaceTop(logoGo.GetComponent<RectTransform>(), -34f, _titleLogoSize.x, _titleLogoSize.y);
        }
        else
        {
            var eyebrow = CreateLabel("Eyebrow", _startOverlay.transform, "SHARED SPATIAL WORKSPACE", 13f, FontStyles.Bold, AccentColor, TextAlignmentOptions.Center, _uiFont);
            eyebrow.characterSpacing = 8f;
            PlaceTop(eyebrow.rectTransform, -36f, 700f, 22f);

            var titleRow = new GameObject("TitleRow", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(ContentSizeFitter));
            titleRow.transform.SetParent(_startOverlay.transform, false);
            var rowRect = titleRow.GetComponent<RectTransform>();
            rowRect.anchorMin = rowRect.anchorMax = new Vector2(0.5f, 1f);
            rowRect.pivot = new Vector2(0.5f, 1f);
            rowRect.anchoredPosition = new Vector2(0f, -60f);

            var layout = titleRow.GetComponent<HorizontalLayoutGroup>();
            layout.childAlignment = TextAnchor.MiddleCenter;
            layout.spacing = 0f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;

            var fitter = titleRow.GetComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            TMP_FontAsset chosenTitleFont = _titleFont != null ? _titleFont : _uiFont;

            var houseText = CreateLabel("TitleHouseDesign", titleRow.transform, "HouseDesign", 72f, FontStyles.Bold, Color.white, TextAlignmentOptions.Center, chosenTitleFont);
            houseText.characterSpacing = 1f;
            houseText.enableVertexGradient = true;
            houseText.colorGradient = new VertexGradient(
                new Color(0.32f, 0.37f, 0.45f, 1f),
                new Color(0.14f, 0.17f, 0.22f, 1f),
                new Color(0.24f, 0.28f, 0.36f, 1f),
                new Color(0.10f, 0.12f, 0.16f, 1f)
            );

            var vrText = CreateLabel("TitleVR", titleRow.transform, "VR", 72f, FontStyles.Bold, Color.white, TextAlignmentOptions.Center, chosenTitleFont);
            vrText.characterSpacing = 1f;
            vrText.enableVertexGradient = true;
            vrText.colorGradient = new VertexGradient(
                new Color(1.00f, 0.80f, 0.30f, 1f),
                new Color(0.86f, 0.44f, 0.10f, 1f),
                new Color(0.96f, 0.68f, 0.20f, 1f),
                new Color(0.72f, 0.32f, 0.06f, 1f)
            );
        }

        // --- ROLE CARDS (ΠΙΟ ΚΟΝΤΑ ΣΤΟ ΚΕΝΤΡΟ) ---
        float xOffset = (_roleCardSize.x + _roleCardGap) * 0.5f;

        CreateRoleCard(
            _startOverlay.transform,
            "HostButton",
            "PC Architect  (Host)",
            "Overhead view  •  Furniture  •  Pins, notes & lights",
            new Vector2(-xOffset, _roleCardBottomMargin),
            _roleCardSize,
            AccentColor,
            _hostButtonOverride,
            () =>
            {
                var manager = NetworkManager.Singleton;
                if (manager == null || manager.IsListening) return;
                SoundEffectsManager.PlayUIClick();
                manager.StartHost();
            });

        CreateRoleCard(
            _startOverlay.transform,
            "ClientButton",
            "VR Designer  (Client)",
            "First-person scale  •  Paint walls  •  Grab & place",
            new Vector2(xOffset, _roleCardBottomMargin),
            _roleCardSize,
            VrAccentColor,
            _clientButtonOverride,
            () =>
            {
                var manager = NetworkManager.Singleton;
                if (manager == null || manager.IsListening) return;
                SoundEffectsManager.PlayUIClick();
                manager.StartClient();
            });

        // --- SUBTITLE ΑΝΑΜΕΣΑ ΣΤΑ ΚΟΥΜΠΙΑ & ΛΙΓΟ ΠΙΟ ΠΑΝΩ ---
        var subtitle = CreateLabel("Subtitle", _startOverlay.transform, "Choose your role to enter the house", _subtitleFontSize, FontStyles.Normal, _subtitleColor, TextAlignmentOptions.Center, _uiFont);
        var subRect = subtitle.rectTransform;
        subRect.anchorMin = subRect.anchorMax = new Vector2(0.5f, 0f);
        subRect.pivot = new Vector2(0.5f, 0.5f);
        subRect.anchoredPosition = new Vector2(0f, _subtitleBottomOffset);
        subRect.sizeDelta = new Vector2(400f, 36f);
    }

    private void CreateRoleCard(
        Transform parent,
        string name,
        string heading,
        string caption,
        Vector2 anchoredPos,
        Vector2 size,
        Color accentColor,
        Sprite buttonOverride,
        UnityEngine.Events.UnityAction onClick)
    {
        bool useOverride = buttonOverride != null;
        var go = CreatePanel(name, parent, Color.white, rounded: !useOverride, raycastTarget: true);
        var rect = go.GetComponent<RectTransform>();
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0f);
        rect.pivot = new Vector2(0.5f, 0f);
        rect.anchoredPosition = anchoredPos;
        rect.sizeDelta = size;

        var img = go.GetComponent<Image>();
        var button = go.AddComponent<Button>();
        button.targetGraphic = img;
        button.onClick.AddListener(onClick);

        if (useOverride)
        {
            img.sprite = buttonOverride;
            img.type = Image.Type.Simple;
            img.preserveAspect = true;

            var colors = button.colors;
            colors.normalColor = SpriteButtonNormal;
            colors.highlightedColor = SpriteButtonHover;
            colors.selectedColor = SpriteButtonHover;
            colors.pressedColor = SpriteButtonPressed;
            colors.fadeDuration = 0.08f;
            button.colors = colors;
            return;
        }

        var fallbackColors = button.colors;
        fallbackColors.normalColor = RoleCardNormal;
        fallbackColors.highlightedColor = RoleCardHover;
        fallbackColors.selectedColor = RoleCardHover;
        fallbackColors.pressedColor = RoleCardPressed;
        fallbackColors.fadeDuration = 0.08f;
        button.colors = fallbackColors;

        var accent = CreatePanel("AccentStrip", go.transform, accentColor, false, raycastTarget: false);
        var accentRect = accent.GetComponent<RectTransform>();
        accentRect.anchorMin = new Vector2(0f, 1f);
        accentRect.anchorMax = new Vector2(1f, 1f);
        accentRect.pivot = new Vector2(0.5f, 1f);
        accentRect.anchoredPosition = Vector2.zero;
        accentRect.sizeDelta = new Vector2(-28f, 5f);

        var titleText = CreateLabel("Heading", go.transform, heading, 24f, FontStyles.Bold, TextPrimary, TextAlignmentOptions.Center, _uiFont);
        PlaceTop(titleText.rectTransform, -30f, size.x - 36f, 34f);

        var captionText = CreateLabel("Caption", go.transform, caption, 14.5f, FontStyles.Normal, TextMuted, TextAlignmentOptions.Center, _uiFont);
        PlaceTop(captionText.rectTransform, -74f, size.x - 32f, 24f);
    }

    private void BuildPcHud(Transform canvasRoot)
    {
        _hudRoot = new GameObject("PCArchitectHUD", typeof(RectTransform));
        _hudRoot.transform.SetParent(canvasRoot, false);
        StretchFull(_hudRoot.GetComponent<RectTransform>());
        _hudRoot.SetActive(false);

        var statusPill = CreatePanel("StatusPill", _hudRoot.transform, HudBgColor, true, raycastTarget: false);
        var pillRect = statusPill.GetComponent<RectTransform>();
        pillRect.anchorMin = pillRect.anchorMax = new Vector2(0f, 1f);
        pillRect.pivot = new Vector2(0f, 1f);
        pillRect.anchoredPosition = new Vector2(20f, -20f);
        pillRect.sizeDelta = new Vector2(360f, 36f);

        var dotGo = CreatePanel("StatusDot", statusPill.transform, StatusWaiting, true, raycastTarget: false);
        var dotRect = dotGo.GetComponent<RectTransform>();
        dotRect.anchorMin = dotRect.anchorMax = new Vector2(0f, 0.5f);
        dotRect.pivot = new Vector2(0f, 0.5f);
        dotRect.anchoredPosition = new Vector2(14f, 0f);
        dotRect.sizeDelta = new Vector2(10f, 10f);
        _statusDot = dotGo.GetComponent<Image>();

        _statusLabel = CreateLabel("StatusLabel", statusPill.transform, "PC Architect  •  Waiting for VR", 14f, FontStyles.Bold, TextPrimary, TextAlignmentOptions.MidlineLeft, _uiFont);
        var labelRect = _statusLabel.rectTransform;
        labelRect.anchorMin = new Vector2(0f, 0f);
        labelRect.anchorMax = new Vector2(1f, 1f);
        labelRect.offsetMin = new Vector2(34f, 0f);
        labelRect.offsetMax = new Vector2(-12f, 0f);

        _hotkeyExpanded = CreatePanel("HotkeyBar", _hudRoot.transform, HudBgColor, true, raycastTarget: false);
        var barRect = _hotkeyExpanded.GetComponent<RectTransform>();
        barRect.anchorMin = barRect.anchorMax = new Vector2(0f, 0f);
        barRect.pivot = new Vector2(0f, 0f);
        barRect.anchoredPosition = new Vector2(20f, 20f);
        barRect.sizeDelta = new Vector2(920f, 38f);

        const string hotkeys =
            "<color=#F2A94B><b>Drag</b></color> Move   " +
            "<color=#F2A94B><b>←/→</b></color> Orbit   " +
            "<color=#F2A94B><b>S</b></color> Furniture   " +
            "<color=#F2A94B><b>P</b></color> Pin   " +
            "<color=#F2A94B><b>T</b></color> Note   " +
            "<color=#F2A94B><b>M</b></color> Move VR   " +
            "<color=#F2A94B><b>L</b></color> Light   " +
            "<color=#F2A94B><b>N</b></color> Ambience   " +
            "<color=#8F9BB0><b>H</b> Hide</color>";

        var barLabel = CreateLabel("HotkeyLabel", _hotkeyExpanded.transform, hotkeys, 14f, FontStyles.Normal, TextPrimary, TextAlignmentOptions.MidlineLeft, _uiFont);
        var barLabelRect = barLabel.rectTransform;
        barLabelRect.anchorMin = Vector2.zero;
        barLabelRect.anchorMax = Vector2.one;
        barLabelRect.offsetMin = new Vector2(16f, 0f);
        barLabelRect.offsetMax = new Vector2(-16f, 0f);

        _hotkeyCollapsed = CreatePanel("HotkeyCollapsed", _hudRoot.transform, HudBgColor, true, raycastTarget: false);
        var chipRect = _hotkeyCollapsed.GetComponent<RectTransform>();
        chipRect.anchorMin = chipRect.anchorMax = new Vector2(0f, 0f);
        chipRect.pivot = new Vector2(0f, 0f);
        chipRect.anchoredPosition = new Vector2(20f, 20f);
        chipRect.sizeDelta = new Vector2(124f, 34f);

        var chipLabel = CreateLabel("ChipLabel", _hotkeyCollapsed.transform, "<color=#F2A94B><b>H</b></color>  Controls", 13.5f, FontStyles.Normal, TextPrimary, TextAlignmentOptions.Center, _uiFont);
        StretchFull(chipLabel.rectTransform);
        _hotkeyCollapsed.SetActive(false);
    }

    private GameObject CreatePanel(string name, Transform parent, Color color, bool rounded, bool raycastTarget)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.transform.SetParent(parent, false);
        var img = go.GetComponent<Image>();
        img.color = color;
        img.raycastTarget = raycastTarget;
        if (rounded && _roundedSprite != null)
        {
            img.sprite = _roundedSprite;
            img.type = Image.Type.Sliced;
        }
        return go;
    }

    private static TextMeshProUGUI CreateLabel(
        string name,
        Transform parent,
        string content,
        float fontSize,
        FontStyles style,
        Color color,
        TextAlignmentOptions alignment,
        TMP_FontAsset customFont = null)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer));
        go.transform.SetParent(parent, false);
        var text = go.AddComponent<TextMeshProUGUI>();
        if (customFont != null)
            text.font = customFont;
        else if (TMP_Settings.defaultFontAsset != null)
            text.font = TMP_Settings.defaultFontAsset;
        text.text = content;
        text.fontSize = fontSize;
        text.fontStyle = style;
        text.color = color;
        text.alignment = alignment;
        text.raycastTarget = false;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        return text;
    }

    private static void StretchFull(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    private static void PlaceTop(RectTransform rect, float yOffset, float width, float height)
    {
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 1f);
        rect.pivot = new Vector2(0.5f, 1f);
        rect.anchoredPosition = new Vector2(0f, yOffset);
        rect.sizeDelta = new Vector2(width, height);
    }

    private static Sprite CreateRoundedSprite(int size, int radius, out Texture2D texture)
    {
        texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "UIRoundedRect",
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };

        var pixels = new Color32[size * size];
        float r = radius;
        float max = size - 1f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = Mathf.Max(r - x, 0f, x - (max - r));
                float dy = Mathf.Max(r - y, 0f, y - (max - r));
                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                float alpha = Mathf.Clamp01(r + 0.5f - dist);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
            }
        }

        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        return Sprite.Create(
            texture,
            new Rect(0f, 0f, size, size),
            new Vector2(0.5f, 0.5f),
            100f,
            0u,
            SpriteMeshType.FullRect,
            new Vector4(radius + 1f, radius + 1f, radius + 1f, radius + 1f));
    }
}