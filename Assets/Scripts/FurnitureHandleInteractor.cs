using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// VR-only pull-string customization showcase controller.
/// Point right controller at customizable furniture within 5m and press Right B to spawn the card.
/// While open, Right Trigger cycles forward and Left Trigger cycles backward through all 12 iterations.
/// Single-pull only: grabbing one teardrop with Right Grip activates its string/arcs and shows only
/// that tear's live info on the screen; rotating the right wrist to see your palm turns red and cancels.
/// </summary>
public class FurnitureHandleInteractor : Unity.Netcode.NetworkBehaviour
{
    public enum ShowcaseIteration
    {
        D = 0,
        C = 1,
        DDD_Prototype1 = 2,
        DDD_Prototype2 = 3,
        DD = 4,
        DD2 = 5,
        DC = 6,
        CDD = 7,
        CD = 8,
        CD2 = 9,
        Dual_DDD_CD = 10,
        Plus_3D_C = 11
    }

    private enum CardLayoutKind { Standard = 0, Dual = 1, Plus = 2 }

    private enum AxisBinding
    {
        None = 0,
        DiscreteFinish = 1,
        DiscreteModel = 2,
        DiscreteSnapRotation = 3,
        DiscreteTint = 4,
        ContinuousSize = 5,
        ContinuousSmoothRotation = 6,
        DiscreteModelCone = 7,
        DiscreteTintCone = 8,
        DiscretePinPrefab = 9,
        DiscreteFinishY = 10,
        DiscretePinCategory = 11
    }

    private struct TearSpec
    {
        public string ShortTitle;
        public Vector2 CardXY;
        public AxisBinding LengthAxis;
        public AxisBinding XAxis;
        public AxisBinding YAxis;
        public bool IsContinuousLength => LengthAxis == AxisBinding.ContinuousSize;
    }

    private sealed class TearSlot
    {
        public int Index;
        public TearSpec Spec;
        public GameObject PadObject;
        public Transform AnchorTransform;
        public Transform TeardropTransform;
        public MeshRenderer TeardropRenderer;
        public FurnitureControlHandle Handle;
        public bool IsSuspended;
        public Vector3 SuspendedLocalDir = Vector3.back;
        public float SuspendedDistance;
    }

    [Header("Rig References")]
    [SerializeField] private Camera _camera;
    [SerializeField] private Transform _rightHand;
    [SerializeField] private UnityEngine.XR.Interaction.Toolkit.Interactors.NearFarInteractor _rightInteractor;
    [SerializeField] private TMPro.TMP_FontAsset _font;

    [Header("Materials (Optional - falls back to URP defaults)")]
    [SerializeField] private Material _handleMaterial;
    [SerializeField] private Material _ropeMaterial;

    [Header("Showcase Selection")]
    [SerializeField] private ShowcaseIteration _iteration = ShowcaseIteration.D;

    [Header("Card Spawn Pose & Range")]
    [SerializeField] private float _selectRange = 5f;
    [SerializeField, Range(0.20f, 0.90f), Tooltip("Horizontal distance (m) in front of the head where the card spawns.")]
    private float _spawnForwardDistance = 0.40f;
    [SerializeField, Range(-0.30f, 0.80f), Tooltip("Vertical distance (m) below the head where the card spawns (negative = above eye level).")]
    private float _spawnHeightBelowHead = 0.35f;
    [SerializeField, Range(-60f, 60f), Tooltip("Pitch angle offset (degrees) added to the card's default eye-facing tilt. Positive tilts face upward; negative makes it more vertical.")]
    private float _spawnPitchAngleOffset = 0f;
    [SerializeField, Tooltip("When enabled, ignores automatic eye-facing pitch and uses Fixed Spawn Pitch Angle instead.")]
    private bool _useFixedSpawnPitch = false;
    [SerializeField, Range(-45f, 75f), Tooltip("Fixed starting pitch angle (degrees) when Use Fixed Spawn Pitch is enabled (0 = vertical wall, 35 = tilted up like a lectern).")]
    private float _fixedSpawnPitchAngle = 35f;
    [SerializeField] private float _autoCloseCardDistance = 1.6f;
    [SerializeField] private float _autoCloseTargetDistance = 6.0f;

    [Header("Discrete Pull Settings")]
    [SerializeField] private float _directGrabRadius = 0.14f;
    [SerializeField] private float _rayGrabDistance = 1.5f;
    [SerializeField, Range(0.01f, 0.30f), Tooltip("Pull starting deadzone (m) from the card anchor before discrete options activate.")]
    private float _deadzone = 0.08f;
    [SerializeField, Range(0.02f, 0.25f), Tooltip("Preferred step distance (m) per discrete option before Max Discrete Pull Distance compresses it.")]
    private float _regionStep = 0.085f;
    [SerializeField, Range(0.15f, 1.20f), Tooltip("Maximum total pull distance (m) from starting anchor position to reach the last discrete option.")]
    private float _maxDiscretePullDistance = 0.68f;
    [SerializeField, Range(0.005f, 0.10f), Tooltip("Distance (m) pushed behind the card plane before input is flagged Invalid.")]
    private float _invalidPushThreshold = 0.025f;
    [SerializeField] private float _cancelSupinationAngle = 105f;
    [SerializeField] private float _cancelExitSupinationAngle = 82f;

    [Header("Protractor & Angular Limits")]
    [SerializeField, Range(20f, 90f), Tooltip("Maximum horizontal half-angle (degrees left/right from straight out). E.g. 60 = 120° total arc.")]
    private float _horizontalMaxAngle = 90f;
    [SerializeField, Range(20f, 90f), Tooltip("Maximum vertical half-angle (degrees down/up from straight out). E.g. 55 = 110° total arc.")]
    private float _verticalMaxAngle = 90f;
    [SerializeField, Range(5f, 60f), Tooltip("Center keep-current deadzone half-angle (degrees) for discrete angular axes.")]
    private float _angleCenterHalfBand = 24f;
    [SerializeField, Range(5f, 60f), Tooltip("Center keep-current deadzone angle (degrees) for 3D cone axes.")]
    private float _coneCenterDeadzone = 20f;
    [SerializeField, Range(2f, 45f), Tooltip("Center keep-current deadzone half-angle (degrees) for continuous rotation.")]
    private float _continuousAngleCenterHalfBand = 14f;
    [SerializeField] private int _maxModelsPerSide = 4;
    [SerializeField] private float _minArcRadius = 0.22f;
    [SerializeField] private float _maxArcRadius = 0.40f;
    [SerializeField] private float _fixedArcRadius = 0.30f;
    [SerializeField] private float _protractorTickHalfLength = 0.014f;
    [SerializeField] private float _protractorMajorTickHalfLength = 0.022f;

    [Header("Continuous Pull & Card Recede")]
    [SerializeField, UnityEngine.Serialization.FormerlySerializedAs("_minSizeDistance"), Range(0.02f, 0.50f), Tooltip("Minimum pull distance (m) from starting anchor mapped to the minimum continuous value.")]
    private float _minContinuousPullDistance = 0.10f;
    [SerializeField, UnityEngine.Serialization.FormerlySerializedAs("_maxSizeDistance"), Range(0.20f, 1.50f), Tooltip("Maximum pull distance (m) from starting anchor mapped to the maximum continuous value.")]
    private float _maxContinuousPullDistance = 1.05f;
    [SerializeField, Range(0f, 1.5f), Tooltip("Multiplier on how far back the card glides when grabbing a continuous string (0 = stays still, 1 = full distance of current value).")]
    private float _continuousCardRecedeMultiplier = 1.0f;
    [SerializeField, Range(0f, 1.5f), Tooltip("Maximum distance (m) the card is allowed to glide back when handling a continuous string.")]
    private float _continuousCardMaxRecedeDistance = 1.05f;
    [SerializeField, Range(0f, 0.50f), Tooltip("Duration (seconds) of the card recede/return glide animation.")]
    private float _cardGlideDuration = 0.15f;

    public static bool PCEditingActive => false;
    public static bool VRCardActive { get; private set; }
    private static FurnitureHandleInteractor _activeLocalInstance;
    public bool IsCardOpen => _cardRoot != null && _cardRoot.activeSelf && (_target != null || _cccColorMode || _pinMode);

    /// <summary>
    /// Returns true when the given VR select interactor is actively pulling a string or targeting
    /// a teardrop handle (within direct proximity or direct ray aim), so furniture behind the card
    /// is not accidentally grabbed instead of the string.
    /// </summary>
    public static bool ShouldBlockFurnitureGrab(UnityEngine.XR.Interaction.Toolkit.Interactors.IXRSelectInteractor interactor)
    {
        var inst = _activeLocalInstance;
        if (inst == null || !inst.IsCardOpen) return false;
        if (inst._rightInteractor != null && interactor != null && !ReferenceEquals(interactor, inst._rightInteractor))
            return false;
        if (inst._pulling) return true;
        return inst.TryFindTargetTearSlot(out _);
    }

    private const int IterationCount = 12;
    private const int MaxTearSlots = 4;
    private const int ArcSegments = 64;
    private static readonly float[] LengthSnapRotationOptions = { -90f, -45f, 45f, 90f, 180f };

    private UnityEngine.InputSystem.InputAction _spawnButton;
    private UnityEngine.InputSystem.InputAction _gripButton;
    private UnityEngine.InputSystem.InputAction _cycleNextButton;
    private UnityEngine.InputSystem.InputAction _cyclePrevButton;

    private bool _spawnPending;
    private int _cycleDeltaPending;
    private ScenePinTool _scenePinTool;
    private bool _gripHeld;
    private bool _gripPressPending;
    private bool _rightWasEnabled;
    private bool _rightSuppressed;

    private NetworkFurnitureCustomizer _target;

    // Standalone CCC (Hue / Saturation / Luminance) state — also sets the active knob/string accent color
    private bool _cccColorMode;
    private bool _hasCustomCccColor;
    private float _savedHue = 200f;
    private float _savedSat = 0.75f;
    private float _savedLum = 0.50f;
    private float _liveHue = 200f;
    private float _liveSat = 0.75f;
    private float _liveLum = 0.50f;
    private float _preGrabSat = 0.75f;
    private ContinuousAngleEvaluation _lastYCccEval;
    private TMPro.TextMeshPro _yContinuousReadout;

    // Pin DDC placeholder state (pull length = prefab, X = continuous Y-rot, Y = discrete Finish)
    private bool _pinMode;
    private uint _targetPinId;
    private uint _pinRevision;
    private string _pinNoteText = string.Empty;
    private float _pinBaseYaw;
    private float _pinLiveWorldYaw;
    private readonly List<FurnitureCatalog.Entry> _pinPrefabs = new List<FurnitureCatalog.Entry>();
    private readonly List<string> _pinCategories = new List<string>();
    private readonly Dictionary<string, int> _pinCategoryCounts = new Dictionary<string, int>(System.StringComparer.OrdinalIgnoreCase);
    private FurnitureCatalog.Entry _pinLiveEntry;
    private bool _pinCommitWaiting;
    private double _pinCommitDeadline;
    private string _pinStatusNotice = string.Empty;
    private double _pinStatusNoticeUntil;
    private bool _pinPreviewBlocked;
    private string _pinPreviewModelId;
    private int _pinPreviewFinishApplied = -1;
    private GameObject _pinPreviewInstance;
    private readonly List<(MeshRenderer Renderer, Material[] Originals)> _pinPreviewRenderers = new List<(MeshRenderer, Material[])>();
    private readonly Collider[] _pinOverlaps = new Collider[128];
    private SharedScenePins _subscribedPins;

    // Optimistic commit values (prevent 1-frame RTT flicker on mini display)
    private int? _optFinish;
    private int? _optTint;
    private string _optModelName;
    private float? _optSize;
    private double _optDeadline;

    // Active pull state
    private bool _pulling;
    private int _activeSlotIndex = -1;
    private Quaternion _grabInitialHandRot;
    private Vector3 _grabOffset;
    private bool _cancelArmed;

    // Card smooth glide (receding for continuous push-and-pull, returning forward for discrete tears)
    private Vector3 _cardSpawnHeadPos;
    private Vector3 _cardSpawnFlatForward = Vector3.forward;
    private Vector3 _cardSpawnPos;
    private bool _cardReceded;
    private bool _cardGliding;
    private Vector3 _cardGlideStartPos;
    private Vector3 _cardGlideTargetPos;
    private float _cardGlideElapsed;
    private Vector3 _activeAnchorTargetWorld;
    private float _recededEvalOffset;
    private float _preGrabSize = 1f;
    private Vector3 _preGrabDir = Vector3.back;
    private float _appliedSpawnForward;
    private float _appliedSpawnHeight;
    private float _appliedSpawnPitchOffset;
    private bool _appliedUseFixedPitch;
    private float _appliedFixedPitch;

    // Live per-pull evaluation snapshot
    private PullEvaluation _lastDiscreteLenEval;
    private ContinuousPullEvaluation _lastContinuousLenEval;
    private AngularSliceEvaluation _lastXDiscreteEval;
    private ContinuousAngleEvaluation _lastXContinuousEval;
    private AngularSliceEvaluation _lastYDiscreteEval;

    private int? _liveFinish;
    private int? _liveTint;
    private FurnitureCatalog.Entry _liveModelEntry;
    private float _liveAppliedSize = 1f;
    private float _liveYawDelta;
    private bool _liveSnapYaw = true;
    private bool _sizeBlocked;
    private bool _modelBlocked;
    private bool _rotationBlocked;

    // Dynamic category / tint option caches
    private readonly List<FurnitureCatalog.Entry> _leftModels = new List<FurnitureCatalog.Entry>();
    private readonly List<FurnitureCatalog.Entry> _rightModels = new List<FurnitureCatalog.Entry>();
    private readonly List<FurnitureCatalog.Entry> _linearModels = new List<FurnitureCatalog.Entry>();
    private readonly List<FurnitureCatalog.Entry> _coneModels = new List<FurnitureCatalog.Entry>();
    private readonly List<int> _leftTints = new List<int>();
    private readonly List<int> _rightTints = new List<int>();
    private readonly List<int> _coneTints = new List<int>();
    private Vector3 _coneTiltAxis = Vector3.right;

    // Runtime visual hierarchy
    private GameObject _widgetRoot;
    private GameObject _cardRoot;
    private MeshFilter _cardBodyFilter;
    private MeshRenderer _cardBodyRenderer;
    private Transform _miniDisplayRoot;
    private MeshRenderer _miniDisplayRenderer;
    private TMPro.TextMeshPro _miniDisplayTitle;
    private TMPro.TextMeshPro _miniDisplayValue;
    private readonly List<TearSlot> _slots = new List<TearSlot>();
    private readonly List<MeshRenderer> _padRenderers = new List<MeshRenderer>();
    private int _activeSlotCount;

    // Shared active string, halo, floating continuous readout, length markers, and X/Y arcs
    private LineRenderer _stringRenderer;
    private LineRenderer _stringHaloRenderer;
    private TMPro.TextMeshPro _continuousLabel;
    private readonly List<GameObject> _lengthSpheres = new List<GameObject>();
    private readonly List<MeshRenderer> _lengthSphereRenderers = new List<MeshRenderer>();
    private readonly List<LineRenderer> _lengthTicks = new List<LineRenderer>();
    private readonly List<TMPro.TextMeshPro> _lengthLabels = new List<TMPro.TextMeshPro>();

    private LineRenderer _xArcLine;
    private LineRenderer _yArcLine;
    private readonly List<GameObject> _xArcSpheres = new List<GameObject>();
    private readonly List<MeshRenderer> _xArcSphereRenderers = new List<MeshRenderer>();
    private readonly List<LineRenderer> _xArcTicks = new List<LineRenderer>();
    private readonly List<TMPro.TextMeshPro> _xArcLabels = new List<TMPro.TextMeshPro>();
    private TMPro.TextMeshPro _xContinuousReadout;
    private readonly List<GameObject> _yArcSpheres = new List<GameObject>();
    private readonly List<MeshRenderer> _yArcSphereRenderers = new List<MeshRenderer>();
    private readonly List<LineRenderer> _yArcTicks = new List<LineRenderer>();
    private readonly List<TMPro.TextMeshPro> _yArcLabels = new List<TMPro.TextMeshPro>();

    private Material _runtimeLitMat;
    private Material _runtimeUnlitMat;
    private Material _runtimeLineMat;
    private MaterialPropertyBlock _propBlock;

    private Texture2D _labelPillTex;
    private Sprite _labelPillSprite;
    private readonly Dictionary<TMPro.TextMeshPro, SpriteRenderer> _labelPills = new Dictionary<TMPro.TextMeshPro, SpriteRenderer>();
    private GameObject _xArcPointerBead;
    private MeshRenderer _xArcPointerBeadRenderer;
    private GameObject _yArcPointerBead;
    private MeshRenderer _yArcPointerBeadRenderer;
    private Gradient _cccHueGradient;
    private Gradient _cccLumGradient;

    // Vanilla Custard Card Body + Dark Typography + Knob-Matched String Gradient
    private static readonly Color CardSurfaceColor = new Color(0.92f, 0.89f, 0.72f, 1f);        // Vanilla Custard
    private static readonly Color AnchorPadColor = new Color(0.03f, 0.16f, 0.25f, 1f);          // Deep Space Blue socket
    private static readonly Color DisplayNormalBg = new Color(0.97f, 0.95f, 0.86f, 1f);         // Light Warm Custard screen
    private static readonly Color DisplayLockedBg = new Color(0.84f, 0.81f, 0.68f, 1f);         // Muted Custard
    private static readonly Color DisplayCancelBg = new Color(0.36f, 0.06f, 0.07f, 1f);         // Dark Flag Red
    private static readonly Color DisplayWarningBg = new Color(0.38f, 0.19f, 0.03f, 1f);
    private static readonly Color DisplayTitleColor = new Color(0.76f, 0.34f, 0.02f, 1f);       // Warm Amber-Brown
    private static readonly Color DisplayTextColor = new Color(0.02f, 0.16f, 0.25f, 1f);        // Deep Space Blue
    private static readonly Color DisplayActiveTextColor = new Color(0.01f, 0.10f, 0.16f, 1f);  // Deep Navy
    private static readonly Color TeardropDiscreteColor = new Color(0.03f, 0.16f, 0.25f, 1f);   // Deep Space Blue knob
    private static readonly Color TeardropContinuousColor = new Color(0.95f, 0.62f, 0.12f, 1f); // Rich Gold knob
    private static readonly Color TeardropActiveColor = new Color(0.99f, 0.75f, 0.29f, 1f);     // Sunflower Gold
    private static readonly Color TeardropDimColor = new Color(0.45f, 0.50f, 0.54f, 1f);
    private static readonly Color TeardropBoundColor = new Color(0.97f, 0.50f, 0.00f, 1f);
    private static readonly Color TeardropCancelColor = new Color(0.84f, 0.16f, 0.16f, 1f);     // Flag Red
    private static readonly Color TeardropWarningColor = new Color(0.97f, 0.50f, 0.00f, 1f);
    private static readonly Color StringRedColor = new Color(0.90f, 0.18f, 0.18f, 1f);
    private static readonly Color XArcColor = new Color(0.99f, 0.75f, 0.29f, 1f);               // Sunflower Gold
    private static readonly Color YArcColor = new Color(0.92f, 0.89f, 0.72f, 1f);               // Vanilla Custard
    private static readonly Color LabelPillNormalBg = new Color(0.02f, 0.13f, 0.21f, 0.88f);
    private static readonly Color LabelPillActiveBg = new Color(0.04f, 0.22f, 0.34f, 0.96f);
    private static readonly Color LabelPillRedBg = new Color(0.36f, 0.06f, 0.07f, 0.94f);

    private Color GetPreferredKnobColor(Color fallback) =>
        _hasCustomCccColor ? PullStringEvaluator.HslToRgb(_savedHue, _savedSat, _savedLum) : fallback;

    // Pull-string SFX state tracking
    private int _sfxLastDiscreteRegion = -1;
    private int _sfxLastXStep;
    private int _sfxLastYStep;
    private int _sfxLastContLenBucket = int.MinValue;
    private int _sfxLastContXBucket = int.MinValue;
    private int _sfxLastContYBucket = int.MinValue;
    private PullBoundState _sfxLastBoundState = PullBoundState.InRange;
    private bool _sfxWasCancelArmed;
    private bool _sfxWasBlocked;
    private bool _sfxWasInvalid;

    private void ResetPullSfxState()
    {
        _sfxLastDiscreteRegion = -1;
        _sfxLastXStep = 0;
        _sfxLastYStep = 0;
        _sfxLastContLenBucket = int.MinValue;
        _sfxLastContXBucket = int.MinValue;
        _sfxLastContYBucket = int.MinValue;
        _sfxLastBoundState = PullBoundState.InRange;
        _sfxWasCancelArmed = false;
        _sfxWasBlocked = false;
        _sfxWasInvalid = false;
    }

    private static void CheckDiscreteTick(ref int lastIndex, int currentIndex, int totalCount, Vector3 pos)
    {
        if (currentIndex == lastIndex) return;
        lastIndex = currentIndex;
        if (currentIndex < 0) return;
        float t = totalCount > 1 ? Mathf.Clamp01((float)currentIndex / (totalCount - 1)) : 0.5f;
        SoundEffectsManager.PlayStringDiscreteTick(pos, t);
    }

    private static void CheckSignedStepTick(ref int lastStep, int currentStep, int maxAbsStep, Vector3 pos)
    {
        if (currentStep == lastStep) return;
        lastStep = currentStep;
        float t = maxAbsStep > 0 ? Mathf.InverseLerp(-maxAbsStep, maxAbsStep, currentStep) : 0.5f;
        SoundEffectsManager.PlayStringDiscreteTick(pos, t);
    }

    private static void CheckContinuousTick(ref int lastBucket, float value, float stepSize, float minVal, float maxVal, Vector3 pos)
    {
        int bucket = Mathf.FloorToInt(value / stepSize);
        if (lastBucket == int.MinValue) { lastBucket = bucket; return; }
        if (bucket != lastBucket)
        {
            lastBucket = bucket;
            SoundEffectsManager.PlayStringContinuousTick(pos, Mathf.InverseLerp(minVal, maxVal, value));
        }
    }

    private void CheckPullAlertSfx(bool cancelArmed, bool blocked, bool invalid, PullBoundState boundState, Vector3 pos)
    {
        if ((cancelArmed && !_sfxWasCancelArmed) || (blocked && !_sfxWasBlocked) || (invalid && !_sfxWasInvalid))
        {
            SoundEffectsManager.PlayStringCancelArmed(pos);
        }

        if (!cancelArmed && !blocked && boundState != _sfxLastBoundState && boundState != PullBoundState.InRange)
        {
            SoundEffectsManager.PlayStringLimitBump(pos, boundState == PullBoundState.AboveMax);
        }

        _sfxWasCancelArmed = cancelArmed;
        _sfxWasBlocked = blocked;
        _sfxWasInvalid = invalid;
        _sfxLastBoundState = boundState;
    }

    private void ApplyPadColors(Color? overrideColor = null)
    {
        Color padCol = overrideColor ?? GetPreferredKnobColor(AnchorPadColor);
        float emission = (_hasCustomCccColor || overrideColor.HasValue) ? 0.12f : 0f;
        for (int i = 0; i < _padRenderers.Count; i++)
        {
            SetRendererColor(_padRenderers[i], padCol, emission);
        }
    }

    private bool LocalVR => IsSpawned && IsOwner && OwnerClientId == Unity.Netcode.NetworkManager.ServerClientId;
    private bool UseProtractorDisplay => _iteration != ShowcaseIteration.DDD_Prototype1;

    private void Awake()
    {
        _propBlock = new MaterialPropertyBlock();
        _scenePinTool = GetComponent<ScenePinTool>();
        _spawnButton = new UnityEngine.InputSystem.InputAction("Spawn Furniture Card",
            UnityEngine.InputSystem.InputActionType.Button, "<XRController>{RightHand}/secondaryButton");
        _gripButton = new UnityEngine.InputSystem.InputAction("Pull Furniture Teardrop",
            UnityEngine.InputSystem.InputActionType.Button, "<XRController>{RightHand}/{GripButton}");
        _cycleNextButton = new UnityEngine.InputSystem.InputAction("Next Tear Iteration",
            UnityEngine.InputSystem.InputActionType.Button, "<XRController>{RightHand}/{TriggerButton}");
        _cyclePrevButton = new UnityEngine.InputSystem.InputAction("Prev Tear Iteration",
            UnityEngine.InputSystem.InputActionType.Button, "<XRController>{LeftHand}/{TriggerButton}");

        _spawnButton.performed += OnSpawnPressed;
        _gripButton.performed += OnGripPressed;
        _gripButton.canceled += OnGripReleased;
        _cycleNextButton.performed += OnCycleNext;
        _cyclePrevButton.performed += OnCyclePrev;
    }

    public override void OnNetworkSpawn() { if (LocalVR && isActiveAndEnabled) EnableInput(); }
    private void OnEnable() { if (LocalVR && _spawnButton != null) EnableInput(); }

