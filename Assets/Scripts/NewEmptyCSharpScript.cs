using UnityEngine;

[RequireComponent(typeof(LineRenderer))]
public class TetherRope : MonoBehaviour
{
    [SerializeField] private float baseWidth = 0.2f;
    [SerializeField] private float minWidth = 0.005f;
    [SerializeField] private float stretchScale = 1f;

    private Vector3 startPosition;
    private LineRenderer lineRenderer;

    private void Awake()
    {
        startPosition = transform.position;
        lineRenderer = GetComponent<LineRenderer>();
        lineRenderer.positionCount = 2;
        lineRenderer.useWorldSpace = true;
        lineRenderer.startWidth = 1f;
        lineRenderer.endWidth = 1f;
    }

    private void LateUpdate()
    {
        lineRenderer.SetPosition(0, startPosition);
        lineRenderer.SetPosition(1, transform.position);

        float distance = Vector3.Distance(startPosition, transform.position);
        float width = baseWidth / (1f + distance * stretchScale);
        lineRenderer.widthMultiplier = Mathf.Max(minWidth, width);
    }
}