using System.Collections.Generic;
using UnityEngine;

public class SoundEffectsManager : MonoBehaviour
{
    [SerializeField] private SoundLibrary _library;
    [SerializeField, Min(4)] private int _poolSize = 12;
    [SerializeField, Tooltip("Play the subtle ambient room tone loop automatically.")]
    private bool _playAmbienceOnStart = true;
    [SerializeField, Tooltip("Keyboard shortcut to toggle the ambient room tone loop.")]
    private UnityEngine.InputSystem.Key _ambienceToggleKey = UnityEngine.InputSystem.Key.N;

    private readonly List<AudioSource> _pool = new List<AudioSource>();
    private readonly Dictionary<SoundCue, double> _lastPlayedAt = new Dictionary<SoundCue, double>();
    private AudioSource _uiSource;
    private AudioSource _ambienceSource;
    private UnityEngine.InputSystem.InputAction _ambienceToggleAction;
    private int _nextPoolIndex;

    public static SoundEffectsManager Instance { get; private set; }
    public SoundLibrary Library => _library;
    public bool IsAmbiencePlaying => _ambienceSource != null && _ambienceSource.isPlaying;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);
            return;
        }
        Instance = this;
        InitializeSources();

        _ambienceToggleAction = new UnityEngine.InputSystem.InputAction(
            "Toggle Ambience",
            UnityEngine.InputSystem.InputActionType.Button,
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

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (_ambienceToggleAction != null)
        {
            _ambienceToggleAction.performed -= OnAmbienceTogglePressed;
            _ambienceToggleAction.Dispose();
        }
    }

    private void OnAmbienceTogglePressed(UnityEngine.InputSystem.InputAction.CallbackContext context)
    {
        var system = UnityEngine.EventSystems.EventSystem.current;
        if (system != null && system.currentSelectedGameObject != null &&
            system.currentSelectedGameObject.GetComponent<TMPro.TMP_InputField>() != null)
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

    public bool CanPlay(SoundCue cue, double now)
    {
        if (cue == null || !cue.HasClip) return false;
        if (cue.cooldown > 0f && _lastPlayedAt.TryGetValue(cue, out double last) && now - last < cue.cooldown)
        {
            return false;
        }
        return true;
    }

    public void RecordPlay(SoundCue cue, double now)
    {
        if (cue != null) _lastPlayedAt[cue] = now;
    }

    public bool PlayAt(SoundCue cue, Vector3 worldPosition, float volumeScale = 1f)
    {
        double now = Time.unscaledTimeAsDouble;
        if (!CanPlay(cue, now) || _pool.Count == 0) return false;
        var clip = cue.PickClip();
        if (clip == null) return false;

        AudioSource source = AcquirePoolSource();
        source.transform.position = worldPosition;
        source.spatialBlend = Mathf.Clamp01(cue.spatialBlend);
        source.minDistance = Mathf.Max(0.1f, cue.minDistance);
        source.maxDistance = Mathf.Max(source.minDistance + 0.5f, cue.maxDistance);
        source.pitch = cue.SamplePitch();
        source.volume = cue.SampleVolume(volumeScale);
        source.clip = clip;
        source.Play();

        RecordPlay(cue, now);
        return true;
    }

    public bool Play2D(SoundCue cue, float volumeScale = 1f)
    {
        double now = Time.unscaledTimeAsDouble;
        if (!CanPlay(cue, now) || _uiSource == null) return false;
        var clip = cue.PickClip();
        if (clip == null) return false;

        _uiSource.pitch = cue.SamplePitch();
        _uiSource.PlayOneShot(clip, cue.SampleVolume(volumeScale));
        RecordPlay(cue, now);
        return true;
    }

    public void SetAmbienceEnabled(bool enabled)
    {
        if (_ambienceSource == null || _library == null || _library.ambientRoomTone == null) return;
        if (!enabled)
        {
            if (_ambienceSource.isPlaying) _ambienceSource.Stop();
            return;
        }
        var clip = _library.ambientRoomTone.PickClip();
        if (clip == null) return;
        _ambienceSource.clip = clip;
        _ambienceSource.volume = _library.ambientRoomTone.SampleVolume();
        _ambienceSource.pitch = 1f;
        if (!_ambienceSource.isPlaying) _ambienceSource.Play();
    }

    public void ToggleAmbience()
    {
        SetAmbienceEnabled(!IsAmbiencePlaying);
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

    public static void PlayGrab(Vector3 position) => Instance?.PlayAt(Instance._library?.objectGrab, position);
    public static void PlayPlace(Vector3 position) => Instance?.PlayAt(Instance._library?.objectPlace, position);
    public static void PlayImpact(Vector3 position, float volumeScale = 1f) => Instance?.PlayAt(Instance._library?.objectImpact, position, volumeScale);
    public static void PlayWallPaint(Vector3 position) => Instance?.PlayAt(Instance._library?.wallPaint, position);
    public static void PlayPinPlace(Vector3 position) => Instance?.PlayAt(Instance._library?.pinPlace, position);
    public static void PlayLightToggle(Vector3 position) => Instance?.PlayAt(Instance._library?.lightToggle, position);
    public static void PlayVRTeleport(Vector3 position) => Instance?.PlayAt(Instance._library?.vrTeleport, position);
    public static void PlayUIClick() => Instance?.Play2D(Instance._library?.uiClick);
}
