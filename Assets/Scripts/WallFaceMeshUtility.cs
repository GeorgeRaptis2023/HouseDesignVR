using UnityEngine;

public static class WallFaceMeshUtility
{
    public const int FaceCount = 6;
    private static readonly Vector3[] Normals = { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };

    public static Mesh Create()
    {
        return Create(Vector3.one, 1f);
    }

    public static Mesh Create(Vector3 worldScale, float metersPerTile = 2f)
    {
        float tileSize = metersPerTile > 0.0001f ? metersPerTile : 1f;
        Vector3 absScale = new Vector3(
            Mathf.Max(Mathf.Abs(worldScale.x), 0.001f),
            Mathf.Max(Mathf.Abs(worldScale.y), 0.001f),
            Mathf.Max(Mathf.Abs(worldScale.z), 0.001f));

        var vertices = new Vector3[24];
        var normals = new Vector3[24];
        var uvs = new Vector2[24];
        var mesh = new Mesh { name = "Six-face wall mesh" };
        for (int face = 0; face < FaceCount; face++)
        {
            Vector3 n = Normals[face];
            Vector3 u = Mathf.Abs(n.y) > 0.5f ? Vector3.right : Vector3.Cross(Vector3.up, n);
            Vector3 v = Vector3.Cross(n, u);
            float uRepeat = Mathf.Abs(Vector3.Dot(u, absScale)) / tileSize;
            float vRepeat = Mathf.Abs(Vector3.Dot(v, absScale)) / tileSize;
            int start = face * 4;
            vertices[start] = (n - u - v) * 0.5f;
            vertices[start + 1] = (n + u - v) * 0.5f;
            vertices[start + 2] = (n + u + v) * 0.5f;
            vertices[start + 3] = (n - u + v) * 0.5f;
            for (int i = 0; i < 4; i++) normals[start + i] = n;
            uvs[start] = Vector2.zero;
            uvs[start + 1] = new Vector2(uRepeat, 0f);
            uvs[start + 2] = new Vector2(uRepeat, vRepeat);
            uvs[start + 3] = new Vector2(0f, vRepeat);
        }
        mesh.vertices = vertices;
        mesh.normals = normals;
        mesh.uv = uvs;
        mesh.subMeshCount = FaceCount;
        for (int face = 0; face < FaceCount; face++)
        {
            int i = face * 4;
            mesh.SetTriangles(new[] { i, i + 1, i + 2, i, i + 2, i + 3 }, face);
        }
        mesh.RecalculateBounds();
        mesh.RecalculateTangents();
        return mesh;
    }

    public static int FaceFromLocalNormal(Vector3 normal)
    {
        Vector3 abs = new Vector3(Mathf.Abs(normal.x), Mathf.Abs(normal.y), Mathf.Abs(normal.z));
        if (abs.x >= abs.y && abs.x >= abs.z) return normal.x >= 0f ? 0 : 1;
        if (abs.y >= abs.z) return normal.y >= 0f ? 2 : 3;
        return normal.z >= 0f ? 4 : 5;
    }
}
