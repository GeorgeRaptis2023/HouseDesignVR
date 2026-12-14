using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

public struct ArchitectureOpeningSpec
{
    public string Name;
    public Vector3 BottomCenter;
    public Quaternion Rotation;
    public float Width;
    public float Height;
    public float WallThickness;
    public float OpenAngleDegrees;
    public bool HingeAtPositiveSide;
    public bool IsEntranceDoor;
}

public sealed class HouseArchitectureMaterials : IDisposable
{
    private readonly List<Material> _owned = new List<Material>(8);

    public Material EntranceWood { get; }
    public Material EntranceFrame { get; }
    public Material InteriorWood { get; }
    public Material InteriorTrim { get; }
    public Material WindowFrame { get; }
    public Material WindowSill { get; }
    public Material HardwareMetal { get; }
    public Material Glass { get; }

    public HouseArchitectureMaterials()
    {
        EntranceWood = CreateOpaque("Arch_EntranceWood", new Color(0.29f, 0.20f, 0.13f, 1f), 0.05f, 0.32f);
        EntranceFrame = CreateOpaque("Arch_EntranceFrame", new Color(0.21f, 0.14f, 0.09f, 1f), 0.05f, 0.28f);
        InteriorWood = CreateOpaque("Arch_InteriorWood", new Color(0.65f, 0.48f, 0.35f, 1f), 0.04f, 0.30f);
        InteriorTrim = CreateOpaque("Arch_InteriorTrim", new Color(0.93f, 0.91f, 0.87f, 1f), 0.0f, 0.25f);
        WindowFrame = CreateOpaque("Arch_WindowFrame", new Color(0.18f, 0.20f, 0.23f, 1f), 0.35f, 0.45f);
        WindowSill = CreateOpaque("Arch_WindowSill", new Color(0.90f, 0.88f, 0.84f, 1f), 0.0f, 0.30f);
        HardwareMetal = CreateOpaque("Arch_HardwareMetal", new Color(0.77f, 0.64f, 0.40f, 1f), 0.85f, 0.65f);
        Glass = CreateTransparentGlass("Arch_WindowGlass", new Color(0.72f, 0.87f, 0.96f, 0.24f), 0.92f);
    }

    private static Shader ResolveLitShader()
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        return shader;
    }

    private Material CreateOpaque(string name, Color color, float metallic, float smoothness)
    {
        Shader shader = ResolveLitShader();
        var mat = shader != null ? new Material(shader) : new Material(Shader.Find("Hidden/InternalErrorShader"));
        mat.name = name;
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
        if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
        if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
        if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", smoothness);
        _owned.Add(mat);
        return mat;
    }

    private Material CreateTransparentGlass(string name, Color color, float smoothness)
    {
        Shader shader = ResolveLitShader();
        var mat = shader != null ? new Material(shader) : new Material(Shader.Find("Hidden/InternalErrorShader"));
        mat.name = name;

        if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
        if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 0f);
        if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
        if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
        if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0.05f);
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
        if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", smoothness);

        mat.SetOverrideTag("RenderType", "Transparent");
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
        mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;

        _owned.Add(mat);
        return mat;
    }

    public Material Track(Material mat)
    {
        if (mat != null) _owned.Add(mat);
        return mat;
    }

    public void Dispose()
    {
        for (int i = 0; i < _owned.Count; i++)
        {
            if (_owned[i] == null) continue;
            if (Application.isPlaying) UnityEngine.Object.Destroy(_owned[i]);
            else UnityEngine.Object.DestroyImmediate(_owned[i]);
        }
        _owned.Clear();
    }
}

