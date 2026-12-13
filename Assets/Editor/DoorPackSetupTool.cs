using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class DoorPackSetupTool
{
    private const string DoorPackMaterialsRoot = "Assets/Free Wood Door Pack/Materials";
    private const string DefaultEntranceDoorPath = "Assets/Free Wood Door Pack/Prefab/Wood/Door_1/Door_1_Venge.prefab";
    private const string DefaultInteriorDoorPath = "Assets/Free Wood Door Pack/Prefab/Wood/Door_1/Door_1_White.prefab";

    [MenuItem("Tools/HouseDesignVR/Setup Wood Doors (Dark Entrance + White Interior)")]
    public static void SetupWoodDoors()
    {
        int converted = ConvertDoorPackMaterialsToUrp();

        var spawner = Object.FindFirstObjectByType<SpawnWalls>();
        if (spawner == null)
        {
            Debug.LogWarning($"[DoorPackSetup] Converted {converted} materials to URP Lit, but no SpawnWalls component was found in the active scene.");
            return;
        }

        GameObject entrancePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(DefaultEntranceDoorPath);
        GameObject interiorPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(DefaultInteriorDoorPath);

        if (entrancePrefab == null || interiorPrefab == null)
        {
            Debug.LogError("[DoorPackSetup] Could not find Door_1_Venge.prefab or Door_1_White.prefab under Assets/Free Wood Door Pack/Prefab/Wood/Door_1/.");
            return;
        }

        Undo.RecordObject(spawner, "Assign Wood Door Prefabs");
        var serialized = new SerializedObject(spawner);
        serialized.FindProperty("_entranceDoorPrefab").objectReferenceValue = entrancePrefab;
        serialized.FindProperty("_interiorDoorPrefab").objectReferenceValue = interiorPrefab;
        serialized.ApplyModifiedProperties();

        EditorUtility.SetDirty(spawner);
        if (spawner.gameObject.scene.IsValid())
        {
            EditorSceneManager.MarkSceneDirty(spawner.gameObject.scene);
        }

        Selection.activeGameObject = spawner.gameObject;
        Debug.Log($"[DoorPackSetup] Upgraded {converted} door pack materials to URP Lit and assigned '{entrancePrefab.name}' (Entrance) + '{interiorPrefab.name}' (Interior) on {spawner.name}. Press Ctrl+S to save the scene.");
    }

    private static int ConvertDoorPackMaterialsToUrp()
    {
        if (!AssetDatabase.IsValidFolder(DoorPackMaterialsRoot)) return 0;

        Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
        if (urpLit == null)
        {
            Debug.LogError("[DoorPackSetup] Universal Render Pipeline/Lit shader not found.");
            return 0;
        }

        string[] guids = AssetDatabase.FindAssets("t:Material", new[] { DoorPackMaterialsRoot });
        int convertedCount = 0;

        for (int i = 0; i < guids.Length; i++)
        {
            string path = AssetDatabase.GUIDToAssetPath(guids[i]);
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null || mat.shader == null) continue;

            string shaderName = mat.shader.name;
            if (shaderName != "Standard" && shaderName != "Standard (Specular setup)") continue;

            Texture albedo = mat.HasProperty("_MainTex") ? mat.GetTexture("_MainTex") : null;
            Vector2 albedoScale = mat.HasProperty("_MainTex") ? mat.GetTextureScale("_MainTex") : Vector2.one;
            Vector2 albedoOffset = mat.HasProperty("_MainTex") ? mat.GetTextureOffset("_MainTex") : Vector2.zero;
            Color color = mat.HasProperty("_Color") ? mat.GetColor("_Color") : Color.white;
            color.a = 1f;

            Texture bump = mat.HasProperty("_BumpMap") ? mat.GetTexture("_BumpMap") : null;
            float bumpScale = mat.HasProperty("_BumpScale") ? mat.GetFloat("_BumpScale") : 1f;
            Texture metallicMap = mat.HasProperty("_MetallicGlossMap") ? mat.GetTexture("_MetallicGlossMap") : null;
            Texture occlusion = mat.HasProperty("_OcclusionMap") ? mat.GetTexture("_OcclusionMap") : null;
            float occlusionStrength = mat.HasProperty("_OcclusionStrength") ? mat.GetFloat("_OcclusionStrength") : 1f;
            float metallic = mat.HasProperty("_Metallic") ? mat.GetFloat("_Metallic") : 0f;
            float smoothness = mat.HasProperty("_Glossiness") ? mat.GetFloat("_Glossiness") : 0.35f;
            if (metallicMap != null && mat.HasProperty("_GlossMapScale"))
            {
                smoothness = Mathf.Min(smoothness, mat.GetFloat("_GlossMapScale") * 0.55f);
            }

            mat.shader = urpLit;
            mat.SetTexture("_BaseMap", albedo);
            mat.SetTextureScale("_BaseMap", albedoScale);
            mat.SetTextureOffset("_BaseMap", albedoOffset);
            mat.SetColor("_BaseColor", color);

            if (bump != null)
            {
                mat.SetTexture("_BumpMap", bump);
                mat.SetFloat("_BumpScale", bumpScale);
                mat.EnableKeyword("_NORMALMAP");
            }

            if (metallicMap != null)
            {
                mat.SetTexture("_MetallicGlossMap", metallicMap);
                mat.EnableKeyword("_METALLICSPECGLOSSMAP");
            }

            if (occlusion != null)
            {
                mat.SetTexture("_OcclusionMap", occlusion);
                mat.SetFloat("_OcclusionStrength", occlusionStrength);
            }

            mat.SetFloat("_Metallic", metallic);
            mat.SetFloat("_Smoothness", Mathf.Clamp01(smoothness));
            mat.SetFloat("_Surface", 0f);
            mat.SetOverrideTag("RenderType", "Opaque");
            mat.renderQueue = -1;

            EditorUtility.SetDirty(mat);
            convertedCount++;
        }

        if (convertedCount > 0)
        {
            AssetDatabase.SaveAssets();
        }

        return convertedCount;
    }
}
