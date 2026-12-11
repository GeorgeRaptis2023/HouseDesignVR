using System;
using System.Threading.Tasks;
using TMPro;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Relay;
using Unity.Services.Relay.Models;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit.UI;
public class NetworkUI : MonoBehaviour
{
    private const float PreviewRadius = 12.5f;
    private const float PreviewHeight = 11.5f;
    private const float PreviewOrbitSpeed = 6f;
    private static readonly Vector3 PreviewTarget = new Vector3(0f, 0.5f, 0f);

    private static readonly Color BackdropColor = new Color(0.04f, 0.06f, 0.09f, 0.42f);
    private static readonly Color CardColor = new Color(0.07f, 0.09f, 0.14f, 0.92f);
    private static readonly Color HudBgColor = new Color(0.07f, 0.09f, 0.14f, 0.80f);
    private static readonly Color InputBgColor = new Color(0.11f, 0.15f, 0.22f, 1f);
    private static readonly Color AccentColor = new Color(0.85f, 0.61f, 0.32f, 1f);
    private static readonly Color AccentHover = new Color(0.92f, 0.70f, 0.43f, 1f);
    private static readonly Color AccentPressed = new Color(0.72f, 0.49f, 0.23f, 1f);
    private static readonly Color SecondaryColor = new Color(0.16f, 0.21f, 0.30f, 1f);
    private static readonly Color SecondaryHover = new Color(0.22f, 0.28f, 0.40f, 1f);
    private static readonly Color SecondaryPressed = new Color(0.11f, 0.15f, 0.22f, 1f);
    private static readonly Color TextPrimary = new Color(0.95f, 0.96f, 0.98f, 1f);
    private static readonly Color TextMuted = new Color(0.66f, 0.71f, 0.79f, 1f);
    private static readonly Color TextDark = new Color(0.07f, 0.09f, 0.14f, 1f);
    private static readonly Color StatusConnected = new Color(0.30f, 0.85f, 0.55f, 1f);
    private static readonly Color StatusWaiting = new Color(0.85f, 0.61f, 0.32f, 1f);

    private Canvas _canvas;
    private GameObject _startOverlay;
    private GameObject _hudRoot;
    private GameObject _hotkeyExpanded;
    private GameObject _hotkeyCollapsed;
    private Image _statusDot;
    private TextMeshProUGUI _statusLabel;
    private TextMeshProUGUI _hudJoinCodeLabel;
    private TextMeshProUGUI _footerLabel;
    private TMP_InputField _joinCodeInputField;
    private Button _hostButton;
    private Button _clientButton;

    private Texture2D _roundedTexture;
    private Sprite _roundedSprite;
    private Camera _previewCamera;
    private bool _previewConfigured;
    private float _previewAngle = -25f;

    private InputAction _toggleHudAction;
    private bool _hudExpanded = true;
    private string _lastStatusText;
    private bool _lastVrConnected;

    private bool _servicesReady;
    private bool _isConnecting;
    private string _activeJoinCode = "";

    private void Awake()
    {
        _roundedSprite = CreateRoundedSprite(64, 14, out _roundedTexture);
        BuildUI();
        SetConnectButtonsInteractable(false);

        _toggleHudAction = new InputAction("Toggle HUD", InputActionType.Button, "<Keyboard>/h");
        _toggleHudAction.performed += OnToggleHud;
    }

    private async void Start()
    {
        await InitializeUnityServicesAsync();
    }

