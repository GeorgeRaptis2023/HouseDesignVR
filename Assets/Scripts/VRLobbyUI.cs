using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using TMPro;
using Unity.Netcode;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Readers;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Visuals;
using UnityEngine.XR.Interaction.Toolkit.UI;

/// <summary>
/// Floating World-Space VR Login Lobby + temporary local-only Lobby XR Rig.
/// Activates automatically on XR headsets (or Android builds, or when previewed in Editor),
/// supports 1-click joining of LAN-discovered Unity Relay hosts AND manual alphanumeric keypad entry,
/// and destroys its temporary XR rig as soon as the networked XR Origin connects.
/// </summary>
public class VRLobbyUI : MonoBehaviour
{
    private const int MaxJoinCodeLength = 6;
    private const double DiscoveryMaxAgeSeconds = 4.5;
    private static readonly Vector3 LobbyStageOrigin = new Vector3(0f, 50f, 0f);
    private static readonly char[] KeypadChars =
    {
        '1','2','3','4','5','6','7','8','9','0','A','B',
        'C','D','E','F','G','H','I','J','K','L','M','N',
        'O','P','Q','R','S','T','U','V','W','X','Y','Z'
    };

    private NetworkUI _networkUI;
    private LanRelayCodeDiscovery _discovery;
    private TMP_FontAsset _titleFont;
    private TMP_FontAsset _uiFont;
    private bool _previewInEditor;

    // Temporary local Lobby XR Rig (destroyed as soon as networked XR Origin connects)
    private GameObject _lobbyRigRoot;
    private Camera _lobbyCamera;
    private Camera _disabledSceneCamera;
    private readonly List<InputAction> _ownedActions = new List<InputAction>();
    private Material _laserMaterial;

    // World-Space Canvas & UI controls
    private const int MaxMultiSessionButtons = 3;
    private Canvas _worldCanvas;
    private GameObject _worldCanvasRoot;
    private TextMeshProUGUI _discoveryTitleLabel;
    private Button _quickJoinButton;
    private TextMeshProUGUI _quickJoinLabel;
    private TextMeshProUGUI _discoverySubLabel;
    private readonly Button[] _multiSessionButtons = new Button[MaxMultiSessionButtons];
    private readonly TextMeshProUGUI[] _multiSessionLabels = new TextMeshProUGUI[MaxMultiSessionButtons];
    private TextMeshProUGUI _codeDisplayLabel;
    private Button _manualJoinButton;
    private Button _deleteButton;
    private Button _clearButton;
    private TextMeshProUGUI _footerLabel;
    private readonly List<Button> _keypadButtons = new List<Button>(36);

    private string _enteredCode = string.Empty;
    private readonly List<DiscoveredRelaySession> _discoveredSessions = new List<DiscoveredRelaySession>(4);
    private readonly List<DiscoveredRelaySession> _pollBuffer = new List<DiscoveredRelaySession>(4);
    private bool _isShowingLobby;
    private bool _hasPositionedCanvas;

    // Fade-to-black join transition (stereo-safe quad + pure-black hold camera whileLobby tears down before StartClient)
    private const float JoinFadeOutDuration = 0.25f;
    private const float JoinHoldDarkDuration = 0.08f;
    private const float JoinFadeInDuration = 0.40f;
    private const float JoinSpawnTimeoutSeconds = 6.0f;
    private bool _isTransitioningToWorld;
    private Coroutine _joinTransitionCoroutine;
    private GameObject _blackHoldCamObj;
    private GameObject _fadeQuad;
    private Material _fadeMaterial;
    private float _fadeAlpha;

    private static readonly Color PanelBg = new Color(0.03f, 0.12f, 0.20f, 0.96f);
    private static readonly Color CardBg = new Color(0.06f, 0.19f, 0.30f, 0.94f);
    private static readonly Color KeyBg = new Color(0.09f, 0.24f, 0.36f, 0.98f);
    private static readonly Color KeyHoverBg = new Color(0.16f, 0.37f, 0.52f, 1.00f);
    private static readonly Color GoldBg = UITheme.SunflowerGold;
    private static readonly Color GoldHoverBg = new Color(1.00f, 0.85f, 0.45f, 1.00f);
    private static readonly Color DangerBg = new Color(0.55f, 0.16f, 0.18f, 0.95f);

    public static bool AnyLobbyShowing { get; private set; }
    public bool IsShowingLobby => _isShowingLobby || _isTransitioningToWorld;

    public void SetEditorPreviewEnabled(bool enabled)
    {
        if (_previewInEditor == enabled) return;
        _previewInEditor = enabled;
        EvaluateLobbyState();
    }

    public void Initialize(
        NetworkUI networkUI,
        LanRelayCodeDiscovery discovery,
        TMP_FontAsset titleFont,
        TMP_FontAsset uiFont,
        bool previewInEditor)
    {
        _networkUI = networkUI;
        _discovery = discovery;
        _titleFont = titleFont;
        _uiFont = uiFont;
        _previewInEditor = previewInEditor;

        if (_networkUI != null)
        {
            _networkUI.StatusMessageChanged += OnNetworkStatusChanged;
        }

        EvaluateLobbyState();
    }

    private void Update()
    {
        if (_networkUI == null) return;

        EvaluateLobbyState();
        if (!_isShowingLobby) return;

        if (!_hasPositionedCanvas)
            PositionCanvasInFrontOfUser();

        PollDiscoveredSession();
        RefreshInteractables();
    }

    private void OnDestroy()
    {
        if (_networkUI != null)
            _networkUI.StatusMessageChanged -= OnNetworkStatusChanged;

        StopJoinTransition();
        TeardownLobby();
    }

    private bool ShouldUseVrLobby()
    {
        if (_previewInEditor) return true;
#if UNITY_ANDROID && !UNITY_EDITOR
        return true;
#else
        return XRSettings.isDeviceActive;
#endif
    }

