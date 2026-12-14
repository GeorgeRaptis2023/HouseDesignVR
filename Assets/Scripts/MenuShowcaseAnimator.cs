using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

public class MenuShowcaseAnimator : MonoBehaviour
{
    [Header("Timing")]
    [SerializeField] private float _startDelay = 0.6f;
    [SerializeField] private float _spawnInterval = 0.35f;
    [SerializeField] private float _popDuration = 0.45f;

    [Header("Looping (Optional)")]
    [SerializeField] private bool _loopShowcase = true;
    [SerializeField] private float _holdBeforeReset = 4.5f;
    [SerializeField] private float _popOutDuration = 0.25f;
    [SerializeField] private float _pauseBetweenLoops = 0.8f;

    [Header("Motion Polish")]
    [SerializeField] private float _overshoot = 1.70158f; // Κλασικό EaseOutBack
    [SerializeField] private float _popLiftOffset = 0.12f; // Ελαφρύ «κάθισμα» από ψηλά
    [SerializeField] private bool _shuffleOrder = false;

    public readonly struct PropBlueprint
    {
        public readonly int Index;
        public readonly Transform Transform;
        public readonly string Name;
        public readonly Vector3 WorldPosition;
        public readonly Quaternion WorldRotation;
        public readonly Quaternion MeshWorldRotation;
        public readonly bool HasMeshRotation;

        public PropBlueprint(int index, Transform transform, string name, Vector3 worldPosition, Quaternion worldRotation, Quaternion meshWorldRotation, bool hasMeshRotation)
        {
            Index = index;
            Transform = transform;
            Name = name;
            WorldPosition = worldPosition;
            WorldRotation = worldRotation;
            MeshWorldRotation = meshWorldRotation;
            HasMeshRotation = hasMeshRotation;
        }
    }

    private sealed class PropEntry
    {
        public Transform Transform;
        public Vector3 TargetScale;
        public Vector3 TargetLocalPos;
        public bool KeepVisibleWhenConnected;
    }

    private readonly List<PropEntry> _props = new List<PropEntry>();
    private readonly List<PropBlueprint> _blueprints = new List<PropBlueprint>();
    private bool _cached;
    private Coroutine _showcaseRoutine;
    private bool _isShowing;

    public IReadOnlyList<PropBlueprint> GetBlueprints()
    {
        if (!_cached) CacheProps();
        return _blueprints;
    }

    public void SetKeepVisibleWhenConnected(int index, bool keepVisible)
    {
        if (!_cached) CacheProps();
        if (index < 0 || index >= _props.Count) return;
        _props[index].KeepVisibleWhenConnected = keepVisible;
        if (keepVisible && IsNetworkActive() && _props[index].Transform != null)
        {
            _props[index].Transform.localScale = _props[index].TargetScale;
            _props[index].Transform.localPosition = _props[index].TargetLocalPos;
            _props[index].Transform.gameObject.SetActive(true);
        }
    }

    private void Awake()
    {
        CacheProps();
        HideAllImmediate();
    }

    private void OnEnable()
    {
        if (!IsNetworkActive())
        {
            StartShowcase();
        }
    }

    private void OnDisable()
    {
        StopShowcase();
    }

    private void Update()
    {
        bool connected = IsNetworkActive();

        if (connected && _isShowing)
        {
            StopShowcase();
            HideAllImmediate(forConnectedSession: true);
        }
        else if (!connected && !_isShowing && _props.Count > 0)
        {
            StartShowcase();
        }
    }

    private void CacheProps()
    {
        if (_cached) return;
        _cached = true;
        _props.Clear();
        _blueprints.Clear();
        for (int i = 0; i < transform.childCount; i++)
        {
            Transform child = transform.GetChild(i);
            _props.Add(new PropEntry
            {
                Transform = child,
                TargetScale = child.localScale,
                TargetLocalPos = child.localPosition
            });

            var mf = child.GetComponentInChildren<MeshFilter>(true);
            _blueprints.Add(new PropBlueprint(
                i,
                child,
                child.name,
                child.position,
                child.rotation,
                mf != null ? mf.transform.rotation : child.rotation,
                mf != null));
        }
    }

    private void StartShowcase()
    {
        StopShowcase();
        _isShowing = true;
        _showcaseRoutine = StartCoroutine(ShowcaseLoop());
    }

    private void StopShowcase()
    {
        if (_showcaseRoutine != null)
        {
            StopCoroutine(_showcaseRoutine);
            _showcaseRoutine = null;
        }
        _isShowing = false;
    }