public static class HouseArchitectureBuilder
{
    public static GameObject BuildDoor(
        ArchitectureOpeningSpec spec,
        Transform parent,
        HouseArchitectureMaterials materials,
        GameObject customPrefabOverride = null)
    {
        if (customPrefabOverride != null)
        {
            return BuildFromCustomPrefab(spec, parent, customPrefabOverride, materials, isWindow: false);
        }

        var root = new GameObject(spec.Name);
        root.transform.SetParent(parent, false);
        root.transform.SetPositionAndRotation(spec.BottomCenter, spec.Rotation);

        float frameThickness = 0.075f;
        float frameDepth = spec.WallThickness + 0.04f;
        float innerWidth = Mathf.Max(0.4f, spec.Width - frameThickness * 2f);
        float innerHeight = Mathf.Max(1.0f, spec.Height - frameThickness);

        Material frameMat = spec.IsEntranceDoor ? materials.EntranceFrame : materials.InteriorTrim;
        Material leafMat = spec.IsEntranceDoor ? materials.EntranceWood : materials.InteriorWood;
        Material panelTrimMat = spec.IsEntranceDoor ? materials.EntranceFrame : materials.InteriorTrim;

        // Outer frame: left jamb, right jamb, and top lintel (with solid colliders on the frame members)
        CreateBox(
            "LeftJamb",
            root.transform,
            new Vector3(-(spec.Width - frameThickness) * 0.5f, spec.Height * 0.5f, 0f),
            new Vector3(frameThickness, spec.Height, frameDepth),
            frameMat,
            keepCollider: true);

        CreateBox(
            "RightJamb",
            root.transform,
            new Vector3((spec.Width - frameThickness) * 0.5f, spec.Height * 0.5f, 0f),
            new Vector3(frameThickness, spec.Height, frameDepth),
            frameMat,
            keepCollider: true);

        CreateBox(
            "TopLintel",
            root.transform,
            new Vector3(0f, spec.Height - frameThickness * 0.5f, 0f),
            new Vector3(spec.Width, frameThickness, frameDepth),
            frameMat,
            keepCollider: true);

        if (spec.IsEntranceDoor)
        {
            // Subtle threshold strip on the closed exterior door (visual only)
            CreateBox(
                "Threshold",
                root.transform,
                new Vector3(0f, 0.008f, 0f),
                new Vector3(spec.Width, 0.016f, frameDepth + 0.02f),
                materials.WindowFrame,
                keepCollider: false);
        }

        // Door leaf pivot placed at the chosen inner jamb edge
        float leafThickness = spec.IsEntranceDoor ? 0.058f : 0.045f;
        float leafWidth = innerWidth - 0.008f;
        float leafHeight = innerHeight - 0.008f;
        bool isOpen = Mathf.Abs(spec.OpenAngleDegrees) > 0.5f;

        float hingeX = spec.HingeAtPositiveSide ? (innerWidth * 0.5f) : (-innerWidth * 0.5f);
        float hingeZ = isOpen ? (spec.WallThickness * 0.5f) : 0f;

        var hingePivot = new GameObject("DoorHingePivot");
        hingePivot.transform.SetParent(root.transform, false);
        hingePivot.transform.localPosition = new Vector3(hingeX, 0f, hingeZ);

        // Positive angle rotates +X toward -Z; pick sign so leaf always swings into +Z (inside the room).
        float yaw = spec.HingeAtPositiveSide ? Mathf.Abs(spec.OpenAngleDegrees) : -Mathf.Abs(spec.OpenAngleDegrees);
        hingePivot.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);

        float leafCenterX = spec.HingeAtPositiveSide ? (-leafWidth * 0.5f) : (leafWidth * 0.5f);
        float leafCenterY = leafHeight * 0.5f + 0.004f;

        var leafGo = CreateBox(
            "DoorLeaf",
            hingePivot.transform,
            new Vector3(leafCenterX, leafCenterY, 0f),
            new Vector3(leafWidth, leafHeight, leafThickness),
            leafMat,
            keepCollider: true);

        // Decorative raised panel moldings on both faces (visual only)
        AddDoorPanelMoulding(hingePivot.transform, leafCenterX, leafWidth, leafHeight, leafThickness, panelTrimMat);

        // Handles on both sides near the latch edge
        float handleSign = spec.HingeAtPositiveSide ? -1f : 1f;
        float handleX = leafCenterX + handleSign * (leafWidth * 0.5f - 0.10f);
        AddDoorHandles(hingePivot.transform, handleX, 1.00f, leafThickness, -handleSign, materials.HardwareMetal, spec.IsEntranceDoor);

