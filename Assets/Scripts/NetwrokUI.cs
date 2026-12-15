using System;
using System.Threading.Tasks;
using TMPro;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Relay;
using Unity.Services.Relay.Models;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.UI;

public class NetworkUI : MonoBehaviour
{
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

    public enum StartupMenuMode { AutoXR, ForceStartupXRRig, DesktopOnly }

    [Header("VR Startup Menu")]
    [SerializeField] private StartupMenuMode _startupMenuMode = StartupMenuMode.AutoXR;
    public StartupMenuMode StartupMode => _startupMenuMode;
    [SerializeField] private GameObject _startupXrRigPrefab;
    [SerializeField] private float _vrMenuDistance = 2.4f;
    [SerializeField] private float _vrMenuHeightOffset = -0.08f;
    [SerializeField] private float _vrMenuScale = 0.00145f;

    [Header("LAN Join Code Discovery (UDP)")]
    [SerializeField] private bool _enableLanCodeDiscovery = true;
    [SerializeField] private int _lanDiscoveryPort = LanJoinCodeProtocol.DefaultPort;
    [SerializeField] private float _lanBroadcastInterval = 1.0f;

    private static readonly Vector3 PreviewTarget = new Vector3(0f, 0.5f, 0f);

    // Χρώματα κατάστασης & hover κουμπιών
    private static readonly Color StatusConnected = new Color(0.30f, 0.85f, 0.55f, 1f);
    private static readonly Color StatusWaiting = UITheme.StatusWarning;
    private static readonly Color ExitHoverColor = UITheme.Hex(0xD62828, 1.00f); // Flag Red

    private enum HotkeyMode { Expanded, Collapsed, CatalogueOpen }

    private static NetworkUI _instance;
    public static bool IsStartupXrRigActive =>
        _instance != null && _instance._startupXrRig != null && _instance._startupXrRig.activeSelf;

    private Canvas _canvas;
    private RectTransform _canvasRect;
    private CanvasScaler _canvasScaler;
    private GraphicRaycaster _desktopRaycaster;
    private TrackedDeviceGraphicRaycaster _xrRaycaster;
    private RectMask2D _startOverlayMask;
    private GameObject _startOverlay;
    private GameObject _hudRoot;

    // Diagonal Divider (για live ρύθμιση στο Play Mode)
    private RectTransform _dividerPivotRect;
    private Image _leftBackdropImage;

    // Top-left Status & Relay Code Pills (PC HUD & VR HUD)
    private RectTransform _statusPillRect;
    private float _statusTargetWidth = 360f;
    private Image _statusDot;
    private TextMeshProUGUI _statusLabel;

    private GameObject _vrHudRoot;
    private RectTransform _vrStatusPillRect;
    private float _vrStatusTargetWidth = 340f;
    private Image _vrStatusDot;
    private TextMeshProUGUI _vrStatusLabel;
    private RectTransform _joinCodePillRect;
    private TextMeshProUGUI _hudJoinCodeLabel;

    // World-space VR Join Code Pill (visible inside real VR headsets)
    private GameObject _vrWorldCodeRoot;
    private TextMeshProUGUI _vrWorldCodeLabel;
    private Image _vrWorldStatusDot;
    private Camera _vrWorldAttachedCamera;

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
    private Button _playButton;
    private MinimalButtonAnimator _playButtonAnimator;
    private MinimalButtonAnimator _exitButtonAnimator;
    private bool _isVrMenuLayout;

    private Texture2D _hudRoundedTex;
    private Sprite _hudRoundedSprite;

    private Camera _previewCamera;
    private Camera _sceneMainCamera;
    private bool _previewConfigured;
    private float _previewAngle = -25f;

    private GameObject _startupXrRig;
    private XROrigin _startupXrOrigin;
    private Camera _startupXrCamera;
    private bool _startupTrackingAligned;
    private Vector3 _startupAnchorCamPos;
    private Vector3 _startupAnchorForward = Vector3.forward;
    private bool _loggedMissingStartupRig;

    private InputAction _toggleHudAction;
    private bool _hudExpanded = true;
    private string _lastStatusText;
    private string _lastVrStatusText;
    private bool _lastPcConnected;

    private bool _servicesReady;
    private bool _isConnecting;
    private bool _clientHandshakeInProgress;
    private NetworkManager _boundNetworkManager;
    private string _activeJoinCode = string.Empty;

    private LanJoinCodeBroadcaster _lanBroadcaster;
    private LanJoinCodeListener _lanListener;
    private float _nextLanBroadcastTime;
    private bool _lanBroadcastWasActive;
    private bool _lanBroadcasterFailed;
    private bool _lanListenerFailed;

    private void Awake()
    {
        _instance = this;
        _hudRoundedSprite = CreateRoundedSprite(64, 10, out _hudRoundedTex);
        ResolveSceneMainCamera();
        BuildUI();
        SetConnectButtonsInteractable(false);

        _toggleHudAction = new InputAction("Toggle HUD", InputActionType.Button, "<Keyboard>/h");
        _toggleHudAction.performed += OnToggleHud;
    }

    private async void Start()
    {
        TryBindNetworkCallbacks();
        TryEnsureStartupXrRig();
        await InitializeUnityServicesAsync();
    }

    private void OnEnable()
    {
        _toggleHudAction?.Enable();
        TryBindNetworkCallbacks();
    }

    private void OnDisable()
    {
        _toggleHudAction?.Disable();
        UnbindNetworkCallbacks();
        StopLanDiscovery();
    }

    private void OnDestroy()
    {
        UnbindNetworkCallbacks();
        StopLanDiscovery();
        if (_instance == this) _instance = null;
        if (_toggleHudAction != null)
        {
            _toggleHudAction.performed -= OnToggleHud;
            _toggleHudAction.Dispose();
        }
        if (_canvas != null) Destroy(_canvas.gameObject);
        if (_vrWorldCodeRoot != null) Destroy(_vrWorldCodeRoot);
        if (_startupXrRig != null) Destroy(_startupXrRig);
        if (_hudRoundedSprite != null) Destroy(_hudRoundedSprite);
        if (_hudRoundedTex != null) Destroy(_hudRoundedTex);
        if (_leftPanelGradientSprite != null) Destroy(_leftPanelGradientSprite);
        if (_leftPanelGradientTex != null) Destroy(_leftPanelGradientTex);
    }

