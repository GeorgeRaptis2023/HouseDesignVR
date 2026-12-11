using UnityEngine;

public class SpawnWalls : MonoBehaviour
{
    [SerializeField, Tooltip("Base material for independently paintable room walls.")]
    private Material _wallPaintMaterial;

    private readonly System.Collections.Generic.List<PaintableWall> _paintableWalls = new System.Collections.Generic.List<PaintableWall>(24);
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

        // =========================================================================
        // 1. OUTER SHELL (X: -7.63 to +7.63, Z: -7.52 to +7.57, thickness: 0.20m)
        // =========================================================================

        // Right outer wall (X = +7.63, Z: -7.62 to +7.67 -> span 15.29)
        RegisterWall(SpawnCuboid(new Vector3(7.63f, 1.5f, 0.025f), new Vector3(0.2f, 3f, 15.29f), Quaternion.identity), nextWallId++);

        // Back outer wall (Z = +7.57) — split at X = -1.54 so Upper-Left room & Main room paint separately
        // Left section: X = -7.53 to -1.54 (span 5.99, center -4.535)
        RegisterWall(SpawnCuboid(new Vector3(-4.535f, 1.5f, 7.57f), new Vector3(5.99f, 3f, 0.2f), Quaternion.identity), nextWallId++);
        // Right section: X = -1.54 to +7.53 (span 9.07, center +2.995)
        RegisterWall(SpawnCuboid(new Vector3(2.995f, 1.5f, 7.57f), new Vector3(9.07f, 3f, 0.2f), Quaternion.identity), nextWallId++);

        // Left outer wall (X = -7.63) — continuous Z seams at -4.43 and 0.00 (zero gaps)
        // Front-Left room solid wall (Z = -7.62 to -4.43 -> span 3.19, center -6.025)
        RegisterWall(SpawnCuboid(new Vector3(-7.63f, 1.5f, -6.025f), new Vector3(0.2f, 3f, 3.19f), Quaternion.identity), nextWallId++);
        // Mid-Left room solid wall (Z = -4.43 to 0.00 -> span 4.43, center -2.215)
        RegisterWall(SpawnCuboid(new Vector3(-7.63f, 1.5f, -2.215f), new Vector3(0.2f, 3f, 4.43f), Quaternion.identity), nextWallId++);

        // Upper-Left room window wall (Z = 0.00 to +7.67 -> span 7.67, center +3.835, window Z = 2.00 to 5.00)
        const int leftWindowGroup = 1;
        RegisterWall(SpawnCuboid(new Vector3(-7.63f, 0.45f, 3.835f), new Vector3(0.2f, 0.9f, 7.67f), Quaternion.identity), nextWallId++, leftWindowGroup); // Sill
        RegisterWall(SpawnCuboid(new Vector3(-7.63f, 2.70f, 3.835f), new Vector3(0.2f, 0.6f, 7.67f), Quaternion.identity), nextWallId++, leftWindowGroup); // Header
        RegisterWall(SpawnCuboid(new Vector3(-7.63f, 1.65f, 1.000f), new Vector3(0.2f, 1.5f, 2.00f), Quaternion.identity), nextWallId++, leftWindowGroup); // South jamb (0.00 to 2.00)
        RegisterWall(SpawnCuboid(new Vector3(-7.63f, 1.65f, 6.335f), new Vector3(0.2f, 1.5f, 2.67f), Quaternion.identity), nextWallId++, leftWindowGroup); // North jamb (5.00 to 7.67)

