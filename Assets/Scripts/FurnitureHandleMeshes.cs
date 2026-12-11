using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Generates and caches procedural 3D meshes used by the VR pull-string widget:
/// a beveled business card anchor, a smooth revolved teardrop handle, and a small separator sphere.
/// </summary>
public static class FurnitureHandleMeshes
{
    public const float CardWidth = 0.28f;
    public const float CardHeight = 0.16f;
    public const float CardThickness = 0.010f;

    public const float DualCardWidth = 0.42f;
    public const float DualCardHeight = 0.16f;

    public const float PlusCardWidth = 0.38f;
    public const float PlusCardHeight = 0.34f;
    public const float PlusCenterWidth = 0.156f;
    public const float PlusCenterHeight = 0.148f;

    public const float TeardropLength = 0.085f;
    public const float TeardropMaxRadius = 0.028f;

    public const float SeparatorSphereRadius = 0.009f;

    private static Mesh _businessCardMesh;
    private static Mesh _dualCardMesh;
    private static Mesh _plusCardMesh;
    private static Mesh _miniDisplayMesh;
    private static Mesh _teardropMesh;
    private static Mesh _separatorSphereMesh;
    private static Mesh _anchorPadMesh;

    public static Mesh BusinessCardMesh => _businessCardMesh != null ? _businessCardMesh : (_businessCardMesh = CreateBusinessCardMesh());
    public static Mesh DualCardMesh => _dualCardMesh != null ? _dualCardMesh : (_dualCardMesh = CreateBusinessCardMesh(DualCardWidth, DualCardHeight, CardThickness, 0.003f));
    public static Mesh PlusCardMesh => _plusCardMesh != null ? _plusCardMesh : (_plusCardMesh = CreatePlusCardMesh());
    public static Mesh MiniDisplayMesh => _miniDisplayMesh != null ? _miniDisplayMesh : (_miniDisplayMesh = CreateBusinessCardMesh(0.132f, 0.124f, 0.0025f, 0.0008f));
    public static Mesh TeardropMesh => _teardropMesh != null ? _teardropMesh : (_teardropMesh = CreateTeardropMesh());
    public static Mesh SeparatorSphereMesh => _separatorSphereMesh != null ? _separatorSphereMesh : (_separatorSphereMesh = CreateSphereMesh(SeparatorSphereRadius, 14, 10));
    public static Mesh AnchorPadMesh => _anchorPadMesh != null ? _anchorPadMesh : (_anchorPadMesh = CreateAnchorPadMesh(0.022f, 0.003f, 20));