    private void OnToggleHud(InputAction.CallbackContext context)
    {
        var manager = NetworkManager.Singleton;
        if (manager == null || !manager.IsConnectedClient || manager.IsServer) return;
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
        TryBindNetworkCallbacks();
        var manager = NetworkManager.Singleton;
        bool connected = manager != null && (manager.IsServer || manager.IsConnectedClient);
        bool clientConnecting = manager != null && manager.IsClient && !manager.IsServer && !manager.IsConnectedClient;

        if (_clientHandshakeInProgress && !connected && !clientConnecting)
        {
            HandleClientConnectFailed(manager, transportFailure: false);
        }

        if (_startOverlay != null && _startOverlay.activeSelf == connected)
        {
            _startOverlay.SetActive(!connected);
        }

        if (!connected)
        {
            UpdateDiagonalDividerLive();

            if (!_isConnecting && !clientConnecting)
            {
                if (_servicesReady && _playButton != null && !_playButton.interactable)
                {
                    SetConnectButtonsInteractable(true);
                }
                TryEnsureStartupXrRig();
            }

            if (_startupXrRig != null && _startupXrRig.activeSelf)
            {
                UpdateStartupXrTrackingAlignment();
            }
            else
            {
                UpdatePreviewCamera();
            }
        }
        else if (_startupXrRig != null && _startupXrRig.activeSelf)
        {
            TeardownStartupXrRig(restoreSceneCamera: false);
        }

        // Το VR HUD δείχνει τον κωδικό lobby και την κατάσταση σύνδεσης του PC
        bool showVrHud = manager != null && manager.IsHost && manager.IsListening;
        if (_vrHudRoot != null)
        {
            if (_vrHudRoot.activeSelf != showVrHud)
            {
                _vrHudRoot.SetActive(showVrHud);
            }

            if (showVrHud)
            {
                UpdateVrStatus(manager);
                UpdateVrHudAnimations();
            }
        }
        UpdateVrWorldCodeUI(manager, showVrHud);

        // Το PC HUD μένει ενεργό και όταν ανοίγει το Catalogue για να κάνει morph το keybind pill
        bool showPcHud = manager != null && manager.IsConnectedClient && !manager.IsServer;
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

        UpdateLanCodeDiscovery(manager, connected, showVrHud);
    }

    private static bool IsPcClientConnected(NetworkManager manager)
    {
        return manager != null &&
               manager.ConnectedClientsList != null &&
               manager.ConnectedClientsList.Count > 1;
    }

    private void UpdateLanCodeDiscovery(NetworkManager manager, bool connected, bool showVrHud)
    {
        if (!_enableLanCodeDiscovery)
        {
            StopLanDiscovery();
            return;
        }

        // VR Host: broadcast active Relay Join Code while waiting for the PC client
        bool shouldBroadcast = showVrHud &&
                               !string.IsNullOrEmpty(_activeJoinCode) &&
                               !IsPcClientConnected(manager);
        if (shouldBroadcast)
        {
            if (_lanBroadcaster == null && !_lanBroadcasterFailed)
            {
                try
                {
                    _lanBroadcaster = new LanJoinCodeBroadcaster(_lanDiscoveryPort);
                }
                catch (Exception e)
                {
                    _lanBroadcasterFailed = true;
                    Debug.LogWarning($"[LAN Discovery] Failed to start UDP broadcaster on port {_lanDiscoveryPort}: {e.Message}");
                }
            }

            if (_lanBroadcaster != null)
            {
                if (!_lanBroadcastWasActive)
                {
                    _lanBroadcastWasActive = true;
                    _nextLanBroadcastTime = 0f;
                }

                if (Time.unscaledTime >= _nextLanBroadcastTime)
                {
                    _lanBroadcaster.Broadcast(_activeJoinCode);
                    _nextLanBroadcastTime = Time.unscaledTime + Mathf.Max(0.25f, _lanBroadcastInterval);
                }
            }
        }
        else
        {
            _lanBroadcastWasActive = false;
            if (!showVrHud)
            {
                DisposeLanBroadcaster();
            }
        }

        // PC Start Menu: listen for local UDP join code and silently fill once when empty
        bool shouldListen = !connected && !_isVrMenuLayout;
        if (shouldListen)
        {
            if (_lanListener == null && !_lanListenerFailed)
            {
                try
                {
                    _lanListener = new LanJoinCodeListener(_lanDiscoveryPort);
                }
                catch (Exception e)
                {
                    _lanListenerFailed = true;
                    Debug.LogWarning($"[LAN Discovery] Failed to start UDP listener on port {_lanDiscoveryPort}: {e.Message}");
                }
            }

            if (_lanListener != null &&
                _lanListener.TryReceiveLatestCode(out string discoveredCode) &&
                _joinCodeInputField != null &&
                string.IsNullOrWhiteSpace(_joinCodeInputField.text) &&
                !_joinCodeInputField.isFocused)
            {
                _joinCodeInputField.SetTextWithoutNotify(discoveredCode);
            }
        }
        else
        {
            DisposeLanListener();
        }
    }

    private void DisposeLanBroadcaster()
    {
        if (_lanBroadcaster != null)
        {
            _lanBroadcaster.Dispose();
            _lanBroadcaster = null;
        }
        _lanBroadcastWasActive = false;
        _lanBroadcasterFailed = false;
        _nextLanBroadcastTime = 0f;
    }

    private void DisposeLanListener()
    {
        if (_lanListener != null)
        {
            _lanListener.Dispose();
            _lanListener = null;
        }
        _lanListenerFailed = false;
    }

    private void StopLanDiscovery()
    {
        DisposeLanBroadcaster();
        DisposeLanListener();
    }

    private void TryBindNetworkCallbacks()
    {
        var manager = NetworkManager.Singleton;
        if (manager == null || manager == _boundNetworkManager) return;

        UnbindNetworkCallbacks();
        _boundNetworkManager = manager;
        _boundNetworkManager.OnClientConnectedCallback += OnNetworkClientConnected;
        _boundNetworkManager.OnClientDisconnectCallback += OnNetworkClientDisconnected;
        _boundNetworkManager.OnTransportFailure += OnNetworkTransportFailure;
    }

