using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using TMPro;
using Unity.AppUI.TextMateLib;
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

public class NetworkUI : MonoBehaviour
{
    #region 1. Inspector & Πεδία

    [Header("Menu Styling")]
    [SerializeField] private TMP_FontAsset _titleFont;
    [SerializeField] private TMP_FontAsset _uiFont;
    [SerializeField] private bool _useSkyboxBackground = true;
    [SerializeField] private bool _useThemeBackground = true;
    [SerializeField] private Color _customBackgroundColor = new Color(0.92f, 0.89f, 0.72f, 1f);

    [Header("Diagonal Divider & Left Panel")]
    [SerializeField] private bool _useDarkLeftPanel = true;
    [Range(0f, 1f)]
    [SerializeField] private float _leftPanelAlpha = 0.90f;
    [SerializeField] private float _dividerAngle = -32f;
    [SerializeField] private float _dividerXOffset = -170f; 
    private Texture2D _leftPanelGradientTex;
    private Sprite _leftPanelGradientSprite;

    [Header("Title Logo (Top-Left)")]
    [SerializeField] private Sprite _titleLogoOverride;
    [SerializeField] private Vector2 _titleLogoSize = new Vector2(850f, 200f);
    [SerializeField] private Vector2 _titleLogoMargin = new Vector2(64f, -48f);

    [Header("Preview Camera (House Framing)")]
    [SerializeField] private float _previewRadius = 12.8f;
    [SerializeField] private float _previewHeight = 12.09f;
    [SerializeField] private float _previewOrbitSpeed = 6f;
    [SerializeField] private float _previewHorizontalOffset = 5.19f; // Μεγαλύτερη τιμή = κάμερα πιο αριστερά / σπίτι πιο δεξιά

    [Header("Minimal Left Menu Buttons")]
    [SerializeField] private Vector2 _menuButtonSize = new Vector2(250f, 52f);
    [SerializeField] private float _menuButtonSpacing = 14f;
    [SerializeField] private float _menuButtonsLeftMargin = 68f;
    [SerializeField] private float _menuButtonsYOffset = -45f;

    [Header("VR World-Space Lobby & LAN Discovery")]
    [SerializeField, Tooltip("Enable in Unity Editor to preview the VR World-Space login screen without a headset.")]
    private bool _previewVrLobbyInEditor = false;
    [SerializeField, Tooltip("Auto-fill the desktop Join Code input when a local PC Host broadcasts its Relay code.")]
    private bool _autoFillDesktopJoinCode = true;

    private static readonly Vector3 PreviewTarget = new Vector3(0f, 0.5f, 0f);

    // Χρώματα κατάστασης & hover κουμπιών
    private static readonly Color StatusConnected = new Color(0.30f, 0.85f, 0.55f, 1f);
    private static readonly Color StatusWaiting = UITheme.StatusWarning;

    private static readonly Color ExitHoverColor = UITheme.PrincetonOrange;

    private enum HotkeyMode { Expanded, Collapsed, CatalogueOpen }

    private static NetworkUI _instance;

    private Canvas _canvas;
    private GameObject _startOverlay;
    private GameObject _hudRoot;

    // Diagonal Divider (για live ρύθμιση στο Play Mode)
    private RectTransform _dividerPivotRect;
    private Image _leftBackdropImage;

    // Top-left Status & Relay Code Pills
    private RectTransform _statusPillRect;
    private float _statusTargetWidth = 360f;
    private Image _statusDot;
    private TextMeshProUGUI _statusLabel;
    private RectTransform _joinCodePillRect;
    private TextMeshProUGUI _hudJoinCodeLabel;

    // Top-center Mode Hint Pill
    private GameObject _modeHintRoot;
    private RectTransform _modeHintRect;
    private TextMeshProUGUI _modeHintLabel;
    private float _modeHintTargetWidth = 320f;

    // Bottom-left Morphing Hotkey Bar
    private RectTransform _hotkeyRect;
    private TextMeshProUGUI _hotkeyLabel;
    private HotkeyMode _hotkeyMode = HotkeyMode.Expanded;
    private Vector2 _hotkeyTargetSize = new Vector2(920f, 38f);

    // Start Menu Relay Controls
    private TMP_InputField _joinCodeInputField;
    private TextMeshProUGUI _footerLabel;
    private Button _hostButton;
    private Button _clientButton;

    private Texture2D _hudRoundedTex;
    private Sprite _hudRoundedSprite;

    private Camera _previewCamera;
    private bool _previewConfigured;
    private float _previewAngle = -25f;

    private InputAction _toggleHudAction;
    private bool _hudExpanded = true;
    private string _lastStatusText;
    private bool _lastVrConnected;

    private bool _servicesReady;
    private bool _isConnecting;
    private string _activeJoinCode = string.Empty;
    private string _currentStatusMessage = string.Empty;
    private string _lastAutoFilledCode = string.Empty;
    private string _lastMultiHostSummary = string.Empty;
    private readonly List<DiscoveredRelaySession> _desktopDiscoveryBuffer = new List<DiscoveredRelaySession>(4);
    private LanRelayCodeDiscovery _lanDiscovery;
    private VRLobbyUI _vrLobby;

    public bool IsServicesReady => _servicesReady;
    public bool IsConnecting => _isConnecting;
    public string CurrentStatusMessage => _currentStatusMessage;
    public event Action<string> StatusMessageChanged;

    public Task JoinRelayAsVRAsync(string joinCode) => StartClientWithRelayAsync(joinCode);

    #endregion

    #region 2. Unity Lifecycle & Input

    private void Awake()
    {
        _instance = this;
        _hudRoundedSprite = CreateRoundedSprite(64, 10, out _hudRoundedTex);
        BuildUI();
        SetConnectButtonsInteractable(false);

        _toggleHudAction = new InputAction("Toggle HUD", InputActionType.Button, "<Keyboard>/h");
        _toggleHudAction.performed += OnToggleHud;

        _lanDiscovery = new LanRelayCodeDiscovery();
        _lanDiscovery.StartListening();

        _vrLobby = GetComponent<VRLobbyUI>() ?? gameObject.AddComponent<VRLobbyUI>();
        _vrLobby.Initialize(this, _lanDiscovery, _titleFont, _uiFont, _previewVrLobbyInEditor);
    }

