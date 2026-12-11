using UnityEngine;

public static class FurniturePlacementUtility
{
    public static bool TryPose(FurnitureCatalog.Entry item, Ray ray, float yaw, float reach, Collider[] overlaps,
        out Vector3 position, out Quaternion rotation, out string error)
    {
        position=Vector3.zero;rotation=Quaternion.identity;error="Aim at a clear floor area.";
        if(!NetworkWallPaintState.IsFinite(ray.origin) || !NetworkWallPaintState.IsFinite(ray.direction) ||
            ray.direction.sqrMagnitude<0.9f || ray.direction.sqrMagnitude>1.1f || float.IsNaN(yaw) || float.IsInfinity(yaw) || Mathf.Abs(yaw)>360f)return false;
        if(!Physics.Raycast(ray,out var hit,reach,~0,QueryTriggerInteraction.Ignore) || Vector3.Dot(hit.normal,Vector3.up)<0.75f)return false;
        rotation=Quaternion.Euler(0,yaw,0);
        var center=Vector3.Scale(item.Bounds.center,item.Scale);
        var half=Vector3.Scale(item.Bounds.extents,item.Scale);
        position=hit.point-rotation*new Vector3(center.x,0,center.z);
        position.y=hit.point.y-(center.y-half.y)+0.03f;
        int count=Physics.OverlapBoxNonAlloc(position+rotation*center,Vector3.Max(half-Vector3.one*0.01f,Vector3.one*0.001f),overlaps,rotation,~0,QueryTriggerInteraction.Ignore);
        if(count>=overlaps.Length){error="Placement space is too crowded.";return false;}
        for(int i=0;i<count;i++)if(overlaps[i]!=null && overlaps[i].GetComponentInParent<ScenePinTarget>()==null && !Physics.GetIgnoreLayerCollision(item.SpawnPrefab.layer,overlaps[i].gameObject.layer))
        {error="Furniture overlaps a wall, player, or object.";return false;}
        error="";return true;
    }
}