    private void EnableInput()
    {
        _spawnButton.Enable();
        _gripButton.Enable();
        _cycleNextButton.Enable();
        _cyclePrevButton.Enable();
    }

    private void DisableInput()
    {
        _spawnButton?.Disable();
        _gripButton?.Disable();
        _cycleNextButton?.Disable();
        _cyclePrevButton?.Disable();
    }

    private void OnSpawnPressed(UnityEngine.InputSystem.InputAction.CallbackContext ctx) => _spawnPending = true;
    private void OnCycleNext(UnityEngine.InputSystem.InputAction.CallbackContext ctx) { if (IsCardOpen && !_pulling) _cycleDeltaPending = 1; }
    private void OnCyclePrev(UnityEngine.InputSystem.InputAction.CallbackContext ctx) { if (IsCardOpen && !_pulling) _cycleDeltaPending = -1; }

    private void OnGripPressed(UnityEngine.InputSystem.InputAction.CallbackContext ctx)
    {
        _gripHeld = true;
        if (IsCardOpen) _gripPressPending = true;
    }

    private void OnGripReleased(UnityEngine.InputSystem.InputAction.CallbackContext ctx)
    {
        _gripHeld = false;
        _gripPressPending = false;
        if (_pulling) EndPull(commit: true);
    }

    private Ray CurrentControllerRay()
    {
        Transform origin = _rightInteractor != null && _rightInteractor.curveOrigin != null
            ? _rightInteractor.curveOrigin
            : _rightHand;
        if (origin == null) return new Ray(Vector3.zero, Vector3.forward);
        return new Ray(origin.position, origin.forward);
    }

    private bool IsInteractorBusy()
    {
        if (_rightInteractor == null) return false;
        if (_rightInteractor.hasSelection) return true;
        return _rightInteractor.TryGetCurrentUIRaycastResult(out var ui) && ui.gameObject != null;
    }

    private void LateUpdate()
    {
        if (!LocalVR || _camera == null || _rightHand == null) return;

        // 1. Spawn / toggle card with Right B
        if (_spawnPending)
        {
            _spawnPending = false;
            HandleSpawnOrToggle();
        }

        if (!IsCardOpen)
        {
            VRCardActive = false;
            if (_activeLocalInstance == this) _activeLocalInstance = null;
            _cycleDeltaPending = 0;
            return;
        }
        VRCardActive = true;
        _activeLocalInstance = this;

        // 2. Auto-close if target despawned or VR player walked away
        if (_pinMode)
        {
            AttachPinReplyListener();
            if (!SyncActivePinState() || ShouldAutoClose())
            {
                CloseCard();
                return;
            }
            if (_pinCommitWaiting && Time.unscaledTimeAsDouble > _pinCommitDeadline)
            {
                _pinCommitWaiting = false;
                ClearPinPreview();
                SetPinVisualHidden(false);
                SetPinNotice("Spawn timed out.");
            }
        }
        else if ((!_cccColorMode && (_target == null || !_target.IsSpawned)) || ShouldAutoClose())
        {
            CloseCard();
            return;
        }

        // 3. Cycle between the 12 showcase iterations via Right/Left Trigger (furniture mode only)
        if (_cycleDeltaPending != 0 && !_pulling)
        {
            int delta = _cycleDeltaPending;
            _cycleDeltaPending = 0;
            if (!_cccColorMode && !_pinMode && !IsInteractorBusy())
            {
                int next = ((int)_iteration + delta + IterationCount) % IterationCount;
                _iteration = (ShowcaseIteration)next;
                ApplyCurrentIterationLayout(smoothReturnIfReceded: true);
                SoundEffectsManager.PlayCardToggle(delta > 0);
            }
        }

        // 4. Smoothly glide card back/forward when transitioning between continuous & discrete tears
        UpdateCardGlide();
        RefreshLiveSpawnPoseIfTweaked();
        if (!_cccColorMode && !_pinMode) RefreshOptimisticCommits();

        // 5. Active pull loop
        if (_pulling)
        {
            if (!_gripHeld)
            {
                EndPull(commit: true);
                return;
            }
            if (_cccColorMode) UpdateCCCActivePull();
            else if (_pinMode)
            {
                if (_pinPrefabs.Count == 0) UpdatePinCategoryPull();
                else UpdatePinActivePull();
            }
            else UpdateActivePull();
            return;
        }

        // 6. Idle visual refresh
        if (_cccColorMode) UpdateCCCIdleVisuals();
        else if (_pinMode) UpdatePinIdleVisuals();
        else UpdateIdleVisuals();

        // 7. Immediate Grip pickup check (NetworkGrabbable yields when hand/ray targets a teardrop)
        if (_gripPressPending)
        {
            _gripPressPending = false;
            TryBeginPull();
        }
    }

    private void RefreshOptimisticCommits()
    {
        bool expired = Time.unscaledTimeAsDouble > _optDeadline;
        if (_optFinish.HasValue && (_target.CurrentFinish == _optFinish.Value || expired)) _optFinish = null;
        if (_optTint.HasValue && (_target.CurrentTint == _optTint.Value || expired)) _optTint = null;
        if (!string.IsNullOrEmpty(_optModelName) && (_target.CurrentModelName == _optModelName || expired)) _optModelName = null;
        if (_optSize.HasValue && (Mathf.Abs(_target.CurrentSize - _optSize.Value) < 0.01f || expired)) _optSize = null;
    }

    private int DisplayedFinish() => _optFinish ?? _target.CurrentFinish;
    private int DisplayedTint() => _optTint ?? _target.CurrentTint;
    private string DisplayedModelName() => !string.IsNullOrEmpty(_optModelName) ? _optModelName : _target.CurrentModelName;
    private float DisplayedSize() => _optSize ?? _target.CurrentSize;

    private bool ShouldAutoClose()
    {
        Vector3 headPos = _camera.transform.position;
        if (_pinMode)
        {
            if (SharedScenePins.Instance != null && SharedScenePins.Instance.TryGetPin(_targetPinId, out var pin) &&
                Vector3.Distance(headPos, pin.Position) > _autoCloseTargetDistance)
            {
                return true;
            }
        }
        else if (!_cccColorMode && _target != null && Vector3.Distance(headPos, _target.transform.position) > _autoCloseTargetDistance)
        {
            return true;
        }
        float closest = Vector3.Distance(headPos, _cardSpawnPos);
        for (int i = 0; i < _activeSlotCount; i++)
        {
            closest = Mathf.Min(closest, Vector3.Distance(headPos, _slots[i].TeardropTransform.position));
        }
        return closest > _autoCloseCardDistance;
    }

    public void DismissCardForExternalTool()
    {
        _spawnPending = false;
        _cycleDeltaPending = 0;
        if (IsCardOpen || VRCardActive || _pulling)
        {
            CloseCard();
        }
    }

    private void HandleSpawnOrToggle()
    {
        if (_pulling) EndPull(commit: false);
        if (IsInteractorBusy()) return;

        if (_scenePinTool == null) _scenePinTool = GetComponent<ScenePinTool>();
        if (_scenePinTool != null && _scenePinTool.IsPlacing)
        {
            _scenePinTool.CancelPlacementFromExternalTool();
        }

        Ray ray = CurrentControllerRay();
        if (Physics.Raycast(ray, out var hit, _selectRange, ~0, QueryTriggerInteraction.Ignore))
        {
            var pinTarget = hit.collider.GetComponentInParent<ScenePinTarget>();
            if (pinTarget != null && SharedScenePins.Instance != null && SharedScenePins.Instance.IsSpawned)
            {
                if (IsCardOpen && _pinMode && _targetPinId == pinTarget.PinId)
                {
                    CloseCard();
                    return;
                }

                OpenPinCard(pinTarget, ray);
                return;
            }

            var customizer = hit.collider.GetComponentInParent<NetworkFurnitureCustomizer>();
            if (customizer != null && customizer.IsSpawned)
            {
                var grabbable = customizer.GetComponent<NetworkGrabbable>();
                if (grabbable != null && grabbable.IsHeld) return;

                if (IsCardOpen && !_cccColorMode && !_pinMode && _target == customizer)
                {
                    CloseCard();
                    return;
                }

                OpenCard(customizer, ray);
                return;
            }
        }

        // Not aiming at pin or furniture: close if a card is already open, otherwise spawn the standalone CCC color card!
        if (IsCardOpen) CloseCard();
        else OpenCCCColorCard(ray);
    }

    private void OpenPinCard(ScenePinTarget pinTarget, Ray aimRay)
    {
        if (_target != null) _target.ClearLocalCompositePreview();
        ClearPinPreview();
        SetPinVisualHidden(false);

        _target = null;
        _cccColorMode = false;
        _pinMode = true;
        _targetPinId = pinTarget.PinId;
        _pinRevision = uint.MaxValue;
        _pinCommitWaiting = false;
        _pinStatusNotice = string.Empty;
        _pinStatusNoticeUntil = 0;
        _pulling = false;
        _activeSlotIndex = -1;
        _cancelArmed = false;
        _gripPressPending = false;
        _cardReceded = false;
        _cardGliding = false;
        _recededEvalOffset = 0f;

        Vector3 toHead = _camera.transform.position - pinTarget.Record.Position;
        toHead.y = 0f;
        _pinBaseYaw = toHead.sqrMagnitude > 0.001f ? Quaternion.LookRotation(toHead.normalized, Vector3.up).eulerAngles.y : 0f;

        EnsureWidgetBuilt();
        EnsureLengthPoolSize(SharedScenePins.MaxPinPrefabs);
        EnsureArcPools();
        PositionCardInFrontOfHead(aimRay);

        _activeSlotCount = 1;
        _cardBodyFilter.sharedMesh = FurnitureHandleMeshes.BusinessCardMesh;
        _miniDisplayRoot.localPosition = new Vector3(-0.058f, 0f, 0f);

        for (int i = 0; i < _slots.Count; i++)
        {
            var slot = _slots[i];
            bool active = i == 0;
            slot.PadObject.SetActive(active);
            slot.TeardropTransform.gameObject.SetActive(active);
            slot.IsSuspended = false;
            if (!active) continue;

            slot.Spec = CreatePinSlotSpec(hasPrefabs: false);
            slot.PadObject.transform.localPosition = new Vector3(slot.Spec.CardXY.x, slot.Spec.CardXY.y, -0.0052f);
            slot.AnchorTransform.localPosition = new Vector3(slot.Spec.CardXY.x, slot.Spec.CardXY.y, -0.0082f);
            slot.Handle.Initialize(null, 0);
            ResetSlotTeardropToPad(slot);
        }

        AttachPinReplyListener();
        SyncActivePinState();
        HideAllActivePullVisuals();
        UpdatePinIdleVisuals();
        SoundEffectsManager.PlayPinReclick(pinTarget.Record.Position);
    }

    private static TearSpec CreatePinSlotSpec(bool hasPrefabs)
    {
        if (hasPrefabs)
        {
            return new TearSpec
            {
                ShortTitle = "PIN · DDC",
                CardXY = new Vector2(0.074f, 0f),
                LengthAxis = AxisBinding.DiscretePinPrefab,
                XAxis = AxisBinding.ContinuousSmoothRotation,
                YAxis = AxisBinding.DiscreteFinishY
            };
        }
        return new TearSpec
        {
            ShortTitle = "PIN · CAT",
            CardXY = new Vector2(0.074f, 0f),
            LengthAxis = AxisBinding.DiscretePinCategory,
            XAxis = AxisBinding.None,
            YAxis = AxisBinding.None
        };
    }

    private void OpenCCCColorCard(Ray aimRay)
    {
        if (_target != null) _target.ClearLocalCompositePreview();
        ClearPinPreview();
        SetPinVisualHidden(false);
        _pinMode = false;
        _pinCommitWaiting = false;
        _target = null;
        _cccColorMode = true;
        _pulling = false;
        _activeSlotIndex = -1;
        _cancelArmed = false;
        _gripPressPending = false;
        _cardReceded = false;
        _cardGliding = false;
        _recededEvalOffset = 0f;
        _liveHue = _savedHue;
        _liveSat = _savedSat;
        _liveLum = _savedLum;

        EnsureWidgetBuilt();
        EnsureLengthPoolSize(2);
        EnsureArcPools();

        PositionCardInFrontOfHead(aimRay);

        _activeSlotCount = 1;
        _cardBodyFilter.sharedMesh = FurnitureHandleMeshes.BusinessCardMesh;
        _miniDisplayRoot.localPosition = new Vector3(-0.058f, 0f, 0f);

        for (int i = 0; i < _slots.Count; i++)
        {
            var slot = _slots[i];
            bool active = i == 0;
            slot.PadObject.SetActive(active);
            slot.TeardropTransform.gameObject.SetActive(active);
            slot.IsSuspended = false;
            if (!active) continue;

            slot.Spec = new TearSpec
            {
                ShortTitle = "CCC · HSL",
                CardXY = new Vector2(0.074f, 0f),
                LengthAxis = AxisBinding.ContinuousSize
            };
            slot.PadObject.transform.localPosition = new Vector3(slot.Spec.CardXY.x, slot.Spec.CardXY.y, -0.0052f);
            slot.AnchorTransform.localPosition = new Vector3(slot.Spec.CardXY.x, slot.Spec.CardXY.y, -0.0082f);
            slot.Handle.Initialize(null, 0);
            ResetSlotTeardropToPad(slot);
        }

        HideAllActivePullVisuals();
        UpdateCCCIdleVisuals();
        SoundEffectsManager.PlayStringCardOpen(_cardSpawnPos);
    }

    private void PositionCardInFrontOfHead(Ray aimRay)
    {
        Vector3 headPos = _camera.transform.position;
        Vector3 flatForward = Vector3.ProjectOnPlane(aimRay.direction, Vector3.up);
        if (flatForward.sqrMagnitude < 0.001f) flatForward = Vector3.ProjectOnPlane(_camera.transform.forward, Vector3.up);
        if (flatForward.sqrMagnitude < 0.001f) flatForward = Vector3.forward;
        flatForward.Normalize();

        _cardSpawnHeadPos = headPos;
        _cardSpawnFlatForward = flatForward;
        ApplyCardSpawnPose();

        _widgetRoot.SetActive(true);
        _cardRoot.SetActive(true);
        VRCardActive = true;
        _activeLocalInstance = this;
    }

    private void ApplyCardSpawnPose()
    {
        Vector3 cardPos = _cardSpawnHeadPos + _cardSpawnFlatForward * _spawnForwardDistance + Vector3.down * _spawnHeightBelowHead;
        Quaternion cardRot = ComputeCardSpawnRotation(_cardSpawnHeadPos, _cardSpawnFlatForward, cardPos);

        _cardSpawnPos = cardPos;
        _cardGlideTargetPos = cardPos;
        _cardRoot.transform.SetPositionAndRotation(cardPos, cardRot);

        _appliedSpawnForward = _spawnForwardDistance;
        _appliedSpawnHeight = _spawnHeightBelowHead;
        _appliedSpawnPitchOffset = _spawnPitchAngleOffset;
        _appliedUseFixedPitch = _useFixedSpawnPitch;
        _appliedFixedPitch = _fixedSpawnPitchAngle;
    }

    private Quaternion ComputeCardSpawnRotation(Vector3 headPos, Vector3 flatForward, Vector3 cardPos)
    {
        Quaternion flatYaw = Quaternion.LookRotation(flatForward, Vector3.up);
        if (_useFixedSpawnPitch)
        {
            return flatYaw * Quaternion.Euler(_fixedSpawnPitchAngle, 0f, 0f);
        }

        Vector3 headToCard = cardPos - headPos;
        Quaternion baseRot = headToCard.sqrMagnitude > 0.0001f
            ? Quaternion.LookRotation(headToCard.normalized, Vector3.up)
            : flatYaw;
        return Mathf.Abs(_spawnPitchAngleOffset) > 0.001f
            ? baseRot * Quaternion.Euler(_spawnPitchAngleOffset, 0f, 0f)
            : baseRot;
    }

    private void RefreshLiveSpawnPoseIfTweaked()
    {
        if (_pulling || _cardGliding || _cardReceded || _cardRoot == null) return;
        bool changed = !Mathf.Approximately(_appliedSpawnForward, _spawnForwardDistance)
            || !Mathf.Approximately(_appliedSpawnHeight, _spawnHeightBelowHead)
            || !Mathf.Approximately(_appliedSpawnPitchOffset, _spawnPitchAngleOffset)
            || _appliedUseFixedPitch != _useFixedSpawnPitch
            || !Mathf.Approximately(_appliedFixedPitch, _fixedSpawnPitchAngle);
        if (!changed) return;

        ApplyCardSpawnPose();
        for (int i = 0; i < _activeSlotCount; i++)
        {
            if (!_slots[i].IsSuspended) ResetSlotTeardropToPad(_slots[i]);
        }
    }

    private float ComputeContinuousCardRecede(float initDist)
    {
        float scaled = initDist * Mathf.Max(0f, _continuousCardRecedeMultiplier);
        return Mathf.Clamp(scaled, 0f, Mathf.Max(0f, _continuousCardMaxRecedeDistance));
    }

    private float ComputeDiscreteRegionStep(int optionCount)
    {
        float maxSpanPastDeadzone = Mathf.Max(0.05f, _maxDiscretePullDistance - _deadzone);
        return PullStringEvaluator.ComputeDiscreteStepSize(optionCount, _regionStep, maxSpanPastDeadzone);
    }

    private float ConeMaxTiltAngle => Mathf.Min(_horizontalMaxAngle, _verticalMaxAngle);

    private void OpenCard(NetworkFurnitureCustomizer target, Ray aimRay)
    {
        if (_target != null && _target != target) _target.ClearLocalCompositePreview();
        ClearPinPreview();
        SetPinVisualHidden(false);
        _pinMode = false;
        _pinCommitWaiting = false;

        _cccColorMode = false;
        _target = target;
        _optFinish = null;
        _optTint = null;
        _optModelName = null;
        _optSize = null;
        _pulling = false;
        _activeSlotIndex = -1;
        _cancelArmed = false;
        _gripPressPending = false;
        _cardReceded = false;
        _cardGliding = false;
        _recededEvalOffset = 0f;

        EnsureWidgetBuilt();
        PositionCardInFrontOfHead(aimRay);

        ApplyCurrentIterationLayout(smoothReturnIfReceded: false);
        SoundEffectsManager.PlayStringCardOpen(_cardSpawnPos);
    }

    private void CloseCard()
    {
        if (IsCardOpen) SoundEffectsManager.PlayStringCardClose(_cardSpawnPos);
        if (_pulling) EndPull(commit: false);
        if (_target != null) _target.ClearLocalCompositePreview();
        ClearPinPreview();
        SetPinVisualHidden(false);
        DetachPinReplyListener();
        _target = null;
        _cccColorMode = false;
        _pinMode = false;
        _pinCommitWaiting = false;
        _pinPrefabs.Clear();
        _pinLiveEntry = null;
        _pinStatusNotice = string.Empty;
        _activeSlotIndex = -1;
        _optFinish = null;
        _optTint = null;
        _optModelName = null;
        _optSize = null;
        _gripPressPending = false;
        _cardReceded = false;
        _cardGliding = false;
        _recededEvalOffset = 0f;
        VRCardActive = false;
        if (_activeLocalInstance == this) _activeLocalInstance = null;
        RestoreRightInteractor();
        if (_widgetRoot != null) _widgetRoot.SetActive(false);
    }

    // -------------------------------------------------------------------------
    // 12-ITERATION SHOWCASE CONFIGURATION
    // -------------------------------------------------------------------------

    private void ApplyCurrentIterationLayout(bool smoothReturnIfReceded)
    {
        if (_target == null) return;
        RefreshOptionCaches();
        EnsureLengthPoolSize(Mathf.Max(6, _linearModels.Count));
        EnsureArcPools();

        CardLayoutKind layout;
        int slotCount;
        GetIterationDefinition(_iteration, out layout, out slotCount, out TearSpec s0, out TearSpec s1, out TearSpec s2, out TearSpec s3);
        _activeSlotCount = slotCount;

        _cardBodyFilter.sharedMesh = layout == CardLayoutKind.Dual ? FurnitureHandleMeshes.DualCardMesh
            : layout == CardLayoutKind.Plus ? FurnitureHandleMeshes.PlusCardMesh
            : FurnitureHandleMeshes.BusinessCardMesh;

        float displayX = layout == CardLayoutKind.Standard ? -0.058f : 0f;
        _miniDisplayRoot.localPosition = new Vector3(displayX, 0f, 0f);

        if (_cardReceded)
        {
            _recededEvalOffset = 0f;
            if (smoothReturnIfReceded) StartCardGlide(_cardSpawnPos, recededAfter: false);
            else { _cardRoot.transform.position = _cardSpawnPos; _cardReceded = false; _cardGliding = false; }
        }

        TearSpec[] specs = { s0, s1, s2, s3 };
        for (int i = 0; i < _slots.Count; i++)
        {
            var slot = _slots[i];
            bool active = i < slotCount;
            slot.PadObject.SetActive(active);
            slot.TeardropTransform.gameObject.SetActive(active);
            slot.IsSuspended = false;
            if (!active) continue;

            slot.Spec = specs[i];
            slot.PadObject.transform.localPosition = new Vector3(slot.Spec.CardXY.x, slot.Spec.CardXY.y, -0.0052f);
            slot.AnchorTransform.localPosition = new Vector3(slot.Spec.CardXY.x, slot.Spec.CardXY.y, -0.0082f);
            slot.Handle.Initialize(_target, i);
            ResetSlotTeardropToPad(slot);
        }

        HideAllActivePullVisuals();
        UpdateIdleVisuals();
    }

    private static void GetIterationDefinition(
        ShowcaseIteration iter,
        out CardLayoutKind layout,
        out int count,
        out TearSpec s0, out TearSpec s1, out TearSpec s2, out TearSpec s3)
    {
        s0 = s1 = s2 = s3 = default;
        Vector2 stdRight = new Vector2(0.074f, 0f);

        switch (iter)
        {
            case ShowcaseIteration.D:
                layout = CardLayoutKind.Standard; count = 1;
                s0 = new TearSpec { ShortTitle = "D · FINISH", CardXY = stdRight, LengthAxis = AxisBinding.DiscreteFinish };
                break;
            case ShowcaseIteration.C:
                layout = CardLayoutKind.Standard; count = 1;
                s0 = new TearSpec { ShortTitle = "C · SIZE", CardXY = stdRight, LengthAxis = AxisBinding.ContinuousSize };
                break;
            case ShowcaseIteration.DDD_Prototype1:
                layout = CardLayoutKind.Standard; count = 1;
                s0 = new TearSpec { ShortTitle = "DDD · P1", CardXY = stdRight, LengthAxis = AxisBinding.DiscreteFinish, XAxis = AxisBinding.DiscreteModel, YAxis = AxisBinding.DiscreteSnapRotation };
                break;
            case ShowcaseIteration.DDD_Prototype2:
                layout = CardLayoutKind.Standard; count = 1;
                s0 = new TearSpec { ShortTitle = "DDD · P2", CardXY = stdRight, LengthAxis = AxisBinding.DiscreteFinish, XAxis = AxisBinding.DiscreteModel, YAxis = AxisBinding.DiscreteSnapRotation };
                break;
            case ShowcaseIteration.DD:
                layout = CardLayoutKind.Standard; count = 1;
                s0 = new TearSpec { ShortTitle = "DD", CardXY = stdRight, LengthAxis = AxisBinding.DiscreteFinish, XAxis = AxisBinding.DiscreteModel };
                break;
            case ShowcaseIteration.DD2:
                layout = CardLayoutKind.Standard; count = 1;
                s0 = new TearSpec { ShortTitle = "DD2 · CONE", CardXY = stdRight, LengthAxis = AxisBinding.DiscreteFinish, XAxis = AxisBinding.DiscreteModelCone };
                break;
            case ShowcaseIteration.DC:
                layout = CardLayoutKind.Standard; count = 1;
                s0 = new TearSpec { ShortTitle = "DC", CardXY = stdRight, LengthAxis = AxisBinding.DiscreteFinish, XAxis = AxisBinding.ContinuousSmoothRotation };
                break;
            case ShowcaseIteration.CDD:
                layout = CardLayoutKind.Standard; count = 1;
                s0 = new TearSpec { ShortTitle = "CDD", CardXY = stdRight, LengthAxis = AxisBinding.ContinuousSize, XAxis = AxisBinding.DiscreteModel, YAxis = AxisBinding.DiscreteSnapRotation };
                break;
            case ShowcaseIteration.CD:
                layout = CardLayoutKind.Standard; count = 1;
                s0 = new TearSpec { ShortTitle = "CD", CardXY = stdRight, LengthAxis = AxisBinding.ContinuousSize, XAxis = AxisBinding.DiscreteTint };
                break;
            case ShowcaseIteration.CD2:
                layout = CardLayoutKind.Standard; count = 1;
                s0 = new TearSpec { ShortTitle = "CD2 · CONE", CardXY = stdRight, LengthAxis = AxisBinding.ContinuousSize, XAxis = AxisBinding.DiscreteTintCone };
                break;
            case ShowcaseIteration.Dual_DDD_CD:
                layout = CardLayoutKind.Dual; count = 2;
                s0 = new TearSpec { ShortTitle = "DDD", CardXY = new Vector2(-0.148f, 0f), LengthAxis = AxisBinding.DiscreteFinish, XAxis = AxisBinding.DiscreteModel, YAxis = AxisBinding.DiscreteSnapRotation };
                s1 = new TearSpec { ShortTitle = "CD", CardXY = new Vector2(0.148f, 0f), LengthAxis = AxisBinding.ContinuousSize, XAxis = AxisBinding.DiscreteTint };
                break;
            default: // Plus_3D_C
                layout = CardLayoutKind.Plus; count = 4;
                s0 = new TearSpec { ShortTitle = "FINISH", CardXY = new Vector2(0f, 0.118f), LengthAxis = AxisBinding.DiscreteFinish };
                s1 = new TearSpec { ShortTitle = "MODEL", CardXY = new Vector2(0.138f, 0f), LengthAxis = AxisBinding.DiscreteModel };
                s2 = new TearSpec { ShortTitle = "ROTATE", CardXY = new Vector2(0f, -0.118f), LengthAxis = AxisBinding.DiscreteSnapRotation };
                s3 = new TearSpec { ShortTitle = "SIZE", CardXY = new Vector2(-0.138f, 0f), LengthAxis = AxisBinding.ContinuousSize };
                break;
        }
    }

