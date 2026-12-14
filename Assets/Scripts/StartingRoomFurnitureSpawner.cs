using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Spawns every object placed under MenuShowcaseProps into the live multiplayer room
/// when the VR Host starts a session, preserving each object's exact preview pose.
/// </summary>
public class StartingRoomFurnitureSpawner : NetworkBehaviour
{
    [SerializeField] private MenuShowcaseAnimator _showcase;
    [SerializeField] private FurnitureCatalog _catalog;

    private bool _hasSpawned;

    public override void OnNetworkSpawn()
    {
        if (_showcase == null)
        {
            _showcase = FindFirstObjectByType<MenuShowcaseAnimator>(FindObjectsInactive.Include);
        }

        FurnitureCatalog catalog = _catalog != null
            ? _catalog
            : (FurniturePaletteState.Instance != null ? FurniturePaletteState.Instance.Catalog : null);

        if (_showcase == null || catalog == null) return;

        var blueprints = _showcase.GetBlueprints();
        if (blueprints == null || blueprints.Count == 0) return;

        var nameLookup = BuildNameLookup(catalog);
        var staticColliders = new List<Collider>();

        // Keep any non-catalog preview props (e.g. CabinetDset) visible in the live room on all peers.
        for (int i = 0; i < blueprints.Count; i++)
        {
            var bp = blueprints[i];
            if (TryResolveEntry(nameLookup, bp.Name, out _)) continue;

            _showcase.SetKeepVisibleWhenConnected(bp.Index, true);
            if (IsServer && bp.Transform != null)
            {
                EnsureStaticColliders(bp.Transform, staticColliders);
            }
        }

        if (!IsServer || _hasSpawned) return;
        _hasSpawned = true;

        var spawnedColliders = new List<BoxCollider>(blueprints.Count);

        for (int i = 0; i < blueprints.Count; i++)
        {
            var bp = blueprints[i];
            if (!TryResolveEntry(nameLookup, bp.Name, out var entry) || entry.SpawnPrefab == null)
            {
                continue;
            }

            Quaternion spawnRot = ComputeAlignedUprightRotation(bp, entry.SpawnPrefab);
            Vector3 spawnPos = ComputeGroundedPosition(bp.WorldPosition, entry);

            GameObject instance = null;
            try
            {
                instance = Instantiate(entry.SpawnPrefab, spawnPos, spawnRot);
                var netObj = instance.GetComponent<NetworkObject>();
                if (netObj == null)
                {
                    Destroy(instance);
                    continue;
                }

                netObj.Spawn();

                var box = instance.GetComponent<BoxCollider>();
                if (box != null)
                {
                    spawnedColliders.Add(box);
                }
            }
            catch (Exception e)
            {
                if (instance != null)
                {
                    instance.SetActive(false);
                    Destroy(instance);
                }
                Debug.LogException(e, this);
            }
        }

        SuppressInitialOverlaps(spawnedColliders, staticColliders);
    }

    public override void OnNetworkDespawn()
    {
        _hasSpawned = false;
    }

