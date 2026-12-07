using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

public class MenuShowcaseAnimator : MonoBehaviour
{
    [Header("Timing")]
    [SerializeField] private float _initialDelay = 0.6f;
    [SerializeField] private float _spawnInterval = 0.45f;
    [SerializeField] private float _popDuration = 0.35f;

    [Header("Order")]
    [SerializeField] private bool _randomizeOrder = false;

    private struct PropEntry
    {
        public Transform Transform;
        public Vector3 TargetScale;
        public float Elapsed;
        public bool Started;
        public bool Finished;
    }

    private readonly List<PropEntry> _props = new List<PropEntry>();
    private float _menuTimer;
    private int _nextToSpawn;

    private void Awake()
    {
        for (int i = 0; i < transform.childCount; i++)
        {
            Transform child = transform.GetChild(i);
            if (!child.gameObject.activeSelf) continue;

            if (child.GetComponentInChildren<NetworkObject>(true) != null)
            {
                Debug.LogWarning($"[MenuShowcaseAnimator] Το '{child.name}' έχει NetworkObject! Αφαίρεσέ το για να μην μπλέξει με το Netcode.", child);
            }

            _props.Add(new PropEntry
            {
                Transform = child,
                TargetScale = child.localScale,
                Elapsed = 0f,
                Started = false,
                Finished = false
            });

            child.localScale = Vector3.zero;
            child.gameObject.SetActive(false);
        }

        if (_randomizeOrder)
        {
            for (int i = _props.Count - 1; i > 0; i--)
            {
                int j = Random.Range(0, i + 1);
                (_props[i], _props[j]) = (_props[j], _props[i]);
            }
        }
    }

    private void Update()
    {
        var manager = NetworkManager.Singleton;
        bool connected = manager != null && (manager.IsClient || manager.IsServer);

        if (connected)
        {
            gameObject.SetActive(false);
            return;
        }

        float dt = Time.unscaledDeltaTime;
        _menuTimer += dt;

        // Ξεκινάει το επόμενο έπιπλο όταν έρθει η ώρα του
        while (_nextToSpawn < _props.Count &&
               _menuTimer >= _initialDelay + _nextToSpawn * _spawnInterval)
        {
            var entry = _props[_nextToSpawn];
            entry.Started = true;
            entry.Transform.gameObject.SetActive(true);
            _props[_nextToSpawn] = entry;
            _nextToSpawn++;
        }

        // Ομαλό pop-in animation (0 -> originalScale) με ελαφρύ bounce
        for (int i = 0; i < _nextToSpawn; i++)
        {
            var entry = _props[i];
            if (!entry.Started || entry.Finished || entry.Transform == null) continue;

            entry.Elapsed += dt;
            float t = _popDuration > 0f ? Mathf.Clamp01(entry.Elapsed / _popDuration) : 1f;
            float scaleFactor = EaseOutBack(t);

            entry.Transform.localScale = entry.TargetScale * scaleFactor;

            if (t >= 1f)
            {
                entry.Transform.localScale = entry.TargetScale;
                entry.Finished = true;
            }

            _props[i] = entry;
        }
    }

    private static float EaseOutBack(float t)
    {
        const float c1 = 1.70158f;
        const float c3 = c1 + 1f;
        float x = t - 1f;
        return 1f + c3 * x * x * x + c1 * x * x;
    }
}