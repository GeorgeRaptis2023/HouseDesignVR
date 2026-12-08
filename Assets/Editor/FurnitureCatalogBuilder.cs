using UnityEngine;
using UnityEditor;
using System.Collections.Generic;

internal static class FurnitureCatalogBuilder
{
    public static void Folder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
        Folder(parent);
        AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
    }

    [MenuItem("Tools/Furniture/Build Network Catalog")]
    public static void Build()
    {
        Folder("Assets/Data");
        Folder("Assets/Sprites/UI");
        string iconsFolder = "Assets/Sprites/UI/Furniture";
        Folder(iconsFolder);

        string iconPath = "Assets/Sprites/UI/FurniturePlaceholder.png";
        if (!System.IO.File.Exists(iconPath))
        {
            var image = new Texture2D(96, 96, TextureFormat.RGBA32, false);
            for (int y = 0; y < 96; y++) for (int x = 0; x < 96; x++) image.SetPixel(x, y, new Color(0.87f, 0.90f, 0.94f));
            for (int y = 25; y < 72; y++) for (int x = 22; x < 74; x++) image.SetPixel(x, y, x < 48 ? new Color(0.30f, 0.43f, 0.58f) : new Color(0.43f, 0.59f, 0.74f));
            image.Apply();
            System.IO.File.WriteAllBytes(iconPath, ImageConversion.EncodeToPNG(image));
            Object.DestroyImmediate(image);
            AssetDatabase.ImportAsset(iconPath);
            var importer = (TextureImporter)AssetImporter.GetAtPath(iconPath);
            importer.textureType = TextureImporterType.Sprite;
            importer.spritePixelsPerUnit = 96;
            importer.SaveAndReimport();
        }

        var placeholderIcon = AssetDatabase.LoadAssetAtPath<Sprite>(iconPath);
        var basePrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Furniture/NetworkFurnitureBase.prefab");
        var registry = AssetDatabase.LoadAssetAtPath<Unity.Netcode.NetworkPrefabsList>("Assets/Prefabs/MyGamePrefabs.asset");
        var entries = new List<FurnitureCatalog.Entry>();
        var hashes = new HashSet<uint>();
        var version = new System.Text.StringBuilder();

        string[] guids = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Furniture Mega Pack/Prefabs" });
        System.Array.Sort(guids, (a, b) => string.CompareOrdinal(AssetDatabase.GUIDToAssetPath(a), AssetDatabase.GUIDToAssetPath(b)));

        var scene = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
        int failed = 0;
        int customIconsCount = 0;

        try
        {
            foreach (var guid in guids)
            {
                string sourcePath = AssetDatabase.GUIDToAssetPath(guid);
                AssetDatabase.GetDependencies(sourcePath, true);
                string category = System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(sourcePath));
                string name = System.IO.Path.GetFileNameWithoutExtension(sourcePath);
                string spawnPath = "Assets/Prefabs/Furniture/Generated/" + category + "/" + name + ".prefab";
                string previewPath = "Assets/Prefabs/Furniture/Previews/" + category + "/" + name + ".prefab";
                Folder(System.IO.Path.GetDirectoryName(spawnPath).Replace('\\', '/'));
                Folder(System.IO.Path.GetDirectoryName(previewPath).Replace('\\', '/'));

                GameObject root = null, preview = null;
                try
                {
                    root = (GameObject)PrefabUtility.InstantiatePrefab(basePrefab, scene);
                    var model = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(sourcePath), root.transform.GetChild(0));
                    model.transform.localPosition = Vector3.zero;
                    model.transform.localRotation = Quaternion.identity;

                    if (!FurniturePrefabTools.TryFit(root, out string error)) throw new System.Exception(error);
                    var customizer = root.GetComponent<NetworkFurnitureCustomizer>();
                    if (customizer != null) customizer.SetInitialModelId(guid);

                    var box = root.GetComponent<BoxCollider>();
                    Bounds bounds = new Bounds(box.center, box.size);
                    var spawn = PrefabUtility.SaveAsPrefabAsset(root, spawnPath);
                    uint hash = (uint)new SerializedObject(spawn.GetComponent<Unity.Netcode.NetworkObject>()).FindProperty("GlobalObjectIdHash").longValue;
                    if (hash == 0 || !hashes.Add(hash)) throw new System.Exception("Invalid/duplicate NetworkObject prefab hash");

                    preview = new GameObject(name + "Preview");
                    UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(preview, scene);
                    var visual = Object.Instantiate(model, preview.transform, false);
                    visual.transform.localPosition = Vector3.zero;
                    visual.transform.localRotation = Quaternion.identity;

                    foreach (var component in visual.GetComponentsInChildren<Component>(true))
                        if (!(component is Transform) && !(component is MeshFilter) && !(component is MeshRenderer) && !(component is LODGroup))
                            Object.DestroyImmediate(component);

                    var previewPrefab = PrefabUtility.SaveAsPrefabAsset(preview, previewPath);

                    // Φόρτωση custom icon αν υπάρχει PNG με το ίδιο όνομα
                    Sprite entryIcon = placeholderIcon;
                    string customIconPath = iconsFolder + "/" + name + ".png";
                    if (System.IO.File.Exists(customIconPath))
                    {
                        var iconImporter = AssetImporter.GetAtPath(customIconPath) as TextureImporter;
                        if (iconImporter != null && iconImporter.textureType != TextureImporterType.Sprite)
                        {
                            iconImporter.textureType = TextureImporterType.Sprite;
                            iconImporter.SaveAndReimport();
                        }
                        var loadedIcon = AssetDatabase.LoadAssetAtPath<Sprite>(customIconPath);
                        if (loadedIcon != null)
                        {
                            entryIcon = loadedIcon;
                            customIconsCount++;
                        }
                    }

                    entries.Add(new FurnitureCatalog.Entry(guid, name, category, spawn, previewPrefab, entryIcon, bounds, spawn.transform.localScale));
                    version.Append(guid).Append(AssetDatabase.GetAssetDependencyHash(sourcePath)).Append(AssetDatabase.GetAssetDependencyHash("Assets/Prefabs/Furniture/NetworkFurnitureBase.prefab"));

                    if (!registry.Contains(spawn)) registry.Add(new Unity.Netcode.NetworkPrefab { Prefab = spawn });
                }
                catch (System.Exception e) { failed++; Debug.LogError(sourcePath + ": " + e.Message); }
                finally { if (root != null) Object.DestroyImmediate(root); if (preview != null) Object.DestroyImmediate(preview); }
            }
        }
        finally { UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene); }

        string catalogPath = "Assets/Data/FurnitureCatalog.asset";
        var catalog = AssetDatabase.LoadAssetAtPath<FurnitureCatalog>(catalogPath);
        if (catalog == null)
        {
            catalog = ScriptableObject.CreateInstance<FurnitureCatalog>();
            AssetDatabase.CreateAsset(catalog, catalogPath);
        }

        catalog.Configure(entries, Hash128.Compute(version.ToString()).ToString());
        EditorUtility.SetDirty(catalog);
        EditorUtility.SetDirty(registry);
        AssetDatabase.SaveAssets();

        Debug.Log($"Furniture catalog built: {entries.Count} ready entries ({customIconsCount} custom icons), {failed} rejected. Registered in MyGamePrefabs.");
    }
}