        // For a closed door, ensure the entire opening has a clean solid blocker so nothing clips gaps
        if (!isOpen)
        {
            var blocker = new GameObject("ClosedDoorCollider");
            blocker.transform.SetParent(root.transform, false);
            blocker.transform.localPosition = new Vector3(0f, spec.Height * 0.5f, 0f);
            var col = blocker.AddComponent<BoxCollider>();
            col.size = new Vector3(spec.Width, spec.Height, spec.WallThickness);
            // Remove duplicate leaf collider since ClosedDoorCollider covers the full opening
            var leafCol = leafGo.GetComponent<Collider>();
            if (leafCol != null) DestroyObject(leafCol);
        }

        return root;
    }

    public static GameObject BuildWindow(
        ArchitectureOpeningSpec spec,
        Transform parent,
        HouseArchitectureMaterials materials,
        GameObject customPrefabOverride = null)
    {
        if (customPrefabOverride != null)
        {
            return BuildFromCustomPrefab(spec, parent, customPrefabOverride, materials, isWindow: true);
        }

        var root = new GameObject(spec.Name);
        root.transform.SetParent(parent, false);
        root.transform.SetPositionAndRotation(spec.BottomCenter, spec.Rotation);

        float frameThickness = 0.065f;
        float frameDepth = spec.WallThickness + 0.04f;
        float innerWidth = Mathf.Max(0.4f, spec.Width - frameThickness * 2f);
        float innerHeight = Mathf.Max(0.4f, spec.Height - frameThickness * 2f);

        // Protruding window sill ledge
        CreateBox(
            "Sill",
            root.transform,
            new Vector3(0f, frameThickness * 0.45f, 0f),
            new Vector3(spec.Width + 0.06f, frameThickness * 0.9f, spec.WallThickness + 0.10f),
            materials.WindowSill,
            keepCollider: false);

        // Perimeter frame members
        CreateBox(
            "TopFrame",
            root.transform,
            new Vector3(0f, spec.Height - frameThickness * 0.5f, 0f),
            new Vector3(spec.Width, frameThickness, frameDepth),
            materials.WindowFrame,
            keepCollider: false);

        CreateBox(
            "BottomFrame",
            root.transform,
            new Vector3(0f, frameThickness * 0.5f, 0f),
            new Vector3(spec.Width, frameThickness, frameDepth),
            materials.WindowFrame,
            keepCollider: false);

        CreateBox(
            "LeftFrame",
            root.transform,
            new Vector3(-(spec.Width - frameThickness) * 0.5f, spec.Height * 0.5f, 0f),
            new Vector3(frameThickness, spec.Height, frameDepth),
            materials.WindowFrame,
            keepCollider: false);

        CreateBox(
            "RightFrame",
            root.transform,
            new Vector3((spec.Width - frameThickness) * 0.5f, spec.Height * 0.5f, 0f),
            new Vector3(frameThickness, spec.Height, frameDepth),
            materials.WindowFrame,
            keepCollider: false);

        // Vertical mullions (3 balanced panes for wide windows, 2 for medium, 1 clean pane for small bathroom windows)
        int paneCount = spec.Width >= 2.2f ? 3 : (spec.Width >= 1.4f ? 2 : 1);
        float mullionWidth = 0.045f;
        for (int i = 1; i < paneCount; i++)
        {
            float t = (float)i / paneCount;
            float x = Mathf.Lerp(-innerWidth * 0.5f, innerWidth * 0.5f, t);
            CreateBox(
                "Mullion_" + i,
                root.transform,
                new Vector3(x, spec.Height * 0.5f, 0f),
                new Vector3(mullionWidth, innerHeight, spec.WallThickness * 0.65f),
                materials.WindowFrame,
                keepCollider: false);
        }

        // Translucent glass pane
        CreateBox(
            "GlassPane",
            root.transform,
            new Vector3(0f, spec.Height * 0.5f, 0f),
            new Vector3(innerWidth, innerHeight, 0.018f),
            materials.Glass,
            keepCollider: false);

        // Single clean solid collider covering the whole window opening
        var blocker = new GameObject("WindowCollider");
        blocker.transform.SetParent(root.transform, false);
        blocker.transform.localPosition = new Vector3(0f, spec.Height * 0.5f, 0f);
        var col = blocker.AddComponent<BoxCollider>();
        col.size = new Vector3(spec.Width, spec.Height, spec.WallThickness);

        return root;
    }

    public static GameObject BuildBalconyDoor(
        ArchitectureOpeningSpec spec,
        Transform parent,
        HouseArchitectureMaterials materials,
        GameObject customPrefabOverride = null)
    {
        if (customPrefabOverride != null)
        {
            return BuildFromCustomPrefab(spec, parent, customPrefabOverride, materials, isWindow: true);
        }

        var root = new GameObject(spec.Name);
        root.transform.SetParent(parent, false);
        root.transform.SetPositionAndRotation(spec.BottomCenter, spec.Rotation);

        float frameThickness = 0.065f;
        float frameDepth = spec.WallThickness + 0.04f;
        float thresholdHeight = 0.022f;
        float bottomRailHeight = 0.14f;
        float innerWidth = Mathf.Max(0.4f, spec.Width - frameThickness * 2f);
        float innerHeight = Mathf.Max(1.0f, spec.Height - frameThickness - thresholdHeight);

        // Low floor-level threshold track matching the window sill finish (no raised waist sill)
        CreateBox(
            "Threshold",
            root.transform,
            new Vector3(0f, thresholdHeight * 0.5f, 0f),
            new Vector3(spec.Width + 0.04f, thresholdHeight, spec.WallThickness + 0.08f),
            materials.WindowSill,
            keepCollider: false);

        // Perimeter dark frame members matching BuildWindow
        CreateBox(
            "TopFrame",
            root.transform,
            new Vector3(0f, spec.Height - frameThickness * 0.5f, 0f),
            new Vector3(spec.Width, frameThickness, frameDepth),
            materials.WindowFrame,
            keepCollider: false);

        CreateBox(
            "LeftFrame",
            root.transform,
            new Vector3(-(spec.Width - frameThickness) * 0.5f, spec.Height * 0.5f, 0f),
            new Vector3(frameThickness, spec.Height, frameDepth),
            materials.WindowFrame,
            keepCollider: false);

        CreateBox(
            "RightFrame",
            root.transform,
            new Vector3((spec.Width - frameThickness) * 0.5f, spec.Height * 0.5f, 0f),
            new Vector3(frameThickness, spec.Height, frameDepth),
            materials.WindowFrame,
            keepCollider: false);

        // Slim lower kick-plate rail above threshold so the opening reads as a glazed balcony door
        float sashDepth = spec.WallThickness * 0.55f;
        float kickRailCenterY = thresholdHeight + bottomRailHeight * 0.5f;
        CreateBox(
            "BottomKickRail",
            root.transform,
            new Vector3(0f, kickRailCenterY, 0f),
            new Vector3(innerWidth, bottomRailHeight, sashDepth),
            materials.WindowFrame,
            keepCollider: false);

        // Double-leaf central meeting stiles (two slim rails with a crisp center reveal)
        bool doubleLeaf = spec.Width >= 1.5f;
        float glassBottomY = thresholdHeight + bottomRailHeight;
        float glassHeight = Mathf.Max(0.4f, spec.Height - frameThickness - glassBottomY);
        float glassCenterY = glassBottomY + glassHeight * 0.5f;

        if (doubleLeaf)
        {
            float stileWidth = 0.042f;
            float stileGap = 0.008f;
            float stileOffsetX = (stileWidth + stileGap) * 0.5f;
            float stileHeight = innerHeight;
            float stileCenterY = thresholdHeight + stileHeight * 0.5f;

            CreateBox(
                "CenterStileLeft",
                root.transform,
                new Vector3(-stileOffsetX, stileCenterY, 0f),
                new Vector3(stileWidth, stileHeight, spec.WallThickness * 0.65f),
                materials.WindowFrame,
                keepCollider: false);

            CreateBox(
                "CenterStileRight",
                root.transform,
                new Vector3(stileOffsetX, stileCenterY, 0f),
                new Vector3(stileWidth, stileHeight, spec.WallThickness * 0.65f),
                materials.WindowFrame,
                keepCollider: false);
        }

        // Translucent glazed panels
        CreateBox(
            "GlassPane",
            root.transform,
            new Vector3(0f, glassCenterY, 0f),
            new Vector3(innerWidth, glassHeight, 0.018f),
            materials.Glass,
            keepCollider: false);

        // Vertical metallic balcony door handles (both interior +Z and exterior -Z faces)
        float handleX = doubleLeaf ? 0.032f : (innerWidth * 0.5f - 0.055f);
        float handleY = Mathf.Clamp(1.05f, glassBottomY + 0.15f, spec.Height - 0.35f);
        float handleOffsetZ = sashDepth * 0.5f + 0.022f;
        for (int side = -1; side <= 1; side += 2)
        {
            string suffix = side > 0 ? "Inner" : "Outer";
            float z = side * handleOffsetZ;

            // Backplate
            CreateBox(
                "HandlePlate_" + suffix,
                root.transform,
                new Vector3(handleX, handleY, side * (sashDepth * 0.5f + 0.005f)),
                new Vector3(0.024f, 0.15f, 0.010f),
                materials.HardwareMetal,
                keepCollider: false);

            // Vertical grip bar
            CreateBox(
                "HandleBar_" + suffix,
                root.transform,
                new Vector3(handleX, handleY - 0.045f, z),
                new Vector3(0.014f, 0.12f, 0.014f),
                materials.HardwareMetal,
                keepCollider: false);

            // Top standoff
            CreateBox(
                "HandleStem_" + suffix,
                root.transform,
                new Vector3(handleX, handleY + 0.015f, side * (sashDepth * 0.5f + 0.013f)),
                new Vector3(0.014f, 0.014f, 0.022f),
                materials.HardwareMetal,
                keepCollider: false);
        }

        // Single clean solid collider covering the whole closed balcony door opening (no balcony outside)
        var blocker = new GameObject("BalconyDoorCollider");
        blocker.transform.SetParent(root.transform, false);
        blocker.transform.localPosition = new Vector3(0f, spec.Height * 0.5f, 0f);
        var col = blocker.AddComponent<BoxCollider>();
        col.size = new Vector3(spec.Width, spec.Height, spec.WallThickness);

        return root;
    }

    private static GameObject BuildFromCustomPrefab(
        ArchitectureOpeningSpec spec,
        Transform parent,
        GameObject prefab,
        HouseArchitectureMaterials materials,
        bool isWindow)
    {
        var root = new GameObject(spec.Name);
        root.transform.SetParent(parent, false);
        root.transform.SetPositionAndRotation(spec.BottomCenter, spec.Rotation);

        GameObject instance = UnityEngine.Object.Instantiate(prefab, root.transform);
        instance.name = prefab.name;
        instance.transform.localPosition = Vector3.zero;
        instance.transform.localRotation = Quaternion.identity;

        StripInteractiveComponents(instance);
        UpgradeBuiltInMaterialsToUrp(instance, materials);

        // Measure bounds in root-local space to fit the exact opening cleanly
        if (TryComputeLocalBounds(root.transform, instance, out Bounds bounds) &&
            bounds.size.x > 0.001f && bounds.size.y > 0.001f)
        {
            // Align largest horizontal axis to opening width if the imported asset is rotated 90 degrees
            if (bounds.size.z > bounds.size.x * 1.35f)
            {
                instance.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
                TryComputeLocalBounds(root.transform, instance, out bounds);
            }

            float scaleX = spec.Width / Mathf.Max(0.01f, bounds.size.x);
            float scaleY = spec.Height / Mathf.Max(0.01f, bounds.size.y);
            float scaleZ = bounds.size.z > 0.01f
                ? Mathf.Clamp((spec.WallThickness + 0.04f) / bounds.size.z, Mathf.Min(scaleX, scaleY) * 0.5f, Mathf.Max(scaleX, scaleY) * 1.5f)
                : 1f;

            Vector3 s = instance.transform.localScale;
            instance.transform.localScale = new Vector3(s.x * scaleX, s.y * scaleY, s.z * scaleZ);

            if (TryComputeLocalBounds(root.transform, instance, out Bounds fitted))
            {
                Vector3 desiredCenter = new Vector3(0f, spec.Height * 0.5f, 0f);
                Vector3 offset = desiredCenter - fitted.center;
                offset.y = -fitted.min.y; // Anchor base exactly to Y = 0 (floor or sill)
                instance.transform.localPosition += offset;
            }
        }

        // If this is an open interior door prefab with a named door leaf child, match requested hinge side & swing inward into +Z
        if (!isWindow && Mathf.Abs(spec.OpenAngleDegrees) > 0.5f)
        {
            Transform leaf = FindDoorLeafTransform(instance.transform);
            if (leaf != null)
            {
                bool hingeAtPositiveSide = spec.HingeAtPositiveSide;
                if (TryComputeLocalBounds(root.transform, leaf.gameObject, out Bounds leafBounds))
                {
                    Vector3 pivotLocal = root.transform.InverseTransformPoint(leaf.position);
                    hingeAtPositiveSide = leafBounds.center.x < pivotLocal.x;
                }

                // If the prefab's hinge is on the opposite jamb from spec.HingeAtPositiveSide, flip 180 degrees around doorway center
                if (hingeAtPositiveSide != spec.HingeAtPositiveSide)
                {
                    Vector3 worldCenter = root.transform.TransformPoint(new Vector3(0f, spec.Height * 0.5f, 0f));
                    instance.transform.RotateAround(worldCenter, root.transform.up, 180f);
                    hingeAtPositiveSide = !hingeAtPositiveSide;
                }

                float yaw = hingeAtPositiveSide ? Mathf.Abs(spec.OpenAngleDegrees) : -Mathf.Abs(spec.OpenAngleDegrees);
                leaf.localRotation = leaf.localRotation * Quaternion.Euler(0f, yaw, 0f);
            }
        }

        // Ensure closed doors and windows always have a blocking collider
        if ((isWindow || Mathf.Abs(spec.OpenAngleDegrees) <= 0.5f) &&
            instance.GetComponentInChildren<Collider>() == null)
        {
            var col = root.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, spec.Height * 0.5f, 0f);
            col.size = new Vector3(spec.Width, spec.Height, spec.WallThickness);
        }

        return root;
    }

    public static void StripInteractiveComponents(GameObject root)
    {
        if (root == null) return;

        // Destroy all MonoBehaviours first so [RequireComponent] dependencies (e.g. DoorScript.Door -> AudioSource) release cleanly
        foreach (var comp in root.GetComponentsInChildren<NetworkGrabbable>(true)) DestroyObject(comp);
        foreach (var comp in root.GetComponentsInChildren<XRGrabInteractable>(true)) DestroyObject(comp);
        foreach (var comp in root.GetComponentsInChildren<NetworkFurnitureCustomizer>(true)) DestroyObject(comp);
        foreach (var comp in root.GetComponentsInChildren<PaintableWall>(true)) DestroyObject(comp);
        foreach (var comp in root.GetComponentsInChildren<NetworkBehaviour>(true)) DestroyObject(comp);
        foreach (var comp in root.GetComponentsInChildren<MonoBehaviour>(true)) DestroyObject(comp);
        foreach (var comp in root.GetComponentsInChildren<AudioSource>(true)) DestroyObject(comp);
        foreach (var comp in root.GetComponentsInChildren<Animator>(true)) DestroyObject(comp);
        foreach (var comp in root.GetComponentsInChildren<NetworkObject>(true)) DestroyObject(comp);
        foreach (var comp in root.GetComponentsInChildren<Rigidbody>(true)) DestroyObject(comp);
    }

    public static void UpgradeBuiltInMaterialsToUrp(GameObject root, HouseArchitectureMaterials tracker)
    {
        if (root == null) return;
        Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
        if (urpLit == null) return;

        var cache = new Dictionary<Material, Material>();
        var renderers = root.GetComponentsInChildren<Renderer>(true);
        for (int r = 0; r < renderers.Length; r++)
        {
            Renderer renderer = renderers[r];
            if (renderer == null) continue;

            Material[] mats = renderer.sharedMaterials;
            bool changed = false;
            for (int i = 0; i < mats.Length; i++)
            {
                Material src = mats[i];
                if (src == null || src.shader == null) continue;

                string shaderName = src.shader.name;
                bool isBuiltInStandard = shaderName == "Standard" ||
                                         shaderName == "Standard (Specular setup)" ||
                                         shaderName == "Hidden/InternalErrorShader";
                if (!isBuiltInStandard) continue;

                if (!cache.TryGetValue(src, out Material upgraded))
                {
                    upgraded = ConvertStandardMaterialToUrpLit(src, urpLit);
                    tracker?.Track(upgraded);
                    cache[src] = upgraded;
                }

                mats[i] = upgraded;
                changed = true;
            }

            if (changed)
            {
                renderer.sharedMaterials = mats;
            }
        }
    }

    private static Material ConvertStandardMaterialToUrpLit(Material src, Shader urpLit)
    {
        var dst = new Material(urpLit) { name = src.name + "_URP" };

        if (src.HasProperty("_MainTex"))
        {
            dst.SetTexture("_BaseMap", src.GetTexture("_MainTex"));
            dst.SetTextureScale("_BaseMap", src.GetTextureScale("_MainTex"));
            dst.SetTextureOffset("_BaseMap", src.GetTextureOffset("_MainTex"));
        }

        Color color = src.HasProperty("_Color") ? src.GetColor("_Color") : Color.white;
        color.a = 1f;
        dst.SetColor("_BaseColor", color);

        if (src.HasProperty("_BumpMap"))
        {
            Texture bump = src.GetTexture("_BumpMap");
            if (bump != null)
            {
                dst.SetTexture("_BumpMap", bump);
                dst.EnableKeyword("_NORMALMAP");
                if (src.HasProperty("_BumpScale")) dst.SetFloat("_BumpScale", src.GetFloat("_BumpScale"));
            }
        }

        if (src.HasProperty("_MetallicGlossMap"))
        {
            Texture metMap = src.GetTexture("_MetallicGlossMap");
            if (metMap != null)
            {
                dst.SetTexture("_MetallicGlossMap", metMap);
                dst.EnableKeyword("_METALLICSPECGLOSSMAP");
            }
        }

        if (src.HasProperty("_OcclusionMap"))
        {
            Texture occ = src.GetTexture("_OcclusionMap");
            if (occ != null)
            {
                dst.SetTexture("_OcclusionMap", occ);
                if (src.HasProperty("_OcclusionStrength")) dst.SetFloat("_OcclusionStrength", src.GetFloat("_OcclusionStrength"));
            }
        }

        if (src.HasProperty("_Metallic")) dst.SetFloat("_Metallic", src.GetFloat("_Metallic"));

        float smoothness = src.HasProperty("_Glossiness") ? src.GetFloat("_Glossiness") : 0.35f;
        if (src.HasProperty("_GlossMapScale") && src.HasProperty("_MetallicGlossMap") && src.GetTexture("_MetallicGlossMap") != null)
        {
            smoothness = Mathf.Min(smoothness, src.GetFloat("_GlossMapScale") * 0.55f);
        }
        dst.SetFloat("_Smoothness", Mathf.Clamp01(smoothness));

        return dst;
    }

    private static Transform FindDoorLeafTransform(Transform root)
    {
        string[] candidateNames = { "DoorLeaf", "DoorHingePivot", "DoorPanel", "Door", "Pivot" };
        var all = root.GetComponentsInChildren<Transform>(true);
        for (int n = 0; n < candidateNames.Length; n++)
        {
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != root && string.Equals(all[i].name, candidateNames[n], StringComparison.OrdinalIgnoreCase))
                {
                    return all[i];
                }
            }
        }
        return null;
    }

    private static bool TryComputeLocalBounds(Transform spaceRoot, GameObject target, out Bounds localBounds)
    {
        Renderer[] renderers = target.GetComponentsInChildren<Renderer>(true);
        bool hasAny = false;
        localBounds = default;

        for (int i = 0; i < renderers.Length; i++)
        {
            if (renderers[i] == null) continue;
            Bounds wb = renderers[i].bounds;
            Vector3 min = wb.min;
            Vector3 max = wb.max;

            for (int cx = 0; cx < 2; cx++)
            {
                for (int cy = 0; cy < 2; cy++)
                {
                    for (int cz = 0; cz < 2; cz++)
                    {
                        Vector3 corner = new Vector3(
                            cx == 0 ? min.x : max.x,
                            cy == 0 ? min.y : max.y,
                            cz == 0 ? min.z : max.z);
                        Vector3 localPt = spaceRoot.InverseTransformPoint(corner);
                        if (!hasAny)
                        {
                            localBounds = new Bounds(localPt, Vector3.zero);
                            hasAny = true;
                        }
                        else
                        {
                            localBounds.Encapsulate(localPt);
                        }
                    }
                }
            }
        }

        return hasAny;
    }

    private static void AddDoorPanelMoulding(
        Transform pivot,
        float leafCenterX,
        float leafWidth,
        float leafHeight,
        float leafThickness,
        Material trimMat)
    {
        float insetWidth = Mathf.Max(0.25f, leafWidth - 0.24f);
        float upperHeight = leafHeight * 0.36f;
        float lowerHeight = leafHeight * 0.34f;
        float upperY = leafHeight * 0.72f;
        float lowerY = leafHeight * 0.27f;
        float depth = leafThickness + 0.014f;

        CreateBox("UpperPanel", pivot, new Vector3(leafCenterX, upperY, 0f), new Vector3(insetWidth, upperHeight, depth), trimMat, keepCollider: false);
        CreateBox("LowerPanel", pivot, new Vector3(leafCenterX, lowerY, 0f), new Vector3(insetWidth, lowerHeight, depth), trimMat, keepCollider: false);
    }

    private static void AddDoorHandles(
        Transform pivot,
        float handleX,
        float handleY,
        float leafThickness,
        float leverDirX,
        Material metalMat,
        bool includeDeadbolt)
    {
        float faceOffset = leafThickness * 0.5f;
        for (int side = -1; side <= 1; side += 2)
        {
            string suffix = side > 0 ? "In" : "Out";
            float zPlate = side * (faceOffset + 0.006f);
            float zStem = side * (faceOffset + 0.028f);
            float zLever = side * (faceOffset + 0.048f);

            // Escutcheon backplate
            CreateBox("HandlePlate_" + suffix, pivot, new Vector3(handleX, handleY, zPlate), new Vector3(0.045f, 0.14f, 0.012f), metalMat, keepCollider: false);
            // Lever stem
            CreateBox("HandleStem_" + suffix, pivot, new Vector3(handleX, handleY, zStem), new Vector3(0.022f, 0.022f, 0.044f), metalMat, keepCollider: false);
            // Lever grip extending toward center of door
            CreateBox("HandleLever_" + suffix, pivot, new Vector3(handleX + leverDirX * 0.048f, handleY, zLever), new Vector3(0.115f, 0.020f, 0.020f), metalMat, keepCollider: false);

            if (includeDeadbolt)
            {
                CreateBox("Deadbolt_" + suffix, pivot, new Vector3(handleX, handleY + 0.12f, zPlate), new Vector3(0.042f, 0.042f, 0.016f), metalMat, keepCollider: false);
            }
        }
    }

    private static GameObject CreateBox(
        string name,
        Transform parent,
        Vector3 localPos,
        Vector3 localScale,
        Material material,
        bool keepCollider)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localRotation = Quaternion.identity;
        go.transform.localScale = localScale;

        var renderer = go.GetComponent<MeshRenderer>();
        if (renderer != null && material != null)
        {
            renderer.sharedMaterial = material;
        }

        if (!keepCollider)
        {
            var col = go.GetComponent<Collider>();
            if (col != null) DestroyObject(col);
        }

        return go;
    }

    private static void DestroyObject(UnityEngine.Object obj)
    {
        if (obj == null) return;
        if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
        else UnityEngine.Object.DestroyImmediate(obj);
    }
}
