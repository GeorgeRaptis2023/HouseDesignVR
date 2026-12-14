using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

public class HouseArchitectureTests
{
    private static Type FindType(string name)
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            var type = assembly.GetType(name);
            if (type != null) return type;
        }
        throw new Exception("Missing type " + name);
    }

    private static object CreateSpec(
        string name,
        Vector3 bottomCenter,
        Quaternion rotation,
        float width,
        float height,
        float wallThickness,
        float openAngle = 0f,
        bool hingeAtPositiveSide = false,
        bool isEntranceDoor = false)
    {
        var specType = FindType("ArchitectureOpeningSpec");
        object spec = Activator.CreateInstance(specType);
        specType.GetField("Name").SetValue(spec, name);
        specType.GetField("BottomCenter").SetValue(spec, bottomCenter);
        specType.GetField("Rotation").SetValue(spec, rotation);
        specType.GetField("Width").SetValue(spec, width);
        specType.GetField("Height").SetValue(spec, height);
        specType.GetField("WallThickness").SetValue(spec, wallThickness);
        specType.GetField("OpenAngleDegrees").SetValue(spec, openAngle);
        specType.GetField("HingeAtPositiveSide").SetValue(spec, hingeAtPositiveSide);
        specType.GetField("IsEntranceDoor").SetValue(spec, isEntranceDoor);
        return spec;
    }

    private static void AssertNonModifiable(GameObject root)
    {
        Assert.IsEmpty(root.GetComponentsInChildren(FindType("PaintableWall"), true));
        Assert.IsEmpty(root.GetComponentsInChildren(FindType("NetworkGrabbable"), true));
        Assert.IsEmpty(root.GetComponentsInChildren(FindType("NetworkFurnitureCustomizer"), true));
        Assert.IsEmpty(root.GetComponentsInChildren<Rigidbody>(true));
    }

    [Test]
    public void ProceduralDoorsAndWindowsHaveNoModifiableComponents()
    {
        var builderType = FindType("HouseArchitectureBuilder");
        var materialsType = FindType("HouseArchitectureMaterials");
        var buildDoor = builderType.GetMethod("BuildDoor", BindingFlags.Public | BindingFlags.Static);
        var buildWindow = builderType.GetMethod("BuildWindow", BindingFlags.Public | BindingFlags.Static);

        var parent = new GameObject("TestArchitectureParent");
        var materials = (IDisposable)Activator.CreateInstance(materialsType);
        try
        {
            var entrance = (GameObject)buildDoor.Invoke(null, new[]
            {
                CreateSpec("Entrance", Vector3.zero, Quaternion.identity, 1.23f, 2.20f, 0.20f, 0f, false, true),
                parent.transform,
                materials,
                null
            });

            var interior = (GameObject)buildDoor.Invoke(null, new[]
            {
                CreateSpec("Interior", new Vector3(5f, 0f, 0f), Quaternion.identity, 1.23f, 2.20f, 0.20f, 95f, true, false),
                parent.transform,
                materials,
                null
            });

            var window = (GameObject)buildWindow.Invoke(null, new[]
            {
                CreateSpec("Window", new Vector3(10f, 0.9f, 0f), Quaternion.identity, 3.00f, 1.50f, 0.20f),
                parent.transform,
                materials,
                null
            });

            AssertNonModifiable(entrance);
            AssertNonModifiable(interior);
            AssertNonModifiable(window);

            Assert.Greater(entrance.GetComponentsInChildren<Renderer>().Length, 4);
            Assert.Greater(interior.GetComponentsInChildren<Renderer>().Length, 4);
            Assert.Greater(window.GetComponentsInChildren<Renderer>().Length, 4);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(parent);
            materials.Dispose();
        }
    }

    [Test]
    public void OpenInteriorDoorLeavesPassageClearWhileClosedDoorAndWindowBlock()
    {
        var builderType = FindType("HouseArchitectureBuilder");
        var materialsType = FindType("HouseArchitectureMaterials");
        var buildDoor = builderType.GetMethod("BuildDoor", BindingFlags.Public | BindingFlags.Static);
        var buildWindow = builderType.GetMethod("BuildWindow", BindingFlags.Public | BindingFlags.Static);

        var parent = new GameObject("TestPassageParent");
        var materials = (IDisposable)Activator.CreateInstance(materialsType);
        try
        {
            var openDoor = (GameObject)buildDoor.Invoke(null, new[]
            {
                CreateSpec("OpenDoor", new Vector3(0f, 0f, 0f), Quaternion.identity, 1.23f, 2.20f, 0.20f, 95f, false, false),
                parent.transform,
                materials,
                null
            });

            var closedDoor = (GameObject)buildDoor.Invoke(null, new[]
            {
                CreateSpec("ClosedDoor", new Vector3(10f, 0f, 0f), Quaternion.identity, 1.23f, 2.20f, 0.20f, 0f, false, true),
                parent.transform,
                materials,
                null
            });

            var window = (GameObject)buildWindow.Invoke(null, new[]
            {
                CreateSpec("Window", new Vector3(20f, 0.9f, 0f), Quaternion.identity, 3.00f, 1.50f, 0.20f),
                parent.transform,
                materials,
                null
            });

            Physics.SyncTransforms();

            // Center ray straight through open interior doorway must NOT hit any collider belonging to openDoor
            bool hitOpen = RayHitsHierarchy(new Ray(new Vector3(0f, 1.1f, -1f), Vector3.forward), 2f, openDoor.transform);
            Assert.IsFalse(hitOpen, "Open interior doorway center should be clear for walking.");

            // Center rays through closed entrance door and window MUST hit a collider
            bool hitClosed = RayHitsHierarchy(new Ray(new Vector3(10f, 1.1f, -1f), Vector3.forward), 2f, closedDoor.transform);
            Assert.IsTrue(hitClosed, "Closed entrance door should block the opening.");

            bool hitWindow = RayHitsHierarchy(new Ray(new Vector3(20f, 1.65f, -1f), Vector3.forward), 2f, window.transform);
            Assert.IsTrue(hitWindow, "Window should block the opening.");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(parent);
            materials.Dispose();
        }
    }

    [Test]
    public void CustomPrefabSlotStripsInteractiveComponentsAndFitsOpening()
    {
        var builderType = FindType("HouseArchitectureBuilder");
        var materialsType = FindType("HouseArchitectureMaterials");
        var buildWindow = builderType.GetMethod("BuildWindow", BindingFlags.Public | BindingFlags.Static);

        var parent = new GameObject("TestPrefabParent");
        var mockPrefab = GameObject.CreatePrimitive(PrimitiveType.Cube);
        mockPrefab.name = "MockWindowPrefab";
        mockPrefab.transform.localScale = new Vector3(2f, 1f, 0.1f);
        mockPrefab.AddComponent<Rigidbody>();

        var materials = (IDisposable)Activator.CreateInstance(materialsType);
        try
        {
            var built = (GameObject)buildWindow.Invoke(null, new[]
            {
                CreateSpec("FittedWindow", new Vector3(0f, 0.9f, 0f), Quaternion.identity, 3.00f, 1.50f, 0.20f),
                parent.transform,
                materials,
                mockPrefab
            });

            AssertNonModifiable(built);

            var renderer = built.GetComponentInChildren<Renderer>();
            Assert.IsNotNull(renderer);
            Assert.AreEqual(3.00f, renderer.bounds.size.x, 0.02f);
            Assert.AreEqual(1.50f, renderer.bounds.size.y, 0.02f);
            Assert.AreEqual(0.90f, renderer.bounds.min.y, 0.02f);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(mockPrefab);
            UnityEngine.Object.DestroyImmediate(parent);
            materials.Dispose();
        }
    }

    [Test]
    public void CustomOpenDoorPrefabStripsScriptsAndSwingsInwardIntoRoom()
    {
        var builderType = FindType("HouseArchitectureBuilder");
        var materialsType = FindType("HouseArchitectureMaterials");
        var buildDoor = builderType.GetMethod("BuildDoor", BindingFlags.Public | BindingFlags.Static);

        var parent = new GameObject("TestCustomDoorParent");
        var mockPrefab = new GameObject("MockWoodDoorPrefab");

        // Mimic Free Wood Door Pack hierarchy: Frame + Door pivoted at +X extending toward -X
        var frameLeft = GameObject.CreatePrimitive(PrimitiveType.Cube);
        frameLeft.name = "FrameLeft";
        frameLeft.transform.SetParent(mockPrefab.transform, false);
        frameLeft.transform.localPosition = new Vector3(-0.55f, 1.05f, 0f);
        frameLeft.transform.localScale = new Vector3(0.10f, 2.10f, 0.14f);

        var frameRight = GameObject.CreatePrimitive(PrimitiveType.Cube);
        frameRight.name = "FrameRight";
        frameRight.transform.SetParent(mockPrefab.transform, false);
        frameRight.transform.localPosition = new Vector3(0.55f, 1.05f, 0f);
        frameRight.transform.localScale = new Vector3(0.10f, 2.10f, 0.14f);

        var doorPivot = new GameObject("Door");
        doorPivot.transform.SetParent(mockPrefab.transform, false);
        doorPivot.transform.localPosition = new Vector3(0.50f, 0f, 0f);
        doorPivot.AddComponent<AudioSource>();

        var doorMesh = GameObject.CreatePrimitive(PrimitiveType.Cube);
        doorMesh.name = "DoorPanel";
        doorMesh.transform.SetParent(doorPivot.transform, false);
        doorMesh.transform.localPosition = new Vector3(-0.50f, 1.05f, 0f);
        doorMesh.transform.localScale = new Vector3(1.00f, 2.10f, 0.04f);

        var materials = (IDisposable)Activator.CreateInstance(materialsType);
        try
        {
            var built = (GameObject)buildDoor.Invoke(null, new[]
            {
                CreateSpec("OpenWoodDoor", Vector3.zero, Quaternion.identity, 1.23f, 2.20f, 0.20f, 95f, false, false),
                parent.transform,
                materials,
                mockPrefab
            });

            AssertNonModifiable(built);
            Assert.IsEmpty(built.GetComponentsInChildren<AudioSource>(true));
            Assert.IsEmpty(built.GetComponentsInChildren<MonoBehaviour>(true));

            Physics.SyncTransforms();

            // Center passage should be completely clear after swinging open
            bool hitCenter = RayHitsHierarchy(new Ray(new Vector3(0f, 1.1f, -1f), Vector3.forward), 2f, built.transform);
            Assert.IsFalse(hitCenter, "Custom open door prefab should swing clear of the doorway center.");

            // Door leaf panel should swing inward into +Z from the left (-X) jamb since hingeAtPositiveSide = false
            var panelTransform = built.transform.Find("MockWoodDoorPrefab/Door/DoorPanel");
            Assert.IsNotNull(panelTransform);
            Assert.Greater(panelTransform.position.z, 0.25f, "Custom door leaf should swing inward into +Z.");
            Assert.Less(panelTransform.position.x, -0.25f, "Custom door leaf should be hinged on the left (-X) jamb.");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(mockPrefab);
            UnityEngine.Object.DestroyImmediate(parent);
            materials.Dispose();
        }
    }

    [Test]
    public void ProceduralBalconyDoorAndSmallBathroomWindowAreNonModifiableAndSolid()
    {
        var builderType = FindType("HouseArchitectureBuilder");
        var materialsType = FindType("HouseArchitectureMaterials");
        var buildBalconyDoor = builderType.GetMethod("BuildBalconyDoor", BindingFlags.Public | BindingFlags.Static);
        var buildWindow = builderType.GetMethod("BuildWindow", BindingFlags.Public | BindingFlags.Static);

        Assert.IsNotNull(buildBalconyDoor, "HouseArchitectureBuilder.BuildBalconyDoor should exist.");

        var parent = new GameObject("TestBalconyAndBathParent");
        var materials = (IDisposable)Activator.CreateInstance(materialsType);
        try
        {
            var balconyDoor = (GameObject)buildBalconyDoor.Invoke(null, new[]
            {
                CreateSpec("BalconyDoor_LivingNorth", new Vector3(0f, 0f, 0f), Quaternion.identity, 2.20f, 2.40f, 0.20f),
                parent.transform,
                materials,
                null
            });

            var bathWindow = (GameObject)buildWindow.Invoke(null, new[]
            {
                CreateSpec("Window_BathroomWest", new Vector3(10f, 1.65f, 0f), Quaternion.identity, 1.20f, 0.75f, 0.20f),
                parent.transform,
                materials,
                null
            });

            AssertNonModifiable(balconyDoor);
            AssertNonModifiable(bathWindow);

            Assert.Greater(balconyDoor.GetComponentsInChildren<Renderer>().Length, 8);
            Assert.IsNull(bathWindow.transform.Find("Mullion_1"), "Small 1.20m bathroom window should be a clean single pane.");

            Physics.SyncTransforms();

            bool hitBalcony = RayHitsHierarchy(new Ray(new Vector3(0f, 1.2f, -1f), Vector3.forward), 2f, balconyDoor.transform);
            Assert.IsTrue(hitBalcony, "Closed balcony door should block the opening cleanly.");

            bool hitBathWindow = RayHitsHierarchy(new Ray(new Vector3(10f, 2.0f, -1f), Vector3.forward), 2f, bathWindow.transform);
            Assert.IsTrue(hitBathWindow, "Small bathroom window should block the opening cleanly.");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(parent);
            materials.Dispose();
        }
    }

    private static bool RayHitsHierarchy(Ray ray, float distance, Transform hierarchyRoot)
    {
        var hits = Physics.RaycastAll(ray, distance, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < hits.Length; i++)
        {
            if (hits[i].transform != null && hits[i].transform.IsChildOf(hierarchyRoot))
            {
                return true;
            }
        }
        return false;
    }
}
