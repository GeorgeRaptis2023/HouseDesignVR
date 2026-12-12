using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

public class SoundEffectsManager : MonoBehaviour
{
    #region 1. Inspector & Fields

    [Header("Pool & Master Mixing")]
    [SerializeField, Min(4)] private int _poolSize = 12;
    [SerializeField, Range(0f, 1f)] private float _sfxMasterVolume = 0.85f;
    [SerializeField] private float _typingMinInterval = 0.045f;
    [SerializeField] private float _worldMinInterval = 0.06f;

    [Header("Ambience (Layer 1: Indoor Wind + Layer 2: Wii Music)")]
    [SerializeField, Tooltip("Play the ambient layers automatically on start.")]
    private bool _playAmbienceOnStart = true;
    [SerializeField, Tooltip("Keyboard shortcut to toggle the ambient layers.")]
    private Key _ambienceToggleKey = Key.N;
    [SerializeField] private AudioClip _indoorAirLoop;
    [SerializeField, Range(0f, 1f)] private float _indoorAirVolume = 0.10f;
    [SerializeField] private AudioClip _musicLoop;
    [SerializeField, Range(0f, 1f)] private float _musicVolume = 0.16f;
    [SerializeField] private float _musicDuckCutoff = 1600f;

    [Header("UI & Menu Clips (2D)")]
    [SerializeField] private AudioClip[] _uiClickClips;
    [SerializeField] private AudioClip[] _uiHoverClips;
    [SerializeField] private AudioClip _menuOpenClip;
    [SerializeField] private AudioClip _menuCloseClip;
    [SerializeField] private AudioClip _cardToggleClip;
    [SerializeField] private AudioClip _modeToggleClip;
    [SerializeField] private AudioClip[] _typingClips;
    [SerializeField] private AudioClip _sendToVrClip;
    [SerializeField] private AudioClip _vrConnectedClip;

    [Header("World & Interaction Clips (3D)")]
    [SerializeField] private AudioClip _pinPlaceClip;
    [SerializeField] private AudioClip _notePublishClip;
    [SerializeField] private AudioClip _vrTeleportClip;
    [SerializeField] private AudioClip _objectGrabClip;
    [SerializeField] private AudioClip _objectPlaceClip;
    [SerializeField] private AudioClip _objectImpactClip;
    [SerializeField] private AudioClip _wallPaintClip;
    [SerializeField] private AudioClip _lightToggleClip;
    [SerializeField] private AudioClip _errorClip;

    private readonly List<AudioSource> _pool = new List<AudioSource>();
    private readonly Dictionary<AudioClip, double> _lastWorldPlayAt = new Dictionary<AudioClip, double>();
    private readonly Dictionary<SoundCue, double> _lastCuePlayAt = new Dictionary<SoundCue, double>();

    private AudioSource _uiSource;
    private AudioSource _ambienceSource;
    private AudioSource _musicSource;
    private AudioLowPassFilter _musicFilter;
    private InputAction _ambienceToggleAction;

    private int _nextPoolIndex;
    private float _nextTypingTime;
    private float _nextErrorTime;

    public static SoundEffectsManager Instance { get; private set; }
    public SoundLibrary Library => null;
    public bool IsAmbiencePlaying =>
        (_ambienceSource != null && _ambienceSource.isPlaying) ||
        (_musicSource != null && _musicSource.isPlaying);

    #endregion

