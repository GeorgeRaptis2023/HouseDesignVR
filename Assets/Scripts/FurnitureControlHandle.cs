using UnityEngine;

public class FurnitureControlHandle : MonoBehaviour
{
    public NetworkFurnitureCustomizer Target { get; private set; }
    public int SlotIndex { get; private set; }
    public void Initialize(NetworkFurnitureCustomizer target, int slotIndex = 0)
    {
        Target = target;
        SlotIndex = slotIndex;
    }
}
