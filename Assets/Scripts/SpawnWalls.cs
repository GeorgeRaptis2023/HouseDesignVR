using UnityEngine;

public class SpawnWalls : MonoBehaviour
{
    [SerializeField, Tooltip("Base material for independently paintable room walls.")]
    private Material _wallPaintMaterial;

    [Header("Static Doors & Windows (Non-Modifiable)")]
    [SerializeField, Tooltip("Optional custom prefab for the closed entrance door. Leave empty to use the built-in procedural door.")]
    private GameObject _entranceDoorPrefab;
    [SerializeField, Tooltip("Optional custom prefab for open interior doors (bathroom & bedroom). Leave empty to use the built-in procedural doors.")]
    private GameObject _interiorDoorPrefab;
    [SerializeField, Tooltip("Optional custom prefab for the 3.0m x 1.5m windows. Leave empty to use the built-in procedural windows.")]
    private GameObject _windowPrefab;
    [SerializeField, Tooltip("Optional custom prefab for the closed Living Room balcony door. Leave empty to use the built-in procedural balcony door.")]
    private GameObject _balconyDoorPrefab;
    [SerializeField, Range(60f, 120f), Tooltip("Opening angle for static interior doors (bathroom & bedroom).")]
    private float _interiorDoorOpenAngle = 95f;

    private readonly System.Collections.Generic.List<PaintableWall> _paintableWalls = new System.Collections.Generic.List<PaintableWall>(32);
    private HouseArchitectureMaterials _architectureMaterials;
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
        // 1. OUTER SHELL (X: -7.50 to +7.50, Z: -7.52 to +7.57, thickness: 0.20m)
        //    Inner faces at X = ±7.40 rest 10cm inside the ±7.50 floor plane (zero skybox gap).
        // =========================================================================

        // Right (East) outer wall (X = +7.50, Z: -7.62 to +7.67 -> span 15.29, South-East window Z = -5.50 to -2.50)
        const int eastWindowGroup = 8;
        RegisterWall(SpawnCuboid(new Vector3(7.50f, 0.45f, 0.025f), new Vector3(0.2f, 0.9f, 15.29f), Quaternion.identity), nextWallId++, eastWindowGroup);    // Sill
        RegisterWall(SpawnCuboid(new Vector3(7.50f, 2.70f, 0.025f), new Vector3(0.2f, 0.6f, 15.29f), Quaternion.identity), nextWallId++, eastWindowGroup);    // Header
        RegisterWall(SpawnCuboid(new Vector3(7.50f, 1.65f, -6.560f), new Vector3(0.2f, 1.5f, 2.12f), Quaternion.identity), nextWallId++, eastWindowGroup);    // South jamb (-7.62 to -5.50)
        RegisterWall(SpawnCuboid(new Vector3(7.50f, 1.65f, 2.585f), new Vector3(0.2f, 1.5f, 10.17f), Quaternion.identity), nextWallId++, eastWindowGroup);    // North jamb (-2.50 to +7.67)

        // Back (North) outer wall (Z = +7.57) — split at X = -1.54 so Kitchen & Living Room paint separately
        // Left section (Kitchen): X = -7.40 to -1.54 (span 5.86, center -4.47)
        RegisterWall(SpawnCuboid(new Vector3(-4.47f, 1.5f, 7.57f), new Vector3(5.86f, 3f, 0.2f), Quaternion.identity), nextWallId++);
        // Right section (Living Room) with closed Balcony Door cutout (X = -1.54 to +7.40, door X = +1.83 to +4.03, Y = 0..2.40)
        const int northBalconyDoorGroup = 6;
        RegisterWall(SpawnCuboid(new Vector3(2.930f, 2.70f, 7.57f), new Vector3(8.94f, 0.60f, 0.2f), Quaternion.identity), nextWallId++, northBalconyDoorGroup); // Header
        RegisterWall(SpawnCuboid(new Vector3(0.145f, 1.20f, 7.57f), new Vector3(3.37f, 2.40f, 0.2f), Quaternion.identity), nextWallId++, northBalconyDoorGroup); // West jamb (-1.54 to +1.83)
        RegisterWall(SpawnCuboid(new Vector3(5.715f, 1.20f, 7.57f), new Vector3(3.37f, 2.40f, 0.2f), Quaternion.identity), nextWallId++, northBalconyDoorGroup); // East jamb (+4.03 to +7.40)