    private async Task InitializeUnityServicesAsync()
    {
        try
        {
            SetFooterMessage("Connecting to Unity Relay services...");

            if (UnityServices.State != ServicesInitializationState.Initialized)
            {
                await UnityServices.InitializeAsync();
            }

            if (!AuthenticationService.Instance.IsSignedIn)
            {
                await AuthenticationService.Instance.SignInAnonymouslyAsync();
            }

            _servicesReady = true;
            SetConnectButtonsInteractable(true);
            SetFooterMessage("Start Host first, then enter its code to join as VR");
        }
        catch (Exception e)
        {
            Debug.LogError($"[Relay] Unity Services initialization failed: {e}");
            SetFooterMessage("Relay init failed — check Services link & internet");
        }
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
            if (XRSettings.isDeviceActive)
            {
                PositionVrMenuInFrontOfHeadset();
            }
            else
            {
                UpdatePreviewCamera();
            }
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

    private void PositionVrMenuInFrontOfHeadset()
    {
        if (_canvas == null || _vrMenuPlaced) return;

        Camera vrCam = Camera.main;
        if (vrCam == null || !vrCam.isActiveAndEnabled) return;

        // Wait until Quest tracking reports a real eye height (> 0.3m above floor)
        if (vrCam.transform.position.y < 0.3f) return;

        Vector3 flatForward = Vector3.ProjectOnPlane(vrCam.transform.forward, Vector3.up).normalized;
        if (flatForward.sqrMagnitude < 0.01f) flatForward = Vector3.forward;

        RectTransform rect = _canvas.GetComponent<RectTransform>();
        rect.position = vrCam.transform.position + flatForward * 1.2f;
        rect.rotation = Quaternion.LookRotation(flatForward, Vector3.up);
        rect.localScale = new Vector3(0.0012f, 0.0012f, 0.0012f);

        _vrMenuPlaced = true;
    }
    private async Task StartHostWithRelayAsync()
    {
        if (!_servicesReady || _isConnecting) return;

        var manager = NetworkManager.Singleton;
        if (manager == null)
        {
            SetFooterMessage("NetworkManager not found in scene.");
            return;
        }

        _isConnecting = true;
        SetConnectButtonsInteractable(false);
        SetFooterMessage("Allocating Unity Relay session...");

        try
        {
            Allocation allocation = await RelayService.Instance.CreateAllocationAsync(1);
            _activeJoinCode = await RelayService.Instance.GetJoinCodeAsync(allocation.AllocationId);

            var transport = manager.GetComponent<UnityTransport>();
            transport.SetRelayServerData(AllocationUtils.ToRelayServerData(allocation, "dtls"));

            if (_hudJoinCodeLabel != null)
            {
                _hudJoinCodeLabel.text = $"Code: <color=#D99B52><b>{_activeJoinCode}</b></color>";
            }

            GUIUtility.systemCopyBuffer = _activeJoinCode;
            Debug.Log($"[Relay] Host started. Join Code (copied to clipboard): {_activeJoinCode}");

            if (!manager.StartHost())
            {
                SetFooterMessage("Failed to start Host.");
                SetConnectButtonsInteractable(true);
            }
        }
        catch (Exception e)
        {
            Debug.LogError($"[Relay] StartHostWithRelay failed: {e}");
            SetFooterMessage("Relay host failed — check Relay is enabled in Dashboard");
            SetConnectButtonsInteractable(true);
        }
        finally
        {
            _isConnecting = false;
        }
    }

    private async Task StartClientWithRelayAsync(string rawJoinCode)
    {
        if (!_servicesReady || _isConnecting) return;

        string joinCode = string.IsNullOrWhiteSpace(rawJoinCode) ? "" : rawJoinCode.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(joinCode))
        {
            SetFooterMessage("Enter the 6-character Relay Join Code first.");
            return;
        }

        var manager = NetworkManager.Singleton;
        if (manager == null)
        {
            SetFooterMessage("NetworkManager not found in scene.");
            return;
        }

        _isConnecting = true;
        SetConnectButtonsInteractable(false);
        SetFooterMessage($"Joining Relay session {joinCode}...");

        try
        {
            JoinAllocation joinAllocation = await RelayService.Instance.JoinAllocationAsync(joinCode);

            var transport = manager.GetComponent<UnityTransport>();
            transport.SetRelayServerData(AllocationUtils.ToRelayServerData(joinAllocation, "dtls"));

            manager.NetworkConfig.ConnectionData = Array.Empty<byte>();

            if (!manager.StartClient())
            {
                SetFooterMessage("Failed to start Client.");
                SetConnectButtonsInteractable(true);
            }
        }
        catch (Exception e)
        {
            Debug.LogError($"[Relay] StartClientWithRelay failed: {e}");
            SetFooterMessage("Invalid or expired Join Code — try again.");
            SetConnectButtonsInteractable(true);
        }
        finally
        {
            _isConnecting = false;
        }
    }