    private async void Start()
    {
        await InitializeUnityServicesAsync();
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
        if (_instance == this) _instance = null;
        if (_toggleHudAction != null)
        {
            _toggleHudAction.performed -= OnToggleHud;
            _toggleHudAction.Dispose();
        }
        if (_canvas != null) Destroy(_canvas.gameObject);
        if (_hudRoundedSprite != null) Destroy(_hudRoundedSprite);
        if (_hudRoundedTex != null) Destroy(_hudRoundedTex);
        if (_leftPanelGradientSprite != null) Destroy(_leftPanelGradientSprite);
        if (_leftPanelGradientTex != null) Destroy(_leftPanelGradientTex);
        _lanDiscovery?.Dispose();
        _lanDiscovery = null;
    }

    private void OnToggleHud(InputAction.CallbackContext context)
    {
        var manager = NetworkManager.Singleton;
        if (manager == null || !manager.IsHost || !manager.IsListening) return;
        if (PCFurnitureMenu.IsOpen || IsTypingInInputField()) return;

        _hudExpanded = !_hudExpanded;
        SoundEffectsManager.PlayModeToggle(_hudExpanded);
        RefreshHotkeyState(immediate: false);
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
        bool vrLobbyActive = _vrLobby != null && _vrLobby.IsShowingLobby;
        bool showDesktopOverlay = !connected && !vrLobbyActive;

        if (_startOverlay != null && _startOverlay.activeSelf != showDesktopOverlay)
        {
            _startOverlay.SetActive(showDesktopOverlay);
        }

        if (!connected && !vrLobbyActive)
        {
            UpdatePreviewCamera();
        }

        UpdateLanDiscoveryState(manager, connected);

        // Το HUD μένει ενεργό και όταν ανοίγει το Catalogue για να κάνει morph το keybind pill
        bool showPcHud = manager != null && manager.IsHost && manager.IsListening;
        if (_hudRoot != null)
        {
            if (_hudRoot.activeSelf != showPcHud)
            {
                _hudRoot.SetActive(showPcHud);
                if (showPcHud) RefreshHotkeyState(immediate: true);
            }

            if (showPcHud)
            {
                UpdatePcStatus(manager);
                UpdateHudAnimations();
            }
        }
    }

    #endregion