        // Left outer wall (X = -7.50) — continuous Z seams at -4.43 and 0.00 (zero gaps)
        // Bottom-Left hallway end wall with closed entrance doorway (Z = -7.62 to -4.43, door Z = -6.58 to -5.35, Y = 0..2.20)
        const int entranceDoorGroup = 3;
        RegisterWall(SpawnCuboid(new Vector3(-7.50f, 2.60f, -6.025f), new Vector3(0.2f, 0.80f, 3.19f), Quaternion.identity), nextWallId++, entranceDoorGroup); // Header
        RegisterWall(SpawnCuboid(new Vector3(-7.50f, 1.10f, -7.100f), new Vector3(0.2f, 2.20f, 1.04f), Quaternion.identity), nextWallId++, entranceDoorGroup); // South jamb (-7.62 to -6.58)
        RegisterWall(SpawnCuboid(new Vector3(-7.50f, 1.10f, -4.890f), new Vector3(0.2f, 2.20f, 0.92f), Quaternion.identity), nextWallId++, entranceDoorGroup); // North jamb (-5.35 to -4.43)
        // Mid-Left (Bathroom) wall with small high window (Z = -4.43 to 0.00 -> span 4.43, window Z = -3.75 to -2.55, Y = 1.65..2.40)
        const int bathroomWindowGroup = 7;
        RegisterWall(SpawnCuboid(new Vector3(-7.50f, 0.825f, -2.215f), new Vector3(0.2f, 1.65f, 4.43f), Quaternion.identity), nextWallId++, bathroomWindowGroup); // Sill
        RegisterWall(SpawnCuboid(new Vector3(-7.50f, 2.700f, -2.215f), new Vector3(0.2f, 0.60f, 4.43f), Quaternion.identity), nextWallId++, bathroomWindowGroup); // Header
        RegisterWall(SpawnCuboid(new Vector3(-7.50f, 2.025f, -4.090f), new Vector3(0.2f, 0.75f, 0.68f), Quaternion.identity), nextWallId++, bathroomWindowGroup); // South jamb (-4.43 to -3.75)
        RegisterWall(SpawnCuboid(new Vector3(-7.50f, 2.025f, -1.275f), new Vector3(0.2f, 0.75f, 2.55f), Quaternion.identity), nextWallId++, bathroomWindowGroup); // North jamb (-2.55 to 0.00)

        // Upper-Left room window wall (Z = 0.00 to +7.67 -> span 7.67, center +3.835, window Z = 2.00 to 5.00)
        const int leftWindowGroup = 1;
        RegisterWall(SpawnCuboid(new Vector3(-7.50f, 0.45f, 3.835f), new Vector3(0.2f, 0.9f, 7.67f), Quaternion.identity), nextWallId++, leftWindowGroup); // Sill
        RegisterWall(SpawnCuboid(new Vector3(-7.50f, 2.70f, 3.835f), new Vector3(0.2f, 0.6f, 7.67f), Quaternion.identity), nextWallId++, leftWindowGroup); // Header
        RegisterWall(SpawnCuboid(new Vector3(-7.50f, 1.65f, 1.000f), new Vector3(0.2f, 1.5f, 2.00f), Quaternion.identity), nextWallId++, leftWindowGroup); // South jamb (0.00 to 2.00)
        RegisterWall(SpawnCuboid(new Vector3(-7.50f, 1.65f, 6.335f), new Vector3(0.2f, 1.5f, 2.67f), Quaternion.identity), nextWallId++, leftWindowGroup); // North jamb (5.00 to 7.67)