    private static Quaternion ComputeAlignedUprightRotation(MenuShowcaseAnimator.PropBlueprint bp, GameObject spawnPrefab)
    {
        Quaternion rawRot = bp.WorldRotation;

        if (bp.HasMeshRotation)
        {
            var spawnMesh = spawnPrefab.GetComponentInChildren<MeshFilter>(true);
            if (spawnMesh != null)
            {
                Quaternion spawnMeshLocalRot = Quaternion.Inverse(spawnPrefab.transform.rotation) * spawnMesh.transform.rotation;
                rawRot = bp.MeshWorldRotation * Quaternion.Inverse(spawnMeshLocalRot);
            }
        }

        Vector3 forward = rawRot * Vector3.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.0001f)
        {
            forward = rawRot * Vector3.up;
            forward.y = 0f;
        }
        return forward.sqrMagnitude > 0.0001f
            ? Quaternion.LookRotation(forward.normalized, Vector3.up)
            : Quaternion.identity;
    }

    private static Vector3 ComputeGroundedPosition(Vector3 previewPos, FurnitureCatalog.Entry entry)
    {
        Vector3 center = Vector3.Scale(entry.Bounds.center, entry.Scale);
        Vector3 half = Vector3.Scale(entry.Bounds.extents, entry.Scale);
        float minLocalY = center.y - half.y;
        float minAllowedRootY = -minLocalY + 0.01f;
        if (previewPos.y < minAllowedRootY)
        {
            previewPos.y = minAllowedRootY;
        }
        return previewPos;
    }

    private static void EnsureStaticColliders(Transform root, List<Collider> output)
    {
        var existing = root.GetComponentsInChildren<Collider>(true);
        if (existing.Length > 0)
        {
            output.AddRange(existing);
            return;
        }

        var filters = root.GetComponentsInChildren<MeshFilter>(true);
        for (int i = 0; i < filters.Length; i++)
        {
            var mf = filters[i];
            if (mf.sharedMesh == null) continue;
            var box = mf.gameObject.AddComponent<BoxCollider>();
            box.center = mf.sharedMesh.bounds.center;
            box.size = mf.sharedMesh.bounds.size;
            output.Add(box);
        }
    }

    private static void SuppressInitialOverlaps(List<BoxCollider> dynamicBoxes, List<Collider> staticColliders)
    {
        Physics.SyncTransforms();

        for (int i = 0; i < dynamicBoxes.Count; i++)
        {
            BoxCollider a = dynamicBoxes[i];
            if (a == null) continue;

            for (int j = i + 1; j < dynamicBoxes.Count; j++)
            {
                BoxCollider b = dynamicBoxes[j];
                if (b == null) continue;

                if (Physics.ComputePenetration(
                    a, a.transform.position, a.transform.rotation,
                    b, b.transform.position, b.transform.rotation,
                    out _, out float dist) && dist > 0.005f)
                {
                    Physics.IgnoreCollision(a, b, true);
                }
            }

            for (int k = 0; k < staticColliders.Count; k++)
            {
                Collider s = staticColliders[k];
                if (s == null) continue;

                if (Physics.ComputePenetration(
                    a, a.transform.position, a.transform.rotation,
                    s, s.transform.position, s.transform.rotation,
                    out _, out float dist) && dist > 0.005f)
                {
                    Physics.IgnoreCollision(a, s, true);
                }
            }
        }
    }

    private static Dictionary<string, FurnitureCatalog.Entry> BuildNameLookup(FurnitureCatalog catalog)
    {
        var map = new Dictionary<string, FurnitureCatalog.Entry>(StringComparer.OrdinalIgnoreCase);
        var entries = catalog.Entries;
        for (int i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (entry == null || string.IsNullOrEmpty(entry.DisplayName)) continue;
            map[entry.DisplayName] = entry;
        }
        return map;
    }

    private static bool TryResolveEntry(Dictionary<string, FurnitureCatalog.Entry> lookup, string rawName, out FurnitureCatalog.Entry entry)
    {
        string normalized = NormalizeName(rawName);
        if (!string.IsNullOrEmpty(normalized) && lookup.TryGetValue(normalized, out entry))
        {
            return true;
        }
        entry = null;
        return false;
    }

    private static string NormalizeName(string rawName)
    {
        if (string.IsNullOrEmpty(rawName)) return string.Empty;

        string s = rawName.Trim();
        if (s.EndsWith("(Clone)", StringComparison.OrdinalIgnoreCase))
        {
            s = s.Substring(0, s.Length - "(Clone)".Length).TrimEnd();
        }

        int openParen = s.LastIndexOf(" (", StringComparison.Ordinal);
        if (openParen > 0 && s.EndsWith(")", StringComparison.Ordinal))
        {
            string inside = s.Substring(openParen + 2, s.Length - openParen - 3);
            if (int.TryParse(inside, out _))
            {
                s = s.Substring(0, openParen).TrimEnd();
            }
        }

        if (s.EndsWith("Preview", StringComparison.OrdinalIgnoreCase) && s.Length > "Preview".Length)
        {
            s = s.Substring(0, s.Length - "Preview".Length).TrimEnd();
        }

        return s;
    }
}