    private IEnumerator ShowcaseLoop()
    {
        HideAllImmediate();

        if (_startDelay > 0f)
        {
            yield return new WaitForSecondsRealtime(_startDelay);
        }

        while (true)
        {
            List<PropEntry> order = BuildPlayOrder();

            // 1. Pop-in ένα-ένα
            for (int i = 0; i < order.Count; i++)
            {
                if (IsNetworkActive()) yield break;
                StartCoroutine(AnimatePopIn(order[i]));
                if (_spawnInterval > 0f)
                {
                    yield return new WaitForSecondsRealtime(_spawnInterval);
                }
            }

            // Περιμένουμε να ολοκληρωθεί και το τελευταίο pop-in
            yield return new WaitForSecondsRealtime(_popDuration);

            if (!_loopShowcase)
            {
                yield break;
            }

            // 2. Κράτημα του επιπλωμένου σπιτιού στο κάδρο
            yield return new WaitForSecondsRealtime(_holdBeforeReset);

            // 3. Γρήγορο pop-out όλα μαζί πριν ξαναρχίσει
            if (_popOutDuration > 0f)
            {
                for (int i = 0; i < order.Count; i++)
                {
                    StartCoroutine(AnimatePopOut(order[i]));
                }
                yield return new WaitForSecondsRealtime(_popOutDuration);
            }

            HideAllImmediate();

            if (_pauseBetweenLoops > 0f)
            {
                yield return new WaitForSecondsRealtime(_pauseBetweenLoops);
            }
        }
    }

    private IEnumerator AnimatePopIn(PropEntry prop)
    {
        if (prop.Transform == null) yield break;

        prop.Transform.gameObject.SetActive(true);
        prop.Transform.localScale = Vector3.zero;
        prop.Transform.localPosition = prop.TargetLocalPos + Vector3.up * _popLiftOffset;

        float elapsed = 0f;
        float duration = Mathf.Max(0.01f, _popDuration);

        while (elapsed < duration)
        {
            if (IsNetworkActive())
            {
                prop.Transform.gameObject.SetActive(false);
                yield break;
            }

            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            float easedScale = EaseOutBack(t, _overshoot);
            float easedPos = 1f - Mathf.Pow(1f - t, 3f); // EaseOutCubic για ομαλό κάθισμα

            prop.Transform.localScale = prop.TargetScale * Mathf.Max(0f, easedScale);
            prop.Transform.localPosition = Vector3.Lerp(
                prop.TargetLocalPos + Vector3.up * _popLiftOffset,
                prop.TargetLocalPos,
                easedPos);

            yield return null;
        }

        prop.Transform.localScale = prop.TargetScale;
        prop.Transform.localPosition = prop.TargetLocalPos;
    }

    private IEnumerator AnimatePopOut(PropEntry prop)
    {
        if (prop.Transform == null || !prop.Transform.gameObject.activeSelf) yield break;

        Vector3 startScale = prop.Transform.localScale;
        float elapsed = 0f;
        float duration = Mathf.Max(0.01f, _popOutDuration);

        while (elapsed < duration)
        {
            if (IsNetworkActive())
            {
                prop.Transform.gameObject.SetActive(false);
                yield break;
            }

            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            float eased = 1f - (t * t);

            prop.Transform.localScale = startScale * eased;
            yield return null;
        }

        prop.Transform.localScale = Vector3.zero;
        prop.Transform.gameObject.SetActive(false);
    }

    private void HideAllImmediate(bool forConnectedSession = false)
    {
        for (int i = 0; i < _props.Count; i++)
        {
            if (_props[i].Transform == null) continue;
            if (forConnectedSession && _props[i].KeepVisibleWhenConnected)
            {
                _props[i].Transform.localScale = _props[i].TargetScale;
                _props[i].Transform.localPosition = _props[i].TargetLocalPos;
                _props[i].Transform.gameObject.SetActive(true);
                continue;
            }
            _props[i].Transform.localScale = Vector3.zero;
            _props[i].Transform.localPosition = _props[i].TargetLocalPos;
            _props[i].Transform.gameObject.SetActive(false);
        }
    }

    private List<PropEntry> BuildPlayOrder()
    {
        var list = new List<PropEntry>(_props);
        if (_shuffleOrder)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = Random.Range(0, i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
        }
        return list;
    }

    private static float EaseOutBack(float t, float overshoot)
    {
        float c3 = overshoot + 1f;
        float shifted = t - 1f;
        return 1f + c3 * (shifted * shifted * shifted) + overshoot * (shifted * shifted);
    }

    private static bool IsNetworkActive()
    {
        var manager = NetworkManager.Singleton;
        return manager != null && (manager.IsClient || manager.IsServer);
    }
}