    private string IterationHeaderText()
    {
        int num = (int)_iteration + 1;
        switch (_iteration)
        {
            case ShowcaseIteration.D: return num + "/12 D";
            case ShowcaseIteration.C: return num + "/12 C";
            case ShowcaseIteration.DDD_Prototype1: return num + "/12 DDD P1";
            case ShowcaseIteration.DDD_Prototype2: return num + "/12 DDD P2";
            case ShowcaseIteration.DD: return num + "/12 DD";
            case ShowcaseIteration.DD2: return num + "/12 DD2";
            case ShowcaseIteration.DC: return num + "/12 DC";
            case ShowcaseIteration.CDD: return num + "/12 CDD";
            case ShowcaseIteration.CD: return num + "/12 CD";
            case ShowcaseIteration.CD2: return num + "/12 CD2";
            case ShowcaseIteration.Dual_DDD_CD: return num + "/12 DUAL";
            default: return num + "/12 PLUS";
        }
    }

    private void RefreshOptionCaches()
    {
        _leftModels.Clear();
        _rightModels.Clear();
        _linearModels.Clear();
        _coneModels.Clear();
        _leftTints.Clear();
        _rightTints.Clear();
        _coneTints.Clear();
        if (_target == null) return;

        _target.GetCategoryModelWindow(Mathf.Max(1, _maxModelsPerSide), _leftModels, _rightModels, out var currentEntry);
        if (currentEntry != null) _linearModels.Add(currentEntry);
        for (int i = 0; i < _rightModels.Count && _linearModels.Count < 5; i++) _linearModels.Add(_rightModels[i]);
        for (int i = 0; i < _leftModels.Count && _linearModels.Count < 5; i++) _linearModels.Add(_leftModels[i]);

        for (int i = 0; i < _rightModels.Count && _coneModels.Count < 5; i++) _coneModels.Add(_rightModels[i]);
        for (int i = 0; i < _leftModels.Count && _coneModels.Count < 5; i++) _coneModels.Add(_leftModels[i]);

        _target.GetTintWindow(3, _leftTints, _rightTints);
        int curTint = _target.CurrentTint;
        for (int s = 1; s < NetworkFurnitureCustomizer.TintNames.Length; s++)
        {
            _coneTints.Add((curTint + s) % NetworkFurnitureCustomizer.TintNames.Length);
        }
    }

    // -------------------------------------------------------------------------
    // GRAB, GLIDE & SINGLE-PULL DISPATCH
    // -------------------------------------------------------------------------

    private bool TryFindTargetTearSlot(out int pickedSlot)
    {
        pickedSlot = -1;
        if (!IsCardOpen || _rightHand == null) return false;
        if (_pinMode && (_pinCommitWaiting || (_pinPrefabs.Count == 0 && _pinCategories.Count == 0))) return false;

        float bestDist = _directGrabRadius;
        for (int i = 0; i < _activeSlotCount; i++)
        {
            var slot = _slots[i];
            if (slot.TeardropTransform == null || !slot.TeardropTransform.gameObject.activeInHierarchy) continue;
            if (!PullStringEvaluator.IsHandWithinTearProximity(
                _rightHand.position,
                slot.TeardropTransform.position,
                slot.TeardropTransform.forward,
                FurnitureHandleMeshes.TeardropLength,
                bestDist))
            {
                continue;
            }
            Vector3 center = slot.TeardropTransform.position + slot.TeardropTransform.forward * (FurnitureHandleMeshes.TeardropLength * 0.55f);
            float d = Mathf.Min(Vector3.Distance(_rightHand.position, center), Vector3.Distance(_rightHand.position, slot.TeardropTransform.position));
            if (d <= bestDist)
            {
                bestDist = d;
                pickedSlot = i;
            }
        }

        if (pickedSlot < 0)
        {
            Ray ray = CurrentControllerRay();
            if (Physics.Raycast(ray, out var hit, _rayGrabDistance, ~0, QueryTriggerInteraction.Collide))
            {
                var handle = hit.collider.GetComponent<FurnitureControlHandle>();
                if (handle != null && handle.SlotIndex >= 0 && handle.SlotIndex < _activeSlotCount &&
                    handle.gameObject == _slots[handle.SlotIndex].TeardropTransform.gameObject)
                {
                    pickedSlot = handle.SlotIndex;
                }
            }
        }

        return pickedSlot >= 0;
    }

    private void TryBeginPull()
    {
        if (!IsCardOpen || IsInteractorBusy()) return;
        if (!TryFindTargetTearSlot(out int pickedSlot)) return;

        if (!_cccColorMode && !_pinMode)
        {
            RefreshOptionCaches();
            EnsureLengthPoolSize(Mathf.Max(6, _linearModels.Count));
        }
        else if (_pinMode)
        {
            int neededPool = Mathf.Max(SharedScenePins.MaxPinPrefabs, Mathf.Max(_pinPrefabs.Count, _pinCategories.Count + 1));
            EnsureLengthPoolSize(neededPool);
        }
        EnsureArcPools();

        _pulling = true;
        _activeSlotIndex = pickedSlot;
        _cancelArmed = false;
        _sizeBlocked = _modelBlocked = _rotationBlocked = false;

        var activeSlot = _slots[_activeSlotIndex];
        _grabInitialHandRot = _rightHand.rotation;
        _grabOffset = Quaternion.Inverse(_rightHand.rotation) * (activeSlot.TeardropTransform.position - _rightHand.position);
        ResetPullSfxState();
        SoundEffectsManager.PlayStringGrab(activeSlot.TeardropTransform.position);

        if (_rightInteractor != null && !_rightSuppressed)
        {
            _rightWasEnabled = _rightInteractor.enabled;
            _rightSuppressed = true;
            _rightInteractor.enabled = false;
        }

        Vector3 cardOutward = -_cardRoot.transform.forward;
        if (_cccColorMode)
        {
            _preGrabSat = _savedSat;
            _liveHue = _savedHue;
            _liveSat = _savedSat;
            _liveLum = _savedLum;
            float xLim = Mathf.Clamp(_horizontalMaxAngle, 15f, 90f);
            float yLim = Mathf.Clamp(_verticalMaxAngle, 15f, 90f);
            _lastXContinuousEval = new ContinuousAngleEvaluation
            {
                AngleDegrees = Mathf.Lerp(90f - xLim, 90f + xLim, Mathf.Clamp01(_savedHue / 360f)),
                IsCenterKeep = false,
                Value = _savedHue
            };
            _lastYCccEval = new ContinuousAngleEvaluation
            {
                AngleDegrees = Mathf.Lerp(90f - yLim, 90f + yLim, Mathf.Clamp01(_savedLum)),
                IsCenterKeep = false,
                Value = _savedLum
            };
            if (!_cardReceded)
            {
                float initDist = PullStringEvaluator.ValueToDistance(_preGrabSat, _minContinuousPullDistance, _maxContinuousPullDistance, 0f, 1f);
                float recedeDist = ComputeContinuousCardRecede(initDist);
                _recededEvalOffset = PullStringEvaluator.ComputeRecededEvalOffset(initDist, recedeDist);
                Vector3 recedeOffset = _cardRoot.transform.forward * recedeDist;
                StartCardGlide(_cardSpawnPos + recedeOffset, recededAfter: recedeDist > 0.002f);
                Vector3 spawnAnchorWorld = _cardRoot.transform.TransformPoint(activeSlot.AnchorTransform.localPosition);
                _activeAnchorTargetWorld = spawnAnchorWorld + _cardRoot.transform.forward * initDist;
                _preGrabDir = cardOutward;
            }
            else
            {
                Vector3 visualAnchorTarget = _cardGlideTargetPos + (_cardRoot.transform.rotation * activeSlot.AnchorTransform.localPosition);
                _activeAnchorTargetWorld = visualAnchorTarget + _cardRoot.transform.forward * _recededEvalOffset;
                Vector3 toTear = activeSlot.TeardropTransform.position - _activeAnchorTargetWorld;
                _preGrabDir = toTear.sqrMagnitude > 0.0004f ? toTear.normalized : cardOutward;
            }
            UpdateCCCActivePull();
            return;
        }

        if (_pinMode)
        {
            if (_cardReceded)
            {
                _recededEvalOffset = 0f;
                for (int i = 0; i < _activeSlotCount; i++) _slots[i].IsSuspended = false;
                StartCardGlide(_cardSpawnPos, recededAfter: false);
            }
            _activeAnchorTargetWorld = _cardGlideTargetPos + (_cardRoot.transform.rotation * activeSlot.AnchorTransform.localPosition);
            if (_pinPrefabs.Count == 0) UpdatePinCategoryPull();
            else UpdatePinActivePull();
            return;
        }

        for (int i = 0; i < _activeSlotCount; i++)
        {
            if (i != _activeSlotIndex) SetRendererColor(_slots[i].TeardropRenderer, TeardropDimColor);
        }
        if (activeSlot.Spec.IsContinuousLength)
        {
            _preGrabSize = DisplayedSize();
            _liveAppliedSize = _preGrabSize;

            if (!_cardReceded)
            {
                float initDist = PullStringEvaluator.ValueToDistance(
                    _preGrabSize, _minContinuousPullDistance, _maxContinuousPullDistance,
                    NetworkFurnitureCustomizer.MinSize, NetworkFurnitureCustomizer.MaxSize);
                float recedeDist = ComputeContinuousCardRecede(initDist);
                _recededEvalOffset = PullStringEvaluator.ComputeRecededEvalOffset(initDist, recedeDist);
                Vector3 recedeOffset = _cardRoot.transform.forward * recedeDist;
                StartCardGlide(_cardSpawnPos + recedeOffset, recededAfter: recedeDist > 0.002f);
                Vector3 spawnAnchorWorld = _cardRoot.transform.TransformPoint(activeSlot.AnchorTransform.localPosition);
                _activeAnchorTargetWorld = spawnAnchorWorld + _cardRoot.transform.forward * initDist;
                _preGrabDir = cardOutward;
            }
            else
            {
                Vector3 visualAnchorTarget = _cardGlideTargetPos + (_cardRoot.transform.rotation * activeSlot.AnchorTransform.localPosition);
                _activeAnchorTargetWorld = visualAnchorTarget + _cardRoot.transform.forward * _recededEvalOffset;
                Vector3 toTear = activeSlot.TeardropTransform.position - _activeAnchorTargetWorld;
                _preGrabDir = toTear.sqrMagnitude > 0.0004f ? toTear.normalized : cardOutward;
            }
        }
        else
        {
            if (_cardReceded)
            {
                _recededEvalOffset = 0f;
                for (int i = 0; i < _activeSlotCount; i++) _slots[i].IsSuspended = false;
                StartCardGlide(_cardSpawnPos, recededAfter: false);
            }
            _activeAnchorTargetWorld = _cardGlideTargetPos + (_cardRoot.transform.rotation * activeSlot.AnchorTransform.localPosition);
        }

        UpdateActivePull();
    }

    private void StartCardGlide(Vector3 targetWorldPos, bool recededAfter)
    {
        _cardGlideStartPos = _cardRoot.transform.position;
        _cardGlideTargetPos = targetWorldPos;
        _cardGlideElapsed = 0f;
        _cardGliding = Vector3.Distance(_cardGlideStartPos, _cardGlideTargetPos) > 0.002f;
        if (!_cardGliding) _cardRoot.transform.position = targetWorldPos;
        _cardReceded = recededAfter;
    }

    private void UpdateCardGlide()
    {
        if (!_cardGliding || _cardRoot == null) return;
        _cardGlideElapsed += Time.unscaledDeltaTime;
        float t = _cardGlideDuration > 0.001f ? Mathf.Clamp01(_cardGlideElapsed / _cardGlideDuration) : 1f;
        float eased = t * t * (3f - 2f * t);
        _cardRoot.transform.position = Vector3.Lerp(_cardGlideStartPos, _cardGlideTargetPos, eased);
        if (t >= 1f) _cardGliding = false;

        for (int i = 0; i < _activeSlotCount; i++)
        {
            if (i == _activeSlotIndex && _pulling) continue;
            if (!_slots[i].IsSuspended) ResetSlotTeardropToPad(_slots[i]);
        }
    }

    // -------------------------------------------------------------------------
    // UNIFIED ACTIVE PULL EVALUATION & RENDERING (ALL 12 ITERATIONS)
    // -------------------------------------------------------------------------

    private void UpdateActivePull()
    {
        var slot = _slots[_activeSlotIndex];
        var spec = slot.Spec;
        Vector3 cardRight = _cardRoot.transform.right;
        Vector3 cardUp = _cardRoot.transform.up;
        Vector3 cardOutward = -_cardRoot.transform.forward;
        Vector3 visualAnchor = slot.AnchorTransform.position;
        Vector3 evalAnchor = _activeAnchorTargetWorld;
        Vector3 handTargetPos = _rightHand.position + _rightHand.rotation * _grabOffset;

        _cancelArmed = PullStringEvaluator.EvaluatePalmCancel(
            _grabInitialHandRot, _rightHand.rotation,
            _rightHand.position, _camera.transform.position,
            _cancelArmed, _cancelSupinationAngle, _cancelExitSupinationAngle);

        _liveFinish = null;
        _liveTint = null;
        _liveModelEntry = null;
        _liveYawDelta = 0f;
        _liveSnapYaw = true;
        float? requestedSize = null;

        bool lengthSelecting = false;
        bool isInvalid = false;

        // --- A. Evaluate Length Axis ---
        float activeDiscreteStep = _regionStep;
        if (spec.IsContinuousLength)
        {
            _lastContinuousLenEval = PullStringEvaluator.EvaluateContinuousPull(
                evalAnchor, cardOutward, handTargetPos,
                _minContinuousPullDistance, _maxContinuousPullDistance,
                NetworkFurnitureCustomizer.MinSize, NetworkFurnitureCustomizer.MaxSize);
            requestedSize = _lastContinuousLenEval.Value;
            lengthSelecting = true;
        }
        else
        {
            int lenOptions = LengthOptionCount(spec.LengthAxis);
            activeDiscreteStep = ComputeDiscreteRegionStep(lenOptions);
            _lastDiscreteLenEval = PullStringEvaluator.EvaluateDiscretePull(
                evalAnchor, cardOutward, handTargetPos,
                _deadzone, activeDiscreteStep, lenOptions, _invalidPushThreshold);
            isInvalid = _lastDiscreteLenEval.State == PullStringState.Invalid;
            lengthSelecting = _lastDiscreteLenEval.State == PullStringState.Selecting;

            if (lengthSelecting && _lastDiscreteLenEval.ActiveRegion >= 0)
            {
                ApplyDiscreteLengthBinding(spec.LengthAxis, _lastDiscreteLenEval.ActiveRegion);
            }
        }

        // --- B. Evaluate X & Y Angular Axes (relative to visualAnchor so angles match drawn arcs 1:1) ---
        Vector3 angleDelta = handTargetPos - visualAnchor;
        float localX = Vector3.Dot(angleDelta, cardRight);
        float localY = Vector3.Dot(angleDelta, cardUp);
        float localOut = Vector3.Dot(angleDelta, cardOutward);
        bool anglesActive = lengthSelecting && !isInvalid && (!spec.IsContinuousLength || localOut >= 0.01f);

        _lastXDiscreteEval = new AngularSliceEvaluation { AngleDegrees = 90f, IsCenterKeep = true, StepOffset = 0 };
        _lastXContinuousEval = new ContinuousAngleEvaluation { AngleDegrees = 90f, IsCenterKeep = true, Value = 0f };
        _lastYDiscreteEval = new AngularSliceEvaluation { AngleDegrees = 90f, IsCenterKeep = true, StepOffset = 0 };

        if (anglesActive)
        {
            Vector3 pullDir3D = angleDelta.sqrMagnitude > 0.0004f ? angleDelta.normalized : cardOutward;
            Vector3 projectedTilt = Vector3.ProjectOnPlane(pullDir3D, cardOutward);
            _coneTiltAxis = projectedTilt.sqrMagnitude > 0.0004f ? projectedTilt.normalized : cardRight;

            EvaluateAngularBinding(spec.XAxis, localX, localOut, pullDir3D, cardOutward, isYAxis: false);
            EvaluateAngularBinding(spec.YAxis, localY, localOut, pullDir3D, cardOutward, isYAxis: true);
        }

        // --- C. Live Preview with Per-Axis GeometryClear Blocking ---
        _sizeBlocked = _modelBlocked = _rotationBlocked = false;
        if (_cancelArmed || isInvalid || !lengthSelecting)
        {
            _target.ClearLocalCompositePreview();
            _liveAppliedSize = _preGrabSize;
        }
        else
        {
            string previewModelId = _liveModelEntry != null ? _liveModelEntry.Id : null;
            _target.TrySetLocalCompositePreview(
                _liveFinish, _liveTint, previewModelId, requestedSize, _liveYawDelta,
                out _liveAppliedSize, out _sizeBlocked, out _modelBlocked, out _rotationBlocked);
        }

        // --- D. Position & Orient Active Teardrop ---
        Vector3 visualTipPos;
        if (isInvalid)
        {
            visualTipPos = visualAnchor - cardOutward * 0.004f;
            slot.TeardropTransform.SetPositionAndRotation(visualTipPos, Quaternion.LookRotation(cardOutward, cardUp));
        }
        else
        {
            visualTipPos = handTargetPos;
            if (spec.IsContinuousLength && Vector3.Dot(visualTipPos - visualAnchor, cardOutward) < 0.01f)
            {
                visualTipPos = visualAnchor + cardOutward * 0.01f;
            }
            Vector3 pullVec = visualTipPos - visualAnchor;
            Vector3 orientDir = pullVec.sqrMagnitude > 0.0004f ? pullVec.normalized : cardOutward;
            slot.TeardropTransform.SetPositionAndRotation(visualTipPos, Quaternion.LookRotation(orientDir, Vector3.up));
        }

        bool lengthRed = _cancelArmed || IsAxisBlocked(spec.LengthAxis);
        Color customCol = PullStringEvaluator.HslToRgb(_savedHue, _savedSat, _savedLum);
        Color activeKnob = _hasCustomCccColor ? customCol : TeardropActiveColor;
        Color idleKnob = _hasCustomCccColor ? Color.Lerp(customCol, new Color(0.55f, 0.58f, 0.62f, 1f), 0.25f) : TeardropDiscreteColor;

        Color dropColor = _cancelArmed ? TeardropCancelColor
            : isInvalid ? TeardropWarningColor
            : (spec.IsContinuousLength && _lastContinuousLenEval.BoundState != PullBoundState.InRange && !lengthRed) ? TeardropBoundColor
            : lengthRed ? TeardropCancelColor
            : lengthSelecting ? activeKnob
            : idleKnob;
        SetRendererColor(slot.TeardropRenderer, dropColor, lengthSelecting || lengthRed ? 0.32f : 0.14f);

        // --- E. Render Main Pull String + Halo (Light -> Knob Color) ---
        Vector3 stringVec = visualTipPos - visualAnchor;
        float stringLen = stringVec.magnitude;
        bool showString = stringLen > 0.005f && !isInvalid;
        SetPullStringVisual(visualAnchor, visualTipPos, stringLen, dropColor, showString);

        // --- F. Length Markers ---
        Vector3 pullDir = showString ? stringVec / stringLen : cardOutward;
        if (spec.IsContinuousLength)
        {
            UpdateLengthContinuousMarkers(
                evalAnchor, visualAnchor, cardOutward, pullDir,
                _lastContinuousLenEval.BoundState, showString, lengthRed,
                "MIN " + NetworkFurnitureCustomizer.MinSize.ToString("0.0") + "x",
                "MAX " + NetworkFurnitureCustomizer.MaxSize.ToString("0.0") + "x");
            UpdateContinuousFloatingLabel(visualAnchor, pullDir, stringLen,
                _lastContinuousLenEval.BoundState, _liveAppliedSize, _cancelArmed, _sizeBlocked, activePull: true);
        }
        else
        {
            if (_continuousLabel != null) _continuousLabel.gameObject.SetActive(false);
            bool showLenMarkers = showString && _lastDiscreteLenEval.ReachedRegionCount > 0;
            UpdateLengthDiscreteMarkers(spec.LengthAxis, visualAnchor, pullDir, stringLen, showLenMarkers,
                _lastDiscreteLenEval.ReachedRegionCount, _lastDiscreteLenEval.ActiveRegion, lengthRed, UseProtractorDisplay,
                stepSizeOverride: activeDiscreteStep);
        }

        // --- G. Radial X & Y Protractor Arcs ---
        bool useProtractor = UseProtractorDisplay;
        float arcRadius = useProtractor ? _fixedArcRadius : Mathf.Clamp(stringLen, _minArcRadius, _maxArcRadius);
        UpdateRadialArcs(spec, visualAnchor, cardRight, cardUp, cardOutward, arcRadius, showString && anglesActive, useProtractor);

        if (!_cancelArmed && !isInvalid && lengthSelecting)
        {
            if (spec.IsContinuousLength)
                CheckContinuousTick(ref _sfxLastContLenBucket, _liveAppliedSize, 0.05f, NetworkFurnitureCustomizer.MinSize, NetworkFurnitureCustomizer.MaxSize, visualTipPos);
            else
                CheckDiscreteTick(ref _sfxLastDiscreteRegion, _lastDiscreteLenEval.ActiveRegion, LengthOptionCount(spec.LengthAxis), visualTipPos);

            if (spec.XAxis == AxisBinding.ContinuousSmoothRotation)
                CheckContinuousTick(ref _sfxLastContXBucket, _lastXContinuousEval.Value, 15f, -180f, 180f, visualTipPos);
            else if (spec.XAxis != AxisBinding.None)
                CheckSignedStepTick(ref _sfxLastXStep, _lastXDiscreteEval.StepOffset, 4, visualTipPos);

            if (spec.YAxis != AxisBinding.None)
                CheckSignedStepTick(ref _sfxLastYStep, _lastYDiscreteEval.StepOffset, 4, visualTipPos);
        }
        CheckPullAlertSfx(_cancelArmed, _sizeBlocked || _modelBlocked || _rotationBlocked, isInvalid,
            spec.IsContinuousLength ? _lastContinuousLenEval.BoundState : PullBoundState.InRange, visualTipPos);

        // --- H. Screen Display ---
        UpdateActiveMiniDisplay(slot, isInvalid, lengthSelecting);
    }

    private int LengthOptionCount(AxisBinding axis)
    {
        switch (axis)
        {
            case AxisBinding.DiscreteFinish: return NetworkFurnitureCustomizer.FinishNames.Length;
            case AxisBinding.DiscreteModel: return _linearModels.Count;
            case AxisBinding.DiscreteSnapRotation: return LengthSnapRotationOptions.Length;
            case AxisBinding.DiscreteTint: return NetworkFurnitureCustomizer.TintNames.Length;
            case AxisBinding.DiscretePinPrefab: return _pinPrefabs.Count;
            case AxisBinding.DiscretePinCategory: return 1 + _pinCategories.Count;
            default: return 0;
        }
    }

