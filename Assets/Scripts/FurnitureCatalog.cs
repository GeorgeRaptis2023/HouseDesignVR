using UnityEngine;
using System.Collections.Generic;

public class FurnitureCatalog : ScriptableObject
{
    [System.Serializable]
    public class Entry
    {
        [SerializeField] private string _id, _displayName, _category;
        [SerializeField] private GameObject _spawnPrefab, _previewPrefab;
        [SerializeField] private Sprite _icon;
        [SerializeField] private Bounds _bounds;
        [SerializeField] private Vector3 _scale;
        public string Id => _id;
        public string DisplayName => _displayName;
        public string Category => _category;
        public GameObject SpawnPrefab => _spawnPrefab;
        public GameObject PreviewPrefab => _previewPrefab;
        public Sprite Icon => _icon;
        public Bounds Bounds => _bounds;
        public Vector3 Scale => _scale;
        public Entry(string id, string name, string category, GameObject spawn, GameObject preview, Sprite icon, Bounds bounds, Vector3 scale)
        { _id=id; _displayName=name; _category=category; _spawnPrefab=spawn; _previewPrefab=preview; _icon=icon; _bounds=bounds; _scale=scale; }
    }
    [SerializeField] private List<Entry> _entries = new List<Entry>();
    [SerializeField] private string _version;
    private Dictionary<string,Entry> _lookup;
    public IReadOnlyList<Entry> Entries => _entries;
    public string Version => _version;
    public bool TryGet(string id, out Entry entry)
    {
        if (_lookup == null) { _lookup = new Dictionary<string,Entry>(); foreach(var item in _entries) _lookup[item.Id] = item; }
        return _lookup.TryGetValue(id, out entry);
    }
    public void Configure(List<Entry> entries, string version) { _entries=entries; _version=version; _lookup=null; }
}
