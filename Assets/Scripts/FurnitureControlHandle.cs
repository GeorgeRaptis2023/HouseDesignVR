using UnityEngine;

public class FurnitureControlHandle : MonoBehaviour
{
    public Unity.Netcode.NetworkObject Furniture { get; private set; }
    public int Index { get; private set; }
    public bool IsPC => Index % 2 == 0;
    public void Initialize(Unity.Netcode.NetworkObject furniture, int index) { Furniture = furniture; Index = index; }
}