    private string LengthOptionLabel(AxisBinding axis, int index)
    {
        switch (axis)
        {
            case AxisBinding.DiscreteFinish:
                return index >= 0 && index < NetworkFurnitureCustomizer.FinishNames.Length ? NetworkFurnitureCustomizer.FinishNames[index] : "";
            case AxisBinding.DiscreteModel:
                return index >= 0 && index < _linearModels.Count ? ShortenLabel(_linearModels[index].DisplayName, 11) : "";
            case AxisBinding.DiscreteSnapRotation:
                return index >= 0 && index < LengthSnapRotationOptions.Length ? FormatRotationStep(LengthSnapRotationOptions[index]) : "";
            case AxisBinding.DiscreteTint:
                return index >= 0 && index < NetworkFurnitureCustomizer.TintNames.Length ? NetworkFurnitureCustomizer.TintNames[index] : "";
            case AxisBinding.DiscretePinPrefab:
                return index >= 0 && index < _pinPrefabs.Count ? ShortenLabel(_pinPrefabs[index].DisplayName, 11) : "";
            case AxisBinding.DiscretePinCategory:
                if (index == 0) return "None";
                int catIdx = index - 1;
                return catIdx >= 0 && catIdx < _pinCategories.Count ? ShortenLabel(FormatCategoryLabel(_pinCategories[catIdx]), 11) : "";
            default: return "";
        }
    }

    private void ApplyDiscreteLengthBinding(AxisBinding axis, int regionIndex)
    {
        switch (axis)
        {
            case AxisBinding.DiscreteFinish:
                _liveFinish = regionIndex;
                break;
            case AxisBinding.DiscreteModel:
                if (regionIndex >= 0 && regionIndex < _linearModels.Count) _liveModelEntry = _linearModels[regionIndex];
                break;
            case AxisBinding.DiscreteSnapRotation:
                if (regionIndex >= 0 && regionIndex < LengthSnapRotationOptions.Length)
                {
                    _liveYawDelta = LengthSnapRotationOptions[regionIndex];
                    _liveSnapYaw = true;
                }
                break;
            case AxisBinding.DiscreteTint:
                _liveTint = regionIndex;
                break;
        }
    }

    private void EvaluateAngularBinding(AxisBinding axis, float localAxisCoord, float localOut, Vector3 pullDir3D, Vector3 cardOutward, bool isYAxis)
    {
        float axisMaxAngle = isYAxis ? _verticalMaxAngle : _horizontalMaxAngle;
        switch (axis)
        {
            case AxisBinding.DiscreteModel:
                {
                    var eval = PullStringEvaluator.EvaluateAxisAngleWithLimit(localAxisCoord, localOut, _leftModels.Count, _rightModels.Count, _angleCenterHalfBand, axisMaxAngle);
                    if (isYAxis) _lastYDiscreteEval = eval; else _lastXDiscreteEval = eval;
                    _liveModelEntry = ResolveModelFromStep(eval.StepOffset);
                    break;
                }
            case AxisBinding.DiscreteModelCone:
                {
                    var eval = PullStringEvaluator.EvaluateConeAngleWithLimit(cardOutward, pullDir3D, _coneModels.Count, _coneCenterDeadzone, ConeMaxTiltAngle);
                    _lastXDiscreteEval = eval;
                    _liveModelEntry = eval.StepOffset > 0 && eval.StepOffset <= _coneModels.Count ? _coneModels[eval.StepOffset - 1] : null;
                    break;
                }
            case AxisBinding.DiscreteTint:
                {
                    var eval = PullStringEvaluator.EvaluateAxisAngleWithLimit(localAxisCoord, localOut, _leftTints.Count, _rightTints.Count, _angleCenterHalfBand, axisMaxAngle);
                    if (isYAxis) _lastYDiscreteEval = eval; else _lastXDiscreteEval = eval;
                    int tint = ResolveTintFromStep(eval.StepOffset);
                    if (tint >= 0) _liveTint = tint;
                    break;
                }
            case AxisBinding.DiscreteTintCone:
                {
                    var eval = PullStringEvaluator.EvaluateConeAngleWithLimit(cardOutward, pullDir3D, _coneTints.Count, _coneCenterDeadzone, ConeMaxTiltAngle);
                    _lastXDiscreteEval = eval;
                    if (eval.StepOffset > 0 && eval.StepOffset <= _coneTints.Count) _liveTint = _coneTints[eval.StepOffset - 1];
                    break;
                }
            case AxisBinding.DiscreteSnapRotation:
                {
                    var eval = PullStringEvaluator.EvaluateAxisAngleWithLimit(localAxisCoord, localOut, 4, 4, _angleCenterHalfBand, axisMaxAngle);
                    if (isYAxis) _lastYDiscreteEval = eval; else _lastXDiscreteEval = eval;
                    _liveYawDelta = eval.StepOffset * 45f;
                    _liveSnapYaw = true;
                    break;
                }
            case AxisBinding.ContinuousSmoothRotation:
                {
                    _lastXContinuousEval = PullStringEvaluator.EvaluateContinuousAxisAngleWithLimit(localAxisCoord, localOut, -180f, 180f, _continuousAngleCenterHalfBand, axisMaxAngle);
                    _liveYawDelta = _lastXContinuousEval.Value;
                    _liveSnapYaw = false;
                    break;
                }
        }
    }

    private bool IsAxisBlocked(AxisBinding axis)
    {
        switch (axis)
        {
            case AxisBinding.ContinuousSize: return _sizeBlocked;
            case AxisBinding.DiscreteModel:
            case AxisBinding.DiscreteModelCone: return _modelBlocked;
            case AxisBinding.DiscretePinPrefab: return _pinPreviewBlocked;
            case AxisBinding.DiscreteSnapRotation:
            case AxisBinding.ContinuousSmoothRotation: return _rotationBlocked || (_pinMode && _pinPreviewBlocked);
            case AxisBinding.DiscreteFinishY: return _pinMode && _pinPreviewBlocked;
            default: return false;
        }
    }

    private FurnitureCatalog.Entry ResolveModelFromStep(int stepOffset)
    {
        if (stepOffset < 0) { int idx = Mathf.Abs(stepOffset) - 1; return idx >= 0 && idx < _leftModels.Count ? _leftModels[idx] : null; }
        if (stepOffset > 0) { int idx = stepOffset - 1; return idx >= 0 && idx < _rightModels.Count ? _rightModels[idx] : null; }
        return null;
    }

    private int ResolveTintFromStep(int stepOffset)
    {
        if (stepOffset < 0) { int idx = Mathf.Abs(stepOffset) - 1; return idx >= 0 && idx < _leftTints.Count ? _leftTints[idx] : -1; }
        if (stepOffset > 0) { int idx = stepOffset - 1; return idx >= 0 && idx < _rightTints.Count ? _rightTints[idx] : -1; }
        return -1;
    }

    // -------------------------------------------------------------------------
    // RADIAL ARCS & LENGTH MARKERS (PROTOTYPE 1 DOTS vs PROTOTYPE 2 PROTRACTOR)
    // -------------------------------------------------------------------------

    private void UpdateRadialArcs(
        TearSpec spec, Vector3 anchorPos, Vector3 cardRight, Vector3 cardUp, Vector3 cardOutward,
        float radius, bool visible, bool useProtractor)
    {
        if (!visible)
        {
            HideRadialArcs();
            return;
        }

        if (_xArcPointerBead != null) _xArcPointerBead.SetActive(false);
        if (_yArcPointerBead != null) _yArcPointerBead.SetActive(false);

        Vector3 headPos = _camera.transform.position;

        // --- X-Arc ---
        if (spec.XAxis == AxisBinding.None)
        {
            _xArcLine.enabled = false;
            HideArcPool(_xArcSpheres, _xArcTicks, _xArcLabels);
            if (_xContinuousReadout != null) _xContinuousReadout.gameObject.SetActive(false);
        }
        else if (spec.XAxis == AxisBinding.DiscreteModelCone || spec.XAxis == AxisBinding.DiscreteTintCone)
        {
            if (_xContinuousReadout != null) _xContinuousReadout.gameObject.SetActive(false);
            bool xRed = _cancelArmed || IsAxisBlocked(spec.XAxis);
            Color xColor = xRed ? StringRedColor : XArcColor;
            int optionCount = spec.XAxis == AxisBinding.DiscreteModelCone ? _coneModels.Count : _coneTints.Count;
            _xArcLine.enabled = optionCount > 0;
            if (optionCount > 0)
            {
                Vector3 planeAxis = _coneTiltAxis.sqrMagnitude > 0.0004f ? _coneTiltAxis : cardRight;
                Vector3 planePerp = Vector3.Cross(cardOutward, planeAxis);
                if (planePerp.sqrMagnitude < 0.0004f) planePerp = cardUp;
                planePerp.Normalize();

                DrawSemicircleArc(_xArcLine, anchorPos, planeAxis, cardOutward, radius, xColor, ConeMaxTiltAngle);
                UpdateConeArcMarkers(
                    anchorPos, planeAxis, cardOutward, planePerp, radius,
                    optionCount, _lastXDiscreteEval.StepOffset,
                    xColor, xRed, headPos,
                    step => spec.XAxis == AxisBinding.DiscreteModelCone
                        ? ShortenLabel(_coneModels[step - 1].DisplayName, 11)
                        : NetworkFurnitureCustomizer.TintNames[_coneTints[step - 1]]);

                if (_xArcPointerBead != null)
                {
                    Vector3 pointerDir = PullStringEvaluator.DirectionFromAxisAngle(90f + _lastXDiscreteEval.AngleDegrees, planeAxis, cardOutward);
                    _xArcPointerBead.SetActive(true);
                    _xArcPointerBead.transform.position = anchorPos + pointerDir * radius;
                    _xArcPointerBead.transform.localScale = Vector3.one * 1.15f;
                    SetRendererColor(_xArcPointerBeadRenderer, xRed ? StringRedColor : xColor, 0.50f);
                }
            }
            else
            {
                HideArcPool(_xArcSpheres, _xArcTicks, _xArcLabels);
            }
        }
        else if (spec.XAxis == AxisBinding.ContinuousSmoothRotation)
        {
            bool xRed = _cancelArmed || _rotationBlocked || (_pinMode && _pinPreviewBlocked);
            Color xColor = xRed ? StringRedColor : XArcColor;
            _xArcLine.enabled = true;
            DrawSemicircleArc(_xArcLine, anchorPos, cardRight, cardOutward, radius, xColor, _horizontalMaxAngle);
            UpdateContinuousRotationArcMarkers(anchorPos, cardRight, cardOutward, cardUp, radius, xColor, xRed, headPos, _horizontalMaxAngle);
        }
        else
        {
            if (_xContinuousReadout != null) _xContinuousReadout.gameObject.SetActive(false);
            bool xRed = _cancelArmed || IsAxisBlocked(spec.XAxis);
            Color xColor = xRed ? StringRedColor : XArcColor;
            GetAxisCounts(spec.XAxis, out int leftC, out int rightC);
            bool hasOptions = leftC > 0 || rightC > 0;
            _xArcLine.enabled = hasOptions;
            if (hasOptions)
            {
                DrawSemicircleArc(_xArcLine, anchorPos, cardRight, cardOutward, radius, xColor, _horizontalMaxAngle);
                UpdateAxisArcMarkers(
                    anchorPos, cardRight, cardOutward, cardUp, radius,
                    leftC, rightC, _lastXDiscreteEval.StepOffset,
                    _xArcSpheres, _xArcSphereRenderers, _xArcTicks, _xArcLabels,
                    xColor, xRed, useProtractor, headPos,
                    step => AxisStepLabel(spec.XAxis, step),
                    labelRadialExtra: 0.045f, labelPerpOffset: -0.018f,
                    maxHalfAngle: _horizontalMaxAngle);

                if (_xArcPointerBead != null)
                {
                    Vector3 pointerDir = PullStringEvaluator.DirectionFromAxisAngle(_lastXDiscreteEval.AngleDegrees, cardRight, cardOutward);
                    _xArcPointerBead.SetActive(true);
                    _xArcPointerBead.transform.position = anchorPos + pointerDir * radius;
                    _xArcPointerBead.transform.localScale = Vector3.one * 1.15f;
                    SetRendererColor(_xArcPointerBeadRenderer, xRed ? StringRedColor : xColor, 0.50f);
                }
            }
            else
            {
                HideArcPool(_xArcSpheres, _xArcTicks, _xArcLabels);
            }
        }

        // --- Y-Arc ---
        if (spec.YAxis == AxisBinding.None)
        {
            _yArcLine.enabled = false;
            HideArcPool(_yArcSpheres, _yArcTicks, _yArcLabels);
        }
        else
        {
            bool yRed = _cancelArmed || IsAxisBlocked(spec.YAxis);
            Color yColor = yRed ? StringRedColor : YArcColor;
            GetAxisCounts(spec.YAxis, out int leftC, out int rightC);
            _yArcLine.enabled = leftC > 0 || rightC > 0;
            if (_yArcLine.enabled)
            {
                DrawSemicircleArc(_yArcLine, anchorPos, cardUp, cardOutward, radius, yColor, _verticalMaxAngle);
                UpdateAxisArcMarkers(
                    anchorPos, cardUp, cardOutward, cardRight, radius,
                    leftC, rightC, _lastYDiscreteEval.StepOffset,
                    _yArcSpheres, _yArcSphereRenderers, _yArcTicks, _yArcLabels,
                    yColor, yRed, useProtractor, headPos,
                    step => AxisStepLabel(spec.YAxis, step),
                    labelRadialExtra: 0.042f, labelPerpOffset: 0.028f,
                    maxHalfAngle: _verticalMaxAngle);

                if (_yArcPointerBead != null)
                {
                    Vector3 pointerDir = PullStringEvaluator.DirectionFromAxisAngle(_lastYDiscreteEval.AngleDegrees, cardUp, cardOutward);
                    _yArcPointerBead.SetActive(true);
                    _yArcPointerBead.transform.position = anchorPos + pointerDir * radius;
                    _yArcPointerBead.transform.localScale = Vector3.one * 1.15f;
                    SetRendererColor(_yArcPointerBeadRenderer, yRed ? StringRedColor : yColor, 0.50f);
                }
            }
            else
            {
                HideArcPool(_yArcSpheres, _yArcTicks, _yArcLabels);
            }
        }
    }

    private void GetAxisCounts(AxisBinding axis, out int leftCount, out int rightCount)
    {
        switch (axis)
        {
            case AxisBinding.DiscreteModel: leftCount = _leftModels.Count; rightCount = _rightModels.Count; break;
            case AxisBinding.DiscreteTint: leftCount = _leftTints.Count; rightCount = _rightTints.Count; break;
            case AxisBinding.DiscreteSnapRotation: leftCount = 4; rightCount = 4; break;
            case AxisBinding.DiscreteFinishY:
                leftCount = PullStringEvaluator.FinishArcDownCount;
                rightCount = PullStringEvaluator.FinishArcUpCount;
                break;
            default: leftCount = rightCount = 0; break;
        }
    }

    private string AxisStepLabel(AxisBinding axis, int step)
    {
        switch (axis)
        {
            case AxisBinding.DiscreteModel:
                var entry = ResolveModelFromStep(step);
                return entry != null ? ShortenLabel(entry.DisplayName, 11) : "";
            case AxisBinding.DiscreteTint:
                int tint = ResolveTintFromStep(step);
                return tint >= 0 && tint < NetworkFurnitureCustomizer.TintNames.Length ? NetworkFurnitureCustomizer.TintNames[tint] : "";
            case AxisBinding.DiscreteSnapRotation:
                return FormatRotationStep(step * 45f);
            case AxisBinding.DiscreteFinishY:
                {
                    int finishIdx = PullStringEvaluator.ResolveFinishFromYStep(step);
                    return finishIdx >= 0 && finishIdx < NetworkFurnitureCustomizer.FinishNames.Length
                        ? NetworkFurnitureCustomizer.FinishNames[finishIdx]
                        : "";
                }
            default: return "";
        }
    }

    private void UpdateConeArcMarkers(
        Vector3 center, Vector3 planeAxis, Vector3 outwardDir, Vector3 perpDir, float radius,
        int optionCount, int activeStep, Color baseColor, bool isRedState, Vector3 headPos,
        System.Func<int, string> labelForStep)
    {
        float maxTilt = Mathf.Clamp(ConeMaxTiltAngle, 15f, 90f);
        float deadzone = Mathf.Clamp(_coneCenterDeadzone, 2f, Mathf.Max(2f, maxTilt - 2f));
        float sliceWidth = Mathf.Max(1f, maxTilt - deadzone) / optionCount;

        int markerIdx = 0;
        for (int i = 0; i <= optionCount && markerIdx + 1 < _xArcSpheres.Count; i++)
        {
            float tilt = Mathf.Min(maxTilt, deadzone + i * sliceWidth);
            bool isMajor = i == 0 || i == optionCount;
            PlaceArcMarker(_xArcSpheres[markerIdx], _xArcSphereRenderers[markerIdx], _xArcTicks[markerIdx],
                center, planeAxis, outwardDir, radius, 90f + tilt, baseColor, isRedState, useProtractor: true, isMajorEdge: isMajor);
            markerIdx++;
            PlaceArcMarker(_xArcSpheres[markerIdx], _xArcSphereRenderers[markerIdx], _xArcTicks[markerIdx],
                center, planeAxis, outwardDir, radius, 90f - tilt, baseColor, isRedState, useProtractor: true, isMajorEdge: isMajor);
            markerIdx++;
        }
        for (int i = markerIdx; i < _xArcSpheres.Count; i++)
        {
            _xArcSpheres[i].SetActive(false);
            _xArcTicks[i].enabled = false;
        }

        for (int i = 0; i < _xArcLabels.Count; i++)
        {
            if (i < optionCount)
            {
                int step = i + 1;
                var label = _xArcLabels[i];
                float midTilt = PullStringEvaluator.ConeSliceCenterTiltWithLimit(step, optionCount, _coneCenterDeadzone, maxTilt);
                Vector3 dir = PullStringEvaluator.DirectionFromAxisAngle(90f + midTilt, planeAxis, outwardDir);
                Vector3 pos = center + dir * (radius + 0.048f) + perpDir * 0.014f;

                label.gameObject.SetActive(true);
                label.transform.position = pos;
                FaceHead(label.transform, pos, headPos);

                bool isActive = step == activeStep;
                label.text = labelForStep(step);
                label.fontSize = isActive && !isRedState ? 0.185f : 0.15f;
                label.color = isRedState ? new Color(1f, 0.35f, 0.35f, isActive ? 1f : 0.80f)
                    : isActive ? new Color(1f, 0.96f, 0.48f, 1f)
                    : new Color(0.92f, 0.95f, 1f, 0.85f);
                UpdateLabelPill(label, isRedState ? LabelPillRedBg : (isActive ? LabelPillActiveBg : LabelPillNormalBg));
            }
            else
            {
                _xArcLabels[i].gameObject.SetActive(false);
            }
        }
    }

    private void UpdateContinuousRotationArcMarkers(
        Vector3 center, Vector3 axisDir, Vector3 outwardDir, Vector3 perpDir,
        float radius, Color color, bool isRed, Vector3 headPos, float maxHalfAngle = 90f)
    {
        float limit = Mathf.Clamp(maxHalfAngle, 15f, 90f);
        float minEdge = 90f - limit;
        float maxEdge = 90f + limit;
        float safeCenter = Mathf.Clamp(_continuousAngleCenterHalfBand, 2f, Mathf.Max(2f, limit - 2f));
        float lowEdge = 90f - safeCenter;
        float highEdge = 90f + safeCenter;
        float[] angles = { minEdge, (minEdge + lowEdge) * 0.5f, lowEdge, highEdge, (highEdge + maxEdge) * 0.5f, maxEdge };
        bool[] major = { true, false, true, true, false, true };

        for (int i = 0; i < _xArcSpheres.Count; i++)
        {
            _xArcSpheres[i].SetActive(false);
            if (i < angles.Length)
            {
                PlaceArcMarker(_xArcSpheres[i], _xArcSphereRenderers[i], _xArcTicks[i],
                    center, axisDir, outwardDir, radius, angles[i], color, isRed, useProtractor: true, isMajorEdge: major[i]);
            }
            else
            {
                _xArcTicks[i].enabled = false;
            }
        }

        string[] endLabels = { "L 180°", "R 180°" };
        float labelInset = Mathf.Min(8f, limit * 0.12f);
        float[] endAngles = { minEdge + labelInset, maxEdge - labelInset };
        for (int i = 0; i < _xArcLabels.Count; i++)
        {
            if (i < 2)
            {
                var lbl = _xArcLabels[i];
                lbl.gameObject.SetActive(true);
                Vector3 d = PullStringEvaluator.DirectionFromAxisAngle(endAngles[i], axisDir, outwardDir);
                Vector3 pos = center + d * (radius + 0.045f) - perpDir * 0.015f;
                lbl.transform.position = pos;
                FaceHead(lbl.transform, pos, headPos);
                lbl.text = endLabels[i];
                lbl.fontSize = 0.15f;
                lbl.color = isRed ? new Color(1f, 0.35f, 0.35f, 0.85f) : new Color(0.92f, 0.95f, 1f, 0.85f);
                UpdateLabelPill(lbl, isRed ? LabelPillRedBg : LabelPillNormalBg);
            }
            else
            {
                _xArcLabels[i].gameObject.SetActive(false);
            }
        }

        if (_xContinuousReadout != null)
        {
            _xContinuousReadout.gameObject.SetActive(true);
            Vector3 pointerDir = PullStringEvaluator.DirectionFromAxisAngle(_lastXContinuousEval.AngleDegrees, axisDir, outwardDir);
            Vector3 pos = center + pointerDir * (radius + 0.050f) + perpDir * 0.020f;
            _xContinuousReadout.transform.position = pos;
            FaceHead(_xContinuousReadout.transform, pos, headPos);
            _xContinuousReadout.text = isRed && !_cancelArmed
                ? "BLOCKED"
                : FormatRotationStep(_lastXContinuousEval.Value);
            _xContinuousReadout.fontSize = 0.19f;
            _xContinuousReadout.color = isRed ? new Color(1f, 0.35f, 0.35f, 1f) : new Color(1f, 0.96f, 0.48f, 1f);
            UpdateLabelPill(_xContinuousReadout, isRed ? LabelPillRedBg : LabelPillActiveBg);

            if (_xArcPointerBead != null)
            {
                _xArcPointerBead.SetActive(true);
                _xArcPointerBead.transform.position = center + pointerDir * radius;
                _xArcPointerBead.transform.localScale = Vector3.one * 1.15f;
                SetRendererColor(_xArcPointerBeadRenderer, isRed ? StringRedColor : XArcColor, 0.50f);
            }
        }
    }

    private void DrawSemicircleArc(LineRenderer line, Vector3 center, Vector3 axisDir, Vector3 outwardDir, float radius, Color color, float maxHalfAngle = 90f)
    {
        if (line == null) return;
        float limit = Mathf.Clamp(maxHalfAngle, 15f, 90f);
        float minEdge = 90f - limit;
        float maxEdge = 90f + limit;
        line.positionCount = ArcSegments + 1;
        for (int i = 0; i <= ArcSegments; i++)
        {
            float angle = Mathf.Lerp(minEdge, maxEdge, (float)i / ArcSegments);
            Vector3 dir = PullStringEvaluator.DirectionFromAxisAngle(angle, axisDir, outwardDir);
            line.SetPosition(i, center + dir * radius);
        }
        line.widthMultiplier = 0.0038f;
        SetRendererColor(line, color);
    }

    private void UpdateAxisArcMarkers(
        Vector3 center, Vector3 axisDir, Vector3 outwardDir, Vector3 perpDir, float radius,
        int leftCount, int rightCount, int activeStep,
        List<GameObject> spheres, List<MeshRenderer> sphereRenderers, List<LineRenderer> ticks, List<TMPro.TextMeshPro> labels,
        Color baseColor, bool isRedState, bool useProtractor, Vector3 headPos,
        System.Func<int, string> labelForStep,
        float labelRadialExtra, float labelPerpOffset,
        float maxHalfAngle = 90f)
    {
        float limit = Mathf.Clamp(maxHalfAngle, 15f, 90f);
        float minEdge = 90f - limit;
        float maxEdge = 90f + limit;
        float safeCenterHalf = Mathf.Clamp(_angleCenterHalfBand, 2f, Mathf.Max(2f, limit - 2f));
        float lowEdge = 90f - safeCenterHalf;
        float highEdge = 90f + safeCenterHalf;

        int markerIdx = 0;
        if (leftCount > 0)
        {
            float leftStep = Mathf.Max(1f, lowEdge - minEdge) / leftCount;
            int count = useProtractor ? leftCount + 1 : leftCount;
            for (int i = 0; i < count && markerIdx < spheres.Count; i++)
            {
                float boundaryAngle = Mathf.Max(minEdge, lowEdge - i * leftStep);
                bool isMajor = i == 0 || i == leftCount;
                PlaceArcMarker(spheres[markerIdx], sphereRenderers[markerIdx], ticks[markerIdx],
                    center, axisDir, outwardDir, radius, boundaryAngle, baseColor, isRedState, useProtractor, isMajor);
                markerIdx++;
            }
        }
        if (rightCount > 0)
        {
            float rightStep = Mathf.Max(1f, maxEdge - highEdge) / rightCount;
            int count = useProtractor ? rightCount + 1 : rightCount;
            for (int i = 0; i < count && markerIdx < spheres.Count; i++)
            {
                float boundaryAngle = Mathf.Min(maxEdge, highEdge + i * rightStep);
                bool isMajor = i == 0 || i == rightCount;
                PlaceArcMarker(spheres[markerIdx], sphereRenderers[markerIdx], ticks[markerIdx],
                    center, axisDir, outwardDir, radius, boundaryAngle, baseColor, isRedState, useProtractor, isMajor);
                markerIdx++;
            }
        }
        for (int i = markerIdx; i < spheres.Count; i++)
        {
            spheres[i].SetActive(false);
            ticks[i].enabled = false;
        }

        int labelIdx = 0;
        for (int step = -leftCount; step <= rightCount; step++)
        {
            if (step == 0) continue;
            if (labelIdx >= labels.Count) break;

            var label = labels[labelIdx++];
            float midAngle = PullStringEvaluator.SliceCenterAngleWithLimit(step, leftCount, rightCount, _angleCenterHalfBand, limit);
            Vector3 dir = PullStringEvaluator.DirectionFromAxisAngle(midAngle, axisDir, outwardDir);
            Vector3 pos = center + dir * (radius + labelRadialExtra) + perpDir * labelPerpOffset;

            label.gameObject.SetActive(true);
            label.transform.position = pos;
            FaceHead(label.transform, pos, headPos);

            bool isActive = step == activeStep;
            label.text = labelForStep(step);
            label.fontSize = isActive && !isRedState ? 0.185f : 0.15f;
            label.color = isRedState ? new Color(1f, 0.35f, 0.35f, isActive ? 1f : 0.80f)
                : isActive ? new Color(1f, 0.96f, 0.48f, 1f)
                : new Color(0.92f, 0.95f, 1f, 0.85f);
            UpdateLabelPill(label, isRedState ? LabelPillRedBg : (isActive ? LabelPillActiveBg : LabelPillNormalBg));
        }
        for (int i = labelIdx; i < labels.Count; i++) labels[i].gameObject.SetActive(false);
    }

