using UnityEngine;
using UnityEditor;

internal static class FurniturePrefabTools
{
    [MenuItem("Tools/Furniture/Fit Selected Furniture Collider")]
    private static void FitSelected()
    {
        var selected = Selection.activeGameObject;
        if (selected == null) { Debug.LogWarning("Select the network furniture root or its model."); return; }
        var grab = selected.GetComponentInParent<NetworkGrabbable>();
        if (grab == null) { Debug.LogWarning("Select a furniture object made from NetworkFurnitureBase."); return; }
        var root = grab.gameObject;
        if (EditorUtility.IsPersistent(root))
        {
            string path = AssetDatabase.GetAssetPath(root);
            var contents = PrefabUtility.LoadPrefabContents(path);
            try
            {
                if (TryFit(contents, out string error)) { PrefabUtility.SaveAsPrefabAsset(contents, path); Debug.Log("Fitted and saved " + path); }
                else Debug.LogWarning(error);
            }
            finally { PrefabUtility.UnloadPrefabContents(contents); }
        }
        else
        {
            if (TryFit(root, out string error))
            {
                EditorUtility.SetDirty(root);
                UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(root.scene);
                Debug.Log("Fitted " + root.name + ". Save the scene/prefab to keep the changes.", root);
            }
            else Debug.LogWarning(error, root);
        }
    }

    public static bool TryFit(GameObject root, out string error)
    {
        error = "";
        var box = root.GetComponent<BoxCollider>();
        var grab = root.GetComponent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable>();
        if (box == null || grab == null || root.GetComponent<NetworkGrabbable>() == null)
        { error = "Furniture root needs NetworkGrabbable, XR Grab Interactable, and BoxCollider."; return false; }
        foreach (var body in root.GetComponentsInChildren<Rigidbody>(true))
            if (body.gameObject != root) { error = "Remove the nested Rigidbody from " + body.name + " on this furniture copy before fitting; physics belongs on the root."; return false; }
        foreach (var networkObject in root.GetComponentsInChildren<Unity.Netcode.NetworkObject>(true))
            if (networkObject.gameObject != root) { error = "The inserted model has a nested NetworkObject. Use a visual-only furniture model."; return false; }
        bool found = false;
        Bounds bounds = new Bounds();
        foreach (var filter in root.GetComponentsInChildren<MeshFilter>(true))
        {
            if (filter.sharedMesh == null) continue;
            Bounds local = filter.sharedMesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = local.center + Vector3.Scale(local.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                Vector3 point = root.transform.InverseTransformPoint(filter.transform.TransformPoint(corner));
                if (!found) { bounds = new Bounds(point, Vector3.zero); found = true; } else bounds.Encapsulate(point);
            }
        }
        if (!found) { error = "Add a furniture model under the Model child before fitting."; return false; }
        Undo.RecordObject(box, "Fit furniture collider");
        box.center = bounds.center;
        box.size = Vector3.Max(bounds.size, Vector3.one * 0.01f);
        box.enabled = true; box.isTrigger = false;
        foreach (var collider in root.GetComponentsInChildren<Collider>(true))
            if (collider != box) { Undo.RecordObject(collider, "Use furniture root collider"); collider.enabled = false; EditorUtility.SetDirty(collider); }
        Undo.RecordObject(grab, "Assign furniture grab collider");
        grab.colliders.Clear(); grab.colliders.Add(box);
        var customizer = root.GetComponent<NetworkFurnitureCustomizer>();
        if (customizer != null)
        {
            foreach (var transform in root.GetComponentsInChildren<Transform>(true))
            {
                string source = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(transform.gameObject);
                if (!string.IsNullOrEmpty(source) && source.StartsWith("Assets/Furniture Mega Pack/Prefabs/"))
                { Undo.RecordObject(customizer, "Assign furniture model identity"); customizer.SetInitialModelId(AssetDatabase.AssetPathToGUID(source)); EditorUtility.SetDirty(customizer); break; }
            }
        }
        EditorUtility.SetDirty(box); EditorUtility.SetDirty(grab);
        return true;
    }
}
