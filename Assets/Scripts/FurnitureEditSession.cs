using UnityEngine;

public class FurnitureEditSession : Unity.Netcode.NetworkBehaviour
{
    private readonly Unity.Netcode.NetworkVariable<ulong> _selected = new Unity.Netcode.NetworkVariable<ulong>(ulong.MaxValue);
    public static FurnitureEditSession Instance { get; private set; }
    public GameObject SelectedObject
    {
        get
        {
            if (!IsSpawned || _selected.Value == ulong.MaxValue) return null;
            return NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(_selected.Value, out var obj) ? obj.gameObject : null;
        }
    }
    public override void OnNetworkSpawn() { Instance = this; }
    public bool Select(GameObject furniture)
    {
        if (!IsHost || !IsOwner) return false;
        if (furniture == null) { _selected.Value = ulong.MaxValue; return true; }
        var networkObject = furniture.GetComponent<Unity.Netcode.NetworkObject>();
        var grab = furniture.GetComponent<NetworkGrabbable>();
        if (networkObject == null || !networkObject.IsSpawned || furniture.GetComponent("NetworkFurnitureCustomizer") == null || (grab != null && grab.IsHeld)) return false;
        _selected.Value = networkObject.NetworkObjectId; return true;
    }
    public override void OnNetworkDespawn() { if (Instance == this) Instance = null; }
    public override void OnDestroy() { if (Instance == this) Instance = null; base.OnDestroy(); }
}