    private void PlaceArcMarker(
        GameObject sphere, MeshRenderer renderer, LineRenderer tick,
        Vector3 center, Vector3 axisDir, Vector3 outwardDir, float radius,
        float angleDegrees, Color color, bool isRedState, bool useProtractor, bool isMajorEdge)
    {
        Vector3 dir = PullStringEvaluator.DirectionFromAxisAngle(angleDegrees, axisDir, outwardDir);
        Color markerColor = isRedState ? StringRedColor : color;

        if (useProtractor)
        {
            sphere.SetActive(false);
            tick.enabled = true;
            float halfLen = isMajorEdge ? _protractorMajorTickHalfLength : _protractorTickHalfLength;
            tick.SetPosition(0, center + dir * Mathf.Max(0.02f, radius - halfLen));
            tick.SetPosition(1, center + dir * (radius + halfLen));
            tick.widthMultiplier = isMajorEdge ? 0.0042f : 0.0028f;
            SetRendererColor(tick, markerColor);
        }
        else
        {
            tick.enabled = false;
            sphere.SetActive(true);
            sphere.transform.position = center + dir * radius;
            sphere.transform.localScale = Vector3.one * 0.72f;
            SetRendererColor(renderer, markerColor, 0.30f);
        }
    }

    private void UpdateLengthDiscreteMarkers(
        AxisBinding lengthAxis, Vector3 anchorPos, Vector3 pullDir, float pullLen,
        bool showMarkers, int reachedCount, int activeRegion, bool isRed, bool useProtractor,
        float stepSizeOverride = -1f)
    {
        float effectiveStep = stepSizeOverride > 0.001f ? stepSizeOverride : _regionStep;
        Vector3 headPos = _camera.transform.position;
        Vector3 labelUp = Vector3.ProjectOnPlane(Vector3.up, pullDir);
        if (labelUp.sqrMagnitude < 0.001f) labelUp = _cardRoot.transform.up;
        labelUp.Normalize();
        Vector3 tickPerp = Vector3.Cross(pullDir, labelUp);
        if (tickPerp.sqrMagnitude < 0.001f) tickPerp = _cardRoot.transform.right;
        tickPerp.Normalize();

        int maxOptions = LengthOptionCount(lengthAxis);
        bool denseString = maxOptions > 8;
        int labelWindow = effectiveStep < 0.028f ? 0 : 1;

        for (int i = 0; i < _lengthSpheres.Count; i++)
        {
            bool visible = showMarkers && i < reachedCount && i < maxOptions;
            bool showLabel = visible && (!denseString || activeRegion < 0 || Mathf.Abs(i - activeRegion) <= labelWindow);
            _lengthLabels[i].gameObject.SetActive(showLabel);
            if (!visible)
            {
                _lengthSpheres[i].SetActive(false);
                _lengthTicks[i].enabled = false;
                continue;
            }

            float boundaryDist = PullStringEvaluator.BoundaryDistance(i, _deadzone, effectiveStep);
            Vector3 boundaryPos = anchorPos + pullDir * boundaryDist;

            bool isActive = i == activeRegion;
            Color markerColor = isRed ? StringRedColor : isActive ? Color.white : GetPreferredKnobColor(XArcColor);

            if (useProtractor)
            {
                _lengthSpheres[i].SetActive(false);
                var tick = _lengthTicks[i];
                tick.enabled = true;
                float tickHalf = denseString && !isActive ? _protractorTickHalfLength * 0.65f : _protractorTickHalfLength;
                tick.SetPosition(0, boundaryPos - tickPerp * tickHalf);
                tick.SetPosition(1, boundaryPos + tickPerp * tickHalf);
                tick.widthMultiplier = isActive ? 0.0040f : (denseString ? 0.0018f : 0.0028f);
                SetRendererColor(tick, markerColor);
            }
            else
            {
                _lengthTicks[i].enabled = false;
                _lengthSpheres[i].SetActive(true);
                _lengthSpheres[i].transform.position = boundaryPos;
                SetRendererColor(_lengthSphereRenderers[i], markerColor, isActive ? 0.40f : 0.18f);
            }

            if (!showLabel) continue;

            float labelDist = PullStringEvaluator.RegionLabelDistance(i, pullLen, _deadzone, effectiveStep);
            Vector3 labelPos = anchorPos + pullDir * labelDist + labelUp * 0.028f;
            var label = _lengthLabels[i];
            label.transform.position = labelPos;
            FaceHead(label.transform, labelPos, headPos);

            label.text = LengthOptionLabel(lengthAxis, i);
            label.fontSize = isActive && !isRed ? 0.195f : 0.16f;
            label.color = isRed ? new Color(1f, 0.35f, 0.35f, 0.9f)
                : isActive ? new Color(1f, 0.96f, 0.55f, 1f)
                : new Color(0.92f, 0.95f, 1f, 0.85f);
            UpdateLabelPill(label, isRed ? LabelPillRedBg : (isActive ? LabelPillActiveBg : LabelPillNormalBg));
        }
    }

    private void UpdateLengthContinuousMarkers(
        Vector3 evalAnchor, Vector3 visualAnchor, Vector3 cardOutward, Vector3 pullDir,
        PullBoundState boundState, bool showMarkers, bool isRed,
        string minText, string maxText)
    {
        EnsureLengthPoolSize(2);
        for (int i = 0; i < _lengthSpheres.Count; i++)
        {
            _lengthSpheres[i].SetActive(false);
            if (i >= 2 || !showMarkers)
            {
                _lengthTicks[i].enabled = false;
                _lengthLabels[i].gameObject.SetActive(false);
            }
        }
        if (!showMarkers) return;

        Vector3 headPos = _camera.transform.position;
        Vector3 labelUp = Vector3.ProjectOnPlane(Vector3.up, pullDir);
        if (labelUp.sqrMagnitude < 0.001f) labelUp = _cardRoot.transform.up;
        labelUp.Normalize();
        Vector3 tickPerp = Vector3.Cross(pullDir, labelUp);
        if (tickPerp.sqrMagnitude < 0.001f) tickPerp = _cardRoot.transform.right;
        tickPerp.Normalize();

        float minDist = Mathf.Max(0.01f, _minContinuousPullDistance);
        float maxDist = Mathf.Max(minDist + 0.01f, _maxContinuousPullDistance);
        Vector3 anchorOffset = visualAnchor - evalAnchor;
        float b = Vector3.Dot(anchorOffset, pullDir);
        float offsetSqr = anchorOffset.sqrMagnitude;

        float[] dists = { minDist, maxDist };
        string[] texts = { minText, maxText };
        bool[] atBound = { boundState == PullBoundState.BelowMin, boundState == PullBoundState.AboveMax };

        for (int i = 0; i < 2; i++)
        {
            float d = dists[i];
            float disc = b * b - (offsetSqr - d * d);
            float alongVisualRay = disc >= 0f ? (-b + Mathf.Sqrt(disc)) : -1f;
            Vector3 tickPos = visualAnchor + pullDir * alongVisualRay;
            bool inFrontOfCard = alongVisualRay > 0.005f && Vector3.Dot(tickPos - visualAnchor, cardOutward) > 0.005f;

            var tick = _lengthTicks[i];
            var label = _lengthLabels[i];
            if (!inFrontOfCard)
            {
                tick.enabled = false;
                label.gameObject.SetActive(false);
                continue;
            }

            bool hitBound = atBound[i];
            Color markerColor = isRed ? StringRedColor
                : hitBound ? TeardropBoundColor
                : GetPreferredKnobColor(XArcColor);

            tick.enabled = true;
            tick.SetPosition(0, tickPos - tickPerp * _protractorMajorTickHalfLength);
            tick.SetPosition(1, tickPos + tickPerp * _protractorMajorTickHalfLength);
            tick.widthMultiplier = hitBound ? 0.0046f : 0.0034f;
            SetRendererColor(tick, markerColor);

            Vector3 labelPos = tickPos - labelUp * 0.032f;
            label.gameObject.SetActive(true);
            label.transform.position = labelPos;
            FaceHead(label.transform, labelPos, headPos);
            label.text = texts[i];
            label.fontSize = hitBound && !isRed ? 0.175f : 0.145f;
            label.color = isRed ? new Color(1f, 0.35f, 0.35f, 0.95f)
                : hitBound ? new Color(1f, 0.92f, 0.42f, 1f)
                : new Color(0.92f, 0.95f, 1f, 0.85f);
            UpdateLabelPill(label, isRed ? LabelPillRedBg : (hitBound ? LabelPillActiveBg : LabelPillNormalBg));
        }
    }

    private void UpdateContinuousFloatingLabel(
        Vector3 anchorPos, Vector3 dir, float length,
        PullBoundState boundState, float value, bool cancelling, bool blocked, bool activePull)
    {
        if (_continuousLabel == null) return;
        bool show = length > 0.005f;
        _continuousLabel.gameObject.SetActive(show);
        if (!show) return;

        Vector3 headPos = _camera.transform.position;
        Vector3 labelUp = Vector3.ProjectOnPlane(Vector3.up, dir);
        if (labelUp.sqrMagnitude < 0.001f) labelUp = _cardRoot.transform.up;
        labelUp.Normalize();

        float along = Mathf.Max(length * 0.5f, length - 0.05f);
        Vector3 labelPos = anchorPos + dir * along + labelUp * 0.042f;
        _continuousLabel.transform.position = labelPos;
        FaceHead(_continuousLabel.transform, labelPos, headPos);

        string formatted = value.ToString("0.00") + "x";
        if (cancelling)
        {
            _continuousLabel.text = "CANCELLING";
            _continuousLabel.fontSize = 0.20f;
            _continuousLabel.color = new Color(1f, 0.35f, 0.35f, 1f);
        }
        else if (blocked)
        {
            _continuousLabel.text = "BLOCKED " + formatted;
            _continuousLabel.fontSize = 0.20f;
            _continuousLabel.color = new Color(1f, 0.35f, 0.35f, 1f);
        }
        else if (boundState == PullBoundState.AboveMax)
        {
            _continuousLabel.text = "MAX " + formatted;
            _continuousLabel.fontSize = 0.21f;
            _continuousLabel.color = new Color(1f, 0.92f, 0.42f, 1f);
        }
        else if (boundState == PullBoundState.BelowMin)
        {
            _continuousLabel.text = "MIN " + formatted;
            _continuousLabel.fontSize = 0.21f;
            _continuousLabel.color = new Color(1f, 0.92f, 0.42f, 1f);
        }
        else
        {
            _continuousLabel.text = formatted;
            _continuousLabel.fontSize = activePull ? 0.21f : 0.18f;
            _continuousLabel.color = activePull ? new Color(1f, 0.98f, 0.85f, 1f) : new Color(0.90f, 0.95f, 1f, 0.90f);
        }
        UpdateLabelPill(_continuousLabel, (cancelling || blocked) ? LabelPillRedBg : LabelPillActiveBg);
    }

    // -------------------------------------------------------------------------
    // IDLE & ACTIVE MINI DISPLAY (CUSTARD BODY + DARK HIGH-CONTRAST TEXT)
    // -------------------------------------------------------------------------

    private void UpdateIdleVisuals()
    {
        if (_miniDisplayTitle != null)
        {
            _miniDisplayTitle.text = IterationHeaderText();
            _miniDisplayTitle.color = DisplayTitleColor;
        }

        ApplyPadColors();

        TearSlot suspendedSlot = null;
        for (int i = 0; i < _activeSlotCount; i++)
        {
            var slot = _slots[i];
            Color fallbackIdle = slot.Spec.IsContinuousLength ? TeardropContinuousColor : TeardropDiscreteColor;
            Color idleColor = GetPreferredKnobColor(fallbackIdle);
            SetRendererColor(slot.TeardropRenderer, idleColor, _hasCustomCccColor ? 0.20f : 0.14f);
            if (slot.IsSuspended) suspendedSlot = slot;
        }

        if (suspendedSlot != null && _cardReceded)
        {
            Vector3 visualAnchor = suspendedSlot.AnchorTransform.position;
            Vector3 tipPos = suspendedSlot.TeardropTransform.position;
            Vector3 vec = tipPos - visualAnchor;
            float len = vec.magnitude;
            Vector3 dir = len > 0.0004f ? vec / len : -_cardRoot.transform.forward;
            suspendedSlot.TeardropTransform.rotation = Quaternion.LookRotation(dir, Vector3.up);

            Color suspendedKnob = GetPreferredKnobColor(TeardropActiveColor);
            SetPullStringVisual(visualAnchor, tipPos, len, suspendedKnob, len > 0.005f);
            UpdateContinuousFloatingLabel(visualAnchor, dir, len, PullBoundState.InRange, DisplayedSize(), false, false, false);
        }
        else
        {
            HidePullString();
            if (_continuousLabel != null) _continuousLabel.gameObject.SetActive(false);
        }

        if (_miniDisplayValue == null || _miniDisplayRenderer == null) return;
        SetRendererColor(_miniDisplayRenderer, DisplayNormalBg);
        _miniDisplayValue.color = DisplayTextColor;

        switch (_iteration)
        {
            case ShowcaseIteration.D:
                _miniDisplayValue.text = NetworkFurnitureCustomizer.FinishNames[DisplayedFinish()];
                _miniDisplayValue.fontSize = 0.20f;
                break;
            case ShowcaseIteration.C:
                _miniDisplayValue.text = DisplayedSize().ToString("0.00") + "x";
                _miniDisplayValue.fontSize = 0.22f;
                break;
            case ShowcaseIteration.DDD_Prototype1:
            case ShowcaseIteration.DDD_Prototype2:
                _miniDisplayValue.text = NetworkFurnitureCustomizer.FinishNames[DisplayedFinish()] + "\n" +
                    ShortenLabel(DisplayedModelName(), 10) + "\nRot 0°";
                _miniDisplayValue.fontSize = 0.135f;
                break;
            case ShowcaseIteration.DD:
            case ShowcaseIteration.DD2:
                _miniDisplayValue.text = NetworkFurnitureCustomizer.FinishNames[DisplayedFinish()] + "\n" +
                    ShortenLabel(DisplayedModelName(), 10);
                _miniDisplayValue.fontSize = 0.155f;
                break;
            case ShowcaseIteration.DC:
                _miniDisplayValue.text = NetworkFurnitureCustomizer.FinishNames[DisplayedFinish()] + "\nRot 0°";
                _miniDisplayValue.fontSize = 0.165f;
                break;
            case ShowcaseIteration.CDD:
                _miniDisplayValue.text = DisplayedSize().ToString("0.00") + "x\n" +
                    ShortenLabel(DisplayedModelName(), 10) + "\nRot 0°";
                _miniDisplayValue.fontSize = 0.135f;
                break;
            case ShowcaseIteration.CD:
            case ShowcaseIteration.CD2:
                _miniDisplayValue.text = DisplayedSize().ToString("0.00") + "x\n" +
                    NetworkFurnitureCustomizer.TintNames[DisplayedTint()];
                _miniDisplayValue.fontSize = 0.165f;
                break;
            case ShowcaseIteration.Dual_DDD_CD:
                _miniDisplayValue.text = "← DDD\nFin·Mod·Rot\nCD →\nSize·Tint";
                _miniDisplayValue.fontSize = 0.122f;
                break;
            case ShowcaseIteration.Plus_3D_C:
                _miniDisplayValue.text = "↑ Finish\n← Size  Mod →\n↓ Rot";
                _miniDisplayValue.fontSize = 0.122f;
                break;
        }
    }

    private void UpdateActiveMiniDisplay(TearSlot slot, bool isInvalid, bool lengthSelecting)
    {
        if (_miniDisplayTitle != null)
        {
            _miniDisplayTitle.text = slot.Spec.ShortTitle;
            _miniDisplayTitle.color = (_cancelArmed || isInvalid || _sizeBlocked || _modelBlocked || _rotationBlocked)
                ? new Color(1f, 0.72f, 0.45f, 1f)
                : DisplayTitleColor;
        }
        if (_miniDisplayValue == null || _miniDisplayRenderer == null) return;

        if (_cancelArmed)
        {
            _miniDisplayValue.text = "CANCELLING";
            _miniDisplayValue.fontSize = 0.165f;
            _miniDisplayValue.color = new Color(1f, 0.38f, 0.38f, 1f);
            SetRendererColor(_miniDisplayRenderer, DisplayCancelBg);
            return;
        }
        if (isInvalid)
        {
            _miniDisplayValue.text = "INVALID";
            _miniDisplayValue.fontSize = 0.205f;
            _miniDisplayValue.color = new Color(1f, 0.72f, 0.25f, 1f);
            SetRendererColor(_miniDisplayRenderer, DisplayWarningBg);
            return;
        }

        bool anyBlocked = _sizeBlocked || _modelBlocked || _rotationBlocked;
        var lines = new List<string>(3);

        AppendAxisDisplayLine(lines, slot.Spec.LengthAxis, isLength: true, lengthSelecting);
        if (slot.Spec.XAxis != AxisBinding.None) AppendAxisDisplayLine(lines, slot.Spec.XAxis, isLength: false, lengthSelecting);
        if (slot.Spec.YAxis != AxisBinding.None) AppendAxisDisplayLine(lines, slot.Spec.YAxis, isLength: false, lengthSelecting);

        _miniDisplayValue.text = string.Join("\n", lines);
        _miniDisplayValue.fontSize = lines.Count >= 3 ? 0.132f : lines.Count == 2 ? 0.162f : 0.205f;

        if (anyBlocked)
        {
            _miniDisplayValue.color = new Color(1f, 0.42f, 0.42f, 1f);
            SetRendererColor(_miniDisplayRenderer, DisplayCancelBg);
        }
        else
        {
            _miniDisplayValue.color = lengthSelecting ? DisplayActiveTextColor : DisplayTextColor;
            SetRendererColor(_miniDisplayRenderer, DisplayNormalBg);
        }
    }

    private void AppendAxisDisplayLine(List<string> lines, AxisBinding axis, bool isLength, bool lengthSelecting)
    {
        switch (axis)
        {
            case AxisBinding.DiscreteFinish:
                {
                    int idx = _liveFinish ?? DisplayedFinish();
                    lines.Add(NetworkFurnitureCustomizer.FinishNames[idx]);
                    break;
                }
            case AxisBinding.DiscreteTint:
            case AxisBinding.DiscreteTintCone:
                {
                    int idx = _liveTint ?? DisplayedTint();
                    lines.Add(NetworkFurnitureCustomizer.TintNames[idx]);
                    break;
                }
            case AxisBinding.DiscreteModel:
            case AxisBinding.DiscreteModelCone:
                {
                    if (_modelBlocked) lines.Add("BLK MODEL");
                    else lines.Add(ShortenLabel(_liveModelEntry != null ? _liveModelEntry.DisplayName : DisplayedModelName(), 10));
                    break;
                }
            case AxisBinding.DiscreteSnapRotation:
            case AxisBinding.ContinuousSmoothRotation:
                {
                    if (_rotationBlocked) lines.Add("BLK ROT");
                    else lines.Add("Rot " + FormatRotationStep(lengthSelecting ? _liveYawDelta : 0f));
                    break;
                }
            case AxisBinding.ContinuousSize:
                {
                    string sz = _liveAppliedSize.ToString("0.00") + "x";
                    if (_sizeBlocked) lines.Add("BLK " + sz);
                    else if (isLength && _lastContinuousLenEval.BoundState == PullBoundState.AboveMax) lines.Add("MAX " + sz);
                    else if (isLength && _lastContinuousLenEval.BoundState == PullBoundState.BelowMin) lines.Add("MIN " + sz);
                    else lines.Add(sz);
                    break;
                }
        }
    }

    // -------------------------------------------------------------------------
    // STANDALONE CCC COLOR PICKER (Hue / Saturation / Luminance)
    // -------------------------------------------------------------------------

    private void UpdateCCCActivePull()
    {
        var slot = _slots[0];
        Vector3 cardRight = _cardRoot.transform.right;
        Vector3 cardUp = _cardRoot.transform.up;
        Vector3 cardOutward = -_cardRoot.transform.forward;
        Vector3 visualAnchor = slot.AnchorTransform.position;
        Vector3 evalAnchor = _activeAnchorTargetWorld;
        Vector3 handTargetPos = _rightHand.position + _rightHand.rotation * _grabOffset;

        _cancelArmed = PullStringEvaluator.EvaluatePalmCancel(
            _grabInitialHandRot, _rightHand.rotation,
            _rightHand.position, _camera.transform.position,
            _cancelArmed, _cancelSupinationAngle, _cancelExitSupinationAngle);

        _lastContinuousLenEval = PullStringEvaluator.EvaluateContinuousPull(
            evalAnchor, cardOutward, handTargetPos,
            _minContinuousPullDistance, _maxContinuousPullDistance, 0f, 1f);

        Vector3 angleDelta = handTargetPos - visualAnchor;
        float localX = Vector3.Dot(angleDelta, cardRight);
        float localY = Vector3.Dot(angleDelta, cardUp);
        float localOut = Vector3.Dot(angleDelta, cardOutward);

        if (localOut >= 0.01f)
        {
            _lastXContinuousEval = PullStringEvaluator.EvaluateContinuousAxisAngleDirectWithLimit(localX, localOut, 0f, 360f, _horizontalMaxAngle);
            _lastYCccEval = PullStringEvaluator.EvaluateContinuousAxisAngleDirectWithLimit(localY, localOut, 0f, 1f, _verticalMaxAngle);
            _liveHue = _lastXContinuousEval.Value;
            _liveLum = _lastYCccEval.Value;
        }
        _liveSat = _lastContinuousLenEval.Value;

        Color displayColor = _cancelArmed
            ? PullStringEvaluator.HslToRgb(_savedHue, _savedSat, _savedLum)
            : PullStringEvaluator.HslToRgb(_liveHue, _liveSat, _liveLum);
        Color pureHueColor = PullStringEvaluator.HslToRgb(_liveHue, 1f, 0.5f);

        Vector3 visualTipPos = handTargetPos;
        if (Vector3.Dot(visualTipPos - visualAnchor, cardOutward) < 0.01f)
        {
            visualTipPos = visualAnchor + cardOutward * 0.01f;
        }
        Vector3 stringVec = visualTipPos - visualAnchor;
        float stringLen = stringVec.magnitude;
        Vector3 pullDir = stringLen > 0.0004f ? stringVec / stringLen : cardOutward;
        slot.TeardropTransform.SetPositionAndRotation(visualTipPos, Quaternion.LookRotation(pullDir, Vector3.up));

        Color cccKnobColor = _cancelArmed ? TeardropCancelColor : displayColor;
        SetRendererColor(slot.TeardropRenderer, cccKnobColor, 0.35f);
        ApplyPadColors(cccKnobColor);

        bool showString = stringLen > 0.005f;
        SetPullStringVisual(visualAnchor, visualTipPos, stringLen, cccKnobColor, showString);

        UpdateLengthContinuousMarkers(
            evalAnchor, visualAnchor, cardOutward, pullDir,
            _lastContinuousLenEval.BoundState, showString, _cancelArmed,
            "MIN 0%", "MAX 100%");

        UpdateCCCSaturationLabel(visualAnchor, pullDir, stringLen, _lastContinuousLenEval.BoundState, _liveSat, _cancelArmed);
        UpdateCCCRadialArcs(visualAnchor, cardRight, cardUp, cardOutward, _fixedArcRadius, showString, pureHueColor, _cancelArmed);
        if (!_cancelArmed)
        {
            CheckContinuousTick(ref _sfxLastContLenBucket, _liveSat, 0.06f, 0f, 1f, visualTipPos);
            CheckContinuousTick(ref _sfxLastContXBucket, _liveHue, 18f, 0f, 360f, visualTipPos);
            CheckContinuousTick(ref _sfxLastContYBucket, _liveLum, 0.06f, 0f, 1f, visualTipPos);
        }
        CheckPullAlertSfx(_cancelArmed, false, false, _lastContinuousLenEval.BoundState, visualTipPos);
        UpdateCCCDisplay(displayColor, _liveHue, _liveSat, _liveLum, _cancelArmed);
    }