    private void EvaluateLobbyState()
    {
        // Let the join fade coroutine control the exact handoff moment so there is never a 1-frame flash
        if (_isTransitioningToWorld)
            return;

        var manager = NetworkManager.Singleton;
        bool connected = manager != null && (manager.IsClient || manager.IsServer);
        bool wantLobby = !connected && ShouldUseVrLobby();

        if (wantLobby && !_isShowingLobby)
        {
            ActivateLobby();
        }
        else if (!wantLobby && _isShowingLobby)
        {
            TeardownLobby();
        }
    }

    private void ActivateLobby()
    {
        _isShowingLobby = true;
        AnyLobbyShowing = true;
        _hasPositionedCanvas = false;

        _discovery?.StartListening();
        SpawnLobbyRig();
        BuildWorldCanvas();
        PositionCanvasInFrontOfUser();

        if (_footerLabel != null && _networkUI != null)
            _footerLabel.text = _networkUI.CurrentStatusMessage;

        RefreshCodeDisplay();
        RefreshDiscoveryCard();
        RefreshInteractables();
    }

    private void TeardownLobby()
    {
        _isShowingLobby = false;
        AnyLobbyShowing = false;
        _hasPositionedCanvas = false;

        if (_worldCanvasRoot != null)
        {
            Destroy(_worldCanvasRoot);
            _worldCanvasRoot = null;
            _worldCanvas = null;
        }
        _keypadButtons.Clear();

        DestroyLobbyRig();
    }

    private void OnNetworkStatusChanged(string message)
    {
        if (_footerLabel != null)
            _footerLabel.text = message;
    }

    #region 1. Temporary Local Lobby XR Rig

    private void SpawnLobbyRig()
    {
        if (_lobbyRigRoot != null) return;

        // Temporarily disable the flat scene fallback camera so XR renders cleanly
        var mainCamGo = GameObject.Find("Main Camera");
        if (mainCamGo != null && mainCamGo.activeInHierarchy)
        {
            var cam = mainCamGo.GetComponent<Camera>();
            if (cam != null && cam.GetComponentInParent<PlayerLocalSetup>() == null)
            {
                _disabledSceneCamera = cam;
                _disabledSceneCamera.gameObject.SetActive(false);
            }
        }

        _lobbyRigRoot = new GameObject("VRLobbyXRRig");
        _lobbyRigRoot.transform.position = LobbyStageOrigin;
        _lobbyRigRoot.transform.rotation = Quaternion.identity;

        bool xrActive = XRSettings.isDeviceActive;

        // Attach XROrigin + MainCamera tag so XRDeviceSimulator and XRRayInteractor work cleanly
        // in the VR Lobby. JoinWithFadeRoutine destroys this rig 1 frame BEFORE StartClient()
        // so the real networked XR Origin spawns into a completely clean scene.
        var xrOrigin = _lobbyRigRoot.AddComponent<XROrigin>();
        xrOrigin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.NotSpecified;
        xrOrigin.CameraYOffset = 1.36144f;

        var offsetGo = new GameObject("Camera Offset");
        offsetGo.transform.SetParent(_lobbyRigRoot.transform, false);
        offsetGo.transform.localPosition = new Vector3(0f, xrActive ? 0f : 1.36144f, 0f);
        xrOrigin.CameraFloorOffsetObject = offsetGo;

        // Stereo VR Camera (also driven by XR Device Simulator in Editor Preview)
        var camGo = new GameObject("Lobby VR Camera");
        camGo.tag = "MainCamera";
        camGo.transform.SetParent(offsetGo.transform, false);
        camGo.transform.localPosition = Vector3.zero;
        camGo.transform.localRotation = Quaternion.identity;

        _lobbyCamera = camGo.AddComponent<Camera>();
        _lobbyCamera.nearClipPlane = 0.05f;
        _lobbyCamera.farClipPlane = 40f;
        _lobbyCamera.fieldOfView = 60f;
        _lobbyCamera.clearFlags = CameraClearFlags.SolidColor;
        _lobbyCamera.backgroundColor = new Color(0.02f, 0.08f, 0.14f, 1f);
        xrOrigin.Camera = _lobbyCamera;

        var urpData = camGo.AddComponent<UniversalAdditionalCameraData>();
        urpData.allowXRRendering = true;

        camGo.AddComponent<AudioListener>();

        // Track HMD pose (works for both real OpenXR headsets and XR Device Simulator;
        // Camera Offset at y=1.36 keeps eye height correct even when HMD localPosition is (0,0,0))
        var headPose = camGo.AddComponent<TrackedPoseDriver>();
        headPose.trackingType = TrackedPoseDriver.TrackingType.RotationAndPosition;
        headPose.updateType = TrackedPoseDriver.UpdateType.UpdateAndBeforeRender;

        var headPosAction = CreateTrackedAction("Lobby HMD Position", InputActionType.Value, "<XRHMD>/centerEyePosition");
        var headRotAction = CreateTrackedAction("Lobby HMD Rotation", InputActionType.Value, "<XRHMD>/centerEyeRotation");
        headPose.positionInput = new InputActionProperty(headPosAction);
        headPose.rotationInput = new InputActionProperty(headRotAction);

        // Spawn Left & Right VR controllers with real visuals + XRI 3.3.2 laser rays
        _laserMaterial = CreateUnlitMaterial(new Color(0.96f, 0.78f, 0.42f, 0.9f));
        GameObject vrPrefab = FindVRPlayerPrefab();
        CreateLobbyControllerRay(offsetGo.transform, "Left Lobby Ray", "{LeftHand}", "Left Controller Visual", new Vector3(-0.24f, -0.24f, 0.38f), vrPrefab);
        CreateLobbyControllerRay(offsetGo.transform, "Right Lobby Ray", "{RightHand}", "Right Controller Visual", new Vector3(0.24f, -0.24f, 0.38f), vrPrefab);
    }