        // Front outer wall with window (Z = -7.52, full X span -7.73 to +7.73 -> 15.46, window X = -1.50 to +1.50)
        const int frontWindowGroup = 2;
        RegisterWall(SpawnCuboid(new Vector3(0f, 0.45f, -7.52f), new Vector3(15.46f, 0.9f, 0.2f), Quaternion.identity), nextWallId++, frontWindowGroup);     // Sill
        RegisterWall(SpawnCuboid(new Vector3(0f, 2.70f, -7.52f), new Vector3(15.46f, 0.6f, 0.2f), Quaternion.identity), nextWallId++, frontWindowGroup);     // Header
        RegisterWall(SpawnCuboid(new Vector3(-4.615f, 1.65f, -7.52f), new Vector3(6.23f, 1.5f, 0.2f), Quaternion.identity), nextWallId++, frontWindowGroup); // West jamb (-7.73 to -1.50)
        RegisterWall(SpawnCuboid(new Vector3(4.615f, 1.65f, -7.52f), new Vector3(6.23f, 1.5f, 0.2f), Quaternion.identity), nextWallId++, frontWindowGroup);  // East jamb (+1.50 to +7.73)

        // =========================================================================
        // 2. INTERIOR ROOM PARTITIONS (Flush corners, symmetric doorways)
        // =========================================================================

        // Two horizontal walls dividing the 3 left rooms (X from -7.53 to -2.43 -> span 5.10, center -4.98)
        RegisterWall(SpawnCuboid(new Vector3(-4.98f, 1.5f, -4.43f), new Vector3(5.10f, 3f, 0.2f), Quaternion.identity), nextWallId++);
        RegisterWall(SpawnCuboid(new Vector3(-4.98f, 1.5f, 0.00f), new Vector3(5.10f, 3f, 0.2f), Quaternion.identity), nextWallId++);

        // Two symmetric vertical doorway walls on X = -2.53 between Z = -4.33 and Z = -0.10 (1.23m doorway in middle)
        // Upper jamb: Z = -1.60 to -0.10 (span 1.50, center -0.85) -> flush with Z = 0.00 wall
        RegisterWall(SpawnCuboid(new Vector3(-2.53f, 1.5f, -0.85f), new Vector3(0.2f, 3f, 1.50f), Quaternion.identity), nextWallId++);
        // Lower jamb: Z = -4.33 to -2.83 (span 1.50, center -3.58) -> flush with Z = -4.43 wall
        RegisterWall(SpawnCuboid(new Vector3(-2.53f, 1.5f, -3.58f), new Vector3(0.2f, 3f, 1.50f), Quaternion.identity), nextWallId++);

        // Upper-Left room east vertical wall: X = -1.54, Z from +1.87 to +7.47 (span 5.60, center +4.67)
        RegisterWall(SpawnCuboid(new Vector3(-1.54f, 1.5f, 4.67f), new Vector3(0.2f, 3f, 5.60f), Quaternion.identity), nextWallId++);

        // Short horizontal return wall at Z = +1.97: X from -2.63 to -0.03 (span 2.60, center -1.33)
        RegisterWall(SpawnCuboid(new Vector3(-1.33f, 1.5f, 1.97f), new Vector3(2.60f, 3f, 0.2f), Quaternion.identity), nextWallId++);

        // Low half-wall divider at X = -0.23: Z from -2.97 to +1.87 (span 4.84, center -0.55)
        RegisterWall(SpawnCuboid(new Vector3(-0.23f, 0.75f, -0.55f), new Vector3(0.4f, 1.5f, 4.84f), Quaternion.identity), nextWallId++);

        // =========================================================================
        // 3. PAINTABLE CEILING (Hidden from PC top-down camera via PCInvisible)
        // =========================================================================
        GameObject ceiling = SpawnCuboid(new Vector3(0f, 3.1f, 0f), new Vector3(15.6f, 0.2f, 15.6f), Quaternion.identity, "invisible");
        RegisterWall(ceiling, nextWallId++);
        ceiling.name = "PaintableCeiling_" + (nextWallId - 1);

        WallsReady?.Invoke();
    }

    private void RegisterWall(GameObject wallObject, int wallId, int paintGroupId = -1)
    {
        wallObject.name = "PaintableWall_" + wallId;
        var wall = wallObject.AddComponent<PaintableWall>();
        wall.Initialize(wallId, _wallPaintMaterial, paintGroupId);
        _paintableWalls.Add(wall);
    }
}