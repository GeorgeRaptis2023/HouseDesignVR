using System.Collections.Generic;
using UnityEngine;

[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer), typeof(BoxCollider))]
public class PaintableWall : MonoBehaviour
{
    private const float DefaultMetersPerTile = 2f;
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorId = Shader.PropertyToID("_Color");
    private static readonly Vector3[] LocalNormals =
    {
        Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back
    };

    private static readonly Dictionary<int, List<PaintableWall>> GroupMembers = new Dictionary<int, List<PaintableWall>>();

    private MeshRenderer _renderer;
    private Mesh _mesh;
    private MaterialPropertyBlock _block;
    private readonly Color[] _colors = new Color[WallFaceMeshUtility.FaceCount];

    public int WallId { get; private set; } = -1;
    public int PaintGroupId { get; private set; } = -1;

    private void Awake()
    {
        _renderer = GetComponent<MeshRenderer>();
        _block = new MaterialPropertyBlock();
    }

    public void Initialize(int wallId, Material material, int paintGroupId = -1)
    {
        UnregisterFromGroup();
        WallId = wallId;
        PaintGroupId = paintGroupId;
        RegisterInGroup();

        if (_mesh != null) Destroy(_mesh);
        _mesh = WallFaceMeshUtility.Create(transform.lossyScale, DefaultMetersPerTile);
        GetComponent<MeshFilter>().sharedMesh = _mesh;
        Material baseMaterial = material != null ? material : _renderer.sharedMaterial;
        var slots = new Material[WallFaceMeshUtility.FaceCount];
        Color initialColor = baseMaterial.HasProperty(BaseColorId) ? baseMaterial.GetColor(BaseColorId) : Color.white;
        for (int i = 0; i < slots.Length; i++) slots[i] = baseMaterial;
        _renderer.sharedMaterials = slots;
        for (int i = 0; i < slots.Length; i++) ApplyColorLocal(i, initialColor);
    }

    public int FaceFromWorldNormal(Vector3 normal)
    {
        return WallFaceMeshUtility.FaceFromLocalNormal(transform.localToWorldMatrix.transpose.MultiplyVector(normal));
    }

    public Vector3 WorldNormalFromFace(int face)
    {
        if (face < 0 || face >= LocalNormals.Length) return Vector3.forward;
        return transform.TransformDirection(LocalNormals[face]).normalized;
    }

    public Color GetColor(int face)
    {
        return _colors[face];
    }

    /// <summary>
    /// Paints this face and the matching face on all walls sharing the same PaintGroupId.
    /// </summary>
    public void ApplyColor(int face, Color color)
    {
        if (face < 0 || face >= _colors.Length) return;

        if (PaintGroupId >= 0 && GroupMembers.TryGetValue(PaintGroupId, out var members))
        {
            Vector3 worldNormal = WorldNormalFromFace(face);
            for (int i = 0; i < members.Count; i++)
            {
                PaintableWall member = members[i];
                if (member == null) continue;
                int targetFace = member == this ? face : member.FaceFromWorldNormal(worldNormal);
                member.ApplyColorLocal(targetFace, color);
            }
        }
        else
        {
            ApplyColorLocal(face, color);
        }
    }

    private void ApplyColorLocal(int face, Color color)
    {
        if (face < 0 || face >= _colors.Length) return;
        color.a = 1f;
        _colors[face] = color;
        _renderer.GetPropertyBlock(_block, face);
        _block.SetColor(BaseColorId, color);
        _block.SetColor(ColorId, color);
        _renderer.SetPropertyBlock(_block, face);
    }

    public IReadOnlyList<PaintableWall> GetGroupMembers()
    {
        if (PaintGroupId >= 0 && GroupMembers.TryGetValue(PaintGroupId, out var members))
        {
            return members;
        }
        return System.Array.Empty<PaintableWall>();
    }

    private void RegisterInGroup()
    {
        if (PaintGroupId < 0) return;
        if (!GroupMembers.TryGetValue(PaintGroupId, out var list))
        {
            list = new List<PaintableWall>();
            GroupMembers[PaintGroupId] = list;
        }
        if (!list.Contains(this)) list.Add(this);
    }

    private void UnregisterFromGroup()
    {
        if (PaintGroupId < 0) return;
        if (GroupMembers.TryGetValue(PaintGroupId, out var list))
        {
            list.Remove(this);
            if (list.Count == 0) GroupMembers.Remove(PaintGroupId);
        }
    }

    private void OnDestroy()
    {
        UnregisterFromGroup();
        if (_mesh != null) Destroy(_mesh);
    }
}