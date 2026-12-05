using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

[RequireComponent(typeof(ScrollRect))]
public class WheelInertiaScroll : MonoBehaviour, IScrollHandler
{
    [SerializeField] private float wheelImpulse = 2500f;
    [SerializeField] private float maxVelocity = 6000f;

    private ScrollRect _scrollRect;

    private void Awake()
    {
        _scrollRect = GetComponent<ScrollRect>();
        _scrollRect.inertia = true;
        _scrollRect.scrollSensitivity = 0f; 
    }

    public void OnScroll(PointerEventData eventData)
    {
        float scrollY = eventData.scrollDelta.y;
        if (Mathf.Approximately(scrollY, 0f)) return;

        float impulse = -scrollY * wheelImpulse;
        Vector2 velocity = _scrollRect.velocity;

      
        if (Mathf.Sign(velocity.y) != Mathf.Sign(impulse))
            velocity.y = 0f;

        velocity.y = Mathf.Clamp(velocity.y + impulse, -maxVelocity, maxVelocity);
        _scrollRect.velocity = velocity;
    }
}