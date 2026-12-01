using UnityEngine;

[RequireComponent(typeof(NetworkGrabbable))]
public class NetworkGrabbableAudio : MonoBehaviour
{
    [Header("Move Loop")]
    [SerializeField] private float _minMoveSpeed = 0.08f;
    [SerializeField] private float _maxMoveSpeed = 2.5f;
    [SerializeField] private float _volumeSmoothRate = 10f;

    [Header("Drop Impact")]
    [SerializeField] private float _minImpactSpeed = 1.2f;
    [SerializeField] private float _maxImpactSpeed = 5f;
    [SerializeField] private float _impactCooldown = 0.2f;

    private NetworkGrabbable _grabbable;
    private AudioSource _moveSource;
    private Vector3 _previousPosition;
    private Quaternion _previousRotation;
    private float _currentLoopGain;
    private double _spawnTime;
    private double _lastImpactTime;

    private void Awake()
    {
        _grabbable = GetComponent<NetworkGrabbable>();
        _moveSource = gameObject.AddComponent<AudioSource>();
        _moveSource.playOnAwake = false;
        _moveSource.loop = true;
        _moveSource.spatialBlend = 0.85f;
        _moveSource.rolloffMode = AudioRolloffMode.Logarithmic;
        _moveSource.minDistance = 2f;
        _moveSource.maxDistance = 35f;
        _moveSource.volume = 0f;
    }

    private void Start()
    {
        _spawnTime = Time.unscaledTimeAsDouble;
        _previousPosition = transform.position;
        _previousRotation = transform.rotation;
    }

    private void OnEnable()
    {
        if (_grabbable != null) _grabbable.HoldersChanged += OnHoldersChanged;
        _previousPosition = transform.position;
        _previousRotation = transform.rotation;
    }

    private void OnDisable()
    {
        if (_grabbable != null) _grabbable.HoldersChanged -= OnHoldersChanged;
        _currentLoopGain = 0f;
        if (_moveSource != null && _moveSource.isPlaying) _moveSource.Stop();
    }

    private void OnHoldersChanged(int previousCount, int currentCount)
    {
        if (currentCount > previousCount)
        {
            _previousPosition = transform.position;
            _previousRotation = transform.rotation;
            SoundEffectsManager.PlayGrab(transform.position);
        }
        else if (previousCount > 0 && currentCount == 0)
        {
            SoundEffectsManager.PlayPlace(transform.position);
        }
    }

    private void LateUpdate()
    {
        float dt = Time.deltaTime;
        if (dt <= 0.0001f) return;

        float linearSpeed = Vector3.Distance(transform.position, _previousPosition) / dt;
        float angularSpeed = Quaternion.Angle(transform.rotation, _previousRotation) * Mathf.Deg2Rad * 0.25f / dt;
        _previousPosition = transform.position;
        _previousRotation = transform.rotation;

        float targetGain = _grabbable != null && _grabbable.IsHeld
            ? SoundEffectsManager.ComputeMoveLoopGain(linearSpeed + angularSpeed, _minMoveSpeed, _maxMoveSpeed)
            : 0f;

        _currentLoopGain = Mathf.MoveTowards(_currentLoopGain, targetGain, _volumeSmoothRate * dt);

        var manager = SoundEffectsManager.Instance;
        SoundCue moveCue = manager != null && manager.Library != null ? manager.Library.objectMoveLoop : null;

        if (_currentLoopGain > 0.002f && moveCue != null && moveCue.HasClip)
        {
            if (_moveSource.clip == null)
            {
                _moveSource.clip = moveCue.PickClip();
            }
            if (_moveSource.clip != null)
            {
                _moveSource.spatialBlend = Mathf.Clamp01(moveCue.spatialBlend);
                _moveSource.minDistance = Mathf.Max(0.1f, moveCue.minDistance);
                _moveSource.maxDistance = Mathf.Max(_moveSource.minDistance + 0.5f, moveCue.maxDistance);
                float maxVol = Mathf.Clamp01(Mathf.Max(moveCue.minVolume, moveCue.maxVolume));
                _moveSource.volume = _currentLoopGain * maxVol;
                _moveSource.pitch = Mathf.Lerp(moveCue.minPitch, moveCue.maxPitch, _currentLoopGain);
                if (!_moveSource.isPlaying) _moveSource.Play();
            }
        }
        else if (_moveSource != null && _moveSource.isPlaying && _currentLoopGain <= 0.002f)
        {
            _moveSource.volume = 0f;
            _moveSource.Stop();
        }
    }

    private void OnCollisionEnter(Collision collision)
    {
        if (_grabbable == null || _grabbable.IsHeld) return;
        double now = Time.unscaledTimeAsDouble;
        if (now - _spawnTime < 0.5 || now - _lastImpactTime < _impactCooldown) return;

        float speed = collision.relativeVelocity.magnitude;
        if (speed < _minImpactSpeed) return;

        _lastImpactTime = now;
        float t = Mathf.Clamp01((speed - _minImpactSpeed) / Mathf.Max(0.1f, _maxImpactSpeed - _minImpactSpeed));
        Vector3 point = collision.contactCount > 0 ? collision.GetContact(0).point : transform.position;
        SoundEffectsManager.PlayImpact(point, Mathf.Lerp(0.35f, 1f, t));
    }
}