    // -------------------------------------------------------------------------
    // PIN DDC PLACEHOLDER MODE (Length = Prefab, X = Continuous Y-Rot, Y = Finish)
    // -------------------------------------------------------------------------

    private void AttachPinReplyListener()
    {
        var pins = SharedScenePins.Instance;
        if (_subscribedPins == pins) return;
        DetachPinReplyListener();
        if (pins != null)
        {
            _subscribedPins = pins;
            _subscribedPins.PinCommitReplied += OnPinCommitReplied;
        }
    }

    private void DetachPinReplyListener()
    {
        if (_subscribedPins != null)
        {
            _subscribedPins.PinCommitReplied -= OnPinCommitReplied;
            _subscribedPins = null;
        }
    }

    private void OnPinCommitReplied(uint pinId, bool success, string message)
    {
        if (!_pinMode || pinId != _targetPinId) return;
        _pinCommitWaiting = false;
        if (success)
        {
            CloseCard();
            return;
        }

        ClearPinPreview();
        SetPinVisualHidden(false);
        SetPinNotice(string.IsNullOrEmpty(message) ? "Placement blocked." : message);
    }

    private void SetPinNotice(string message)
    {
        _pinStatusNotice = message ?? string.Empty;
        _pinStatusNoticeUntil = string.IsNullOrEmpty(_pinStatusNotice) ? 0 : Time.unscaledTimeAsDouble + 2.5;
    }

    private bool SyncActivePinState()
    {
        var pins = SharedScenePins.Instance;
        if (pins == null || !pins.IsSpawned || !pins.TryGetPin(_targetPinId, out var pin))
        {
            return false;
        }

        if (pin.Revision != _pinRevision)
        {
            if (_pulling) EndPull(commit: false);

            _pinRevision = pin.Revision;
            _pinNoteText = pin.NoteText.ToString().Trim();
            _pinPrefabs.Clear();
            _pinCategories.Clear();
            _pinCategoryCounts.Clear();

            var catalog = FurniturePaletteState.Instance != null ? FurniturePaletteState.Instance.Catalog : null;
            if (catalog != null)
            {
                SharedScenePins.CollectPinPrefabs(pin, catalog, _pinPrefabs);
                SharedScenePins.CollectCatalogCategories(catalog, _pinCategories);
                var entries = catalog.Entries;
                for (int i = 0; i < entries.Count; i++)
                {
                    string c = entries[i].Category != null ? entries[i].Category.Trim() : string.Empty;
                    if (string.IsNullOrEmpty(c)) continue;
                    _pinCategoryCounts[c] = _pinCategoryCounts.TryGetValue(c, out int n) ? n + 1 : 1;
                }
            }

            if (_pinPrefabs.Count > 0) _pinCommitWaiting = false;

            if (_slots.Count > 0)
            {
                _slots[0].Spec = CreatePinSlotSpec(hasPrefabs: _pinPrefabs.Count > 0);
            }

            int neededPool = Mathf.Max(SharedScenePins.MaxPinPrefabs, Mathf.Max(_pinPrefabs.Count, _pinCategories.Count + 1));
            EnsureLengthPoolSize(neededPool);
            if (!_pulling) UpdatePinIdleVisuals();
        }
        return true;
    }

    private float CurrentPinRegionStep() => ComputeDiscreteRegionStep(_pinPrefabs.Count);

    private float CurrentCategoryRegionStep() => ComputeDiscreteRegionStep(1 + _pinCategories.Count);

    private static string FormatCategoryLabel(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        if (string.Equals(raw.Trim(), "Cushioins", System.StringComparison.OrdinalIgnoreCase)) return "Cushions";
        return raw.Trim();
    }

    private void UpdatePinCategoryPull()
    {
        if (_pinCategories.Count == 0 || SharedScenePins.Instance == null ||
            !SharedScenePins.Instance.TryGetPin(_targetPinId, out _))
        {
            EndPull(commit: false);
            return;
        }

        var slot = _slots[0];
        Vector3 cardUp = _cardRoot.transform.up;
        Vector3 cardOutward = -_cardRoot.transform.forward;
        Vector3 visualAnchor = slot.AnchorTransform.position;
        Vector3 evalAnchor = _activeAnchorTargetWorld;
        Vector3 handTargetPos = _rightHand.position + _rightHand.rotation * _grabOffset;

        _cancelArmed = PullStringEvaluator.EvaluatePalmCancel(
            _grabInitialHandRot, _rightHand.rotation,
            _rightHand.position, _camera.transform.position,
            _cancelArmed, _cancelSupinationAngle, _cancelExitSupinationAngle);

        int optionCount = 1 + _pinCategories.Count;
        float catStep = CurrentCategoryRegionStep();
        _lastDiscreteLenEval = PullStringEvaluator.EvaluateDiscretePull(
            evalAnchor, cardOutward, handTargetPos,
            _deadzone, catStep, optionCount, _invalidPushThreshold);

        bool isInvalid = _lastDiscreteLenEval.State == PullStringState.Invalid;
        bool lengthSelecting = _lastDiscreteLenEval.State == PullStringState.Selecting &&
                               _lastDiscreteLenEval.ActiveRegion >= 0 &&
                               _lastDiscreteLenEval.ActiveRegion < optionCount;

        bool onNone = lengthSelecting && _lastDiscreteLenEval.ActiveRegion == 0;
        bool onCategory = lengthSelecting && _lastDiscreteLenEval.ActiveRegion > 0;
        bool deleteArmed = _cancelArmed && onNone;
        bool cancelArmed = _cancelArmed && !onNone;

        ClearPinPreview();
        SetPinVisualHidden(false);
        HideRadialArcs();

        Vector3 visualTipPos;
        if (isInvalid)
        {
            visualTipPos = visualAnchor - cardOutward * 0.004f;
            slot.TeardropTransform.SetPositionAndRotation(visualTipPos, Quaternion.LookRotation(cardOutward, cardUp));
        }
        else
        {
            visualTipPos = handTargetPos;
            Vector3 pullVec = visualTipPos - visualAnchor;
            Vector3 orientDir = pullVec.sqrMagnitude > 0.0004f ? pullVec.normalized : cardOutward;
            slot.TeardropTransform.SetPositionAndRotation(visualTipPos, Quaternion.LookRotation(orientDir, Vector3.up));
        }

        bool isRed = deleteArmed || cancelArmed;
        Color customCol = PullStringEvaluator.HslToRgb(_savedHue, _savedSat, _savedLum);
        Color activeKnob = _hasCustomCccColor ? customCol : TeardropActiveColor;
        Color idleKnob = _hasCustomCccColor ? Color.Lerp(customCol, new Color(0.55f, 0.58f, 0.62f, 1f), 0.25f) : TeardropDiscreteColor;

        Color dropColor = isRed ? TeardropCancelColor
            : isInvalid ? TeardropWarningColor
            : onCategory ? activeKnob
            : idleKnob;
        SetRendererColor(slot.TeardropRenderer, dropColor, onCategory || isRed ? 0.32f : 0.14f);

        Vector3 stringVec = visualTipPos - visualAnchor;
        float stringLen = stringVec.magnitude;
        bool showString = stringLen > 0.005f && !isInvalid;
        SetPullStringVisual(visualAnchor, visualTipPos, stringLen, dropColor, showString);

        if (_continuousLabel != null) _continuousLabel.gameObject.SetActive(false);
        Vector3 pullDir = showString ? stringVec / stringLen : cardOutward;
        bool showLenMarkers = showString && _lastDiscreteLenEval.ReachedRegionCount > 0;
        UpdateLengthDiscreteMarkers(
            AxisBinding.DiscretePinCategory, visualAnchor, pullDir, stringLen, showLenMarkers,
            _lastDiscreteLenEval.ReachedRegionCount, _lastDiscreteLenEval.ActiveRegion, isRed,
            useProtractor: true, stepSizeOverride: catStep);

        if (!isRed && !isInvalid && lengthSelecting)
            CheckDiscreteTick(ref _sfxLastDiscreteRegion, _lastDiscreteLenEval.ActiveRegion, optionCount, visualTipPos);
        CheckPullAlertSfx(isRed, false, isInvalid, PullBoundState.InRange, visualTipPos);

        if (_miniDisplayTitle != null)
        {
            _miniDisplayTitle.text = deleteArmed ? "PIN · DELETE" : "PIN · CAT";
            _miniDisplayTitle.color = (deleteArmed || cancelArmed || isInvalid)
                ? new Color(1f, 0.72f, 0.45f, 1f)
                : DisplayTitleColor;
        }
        if (_miniDisplayValue == null || _miniDisplayRenderer == null) return;

        if (deleteArmed)
        {
            _miniDisplayValue.text = "DELETE PIN";
            _miniDisplayValue.fontSize = 0.165f;
            _miniDisplayValue.color = new Color(1f, 0.38f, 0.38f, 1f);
            SetRendererColor(_miniDisplayRenderer, DisplayCancelBg);
        }
        else if (cancelArmed)
        {
            _miniDisplayValue.text = "CANCELLING";
            _miniDisplayValue.fontSize = 0.165f;
            _miniDisplayValue.color = new Color(1f, 0.38f, 0.38f, 1f);
            SetRendererColor(_miniDisplayRenderer, DisplayCancelBg);
        }
        else if (isInvalid)
        {
            _miniDisplayValue.text = "INVALID";
            _miniDisplayValue.fontSize = 0.205f;
            _miniDisplayValue.color = new Color(1f, 0.72f, 0.25f, 1f);
            SetRendererColor(_miniDisplayRenderer, DisplayWarningBg);
        }
        else if (!lengthSelecting)
        {
            _miniDisplayValue.text = "Select category";
            _miniDisplayValue.fontSize = 0.145f;
            _miniDisplayValue.color = DisplayTextColor;
            SetRendererColor(_miniDisplayRenderer, DisplayNormalBg);
        }
        else if (onNone)
        {
            _miniDisplayValue.text = "None\nPalm: Delete";
            _miniDisplayValue.fontSize = 0.135f;
            _miniDisplayValue.color = DisplayTextColor;
            SetRendererColor(_miniDisplayRenderer, DisplayNormalBg);
        }
        else
        {
            string rawCat = _pinCategories[_lastDiscreteLenEval.ActiveRegion - 1];
            int catCount = _pinCategoryCounts.TryGetValue(rawCat, out int n) ? n : 0;
            _miniDisplayValue.text = ShortenLabel(FormatCategoryLabel(rawCat), 11) + "\n(" + catCount + " items)";
            _miniDisplayValue.fontSize = 0.145f;
            _miniDisplayValue.color = DisplayActiveTextColor;
            SetRendererColor(_miniDisplayRenderer, DisplayNormalBg);
        }
    }

    private void UpdatePinActivePull()
    {
        if (_pinPrefabs.Count == 0 || SharedScenePins.Instance == null ||
            !SharedScenePins.Instance.TryGetPin(_targetPinId, out var pin))
        {
            EndPull(commit: false);
            return;
        }

        var slot = _slots[0];
        var spec = slot.Spec;
        Vector3 cardRight = _cardRoot.transform.right;
        Vector3 cardUp = _cardRoot.transform.up;
        Vector3 cardOutward = -_cardRoot.transform.forward;
        Vector3 visualAnchor = slot.AnchorTransform.position;
        Vector3 evalAnchor = _activeAnchorTargetWorld;
        Vector3 handTargetPos = _rightHand.position + _rightHand.rotation * _grabOffset;

        _cancelArmed = PullStringEvaluator.EvaluatePalmCancel(
            _grabInitialHandRot, _rightHand.rotation,
            _rightHand.position, _camera.transform.position,
            _cancelArmed, _cancelSupinationAngle, _cancelExitSupinationAngle);

        float pinStep = CurrentPinRegionStep();
        _lastDiscreteLenEval = PullStringEvaluator.EvaluateDiscretePull(
            evalAnchor, cardOutward, handTargetPos,
            _deadzone, pinStep, _pinPrefabs.Count, _invalidPushThreshold);

        bool isInvalid = _lastDiscreteLenEval.State == PullStringState.Invalid;
        bool lengthSelecting = _lastDiscreteLenEval.State == PullStringState.Selecting &&
                               _lastDiscreteLenEval.ActiveRegion >= 0 &&
                               _lastDiscreteLenEval.ActiveRegion < _pinPrefabs.Count;

        _pinLiveEntry = lengthSelecting ? _pinPrefabs[_lastDiscreteLenEval.ActiveRegion] : null;
        _liveYawDelta = 0f;
        _liveSnapYaw = false;
        _liveFinish = 0;

        Vector3 delta = handTargetPos - evalAnchor;
        float localX = Vector3.Dot(delta, cardRight);
        float localY = Vector3.Dot(delta, cardUp);
        float localOut = Vector3.Dot(delta, cardOutward);

        _lastXContinuousEval = new ContinuousAngleEvaluation { AngleDegrees = 90f, IsCenterKeep = true, Value = 0f };
        _lastYDiscreteEval = new AngularSliceEvaluation { AngleDegrees = 90f, IsCenterKeep = true, StepOffset = 0 };

        if (lengthSelecting && !isInvalid)
        {
            _lastXContinuousEval = PullStringEvaluator.EvaluateContinuousAxisAngleWithLimit(
                localX, localOut, -180f, 180f, _continuousAngleCenterHalfBand, _horizontalMaxAngle);
            _liveYawDelta = _lastXContinuousEval.Value;

            _lastYDiscreteEval = PullStringEvaluator.EvaluateAxisAngleWithLimit(
                localY, localOut,
                PullStringEvaluator.FinishArcDownCount,
                PullStringEvaluator.FinishArcUpCount,
                _angleCenterHalfBand,
                _verticalMaxAngle);
            _liveFinish = PullStringEvaluator.ResolveFinishFromYStep(_lastYDiscreteEval.StepOffset);
        }

        _pinLiveWorldYaw = _pinBaseYaw + _liveYawDelta;

        if (_cancelArmed || isInvalid || !lengthSelecting || _pinLiveEntry == null)
        {
            _pinPreviewBlocked = false;
            ClearPinPreview();
            SetPinVisualHidden(false);
        }
        else
        {
            UpdatePinPreview(pin, _pinLiveEntry, _pinLiveWorldYaw, _liveFinish ?? 0);
        }

        Vector3 visualTipPos;
        if (isInvalid)
        {
            visualTipPos = visualAnchor - cardOutward * 0.004f;
            slot.TeardropTransform.SetPositionAndRotation(visualTipPos, Quaternion.LookRotation(cardOutward, cardUp));
        }
        else
        {
            visualTipPos = handTargetPos;
            Vector3 pullVec = visualTipPos - visualAnchor;
            Vector3 orientDir = pullVec.sqrMagnitude > 0.0004f ? pullVec.normalized : cardOutward;
            slot.TeardropTransform.SetPositionAndRotation(visualTipPos, Quaternion.LookRotation(orientDir, Vector3.up));
        }

        bool isRed = _cancelArmed || _pinPreviewBlocked;
        Color customCol = PullStringEvaluator.HslToRgb(_savedHue, _savedSat, _savedLum);
        Color activeKnob = _hasCustomCccColor ? customCol : TeardropActiveColor;
        Color idleKnob = _hasCustomCccColor ? Color.Lerp(customCol, new Color(0.55f, 0.58f, 0.62f, 1f), 0.25f) : TeardropDiscreteColor;

        Color dropColor = _cancelArmed ? TeardropCancelColor
            : isInvalid ? TeardropWarningColor
            : isRed ? TeardropCancelColor
            : lengthSelecting ? activeKnob
            : idleKnob;
        SetRendererColor(slot.TeardropRenderer, dropColor, lengthSelecting || isRed ? 0.32f : 0.14f);

        Vector3 stringVec = visualTipPos - visualAnchor;
        float stringLen = stringVec.magnitude;
        bool showString = stringLen > 0.005f && !isInvalid;
        SetPullStringVisual(visualAnchor, visualTipPos, stringLen, dropColor, showString);

        if (_continuousLabel != null) _continuousLabel.gameObject.SetActive(false);
        Vector3 pullDir = showString ? stringVec / stringLen : cardOutward;
        bool showLenMarkers = showString && _lastDiscreteLenEval.ReachedRegionCount > 0;
        UpdateLengthDiscreteMarkers(
            spec.LengthAxis, visualAnchor, pullDir, stringLen, showLenMarkers,
            _lastDiscreteLenEval.ReachedRegionCount, _lastDiscreteLenEval.ActiveRegion, isRed,
            useProtractor: true, stepSizeOverride: pinStep);

        UpdateRadialArcs(spec, visualAnchor, cardRight, cardUp, cardOutward, _fixedArcRadius,
            showString && lengthSelecting && !isInvalid, useProtractor: true);

        if (!_cancelArmed && !isInvalid && lengthSelecting)
        {
            CheckDiscreteTick(ref _sfxLastDiscreteRegion, _lastDiscreteLenEval.ActiveRegion, _pinPrefabs.Count, visualTipPos);
            CheckContinuousTick(ref _sfxLastContXBucket, _lastXContinuousEval.Value, 15f, -180f, 180f, visualTipPos);
            CheckSignedStepTick(ref _sfxLastYStep, _lastYDiscreteEval.StepOffset, 2, visualTipPos);
        }
        CheckPullAlertSfx(_cancelArmed, _pinPreviewBlocked, isInvalid, PullBoundState.InRange, visualTipPos);

        if (_miniDisplayTitle != null)
        {
            _miniDisplayTitle.text = lengthSelecting && _pinPrefabs.Count > 7
                ? "PIN · " + (_lastDiscreteLenEval.ActiveRegion + 1) + "/" + _pinPrefabs.Count
                : "PIN · DDC";
            _miniDisplayTitle.color = (_cancelArmed || isInvalid || _pinPreviewBlocked)
                ? new Color(1f, 0.72f, 0.45f, 1f)
                : DisplayTitleColor;
        }
        if (_miniDisplayValue == null || _miniDisplayRenderer == null) return;

        if (_cancelArmed)
        {
            _miniDisplayValue.text = "CANCELLING";
            _miniDisplayValue.fontSize = 0.165f;
            _miniDisplayValue.color = new Color(1f, 0.38f, 0.38f, 1f);
            SetRendererColor(_miniDisplayRenderer, DisplayCancelBg);
        }
        else if (isInvalid)
        {
            _miniDisplayValue.text = "INVALID";
            _miniDisplayValue.fontSize = 0.205f;
            _miniDisplayValue.color = new Color(1f, 0.72f, 0.25f, 1f);
            SetRendererColor(_miniDisplayRenderer, DisplayWarningBg);
        }
        else if (!lengthSelecting || _pinLiveEntry == null)
        {
            _miniDisplayValue.text = "Select item";
            _miniDisplayValue.fontSize = 0.175f;
            _miniDisplayValue.color = DisplayTextColor;
            SetRendererColor(_miniDisplayRenderer, DisplayNormalBg);
        }
        else
        {
            int finishIdx = Mathf.Clamp(_liveFinish ?? 0, 0, NetworkFurnitureCustomizer.FinishNames.Length - 1);
            string line1 = _pinPreviewBlocked ? "BLOCKED" : ShortenLabel(_pinLiveEntry.DisplayName, 11);
            string line2 = "Rot " + FormatRotationStep(_liveYawDelta);
            string line3 = NetworkFurnitureCustomizer.FinishNames[finishIdx];
            _miniDisplayValue.text = line1 + "\n" + line2 + "\n" + line3;
            _miniDisplayValue.fontSize = 0.132f;
            _miniDisplayValue.color = _pinPreviewBlocked ? new Color(1f, 0.42f, 0.42f, 1f) : DisplayActiveTextColor;
            SetRendererColor(_miniDisplayRenderer, _pinPreviewBlocked ? DisplayCancelBg : DisplayNormalBg);
        }
    }

    private void UpdatePinIdleVisuals()
    {
        var slot = _slots[0];
        bool hasPrefabs = _pinPrefabs.Count > 0;
        bool locked = _pinCommitWaiting || (!hasPrefabs && _pinCategories.Count == 0);

        ApplyPadColors();
        Color idleKnob = GetPreferredKnobColor(TeardropDiscreteColor);
        SetRendererColor(slot.TeardropRenderer, locked ? TeardropDimColor : idleKnob, locked ? 0f : (_hasCustomCccColor ? 0.20f : 0.14f));
        HidePullString();
        if (_continuousLabel != null) _continuousLabel.gameObject.SetActive(false);

        if (_miniDisplayTitle != null)
        {
            _miniDisplayTitle.text = hasPrefabs ? "PIN · " + _pinPrefabs.Count : "PIN · CAT";
            _miniDisplayTitle.color = DisplayTitleColor;
        }

        if (_miniDisplayValue == null || _miniDisplayRenderer == null) return;

        bool hasNotice = !string.IsNullOrEmpty(_pinStatusNotice) && Time.unscaledTimeAsDouble < _pinStatusNoticeUntil;
        if (!hasNotice) _pinStatusNotice = string.Empty;

        if (_pinCommitWaiting)
        {
            SetRendererColor(_miniDisplayRenderer, DisplayNormalBg);
            _miniDisplayValue.text = hasPrefabs ? "Spawning..." : "Loading...";
            _miniDisplayValue.fontSize = 0.165f;
            _miniDisplayValue.color = DisplayTitleColor;
            return;
        }

        if (hasNotice)
        {
            SetRendererColor(_miniDisplayRenderer, DisplayWarningBg);
            _miniDisplayValue.text = ShortenLabel(_pinStatusNotice, 22);
            _miniDisplayValue.fontSize = 0.135f;
            _miniDisplayValue.color = new Color(1f, 0.78f, 0.35f, 1f);
            return;
        }

        string noteExcerpt = string.IsNullOrEmpty(_pinNoteText)
            ? string.Empty
            : "<i>" + ShortenLabel(_pinNoteText, 16) + "</i>\n";

        if (!hasPrefabs)
        {
            SetRendererColor(_miniDisplayRenderer, locked ? DisplayLockedBg : DisplayNormalBg);
            string baseLine = locked ? "No prefabs" : "Select category";
            _miniDisplayValue.text = noteExcerpt + baseLine;
            _miniDisplayValue.fontSize = string.IsNullOrEmpty(noteExcerpt) ? 0.145f : 0.125f;
            _miniDisplayValue.color = locked ? new Color(0.28f, 0.34f, 0.40f, 1f) : DisplayTextColor;
        }
        else
        {
            SetRendererColor(_miniDisplayRenderer, DisplayNormalBg);
            _miniDisplayValue.text = noteExcerpt + "Select item";
            _miniDisplayValue.fontSize = string.IsNullOrEmpty(noteExcerpt) ? 0.175f : 0.132f;
            _miniDisplayValue.color = DisplayTextColor;
        }
    }

    private void UpdatePinPreview(SharedScenePins.PinRecord pin, FurnitureCatalog.Entry entry, float worldYawDegrees, int finishIndex)
    {
        if (entry == null || entry.PreviewPrefab == null)
        {
            ClearPinPreview();
            SetPinVisualHidden(false);
            _pinPreviewBlocked = true;
            return;
        }

        if (_pinPreviewInstance == null || _pinPreviewModelId != entry.Id)
        {
            ClearPinPreview();
            _pinPreviewInstance = Instantiate(entry.PreviewPrefab);
            _pinPreviewInstance.name = "LocalPinFurniturePreview";
            _pinPreviewInstance.transform.localScale = entry.Scale;
            foreach (var col in _pinPreviewInstance.GetComponentsInChildren<Collider>(true))
            {
                col.enabled = false;
            }

            _pinPreviewRenderers.Clear();
            foreach (var r in _pinPreviewInstance.GetComponentsInChildren<MeshRenderer>(true))
            {
                _pinPreviewRenderers.Add((r, r.sharedMaterials));
            }
            _pinPreviewModelId = entry.Id;
            _pinPreviewFinishApplied = -1;
        }

        if (_pinPreviewFinishApplied != finishIndex)
        {
            Material finishMat = null;
            if (finishIndex > 0 && entry.SpawnPrefab != null)
            {
                var customizer = entry.SpawnPrefab.GetComponent<NetworkFurnitureCustomizer>();
                if (customizer != null) finishMat = customizer.GetFinishMaterial(finishIndex);
            }

            for (int i = 0; i < _pinPreviewRenderers.Count; i++)
            {
                var (renderer, originals) = _pinPreviewRenderers[i];
                if (renderer == null || originals == null) continue;
                if (finishMat != null)
                {
                    var mats = new Material[originals.Length];
                    for (int m = 0; m < mats.Length; m++) mats[m] = finishMat;
                    renderer.sharedMaterials = mats;
                }
                else
                {
                    renderer.sharedMaterials = originals;
                }
            }
            _pinPreviewFinishApplied = finishIndex;
        }

        SharedScenePins.ComputeFurniturePose(entry, pin.Position, pin.Normal, worldYawDegrees, out Vector3 previewPos, out Quaternion previewRot);
        _pinPreviewInstance.transform.SetPositionAndRotation(previewPos, previewRot);

        Transform ignorePin = SharedScenePins.Instance != null && SharedScenePins.Instance.TryGetPinView(pin.PinId, out var pinView)
            ? pinView.transform
            : null;
        _pinPreviewBlocked = !SharedScenePins.IsFurniturePoseClear(entry, previewPos, previewRot, _pinOverlaps, ignorePin);

        for (int i = 0; i < _pinPreviewRenderers.Count; i++)
        {
            var renderer = _pinPreviewRenderers[i].Renderer;
            if (renderer == null) continue;
            if (_pinPreviewBlocked)
            {
                _propBlock.Clear();
                _propBlock.SetColor("_BaseColor", new Color(0.95f, 0.22f, 0.22f, 1f));
                _propBlock.SetColor("_Color", new Color(0.95f, 0.22f, 0.22f, 1f));
                renderer.SetPropertyBlock(_propBlock);
            }
            else
            {
                renderer.SetPropertyBlock(null);
            }
        }

        SetPinVisualHidden(true);
    }

