using UnityEngine;

public class SpawnWalls : MonoBehaviour
{
    [SerializeField, Tooltip("Base material for independently paintable room walls.")]
    private Material _wallPaintMaterial;

    private readonly System.Collections.Generic.List<PaintableWall> _paintableWalls = new System.Collections.Generic.List<PaintableWall>(4);
    public System.Collections.Generic.IReadOnlyList<PaintableWall> PaintableWalls => _paintableWalls;
    public event System.Action WallsReady;

    public GameObject SpawnCuboid(Vector3 position, Vector3 scale, Quaternion rotation, string objectTag = "")
    {
        GameObject cuboid = GameObject.CreatePrimitive(PrimitiveType.Cube);

        cuboid.transform.position = position;
        cuboid.transform.localScale = scale;
        cuboid.transform.rotation = rotation;

        if (!string.IsNullOrEmpty(objectTag))
        {
            cuboid.tag = objectTag;
            if (objectTag == "invisible")
            {
                int layer = LayerMask.NameToLayer("PCInvisible");
                if (layer >= 0)
                {
                    cuboid.layer = layer;
                }
                else
                {
                    Debug.LogError("PCInvisible layer is missing; the PC camera cannot see through this cuboid.", cuboid);
                }
            }
        }

        return cuboid;
    }

    void Start()
    {
        int nextWallId = 0;

        RegisterWall(SpawnCuboid(new Vector3(7.63f, 1.5f, 0f), new Vector3(0.2f, 3f, 15.05f), Quaternion.identity), nextWallId++);
        RegisterWall(SpawnCuboid(new Vector3(-7.63f, 0.45f, 0f), new Vector3(0.2f, 0.9f, 15.05f), Quaternion.identity), nextWallId++);
        RegisterWall(SpawnCuboid(new Vector3(-7.63f, 2.7f, 0f), new Vector3(0.2f, 0.6f, 15.05f), Quaternion.identity), nextWallId++);
        RegisterWall(SpawnCuboid(new Vector3(-7.63f, 1.65f, -2.7625f), new Vector3(0.2f, 1.5f, 9.525f), Quaternion.identity), nextWallId++);
        RegisterWall(SpawnCuboid(new Vector3(-7.63f, 1.65f, 6.2625f), new Vector3(0.2f, 1.5f, 2.525f), Quaternion.identity), nextWallId++);
        RegisterWall(SpawnCuboid(new Vector3(0f, 1.5f, 7.57f), new Vector3(15.06f, 3f, 0.2f), Quaternion.identity), nextWallId++);
        RegisterWall(SpawnCuboid(new Vector3(0f, 0.45f, -7.52f), new Vector3(15.06f, 0.9f, 0.2f), Quaternion.identity), nextWallId++);
        RegisterWall(SpawnCuboid(new Vector3(0f, 2.7f, -7.52f), new Vector3(15.06f, 0.6f, 0.2f), Quaternion.identity), nextWallId++);
        RegisterWall(SpawnCuboid(new Vector3(-4.515f, 1.65f, -7.52f), new Vector3(6.03f, 1.5f, 0.2f), Quaternion.identity), nextWallId++);
        RegisterWall(SpawnCuboid(new Vector3(4.515f, 1.65f, -7.52f), new Vector3(6.03f, 1.5f, 0.2f), Quaternion.identity), nextWallId++);

        // Interior walls
        RegisterWall(SpawnCuboid(new Vector3(-5.08f, 1.5f, -4.43f), new Vector3(0.2f, 3f, 5.145f), Quaternion.Euler(0f, 90f, 0f)), nextWallId++);
        RegisterWall(SpawnCuboid(new Vector3(-5.11f, 1.5f, 0f), new Vector3(0.2f, 3f, 4.913f), Quaternion.Euler(0f, 90f, 0f)), nextWallId++);
        RegisterWall(SpawnCuboid(new Vector3(-2.53f, 1.5f, -0.63f), new Vector3(0.2f, 3f, 1.925f), Quaternion.identity), nextWallId++);
        RegisterWall(SpawnCuboid(new Vector3(-2.53f, 1.5f, -3.8f), new Vector3(0.2f, 3f, 1.732f), Quaternion.identity), nextWallId++);
        RegisterWall(SpawnCuboid(new Vector3(-0.23f, 0.75f, -0.55f), new Vector3(0.4f, 1.5f, 4.838f), Quaternion.identity), nextWallId++);
        RegisterWall(SpawnCuboid(new Vector3(-1.33f, 1.5f, 1.97f), new Vector3(0.2f, 3f, 2.613f), Quaternion.Euler(0f, 90f, 0f)), nextWallId++);
        RegisterWall(SpawnCuboid(new Vector3(-1.54f, 1.5f, 4.78f), new Vector3(0.2f, 3f, 5.48f), Quaternion.identity), nextWallId++);
        // Ceiling
        GameObject ceiling = SpawnCuboid(new Vector3(0f, 3.1f, 0f), new Vector3(15.5f, 0.2f, 15.5f), Quaternion.identity, "invisible");
        if (_wallPaintMaterial != null && ceiling.TryGetComponent<MeshRenderer>(out var ceilingRenderer))
        {
            ceilingRenderer.sharedMaterial = _wallPaintMaterial;
        }
        WallsReady?.Invoke();
    }

    private void RegisterWall(GameObject wallObject, int wallId)
    {
        wallObject.name = "PaintableWall_" + wallId;
        var wall = wallObject.AddComponent<PaintableWall>();
        wall.Initialize(wallId, _wallPaintMaterial);
        _paintableWalls.Add(wall);
    }
}