    #region 3. Unity Relay Networking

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
            SetFooterMessage("Start PC Designer first, or enter a Join Code for VR");
        }
        catch (Exception e)
        {
            Debug.LogError($"[Relay] Unity Services initialization failed: {e}");
            SetFooterMessage("Relay init failed — check Services link & internet");
        }
    }

    private async Task StartHostWithRelayAsync()
    {
        if (!_servicesReady || _isConnecting) return;

        var manager = NetworkManager.Singleton;
        if (manager == null)
        {
            SoundEffectsManager.PlayError();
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
                _hudJoinCodeLabel.text = $"Code: <color={UITheme.HexGold}><b>{_activeJoinCode}</b></color>";
            }

            GUIUtility.systemCopyBuffer = _activeJoinCode;
            Debug.Log($"[Relay] Host started. Join Code (copied to clipboard): {_activeJoinCode}");

            if (!manager.StartHost())
            {
                SoundEffectsManager.PlayError();
                SetFooterMessage("Failed to start Host.");
                SetConnectButtonsInteractable(true);
            }
            else
            {
                _lanDiscovery?.StopListening();
                _lanDiscovery?.StartBroadcasting(_activeJoinCode, SystemInfo.deviceName);
            }
        }
        catch (Exception e)
        {
            Debug.LogError($"[Relay] StartHostWithRelay failed: {e}");
            SoundEffectsManager.PlayError();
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

        string joinCode = string.IsNullOrWhiteSpace(rawJoinCode) ? string.Empty : rawJoinCode.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(joinCode))
        {
            SoundEffectsManager.PlayError();
            SetFooterMessage("Enter the 6-character Relay Join Code first.");
            return;
        }

        var manager = NetworkManager.Singleton;
        if (manager == null)
        {
            SoundEffectsManager.PlayError();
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
                SoundEffectsManager.PlayError();
                SetFooterMessage("Failed to start Client.");
                SetConnectButtonsInteractable(true);
            }
        }
        catch (Exception e)
        {
            Debug.LogError($"[Relay] StartClientWithRelay failed: {e}");
            SoundEffectsManager.PlayError();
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
        _currentStatusMessage = message ?? string.Empty;
        if (_footerLabel != null) _footerLabel.text = _currentStatusMessage;
        StatusMessageChanged?.Invoke(_currentStatusMessage);
    }

    private void UpdateLanDiscoveryState(NetworkManager manager, bool connected)
    {
        if (_lanDiscovery == null) return;

        if (!connected)
        {
            if (_lanDiscovery.IsBroadcasting)
                _lanDiscovery.StopBroadcasting();
            if (!_lanDiscovery.IsListening)
                _lanDiscovery.StartListening();
            return;
        }

        if (manager != null && manager.IsHost)
        {
            bool vrConnected = manager.ConnectedClientsList != null && manager.ConnectedClientsList.Count > 1;
            if (vrConnected)
            {
                if (_lanDiscovery.IsBroadcasting)
                    _lanDiscovery.StopBroadcasting();
            }
            else if (!string.IsNullOrEmpty(_activeJoinCode) && !_lanDiscovery.IsBroadcasting)
            {
                _lanDiscovery.StartBroadcasting(_activeJoinCode, SystemInfo.deviceName);
            }
        }
        else if (_lanDiscovery.IsListening)
        {
            _lanDiscovery.StopListening();
        }
    }

    private void TryAutoFillDesktopJoinCode()
    {
        if (!_autoFillDesktopJoinCode || _lanDiscovery == null || _joinCodeInputField == null || _joinCodeInputField.isFocused)
            return;

        int count = _lanDiscovery.GetActiveSessions(4.5, _desktopDiscoveryBuffer);
        if (count == 1)
        {
            _lastMultiHostSummary = string.Empty;
            var session = _desktopDiscoveryBuffer[0];
            bool canOverwrite = string.IsNullOrEmpty(_joinCodeInputField.text) ||
                                string.Equals(_joinCodeInputField.text, _lastAutoFilledCode, StringComparison.OrdinalIgnoreCase);
            if (canOverwrite && !string.Equals(_joinCodeInputField.text, session.JoinCode, StringComparison.Ordinal))
            {
                _joinCodeInputField.text = session.JoinCode;
                _lastAutoFilledCode = session.JoinCode;

                if (_servicesReady && !_isConnecting)
                {
                    SetFooterMessage($"Detected local session {session.JoinCode} ({session.HostName}) — click VR DESIGNER to join");
                }
            }
        }
        else if (count >= 2 && _servicesReady && !_isConnecting)
        {
            // Do not flip the input box between competing hosts; list their codes clearly in the footer
            string codes = string.Empty;
            int shown = Mathf.Min(count, 3);
            for (int i = 0; i < shown; i++)
            {
                if (i > 0) codes += ", ";
                codes += _desktopDiscoveryBuffer[i].JoinCode;
            }
            string summary = $"{count} local sessions found ({codes}) — enter the code you want";
            if (!string.Equals(summary, _lastMultiHostSummary, StringComparison.Ordinal))
            {
                _lastMultiHostSummary = summary;
                SetFooterMessage(summary);
            }
        }
        else if (count == 0)
        {
            _lastMultiHostSummary = string.Empty;
        }
    }

    #endregion

    #region 4. Preview Camera, Mode Hints & HUD Logic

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
            _previewConfigured = true;
        }

        if (_useSkyboxBackground)
        {
            _previewCamera.clearFlags = CameraClearFlags.Skybox;
        }
        else
        {
            _previewCamera.clearFlags = CameraClearFlags.SolidColor;
            _previewCamera.backgroundColor = _useThemeBackground ? UITheme.VanillaCustard : _customBackgroundColor;
        }

        _previewAngle += _previewOrbitSpeed * Time.unscaledDeltaTime;
        float rad = _previewAngle * Mathf.Deg2Rad;
        Vector3 pos = new Vector3(
            Mathf.Sin(rad) * _previewRadius,
            _previewHeight,
            -Mathf.Cos(rad) * _previewRadius);

        // Μετατοπίζει την κάμερα και το σημείο εστίασης προς τα αριστερά ώστε το σπίτι να κάθεται δεξιά στο κάδρο
        Vector3 toHouseXZ = PreviewTarget - pos;
        toHouseXZ.y = 0f;
        Vector3 camRight = Vector3.Cross(Vector3.up, toHouseXZ.normalized);

        Vector3 shiftedPos = pos - camRight * (_previewHorizontalOffset * 0.45f);
        Vector3 shiftedTarget = PreviewTarget - camRight * _previewHorizontalOffset;

        _previewCamera.transform.position = shiftedPos;
        _previewCamera.transform.LookAt(shiftedTarget, Vector3.up);
    }

    private void UpdateDiagonalDividerLive()
    {
        if (_dividerPivotRect != null)
        {
            _dividerPivotRect.anchoredPosition = new Vector2(_dividerXOffset, 0f);
            _dividerPivotRect.localRotation = Quaternion.Euler(0f, 0f, _dividerAngle);
        }

        if (_leftBackdropImage != null)
        {
            _leftBackdropImage.enabled = _useDarkLeftPanel;
            _leftBackdropImage.color = UITheme.Hex(0x003049, _leftPanelAlpha);
        }
    }

    private void UpdatePcStatus(NetworkManager manager)
    {
        bool vrConnected = manager.ConnectedClientsList != null && manager.ConnectedClientsList.Count > 1;
        string modeSuffix = "";
        if (ScenePinTool.PCPlacementActive) modeSuffix = "  •  Pin Mode (Esc)";
        else if (PCVRRelocator.PCPlacementActive) modeSuffix = "  •  Move VR (Esc)";
        else if (PCSceneNoteTool.PCPlacementActive) modeSuffix = "  •  Note Mode (Esc)";

        string statusText = vrConnected
            ? "PC Architect  •  VR Connected" + modeSuffix
            : "PC Architect  •  Waiting for VR" + modeSuffix;

        if (statusText != _lastStatusText)
        {
            _lastStatusText = statusText;
            if (_statusLabel != null)
            {
                _statusLabel.text = statusText;
                _statusLabel.ForceMeshUpdate();
                _statusTargetWidth = Mathf.Max(260f, _statusLabel.preferredWidth + 52f);
            }
        }

        if (vrConnected && !_lastVrConnected)
        {
            SoundEffectsManager.PlayVRConnected();
        }

        if (_statusDot != null && (vrConnected != _lastVrConnected || _statusDot.color == Color.clear))
        {
            _lastVrConnected = vrConnected;
            _statusDot.color = vrConnected ? StatusConnected : StatusWaiting;
        }
    }

    private void RefreshHotkeyState(bool immediate)
    {
        if (_hotkeyRect == null || _hotkeyLabel == null) return;

        HotkeyMode desired = PCFurnitureMenu.IsOpen
            ? HotkeyMode.CatalogueOpen
            : (_hudExpanded ? HotkeyMode.Expanded : HotkeyMode.Collapsed);

        if (!immediate && desired == _hotkeyMode) return;
        _hotkeyMode = desired;

        switch (desired)
        {
            case HotkeyMode.CatalogueOpen:
                _hotkeyTargetSize = new Vector2(196f, 38f);
                _hotkeyLabel.alignment = TextAlignmentOptions.Center;
                _hotkeyLabel.text = $"<color={UITheme.HexGold}><b>Esc / S</b></color>  :  Exit";
                break;

            case HotkeyMode.Collapsed:
                _hotkeyTargetSize = new Vector2(132f, 36f);
                _hotkeyLabel.alignment = TextAlignmentOptions.Center;
                _hotkeyLabel.text = $"<color={UITheme.HexGold}><b>H</b></color>  Controls";
                break;

            default: // Expanded
                _hotkeyTargetSize = new Vector2(920f, 38f);
                _hotkeyLabel.alignment = TextAlignmentOptions.MidlineLeft;
                _hotkeyLabel.text =
                    $"<color={UITheme.HexGold}><b>Drag</b></color> Move   " +
                    $"<color={UITheme.HexGold}><b>←/→</b></color> Orbit   " +
                    $"<color={UITheme.HexGold}><b>S</b></color> Furniture   " +
                    $"<color={UITheme.HexGold}><b>P</b></color> Pin   " +
                    $"<color={UITheme.HexGold}><b>T</b></color> Note   " +
                    $"<color={UITheme.HexGold}><b>M</b></color> Move VR   " +
                    $"<color={UITheme.HexGold}><b>L</b></color> Light   " +
                    $"<color={UITheme.HexGold}><b>N</b></color> Ambience   " +
                    "<color=#9AB4C2><b>H</b> Hide</color>";
                break;
        }

        if (immediate)
        {
            _hotkeyRect.sizeDelta = _hotkeyTargetSize;
            _hotkeyLabel.alpha = 1f;
        }
        else
        {
            _hotkeyLabel.alpha = 0f;
        }
    }

    private void UpdateHudAnimations()
    {
        RefreshHotkeyState(immediate: false);
        float t = 1f - Mathf.Exp(-14f * Time.unscaledDeltaTime);

        if (_hotkeyRect != null && _hotkeyLabel != null)
        {
            _hotkeyRect.sizeDelta = Vector2.Lerp(_hotkeyRect.sizeDelta, _hotkeyTargetSize, t);
            _hotkeyLabel.alpha = Mathf.Lerp(_hotkeyLabel.alpha, 1f, t);
        }

        if (_statusPillRect != null)
        {
            _statusPillRect.sizeDelta = Vector2.Lerp(
                _statusPillRect.sizeDelta,
                new Vector2(_statusTargetWidth, 36f),
                t);

            // Το JoinCodePill ακολουθεί δυναμικά τη δεξιά άκρη του StatusPill
            if (_joinCodePillRect != null)
            {
                float codeX = _statusPillRect.anchoredPosition.x + _statusPillRect.sizeDelta.x + 12f;
                _joinCodePillRect.anchoredPosition = new Vector2(codeX, -20f);
            }
        }

        if (_modeHintRoot != null && _modeHintRoot.activeSelf && _modeHintRect != null)
        {
            _modeHintRect.sizeDelta = Vector2.Lerp(
                _modeHintRect.sizeDelta,
                new Vector2(_modeHintTargetWidth, 36f),
                t);
        }
    }

    public static void ShowModeHint(string text)
    {
        if (_instance != null) _instance.SetModeHint(text);
    }

    public static void HideModeHint()
    {
        if (_instance != null) _instance.SetModeHint(null);
    }

    private void SetModeHint(string text)
    {
        if (_modeHintRoot == null || _modeHintLabel == null || _modeHintRect == null) return;

        if (string.IsNullOrEmpty(text))
        {
            _modeHintRoot.SetActive(false);
            return;
        }

        bool wasInactive = !_modeHintRoot.activeSelf;
        _modeHintRoot.SetActive(true);

        _modeHintLabel.text = text;
        _modeHintLabel.ForceMeshUpdate();
        _modeHintTargetWidth = Mathf.Clamp(_modeHintLabel.preferredWidth + 36f, 180f, 920f);

        if (wasInactive)
        {
            _modeHintRect.sizeDelta = new Vector2(_modeHintTargetWidth, 36f);
        }
    }

    #endregion

    #region 5. Κατασκευή Start Menu & HUD

    private void BuildUI()
    {
        var root = new GameObject("HouseDesignUI", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        _canvas = root.GetComponent<Canvas>();
        _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        _canvas.sortingOrder = 120;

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

        // --- DIAGONAL DIVIDER & DARK LEFT PANEL (πρώτο, πίσω από logo και κουμπιά) ---
        BuildDiagonalDivider(_startOverlay.transform);

        Color btnNormalText = _useDarkLeftPanel ? UITheme.TextPrimary : UITheme.DeepSpaceBlue;

        // --- TOP-LEFT LOGO ---
        if (_titleLogoOverride != null)
        {
            var logoGo = new GameObject("TitleLogo", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            logoGo.transform.SetParent(_startOverlay.transform, false);
            var img = logoGo.GetComponent<Image>();
            img.sprite = _titleLogoOverride;
            img.preserveAspect = true;
            img.raycastTarget = false;

            var logoRect = logoGo.GetComponent<RectTransform>();
            logoRect.anchorMin = logoRect.anchorMax = new Vector2(0f, 1f);
            logoRect.pivot = new Vector2(0f, 1f);
            logoRect.anchoredPosition = _titleLogoMargin;
            logoRect.sizeDelta = _titleLogoSize;
        }
        else
        {
            TMP_FontAsset chosenTitleFont = _titleFont != null ? _titleFont : _uiFont;
            string vrAccentHex = _useDarkLeftPanel
                ? "#" + ColorUtility.ToHtmlStringRGB(UITheme.VanillaCustard)
                : UITheme.HexRed;
            Color mainTitleColor = _useDarkLeftPanel ? Color.white : UITheme.DeepSpaceBlue;

            var titleText = CreateLabel(
                "TitleFallback",
                _startOverlay.transform,
                $"HouseDesign<color={vrAccentHex}>VR</color>",
                80f,
                FontStyles.Bold,
                mainTitleColor,
                TextAlignmentOptions.MidlineLeft,
                chosenTitleFont);

            var titleRect = titleText.rectTransform;
            titleRect.anchorMin = titleRect.anchorMax = new Vector2(0f, 1f);
            titleRect.pivot = new Vector2(0f, 1f);
            titleRect.anchoredPosition = _titleLogoMargin;
            titleRect.sizeDelta = new Vector2(760f, 96f);
        }

        // --- MINIMAL STACKED BUTTONS + RELAY JOIN CODE ---
        float stepY = _menuButtonSize.y + _menuButtonSpacing;
        float topButtonY = _menuButtonsYOffset + stepY * 1.25f;

        _hostButton = CreateMinimalMenuButton(
            _startOverlay.transform,
            "HostButton",
            "PC DESIGNER",
            new Vector2(_menuButtonsLeftMargin, topButtonY),
            btnNormalText,
            UITheme.SunflowerGold,
            UITheme.DeepSpaceBlue,
            () =>
            {
                SoundEffectsManager.PlayUIClick();
                _ = StartHostWithRelayAsync();
            });

        float clientY = topButtonY - stepY;
        Color vrHoverFill = _useDarkLeftPanel ? UITheme.VanillaCustard : UITheme.DeepSpaceBlue;
        Color vrHoverText = _useDarkLeftPanel ? UITheme.DeepSpaceBlue : UITheme.TextPrimary;

        _clientButton = CreateMinimalMenuButton(
            _startOverlay.transform,
            "ClientButton",
            "VR DESIGNER",
            new Vector2(_menuButtonsLeftMargin, clientY),
            btnNormalText,
            vrHoverFill,
            vrHoverText,
            () =>
            {
                string code = _joinCodeInputField != null ? _joinCodeInputField.text : string.Empty;
                if (!string.IsNullOrWhiteSpace(code)) SoundEffectsManager.PlayUIClick();
                _ = StartClientWithRelayAsync(code);
            });

        // Διακριτικό πεδίο εισαγωγής Relay Join Code ακριβώς κάτω από το VR DESIGNER
        float joinInputY = clientY - (_menuButtonSize.y * 0.5f) - 27f;
        _joinCodeInputField = CreateJoinCodeInput(
            _startOverlay.transform,
            new Vector2(_menuButtonsLeftMargin, joinInputY),
            new Vector2(_menuButtonSize.x, 42f));

        float exitY = joinInputY - 21f - _menuButtonSpacing - (_menuButtonSize.y * 0.5f) - 6f;
        CreateMinimalMenuButton(
            _startOverlay.transform,
            "ExitButton",
            "EXIT",
            new Vector2(_menuButtonsLeftMargin, exitY),
            btnNormalText,
            ExitHoverColor,
            UITheme.TextPrimary,
            () =>
            {
                SoundEffectsManager.PlayUIClick();
#if UNITY_EDITOR
                UnityEditor.EditorApplication.isPlaying = false;
#else
                Application.Quit();
#endif
            });

        // Διακριτική ένδειξη κατάστασης Relay κάτω από τα κουμπιά
        Color footerColor = _useDarkLeftPanel
            ? new Color(UITheme.VanillaCustard.r, UITheme.VanillaCustard.g, UITheme.VanillaCustard.b, 0.72f)
            : UITheme.Hex(0x003049, 0.72f);

        _footerLabel = CreateLabel(
            "RelayStatusFooter",
            _startOverlay.transform,
            "Connecting to Unity Relay services...",
            13.5f,
            FontStyles.Normal,
            footerColor,
            TextAlignmentOptions.MidlineLeft,
            _uiFont);
        var footerRect = _footerLabel.rectTransform;
        footerRect.anchorMin = footerRect.anchorMax = new Vector2(0f, 0.5f);
        footerRect.pivot = new Vector2(0f, 0.5f);
        footerRect.anchoredPosition = new Vector2(_menuButtonsLeftMargin + 18f, exitY - (_menuButtonSize.y * 0.5f) - 24f);
        footerRect.sizeDelta = new Vector2(520f, 24f);

#if UNITY_EDITOR
        // Per-window Editor shortcut so MPPM Player 2 can preview the VR World-Space Lobby
        // while Player 1 runs normally as PC Designer Host.
        var vrPreviewGo = CreatePanel("VrLobbyPreviewButton", _startOverlay.transform, UITheme.Hex(0x003049, 0.88f), true, raycastTarget: true);
        var vrPreviewRect = vrPreviewGo.GetComponent<RectTransform>();
        vrPreviewRect.anchorMin = vrPreviewRect.anchorMax = new Vector2(1f, 0f);
        vrPreviewRect.pivot = new Vector2(1f, 0f);
        vrPreviewRect.anchoredPosition = new Vector2(-28f, 24f);
        vrPreviewRect.sizeDelta = new Vector2(210f, 40f);

        var vrPreviewBtn = vrPreviewGo.AddComponent<Button>();
        vrPreviewBtn.targetGraphic = vrPreviewGo.GetComponent<Image>();
        vrPreviewBtn.onClick.AddListener(() =>
        {
            SoundEffectsManager.PlayUIClick();
            _vrLobby?.SetEditorPreviewEnabled(true);
        });

        var vrPreviewLabel = CreateLabel(
            "Label",
            vrPreviewGo.transform,
            "VR LOBBY PREVIEW",
            14f,
            FontStyles.Bold,
            UITheme.SunflowerGold,
            TextAlignmentOptions.Center,
            _uiFont);
        StretchFull(vrPreviewLabel.rectTransform);
#endif
    }

    private void BuildDiagonalDivider(Transform parent)
    {
        var pivotGo = new GameObject("DiagonalDivider", typeof(RectTransform));
        pivotGo.transform.SetParent(parent, false);
        _dividerPivotRect = pivotGo.GetComponent<RectTransform>();
        _dividerPivotRect.anchorMin = _dividerPivotRect.anchorMax = new Vector2(0.5f, 0.5f);
        _dividerPivotRect.pivot = new Vector2(0.5f, 0.5f);
        _dividerPivotRect.anchoredPosition = new Vector2(_dividerXOffset, 0f);
        _dividerPivotRect.sizeDelta = new Vector2(0f, 2600f);
        _dividerPivotRect.localRotation = Quaternion.Euler(0f, 0f, _dividerAngle);

        if (_leftPanelGradientSprite == null)
        {
            _leftPanelGradientSprite = CreateLeftVignetteSprite(128, out _leftPanelGradientTex);
        }

        // Σκούρο vignette πάνελ: έντονο αριστερά, απαλαίνει προς τη διαγώνιο
        var leftPanel = CreatePanel("LeftBackdrop", pivotGo.transform, UITheme.Hex(0x003049, _leftPanelAlpha), false, raycastTarget: false);
        var lpRect = leftPanel.GetComponent<RectTransform>();
        lpRect.anchorMin = lpRect.anchorMax = new Vector2(0.5f, 0.5f);
        lpRect.pivot = new Vector2(1f, 0.5f);
        lpRect.anchoredPosition = Vector2.zero;
        lpRect.sizeDelta = new Vector2(1450f, 2600f);
        _leftBackdropImage = leftPanel.GetComponent<Image>();
        _leftBackdropImage.sprite = _leftPanelGradientSprite;
        _leftBackdropImage.type = Image.Type.Simple;
        _leftBackdropImage.enabled = _useDarkLeftPanel;

        // Πρώτη γραμμή: creamy (UITheme.VanillaCustard)
        var accentLine = CreatePanel("AccentLine", pivotGo.transform, UITheme.VanillaCustard, false, raycastTarget: false);
        var alRect = accentLine.GetComponent<RectTransform>();
        alRect.anchorMin = alRect.anchorMax = new Vector2(0.5f, 0.5f);
        alRect.anchoredPosition = new Vector2(0f, 0f);
        alRect.sizeDelta = new Vector2(5f, 2600f);

        // Δεύτερη γραμμή: καθαρό λευκό με μικρό κενό δίπλα
        var whiteLine = CreatePanel("WhiteLine", pivotGo.transform, new Color(1f, 1f, 1f, 0.92f), false, raycastTarget: false);
        var wlRect = whiteLine.GetComponent<RectTransform>();
        wlRect.anchorMin = wlRect.anchorMax = new Vector2(0.5f, 0.5f);
        wlRect.anchoredPosition = new Vector2(9f, 0f);
        wlRect.sizeDelta = new Vector2(3f, 2600f);
    }

    private static Sprite CreateLeftVignetteSprite(int width, out Texture2D texture)
    {
        texture = new Texture2D(width, 1, TextureFormat.RGBA32, false)
        {
            name = "LeftPanelVignetteGradient",
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };

        var pixels = new Color32[width];
        for (int x = 0; x < width; x++)
        {
            // t = 0 στην αριστερή/εσωτερική πλευρά (έντονο), t = 1 πάνω στη διαγώνιο (απαλό)
            float t = x / (float)(width - 1);
            float fade = Mathf.Clamp01((t - 0.22f) / 0.78f);
            float alpha = Mathf.Lerp(1f, 0.18f, Mathf.SmoothStep(0f, 1f, fade));
            pixels[x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
        }

        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        return Sprite.Create(texture, new Rect(0f, 0f, width, 1f), new Vector2(0.5f, 0.5f), 100f);
    }

    private TMP_InputField CreateJoinCodeInput(Transform parent, Vector2 anchoredPos, Vector2 size)
    {
        Color inputBg = _useDarkLeftPanel
            ? new Color(1f, 1f, 1f, 0.11f)
            : UITheme.Hex(0x003049, 0.09f);
        Color placeholderColor = _useDarkLeftPanel
            ? new Color(UITheme.VanillaCustard.r, UITheme.VanillaCustard.g, UITheme.VanillaCustard.b, 0.52f)
            : UITheme.Hex(0x003049, 0.48f);
        Color inputTextColor = _useDarkLeftPanel ? UITheme.TextPrimary : UITheme.DeepSpaceBlue;

        var inputGo = CreatePanel("JoinCodeInput", parent, inputBg, true, raycastTarget: true);
        var rect = inputGo.GetComponent<RectTransform>();
        rect.anchorMin = rect.anchorMax = new Vector2(0f, 0.5f);
        rect.pivot = new Vector2(0f, 0.5f);
        rect.anchoredPosition = anchoredPos;
        rect.sizeDelta = size;

        var viewport = new GameObject("TextArea", typeof(RectTransform), typeof(RectMask2D));
        viewport.transform.SetParent(inputGo.transform, false);
        var vpRect = viewport.GetComponent<RectTransform>();
        vpRect.anchorMin = Vector2.zero;
        vpRect.anchorMax = Vector2.one;
        vpRect.offsetMin = new Vector2(18f, 4f);
        vpRect.offsetMax = new Vector2(-18f, -4f);

        var placeholder = CreateLabel("Placeholder", viewport.transform, "RELAY JOIN CODE...", 13.5f, FontStyles.Bold, placeholderColor, TextAlignmentOptions.MidlineLeft, _uiFont);
        placeholder.characterSpacing = 2.4f;
        StretchFull(placeholder.rectTransform);

        var textComponent = CreateLabel("Text", viewport.transform, string.Empty, 16.5f, FontStyles.Bold, inputTextColor, TextAlignmentOptions.MidlineLeft, _uiFont);
        textComponent.characterSpacing = 4f;
        StretchFull(textComponent.rectTransform);

        var inputField = inputGo.AddComponent<TMP_InputField>();
        inputField.textViewport = vpRect;
        inputField.textComponent = textComponent;
        inputField.placeholder = placeholder;
        inputField.caretColor = UITheme.SunflowerGold;
        inputField.customCaretColor = true;
        inputField.selectionColor = UITheme.Hex(0xFCBF49, 0.45f);
        inputField.characterLimit = 8;
        inputField.contentType = TMP_InputField.ContentType.Alphanumeric;
        inputField.onValueChanged.AddListener(val =>
        {
            SoundEffectsManager.PlayTyping();
            string upper = val.ToUpperInvariant();
            if (upper != val) inputField.SetTextWithoutNotify(upper);
        });

        return inputField;
    }

    private Button CreateMinimalMenuButton(
        Transform parent,
        string name,
        string labelText,
        Vector2 anchoredPos,
        Color normalTextColor,
        Color hoverFillColor,
        Color hoverTextColor,
        UnityEngine.Events.UnityAction onClick)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button), typeof(Shadow));
        go.transform.SetParent(parent, false);

        var rect = go.GetComponent<RectTransform>();
        rect.anchorMin = rect.anchorMax = new Vector2(0f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        Vector2 centeredPos = new Vector2(anchoredPos.x + _menuButtonSize.x * 0.5f, anchoredPos.y);
        rect.anchoredPosition = centeredPos;
        rect.sizeDelta = _menuButtonSize;

        Color transparentHover = new Color(hoverFillColor.r, hoverFillColor.g, hoverFillColor.b, 0f);

        var fillImg = go.GetComponent<Image>();
        fillImg.sprite = _hudRoundedSprite;
        fillImg.type = Image.Type.Sliced;
        fillImg.color = transparentHover;
        fillImg.raycastTarget = true;

        var shadow = go.GetComponent<Shadow>();
        shadow.effectColor = new Color(0f, 0.08f, 0.14f, 0f);
        shadow.effectDistance = Vector2.zero;

        var button = go.GetComponent<Button>();
        button.transition = Selectable.Transition.None;
        button.onClick.AddListener(onClick);

        var label = CreateLabel("Label", go.transform, labelText, 19.5f, FontStyles.Bold, normalTextColor, TextAlignmentOptions.MidlineLeft, _uiFont);
        label.characterSpacing = 3.2f;
        var labelRect = label.rectTransform;
        labelRect.anchorMin = Vector2.zero;
        labelRect.anchorMax = Vector2.one;
        labelRect.offsetMin = new Vector2(18f, 0f);
        labelRect.offsetMax = new Vector2(-18f, 0f);

        var animator = go.AddComponent<MinimalButtonAnimator>();
        animator.Configure(
            button,
            rect,
            fillImg,
            shadow,
            label,
            centeredPos,
            transparentHover,
            hoverFillColor,
            normalTextColor,
            hoverTextColor);

        return button;
    }

    private void BuildPcHud(Transform canvasRoot)
    {
        _hudRoot = new GameObject("PCArchitectHUD", typeof(RectTransform));
        _hudRoot.transform.SetParent(canvasRoot, false);
        StretchFull(_hudRoot.GetComponent<RectTransform>());
        _hudRoot.SetActive(false);

        // Top-left Status Pill (δυναμικό πλάτος)
        var statusPill = CreatePanel("StatusPill", _hudRoot.transform, UITheme.HudPillBg, true, raycastTarget: false);
        statusPill.AddComponent<RectMask2D>();
        _statusPillRect = statusPill.GetComponent<RectTransform>();
        _statusPillRect.anchorMin = _statusPillRect.anchorMax = new Vector2(0f, 1f);
        _statusPillRect.pivot = new Vector2(0f, 1f);
        _statusPillRect.anchoredPosition = new Vector2(20f, -20f);
        _statusPillRect.sizeDelta = new Vector2(_statusTargetWidth, 36f);

        var dotGo = CreatePanel("StatusDot", statusPill.transform, StatusWaiting, true, raycastTarget: false);
        var dotRect = dotGo.GetComponent<RectTransform>();
        dotRect.anchorMin = dotRect.anchorMax = new Vector2(0f, 0.5f);
        dotRect.pivot = new Vector2(0f, 0.5f);
        dotRect.anchoredPosition = new Vector2(14f, 0f);
        dotRect.sizeDelta = new Vector2(10f, 10f);
        _statusDot = dotGo.GetComponent<Image>();

        _statusLabel = CreateLabel("StatusLabel", statusPill.transform, "PC Architect  •  Waiting for VR", 14f, FontStyles.Bold, UITheme.TextPrimary, TextAlignmentOptions.MidlineLeft, _uiFont);
        var labelRect = _statusLabel.rectTransform;
        labelRect.anchorMin = new Vector2(0f, 0f);
        labelRect.anchorMax = new Vector2(1f, 1f);
        labelRect.offsetMin = new Vector2(34f, 0f);
        labelRect.offsetMax = new Vector2(-12f, 0f);

        // Relay Join Code Pill δίπλα στο StatusPill
        var codePill = CreatePanel("JoinCodePill", _hudRoot.transform, UITheme.HudPillBg, true, raycastTarget: false);
        _joinCodePillRect = codePill.GetComponent<RectTransform>();
        _joinCodePillRect.anchorMin = _joinCodePillRect.anchorMax = new Vector2(0f, 1f);
        _joinCodePillRect.pivot = new Vector2(0f, 1f);
        _joinCodePillRect.anchoredPosition = new Vector2(20f + _statusTargetWidth + 12f, -20f);
        _joinCodePillRect.sizeDelta = new Vector2(165f, 36f);

        _hudJoinCodeLabel = CreateLabel("JoinCodeLabel", codePill.transform, "Code: ------", 14f, FontStyles.Bold, UITheme.TextPrimary, TextAlignmentOptions.Center, _uiFont);
        StretchFull(_hudJoinCodeLabel.rectTransform);

        // Top-center Mode Hint Pill (για Move VR, Pin, Note)
        _modeHintRoot = CreatePanel("ModeHintPill", _hudRoot.transform, UITheme.HudPillBg, true, raycastTarget: false);
        _modeHintRoot.AddComponent<RectMask2D>();
        _modeHintRect = _modeHintRoot.GetComponent<RectTransform>();
        _modeHintRect.anchorMin = _modeHintRect.anchorMax = new Vector2(0.5f, 1f);
        _modeHintRect.pivot = new Vector2(0.5f, 1f);
        _modeHintRect.anchoredPosition = new Vector2(0f, -20f);
        _modeHintRect.sizeDelta = new Vector2(_modeHintTargetWidth, 36f);

        _modeHintLabel = CreateLabel("ModeHintLabel", _modeHintRoot.transform, string.Empty, 14f, FontStyles.Normal, UITheme.TextPrimary, TextAlignmentOptions.Center, _uiFont);
        var hintLabelRect = _modeHintLabel.rectTransform;
        hintLabelRect.anchorMin = Vector2.zero;
        hintLabelRect.anchorMax = Vector2.one;
        hintLabelRect.offsetMin = new Vector2(16f, 0f);
        hintLabelRect.offsetMax = new Vector2(-16f, 0f);
        _modeHintRoot.SetActive(false);

        // Bottom-left Morphing Hotkey Bar
        var hotkeyBar = CreatePanel("HotkeyBar", _hudRoot.transform, UITheme.HudPillBg, true, raycastTarget: false);
        hotkeyBar.AddComponent<RectMask2D>();

        _hotkeyRect = hotkeyBar.GetComponent<RectTransform>();
        _hotkeyRect.anchorMin = _hotkeyRect.anchorMax = new Vector2(0f, 0f);
        _hotkeyRect.pivot = new Vector2(0f, 0f);
        _hotkeyRect.anchoredPosition = new Vector2(20f, 20f);
        _hotkeyRect.sizeDelta = _hotkeyTargetSize;

        _hotkeyLabel = CreateLabel("HotkeyLabel", hotkeyBar.transform, string.Empty, 14f, FontStyles.Normal, UITheme.TextPrimary, TextAlignmentOptions.MidlineLeft, _uiFont);
        var barLabelRect = _hotkeyLabel.rectTransform;
        barLabelRect.anchorMin = Vector2.zero;
        barLabelRect.anchorMax = Vector2.one;
        barLabelRect.offsetMin = new Vector2(16f, 0f);
        barLabelRect.offsetMax = new Vector2(-16f, 0f);

        RefreshHotkeyState(immediate: true);
    }

    #endregion

    #region 6. Βοηθητικά UI & Procedural Sprites

    private GameObject CreatePanel(string name, Transform parent, Color color, bool rounded, bool raycastTarget)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.transform.SetParent(parent, false);
        var img = go.GetComponent<Image>();
        img.color = color;
        img.raycastTarget = raycastTarget;
        if (rounded && _hudRoundedSprite != null)
        {
            img.sprite = _hudRoundedSprite;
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

    #endregion

    #region 7. Button Hover Animator

    private sealed class MinimalButtonAnimator : MonoBehaviour,
        IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler
    {
        private Button _button;
        private RectTransform _rect;
        private Image _fill;
        private Shadow _shadow;
        private TextMeshProUGUI _label;

        private Vector2 _basePos;
        private Color _normalBg;
        private Color _hoverBg;
        private Color _normalText;
        private Color _hoverText;

        private bool _hovered;
        private bool _pressed;

        public void Configure(
            Button button,
            RectTransform rect,
            Image fill,
            Shadow shadow,
            TextMeshProUGUI label,
            Vector2 basePos,
            Color normalBg,
            Color hoverBg,
            Color normalText,
            Color hoverText)
        {
            _button = button;
            _rect = rect;
            _fill = fill;
            _shadow = shadow;
            _label = label;
            _basePos = basePos;
            _normalBg = normalBg;
            _hoverBg = hoverBg;
            _normalText = normalText;
            _hoverText = hoverText;
        }

        private void OnEnable()
        {
            _hovered = false;
            _pressed = false;
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (!_hovered && (_button == null || _button.interactable))
            {
                SoundEffectsManager.PlayUIHover();
            }
            _hovered = true;
        }

        public void OnPointerExit(PointerEventData eventData) { _hovered = false; _pressed = false; }
        public void OnPointerDown(PointerEventData eventData) => _pressed = true;
        public void OnPointerUp(PointerEventData eventData) => _pressed = false;

        private void Update()
        {
            if (_rect == null) return;

            bool interactable = _button == null || _button.interactable;
            float t = 1f - Mathf.Exp(-14f * Time.unscaledDeltaTime);

            Vector2 targetPos = _basePos;
            float targetScale = 1f;
            if (interactable)
            {
                if (_pressed)
                {
                    targetPos += new Vector2(3f, 1f);
                    targetScale = 0.99f;
                }
                else if (_hovered)
                {
                    targetPos += new Vector2(6f, 4f);
                    targetScale = 1.03f;
                }
            }

            _rect.anchoredPosition = Vector2.Lerp(_rect.anchoredPosition, targetPos, t);
            _rect.localScale = Vector3.Lerp(_rect.localScale, Vector3.one * targetScale, t);

            Color targetFill = interactable && _hovered ? _hoverBg : _normalBg;
            if (interactable && _pressed) targetFill = Color.Lerp(targetFill, Color.black, 0.14f);
            _fill.color = Color.Lerp(_fill.color, targetFill, t);

            Color targetLabel = !interactable
                ? new Color(_normalText.r, _normalText.g, _normalText.b, 0.42f)
                : (_hovered ? _hoverText : _normalText);
            _label.color = Color.Lerp(_label.color, targetLabel, t);

            bool showShadow = interactable && _hovered && !_pressed;
            Vector2 targetShadowDist = showShadow ? new Vector2(0f, -7f) : Vector2.zero;
            Color targetShadowColor = showShadow
                ? new Color(0f, 0.08f, 0.14f, 0.28f)
                : new Color(0f, 0.08f, 0.14f, 0f);

            _shadow.effectDistance = Vector2.Lerp(_shadow.effectDistance, targetShadowDist, t);
            _shadow.effectColor = Color.Lerp(_shadow.effectColor, targetShadowColor, t);
        }
    }

    #endregion
}