    private void ClearPinPreview()
    {
        if (_pinPreviewInstance != null)
        {
            _pinPreviewInstance.SetActive(false);
            Destroy(_pinPreviewInstance);
            _pinPreviewInstance = null;
        }
        _pinPreviewRenderers.Clear();
        _pinPreviewModelId = null;
        _pinPreviewFinishApplied = -1;
    }

    private void SetPinVisualHidden(bool hidden)
    {
        if (!_pinMode || SharedScenePins.Instance == null) return;
        if (SharedScenePins.Instance.TryGetPinView(_targetPinId, out var pinView))
        {
            pinView.SetVisualHiddenForPreview(hidden);
        }
    }

    private void UpdateCCCIdleVisuals()
    {
        Color savedColor = PullStringEvaluator.HslToRgb(_savedHue, _savedSat, _savedLum);
        var slot = _slots[0];
        SetRendererColor(slot.TeardropRenderer, savedColor, 0.22f);
        ApplyPadColors(savedColor);

        if (slot.IsSuspended && _cardReceded)
        {
            Vector3 visualAnchor = slot.AnchorTransform.position;
            Vector3 tipPos = slot.TeardropTransform.position;
            Vector3 vec = tipPos - visualAnchor;
            float len = vec.magnitude;
            Vector3 dir = len > 0.0004f ? vec / len : -_cardRoot.transform.forward;
            slot.TeardropTransform.rotation = Quaternion.LookRotation(dir, Vector3.up);

            SetPullStringVisual(visualAnchor, tipPos, len, savedColor, len > 0.005f);
            UpdateCCCSaturationLabel(visualAnchor, dir, len, PullBoundState.InRange, _savedSat, false);
        }
        else
        {
            HidePullString();
            if (_continuousLabel != null) _continuousLabel.gameObject.SetActive(false);
        }

        UpdateCCCDisplay(savedColor, _savedHue, _savedSat, _savedLum, cancelling: false);
    }

    private void UpdateCCCDisplay(Color bgColor, float hue, float sat, float lum, bool cancelling)
    {
        if (_miniDisplayTitle != null)
        {
            _miniDisplayTitle.text = "CCC · HSL";
            _miniDisplayTitle.color = (!cancelling && lum > 0.62f)
                ? new Color(0.12f, 0.14f, 0.18f, 1f)
                : new Color(0.92f, 0.96f, 1f, 1f);
        }
        if (_miniDisplayValue == null || _miniDisplayRenderer == null) return;

        if (cancelling)
        {
            SetRendererColor(_miniDisplayRenderer, DisplayCancelBg);
            _miniDisplayValue.text = "CANCELLING";
            _miniDisplayValue.fontSize = 0.165f;
            _miniDisplayValue.color = new Color(1f, 0.38f, 0.38f, 1f);
            return;
        }

        SetRendererColor(_miniDisplayRenderer, bgColor);
        _miniDisplayValue.text =
            "H " + Mathf.RoundToInt(hue) + "°\n" +
            "S " + Mathf.RoundToInt(sat * 100f) + "%\n" +
            "L " + Mathf.RoundToInt(lum * 100f) + "%";
        _miniDisplayValue.fontSize = 0.145f;
        _miniDisplayValue.color = lum > 0.62f ? new Color(0.08f, 0.10f, 0.14f, 1f) : Color.white;
    }

    private void UpdateCCCSaturationLabel(
        Vector3 anchorPos, Vector3 dir, float length,
        PullBoundState boundState, float sat, bool cancelling)
    {
        if (_continuousLabel == null) return;
        bool show = length > 0.005f;
        _continuousLabel.gameObject.SetActive(show);
        if (!show) return;

        Vector3 headPos = _camera.transform.position;
        Vector3 labelUp = Vector3.ProjectOnPlane(Vector3.up, dir);
        if (labelUp.sqrMagnitude < 0.001f) labelUp = _cardRoot.transform.up;
        labelUp.Normalize();

        float along = Mathf.Max(length * 0.5f, length - 0.05f);
        Vector3 labelPos = anchorPos + dir * along + labelUp * 0.042f;
        _continuousLabel.transform.position = labelPos;
        FaceHead(_continuousLabel.transform, labelPos, headPos);

        int pct = Mathf.RoundToInt(sat * 100f);
        if (cancelling)
        {
            _continuousLabel.text = "CANCELLING";
            _continuousLabel.fontSize = 0.20f;
            _continuousLabel.color = new Color(1f, 0.35f, 0.35f, 1f);
        }
        else if (boundState == PullBoundState.AboveMax)
        {
            _continuousLabel.text = "MAX S 100%";
            _continuousLabel.fontSize = 0.20f;
            _continuousLabel.color = new Color(1f, 0.92f, 0.42f, 1f);
        }
        else if (boundState == PullBoundState.BelowMin)
        {
            _continuousLabel.text = "MIN S 0%";
            _continuousLabel.fontSize = 0.20f;
            _continuousLabel.color = new Color(1f, 0.92f, 0.42f, 1f);
        }
        else
        {
            _continuousLabel.text = "S " + pct + "%";
            _continuousLabel.fontSize = 0.20f;
            _continuousLabel.color = Color.white;
        }
        UpdateLabelPill(_continuousLabel, cancelling ? LabelPillRedBg : LabelPillActiveBg);
    }

    private void UpdateCCCRadialArcs(
        Vector3 anchorPos, Vector3 cardRight, Vector3 cardUp, Vector3 cardOutward,
        float radius, bool visible, Color pureHueColor, bool cancelling)
    {
        if (!visible)
        {
            HideRadialArcs();
            return;
        }

        Vector3 headPos = _camera.transform.position;
        Color xTickColor = cancelling ? StringRedColor : new Color(0.95f, 0.97f, 1f, 0.80f);
        Color yTickColor = cancelling ? StringRedColor : new Color(0.92f, 0.89f, 0.72f, 0.85f);

        // X-Arc: Full Rainbow Hue 0°..360° across horizontal angle limit
        float xLimit = Mathf.Clamp(_horizontalMaxAngle, 15f, 90f);
        float xMinEdge = 90f - xLimit;
        float xMaxEdge = 90f + xLimit;
        _xArcLine.enabled = true;
        if (cancelling) DrawSemicircleArc(_xArcLine, anchorPos, cardRight, cardOutward, radius, StringRedColor, xLimit);
        else DrawSemicircleArcGradient(_xArcLine, anchorPos, cardRight, cardOutward, radius, GetCccHueGradient(), 0.0052f, xLimit);

        const int hueTickCount = 7;
        for (int i = 0; i < _xArcSpheres.Count; i++)
        {
            _xArcSpheres[i].SetActive(false);
            if (i < hueTickCount)
            {
                bool isMajor = i == 0 || i == 3 || i == 6;
                float tickAngle = Mathf.Lerp(xMinEdge, xMaxEdge, (float)i / (hueTickCount - 1));
                PlaceArcMarker(_xArcSpheres[i], _xArcSphereRenderers[i], _xArcTicks[i],
                    anchorPos, cardRight, cardOutward, radius, tickAngle, xTickColor, cancelling, useProtractor: true, isMajorEdge: isMajor);
            }
            else _xArcTicks[i].enabled = false;
        }
        for (int i = 0; i < _xArcLabels.Count; i++) _xArcLabels[i].gameObject.SetActive(false);

        Vector3 huePointerDir = PullStringEvaluator.DirectionFromAxisAngle(_lastXContinuousEval.AngleDegrees, cardRight, cardOutward);
        if (_xArcPointerBead != null)
        {
            _xArcPointerBead.SetActive(true);
            _xArcPointerBead.transform.position = anchorPos + huePointerDir * radius;
            _xArcPointerBead.transform.localScale = Vector3.one * 1.25f;
            SetRendererColor(_xArcPointerBeadRenderer, cancelling ? StringRedColor : pureHueColor, 0.55f);
        }

        if (_xContinuousReadout != null)
        {
            _xContinuousReadout.gameObject.SetActive(true);
            Vector3 pos = anchorPos + huePointerDir * (radius + 0.056f) - cardUp * 0.014f;
            _xContinuousReadout.transform.position = pos;
            FaceHead(_xContinuousReadout.transform, pos, headPos);
            _xContinuousReadout.text = "H " + Mathf.RoundToInt(_liveHue) + "°";
            _xContinuousReadout.fontSize = 0.19f;
            _xContinuousReadout.color = cancelling ? new Color(1f, 0.45f, 0.45f, 1f) : Color.white;
            UpdateLabelPill(_xContinuousReadout, cancelling ? LabelPillRedBg : LabelPillActiveBg);
        }

        // Y-Arc: Luminance 0% (Dark) -> 100% (Light) gradient across vertical angle limit
        float yLimit = Mathf.Clamp(_verticalMaxAngle, 15f, 90f);
        float yMinEdge = 90f - yLimit;
        float yMaxEdge = 90f + yLimit;
        _yArcLine.enabled = true;
        if (cancelling) DrawSemicircleArc(_yArcLine, anchorPos, cardUp, cardOutward, radius, StringRedColor, yLimit);
        else DrawSemicircleArcGradient(_yArcLine, anchorPos, cardUp, cardOutward, radius, GetCccLumGradient(), 0.0052f, yLimit);

        const int lumTickCount = 5;
        for (int i = 0; i < _yArcSpheres.Count; i++)
        {
            _yArcSpheres[i].SetActive(false);
            if (i < lumTickCount)
            {
                bool isMajor = i == 0 || i == 2 || i == 4;
                float tickAngle = Mathf.Lerp(yMinEdge, yMaxEdge, (float)i / (lumTickCount - 1));
                PlaceArcMarker(_yArcSpheres[i], _yArcSphereRenderers[i], _yArcTicks[i],
                    anchorPos, cardUp, cardOutward, radius, tickAngle, yTickColor, cancelling, useProtractor: true, isMajorEdge: isMajor);
            }
            else _yArcTicks[i].enabled = false;
        }

        string[] lumEnds = { "Dark", "Light" };
        float lumInset = Mathf.Min(8f, yLimit * 0.12f);
        float[] lumEndAngles = { yMinEdge + lumInset, yMaxEdge - lumInset };
        for (int i = 0; i < _yArcLabels.Count; i++)
        {
            if (i < 2)
            {
                var lbl = _yArcLabels[i];
                lbl.gameObject.SetActive(true);
                Vector3 d = PullStringEvaluator.DirectionFromAxisAngle(lumEndAngles[i], cardUp, cardOutward);
                Vector3 pos = anchorPos + d * (radius + 0.052f) + cardRight * 0.028f;
                lbl.transform.position = pos;
                FaceHead(lbl.transform, pos, headPos);
                lbl.text = lumEnds[i];
                lbl.fontSize = 0.16f;
                lbl.color = cancelling ? new Color(1f, 0.45f, 0.45f, 0.95f) : new Color(0.95f, 0.96f, 0.98f, 0.95f);
                UpdateLabelPill(lbl, cancelling ? LabelPillRedBg : LabelPillNormalBg);
            }
            else _yArcLabels[i].gameObject.SetActive(false);
        }

        Vector3 lumPointerDir = PullStringEvaluator.DirectionFromAxisAngle(_lastYCccEval.AngleDegrees, cardUp, cardOutward);
        if (_yArcPointerBead != null)
        {
            _yArcPointerBead.SetActive(true);
            _yArcPointerBead.transform.position = anchorPos + lumPointerDir * radius;
            _yArcPointerBead.transform.localScale = Vector3.one * 1.25f;
            Color lumColor = Color.Lerp(new Color(0.12f, 0.14f, 0.18f, 1f), Color.white, _liveLum);
            SetRendererColor(_yArcPointerBeadRenderer, cancelling ? StringRedColor : lumColor, 0.40f);
        }

        if (_yContinuousReadout != null)
        {
            _yContinuousReadout.gameObject.SetActive(true);
            Vector3 pos = anchorPos + lumPointerDir * (radius + 0.056f) + cardRight * 0.032f;
            _yContinuousReadout.transform.position = pos;
            FaceHead(_yContinuousReadout.transform, pos, headPos);
            _yContinuousReadout.text = "L " + Mathf.RoundToInt(_liveLum * 100f) + "%";
            _yContinuousReadout.fontSize = 0.19f;
            _yContinuousReadout.color = cancelling ? new Color(1f, 0.45f, 0.45f, 1f) : new Color(0.99f, 0.85f, 0.40f, 1f);
            UpdateLabelPill(_yContinuousReadout, cancelling ? LabelPillRedBg : LabelPillActiveBg);
        }
    }

    // -------------------------------------------------------------------------
    // RELEASE & ATOMIC MULTI-AXIS COMMIT
    // -------------------------------------------------------------------------

    private void EndPull(bool commit)
    {
        int slotIdx = _activeSlotIndex;
        _pulling = false;
        _activeSlotIndex = -1;
        RestoreRightInteractor();

        if (_cccColorMode)
        {
            bool saveColor = commit && !_cancelArmed;
            if (saveColor)
            {
                _savedHue = _liveHue;
                _savedSat = _liveSat;
                _savedLum = _liveLum;
                _hasCustomCccColor = true;
                SoundEffectsManager.PlayStringCommit(_cardSpawnPos);
            }
            else
            {
                _liveHue = _savedHue;
                _liveSat = _savedSat;
                _liveLum = _savedLum;
            }
            _cancelArmed = false;
            HideLengthDiscreteMarkers();
            HideRadialArcs();

            if (IsCardOpen && _cardReceded && _slots.Count > 0)
            {
                var cccSlot = _slots[0];
                Vector3 finalDir = saveColor && _lastContinuousLenEval.PullDirection.sqrMagnitude > 0.0004f
                    ? _lastContinuousLenEval.PullDirection
                    : _preGrabDir;
                float finalDist = PullStringEvaluator.ValueToDistance(_savedSat, _minContinuousPullDistance, _maxContinuousPullDistance, 0f, 1f);
                Vector3 finalPos = _activeAnchorTargetWorld + finalDir * finalDist;
                Vector3 visualAnchor = _cardGlideTargetPos + (_cardRoot.transform.rotation * cccSlot.AnchorTransform.localPosition);
                Vector3 visualVec = finalPos - visualAnchor;
                float visualDist = visualVec.magnitude;
                if (visualDist > 0.005f)
                {
                    Vector3 visualDir = visualVec / visualDist;
                    cccSlot.TeardropTransform.SetPositionAndRotation(finalPos, Quaternion.LookRotation(visualDir, Vector3.up));
                    cccSlot.IsSuspended = true;
                    cccSlot.SuspendedDistance = visualDist;
                    cccSlot.SuspendedLocalDir = Quaternion.Inverse(_cardRoot.transform.rotation) * visualDir;
                }
                else
                {
                    ResetSlotTeardropToPad(cccSlot);
                }
                UpdateCCCIdleVisuals();
            }
            else if (IsCardOpen && _slots.Count > 0)
            {
                ResetSlotTeardropToPad(_slots[0]);
                UpdateCCCIdleVisuals();
            }
            return;
        }

        if (_pinMode)
        {
            if (_pinPrefabs.Count == 0)
            {
                bool lengthSelecting = _lastDiscreteLenEval.State == PullStringState.Selecting;
                bool onNone = lengthSelecting && _lastDiscreteLenEval.ActiveRegion == 0;
                int catIndex = _lastDiscreteLenEval.ActiveRegion - 1;
                bool onCategory = lengthSelecting && catIndex >= 0 && catIndex < _pinCategories.Count;

                bool shouldDelete = commit && _cancelArmed && onNone &&
                                    SharedScenePins.Instance != null && SharedScenePins.Instance.IsSpawned;
                bool shouldSelectCategory = commit && !_cancelArmed && onCategory &&
                                            SharedScenePins.Instance != null && SharedScenePins.Instance.IsSpawned;

                _cancelArmed = false;
                HideLengthDiscreteMarkers();
                HideRadialArcs();

                if (shouldDelete)
                {
                    SharedScenePins.Instance.RequestVRDeletePin(_targetPinId);
                    SoundEffectsManager.PlayPinDelete(_cardSpawnPos);
                    CloseCard();
                    return;
                }

                if (shouldSelectCategory)
                {
                    _pinCommitWaiting = true;
                    _pinCommitDeadline = Time.unscaledTimeAsDouble + 4.0;
                    SharedScenePins.Instance.RequestVRSelectCategory(_targetPinId, _pinRevision, _pinCategories[catIndex]);
                    SoundEffectsManager.PlayStringCommit(_cardSpawnPos);
                }

                if (IsCardOpen && _slots.Count > 0)
                {
                    ResetSlotTeardropToPad(_slots[0]);
                    UpdatePinIdleVisuals();
                }
                return;
            }

            bool validPinRelease = commit && !_cancelArmed &&
                                   _lastDiscreteLenEval.State == PullStringState.Selecting &&
                                   !_pinPreviewBlocked &&
                                   _pinLiveEntry != null &&
                                   SharedScenePins.Instance != null &&
                                   SharedScenePins.Instance.IsSpawned;

            int commitFinish = Mathf.Clamp(_liveFinish ?? 0, 0, NetworkFurnitureCustomizer.FinishNames.Length - 1);
            var commitEntry = _pinLiveEntry;
            float commitYaw = _pinLiveWorldYaw;

            _cancelArmed = false;
            _pinPreviewBlocked = false;
            HideLengthDiscreteMarkers();
            HideRadialArcs();

            if (validPinRelease)
            {
                _pinCommitWaiting = true;
                _pinCommitDeadline = Time.unscaledTimeAsDouble + 5.0;
                SharedScenePins.Instance.RequestCommitPinSelection(
                    _targetPinId, _pinRevision, commitEntry.Id, commitYaw, commitFinish);
                SoundEffectsManager.PlayStringCommit(_cardSpawnPos);
            }
            else
            {
                ClearPinPreview();
                SetPinVisualHidden(false);
            }

            if (IsCardOpen && _slots.Count > 0)
            {
                ResetSlotTeardropToPad(_slots[0]);
                UpdatePinIdleVisuals();
            }
            return;
        }

        if (slotIdx < 0 || slotIdx >= _activeSlotCount || _target == null)
        {
            _cancelArmed = false;
            HideAllActivePullVisuals();
            return;
        }

        var slot = _slots[slotIdx];
        var spec = slot.Spec;
        bool validLength = spec.IsContinuousLength || _lastDiscreteLenEval.State == PullStringState.Selecting;
        bool shouldCommit = commit && !_cancelArmed && validLength;

        if (shouldCommit)
        {
            int? commitFinish = _liveFinish;
            int? commitTint = _liveTint;
            string commitModel = !_modelBlocked && _liveModelEntry != null ? _liveModelEntry.Id : "";
            float? commitSize = spec.IsContinuousLength ? Mathf.Clamp(_liveAppliedSize, NetworkFurnitureCustomizer.MinSize, NetworkFurnitureCustomizer.MaxSize) : (float?)null;
            float commitYaw = !_rotationBlocked ? _liveYawDelta : 0f;

            if (commitFinish.HasValue) { _optFinish = commitFinish.Value; _optDeadline = Time.unscaledTimeAsDouble + 1.5; }
            if (commitTint.HasValue) { _optTint = commitTint.Value; _optDeadline = Time.unscaledTimeAsDouble + 1.5; }
            if (!string.IsNullOrEmpty(commitModel) && _liveModelEntry != null) { _optModelName = _liveModelEntry.DisplayName; _optDeadline = Time.unscaledTimeAsDouble + 1.5; }
            if (commitSize.HasValue) { _optSize = commitSize.Value; _optDeadline = Time.unscaledTimeAsDouble + 1.5; }

            _target.RequestApplyComposite(commitFinish, commitTint, commitModel, commitSize, commitYaw, _liveSnapYaw);
            SoundEffectsManager.PlayStringCommit(_target.transform.position);
        }
        else
        {
            _target.ClearLocalCompositePreview();
        }

        _cancelArmed = false;
        _sizeBlocked = _modelBlocked = _rotationBlocked = false;
        HideLengthDiscreteMarkers();
        HideRadialArcs();

        if (IsCardOpen)
        {
            if (spec.IsContinuousLength && _cardReceded)
            {
                float finalSize = shouldCommit ? Mathf.Clamp(_liveAppliedSize, NetworkFurnitureCustomizer.MinSize, NetworkFurnitureCustomizer.MaxSize) : _preGrabSize;
                Vector3 finalDir = shouldCommit && _lastContinuousLenEval.PullDirection.sqrMagnitude > 0.0004f
                    ? _lastContinuousLenEval.PullDirection
                    : _preGrabDir;
                float finalDist = PullStringEvaluator.ValueToDistance(
                    finalSize, _minContinuousPullDistance, _maxContinuousPullDistance,
                    NetworkFurnitureCustomizer.MinSize, NetworkFurnitureCustomizer.MaxSize);
                Vector3 finalPos = _activeAnchorTargetWorld + finalDir * finalDist;
                Vector3 visualAnchor = _cardGlideTargetPos + (_cardRoot.transform.rotation * slot.AnchorTransform.localPosition);
                Vector3 visualVec = finalPos - visualAnchor;
                float visualDist = visualVec.magnitude;
                if (visualDist > 0.005f)
                {
                    Vector3 visualDir = visualVec / visualDist;
                    slot.TeardropTransform.SetPositionAndRotation(finalPos, Quaternion.LookRotation(visualDir, Vector3.up));
                    slot.IsSuspended = true;
                    slot.SuspendedDistance = visualDist;
                    slot.SuspendedLocalDir = Quaternion.Inverse(_cardRoot.transform.rotation) * visualDir;
                }
                else
                {
                    ResetSlotTeardropToPad(slot);
                }
            }
            else
            {
                ResetSlotTeardropToPad(slot);
            }
            UpdateIdleVisuals();
        }
    }

    private void ResetSlotTeardropToPad(TearSlot slot)
    {
        if (slot == null || _cardRoot == null) return;
        slot.IsSuspended = false;
        Vector3 cardOutward = -_cardRoot.transform.forward;
        slot.TeardropTransform.SetPositionAndRotation(
            slot.AnchorTransform.position,
            Quaternion.LookRotation(cardOutward, _cardRoot.transform.up));
        Color fallbackIdle = slot.Spec.IsContinuousLength ? TeardropContinuousColor : TeardropDiscreteColor;
        Color idleColor = GetPreferredKnobColor(fallbackIdle);
        SetRendererColor(slot.TeardropRenderer, idleColor, _hasCustomCccColor ? 0.20f : 0.14f);
    }

    private void HidePullString()
    {
        if (_stringRenderer != null) _stringRenderer.enabled = false;
        if (_stringHaloRenderer != null) _stringHaloRenderer.enabled = false;
    }