    private void SetConnectButtonsInteractable(bool interactable)
    {
        if (_hostButton != null) _hostButton.interactable = interactable;
        if (_clientButton != null) _clientButton.interactable = interactable;
        if (_joinCodeInputField != null) _joinCodeInputField.interactable = interactable;
    }

    private void SetFooterMessage(string message)
    {
        if (_footerLabel != null) _footerLabel.text = message;
    }

    private void UpdatePreviewCamera()
    {
        // Do not orbit the camera when inside a VR headset (the headset controls the camera)
        if (XRSettings.isDeviceActive) return;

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
            _previewConfigured = true;
        }

        _previewAngle += PreviewOrbitSpeed * Time.unscaledDeltaTime;
        float rad = _previewAngle * Mathf.Deg2Rad;
        Vector3 pos = new Vector3(
            Mathf.Sin(rad) * PreviewRadius,
            PreviewHeight,
            -Mathf.Cos(rad) * PreviewRadius);
        _previewCamera.transform.position = pos;
        _previewCamera.transform.LookAt(PreviewTarget, Vector3.up);
    }

    private void BuildUI()
    {
        bool isVR = XRSettings.isDeviceActive;

        var root = new GameObject("HouseDesignUI", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        _canvas = root.GetComponent<Canvas>();

        if (isVR)
        {
            _canvas.renderMode = RenderMode.WorldSpace;
            _canvas.worldCamera = Camera.main;

            root.AddComponent<TrackedDeviceGraphicRaycaster>();

            var rect = root.GetComponent<RectTransform>();
            rect.sizeDelta = new Vector2(600f, 520f);
            rect.localScale = new Vector3(0.0014f, 0.0014f, 0.0014f);

            // Place 1.3m directly in front of the active VR camera, or fallback to (2, 1.35, 1.3)
            Camera vrCam = Camera.main;
            if (vrCam != null)
            {
                Vector3 flatForward = Vector3.ProjectOnPlane(vrCam.transform.forward, Vector3.up).normalized;
                if (flatForward.sqrMagnitude < 0.01f) flatForward = Vector3.forward;

                Vector3 spawnCenter = vrCam.transform.position;
                if (spawnCenter.y < 0.5f) spawnCenter.y = 1.35f;

                rect.position = spawnCenter + flatForward * 1.3f;
                rect.rotation = Quaternion.LookRotation(flatForward, Vector3.up);
            }
            else
            {
                rect.position = new Vector3(2f, 1.35f, 1.3f);
                rect.rotation = Quaternion.identity;
            }
        }
        else
        {
            // Standard 2D overlay for PC Host
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 50;
            root.AddComponent<GraphicRaycaster>();

            var scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
        }

        BuildStartOverlay(root.transform);
        BuildPcHud(root.transform);

        // In VR World Space, make the dark backdrop transparent so it doesn't put a gray wall in front of the room
        if (isVR && _startOverlay != null && _startOverlay.TryGetComponent<Image>(out var backdropImg))
        {
            backdropImg.color = new Color(0f, 0f, 0f, 0f);
            backdropImg.raycastTarget = false;
        }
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

        if (vrConnected != _lastVrConnected || _statusDot.color == Color.clear)
        {
            _lastVrConnected = vrConnected;
            if (_statusDot != null) _statusDot.color = vrConnected ? StatusConnected : StatusWaiting;
        }
    }

    private void ApplyHudCollapseState()
    {
        if (_hotkeyExpanded != null) _hotkeyExpanded.SetActive(_hudExpanded);
        if (_hotkeyCollapsed != null) _hotkeyCollapsed.SetActive(!_hudExpanded);
    }

   

    private void BuildStartOverlay(Transform canvasRoot)
    {
        _startOverlay = CreatePanel("StartOverlay", canvasRoot, BackdropColor, false, raycastTarget: true);
        StretchFull(_startOverlay.GetComponent<RectTransform>());

        // Center card
        var card = CreatePanel("RoleCard", _startOverlay.transform, CardColor, true, raycastTarget: true);
        var cardRect = card.GetComponent<RectTransform>();
        cardRect.anchorMin = cardRect.anchorMax = new Vector2(0.5f, 0.5f);
        cardRect.pivot = new Vector2(0.5f, 0.5f);
        cardRect.sizeDelta = new Vector2(460f, 445f);

        // Top warm architectural accent bar
        var accent = CreatePanel("AccentBar", card.transform, AccentColor, false, raycastTarget: false);
        var accentRect = accent.GetComponent<RectTransform>();
        accentRect.anchorMin = new Vector2(0f, 1f);
        accentRect.anchorMax = new Vector2(1f, 1f);
        accentRect.pivot = new Vector2(0.5f, 1f);
        accentRect.sizeDelta = new Vector2(0f, 5f);

        // Eyebrow
        var eyebrow = CreateLabel("Eyebrow", card.transform, "SHARED SPATIAL WORKSPACE", 12f, FontStyles.Bold, AccentColor, TextAlignmentOptions.Center);
        eyebrow.characterSpacing = 6f;
        PlaceTop(eyebrow.rectTransform, -30f, 400f, 20f);

        // Title
        var title = CreateLabel("Title", card.transform, "HouseDesignVR", 34f, FontStyles.Bold, TextPrimary, TextAlignmentOptions.Center);
        PlaceTop(title.rectTransform, -56f, 400f, 44f);

        // Subtitle
        var subtitle = CreateLabel("Subtitle", card.transform, "Choose your role to enter the house", 15f, FontStyles.Normal, TextMuted, TextAlignmentOptions.Center);
        PlaceTop(subtitle.rectTransform, -104f, 390f, 24f);

        // Divider
        var divider = CreatePanel("Divider", card.transform, new Color(1f, 1f, 1f, 0.09f), false, raycastTarget: false);
        PlaceTop(divider.GetComponent<RectTransform>(), -142f, 380f, 1f);

        // Primary button: PC Architect (Host)
        _hostButton = CreateRoleButton(
            card.transform,
            "HostButton",
            "PC Architect  (Host)",
            "Overhead view  •  Move furniture  •  Pins, notes & lights",
            -164f,
            AccentColor,
            AccentHover,
            AccentPressed,
            TextDark,
            new Color(0.15f, 0.12f, 0.08f, 0.85f),
            () =>
            {
                SoundEffectsManager.PlayUIClick();
                _ = StartHostWithRelayAsync();
            });

        // Join Code Input Field for VR Client
        _joinCodeInputField = CreateJoinCodeInput(card.transform, -254f, 380f, 42f);

        // Secondary button: VR Designer (Client)
        _clientButton = CreateRoleButton(
            card.transform,
            "ClientButton",
            "VR Designer  (Client)",
            "First-person scale  •  Paint walls  •  Grab & place objects",
            -308f,
            SecondaryColor,
            SecondaryHover,
            SecondaryPressed,
            TextPrimary,
            TextMuted,
            () =>
            {
                SoundEffectsManager.PlayUIClick();
                _ = StartClientWithRelayAsync(_joinCodeInputField != null ? _joinCodeInputField.text : "");
            });

        // Footer hint
        _footerLabel = CreateLabel("Footer", card.transform, "Connecting to Unity Relay services...", 12f, FontStyles.Normal, new Color(0.55f, 0.60f, 0.69f, 0.9f), TextAlignmentOptions.Center);
        PlaceTop(_footerLabel.rectTransform, -402f, 400f, 20f);
    }

    private TMP_InputField CreateJoinCodeInput(Transform parent, float topOffset, float width, float height)
    {
        var inputGo = CreatePanel("JoinCodeInput", parent, InputBgColor, true, raycastTarget: true);
        PlaceTop(inputGo.GetComponent<RectTransform>(), topOffset, width, height);

        var viewport = new GameObject("TextArea", typeof(RectTransform), typeof(RectMask2D));
        viewport.transform.SetParent(inputGo.transform, false);
        var vpRect = viewport.GetComponent<RectTransform>();
        vpRect.anchorMin = Vector2.zero;
        vpRect.anchorMax = Vector2.one;
        vpRect.offsetMin = new Vector2(14f, 4f);
        vpRect.offsetMax = new Vector2(-14f, -4f);

        var placeholder = CreateLabel("Placeholder", viewport.transform, "ENTER RELAY JOIN CODE...", 14f, FontStyles.Normal, TextMuted, TextAlignmentOptions.Center);
        StretchFull(placeholder.rectTransform);

        var textComponent = CreateLabel("Text", viewport.transform, "", 16f, FontStyles.Bold, TextPrimary, TextAlignmentOptions.Center);
        textComponent.characterSpacing = 4f;
        StretchFull(textComponent.rectTransform);

        var inputField = inputGo.AddComponent<TMP_InputField>();
        inputField.textViewport = vpRect;
        inputField.textComponent = textComponent;
        inputField.placeholder = placeholder;
        inputField.characterLimit = 8;
        inputField.contentType = TMP_InputField.ContentType.Alphanumeric;
        inputField.onValueChanged.AddListener(val =>
        {
            string upper = val.ToUpperInvariant();
            if (upper != val) inputField.SetTextWithoutNotify(upper);
        });

        return inputField;
    }

    private Button CreateRoleButton(
        Transform parent,
        string name,
        string heading,
        string caption,
        float topOffset,
        Color normal,
        Color hover,
        Color pressed,
        Color titleColor,
        Color captionColor,
        UnityEngine.Events.UnityAction onClick)
    {
        var go = CreatePanel(name, parent, Color.white, true, raycastTarget: true);
        PlaceTop(go.GetComponent<RectTransform>(), topOffset, 380f, 76f);

        var button = go.AddComponent<Button>();
        button.targetGraphic = go.GetComponent<Image>();
        var colors = button.colors;
        colors.normalColor = normal;
        colors.highlightedColor = hover;
        colors.selectedColor = hover;
        colors.pressedColor = pressed;
        colors.disabledColor = new Color(normal.r * 0.55f, normal.g * 0.55f, normal.b * 0.55f, 0.65f);
        colors.fadeDuration = 0.08f;
        button.colors = colors;
        button.onClick.AddListener(onClick);

        var titleText = CreateLabel("Heading", go.transform, heading, 18f, FontStyles.Bold, titleColor, TextAlignmentOptions.Center);
        PlaceTop(titleText.rectTransform, -14f, 350f, 26f);

        var captionText = CreateLabel("Caption", go.transform, caption, 12.5f, FontStyles.Normal, captionColor, TextAlignmentOptions.Center);
        PlaceTop(captionText.rectTransform, -42f, 356f, 20f);

        return button;
    }

    private void BuildPcHud(Transform canvasRoot)
    {
        _hudRoot = new GameObject("PCArchitectHUD", typeof(RectTransform));
        _hudRoot.transform.SetParent(canvasRoot, false);
        StretchFull(_hudRoot.GetComponent<RectTransform>());
        _hudRoot.SetActive(false);

        // Top-left status pill (non-blocking: raycastTarget = false)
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

        _statusLabel = CreateLabel("StatusLabel", statusPill.transform, "PC Architect  •  Waiting for VR", 14f, FontStyles.Bold, TextPrimary, TextAlignmentOptions.MidlineLeft);
        var labelRect = _statusLabel.rectTransform;
        labelRect.anchorMin = new Vector2(0f, 0f);
        labelRect.anchorMax = new Vector2(1f, 1f);
        labelRect.offsetMin = new Vector2(34f, 0f);
        labelRect.offsetMax = new Vector2(-12f, 0f);

        // Relay Join Code pill next to StatusPill
        var codePill = CreatePanel("JoinCodePill", _hudRoot.transform, HudBgColor, true, raycastTarget: false);
        var codePillRect = codePill.GetComponent<RectTransform>();
        codePillRect.anchorMin = codePillRect.anchorMax = new Vector2(0f, 1f);
        codePillRect.pivot = new Vector2(0f, 1f);
        codePillRect.anchoredPosition = new Vector2(392f, -20f);
        codePillRect.sizeDelta = new Vector2(165f, 36f);

        _hudJoinCodeLabel = CreateLabel("JoinCodeLabel", codePill.transform, "Code: ------", 14f, FontStyles.Bold, TextPrimary, TextAlignmentOptions.Center);
        StretchFull(_hudJoinCodeLabel.rectTransform);

        // Bottom-left expanded hotkey bar (non-blocking)
        _hotkeyExpanded = CreatePanel("HotkeyBar", _hudRoot.transform, HudBgColor, true, raycastTarget: false);
        var barRect = _hotkeyExpanded.GetComponent<RectTransform>();
        barRect.anchorMin = barRect.anchorMax = new Vector2(0f, 0f);
        barRect.pivot = new Vector2(0f, 0f);
        barRect.anchoredPosition = new Vector2(20f, 20f);
        barRect.sizeDelta = new Vector2(820f, 38f);

        const string hotkeys =
            "<color=#D99B52><b>Drag</b></color> Move   " +
            "<color=#D99B52><b>←/→</b></color> Orbit   " +
            "<color=#D99B52><b>P</b></color> Pin   " +
            "<color=#D99B52><b>T</b></color> Note   " +
            "<color=#D99B52><b>M</b></color> Move VR   " +
            "<color=#D99B52><b>L</b></color> Light   " +
            "<color=#D99B52><b>N</b></color> Ambience   " +
            "<color=#8F9BB0><b>H</b> Hide</color>";

        var barLabel = CreateLabel("HotkeyLabel", _hotkeyExpanded.transform, hotkeys, 14f, FontStyles.Normal, TextPrimary, TextAlignmentOptions.MidlineLeft);
        var barLabelRect = barLabel.rectTransform;
        barLabelRect.anchorMin = Vector2.zero;
        barLabelRect.anchorMax = Vector2.one;
        barLabelRect.offsetMin = new Vector2(16f, 0f);
        barLabelRect.offsetMax = new Vector2(-16f, 0f);

        // Bottom-left collapsed chip (non-blocking)
        _hotkeyCollapsed = CreatePanel("HotkeyCollapsed", _hudRoot.transform, HudBgColor, true, raycastTarget: false);
        var chipRect = _hotkeyCollapsed.GetComponent<RectTransform>();
        chipRect.anchorMin = chipRect.anchorMax = new Vector2(0f, 0f);
        chipRect.pivot = new Vector2(0f, 0f);
        chipRect.anchoredPosition = new Vector2(20f, 20f);
        chipRect.sizeDelta = new Vector2(124f, 34f);

        var chipLabel = CreateLabel("ChipLabel", _hotkeyCollapsed.transform, "<color=#D99B52><b>H</b></color>  Controls", 13.5f, FontStyles.Normal, TextPrimary, TextAlignmentOptions.Center);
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
        TextAlignmentOptions alignment)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer));
        go.transform.SetParent(parent, false);
        var text = go.AddComponent<TextMeshProUGUI>();
        if (TMP_Settings.defaultFontAsset != null)
        {
            text.font = TMP_Settings.defaultFontAsset;
        }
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