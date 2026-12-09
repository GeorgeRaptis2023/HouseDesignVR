using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

[InitializeOnLoad]
public static class VRAvatarPrefabSetup
{
    private const string VrRigPrefabPath = "Assets/Prefabs/XR Origin (XR Rig).prefab";
    private const string AvatarModelsFolder = "Assets/Models/Avatar";
    private const float QuaterniusHumanScale = 0.37f;

    private static readonly (string humanName, string boneName)[] QuaterniusBoneMap =
    {
        ("Hips", "Body"),
        ("Spine", "Abdomen"),
        ("Chest", "Torso"),
        ("Neck", "Neck"),
        ("Head", "Head"),
        ("LeftShoulder", "Shoulder.L"),
        ("LeftUpperArm", "UpperArm.L"),
        ("LeftLowerArm", "LowerArm.L"),
        ("LeftHand", "Palm.L"),
        ("RightShoulder", "Shoulder.R"),
        ("RightUpperArm", "UpperArm.R"),
        ("RightLowerArm", "LowerArm.R"),
        ("RightHand", "Palm.R"),
        ("LeftUpperLeg", "UpperLeg.L"),
        ("LeftLowerLeg", "LowerLeg.L"),
        ("LeftFoot", "LowerLeg.L_end"),
        ("RightUpperLeg", "UpperLeg.R"),
        ("RightLowerLeg", "LowerLeg.R"),
        ("RightFoot", "LowerLeg.R_end")
    };

    static VRAvatarPrefabSetup()
    {
        EditorApplication.delayCall += EnsureVrRigWiredOnce;
    }

    private static void EnsureVrRigWiredOnce()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (Application.dataPath.Replace('\\', '/').Contains("/Library/VP/")) return;

        var prefabAsset = AssetDatabase.LoadAssetAtPath<GameObject>(VrRigPrefabPath);
        if (prefabAsset == null) return;
        if (prefabAsset.GetComponent<VRAvatarController>() != null) return;