    private void SetPullStringVisual(Vector3 anchorPos, Vector3 tipPos, float length, Color knobColor, bool show)
    {
        if (!show || _stringRenderer == null)
        {
            HidePullString();
            return;
        }

        float coreWidth = Mathf.Max(0.0032f, 0.008f / (1f + length * 0.55f));
        Color endColor = knobColor;
        Color startColor = Color.Lerp(knobColor, Color.white, 0.58f);
        startColor.a = knobColor.a * 0.85f;

        _stringRenderer.enabled = true;
        _stringRenderer.SetPosition(0, anchorPos);
        _stringRenderer.SetPosition(1, tipPos);
        _stringRenderer.widthMultiplier = coreWidth;
        var coreGrad = new Gradient();
        coreGrad.SetKeys(
            new[] { new GradientColorKey(startColor, 0f), new GradientColorKey(endColor, 1f) },
            new[] { new GradientAlphaKey(startColor.a, 0f), new GradientAlphaKey(endColor.a, 1f) });
        _stringRenderer.SetPropertyBlock(null);
        _stringRenderer.colorGradient = coreGrad;

        if (_stringHaloRenderer != null)
        {
            _stringHaloRenderer.enabled = true;
            _stringHaloRenderer.SetPosition(0, anchorPos);
            _stringHaloRenderer.SetPosition(1, tipPos);
            _stringHaloRenderer.widthMultiplier = coreWidth * 2.8f;
            var haloGrad = new Gradient();
            haloGrad.SetKeys(
                new[] { new GradientColorKey(startColor, 0f), new GradientColorKey(endColor, 1f) },
                new[] { new GradientAlphaKey(0.22f, 0f), new GradientAlphaKey(0.32f, 1f) });
            _stringHaloRenderer.SetPropertyBlock(null);
            _stringHaloRenderer.colorGradient = haloGrad;
        }
    }

    private void HideAllActivePullVisuals()
    {
        HidePullString();
        if (_continuousLabel != null) _continuousLabel.gameObject.SetActive(false);
        HideLengthDiscreteMarkers();
        HideRadialArcs();
    }

    private void HideLengthDiscreteMarkers()
    {
        for (int i = 0; i < _lengthSpheres.Count; i++)
        {
            _lengthSpheres[i].SetActive(false);
            _lengthTicks[i].enabled = false;
            _lengthLabels[i].gameObject.SetActive(false);
        }
    }

    private void HideRadialArcs()
    {
        if (_xArcPointerBead != null) _xArcPointerBead.SetActive(false);
        if (_yArcPointerBead != null) _yArcPointerBead.SetActive(false);
        if (_xArcLine != null) _xArcLine.enabled = false;
        if (_yArcLine != null) _yArcLine.enabled = false;
        if (_xContinuousReadout != null) _xContinuousReadout.gameObject.SetActive(false);
        if (_yContinuousReadout != null) _yContinuousReadout.gameObject.SetActive(false);
        HideArcPool(_xArcSpheres, _xArcTicks, _xArcLabels);
        HideArcPool(_yArcSpheres, _yArcTicks, _yArcLabels);
    }

    private static void HideArcPool(List<GameObject> spheres, List<LineRenderer> ticks, List<TMPro.TextMeshPro> labels)
    {
        for (int i = 0; i < spheres.Count; i++) spheres[i].SetActive(false);
        for (int i = 0; i < ticks.Count; i++) ticks[i].enabled = false;
        for (int i = 0; i < labels.Count; i++) labels[i].gameObject.SetActive(false);
    }

    // -------------------------------------------------------------------------
    // WIDGET CONSTRUCTION & HELPERS
    // -------------------------------------------------------------------------

    private void EnsureWidgetBuilt()
    {
        if (_widgetRoot != null) return;

        Material litMat = GetLitMaterial();
        Material lineMat = GetLineMaterial();

        _widgetRoot = new GameObject("VRFurniturePullWidget");
        _cardRoot = new GameObject("BusinessCard");
        _cardRoot.transform.SetParent(_widgetRoot.transform, false);

        // 1. Card body (Vanilla Custard, mesh dynamically swaps between Standard / Dual / Plus)
        var body = new GameObject("CardBody");
        body.transform.SetParent(_cardRoot.transform, false);
        _cardBodyFilter = body.AddComponent<MeshFilter>();
        _cardBodyFilter.sharedMesh = FurnitureHandleMeshes.BusinessCardMesh;
        _cardBodyRenderer = body.AddComponent<MeshRenderer>();
        _cardBodyRenderer.sharedMaterial = litMat;
        SetRendererColor(_cardBodyRenderer, CardSurfaceColor);

        // 2. Mini display group (Light Custard screen with dark high-contrast typography)
        var displayGo = new GameObject("MiniDisplayGroup");
        displayGo.transform.SetParent(_cardRoot.transform, false);
        _miniDisplayRoot = displayGo.transform;

        var screen = new GameObject("MiniDisplayScreen");
        screen.transform.SetParent(_miniDisplayRoot, false);
        screen.transform.localPosition = new Vector3(0f, 0f, -0.0056f);
        screen.AddComponent<MeshFilter>().sharedMesh = FurnitureHandleMeshes.MiniDisplayMesh;
        _miniDisplayRenderer = screen.AddComponent<MeshRenderer>();
        _miniDisplayRenderer.sharedMaterial = litMat;
        SetRendererColor(_miniDisplayRenderer, DisplayNormalBg);

        _miniDisplayTitle = CreateWorldText("MiniDisplayTitle", _miniDisplayRoot,
            new Vector3(0f, 0.044f, -0.0078f), new Vector2(0.124f, 0.026f), 0.145f, DisplayTitleColor);
        _miniDisplayTitle.fontStyle = TMPro.FontStyles.Bold;

        _miniDisplayValue = CreateWorldText("MiniDisplayValue", _miniDisplayRoot,
            new Vector3(0f, -0.010f, -0.0078f), new Vector2(0.124f, 0.084f), 0.15f, DisplayTextColor);
        _miniDisplayValue.fontStyle = TMPro.FontStyles.Bold;

        // 3. Pooled Tear Slots (up to 4 for Plus Card)
        for (int i = 0; i < MaxTearSlots; i++)
        {
            var pad = new GameObject("AnchorPad_" + i);
            pad.transform.SetParent(_cardRoot.transform, false);
            pad.AddComponent<MeshFilter>().sharedMesh = FurnitureHandleMeshes.AnchorPadMesh;
            var padRenderer = pad.AddComponent<MeshRenderer>();
            padRenderer.sharedMaterial = litMat;
            SetRendererColor(padRenderer, AnchorPadColor);
            _padRenderers.Add(padRenderer);

            var anchorGo = new GameObject("StringAnchor_" + i);
            anchorGo.transform.SetParent(_cardRoot.transform, false);

            var dropGo = new GameObject("TeardropHandle_" + i);
            dropGo.transform.SetParent(_widgetRoot.transform, false);
            dropGo.AddComponent<MeshFilter>().sharedMesh = FurnitureHandleMeshes.TeardropMesh;
            var dropRenderer = dropGo.AddComponent<MeshRenderer>();
            dropRenderer.sharedMaterial = litMat;
            var collider = dropGo.AddComponent<SphereCollider>();
            collider.isTrigger = true;
            collider.center = new Vector3(0f, 0f, FurnitureHandleMeshes.TeardropLength * 0.55f);
            collider.radius = 0.055f;
            var handle = dropGo.AddComponent<FurnitureControlHandle>();

            pad.SetActive(false);
            dropGo.SetActive(false);

            _slots.Add(new TearSlot
            {
                Index = i,
                PadObject = pad,
                AnchorTransform = anchorGo.transform,
                TeardropTransform = dropGo.transform,
                TeardropRenderer = dropRenderer,
                Handle = handle
            });
        }

        // 4. Shared active string, halo, arcs, floating pill labels & arc pointer beads
        _stringHaloRenderer = CreateLine("PullStringHalo", lineMat, 2);
        _stringRenderer = CreateLine("PullString", lineMat, 2);
        _xArcLine = CreateLine("HorizontalArc", lineMat, ArcSegments + 1);
        _yArcLine = CreateLine("VerticalArc", lineMat, ArcSegments + 1);

        _continuousLabel = CreateWorldText("ContinuousValueLabel", _widgetRoot.transform,
            Vector3.zero, new Vector2(0.24f, 0.06f), 0.20f, Color.white, withPill: true);
        _continuousLabel.fontStyle = TMPro.FontStyles.Bold;
        _continuousLabel.gameObject.SetActive(false);

        _xContinuousReadout = CreateWorldText("XContinuousReadout", _widgetRoot.transform,
            Vector3.zero, new Vector2(0.22f, 0.05f), 0.19f, Color.white, withPill: true);
        _xContinuousReadout.fontStyle = TMPro.FontStyles.Bold;
        _xContinuousReadout.gameObject.SetActive(false);

        _yContinuousReadout = CreateWorldText("YContinuousReadout", _widgetRoot.transform,
            Vector3.zero, new Vector2(0.22f, 0.05f), 0.19f, Color.white, withPill: true);
        _yContinuousReadout.fontStyle = TMPro.FontStyles.Bold;
        _yContinuousReadout.gameObject.SetActive(false);

        _xArcPointerBead = CreateMarkerSphere("XArcPointerBead", litMat, out _xArcPointerBeadRenderer);
        _yArcPointerBead = CreateMarkerSphere("YArcPointerBead", litMat, out _yArcPointerBeadRenderer);
    }

    private void EnsureLengthPoolSize(int count)
    {
        Material litMat = GetLitMaterial();
        Material lineMat = GetLineMaterial();
        while (_lengthSpheres.Count < count)
        {
            int idx = _lengthSpheres.Count;
            _lengthSpheres.Add(CreateMarkerSphere("LengthSphere_" + idx, litMat, out var renderer));
            _lengthSphereRenderers.Add(renderer);
            _lengthTicks.Add(CreateLine("LengthTick_" + idx, lineMat, 2));

            var label = CreateWorldText("LengthLabel_" + idx, _widgetRoot.transform,
                Vector3.zero, new Vector2(0.18f, 0.05f), 0.19f, Color.white, withPill: true);
            label.fontStyle = TMPro.FontStyles.Bold;
            label.gameObject.SetActive(false);
            _lengthLabels.Add(label);
        }
    }

    private void EnsureArcPools()
    {
        int xSlots = Mathf.Max(12, _maxModelsPerSide * 2 + 2);
        EnsureAxisPool(_xArcSpheres, _xArcSphereRenderers, _xArcTicks, _xArcLabels, "XArc", xSlots);
        EnsureAxisPool(_yArcSpheres, _yArcSphereRenderers, _yArcTicks, _yArcLabels, "YArc", 10);
    }

    private void EnsureAxisPool(
        List<GameObject> spheres, List<MeshRenderer> renderers, List<LineRenderer> ticks, List<TMPro.TextMeshPro> labels,
        string prefix, int count)
    {
        Material litMat = GetLitMaterial();
        Material lineMat = GetLineMaterial();
        while (spheres.Count < count)
        {
            int idx = spheres.Count;
            spheres.Add(CreateMarkerSphere(prefix + "Sphere_" + idx, litMat, out var renderer));
            renderers.Add(renderer);
            ticks.Add(CreateLine(prefix + "Tick_" + idx, lineMat, 2));

            var label = CreateWorldText(prefix + "Label_" + idx, _widgetRoot.transform,
                Vector3.zero, new Vector2(0.20f, 0.05f), 0.16f, Color.white, withPill: true);
            label.fontStyle = TMPro.FontStyles.Bold;
            label.gameObject.SetActive(false);
            labels.Add(label);
        }
    }

    private LineRenderer CreateLine(string name, Material mat, int positionCount)
    {
        var go = new GameObject(name);
        go.transform.SetParent(_widgetRoot.transform, false);
        var line = go.AddComponent<LineRenderer>();
        line.sharedMaterial = mat;
        line.positionCount = positionCount;
        line.useWorldSpace = true;
        line.alignment = LineAlignment.View;
        line.startWidth = 1f;
        line.endWidth = 1f;
        line.numCapVertices = 4;
        line.enabled = false;
        return line;
    }

    private GameObject CreateMarkerSphere(string name, Material litMat, out MeshRenderer renderer)
    {
        var sphereGo = new GameObject(name);
        sphereGo.transform.SetParent(_widgetRoot.transform, false);
        sphereGo.AddComponent<MeshFilter>().sharedMesh = FurnitureHandleMeshes.SeparatorSphereMesh;
        renderer = sphereGo.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = litMat;
        sphereGo.SetActive(false);
        return sphereGo;
    }

    private TMPro.TextMeshPro CreateWorldText(
        string name, Transform parent, Vector3 localPos, Vector2 size, float fontSize, Color color, bool withPill = false)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localRotation = Quaternion.identity;

        var tmp = go.AddComponent<TMPro.TextMeshPro>();
        if (_font != null) tmp.font = _font;
        tmp.fontSize = fontSize;
        tmp.enableAutoSizing = false;
        tmp.alignment = TMPro.TextAlignmentOptions.Center;
        tmp.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
        tmp.overflowMode = TMPro.TextOverflowModes.Overflow;
        tmp.color = color;
        tmp.rectTransform.sizeDelta = size;

        if (withPill)
        {
            EnsureLabelPillSprite();
            var pillGo = new GameObject("PillBg");
            pillGo.transform.SetParent(go.transform, false);
            pillGo.transform.localPosition = new Vector3(0f, 0f, 0.002f);
            var sr = pillGo.AddComponent<SpriteRenderer>();
            sr.sprite = _labelPillSprite;
            sr.drawMode = SpriteDrawMode.Sliced;
            sr.color = LabelPillNormalBg;
            sr.sortingOrder = -1;
            _labelPills[tmp] = sr;
        }

        return tmp;
    }

    private void UpdateLabelPill(TMPro.TextMeshPro label, Color bgColor)
    {
        if (label == null || !_labelPills.TryGetValue(label, out var sr) || sr == null) return;
        if (string.IsNullOrEmpty(label.text))
        {
            sr.enabled = false;
            return;
        }

        sr.enabled = true;
        sr.color = bgColor;
        label.ForceMeshUpdate();
        Bounds b = label.textBounds;
        float w = b.size.x > 0.001f ? b.size.x : label.GetPreferredValues(label.text).x;
        float h = b.size.y > 0.001f ? b.size.y : label.GetPreferredValues(label.text).y;
        sr.size = new Vector2(Mathf.Max(0.028f, w + 0.016f), Mathf.Max(0.018f, h + 0.009f));
    }

    private void EnsureLabelPillSprite()
    {
        if (_labelPillSprite != null) return;
        const int size = 64;
        const int radius = 18;
        _labelPillTex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "VRLabelPillRounded",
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
        _labelPillTex.SetPixels32(pixels);
        _labelPillTex.Apply(false, true);
        _labelPillSprite = Sprite.Create(
            _labelPillTex,
            new Rect(0f, 0f, size, size),
            new Vector2(0.5f, 0.5f),
            2000f,
            0u,
            SpriteMeshType.FullRect,
            new Vector4(radius, radius, radius, radius));
    }

    private void DrawSemicircleArcGradient(
        LineRenderer line, Vector3 center, Vector3 axisDir, Vector3 outwardDir, float radius, Gradient gradient, float width = 0.0045f, float maxHalfAngle = 90f)
    {
        if (line == null) return;
        float limit = Mathf.Clamp(maxHalfAngle, 15f, 90f);
        float minEdge = 90f - limit;
        float maxEdge = 90f + limit;
        line.positionCount = ArcSegments + 1;
        for (int i = 0; i <= ArcSegments; i++)
        {
            float angle = Mathf.Lerp(minEdge, maxEdge, (float)i / ArcSegments);
            Vector3 dir = PullStringEvaluator.DirectionFromAxisAngle(angle, axisDir, outwardDir);
            line.SetPosition(i, center + dir * radius);
        }
        line.widthMultiplier = width;
        line.SetPropertyBlock(null);
        line.colorGradient = gradient;
    }

    private Gradient GetCccHueGradient()
    {
        if (_cccHueGradient != null) return _cccHueGradient;
        _cccHueGradient = new Gradient();
        _cccHueGradient.SetKeys(
            new[]
            {
                new GradientColorKey(PullStringEvaluator.HslToRgb(0f, 1f, 0.5f), 0.00f),
                new GradientColorKey(PullStringEvaluator.HslToRgb(60f, 1f, 0.5f), 0.17f),
                new GradientColorKey(PullStringEvaluator.HslToRgb(120f, 1f, 0.5f), 0.33f),
                new GradientColorKey(PullStringEvaluator.HslToRgb(180f, 1f, 0.5f), 0.50f),
                new GradientColorKey(PullStringEvaluator.HslToRgb(240f, 1f, 0.5f), 0.67f),
                new GradientColorKey(PullStringEvaluator.HslToRgb(300f, 1f, 0.5f), 0.83f),
                new GradientColorKey(PullStringEvaluator.HslToRgb(360f, 1f, 0.5f), 1.00f)
            },
            new[] { new GradientAlphaKey(0.95f, 0f), new GradientAlphaKey(0.95f, 1f) });
        return _cccHueGradient;
    }

    private Gradient GetCccLumGradient()
    {
        if (_cccLumGradient != null) return _cccLumGradient;
        _cccLumGradient = new Gradient();
        _cccLumGradient.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(0.08f, 0.10f, 0.14f, 1f), 0.00f),
                new GradientColorKey(new Color(0.55f, 0.60f, 0.66f, 1f), 0.50f),
                new GradientColorKey(Color.white, 1.00f)
            },
            new[] { new GradientAlphaKey(0.95f, 0f), new GradientAlphaKey(0.95f, 1f) });
        return _cccLumGradient;
    }

    private static void FaceHead(Transform t, Vector3 pos, Vector3 headPos)
    {
        Vector3 headToLabel = pos - headPos;
        if (headToLabel.sqrMagnitude > 0.0001f) t.rotation = Quaternion.LookRotation(headToLabel.normalized, Vector3.up);
    }

    private static string FormatRotationStep(float yawDegrees)
    {
        int deg = Mathf.RoundToInt(yawDegrees);
        if (deg == 0) return "0°";
        return deg < 0 ? "L " + Mathf.Abs(deg) + "°" : "R " + deg + "°";
    }

    private static string ShortenLabel(string text, int maxChars)
    {
        if (string.IsNullOrEmpty(text) || text.Length <= maxChars) return text ?? "";
        return text.Substring(0, maxChars - 1) + ".";
    }

    private void RestoreRightInteractor()
    {
        if (_rightSuppressed)
        {
            if (_rightInteractor != null) _rightInteractor.enabled = _rightWasEnabled;
            _rightSuppressed = false;
        }
    }

    private Material GetLitMaterial()
    {
        if (_handleMaterial != null) return _handleMaterial;
        if (_runtimeLitMat == null)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            _runtimeLitMat = new Material(shader) { name = "RuntimeFurnitureHandleLit" };
            _runtimeLitMat.SetFloat("_Smoothness", 0.58f);
            _runtimeLitMat.SetFloat("_Metallic", 0.12f);
            _runtimeLitMat.EnableKeyword("_EMISSION");
        }
        return _runtimeLitMat;
    }

    private Material GetUnlitMaterial()
    {
        if (_ropeMaterial != null) return _ropeMaterial;
        if (_target != null && _target.RopeMaterial != null) return _target.RopeMaterial;
        if (_runtimeUnlitMat == null)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");
            _runtimeUnlitMat = new Material(shader) { name = "RuntimeFurnitureStringUnlit" };
        }
        return _runtimeUnlitMat;
    }

    private Material GetLineMaterial()
    {
        if (_runtimeLineMat == null)
        {
            Shader shader = Shader.Find("Sprites/Default")
                ?? Shader.Find("Universal Render Pipeline/Particles/Unlit")
                ?? Shader.Find("Universal Render Pipeline/Unlit");
            _runtimeLineMat = new Material(shader) { name = "RuntimeFurnitureLineVertexColor" };
        }
        return _runtimeLineMat;
    }

    private void SetRendererColor(Renderer renderer, Color color, float emissionStrength = 0f)
    {
        if (renderer == null) return;
        if (renderer is LineRenderer line)
        {
            line.SetPropertyBlock(null);
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(color, 0f), new GradientColorKey(color, 1f) },
                new[] { new GradientAlphaKey(color.a, 0f), new GradientAlphaKey(color.a, 1f) });
            line.colorGradient = grad;
            return;
        }

        _propBlock.Clear();
        _propBlock.SetColor("_BaseColor", color);
        _propBlock.SetColor("_Color", color);
        _propBlock.SetColor("_EmissionColor", color * emissionStrength);
        renderer.SetPropertyBlock(_propBlock);
    }

    private void OnApplicationFocus(bool focused) { if (!focused && LocalVR && _pulling) EndPull(commit: false); }
    private void OnDisable() { CloseCard(); DisableInput(); }

    public override void OnNetworkDespawn()
    {
        CloseCard();
        DisableInput();
        DestroyWidget();
    }

    public override void OnDestroy()
    {
        CloseCard();
        DestroyWidget();
        _spawnButton?.Dispose();
        _gripButton?.Dispose();
        _cycleNextButton?.Dispose();
        _cyclePrevButton?.Dispose();
        if (_runtimeLitMat != null) Destroy(_runtimeLitMat);
        if (_runtimeUnlitMat != null) Destroy(_runtimeUnlitMat);
        if (_runtimeLineMat != null) Destroy(_runtimeLineMat);
        if (_labelPillSprite != null) Destroy(_labelPillSprite);
        if (_labelPillTex != null) Destroy(_labelPillTex);
        base.OnDestroy();
    }

    private void DestroyWidget()
    {
        if (_widgetRoot != null) Destroy(_widgetRoot);
        _widgetRoot = null;
        _cardRoot = null;
        _cardBodyFilter = null;
        _cardBodyRenderer = null;
        _miniDisplayRoot = null;
        _miniDisplayRenderer = null;
        _miniDisplayTitle = null;
        _miniDisplayValue = null;
        _stringRenderer = null;
        _stringHaloRenderer = null;
        _xArcLine = null;
        _yArcLine = null;
        _continuousLabel = null;
        _xContinuousReadout = null;
        _yContinuousReadout = null;
        _xArcPointerBead = null;
        _xArcPointerBeadRenderer = null;
        _yArcPointerBead = null;
        _yArcPointerBeadRenderer = null;
        _labelPills.Clear();
        _slots.Clear();
        _padRenderers.Clear();
        _lengthSpheres.Clear();
        _lengthSphereRenderers.Clear();
        _lengthTicks.Clear();
        _lengthLabels.Clear();
        _xArcSpheres.Clear();
        _xArcSphereRenderers.Clear();
        _xArcTicks.Clear();
        _xArcLabels.Clear();
        _yArcSpheres.Clear();
        _yArcSphereRenderers.Clear();
        _yArcTicks.Clear();
        _yArcLabels.Clear();
    }

#if UNITY_EDITOR
    [ContextMenu("Save Tuning to XR Origin Prefab")]
    private void SaveTuningToXROriginPrefab()
    {
        const string prefabPath = "Assets/Prefabs/XR Origin (XR Rig).prefab";
        var root = UnityEditor.PrefabUtility.LoadPrefabContents(prefabPath);
        if (root == null)
        {
            Debug.LogError($"[FurnitureHandleInteractor] Could not load prefab at '{prefabPath}'.", this);
            return;
        }
        try
        {
            var dst = root.GetComponentInChildren<FurnitureHandleInteractor>(true);
            if (dst == null)
            {
                Debug.LogError($"[FurnitureHandleInteractor] No FurnitureHandleInteractor found on '{prefabPath}'.", this);
                return;
            }

            dst._spawnForwardDistance = _spawnForwardDistance;
            dst._spawnHeightBelowHead = _spawnHeightBelowHead;
            dst._spawnPitchAngleOffset = _spawnPitchAngleOffset;
            dst._useFixedSpawnPitch = _useFixedSpawnPitch;
            dst._fixedSpawnPitchAngle = _fixedSpawnPitchAngle;
            dst._autoCloseCardDistance = _autoCloseCardDistance;
            dst._autoCloseTargetDistance = _autoCloseTargetDistance;

            dst._deadzone = _deadzone;
            dst._regionStep = _regionStep;
            dst._maxDiscretePullDistance = _maxDiscretePullDistance;
            dst._invalidPushThreshold = _invalidPushThreshold;
            dst._cancelSupinationAngle = _cancelSupinationAngle;
            dst._cancelExitSupinationAngle = _cancelExitSupinationAngle;

            dst._horizontalMaxAngle = _horizontalMaxAngle;
            dst._verticalMaxAngle = _verticalMaxAngle;
            dst._angleCenterHalfBand = _angleCenterHalfBand;
            dst._coneCenterDeadzone = _coneCenterDeadzone;
            dst._continuousAngleCenterHalfBand = _continuousAngleCenterHalfBand;
            dst._minArcRadius = _minArcRadius;
            dst._maxArcRadius = _maxArcRadius;
            dst._fixedArcRadius = _fixedArcRadius;

            dst._minContinuousPullDistance = _minContinuousPullDistance;
            dst._maxContinuousPullDistance = _maxContinuousPullDistance;
            dst._continuousCardRecedeMultiplier = _continuousCardRecedeMultiplier;
            dst._continuousCardMaxRecedeDistance = _continuousCardMaxRecedeDistance;
            dst._cardGlideDuration = _cardGlideDuration;

            UnityEditor.EditorUtility.SetDirty(dst);
            UnityEditor.PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            UnityEditor.AssetDatabase.SaveAssets();
            Debug.Log($"[FurnitureHandleInteractor] Saved pull-string tuning parameters to '{prefabPath}'.", this);
        }
        finally
        {
            UnityEditor.PrefabUtility.UnloadPrefabContents(root);
        }
    }
#endif
}