    private void CreateLobbyControllerRay(
        Transform parent,
        string name,
        string handUsage,
        string visualChildName,
        Vector3 defaultLocalPos,
        GameObject vrPrefab)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = defaultLocalPos;
        go.transform.localRotation = Quaternion.identity;

        var poseDriver = go.AddComponent<TrackedPoseDriver>();
        poseDriver.trackingType = TrackedPoseDriver.TrackingType.RotationAndPosition;
        poseDriver.updateType = TrackedPoseDriver.UpdateType.UpdateAndBeforeRender;

        var posAction = new InputAction($"{name} Pos", InputActionType.Value);
        posAction.AddBinding($"<XRController>{handUsage}/pointerPosition");
        posAction.AddBinding($"<XRController>{handUsage}/devicePosition");
        posAction.Enable();
        _ownedActions.Add(posAction);

        var rotAction = new InputAction($"{name} Rot", InputActionType.Value);
        rotAction.AddBinding($"<XRController>{handUsage}/pointerRotation");
        rotAction.AddBinding($"<XRController>{handUsage}/deviceRotation");
        rotAction.Enable();
        _ownedActions.Add(rotAction);

        poseDriver.positionInput = new InputActionProperty(posAction);
        poseDriver.rotationInput = new InputActionProperty(rotAction);

        AttachControllerVisual(go.transform, vrPrefab, visualChildName);

        var rayInteractor = go.AddComponent<XRRayInteractor>();
        rayInteractor.enableUIInteraction = true;
        rayInteractor.maxRaycastDistance = 12f;
        rayInteractor.lineType = XRRayInteractor.LineType.StraightLine;

        var uiPressPerformed = new InputAction($"{name} UI Press", InputActionType.Button);
        uiPressPerformed.AddBinding($"<XRController>{handUsage}/triggerPressed");
        uiPressPerformed.AddBinding($"<XRController>{handUsage}/{{TriggerButton}}");
        uiPressPerformed.Enable();
        _ownedActions.Add(uiPressPerformed);

        var uiPressValue = new InputAction($"{name} UI Press Value", InputActionType.Value);
        uiPressValue.AddBinding($"<XRController>{handUsage}/trigger");
        uiPressValue.Enable();
        _ownedActions.Add(uiPressValue);

        rayInteractor.uiPressInput.inputSourceMode = XRInputButtonReader.InputSourceMode.InputAction;
        rayInteractor.uiPressInput.inputActionPerformed = uiPressPerformed;
        rayInteractor.uiPressInput.inputActionValue = uiPressValue;

        var lr = go.AddComponent<LineRenderer>();
        lr.sharedMaterial = _laserMaterial;
        lr.startWidth = 0.008f;
        lr.endWidth = 0.004f;
        lr.shadowCastingMode = ShadowCastingMode.Off;
        lr.receiveShadows = false;