    /// <summary>
    /// Creates a rectangular business-card mesh with beveled edges and crisp flat face normals.
    /// Local axes: +X width, +Y height, -Z front face (facing the VR player when oriented with LookRotation(card - head)).
    /// </summary>
    public static Mesh CreateBusinessCardMesh(float width = CardWidth, float height = CardHeight, float thickness = CardThickness, float bevel = 0.003f)
    {
        float hx = width * 0.5f;
        float hy = height * 0.5f;
        float hz = thickness * 0.5f;
        float b = Mathf.Min(bevel, Mathf.Min(hx * 0.2f, Mathf.Min(hy * 0.2f, hz * 0.45f)));

        float ix = hx - b;
        float iy = hy - b;
        float iz = hz - b;

        // Four corner loop rings along Z: front face (-hz), front shoulder (-iz), back shoulder (+iz), back face (+hz)
        Vector3[] fInner =
        {
            new Vector3(-ix, -iy, -hz), new Vector3(ix, -iy, -hz),
            new Vector3(ix,  iy, -hz),  new Vector3(-ix, iy, -hz)
        };
        Vector3[] fOuter =
        {
            new Vector3(-hx, -hy, -iz), new Vector3(hx, -hy, -iz),
            new Vector3(hx,  hy, -iz),  new Vector3(-hx, hy, -iz)
        };
        Vector3[] bOuter =
        {
            new Vector3(-hx, -hy,  iz), new Vector3(hx, -hy,  iz),
            new Vector3(hx,  hy,  iz),  new Vector3(-hx, hy,  iz)
        };
        Vector3[] bInner =
        {
            new Vector3(-ix, -iy,  hz), new Vector3(ix, -iy,  hz),
            new Vector3(ix,  iy,  hz),  new Vector3(-ix, iy,  hz)
        };

        var verts = new List<Vector3>(120);
        var norms = new List<Vector3>(120);
        var uvs = new List<Vector2>(120);
        var tris = new List<int>(180);

        // Front flat face (-Z normal)
        AddQuad(verts, norms, uvs, tris, fInner[0], fInner[3], fInner[2], fInner[1]);
        // Back flat face (+Z normal)
        AddQuad(verts, norms, uvs, tris, bInner[0], bInner[1], bInner[2], bInner[3]);

        // Front bevels, side rim, and back bevels around all 4 edges
        for (int i = 0; i < 4; i++)
        {
            int next = (i + 1) % 4;
            AddQuad(verts, norms, uvs, tris, fOuter[i], fInner[i], fInner[next], fOuter[next]);
            AddQuad(verts, norms, uvs, tris, bOuter[i], fOuter[i], fOuter[next], bOuter[next]);
            AddQuad(verts, norms, uvs, tris, bInner[i], bOuter[i], bOuter[next], bInner[next]);
        }

        var mesh = new Mesh { name = "FurnitureBusinessCard" };
        mesh.SetVertices(verts);
        mesh.SetNormals(norms);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    /// <summary>
    /// Creates a watertight plus-shaped (+) cross card mesh with zero overlapping front/back faces
    /// for the 4-tear layout (center display surrounded by 3 discrete tears and 1 continuous tear).
    /// </summary>
    public static Mesh CreatePlusCardMesh(
        float totalWidth = PlusCardWidth,
        float totalHeight = PlusCardHeight,
        float centerWidth = PlusCenterWidth,
        float centerHeight = PlusCenterHeight,
        float thickness = CardThickness)
    {
        float hx = totalWidth * 0.5f;
        float hy = totalHeight * 0.5f;
        float cx = Mathf.Min(centerWidth * 0.5f, hx * 0.85f);
        float cy = Mathf.Min(centerHeight * 0.5f, hy * 0.85f);
        float hz = thickness * 0.5f;

        var verts = new List<Vector3>(120);
        var norms = new List<Vector3>(120);
        var uvs = new List<Vector2>(120);
        var tris = new List<int>(180);

        // 5 non-overlapping front (-hz) and back (+hz) rectangles
        AddAxisRectPair(verts, norms, uvs, tris, -cx, cx, -cy, cy, hz); // Center
        AddAxisRectPair(verts, norms, uvs, tris, -cx, cx, cy, hy, hz);  // Top arm
        AddAxisRectPair(verts, norms, uvs, tris, -cx, cx, -hy, -cy, hz);// Bottom arm
        AddAxisRectPair(verts, norms, uvs, tris, -hx, -cx, -cy, cy, hz);// Left arm
        AddAxisRectPair(verts, norms, uvs, tris, cx, hx, -cy, cy, hz);  // Right arm

        // 12 perimeter edges in clockwise order viewed from -Z (front)
        Vector2[] outline =
        {
            new Vector2(-cx,  hy), new Vector2( cx,  hy),
            new Vector2( cx,  cy), new Vector2( hx,  cy),
            new Vector2( hx, -cy), new Vector2( cx, -cy),
            new Vector2( cx, -hy), new Vector2(-cx, -hy),
            new Vector2(-cx, -cy), new Vector2(-hx, -cy),
            new Vector2(-hx,  cy), new Vector2(-cx,  cy)
        };

        for (int i = 0; i < outline.Length; i++)
        {
            Vector2 p0 = outline[i];
            Vector2 p1 = outline[(i + 1) % outline.Length];
            Vector3 f0 = new Vector3(p0.x, p0.y, -hz);
            Vector3 b0 = new Vector3(p0.x, p0.y,  hz);
            Vector3 b1 = new Vector3(p1.x, p1.y,  hz);
            Vector3 f1 = new Vector3(p1.x, p1.y, -hz);
            AddQuad(verts, norms, uvs, tris, f0, b0, b1, f1);
        }

        var mesh = new Mesh { name = "FurniturePlusCard" };
        mesh.SetVertices(verts);
        mesh.SetNormals(norms);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    private static void AddAxisRectPair(List<Vector3> verts, List<Vector3> norms, List<Vector2> uvs, List<int> tris,
        float x0, float x1, float y0, float y1, float hz)
    {
        // Front face (-Z outward)
        AddQuad(verts, norms, uvs, tris,
            new Vector3(x0, y0, -hz), new Vector3(x0, y1, -hz),
            new Vector3(x1, y1, -hz), new Vector3(x1, y0, -hz));
        // Back face (+Z outward)
        AddQuad(verts, norms, uvs, tris,
            new Vector3(x0, y0, hz), new Vector3(x1, y0, hz),
            new Vector3(x1, y1, hz), new Vector3(x0, y1, hz));
    }

    /// <summary>
    /// Creates a smooth revolved 3D teardrop mesh aligned along local +Z:
    /// pointed tip at z = 0 (string attachment / base contact), rounded bulb extending to z = +length.
    /// </summary>
    public static Mesh CreateTeardropMesh(float length = TeardropLength, float maxRadius = TeardropMaxRadius, int radialSegments = 24, int heightSegments = 20)
    {
        const float peakProfile = 0.76980036f; // max of sin(t)*sin(t/2) at cos(t) = -1/3

        var verts = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();

        // Ring 0 is the pointed tip at z = 0; Ring heightSegments is the rounded bulb apex at z = length.
        for (int h = 0; h <= heightSegments; h++)
        {
            float v = (float)h / heightSegments;
            float theta = v * Mathf.PI;
            float z = 0.5f * (1f - Mathf.Cos(theta)) * length;
            float r = (Mathf.Sin(theta) * Mathf.Sin(theta * 0.5f) / peakProfile) * maxRadius;
            if (h == 0 || h == heightSegments) r = 0f;

            for (int s = 0; s <= radialSegments; s++)
            {
                float u = (float)s / radialSegments;
                float phi = u * Mathf.PI * 2f;
                verts.Add(new Vector3(Mathf.Cos(phi) * r, Mathf.Sin(phi) * r, z));
                uvs.Add(new Vector2(u, v));
            }
        }

        int stride = radialSegments + 1;
        for (int h = 0; h < heightSegments; h++)
        {
            int rowA = h * stride;
            int rowB = (h + 1) * stride;
            for (int s = 0; s < radialSegments; s++)
            {
                int a = rowA + s;
                int b = rowA + s + 1;
                int c = rowB + s;
                int d = rowB + s + 1;

                // Outward-facing winding for Unity left-handed coordinates (+Z axis)
                if (h > 0)
                {
                    tris.Add(a);
                    tris.Add(b);
                    tris.Add(c);
                }
                if (h < heightSegments - 1)
                {
                    tris.Add(b);
                    tris.Add(d);
                    tris.Add(c);
                }
            }
        }

        var mesh = new Mesh { name = "FurnitureTeardrop" };
        mesh.SetVertices(verts);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();

        // Enforce clean axial normals at the tip (-Z) and bulb apex (+Z) so lighting has no pole artifacts.
        var normals = mesh.normals;
        for (int s = 0; s <= radialSegments; s++)
        {
            normals[s] = Vector3.back;
            normals[heightSegments * stride + s] = Vector3.forward;
        }
        // Weld seam normals so u=0 and u=1 match seamlessly.
        for (int h = 1; h < heightSegments; h++)
        {
            int first = h * stride;
            int last = first + radialSegments;
            Vector3 avg = (normals[first] + normals[last]).normalized;
            if (avg.sqrMagnitude > 0.001f)
            {
                normals[first] = avg;
                normals[last] = avg;
            }
        }
        mesh.SetNormals(normals);
        mesh.RecalculateBounds();
        return mesh;
    }

    /// <summary>
    /// Creates a lightweight UV sphere mesh used for discrete region boundary markers on the string.
    /// </summary>
    public static Mesh CreateSphereMesh(float radius, int lonSegments = 14, int latSegments = 10)
    {
        var verts = new List<Vector3>();
        var norms = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();

        for (int lat = 0; lat <= latSegments; lat++)
        {
            float v = (float)lat / latSegments;
            float theta = v * Mathf.PI;
            float sinT = Mathf.Sin(theta);
            float cosT = Mathf.Cos(theta);

            for (int lon = 0; lon <= lonSegments; lon++)
            {
                float u = (float)lon / lonSegments;
                float phi = u * Mathf.PI * 2f;
                Vector3 dir = new Vector3(sinT * Mathf.Cos(phi), cosT, sinT * Mathf.Sin(phi));
                verts.Add(dir * radius);
                norms.Add(dir);
                uvs.Add(new Vector2(u, v));
            }
        }

        int stride = lonSegments + 1;
        for (int lat = 0; lat < latSegments; lat++)
        {
            int rowA = lat * stride;
            int rowB = (lat + 1) * stride;
            for (int lon = 0; lon < lonSegments; lon++)
            {
                int a = rowA + lon;
                int b = rowA + lon + 1;
                int c = rowB + lon;
                int d = rowB + lon + 1;

                if (lat > 0)
                {
                    tris.Add(a);
                    tris.Add(b);
                    tris.Add(c);
                }
                if (lat < latSegments - 1)
                {
                    tris.Add(b);
                    tris.Add(d);
                    tris.Add(c);
                }
            }
        }

        var mesh = new Mesh { name = "FurnitureStringSeparatorSphere" };
        mesh.SetVertices(verts);
        mesh.SetNormals(norms);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    /// <summary>
    /// Creates a thin circular anchor disc sitting on the front (-Z) face of the card beneath the teardrop.
    /// </summary>
    public static Mesh CreateAnchorPadMesh(float radius, float depth, int segments = 20)
    {
        var verts = new List<Vector3>();
        var norms = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();

        float zFront = -depth;
        float zBack = 0f;

        // Front cap (-Z normal)
        int centerIndex = verts.Count;
        verts.Add(new Vector3(0f, 0f, zFront));
        norms.Add(Vector3.back);
        uvs.Add(new Vector2(0.5f, 0.5f));

        for (int i = 0; i <= segments; i++)
        {
            float a = (float)i / segments * Mathf.PI * 2f;
            float cx = Mathf.Cos(a);
            float sy = Mathf.Sin(a);
            verts.Add(new Vector3(cx * radius, sy * radius, zFront));
            norms.Add(Vector3.back);
            uvs.Add(new Vector2(0.5f + cx * 0.5f, 0.5f + sy * 0.5f));
        }

        for (int i = 0; i < segments; i++)
        {
            tris.Add(centerIndex);
            tris.Add(centerIndex + 2 + i);
            tris.Add(centerIndex + 1 + i);
        }

        // Side rim
        for (int i = 0; i < segments; i++)
        {
            float a0 = (float)i / segments * Mathf.PI * 2f;
            float a1 = (float)(i + 1) / segments * Mathf.PI * 2f;
            Vector3 p0F = new Vector3(Mathf.Cos(a0) * radius, Mathf.Sin(a0) * radius, zFront);
            Vector3 p1F = new Vector3(Mathf.Cos(a1) * radius, Mathf.Sin(a1) * radius, zFront);
            Vector3 p0B = new Vector3(p0F.x, p0F.y, zBack);
            Vector3 p1B = new Vector3(p1F.x, p1F.y, zBack);
            AddQuad(verts, norms, uvs, tris, p0F, p1F, p1B, p0B);
        }

        var mesh = new Mesh { name = "FurnitureAnchorPad" };
        mesh.SetVertices(verts);
        mesh.SetNormals(norms);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    private static void AddQuad(List<Vector3> verts, List<Vector3> norms, List<Vector2> uvs, List<int> tris,
        Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        int start = verts.Count;
        Vector3 normal = Vector3.Cross(b - a, c - a).normalized;
        verts.Add(a); verts.Add(b); verts.Add(c); verts.Add(d);
        norms.Add(normal); norms.Add(normal); norms.Add(normal); norms.Add(normal);
        uvs.Add(new Vector2(0, 0)); uvs.Add(new Vector2(0, 1)); uvs.Add(new Vector2(1, 1)); uvs.Add(new Vector2(1, 0));
        tris.Add(start); tris.Add(start + 1); tris.Add(start + 2);
        tris.Add(start); tris.Add(start + 2); tris.Add(start + 3);
    }
}
