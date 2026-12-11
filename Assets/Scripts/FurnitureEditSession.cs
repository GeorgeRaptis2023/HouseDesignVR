using UnityEngine;

/// <summary>
/// Retained for prefab compatibility. Furniture customization is now handled locally per VR player
/// via FurnitureHandleInteractor and committed through NetworkFurnitureCustomizer RPCs.
/// </summary>
public class FurnitureEditSession : Unity.Netcode.NetworkBehaviour
{
    public static FurnitureEditSession Instance { get; private set; }
    public GameObject SelectedObject => null;
    public override void OnNetworkSpawn() { Instance = this; }
    public bool Select(GameObject furniture) => false;
    public override void OnNetworkDespawn() { if (Instance == this) Instance = null; }
    public override void OnDestroy() { if (Instance == this) Instance = null; base.OnDestroy(); }
}