    private void UnbindNetworkCallbacks()
    {
        if (_boundNetworkManager == null) return;
        _boundNetworkManager.OnClientConnectedCallback -= OnNetworkClientConnected;
        _boundNetworkManager.OnClientDisconnectCallback -= OnNetworkClientDisconnected;
        _boundNetworkManager.OnTransportFailure -= OnNetworkTransportFailure;
        _boundNetworkManager = null;
    }

    private void OnNetworkClientConnected(ulong clientId)
    {
        var manager = NetworkManager.Singleton;
        if (manager == null) return;

        if (!manager.IsServer && clientId == manager.LocalClientId)
        {
            _clientHandshakeInProgress = false;
            SetFooterMessage(string.Empty);
            Debug.Log($"[Relay] PC Client connected to VR Host (localClientId={clientId}).");
        }
        else if (manager.IsServer && clientId != NetworkManager.ServerClientId)
        {
            Debug.Log($"[Relay] PC Client joined VR Host (clientId={clientId}).");
        }
    }

    private void OnNetworkClientDisconnected(ulong clientId)
    {
        var manager = NetworkManager.Singleton;
        if (manager == null) return;

        if (manager.IsServer)
        {
            if (clientId != NetworkManager.ServerClientId)
            {
                string serverReason = string.IsNullOrWhiteSpace(manager.DisconnectReason) ? "none" : manager.DisconnectReason;
                Debug.LogWarning($"[Relay] Client {clientId} disconnected from Host (reason: {serverReason}).");
            }
            return;
        }

        if (clientId == manager.LocalClientId || clientId == NetworkManager.ServerClientId || _clientHandshakeInProgress)
        {
            HandleClientConnectFailed(manager, transportFailure: false);
        }
    }

    private void OnNetworkTransportFailure()
    {
        var manager = NetworkManager.Singleton;
        if (manager == null || !manager.IsServer)
        {
            HandleClientConnectFailed(manager, transportFailure: true);
        }
        else
        {
            Debug.LogError("[Relay] Host UnityTransport failure.");
        }
    }

    private void HandleClientConnectFailed(NetworkManager manager, bool transportFailure)
    {
        _clientHandshakeInProgress = false;
        string rawReason = manager != null ? manager.DisconnectReason : string.Empty;

        string displayMessage;
        if (transportFailure)
        {
            displayMessage = "Relay transport error (UDP/DTLS blocked or dropped — check Firewall / Console)";
        }
        else if (!string.IsNullOrWhiteSpace(rawReason))
        {
            displayMessage = $"Disconnected: {rawReason}";
        }
        else
        {
            displayMessage = "Connection rejected or timed out (check matching build, Relay & Console)";
        }

        Debug.LogError($"[Relay] PC Client disconnect/failure: {displayMessage}");
        SoundEffectsManager.PlayError();
        SetFooterMessage($"<color=#FF8C82>{displayMessage}</color>");
        SetConnectButtonsInteractable(_servicesReady);
    }

    private static string BuildUniqueAuthProfile()
    {
        int pid = System.Diagnostics.Process.GetCurrentProcess().Id;
        string role = HasMultiplayerPlayModeTag("pc") ? "pc" : "p";
        return $"{role}_{pid}";
    }