        // Front outer wall with window (Z = -7.52, full X span -7.60 to +7.60 -> 15.20, window X = -1.50 to +1.50)
        const int frontWindowGroup = 2;
        RegisterWall(SpawnCuboid(new Vector3(0f, 0.45f, -7.52f), new Vector3(15.20f, 0.9f, 0.2f), Quaternion.identity), nextWallId++, frontWindowGroup);     // Sill
        RegisterWall(SpawnCuboid(new Vector3(0f, 2.70f, -7.52f), new Vector3(15.20f, 0.6f, 0.2f), Quaternion.identity), nextWallId++, frontWindowGroup);     // Header
        RegisterWall(SpawnCuboid(new Vector3(-4.55f, 1.65f, -7.52f), new Vector3(6.10f, 1.5f, 0.2f), Quaternion.identity), nextWallId++, frontWindowGroup);  // West jamb (-7.60 to -1.50)
        RegisterWall(SpawnCuboid(new Vector3(4.55f, 1.65f, -7.52f), new Vector3(6.10f, 1.5f, 0.2f), Quaternion.identity), nextWallId++, frontWindowGroup);   // East jamb (+1.50 to +7.60)

        // =========================================================================
        // 2. INTERIOR ROOM PARTITIONS (Flush corners, symmetric doorways)
        // =========================================================================

        // Two horizontal walls dividing the 3 left rooms (X from -7.40 to -2.43 -> span 4.97, center -4.915)
        RegisterWall(SpawnCuboid(new Vector3(-4.915f, 1.5f, -4.43f), new Vector3(4.97f, 3f, 0.2f), Quaternion.identity), nextWallId++);
        RegisterWall(SpawnCuboid(new Vector3(-4.915f, 1.5f, 0.00f), new Vector3(4.97f, 3f, 0.2f), Quaternion.identity), nextWallId++);

        // Bathroom doorway wall on X = -2.53 between Z = -4.33 and Z = -0.10 (1.23m x 2.20m doorway in middle)
        const int bathroomDoorGroup = 4;
        // Upper jamb: Z = -1.60 to -0.10 (span 1.50, center -0.85) -> flush with Z = 0.00 wall
        RegisterWall(SpawnCuboid(new Vector3(-2.53f, 1.5f, -0.85f), new Vector3(0.2f, 3f, 1.50f), Quaternion.identity), nextWallId++, bathroomDoorGroup);
        // Lower jamb: Z = -4.33 to -2.83 (span 1.50, center -3.58) -> flush with Z = -4.43 wall
        RegisterWall(SpawnCuboid(new Vector3(-2.53f, 1.5f, -3.58f), new Vector3(0.2f, 3f, 1.50f), Quaternion.identity), nextWallId++, bathroomDoorGroup);
        // Doorway header: Z = -2.83 to -1.60 (span 1.23, center -2.215, Y = 2.20 to 3.00)
        RegisterWall(SpawnCuboid(new Vector3(-2.53f, 2.60f, -2.215f), new Vector3(0.2f, 0.80f, 1.23f), Quaternion.identity), nextWallId++, bathroomDoorGroup);

        // Bedroom doorway wall on X = -2.53 between Z = +0.10 and Z = +1.87 (1.23m x 2.20m doorway centered at Z = +0.985)
        const int bedroomDoorGroup = 5;
        // South jamb: Z = +0.10 to +0.37 (span 0.27, center +0.235) -> flush with Z = 0.00 wall
        RegisterWall(SpawnCuboid(new Vector3(-2.53f, 1.5f, 0.235f), new Vector3(0.2f, 3f, 0.27f), Quaternion.identity), nextWallId++, bedroomDoorGroup);
        // North jamb: Z = +1.60 to +1.87 (span 0.27, center +1.735) -> flush with Z = +1.97 return wall
        RegisterWall(SpawnCuboid(new Vector3(-2.53f, 1.5f, 1.735f), new Vector3(0.2f, 3f, 0.27f), Quaternion.identity), nextWallId++, bedroomDoorGroup);
        // Doorway header: Z = +0.37 to +1.60 (span 1.23, center +0.985, Y = 2.20 to 3.00)
        RegisterWall(SpawnCuboid(new Vector3(-2.53f, 2.60f, 0.985f), new Vector3(0.2f, 0.80f, 1.23f), Quaternion.identity), nextWallId++, bedroomDoorGroup);