        WireVrOriginPrefab();
    }

    [MenuItem("Tools/VR Avatar/Wire XR Origin Prefab")]
    public static void WireVrOriginPrefab()
    {
        var prefabAsset = AssetDatabase.LoadAssetAtPath<GameObject>(VrRigPrefabPath);
        if (prefabAsset == null)
        {
            Debug.LogError("[VRAvatarPrefabSetup] Could not find VR rig prefab at: " + VrRigPrefabPath);
            return;
        }

        GameObject root = PrefabUtility.LoadPrefabContents(VrRigPrefabPath);
        try
        {
            Transform cameraOffset = FindChildByName(root.transform, "Camera Offset");
            Transform mainCamera = FindChildByName(root.transform, "Main Camera");
            Transform leftHandPose = FindChildByName(root.transform, "Left Controller Network Pose");
            Transform rightHandPose = FindChildByName(root.transform, "Right Controller Network Pose");

            // Create VRAvatarRoot/AvatarModelSlot container
            Transform avatarRoot = root.transform.Find("VRAvatarRoot");
            if (avatarRoot == null)
            {
                var rootGo = new GameObject("VRAvatarRoot");
                rootGo.layer = 0; // Default layer (visible to PC camera)
                rootGo.transform.SetParent(root.transform, false);
                avatarRoot = rootGo.transform;
            }

            Transform avatarModelSlot = avatarRoot.Find("AvatarModelSlot");
            if (avatarModelSlot == null)
            {
                var slotGo = new GameObject("AvatarModelSlot");
                slotGo.layer = 0;
                slotGo.transform.SetParent(avatarRoot, false);
                avatarModelSlot = slotGo.transform;
            }

            // 1. ThreePointXRBodyPoseSource (Phase 1 fallback, Priority 10)
            var poseSource = root.GetComponent<ThreePointXRBodyPoseSource>();
            if (poseSource == null) poseSource = root.AddComponent<ThreePointXRBodyPoseSource>();
            {
                var so = new SerializedObject(poseSource);
                so.FindProperty("_headTransform").objectReferenceValue = mainCamera;
                so.FindProperty("_leftHandTransform").objectReferenceValue = leftHandPose;
                so.FindProperty("_rightHandTransform").objectReferenceValue = rightHandPose;
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            // 1b. MetaQuestBodyPoseSource (Phase 2 Quest 3 IOBT + Generative Legs, Priority 100)
            var questSource = root.GetComponent<MetaQuestBodyPoseSource>();
            if (questSource == null) questSource = root.AddComponent<MetaQuestBodyPoseSource>();
            {
                var so = new SerializedObject(questSource);
                so.FindProperty("_cameraOffset").objectReferenceValue = cameraOffset;
                so.FindProperty("_threePointSource").objectReferenceValue = poseSource;
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            // 2. VRBodyNetworkSync
            var networkSync = root.GetComponent<VRBodyNetworkSync>();
            if (networkSync == null) networkSync = root.AddComponent<VRBodyNetworkSync>();
            {
                var so = new SerializedObject(networkSync);
                so.FindProperty("_cameraOffset").objectReferenceValue = cameraOffset;
                so.FindProperty("_fallbackSource").objectReferenceValue = poseSource;
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            // 3. VRAvatarController
            var localSetup = root.GetComponent<PlayerLocalSetup>();
            var controller = root.GetComponent<VRAvatarController>();
            bool newlyAddedController = controller == null;
            if (controller == null) controller = root.AddComponent<VRAvatarController>();
            {
                var so = new SerializedObject(controller);
                so.FindProperty("_avatarModelSlot").objectReferenceValue = avatarModelSlot;
                so.FindProperty("_networkSync").objectReferenceValue = networkSync;
                so.FindProperty("_localSetup").objectReferenceValue = localSetup;
                if (newlyAddedController)
                {
                    so.FindProperty("_visibilityMode").enumValueIndex = (int)VRAvatarVisibilityMode.RemoteOnly;
                    so.FindProperty("_hideRemoteControllersWhenAvatarActive").boolValue = true;
                }
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            PrefabUtility.SaveAsPrefabAsset(root, VrRigPrefabPath);
            Debug.Log("[VRAvatarPrefabSetup] Wired VR avatar components and VRAvatarRoot/AvatarModelSlot on " + VrRigPrefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    [MenuItem("Tools/VR Avatar/Enable Quest 3 OpenXR Body Tracking")]
    public static void EnableQuestOpenXRBodyTrackingMenu()
    {
        bool ok = SetQuestOpenXRBodyTrackingEnabled(true);
        Debug.Log(ok
            ? "[VRAvatarPrefabSetup] Enabled Meta Quest Body Tracking OpenXR feature on Standalone."
            : "[VRAvatarPrefabSetup] Could not find MetaQuestBodyTrackingFeature in OpenXR Standalone settings.");
    }

    [MenuItem("Tools/VR Avatar/Disable Quest 3 OpenXR Body Tracking")]
    public static void DisableQuestOpenXRBodyTrackingMenu()
    {
        bool ok = SetQuestOpenXRBodyTrackingEnabled(false);
        Debug.Log(ok
            ? "[VRAvatarPrefabSetup] Disabled Meta Quest Body Tracking OpenXR feature on Standalone."
            : "[VRAvatarPrefabSetup] Could not find MetaQuestBodyTrackingFeature in OpenXR Standalone settings.");
    }

    public static bool SetQuestOpenXRBodyTrackingEnabled(bool enable)
    {
        var settings = UnityEngine.XR.OpenXR.OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Standalone);
        if (settings == null) return false;

        var feature = settings.GetFeature<MetaQuestBodyTrackingFeature>();
        if (feature == null)
        {
            // Ensure Unity OpenXR registers newly added OpenXRFeature subclasses.
            UnityEditor.XR.OpenXR.Features.FeatureHelpers.RefreshFeatures(BuildTargetGroup.Standalone);
            feature = settings.GetFeature<MetaQuestBodyTrackingFeature>();
        }

        if (feature == null) return false;

        feature.enabled = enable;
        EditorUtility.SetDirty(feature);
        EditorUtility.SetDirty(settings);
        AssetDatabase.SaveAssets();
        return true;
    }

    [MenuItem("Tools/VR Avatar/Configure Models In Assets/Models/Avatar")]
    public static int ConfigureAvatarModelsAsHumanoid()
    {
        if (!AssetDatabase.IsValidFolder(AvatarModelsFolder))
        {
            Debug.LogWarning("[VRAvatarPrefabSetup] Folder not found: " + AvatarModelsFolder);
            return 0;
        }

        string[] guids = AssetDatabase.FindAssets("t:Model", new[] { AvatarModelsFolder });
        int configured = 0;

        foreach (string guid in guids)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (ConfigureSingleModelAsHumanoid(path))
            {
                configured++;
            }
        }

        Debug.Log($"[VRAvatarPrefabSetup] Configured {configured}/{guids.Length} avatar model(s) in {AvatarModelsFolder} as Unity Humanoid.");
        return configured;
    }

    public static bool ConfigureSingleModelAsHumanoid(string assetPath)
    {
        var importer = AssetImporter.GetAtPath(assetPath) as ModelImporter;
        if (importer == null) return false;

        bool isQuaterniusRig = HasQuaterniusSkeleton(assetPath);
        if (isQuaterniusRig)
        {
            importer.globalScale = QuaterniusHumanScale;
        }

        importer.addCollider = false;
        importer.animationType = ModelImporterAnimationType.Human;
        importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
        importer.SaveAndReimport();

        // Apply explicit Quaternius bone mapping when needed (fixes Blender IK Foot.L/R parenting & Palm/Abdomen/Torso names).
        if (isQuaterniusRig && !HasValidCoreHumanoidBones(assetPath))
        {
            HumanDescription desc = importer.humanDescription;
            var skeletonNames = new HashSet<string>();
            if (desc.skeleton != null)
            {
                foreach (var sb in desc.skeleton)
                {
                    if (!string.IsNullOrEmpty(sb.name)) skeletonNames.Add(sb.name);
                }
            }

            var mapped = new List<HumanBone>();
            foreach (var entry in QuaterniusBoneMap)
            {
                if (skeletonNames.Contains(entry.boneName))
                {
                    mapped.Add(new HumanBone
                    {
                        humanName = entry.humanName,
                        boneName = entry.boneName,
                        limit = new HumanLimit { useDefaultValues = true }
                    });
                }
            }

            desc.human = mapped.ToArray();
            importer.humanDescription = desc;
            importer.SaveAndReimport();
        }

        return HasValidCoreHumanoidBones(assetPath);
    }

    public static bool AssignAvatarByPath(string avatarAssetPath)
    {
        var asset = AssetDatabase.LoadAssetAtPath<GameObject>(avatarAssetPath);
        if (asset == null)
        {
            Debug.LogError("[VRAvatarPrefabSetup] Avatar asset not found: " + avatarAssetPath);
            return false;
        }

        var animator = asset.GetComponentInChildren<Animator>(true);
        if (animator == null || !animator.isHuman || animator.avatar == null || !animator.avatar.isValid)
        {
            Debug.LogError($"[VRAvatarPrefabSetup] '{avatarAssetPath}' does not have a valid Humanoid Animator.");
            return false;
        }

        WireVrOriginPrefab();

        GameObject root = PrefabUtility.LoadPrefabContents(VrRigPrefabPath);
        try
        {
            var controller = root.GetComponent<VRAvatarController>();
            if (controller == null) return false;

            var so = new SerializedObject(controller);
            so.FindProperty("_avatarPrefab").objectReferenceValue = asset;
            so.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.SaveAsPrefabAsset(root, VrRigPrefabPath);
            Debug.Log($"[VRAvatarPrefabSetup] Assigned Humanoid avatar '{asset.name}' to {VrRigPrefabPath}.");
            return true;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    [MenuItem("Tools/VR Avatar/Assign Selected Humanoid FBX To VR Rig")]
    public static void AssignSelectedHumanoidToVrRig()
    {
        var selected = Selection.activeObject as GameObject;
        if (selected == null || !EditorUtility.IsPersistent(selected))
        {
            Debug.LogWarning("[VRAvatarPrefabSetup] Select an imported Humanoid .fbx or prefab asset in the Project window first.");
            return;
        }

        string path = AssetDatabase.GetAssetPath(selected);
        AssignAvatarByPath(path);
    }

    private static bool HasQuaterniusSkeleton(string assetPath)
    {
        var go = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
        if (go == null) return false;
        return FindChildByName(go.transform, "HumanArmature") != null &&
               FindChildByName(go.transform, "Abdomen") != null &&
               FindChildByName(go.transform, "Palm.L") != null;
    }

    private static bool HasValidCoreHumanoidBones(string assetPath)
    {
        var go = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
        if (go == null) return false;
        var anim = go.GetComponentInChildren<Animator>(true);
        if (anim == null || !anim.isHuman || anim.avatar == null || !anim.avatar.isValid) return false;

        return anim.GetBoneTransform(HumanBodyBones.Hips) != null &&
               anim.GetBoneTransform(HumanBodyBones.Spine) != null &&
               anim.GetBoneTransform(HumanBodyBones.Head) != null &&
               anim.GetBoneTransform(HumanBodyBones.LeftUpperArm) != null &&
               anim.GetBoneTransform(HumanBodyBones.LeftLowerArm) != null &&
               anim.GetBoneTransform(HumanBodyBones.LeftHand) != null &&
               anim.GetBoneTransform(HumanBodyBones.RightUpperArm) != null &&
               anim.GetBoneTransform(HumanBodyBones.RightLowerArm) != null &&
               anim.GetBoneTransform(HumanBodyBones.RightHand) != null &&
               anim.GetBoneTransform(HumanBodyBones.LeftFoot) != null &&
               anim.GetBoneTransform(HumanBodyBones.RightFoot) != null;
    }

    private static Transform FindChildByName(Transform root, string targetName)
    {
        foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
        {
            if (child.name == targetName) return child;
        }
        return null;
    }
}