    private async Task InitializeUnityServicesAsync()
    {
        try
        {
            SetFooterMessage("Connecting to Unity Relay services...");

            string profile = BuildUniqueAuthProfile();
            if (UnityServices.State != ServicesInitializationState.Initialized)
            {
                var options = new InitializationOptions().SetProfile(profile);
                await UnityServices.InitializeAsync(options);
            }
            else if (!AuthenticationService.Instance.IsSignedIn)
            {
                AuthenticationService.Instance.SwitchProfile(profile);
            }

            if (!AuthenticationService.Instance.IsSignedIn)
            {
                await AuthenticationService.Instance.SignInAnonymouslyAsync();
            }

            Debug.Log($"[Relay] Unity Services ready (profile={profile}, playerId={AuthenticationService.Instance.PlayerId}).");
            _servicesReady = true;
            SetConnectButtonsInteractable(true);
            SetFooterMessage(string.Empty);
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
            Allocation allocation = await RelayService.Instance.CreateAllocationAsync(4);
            _activeJoinCode = await RelayService.Instance.GetJoinCodeAsync(allocation.AllocationId);

            var transport = manager.GetComponent<UnityTransport>();
            transport.SetRelayServerData(AllocationUtils.ToRelayServerData(allocation, "dtls"));

            RefreshVrJoinCodeLabels();

            GUIUtility.systemCopyBuffer = _activeJoinCode;
            Debug.Log($"[Relay] VR Host started. Join Code (copied to clipboard): {_activeJoinCode}");

            TeardownStartupXrRig(restoreSceneCamera: true);

            if (!manager.StartHost())
            {
                SoundEffectsManager.PlayError();
                SetFooterMessage("Failed to start Host.");
                SetConnectButtonsInteractable(true);
                TryEnsureStartupXrRig();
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

            TeardownStartupXrRig(restoreSceneCamera: true);
            TryBindNetworkCallbacks();
            _clientHandshakeInProgress = true;
            SetFooterMessage("Connecting to VR Host...");

            if (!manager.StartClient())
            {
                _clientHandshakeInProgress = false;
                SoundEffectsManager.PlayError();
                SetFooterMessage("<color=#FF8C82>Failed to start Client — see Console.</color>");
                SetConnectButtonsInteractable(true);
                TryEnsureStartupXrRig();
            }
        }
        catch (Exception e)
        {
            _clientHandshakeInProgress = false;
            Debug.LogError($"[Relay] StartClientWithRelay failed: {e}");
            SoundEffectsManager.PlayError();
            SetFooterMessage($"<color=#FF8C82>Relay join error: {e.Message}</color>");
            SetConnectButtonsInteractable(true);
        }
        finally
        {
            _isConnecting = false;
        }
    }

    private void SetConnectButtonsInteractable(bool interactable)
    {
        if (_playButton != null) _playButton.interactable = interactable;
        if (_joinCodeInputField != null) _joinCodeInputField.interactable = interactable;
    }

    private void SetFooterMessage(string message)
    {
        if (_footerLabel != null) _footerLabel.text = message;
    }

    private void ResolveSceneMainCamera()
    {
        if (_sceneMainCamera != null) return;
        var mainGo = GameObject.Find("Main Camera");
        if (mainGo != null && mainGo.GetComponentInParent<PlayerLocalSetup>() == null)
        {
            _sceneMainCamera = mainGo.GetComponent<Camera>();
        }
        if (_sceneMainCamera == null && Camera.main != null && Camera.main.GetComponentInParent<PlayerLocalSetup>() == null)
        {
            _sceneMainCamera = Camera.main;
        }
    }
    private static bool HasMultiplayerPlayModeTag(string targetTag)
    {
#if UNITY_EDITOR
        try
        {
            var tags = Unity.Multiplayer.PlayMode.CurrentPlayer.ReadOnlyTags();
            if (tags != null)
            {
                for (int i = 0; i < tags.Length; i++)
                {
                    if (string.Equals(tags[i], targetTag, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
        }
        catch
        {
            // Multiplayer Play Mode package not active or unavailable
        }
#endif
        return false;
    }

    private bool ShouldUseStartupXrRig()
    {
        if (HasMultiplayerPlayModeTag("pc"))
        {
            return false;
        }

        switch (_startupMenuMode)
        {
            case StartupMenuMode.ForceStartupXRRig:
                return true;
            case StartupMenuMode.DesktopOnly:
                return false;
            default:
#if UNITY_ANDROID && !UNITY_EDITOR
                return true;
#else
                return XRSettings.isDeviceActive;
#endif
        }
    }

    private void TryEnsureStartupXrRig()
    {
        if (!ShouldUseStartupXrRig()) return;

        // Re-enable the existing StartupXRRig if it was previously deactivated after a session
        if (_startupXrRig != null)
        {
            if (!_startupXrRig.activeSelf)
            {
                ResolveSceneMainCamera();
                if (_sceneMainCamera != null)
                {
                    _sceneMainCamera.gameObject.SetActive(false);
                }

                _startupXrRig.SetActive(true);
                foreach (var cam in _startupXrRig.GetComponentsInChildren<Camera>(true))
                    cam.enabled = true;
                foreach (var listener in _startupXrRig.GetComponentsInChildren<AudioListener>(true))
                    listener.enabled = true;
                foreach (var poseDriver in _startupXrRig.GetComponentsInChildren<UnityEngine.InputSystem.XR.TrackedPoseDriver>(true))
                    poseDriver.enabled = true;
                foreach (var nearFar in _startupXrRig.GetComponentsInChildren<NearFarInteractor>(true))
                    nearFar.enabled = true;
                foreach (var interactor in _startupXrRig.GetComponentsInChildren<XRBaseInteractor>(true))
                    interactor.enabled = true;
                foreach (var group in _startupXrRig.GetComponentsInChildren<XRInteractionGroup>(true))
                    group.enabled = true;

                _startupXrOrigin = _startupXrRig.GetComponent<XROrigin>();
                var setup = _startupXrRig.GetComponent<PlayerLocalSetup>();
                _startupXrCamera = setup != null && setup.playerCamera != null
                    ? setup.playerCamera
                    : _startupXrRig.GetComponentInChildren<Camera>(true);
                _startupTrackingAligned = false;

                ConfigureMenuCanvasForVR(true);
            }
            return;
        }

        if (_startupXrRig == null && _startupXrRigPrefab == null)
        {
            if (!_loggedMissingStartupRig)
            {
                _loggedMissingStartupRig = true;
                Debug.LogWarning("[NetworkUI] Assign _startupXrRigPrefab to the XR Origin (XR Rig) prefab in the Inspector.");
            }
            return;
        }

        ResolveSceneMainCamera();
        if (_sceneMainCamera != null)
        {
            _sceneMainCamera.gameObject.SetActive(false);
        }

        ComputePreviewCameraPose(_previewAngle, out Vector3 camPos, out Vector3 lookTarget);
        Vector3 flatForward = lookTarget - camPos;
        flatForward.y = 0f;
        flatForward = flatForward.sqrMagnitude > 0.0001f ? flatForward.normalized : Vector3.forward;

        _startupAnchorCamPos = camPos;
        _startupAnchorForward = flatForward;
        _startupTrackingAligned = false;

        if (_startupXrRig == null)
        {
            _startupXrRig = Instantiate(_startupXrRigPrefab);
            _startupXrRig.name = "StartupXRRig";

            // Disable locomotion, physics, and Netcode components on the pre-lobby rig
            var controller = _startupXrRig.GetComponent<CharacterController>();
            if (controller != null) controller.enabled = false;

            var locomotion = _startupXrRig.transform.Find("Locomotion");
            if (locomotion != null) locomotion.gameObject.SetActive(false);

            foreach (var netBehaviour in _startupXrRig.GetComponentsInChildren<NetworkBehaviour>(true))
                netBehaviour.enabled = false;
            foreach (var poseSource in _startupXrRig.GetComponentsInChildren<ThreePointXRBodyPoseSource>(true))
                poseSource.enabled = false;
            foreach (var questPose in _startupXrRig.GetComponentsInChildren<MetaQuestBodyPoseSource>(true))
                questPose.enabled = false;

            var netTransform = _startupXrRig.GetComponent<Unity.Netcode.Components.NetworkTransform>();
            if (netTransform != null) netTransform.enabled = false;
        }
        else
        {
            // Επανενεργοποίηση του υπάρχοντος rig που απενεργοποιήθηκε στην TeardownStartupXrRig
            _startupXrRig.SetActive(true);

            foreach (var cam in _startupXrRig.GetComponentsInChildren<Camera>(true))
                cam.enabled = true;
            foreach (var listener in _startupXrRig.GetComponentsInChildren<AudioListener>(true))
                listener.enabled = true;
            foreach (var poseDriver in _startupXrRig.GetComponentsInChildren<UnityEngine.InputSystem.XR.TrackedPoseDriver>(true))
                poseDriver.enabled = true;
            foreach (var interactor in _startupXrRig.GetComponentsInChildren<XRBaseInteractor>(true))
                interactor.enabled = true;
            foreach (var group in _startupXrRig.GetComponentsInChildren<XRInteractionGroup>(true))
                group.enabled = true;
        }

        // Keep both NearFarInteractor (XRI 3.x) and XRRayInteractor enabled so controllers can point & click the UI
        foreach (var nearFar in _startupXrRig.GetComponentsInChildren<NearFarInteractor>(true))
            nearFar.enabled = true;
        foreach (var rayInteractor in _startupXrRig.GetComponentsInChildren<XRRayInteractor>(true))
            rayInteractor.enabled = true;

        _startupXrOrigin = _startupXrRig.GetComponent<XROrigin>();
        var localSetup = _startupXrRig.GetComponent<PlayerLocalSetup>();
        _startupXrCamera = localSetup != null && localSetup.playerCamera != null
            ? localSetup.playerCamera
            : _startupXrRig.GetComponentInChildren<Camera>(true);

        if (_startupXrCamera != null)
        {
            ConfigurePreviewCameraAppearance(_startupXrCamera);
        }

        float eyeOffset = _startupXrOrigin != null ? _startupXrOrigin.CameraYOffset : 1.36144f;
        _startupXrRig.transform.SetPositionAndRotation(
            camPos - Vector3.up * eyeOffset,
            Quaternion.LookRotation(flatForward, Vector3.up));

        if (_startupXrOrigin != null)
        {
            _startupXrOrigin.MatchOriginUpCameraForward(Vector3.up, flatForward);
            _startupXrOrigin.MoveCameraToWorldLocation(camPos);
        }

        ConfigureMenuCanvasForVR(true);
    }


    

    private void UpdateStartupXrTrackingAlignment()
    {
        if (_startupTrackingAligned || _startupXrOrigin == null || _startupXrCamera == null) return;

        if (_startupXrCamera.transform.localPosition.sqrMagnitude > 0.0001f ||
            Quaternion.Angle(Quaternion.identity, _startupXrCamera.transform.localRotation) > 0.5f)
        {
            _startupXrOrigin.MatchOriginUpCameraForward(Vector3.up, _startupAnchorForward);
            _startupXrOrigin.MoveCameraToWorldLocation(_startupAnchorCamPos);
            ConfigureMenuCanvasForVR(true);
            _startupTrackingAligned = true;
        }
    }

    private void TeardownStartupXrRig(bool restoreSceneCamera)
    {
        ConfigureMenuCanvasForVR(false);

        if (_startupXrRig != null)
        {
            foreach (var cam in _startupXrRig.GetComponentsInChildren<Camera>(true))
                cam.enabled = false;
            foreach (var listener in _startupXrRig.GetComponentsInChildren<AudioListener>(true))
                listener.enabled = false;
            foreach (var poseDriver in _startupXrRig.GetComponentsInChildren<UnityEngine.InputSystem.XR.TrackedPoseDriver>(true))
                poseDriver.enabled = false;
            foreach (var nearFar in _startupXrRig.GetComponentsInChildren<NearFarInteractor>(true))
                nearFar.enabled = false;
            foreach (var interactor in _startupXrRig.GetComponentsInChildren<XRBaseInteractor>(true))
                interactor.enabled = false;
            foreach (var group in _startupXrRig.GetComponentsInChildren<XRInteractionGroup>(true))
                group.enabled = false;

            _startupXrRig.SetActive(false);
        }

        _startupXrOrigin = null;
        _startupXrCamera = null;
        _startupTrackingAligned = false;

        if (restoreSceneCamera && _sceneMainCamera != null)
        {
            _sceneMainCamera.gameObject.SetActive(true);
        }
    }

    private void ConfigureMenuCanvasForVR(bool vrMode)
    {
        if (_canvas == null || _canvasRect == null) return;

        bool activeVrMode = vrMode && _startupXrCamera != null;
        if (activeVrMode)
        {
            _canvas.renderMode = RenderMode.WorldSpace;
            _canvas.worldCamera = _startupXrCamera;
            if (_canvasScaler != null) _canvasScaler.enabled = false;
            if (_desktopRaycaster != null) _desktopRaycaster.enabled = false;
            if (_xrRaycaster != null) _xrRaycaster.enabled = true;
            if (_startOverlayMask != null) _startOverlayMask.enabled = true;

            _canvasRect.anchorMin = _canvasRect.anchorMax = new Vector2(0.5f, 0.5f);
            _canvasRect.pivot = new Vector2(0.5f, 0.5f);
            _canvasRect.sizeDelta = new Vector2(1920f, 1080f);
            _canvasRect.localScale = Vector3.one * _vrMenuScale;

            Vector3 menuPos = _startupAnchorCamPos
                + _startupAnchorForward * _vrMenuDistance
                + Vector3.up * _vrMenuHeightOffset;
            _canvasRect.SetPositionAndRotation(
                menuPos,
                Quaternion.LookRotation(_startupAnchorForward, Vector3.up));
        }
        else
        {
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.worldCamera = null;
            if (_canvasScaler != null) _canvasScaler.enabled = true;
            if (_desktopRaycaster != null) _desktopRaycaster.enabled = true;
            if (_xrRaycaster != null) _xrRaycaster.enabled = false;
            if (_startOverlayMask != null) _startOverlayMask.enabled = false;

            _canvasRect.localScale = Vector3.one;
            _canvasRect.localRotation = Quaternion.identity;
        }

        ApplyStartMenuMode(activeVrMode);
    }

    private void ConfigurePreviewCameraAppearance(Camera cam)
    {
        if (cam == null) return;

        int invisibleLayer = LayerMask.NameToLayer("PCInvisible");
        if (invisibleLayer >= 0)
        {
            cam.cullingMask &= ~(1 << invisibleLayer);
        }

        if (_useSkyboxBackground)
        {
            cam.clearFlags = CameraClearFlags.Skybox;
        }
        else
        {
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = _useThemeBackground ? UITheme.VanillaCustard : _customBackgroundColor;
        }
    }

    private void ComputePreviewCameraPose(float angleDeg, out Vector3 shiftedPos, out Vector3 shiftedTarget)
    {
        float rad = angleDeg * Mathf.Deg2Rad;
        Vector3 pos = new Vector3(
            Mathf.Sin(rad) * _previewRadius,
            _previewHeight,
            -Mathf.Cos(rad) * _previewRadius);

        // Μετατοπίζει την κάμερα και το σημείο εστίασης προς τα αριστερά ώστε το σπίτι να κάθεται δεξιά στο κάδρο
        Vector3 toHouseXZ = PreviewTarget - pos;
        toHouseXZ.y = 0f;
        Vector3 camRight = Vector3.Cross(Vector3.up, toHouseXZ.normalized);

        shiftedPos = pos - camRight * (_previewHorizontalOffset * 0.45f);
        shiftedTarget = PreviewTarget - camRight * _previewHorizontalOffset;
    }

    private void UpdatePreviewCamera()
    {
        if (_previewCamera == null)
        {
            ResolveSceneMainCamera();
            _previewCamera = _sceneMainCamera != null ? _sceneMainCamera : Camera.main;
        }
        if (_previewCamera == null || !_previewCamera.isActiveAndEnabled) return;

        if (!_previewConfigured)
        {
            ConfigurePreviewCameraAppearance(_previewCamera);
            _previewConfigured = true;
        }
        else if (_useSkyboxBackground)
        {
            _previewCamera.clearFlags = CameraClearFlags.Skybox;
        }
        else
        {
            _previewCamera.clearFlags = CameraClearFlags.SolidColor;
            _previewCamera.backgroundColor = _useThemeBackground ? UITheme.VanillaCustard : _customBackgroundColor;
        }

        _previewAngle += _previewOrbitSpeed * Time.unscaledDeltaTime;
        ComputePreviewCameraPose(_previewAngle, out Vector3 shiftedPos, out Vector3 shiftedTarget);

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

    private void RefreshVrJoinCodeLabels()
    {
        string formatted = string.IsNullOrEmpty(_activeJoinCode)
            ? "Code: ------"
            : $"Code: <color={UITheme.HexGold}><b>{_activeJoinCode}</b></color>";

        if (_hudJoinCodeLabel != null) _hudJoinCodeLabel.text = formatted;
        if (_vrWorldCodeLabel != null) _vrWorldCodeLabel.text = formatted;
    }

    private void UpdatePcStatus(NetworkManager manager)
    {
        string modeSuffix = "";
        if (ScenePinTool.PCPlacementActive) modeSuffix = "  •  Pin Mode (Esc)";
        else if (PCVRRelocator.PCPlacementActive) modeSuffix = "  •  Move VR (Esc)";
        else if (PCSceneNoteTool.PCPlacementActive) modeSuffix = "  •  Note Mode (Esc)";

        string statusText = "PC Architect  •  VR Connected" + modeSuffix;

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

        if (_statusDot != null && _statusDot.color != StatusConnected)
        {
            _statusDot.color = StatusConnected;
        }
    }

    private void UpdateVrStatus(NetworkManager manager)
    {
        bool pcConnected = manager.ConnectedClientsList != null && manager.ConnectedClientsList.Count > 1;
        string statusText = pcConnected
            ? "VR Designer  •  PC Connected"
            : "VR Designer  •  Waiting for PC";

        if (statusText != _lastVrStatusText)
        {
            _lastVrStatusText = statusText;
            if (_vrStatusLabel != null)
            {
                _vrStatusLabel.text = statusText;
                _vrStatusLabel.ForceMeshUpdate();
                _vrStatusTargetWidth = Mathf.Max(260f, _vrStatusLabel.preferredWidth + 52f);
            }
        }

        if (pcConnected && !_lastPcConnected)
        {
            SoundEffectsManager.PlayVRConnected();
        }

        if (_vrStatusDot != null && (pcConnected != _lastPcConnected || _vrStatusDot.color == Color.clear))
        {
            _lastPcConnected = pcConnected;
            _vrStatusDot.color = pcConnected ? StatusConnected : StatusWaiting;
        }

        if (_vrWorldStatusDot != null)
        {
            _vrWorldStatusDot.color = pcConnected ? StatusConnected : StatusWaiting;
        }

        if (_joinCodePillRect != null && _joinCodePillRect.gameObject.activeSelf == pcConnected)
        {
            _joinCodePillRect.gameObject.SetActive(!pcConnected);
        }
    }

    private void UpdateVrHudAnimations()
    {
        float t = 1f - Mathf.Exp(-14f * Time.unscaledDeltaTime);

        if (_vrStatusPillRect != null)
        {
            _vrStatusPillRect.sizeDelta = Vector2.Lerp(
                _vrStatusPillRect.sizeDelta,
                new Vector2(_vrStatusTargetWidth, 36f),
                t);

            if (_joinCodePillRect != null)
            {
                float codeX = _vrStatusPillRect.anchoredPosition.x + _vrStatusPillRect.sizeDelta.x + 12f;
                _joinCodePillRect.anchoredPosition = new Vector2(codeX, -20f);
            }
        }
    }

    private void UpdateVrWorldCodeUI(NetworkManager manager, bool showVrHud)
    {
        bool showWorld = showVrHud && XRSettings.isDeviceActive && !IsPcClientConnected(manager);
        if (!showWorld)
        {
            if (_vrWorldCodeRoot != null && _vrWorldCodeRoot.activeSelf)
            {
                _vrWorldCodeRoot.SetActive(false);
            }
            return;
        }

        Camera vrCam = null;
        if (manager != null && manager.LocalClient != null && manager.LocalClient.PlayerObject != null)
        {
            var localSetup = manager.LocalClient.PlayerObject.GetComponent<PlayerLocalSetup>();
            if (localSetup != null) vrCam = localSetup.playerCamera;
        }
        if (vrCam == null) vrCam = Camera.main;
        if (vrCam == null) return;

        if (_vrWorldCodeRoot == null)
        {
            BuildVrWorldCodeUI();
        }

        if (_vrWorldAttachedCamera != vrCam)
        {
            _vrWorldAttachedCamera = vrCam;
            _vrWorldCodeRoot.transform.SetParent(vrCam.transform, false);
            _vrWorldCodeRoot.transform.localPosition = new Vector3(-0.22f, 0.16f, 0.85f);
            _vrWorldCodeRoot.transform.localRotation = Quaternion.identity;
            _vrWorldCodeRoot.transform.localScale = Vector3.one * 0.00065f;
        }

        if (!_vrWorldCodeRoot.activeSelf)
        {
            _vrWorldCodeRoot.SetActive(true);
        }

        RefreshVrJoinCodeLabels();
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

    private void BuildUI()
    {
        var root = new GameObject("HouseDesignUI", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        _canvas = root.GetComponent<Canvas>();
        _canvasRect = root.GetComponent<RectTransform>();
        _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        _canvas.sortingOrder = 120;

        _canvasScaler = root.GetComponent<CanvasScaler>();
        _canvasScaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        _canvasScaler.referenceResolution = new Vector2(1920f, 1080f);
        _canvasScaler.matchWidthOrHeight = 0.5f;

        _desktopRaycaster = root.GetComponent<GraphicRaycaster>();
        _xrRaycaster = root.AddComponent<TrackedDeviceGraphicRaycaster>();
        _xrRaycaster.enabled = false;

        BuildStartOverlay(root.transform);
        BuildVrHud(root.transform);
        BuildPcHud(root.transform);
    }

    private void BuildStartOverlay(Transform canvasRoot)
    {
        _startOverlay = new GameObject("StartOverlay", typeof(RectTransform));
        _startOverlay.transform.SetParent(canvasRoot, false);
        StretchFull(_startOverlay.GetComponent<RectTransform>());
        _startOverlayMask = _startOverlay.AddComponent<RectMask2D>();
        _startOverlayMask.enabled = false;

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

        // --- MINIMAL STACKED BUTTONS (PLAY & EXIT) ---
        float stepY = _menuButtonSize.y + _menuButtonSpacing;
        float playY = _menuButtonsYOffset + stepY * 0.85f;

        _playButton = CreateMinimalMenuButton(
            _startOverlay.transform,
            "PlayButton",
            "PLAY",
            new Vector2(_menuButtonsLeftMargin, playY),
            btnNormalText,
            UITheme.DeepSpaceBlue,
            UITheme.TextPrimary,
            () =>
            {
                if (_isVrMenuLayout)
                {
                    SoundEffectsManager.PlayUIClick();
                    _ = StartHostWithRelayAsync();
                }
                else
                {
                    string code = _joinCodeInputField != null ? _joinCodeInputField.text : string.Empty;
                    if (!string.IsNullOrWhiteSpace(code)) SoundEffectsManager.PlayUIClick();
                    _ = StartClientWithRelayAsync(code);
                }
            });
        _playButtonAnimator = _playButton.GetComponent<MinimalButtonAnimator>();

        // Πεδίο Relay Join Code (εμφανίζεται μόνο στο PC)
        float joinInputY = playY - (_menuButtonSize.y * 0.5f) - 27f;
        _joinCodeInputField = CreateJoinCodeInput(
            _startOverlay.transform,
            new Vector2(_menuButtonsLeftMargin, joinInputY),
            new Vector2(_menuButtonSize.x, 42f));

        float initialExitY = joinInputY - 21f - _menuButtonSpacing - (_menuButtonSize.y * 0.5f) - 6f;
        Button exitButton = CreateMinimalMenuButton(
            _startOverlay.transform,
            "ExitButton",
            "EXIT",
            new Vector2(_menuButtonsLeftMargin, initialExitY),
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
        _exitButtonAnimator = exitButton.GetComponent<MinimalButtonAnimator>();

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
        footerRect.anchoredPosition = new Vector2(_menuButtonsLeftMargin + 18f, initialExitY - (_menuButtonSize.y * 0.5f) - 34f);
        footerRect.sizeDelta = new Vector2(560f, 48f);
        _footerLabel.textWrappingMode = TextWrappingModes.Normal;

        ApplyStartMenuMode(ShouldUseStartupXrRig());
    }

    private void ApplyStartMenuMode(bool isVrMode)
    {
        _isVrMenuLayout = isVrMode;

        // PLAY χρώμα: Creamy στο VR, Deep Space Blue στο PC
        if (_playButtonAnimator != null)
        {
            if (isVrMode)
                _playButtonAnimator.SetHoverColors(UITheme.VanillaCustard, UITheme.DeepSpaceBlue);
            else
                _playButtonAnimator.SetHoverColors(UITheme.DeepSpaceBlue, UITheme.TextPrimary);
        }

        // Κρύψε το Relay Join Code input στο VR
        if (_joinCodeInputField != null)
        {
            _joinCodeInputField.gameObject.SetActive(!isVrMode);
        }

        // Αναπροσαρμογή θέσης EXIT & footer ώστε να μην μένει κενό στο VR
        float stepY = _menuButtonSize.y + _menuButtonSpacing;
        float playY = _menuButtonsYOffset + stepY * 0.85f;
        float joinInputY = playY - (_menuButtonSize.y * 0.5f) - 27f;

        float exitY = isVrMode
            ? playY - stepY
            : joinInputY - 21f - _menuButtonSpacing - (_menuButtonSize.y * 0.5f) - 6f;

        if (_exitButtonAnimator != null)
        {
            Vector2 centeredExitPos = new Vector2(_menuButtonsLeftMargin + _menuButtonSize.x * 0.5f, exitY);
            _exitButtonAnimator.SetBasePosition(centeredExitPos);
        }

        if (_footerLabel != null)
        {
            _footerLabel.rectTransform.anchoredPosition = new Vector2(
                _menuButtonsLeftMargin + 18f,
                exitY - (_menuButtonSize.y * 0.5f) - 34f);
        }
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
        alRect.sizeDelta = new Vector2(6f, 2600f);

        // Δεύτερη γραμμή: καθαρό λευκό με μικρό κενό δίπλα
        var whiteLine = CreatePanel("WhiteLine", pivotGo.transform, new Color(1f, 1f, 1f, 0.92f), false, raycastTarget: false);
        var wlRect = whiteLine.GetComponent<RectTransform>();
        wlRect.anchorMin = wlRect.anchorMax = new Vector2(0.5f, 0.5f);
        wlRect.anchoredPosition = new Vector2(10f, 0f);
        wlRect.sizeDelta = new Vector2(4f, 2600f);
    }

    private static Sprite CreateLeftVignetteSprite(int width, out Texture2D texture)
    {
        texture = new Texture2D(width, 1, TextureFormat.RGBA32, true)
        {
            name = "LeftPanelVignetteGradient",
            filterMode = FilterMode.Trilinear,
            anisoLevel = 8,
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
        texture.Apply(true, true);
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

    private void BuildVrHud(Transform canvasRoot)
    {
        _vrHudRoot = new GameObject("VRDesignerHUD", typeof(RectTransform));
        _vrHudRoot.transform.SetParent(canvasRoot, false);
        StretchFull(_vrHudRoot.GetComponent<RectTransform>());
        _vrHudRoot.SetActive(false);

        // Top-left VR Status Pill
        var statusPill = CreatePanel("VRStatusPill", _vrHudRoot.transform, UITheme.HudPillBg, true, raycastTarget: false);
        statusPill.AddComponent<RectMask2D>();
        _vrStatusPillRect = statusPill.GetComponent<RectTransform>();
        _vrStatusPillRect.anchorMin = _vrStatusPillRect.anchorMax = new Vector2(0f, 1f);
        _vrStatusPillRect.pivot = new Vector2(0f, 1f);
        _vrStatusPillRect.anchoredPosition = new Vector2(20f, -20f);
        _vrStatusPillRect.sizeDelta = new Vector2(_vrStatusTargetWidth, 36f);

        var dotGo = CreatePanel("VRStatusDot", statusPill.transform, StatusWaiting, true, raycastTarget: false);
        var dotRect = dotGo.GetComponent<RectTransform>();
        dotRect.anchorMin = dotRect.anchorMax = new Vector2(0f, 0.5f);
        dotRect.pivot = new Vector2(0f, 0.5f);
        dotRect.anchoredPosition = new Vector2(14f, 0f);
        dotRect.sizeDelta = new Vector2(10f, 10f);
        _vrStatusDot = dotGo.GetComponent<Image>();

        _vrStatusLabel = CreateLabel("VRStatusLabel", statusPill.transform, "VR Designer  •  Waiting for PC", 14f, FontStyles.Bold, UITheme.TextPrimary, TextAlignmentOptions.MidlineLeft, _uiFont);
        var labelRect = _vrStatusLabel.rectTransform;
        labelRect.anchorMin = new Vector2(0f, 0f);
        labelRect.anchorMax = new Vector2(1f, 1f);
        labelRect.offsetMin = new Vector2(34f, 0f);
        labelRect.offsetMax = new Vector2(-12f, 0f);

        // Relay Join Code Pill δίπλα στο VR StatusPill
        var codePill = CreatePanel("VRJoinCodePill", _vrHudRoot.transform, UITheme.HudPillBg, true, raycastTarget: false);
        _joinCodePillRect = codePill.GetComponent<RectTransform>();
        _joinCodePillRect.anchorMin = _joinCodePillRect.anchorMax = new Vector2(0f, 1f);
        _joinCodePillRect.pivot = new Vector2(0f, 1f);
        _joinCodePillRect.anchoredPosition = new Vector2(20f + _vrStatusTargetWidth + 12f, -20f);
        _joinCodePillRect.sizeDelta = new Vector2(165f, 36f);

        _hudJoinCodeLabel = CreateLabel("VRJoinCodeLabel", codePill.transform, "Code: ------", 14f, FontStyles.Bold, UITheme.TextPrimary, TextAlignmentOptions.Center, _uiFont);
        StretchFull(_hudJoinCodeLabel.rectTransform);
    }

    private void BuildVrWorldCodeUI()
    {
        _vrWorldCodeRoot = new GameObject("VRJoinCodeWorldUI", typeof(RectTransform), typeof(Canvas));
        var canvas = _vrWorldCodeRoot.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 120;

        var rootRect = _vrWorldCodeRoot.GetComponent<RectTransform>();
        rootRect.sizeDelta = new Vector2(240f, 44f);

        var pill = CreatePanel("VRWorldCodePill", _vrWorldCodeRoot.transform, UITheme.HudPillBg, true, raycastTarget: false);
        StretchFull(pill.GetComponent<RectTransform>());

        var dotGo = CreatePanel("VRWorldStatusDot", pill.transform, StatusWaiting, true, raycastTarget: false);
        var dotRect = dotGo.GetComponent<RectTransform>();
        dotRect.anchorMin = dotRect.anchorMax = new Vector2(0f, 0.5f);
        dotRect.pivot = new Vector2(0f, 0.5f);
        dotRect.anchoredPosition = new Vector2(14f, 0f);
        dotRect.sizeDelta = new Vector2(10f, 10f);
        _vrWorldStatusDot = dotGo.GetComponent<Image>();

        _vrWorldCodeLabel = CreateLabel("VRWorldCodeLabel", pill.transform, "Code: ------", 18f, FontStyles.Bold, UITheme.TextPrimary, TextAlignmentOptions.MidlineLeft, _uiFont);
        var labelRect = _vrWorldCodeLabel.rectTransform;
        labelRect.anchorMin = Vector2.zero;
        labelRect.anchorMax = Vector2.one;
        labelRect.offsetMin = new Vector2(34f, 0f);
        labelRect.offsetMax = new Vector2(-14f, 0f);

        _vrWorldCodeRoot.SetActive(false);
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

        var dotGo = CreatePanel("StatusDot", statusPill.transform, StatusConnected, true, raycastTarget: false);
        var dotRect = dotGo.GetComponent<RectTransform>();
        dotRect.anchorMin = dotRect.anchorMax = new Vector2(0f, 0.5f);
        dotRect.pivot = new Vector2(0f, 0.5f);
        dotRect.anchoredPosition = new Vector2(14f, 0f);
        dotRect.sizeDelta = new Vector2(10f, 10f);
        _statusDot = dotGo.GetComponent<Image>();

        _statusLabel = CreateLabel("StatusLabel", statusPill.transform, "PC Architect  •  VR Connected", 14f, FontStyles.Bold, UITheme.TextPrimary, TextAlignmentOptions.MidlineLeft, _uiFont);
        var labelRect = _statusLabel.rectTransform;
        labelRect.anchorMin = new Vector2(0f, 0f);
        labelRect.anchorMax = new Vector2(1f, 1f);
        labelRect.offsetMin = new Vector2(34f, 0f);
        labelRect.offsetMax = new Vector2(-12f, 0f);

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
        texture = new Texture2D(size, size, TextureFormat.RGBA32, true)
        {
            name = "UIRoundedRect",
            filterMode = FilterMode.Trilinear,
            anisoLevel = 8,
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
        texture.Apply(true, true);
        return Sprite.Create(
            texture,
            new Rect(0f, 0f, size, size),
            new Vector2(0.5f, 0.5f),
            100f,
            0u,
            SpriteMeshType.FullRect,
            new Vector4(radius + 1f, radius + 1f, radius + 1f, radius + 1f));
    }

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

        public void SetHoverColors(Color hoverBg, Color hoverText)
        {
            _hoverBg = hoverBg;
            _hoverText = hoverText;
            _normalBg = new Color(hoverBg.r, hoverBg.g, hoverBg.b, 0f);
        }

        public void SetBasePosition(Vector2 basePos)
        {
            _basePos = basePos;
            if (_rect != null) _rect.anchoredPosition = basePos;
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
}