        var lineVisual = go.AddComponent<XRInteractorLineVisual>();
        lineVisual.lineWidth = 0.008f;
        lineVisual.validColorGradient = CreateSolidGradient(UITheme.SunflowerGold);
        lineVisual.invalidColorGradient = CreateSolidGradient(new Color(0.65f, 0.80f, 0.92f, 0.55f));
    }

    private static GameObject FindVRPlayerPrefab()
    {
        var spawner = FindFirstObjectByType<AsymmetricSpawner>();
        return spawner != null ? spawner.vrPlayerPrefab : null;
    }

    private static void AttachControllerVisual(Transform controllerParent, GameObject vrPrefab, string visualChildName)
    {
        if (vrPrefab != null)
        {
            Transform sourceVisual = FindChildRecursive(vrPrefab.transform, visualChildName);
            if (sourceVisual != null)
            {
                GameObject clone = Instantiate(sourceVisual.gameObject, controllerParent, false);
                clone.name = visualChildName;
                clone.SetActive(true);

                // Strip any colliders or network components defensively so lobby controllers stay purely local visuals
                foreach (var col in clone.GetComponentsInChildren<Collider>(true))
                    Destroy(col);
                foreach (var nb in clone.GetComponentsInChildren<NetworkBehaviour>(true))
                    Destroy(nb);
                foreach (var no in clone.GetComponentsInChildren<NetworkObject>(true))
                    Destroy(no);
                return;
            }
        }

        // Clean fallback controller grip mesh if prefab visual wasn't found
        var fallback = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        fallback.name = visualChildName;
        Destroy(fallback.GetComponent<Collider>());
        fallback.transform.SetParent(controllerParent, false);
        fallback.transform.localScale = new Vector3(0.045f, 0.085f, 0.045f);
        fallback.transform.localRotation = Quaternion.Euler(45f, 0f, 0f);
    }

    private static Transform FindChildRecursive(Transform root, string targetName)
    {
        if (root == null) return null;
        if (root.name == targetName) return root;
        for (int i = 0; i < root.childCount; i++)
        {
            Transform match = FindChildRecursive(root.GetChild(i), targetName);
            if (match != null) return match;
        }
        return null;
    }

    private InputAction CreateTrackedAction(string name, InputActionType type, string binding)
    {
        var action = new InputAction(name, type, binding);
        action.Enable();
        _ownedActions.Add(action);
        return action;
    }

    private void DestroyLobbyRig()
    {
        for (int i = 0; i < _ownedActions.Count; i++)
        {
            _ownedActions[i]?.Disable();
            _ownedActions[i]?.Dispose();
        }
        _ownedActions.Clear();

        if (_lobbyRigRoot != null)
        {
            Destroy(_lobbyRigRoot);
            _lobbyRigRoot = null;
            _lobbyCamera = null;
        }

        if (_laserMaterial != null)
        {
            Destroy(_laserMaterial);
            _laserMaterial = null;
        }

        // Only restore the scene fallback camera if we are NOT connected and NOT mid-join transition
        var manager = NetworkManager.Singleton;
        bool connected = manager != null && (manager.IsClient || manager.IsServer);
        if (!connected && !_isTransitioningToWorld && _disabledSceneCamera != null)
        {
            _disabledSceneCamera.gameObject.SetActive(true);
            _disabledSceneCamera = null;
        }
        else if (connected)
        {
            _disabledSceneCamera = null;
        }
    }

    #endregion

    #region 2. Floating World-Space Login Canvas & Virtual Keypad

    private void BuildWorldCanvas()
    {
        if (_worldCanvasRoot != null) return;

        // Attach BOTH TrackedDeviceGraphicRaycaster (XR/Simulator controller laser rays)
        // AND GraphicRaycaster (direct mouse clicks in Editor Preview).
        _worldCanvasRoot = new GameObject(
            "VRLobbyWorldCanvas",
            typeof(RectTransform),
            typeof(Canvas),
            typeof(CanvasScaler),
            typeof(TrackedDeviceGraphicRaycaster),
            typeof(GraphicRaycaster));

        _worldCanvas = _worldCanvasRoot.GetComponent<Canvas>();
        _worldCanvas.renderMode = RenderMode.WorldSpace;
        _worldCanvas.worldCamera = _lobbyCamera;

        var rootRect = _worldCanvasRoot.GetComponent<RectTransform>();
        rootRect.sizeDelta = new Vector2(1180f, 770f);
        rootRect.localScale = Vector3.one * 0.00145f;

        // Main panel backdrop
        var bg = CreatePanel("MainPanel", _worldCanvasRoot.transform, PanelBg);
        StretchFull(bg.GetComponent<RectTransform>());

        // Header
        TMP_FontAsset titleFont = _titleFont != null ? _titleFont : _uiFont;
        var title = CreateLabel(
            "Title",
            bg.transform,
            $"HouseDesign<color={UITheme.HexRed}>VR</color>",
            56f,
            FontStyles.Bold,
            UITheme.TextPrimary,
            TextAlignmentOptions.MidlineLeft,
            titleFont);
        SetTopRect(title.rectTransform, 44f, 24f, 540f, 70f);

        bool showBackToDesktop = _previewInEditor && !XRSettings.isDeviceActive;
        var subtitle = CreateLabel(
            "Subtitle",
            bg.transform,
            "VR DESIGNER LOBBY",
            22f,
            FontStyles.Bold,
            UITheme.SunflowerGold,
            TextAlignmentOptions.MidlineRight,
            _uiFont);
        SetTopRightRect(subtitle.rectTransform, showBackToDesktop ? 236f : 44f, 36f, 340f, 44f);

        if (showBackToDesktop)
        {
            var backBtn = CreateLobbyButton(
                bg.transform,
                "BackToDesktopButton",
                "← DESKTOP",
                18f,
                KeyBg,
                KeyHoverBg,
                UITheme.TextPrimary,
                () =>
                {
                    SoundEffectsManager.PlayUIClick();
                    SetEditorPreviewEnabled(false);
                },
                out _);
            SetTopRightRect(backBtn.GetComponent<RectTransform>(), 44f, 32f, 174f, 50f);
        }

        // --- SECTION 1: AUTO-DISCOVERED SESSION CARD ---
        var discoveryCard = CreatePanel("DiscoveryCard", bg.transform, CardBg);
        SetTopStretchRect(discoveryCard.GetComponent<RectTransform>(), 44f, 108f, 44f, 138f);

        _discoveryTitleLabel = CreateLabel(
            "Section1Title",
            discoveryCard.transform,
            "LOCAL WI-FI SESSION",
            17f,
            FontStyles.Bold,
            UITheme.SunflowerGold,
            TextAlignmentOptions.MidlineLeft,
            _uiFont);
        SetTopRect(_discoveryTitleLabel.rectTransform, 26f, 14f, 760f, 28f);

        _discoverySubLabel = CreateLabel(
            "DiscoverySubLabel",
            discoveryCard.transform,
            "Searching for PC Designer on your Wi-Fi network...",
            22f,
            FontStyles.Normal,
            new Color(0.82f, 0.90f, 0.96f, 0.9f),
            TextAlignmentOptions.MidlineLeft,
            _uiFont);
        SetTopRect(_discoverySubLabel.rectTransform, 26f, 52f, 620f, 64f);

        _quickJoinButton = CreateLobbyButton(
            discoveryCard.transform,
            "QuickJoinButton",
            "JOIN SESSION",
            26f,
            GoldBg,
            GoldHoverBg,
            UITheme.DeepSpaceBlue,
            () => OnDiscoveredSessionClicked(0),
            out _quickJoinLabel);
        SetTopRightRect(_quickJoinButton.GetComponent<RectTransform>(), 24f, 34f, 380f, 74f);
        _quickJoinButton.gameObject.SetActive(false);

        // Multi-host session buttons (shown side-by-side when 2+ PC hosts broadcast on the same Wi-Fi)
        const float slotWidth = 338f;
        const float slotGap = 14f;
        for (int i = 0; i < MaxMultiSessionButtons; i++)
        {
            int slotIndex = i;
            _multiSessionButtons[i] = CreateLobbyButton(
                discoveryCard.transform,
                $"MultiSessionButton_{i}",
                "JOIN SESSION",
                19f,
                GoldBg,
                GoldHoverBg,
                UITheme.DeepSpaceBlue,
                () => OnDiscoveredSessionClicked(slotIndex),
                out _multiSessionLabels[i]);
            SetTopRect(
                _multiSessionButtons[i].GetComponent<RectTransform>(),
                26f + i * (slotWidth + slotGap),
                50f,
                slotWidth,
                74f);
            _multiSessionButtons[i].gameObject.SetActive(false);
        }

        // --- SECTION 2: MANUAL RELAY CODE + KEYPAD ---
        var manualCard = CreatePanel("ManualCard", bg.transform, CardBg);
        SetTopStretchRect(manualCard.GetComponent<RectTransform>(), 44f, 264f, 44f, 424f);

        var section2Title = CreateLabel(
            "Section2Title",
            manualCard.transform,
            "OR ENTER 6-CHARACTER RELAY JOIN CODE",
            17f,
            FontStyles.Bold,
            new Color(0.75f, 0.87f, 0.95f, 0.92f),
            TextAlignmentOptions.MidlineLeft,
            _uiFont);
        SetTopRect(section2Title.rectTransform, 26f, 14f, 560f, 28f);

        // Code display box + DEL / CLEAR / JOIN CODE row
        var codeBox = CreatePanel("CodeBox", manualCard.transform, PanelBg);
        SetTopRect(codeBox.GetComponent<RectTransform>(), 26f, 50f, 420f, 66f);

        _codeDisplayLabel = CreateLabel(
            "CodeDisplay",
            codeBox.transform,
            "_  _  _  _  _  _",
            36f,
            FontStyles.Bold,
            UITheme.SunflowerGold,
            TextAlignmentOptions.Center,
            _uiFont);
        StretchFull(_codeDisplayLabel.rectTransform);

        _deleteButton = CreateLobbyButton(
            manualCard.transform,
            "DeleteButton",
            "DEL",
            22f,
            KeyBg,
            KeyHoverBg,
            UITheme.TextPrimary,
            OnDeleteCharClicked,
            out _);
        SetTopRect(_deleteButton.GetComponent<RectTransform>(), 462f, 50f, 130f, 66f);

        _clearButton = CreateLobbyButton(
            manualCard.transform,
            "ClearButton",
            "CLEAR",
            22f,
            DangerBg,
            new Color(0.72f, 0.22f, 0.24f, 1f),
            UITheme.TextPrimary,
            OnClearCodeClicked,
            out _);
        SetTopRect(_clearButton.GetComponent<RectTransform>(), 606f, 50f, 140f, 66f);

        _manualJoinButton = CreateLobbyButton(
            manualCard.transform,
            "ManualJoinButton",
            "JOIN CODE",
            24f,
            GoldBg,
            GoldHoverBg,
            UITheme.DeepSpaceBlue,
            OnManualJoinClicked,
            out _);
        SetTopRect(_manualJoinButton.GetComponent<RectTransform>(), 762f, 50f, 304f, 66f);

        // Alphanumeric 12x3 Keypad Grid (0-9, A-Z)
        const int cols = 12;
        const float keyW = 80f;
        const float keyH = 74f;
        const float gapX = 7f;
        const float gapY = 10f;
        const float startX = 26f;
        const float startY = 136f;

        _keypadButtons.Clear();
        for (int i = 0; i < KeypadChars.Length; i++)
        {
            char c = KeypadChars[i];
            int row = i / cols;
            int col = i % cols;

            var btn = CreateLobbyButton(
                manualCard.transform,
                $"Key_{c}",
                c.ToString(),
                28f,
                KeyBg,
                KeyHoverBg,
                UITheme.TextPrimary,
                () => OnKeypadCharClicked(c),
                out _);

            SetTopRect(
                btn.GetComponent<RectTransform>(),
                startX + col * (keyW + gapX),
                startY + row * (keyH + gapY),
                keyW,
                keyH);

            _keypadButtons.Add(btn);
        }

        // --- FOOTER STATUS ---
        _footerLabel = CreateLabel(
            "FooterLabel",
            bg.transform,
            "Connecting to Unity Relay services...",
            20f,
            FontStyles.Normal,
            new Color(0.78f, 0.88f, 0.95f, 0.92f),
            TextAlignmentOptions.MidlineLeft,
            _uiFont);
        SetTopStretchRect(_footerLabel.rectTransform, 44f, 706f, 44f, 44f);
    }

    private void PositionCanvasInFrontOfUser()
    {
        if (_worldCanvasRoot == null) return;

        float rigRootY = _lobbyRigRoot != null ? _lobbyRigRoot.transform.position.y : LobbyStageOrigin.y;
        Vector3 headPos = _lobbyCamera != null ? _lobbyCamera.transform.position : new Vector3(0f, rigRootY + 1.36f, 0f);
        Vector3 forward = _lobbyCamera != null ? _lobbyCamera.transform.forward : Vector3.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.001f) forward = Vector3.forward;
        forward.Normalize();

        Vector3 targetPos = headPos + forward * 2.15f;
        targetPos.y = rigRootY + Mathf.Clamp(headPos.y - rigRootY, 1.0f, 1.9f);

        _worldCanvasRoot.transform.position = targetPos;
        _worldCanvasRoot.transform.rotation = Quaternion.LookRotation(forward, Vector3.up);
        _hasPositionedCanvas = true;
    }

    private void PollDiscoveredSession()
    {
        if (_discovery == null) return;

        _discovery.GetActiveSessions(DiscoveryMaxAgeSeconds, _pollBuffer);

        bool changed = _pollBuffer.Count != _discoveredSessions.Count;
        if (!changed)
        {
            for (int i = 0; i < _pollBuffer.Count; i++)
            {
                if (!string.Equals(_pollBuffer[i].JoinCode, _discoveredSessions[i].JoinCode, StringComparison.Ordinal) ||
                    !string.Equals(_pollBuffer[i].HostName, _discoveredSessions[i].HostName, StringComparison.Ordinal))
                {
                    changed = true;
                    break;
                }
            }
        }

        if (changed)
        {
            _discoveredSessions.Clear();
            _discoveredSessions.AddRange(_pollBuffer);
            RefreshDiscoveryCard();
        }
    }

    private void RefreshDiscoveryCard()
    {
        if (_discoverySubLabel == null || _quickJoinButton == null) return;

        int count = _discoveredSessions.Count;

        if (count == 0)
        {
            if (_discoveryTitleLabel != null)
                _discoveryTitleLabel.text = "LOCAL WI-FI SESSION";
            _discoverySubLabel.gameObject.SetActive(true);
            _discoverySubLabel.text = "Searching for PC Designer on your Wi-Fi network...";
            _quickJoinButton.gameObject.SetActive(false);
            SetMultiSessionButtonsVisible(0);
        }
        else if (count == 1)
        {
            var s = _discoveredSessions[0];
            if (_discoveryTitleLabel != null)
                _discoveryTitleLabel.text = "LOCAL WI-FI SESSION";
            _discoverySubLabel.gameObject.SetActive(true);
            _discoverySubLabel.text =
                $"Found <color={UITheme.HexGold}><b>{s.HostName}</b></color>\n" +
                $"Relay Code: <b>{s.JoinCode}</b>";
            _quickJoinButton.gameObject.SetActive(true);
            if (_quickJoinLabel != null)
                _quickJoinLabel.text = $"JOIN  ({s.JoinCode})";
            SetMultiSessionButtonsVisible(0);
        }
        else
        {
            if (_discoveryTitleLabel != null)
            {
                _discoveryTitleLabel.text = count > MaxMultiSessionButtons
                    ? $"{count} LOCAL WI-FI SESSIONS (SHOWING FIRST {MaxMultiSessionButtons}) — PICK ONE OR ENTER CODE BELOW"
                    : $"{count} LOCAL WI-FI SESSIONS FOUND — PICK ONE TO JOIN";
            }
            _discoverySubLabel.gameObject.SetActive(false);
            _quickJoinButton.gameObject.SetActive(false);

            int shown = Mathf.Min(count, MaxMultiSessionButtons);
            SetMultiSessionButtonsVisible(shown);
            for (int i = 0; i < shown; i++)
            {
                var s = _discoveredSessions[i];
                if (_multiSessionLabels[i] != null)
                {
                    string shortHost = s.HostName.Length > 18 ? s.HostName.Substring(0, 17) + "…" : s.HostName;
                    _multiSessionLabels[i].text = $"{shortHost}\nJOIN ({s.JoinCode})";
                }
            }
        }
    }

    private void SetMultiSessionButtonsVisible(int visibleCount)
    {
        for (int i = 0; i < MaxMultiSessionButtons; i++)
        {
            if (_multiSessionButtons[i] != null)
                _multiSessionButtons[i].gameObject.SetActive(i < visibleCount);
        }
    }

    private void RefreshCodeDisplay()
    {
        if (_codeDisplayLabel == null) return;

        char[] slots = new char[MaxJoinCodeLength];
        for (int i = 0; i < MaxJoinCodeLength; i++)
            slots[i] = i < _enteredCode.Length ? _enteredCode[i] : '_';

        _codeDisplayLabel.text = string.Join("  ", slots);
    }

    private void RefreshInteractables()
    {
        bool busy = _isTransitioningToWorld || (_networkUI != null && _networkUI.IsConnecting);
        bool ready = _networkUI != null && _networkUI.IsServicesReady && !busy;

        if (_quickJoinButton != null)
            _quickJoinButton.interactable = ready && _discoveredSessions.Count == 1;

        for (int i = 0; i < MaxMultiSessionButtons; i++)
        {
            if (_multiSessionButtons[i] != null)
                _multiSessionButtons[i].interactable = ready && i < _discoveredSessions.Count;
        }

        if (_manualJoinButton != null)
            _manualJoinButton.interactable = ready && _enteredCode.Length >= 4;

        if (_deleteButton != null)
            _deleteButton.interactable = !busy && _enteredCode.Length > 0;

        if (_clearButton != null)
            _clearButton.interactable = !busy && _enteredCode.Length > 0;

        for (int i = 0; i < _keypadButtons.Count; i++)
        {
            if (_keypadButtons[i] != null)
                _keypadButtons[i].interactable = !busy && _enteredCode.Length < MaxJoinCodeLength;
        }
    }

    private void OnDiscoveredSessionClicked(int index)
    {
        if (index < 0 || index >= _discoveredSessions.Count || _networkUI == null || _isTransitioningToWorld) return;
        SoundEffectsManager.PlayUIClick();
        BeginJoinWithFade(_discoveredSessions[index].JoinCode);
    }

    private void OnManualJoinClicked()
    {
        if (_enteredCode.Length < 4 || _networkUI == null || _isTransitioningToWorld) return;
        SoundEffectsManager.PlayUIClick();
        BeginJoinWithFade(_enteredCode);
    }

    private void BeginJoinWithFade(string joinCode)
    {
        if (_isTransitioningToWorld || _networkUI == null) return;
        StopJoinTransition();
        _joinTransitionCoroutine = StartCoroutine(JoinWithFadeRoutine(joinCode));
    }

    private IEnumerator JoinWithFadeRoutine(string joinCode)
    {
        _isTransitioningToWorld = true;
        RefreshInteractables();

        // 1. Fade smoothly to black on the VR Lobby camera
        AttachFadeQuadToCamera(_lobbyCamera);
        yield return FadeQuadRoutine(_fadeAlpha, 1f, JoinFadeOutDuration);

        // 2. Switch to a pure-black hold camera and destroy the temporary Lobby Rig & Canvas
        // BEFORE StartClient() so Unity flushes all temporary lobby objects before the real
        // networked XR Origin spawns (prevents XRI from ever binding to a destroyed lobby rig).
        SpawnBlackHoldCamera();
        CleanupFadeQuad();
        TeardownLobby();
        yield return null; // Let Unity complete deferred Destroy() of all lobby objects

        // 3. Start Unity Relay join while pure-black hold camera is active
        Task joinTask = _networkUI.JoinRelayAsVRAsync(joinCode);
        while (joinTask != null && !joinTask.IsCompleted)
        {
            yield return null;
        }

        var manager = NetworkManager.Singleton;
        bool clientStarted = manager != null && manager.IsClient;

        if (!clientStarted)
        {
            // Join failed (e.g., invalid/expired code) — restore Lobby cleanly and fade back in
            ActivateLobby();
            AttachFadeQuadToCamera(_lobbyCamera);
            SetFadeAlpha(1f);
            DestroyBlackHoldCamera();
            yield return FadeQuadRoutine(1f, 0f, JoinFadeOutDuration);
            CleanupFadeQuad();
            _isTransitioningToWorld = false;
            RefreshInteractables();
            _joinTransitionCoroutine = null;
            yield break;
        }

        // 4. Wait until the networked VR player's real camera has spawned
        Camera spawnedVrCamera = null;
        double deadline = Time.unscaledTimeAsDouble + JoinSpawnTimeoutSeconds;
        while (Time.unscaledTimeAsDouble < deadline)
        {
            spawnedVrCamera = FindLocalOwnedPlayerCamera();
            if (spawnedVrCamera != null) break;

            if (manager == null || !manager.IsClient) break;
            yield return null;
        }

        // 5. Attach black fade quad to the real spawned VR camera, remove hold camera, then fade in
        if (spawnedVrCamera != null)
        {
            AttachFadeQuadToCamera(spawnedVrCamera);
            SetFadeAlpha(1f);
        }

        DestroyBlackHoldCamera();
        _disabledSceneCamera = null;

        if (spawnedVrCamera != null)
        {
            float holdElapsed = 0f;
            while (holdElapsed < JoinHoldDarkDuration)
            {
                holdElapsed += Time.unscaledDeltaTime;
                yield return null;
            }

            yield return FadeQuadRoutine(1f, 0f, JoinFadeInDuration);
        }

        CleanupFadeQuad();
        _isTransitioningToWorld = false;
        _joinTransitionCoroutine = null;
    }

    private void SpawnBlackHoldCamera()
    {
        if (_blackHoldCamObj != null) return;

        _blackHoldCamObj = new GameObject("VRJoinBlackHoldCamera");
        var cam = _blackHoldCamObj.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = Color.black;
        cam.cullingMask = 0; // Renders pure black only, zero scene objects
        cam.depth = 50f;
        var urp = _blackHoldCamObj.AddComponent<UniversalAdditionalCameraData>();
        urp.allowXRRendering = true;
    }

    private void DestroyBlackHoldCamera()
    {
        if (_blackHoldCamObj != null)
        {
            Destroy(_blackHoldCamObj);
            _blackHoldCamObj = null;
        }
    }

    private static Camera FindLocalOwnedPlayerCamera()
    {
        var setups = FindObjectsByType<PlayerLocalSetup>(FindObjectsSortMode.None);
        for (int i = 0; i < setups.Length; i++)
        {
            var setup = setups[i];
            if (setup != null && setup.IsSpawned && setup.IsOwner && setup.playerCamera != null)
                return setup.playerCamera;
        }
        return null;
    }

    private void AttachFadeQuadToCamera(Camera targetCamera)
    {
        if (targetCamera == null) return;

        if (_fadeQuad == null)
        {
            _fadeQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            _fadeQuad.name = "VRJoinTransitionFade";
            Destroy(_fadeQuad.GetComponent<Collider>());

            _fadeMaterial = CreateTransparentFadeMaterial();
            var mr = _fadeQuad.GetComponent<MeshRenderer>();
            mr.sharedMaterial = _fadeMaterial;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
        }

        _fadeQuad.transform.SetParent(targetCamera.transform, false);
        float zDist = Mathf.Max(0.08f, targetCamera.nearClipPlane + 0.05f);
        _fadeQuad.transform.localPosition = new Vector3(0f, 0f, zDist);
        _fadeQuad.transform.localRotation = Quaternion.identity;
        _fadeQuad.transform.localScale = new Vector3(2.4f, 2.4f, 1f);
        _fadeQuad.SetActive(true);
    }

    private IEnumerator FadeQuadRoutine(float fromAlpha, float toAlpha, float duration)
    {
        if (duration <= 0.001f)
        {
            SetFadeAlpha(toAlpha);
            yield break;
        }

        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            // Smooth ease-in-out curve for comfortable VR fading
            float eased = t * t * (3f - 2f * t);
            SetFadeAlpha(Mathf.Lerp(fromAlpha, toAlpha, eased));
            yield return null;
        }

        SetFadeAlpha(toAlpha);
    }

    private void SetFadeAlpha(float alpha)
    {
        _fadeAlpha = Mathf.Clamp01(alpha);
        if (_fadeMaterial != null)
        {
            var col = new Color(0f, 0f, 0f, _fadeAlpha);
            if (_fadeMaterial.HasProperty("_BaseColor")) _fadeMaterial.SetColor("_BaseColor", col);
            if (_fadeMaterial.HasProperty("_Color")) _fadeMaterial.SetColor("_Color", col);
        }

        if (_fadeQuad != null)
        {
            bool visible = _fadeAlpha > 0.001f;
            if (_fadeQuad.activeSelf != visible)
                _fadeQuad.SetActive(visible);
        }
    }

    private void StopJoinTransition()
    {
        if (_joinTransitionCoroutine != null)
        {
            StopCoroutine(_joinTransitionCoroutine);
            _joinTransitionCoroutine = null;
        }
        _isTransitioningToWorld = false;
        DestroyBlackHoldCamera();
        CleanupFadeQuad();
    }

    private void CleanupFadeQuad()
    {
        if (_fadeQuad != null)
        {
            Destroy(_fadeQuad);
            _fadeQuad = null;
        }
        if (_fadeMaterial != null)
        {
            Destroy(_fadeMaterial);
            _fadeMaterial = null;
        }
        _fadeAlpha = 0f;
    }

    private static Material CreateTransparentFadeMaterial()
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null) shader = Shader.Find("Sprites/Default");
        if (shader == null) shader = Shader.Find("Unlit/Color");

        var mat = new Material(shader);
        if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
        if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 0f);
        if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
        if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", (float)CullMode.Off);
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.renderQueue = 4000;
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", new Color(0f, 0f, 0f, 0f));
        if (mat.HasProperty("_Color")) mat.SetColor("_Color", new Color(0f, 0f, 0f, 0f));
        return mat;
    }

    private void OnKeypadCharClicked(char c)
    {
        if (_enteredCode.Length >= MaxJoinCodeLength) return;
        SoundEffectsManager.PlayUIClick();
        _enteredCode += c;
        RefreshCodeDisplay();
        RefreshInteractables();
    }

    private void OnDeleteCharClicked()
    {
        if (_enteredCode.Length == 0) return;
        SoundEffectsManager.PlayUIClick();
        _enteredCode = _enteredCode.Substring(0, _enteredCode.Length - 1);
        RefreshCodeDisplay();
        RefreshInteractables();
    }

    private void OnClearCodeClicked()
    {
        if (_enteredCode.Length == 0) return;
        SoundEffectsManager.PlayUIClick();
        _enteredCode = string.Empty;
        RefreshCodeDisplay();
        RefreshInteractables();
    }

    #endregion

    #region 3. UI & Rendering Helpers

    private static GameObject CreatePanel(string name, Transform parent, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.transform.SetParent(parent, false);
        var img = go.GetComponent<Image>();
        img.color = color;
        return go;
    }

    private static TextMeshProUGUI CreateLabel(
        string name,
        Transform parent,
        string text,
        float fontSize,
        FontStyles style,
        Color color,
        TextAlignmentOptions alignment,
        TMP_FontAsset font)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);
        var label = go.GetComponent<TextMeshProUGUI>();
        label.text = text;
        label.fontSize = fontSize;
        label.fontStyle = style;
        label.color = color;
        label.alignment = alignment;
        label.raycastTarget = false;
        if (font != null) label.font = font;
        return label;
    }

    private Button CreateLobbyButton(
        Transform parent,
        string name,
        string text,
        float fontSize,
        Color normalBg,
        Color hoverBg,
        Color textColor,
        Action onClick,
        out TextMeshProUGUI labelOut)
    {
        var go = CreatePanel(name, parent, normalBg);
        var img = go.GetComponent<Image>();

        var btn = go.AddComponent<Button>();
        btn.targetGraphic = img;
        var colors = btn.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor = Color.Lerp(Color.white, hoverBg, 0.35f);
        colors.pressedColor = new Color(0.82f, 0.82f, 0.82f, 1f);
        colors.disabledColor = new Color(0.55f, 0.55f, 0.55f, 0.45f);
        colors.colorMultiplier = 1f;
        btn.colors = colors;

        btn.onClick.AddListener(() => onClick?.Invoke());

        var hoverFx = go.AddComponent<VrLobbyButtonHover>();
        hoverFx.Configure(btn, img, normalBg, hoverBg);

        labelOut = CreateLabel("Label", go.transform, text, fontSize, FontStyles.Bold, textColor, TextAlignmentOptions.Center, _uiFont);
        StretchFull(labelOut.rectTransform);
        return btn;
    }

    private static void StretchFull(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    private static void SetTopRect(RectTransform rect, float left, float top, float width, float height)
    {
        rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(left, -top);
        rect.sizeDelta = new Vector2(width, height);
    }

    private static void SetTopRightRect(RectTransform rect, float right, float top, float width, float height)
    {
        rect.anchorMin = rect.anchorMax = new Vector2(1f, 1f);
        rect.pivot = new Vector2(1f, 1f);
        rect.anchoredPosition = new Vector2(-right, -top);
        rect.sizeDelta = new Vector2(width, height);
    }

    private static void SetTopStretchRect(RectTransform rect, float left, float top, float right, float height)
    {
        rect.anchorMin = new Vector2(0f, 1f);
        rect.anchorMax = new Vector2(1f, 1f);
        rect.pivot = new Vector2(0.5f, 1f);
        rect.offsetMin = new Vector2(left, -top - height);
        rect.offsetMax = new Vector2(-right, -top);
    }

    private static Material CreateUnlitMaterial(Color color)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null) shader = Shader.Find("Sprites/Default");
        var mat = new Material(shader);
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
        if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
        return mat;
    }

    private static Gradient CreateSolidGradient(Color color)
    {
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(color, 0f), new GradientColorKey(color, 1f) },
            new[] { new GradientAlphaKey(color.a, 0f), new GradientAlphaKey(color.a * 0.4f, 1f) });
        return g;
    }

    private sealed class VrLobbyButtonHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        private Button _button;
        private Image _image;
        private Color _normalBg;
        private Color _hoverBg;

        public void Configure(Button button, Image image, Color normalBg, Color hoverBg)
        {
            _button = button;
            _image = image;
            _normalBg = normalBg;
            _hoverBg = hoverBg;
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (_button != null && _button.interactable)
            {
                SoundEffectsManager.PlayUIHover();
                if (_image != null) _image.color = _hoverBg;
            }
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            if (_image != null) _image.color = _normalBg;
        }
    }

    #endregion
}