        // Upper-Left room east vertical wall: X = -1.54, Z from +1.87 to +7.47 (span 5.60, center +4.67)
        RegisterWall(SpawnCuboid(new Vector3(-1.54f, 1.5f, 4.67f), new Vector3(0.2f, 3f, 5.60f), Quaternion.identity), nextWallId++);

        // Short horizontal return wall at Z = +1.97: X from -2.63 to -0.03 (span 2.60, center -1.33)
        RegisterWall(SpawnCuboid(new Vector3(-1.33f, 1.5f, 1.97f), new Vector3(2.60f, 3f, 0.2f), Quaternion.identity), nextWallId++);

        // Low half-wall divider at X = -0.23: Z from -2.97 to +1.87 (span 4.84, center -0.55)
        RegisterWall(SpawnCuboid(new Vector3(-0.23f, 0.75f, -0.55f), new Vector3(0.4f, 1.5f, 4.84f), Quaternion.identity), nextWallId++);

        // =========================================================================
        // 3. PAINTABLE CEILING (Hidden from PC top-down camera via PCInvisible)
        // =========================================================================
        GameObject ceiling = SpawnCuboid(new Vector3(0f, 3.1f, 0f), new Vector3(15.34f, 0.2f, 15.6f), Quaternion.identity, "invisible");
        RegisterWall(ceiling, nextWallId++);
        ceiling.name = "PaintableCeiling_" + (nextWallId - 1);

        // =========================================================================
        // 4. STATIC NON-MODIFIABLE DOORS & WINDOWS
        // =========================================================================
        SpawnStaticDoorsAndWindows();

