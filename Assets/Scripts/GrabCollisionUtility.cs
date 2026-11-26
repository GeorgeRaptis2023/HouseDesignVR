using UnityEngine;

public static class GrabCollisionUtility
{
    private static Vector3 HalfExtents(BoxCollider box, float skin)
    {
        Vector3 scale = box.transform.lossyScale;
        Vector3 size = Vector3.Scale(box.size, new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z))) * 0.5f;
        return Vector3.Max(size - Vector3.one * skin, Vector3.one * 0.001f);
    }

    private static bool Blocks(BoxCollider box, Collider other)
    {
        return other != null && other != box && !other.isTrigger &&
            other.attachedRigidbody != box.attachedRigidbody &&
            !Physics.GetIgnoreLayerCollision(box.gameObject.layer, other.gameObject.layer) &&
            !Physics.GetIgnoreCollision(box, other);
    }

    public static Vector3 ConstrainTranslation(BoxCollider box, Vector3 displacement, float skin, RaycastHit[] hits)
    {
        float distance = displacement.magnitude;
        if (distance < 0.00001f) return Vector3.zero;
        Vector3 direction = displacement / distance;
        int count = Physics.BoxCastNonAlloc(box.transform.TransformPoint(box.center), HalfExtents(box, skin),
            direction, hits, box.transform.rotation, distance + skin, ~0, QueryTriggerInteraction.Ignore);
        if (count == hits.Length) return Vector3.zero; // A full query buffer cannot safely prove clearance.
        float allowed = distance;
        for (int i = 0; i < count; i++)
            if (Blocks(box, hits[i].collider)) allowed = Mathf.Min(allowed, Mathf.Max(0f, hits[i].distance - skin));
        return direction * allowed;
    }

    public static bool CanRotate(BoxCollider box, Quaternion rotation, float skin, Collider[] overlaps)
    {
        Vector3 center = box.transform.position + rotation * Vector3.Scale(box.center, box.transform.lossyScale);
        int count = Physics.OverlapBoxNonAlloc(center, HalfExtents(box, skin), overlaps, rotation, ~0, QueryTriggerInteraction.Ignore);
        if (count == overlaps.Length) return false;
        for (int i = 0; i < count; i++) if (Blocks(box, overlaps[i])) return false;
        return true;
    }

    public static Vector3 BlendPositions(Vector3 first, Vector3 second) => (first + second) * 0.5f;
}
