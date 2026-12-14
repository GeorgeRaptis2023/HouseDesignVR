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

    [Header("Motion Polish")]
    [SerializeField] private float _overshoot = 1.70158f;
    [SerializeField] private float _popLiftOffset = 0.12f;
    [SerializeField] private bool _shuffleOrder = false;

    private sealed class PropBlueprint
    {
        public GameObject Template;
        public Vector3 Position;
        public Quaternion Rotation;
        public Vector3 TargetScale;
    }

    private readonly List<PropBlueprint> _blueprints = new List<PropBlueprint>();
    private readonly List<GameObject> _spawnedInstances = new List<GameObject>();
    private Coroutine _spawnRoutine;
    private bool _hasSpawned;

    private void Awake()
    {
        CacheAndHideTemplates();
    }

    private void OnEnable()
    {
        if (!IsNetworkActive() && !_hasSpawned)
        {
            StartSpawning();
        }
    }

    private void OnDisable()
    {
        StopSpawning();
    }

    private void Update()
    {
        if (IsNetworkActive())
        {
            StopSpawning();
            ClearSpawnedObjects();
        }
    }

    private void CacheAndHideTemplates()
    {
        _blueprints.Clear();

        for (int i = 0; i < transform.childCount; i++)
        {
            Transform child = transform.GetChild(i);
            child.gameObject.SetActive(false);

            _blueprints.Add(new PropBlueprint
            {
                Template = child.gameObject,
                Position = child.position,
                Rotation = child.rotation,
                TargetScale = child.localScale
            });
        }
    }

    private void StartSpawning()
    {
        StopSpawning();
        _spawnRoutine = StartCoroutine(SpawnSequence());
    }

    private void StopSpawning()
    {
        if (_spawnRoutine != null)
        {
            StopCoroutine(_spawnRoutine);
            _spawnRoutine = null;
        }
    }

    private IEnumerator SpawnSequence()
    {
        _hasSpawned = true;

        if (_startDelay > 0f)
        {
            yield return new WaitForSecondsRealtime(_startDelay);
        }

        List<PropBlueprint> order = BuildPlayOrder();

        for (int i = 0; i < order.Count; i++)
        {
            if (IsNetworkActive()) yield break;

            PropBlueprint bp = order[i];
            GameObject instance = Instantiate(bp.Template, bp.Position, bp.Rotation, transform);
            instance.name = bp.Template.name; // Removes "(Clone)"
            instance.SetActive(true);
            _spawnedInstances.Add(instance);

            StartCoroutine(AnimatePopIn(instance.transform, bp.Position, bp.TargetScale));

            if (_spawnInterval > 0f)
            {
                yield return new WaitForSecondsRealtime(_spawnInterval);
            }
        }
    }

    private IEnumerator AnimatePopIn(Transform target, Vector3 finalWorldPos, Vector3 targetScale)
    {
        if (target == null) yield break;

        Vector3 startPos = finalWorldPos + Vector3.up * _popLiftOffset;
        target.localScale = Vector3.zero;
        target.position = startPos;

        float elapsed = 0f;
        float duration = Mathf.Max(0.01f, _popDuration);

        while (elapsed < duration)
        {
            if (target == null || IsNetworkActive()) yield break;

            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            float easedScale = EaseOutBack(t, _overshoot);
            float easedPos = 1f - Mathf.Pow(1f - t, 3f);

            target.localScale = targetScale * Mathf.Max(0f, easedScale);
            target.position = Vector3.Lerp(startPos, finalWorldPos, easedPos);

            yield return null;
        }

        if (target != null)
        {
            target.localScale = targetScale;
            target.position = finalWorldPos;
        }
    }

    public void ClearSpawnedObjects()
    {
        for (int i = 0; i < _spawnedInstances.Count; i++)
        {
            if (_spawnedInstances[i] != null)
            {
                Destroy(_spawnedInstances[i]);
            }
        }
        _spawnedInstances.Clear();
        _hasSpawned = false;
    }

    private List<PropBlueprint> BuildPlayOrder()
    {
        var list = new List<PropBlueprint>(_blueprints);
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