    #region 2. Lifecycle & Input

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);
            return;
        }
        Instance = this;
        InitializeSources();

        _ambienceToggleAction = new InputAction(
            "Toggle Ambience",
            InputActionType.Button,
            "<Keyboard>/" + _ambienceToggleKey.ToString());
        _ambienceToggleAction.performed += OnAmbienceTogglePressed;
    }

    private void Start()
    {
        if (_playAmbienceOnStart)
        {
            SetAmbienceEnabled(true);
        }
    }

    private void OnEnable()
    {
        _ambienceToggleAction?.Enable();
    }

    private void OnDisable()
    {
        _ambienceToggleAction?.Disable();
    }

    private void Update()
    {
        UpdateMusicDucking();
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (_ambienceToggleAction != null)
        {
            _ambienceToggleAction.performed -= OnAmbienceTogglePressed;
            _ambienceToggleAction.Dispose();
        }
    }

    private void OnAmbienceTogglePressed(InputAction.CallbackContext context)
    {
        var system = EventSystem.current;
        if (system != null &&
            system.currentSelectedGameObject != null &&
            system.currentSelectedGameObject.GetComponent<TMP_InputField>() != null)
        {
            return;
        }
        ToggleAmbience();
    }

    private void InitializeSources()
    {
        var root = new GameObject("AudioPool");
        root.transform.SetParent(transform, false);

        for (int i = 0; i < Mathf.Max(4, _poolSize); i++)
        {
            var slot = new GameObject("SFX_" + i);
            slot.transform.SetParent(root.transform, false);
            var source = slot.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = false;
            source.spatialBlend = 0.85f;
            source.rolloffMode = AudioRolloffMode.Logarithmic;
            source.minDistance = 2f;
            source.maxDistance = 35f;
            _pool.Add(source);
        }

        _uiSource = Create2DSource(root.transform, "UI_Audio", false);
        _ambienceSource = Create2DSource(root.transform, "Ambience_Audio", true);
        _musicSource = Create2DSource(root.transform, "Music_Audio", true);

        _musicFilter = _musicSource.gameObject.AddComponent<AudioLowPassFilter>();
        _musicFilter.cutoffFrequency = 22000f;
    }

    private static AudioSource Create2DSource(Transform parent, string name, bool loop)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var source = go.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.loop = loop;
        source.spatialBlend = 0f;
        return source;
    }

    #endregion

    #region 3. Ambience & Low-Pass Ducking

    public void SetAmbienceEnabled(bool enabled)
    {
        if (!enabled)
        {
            if (_ambienceSource != null && _ambienceSource.isPlaying) _ambienceSource.Stop();
            if (_musicSource != null && _musicSource.isPlaying) _musicSource.Stop();
            return;
        }

        if (_ambienceSource != null && _indoorAirLoop != null)
        {
            _ambienceSource.clip = _indoorAirLoop;
            _ambienceSource.volume = _indoorAirVolume;
            _ambienceSource.pitch = 1f;
            if (!_ambienceSource.isPlaying) _ambienceSource.Play();
        }

        if (_musicSource != null && _musicLoop != null)
        {
            _musicSource.clip = _musicLoop;
            _musicSource.volume = _musicVolume;
            _musicSource.pitch = 1f;
            if (!_musicSource.isPlaying) _musicSource.Play();
        }
    }

    public void ToggleAmbience()
    {
        SetAmbienceEnabled(!IsAmbiencePlaying);
    }

    private void UpdateMusicDucking()
    {
        if (_musicFilter == null || _musicSource == null || !_musicSource.isPlaying) return;

        float targetCutoff = PCFurnitureMenu.IsOpen ? _musicDuckCutoff : 22000f;
        float t = 1f - Mathf.Exp(-8f * Time.unscaledDeltaTime);
        _musicFilter.cutoffFrequency = Mathf.Lerp(_musicFilter.cutoffFrequency, targetCutoff, t);
    }

    #endregion

    #region 4. Core Playback & Pool

    private void PlayClip2D(AudioClip[] clips, float volume, float pitchBase, float pitchSpread)
    {
        if (clips == null || clips.Length == 0) return;
        PlayClip2D(clips[Random.Range(0, clips.Length)], volume, pitchBase, pitchSpread);
    }

    private void PlayClip2D(AudioClip clip, float volume, float pitchBase, float pitchSpread)
    {
        if (_uiSource == null || clip == null) return;
        _uiSource.pitch = pitchBase + Random.Range(-pitchSpread, pitchSpread);
        _uiSource.PlayOneShot(clip, volume * _sfxMasterVolume);
    }

    private void PlayClipAt(AudioClip clip, Vector3 worldPosition, float volume, float pitchSpread)
    {
        if (clip == null || _pool.Count == 0) return;

        double now = Time.unscaledTimeAsDouble;
        if (_worldMinInterval > 0f &&
            _lastWorldPlayAt.TryGetValue(clip, out double last) &&
            now - last < _worldMinInterval)
        {
            return;
        }
        _lastWorldPlayAt[clip] = now;

        AudioSource source = AcquirePoolSource();
        source.transform.position = worldPosition;
        source.spatialBlend = 0.9f;
        source.minDistance = 2f;
        source.maxDistance = 30f;
        source.pitch = 1f + Random.Range(-pitchSpread, pitchSpread);
        source.volume = Mathf.Clamp01(volume * _sfxMasterVolume);
        source.clip = clip;
        source.Play();
    }

    private AudioSource AcquirePoolSource()
    {
        for (int i = 0; i < _pool.Count; i++)
        {
            int idx = (_nextPoolIndex + i) % _pool.Count;
            if (!_pool[idx].isPlaying)
            {
                _nextPoolIndex = (idx + 1) % _pool.Count;
                return _pool[idx];
            }
        }
        AudioSource fallback = _pool[_nextPoolIndex];
        _nextPoolIndex = (_nextPoolIndex + 1) % _pool.Count;
        return fallback;
    }

    public static float ComputeMoveLoopGain(float speed, float minSpeed, float maxSpeed)
    {
        if (float.IsNaN(speed) || float.IsInfinity(speed) || speed <= minSpeed) return 0f;
        float span = Mathf.Max(0.001f, maxSpeed - minSpeed);
        return Mathf.Clamp01((speed - minSpeed) / span);
    }

    public bool CanPlay(SoundCue cue, double now)
    {
        if (cue == null || !cue.HasClip) return false;
        if (cue.cooldown <= 0f) return true;
        return !_lastCuePlayAt.TryGetValue(cue, out double last) || (now - last) >= cue.cooldown;
    }

    public void RecordPlay(SoundCue cue, double now)
    {
        if (cue == null) return;
        _lastCuePlayAt[cue] = now;
    }

    #endregion

    #region 5. Public SFX Facade

    // 3D World & Interaction Events
    public static void PlayGrab(Vector3 position) =>
        Instance?.PlayClipAt(Instance._objectGrabClip, position, volume: 0.80f, pitchSpread: 0.05f);

    public static void PlayPlace(Vector3 position) =>
        Instance?.PlayClipAt(Instance._objectPlaceClip, position, volume: 0.85f, pitchSpread: 0.05f);

    public static void PlayImpact(Vector3 position, float volumeScale = 1f) =>
        Instance?.PlayClipAt(Instance._objectImpactClip, position, volume: 0.80f * Mathf.Clamp01(volumeScale), pitchSpread: 0.07f);

    public static void PlayWallPaint(Vector3 position) =>
        Instance?.PlayClipAt(Instance._wallPaintClip, position, volume: 0.75f, pitchSpread: 0.06f);

    public static void PlayError()
    {
        if (Instance == null || Time.unscaledTime < Instance._nextErrorTime) return;
        Instance._nextErrorTime = Time.unscaledTime + 0.15f;
        Instance.PlayClip2D(Instance._errorClip, volume: 0.70f, pitchBase: 1f, pitchSpread: 0.03f);
    }

    public static void PlayPinPlace(Vector3 position) =>
        Instance?.PlayClipAt(Instance._pinPlaceClip, position, volume: 0.90f, pitchSpread: 0.05f);

    public static void PlayNotePublished(Vector3 position) =>
        Instance?.PlayClipAt(Instance._notePublishClip, position, volume: 0.85f, pitchSpread: 0.04f);

    public static void PlayLightToggle(Vector3 position) =>
        Instance?.PlayClipAt(Instance._lightToggleClip, position, volume: 0.75f, pitchSpread: 0.04f);

    public static void PlayVRTeleport(Vector3 position) =>
        Instance?.PlayClipAt(Instance._vrTeleportClip, position, volume: 0.80f, pitchSpread: 0.03f);

    // 2D UI & Feedback Events
    public static void PlayUIClick() =>
        Instance?.PlayClip2D(Instance._uiClickClips, volume: 0.75f, pitchBase: 1f, pitchSpread: 0.04f);

    public static void PlayUIHover() =>
        Instance?.PlayClip2D(Instance._uiHoverClips, volume: 0.35f, pitchBase: 1.05f, pitchSpread: 0.04f);

    public static void PlayMenuOpen() =>
        Instance?.PlayClip2D(Instance._menuOpenClip, volume: 0.65f, pitchBase: 1.04f, pitchSpread: 0.02f);

    public static void PlayMenuClose()
    {
        if (Instance == null) return;
        AudioClip clip = Instance._menuCloseClip != null ? Instance._menuCloseClip : Instance._menuOpenClip;
        Instance.PlayClip2D(clip, volume: 0.55f, pitchBase: 0.90f, pitchSpread: 0.02f);
    }

    public static void PlayCardToggle(bool selected) =>
        Instance?.PlayClip2D(Instance._cardToggleClip, volume: 0.70f, pitchBase: selected ? 1.08f : 0.92f, pitchSpread: 0.02f);

    public static void PlayModeToggle(bool entering) =>
        Instance?.PlayClip2D(Instance._modeToggleClip, volume: 0.65f, pitchBase: entering ? 1.05f : 0.92f, pitchSpread: 0.02f);

    public static void PlayTyping()
    {
        if (Instance == null || Time.unscaledTime < Instance._nextTypingTime) return;
        Instance._nextTypingTime = Time.unscaledTime + Instance._typingMinInterval;
        Instance.PlayClip2D(Instance._typingClips, volume: 0.42f, pitchBase: 1f, pitchSpread: 0.08f);
    }

    public static void PlaySendToVR() =>
        Instance?.PlayClip2D(Instance._sendToVrClip, volume: 0.80f, pitchBase: 1f, pitchSpread: 0.02f);

    public static void PlayVRConnected() =>
        Instance?.PlayClip2D(Instance._vrConnectedClip, volume: 0.85f, pitchBase: 1f, pitchSpread: 0f);

    #endregion
}