        WallsReady?.Invoke();
    }

    private void SpawnStaticDoorsAndWindows()
    {
        _architectureMaterials?.Dispose();
        _architectureMaterials = new HouseArchitectureMaterials();

        var architectureRoot = new GameObject("HouseArchitecture");

        // Closed Entrance Door at the end of the bottom-left hallway (X = -7.50, Z = -6.58..-5.35)
        HouseArchitectureBuilder.BuildDoor(
            new ArchitectureOpeningSpec
            {
                Name = "EntranceDoor_Closed",
                BottomCenter = new Vector3(-7.50f, 0f, -5.965f),
                Rotation = Quaternion.Euler(0f, 90f, 0f),
                Width = 1.23f,
                Height = 2.20f,
                WallThickness = 0.20f,
                OpenAngleDegrees = 0f,
                HingeAtPositiveSide = false,
                IsEntranceDoor = true
            },
            architectureRoot.transform,
            _architectureMaterials,
            _entranceDoorPrefab);

        // Open Bathroom Door (Mid-Left room, X = -2.53, Z = -2.83..-1.60, swings inward into bathroom)
        HouseArchitectureBuilder.BuildDoor(
            new ArchitectureOpeningSpec
            {
                Name = "BathroomDoor_Open",
                BottomCenter = new Vector3(-2.53f, 0f, -2.215f),
                Rotation = Quaternion.Euler(0f, -90f, 0f),
                Width = 1.23f,
                Height = 2.20f,
                WallThickness = 0.20f,
                OpenAngleDegrees = _interiorDoorOpenAngle,
                HingeAtPositiveSide = true,
                IsEntranceDoor = false
            },
            architectureRoot.transform,
            _architectureMaterials,
            _interiorDoorPrefab);

        // Open Bedroom Door (Upper-Left room, X = -2.53, Z = +0.37..+1.60, swings inward into bedroom)
        HouseArchitectureBuilder.BuildDoor(
            new ArchitectureOpeningSpec
            {
                Name = "BedroomDoor_Open",
                BottomCenter = new Vector3(-2.53f, 0f, 0.985f),
                Rotation = Quaternion.Euler(0f, -90f, 0f),
                Width = 1.23f,
                Height = 2.20f,
                WallThickness = 0.20f,
                OpenAngleDegrees = _interiorDoorOpenAngle,
                HingeAtPositiveSide = false,
                IsEntranceDoor = false
            },
            architectureRoot.transform,
            _architectureMaterials,
            _interiorDoorPrefab);

        // Bedroom Window (West outer wall cutout: X = -7.50, Z = +2.00..+5.00, Y = 0.90..2.40)
        HouseArchitectureBuilder.BuildWindow(
            new ArchitectureOpeningSpec
            {
                Name = "Window_BedroomWest",
                BottomCenter = new Vector3(-7.50f, 0.90f, 3.50f),
                Rotation = Quaternion.Euler(0f, 90f, 0f),
                Width = 3.00f,
                Height = 1.50f,
                WallThickness = 0.20f
            },
            architectureRoot.transform,
            _architectureMaterials,
            _windowPrefab);

        // Living Room Window (Front outer wall cutout: Z = -7.52, X = -1.50..+1.50, Y = 0.90..2.40)
        HouseArchitectureBuilder.BuildWindow(
            new ArchitectureOpeningSpec
            {
                Name = "Window_LivingFront",
                BottomCenter = new Vector3(0f, 0.90f, -7.52f),
                Rotation = Quaternion.identity,
                Width = 3.00f,
                Height = 1.50f,
                WallThickness = 0.20f
            },
            architectureRoot.transform,
            _architectureMaterials,
            _windowPrefab);

        // Living Room Balcony Door (North outer wall cutout: Z = +7.57, X = +1.83..+4.03, Y = 0.00..2.40, closed)
        HouseArchitectureBuilder.BuildBalconyDoor(
            new ArchitectureOpeningSpec
            {
                Name = "BalconyDoor_LivingNorth",
                BottomCenter = new Vector3(2.93f, 0f, 7.57f),
                Rotation = Quaternion.Euler(0f, 180f, 0f),
                Width = 2.20f,
                Height = 2.40f,
                WallThickness = 0.20f
            },
            architectureRoot.transform,
            _architectureMaterials,
            _balconyDoorPrefab);

        // Bathroom Small Window (West outer wall cutout: X = -7.50, Z = -3.75..-2.55, Y = 1.65..2.40)
        HouseArchitectureBuilder.BuildWindow(
            new ArchitectureOpeningSpec
            {
                Name = "Window_BathroomWest",
                BottomCenter = new Vector3(-7.50f, 1.65f, -3.15f),
                Rotation = Quaternion.Euler(0f, 90f, 0f),
                Width = 1.20f,
                Height = 0.75f,
                WallThickness = 0.20f
            },
            architectureRoot.transform,
            _architectureMaterials,
            _windowPrefab);

        // East-South Window (East outer wall cutout: X = +7.50, Z = -5.50..-2.50, Y = 0.90..2.40)
        HouseArchitectureBuilder.BuildWindow(
            new ArchitectureOpeningSpec
            {
                Name = "Window_EastSouth",
                BottomCenter = new Vector3(7.50f, 0.90f, -4.00f),
                Rotation = Quaternion.Euler(0f, -90f, 0f),
                Width = 3.00f,
                Height = 1.50f,
                WallThickness = 0.20f
            },
            architectureRoot.transform,
            _architectureMaterials,
            _windowPrefab);
    }

    private void OnDestroy()
    {
        _architectureMaterials?.Dispose();
        _architectureMaterials = null;
    }

    private void RegisterWall(GameObject wallObject, int wallId, int paintGroupId = -1)
    {
        wallObject.name = "PaintableWall_" + wallId;
        var wall = wallObject.AddComponent<PaintableWall>();
        wall.Initialize(wallId, _wallPaintMaterial, paintGroupId);
        _paintableWalls.Add(wall);
    }
}