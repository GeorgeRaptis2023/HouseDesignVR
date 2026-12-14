using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Generates and caches procedural 3D meshes used by the VR pull-string widget:
/// a rounded beveled business card anchor, a smooth revolved teardrop handle,
/// a recessed socket pad, and a small separator sphere.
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
    public static Mesh DualCardMesh => _dualCardMesh != null ? _dualCardMesh : (_dualCardMesh = CreateBusinessCardMesh(DualCardWidth, DualCardHeight, CardThickness, 0.003f, 0.016f));
    public static Mesh PlusCardMesh => _plusCardMesh != null ? _plusCardMesh : (_plusCardMesh = CreatePlusCardMesh());
    public static Mesh MiniDisplayMesh => _miniDisplayMesh != null ? _miniDisplayMesh : (_miniDisplayMesh = CreateBusinessCardMesh(0.132f, 0.124f, 0.0025f, 0.0008f, 0.009f));
    public static Mesh TeardropMesh => _teardropMesh != null ? _teardropMesh : (_teardropMesh = CreateTeardropMesh(TeardropLength, TeardropMaxRadius, 32, 24));
    public static Mesh SeparatorSphereMesh => _separatorSphereMesh != null ? _separatorSphereMesh : (_separatorSphereMesh = CreateSphereMesh(SeparatorSphereRadius, 16, 12));
    public static Mesh AnchorPadMesh => _anchorPadMesh != null ? _anchorPadMesh : (_anchorPadMesh = CreateAnchorPadMesh(0.023f, 0.0034f, 28));

    /// <summary>
    /// Creates a rounded-corner business-card mesh with beveled edges and crisp flat face normals.
    /// Local axes: +X width, +Y height, -Z front face (facing the VR player when oriented with LookRotation(card - head)).
    /// </summary>
    public static Mesh CreateBusinessCardMesh(
        float width = CardWidth,
        float height = CardHeight,
        float thickness = CardThickness,
        float bevel = 0.003f,
        float cornerRadius = 0.016f,
        int cornerSegments = 6)
    {
        float hx = width * 0.5f;
        float hy = height * 0.5f;
        float hz = thickness * 0.5f;
        float b = Mathf.Min(bevel, Mathf.Min(hx * 0.2f, Mathf.Min(hy * 0.2f, hz * 0.45f)));
        float iz = hz - b;

        float rOuter = Mathf.Clamp(cornerRadius, b + 0.001f, Mathf.Min(hx, hy) * 0.48f);
        float rInner = Mathf.Max(0.0005f, rOuter - b);
        int segs = Mathf.Max(2, cornerSegments);

        int ringCount = 4 * (segs + 1);
        var fInner = new Vector3[ringCount];
        var fOuter = new Vector3[ringCount];
        var bOuter = new Vector3[ringCount];
        var bInner = new Vector3[ringCount];

        float cx = hx - rOuter;
        float cy = hy - rOuter;
        Vector2[] centers =
        {
            new Vector2( cx, -cy), // Bottom-Right (-90° .. 0°)
            new Vector2( cx,  cy), // Top-Right    (  0° .. 90°)
            new Vector2(-cx,  cy), // Top-Left     ( 90° .. 180°)
            new Vector2(-cx, -cy)  // Bottom-Left  (180° .. 270°)
        };

        int idx = 0;
        for (int c = 0; c < 4; c++)
        {
            float startAngle = (-90f + c * 90f) * Mathf.Deg2Rad;
            for (int s = 0; s <= segs; s++)
            {
                float a = startAngle + ((float)s / segs) * (Mathf.PI * 0.5f);
                float cosA = Mathf.Cos(a);
                float sinA = Mathf.Sin(a);

                float ox = centers[c].x + cosA * rOuter;
                float oy = centers[c].y + sinA * rOuter;
                float ix = centers[c].x + cosA * rInner;
                float iy = centers[c].y + sinA * rInner;

                fInner[idx] = new Vector3(ix, iy, -hz);
                fOuter[idx] = new Vector3(ox, oy, -iz);
                bOuter[idx] = new Vector3(ox, oy, iz);
                bInner[idx] = new Vector3(ix, iy, hz);
                idx++;
            }
        }

        var verts = new List<Vector3>(ringCount * 14);
        var norms = new List<Vector3>(ringCount * 14);
        var uvs = new List<Vector2>(ringCount * 14);
        var tris = new List<int>(ringCount * 24);

        // Front flat face (-Z normal)
        int frontCenter = verts.Count;
        verts.Add(new Vector3(0f, 0f, -hz));
        norms.Add(Vector3.back);
        uvs.Add(new Vector2(0.5f, 0.5f));
        for (int i = 0; i < ringCount; i++)
        {
            verts.Add(fInner[i]);
            norms.Add(Vector3.back);
            uvs.Add(new Vector2(fInner[i].x / width + 0.5f, fInner[i].y / height + 0.5f));
        }
        for (int i = 0; i < ringCount; i++)
        {
            int next = (i + 1) % ringCount;
            tris.Add(frontCenter);
            tris.Add(frontCenter + 1 + next);
            tris.Add(frontCenter + 1 + i);
        }

        // Back flat face (+Z normal)
        int backCenter = verts.Count;
        verts.Add(new Vector3(0f, 0f, hz));
        norms.Add(Vector3.forward);
        uvs.Add(new Vector2(0.5f, 0.5f));
        for (int i = 0; i < ringCount; i++)
        {
            verts.Add(bInner[i]);
            norms.Add(Vector3.forward);
            uvs.Add(new Vector2(bInner[i].x / width + 0.5f, bInner[i].y / height + 0.5f));
        }
        for (int i = 0; i < ringCount; i++)
        {
            int next = (i + 1) % ringCount;
            tris.Add(backCenter);
            tris.Add(backCenter + 1 + i);
            tris.Add(backCenter + 1 + next);
        }

        // Front bevels, side rim, and back bevels around the rounded perimeter
        for (int i = 0; i < ringCount; i++)
        {
            int next = (i + 1) % ringCount;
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

        AddAxisRectPair(verts, norms, uvs, tris, -cx, cx, -cy, cy, hz);
        AddAxisRectPair(verts, norms, uvs, tris, -cx, cx, cy, hy, hz);
        AddAxisRectPair(verts, norms, uvs, tris, -cx, cx, -hy, -cy, hz);
        AddAxisRectPair(verts, norms, uvs, tris, -hx, -cx, -cy, cy, hz);
        AddAxisRectPair(verts, norms, uvs, tris, cx, hx, -cy, cy, hz);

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
            Vector3 b0 = new Vector3(p0.x, p0.y, hz);
            Vector3 b1 = new Vector3(p1.x, p1.y, hz);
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
        AddQuad(verts, norms, uvs, tris,
            new Vector3(x0, y0, -hz), new Vector3(x0, y1, -hz),
            new Vector3(x1, y1, -hz), new Vector3(x1, y0, -hz));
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
        const float peakProfile = 0.76980036f;

        var verts = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();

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

        var normals = mesh.normals;
        for (int s = 0; s <= radialSegments; s++)
        {
            normals[s] = Vector3.back;
            normals[heightSegments * stride + s] = Vector3.forward;
        }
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
    /// Creates a beveled recessed socket ring sitting on the front (-Z) face of the card beneath the teardrop.
    /// </summary>
    public static Mesh CreateAnchorPadMesh(float radius, float depth, int segments = 28)
    {
        var verts = new List<Vector3>();
        var norms = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();

        // Revolved cross-section from recessed center out to the raised beveled bezel and back rim
        Vector2[] profile =
        {
            new Vector2(radius * 0.40f, -depth * 0.25f), // Recessed inner floor edge
            new Vector2(radius * 0.58f, -depth),         // Inner chamfer up to bezel
            new Vector2(radius * 0.84f, -depth),         // Raised bezel top
            new Vector2(radius,         -depth * 0.55f), // Outer chamfer down
            new Vector2(radius,          0f)             // Flush base on card face
        };

        // Recessed center cap (-Z normal)
        int centerIndex = verts.Count;
        float floorZ = profile[0].y;
        float floorR = profile[0].x;
        verts.Add(new Vector3(0f, 0f, floorZ));
        norms.Add(Vector3.back);
        uvs.Add(new Vector2(0.5f, 0.5f));

        for (int i = 0; i <= segments; i++)
        {
            float a = (float)i / segments * Mathf.PI * 2f;
            float cx = Mathf.Cos(a);
            float sy = Mathf.Sin(a);
            verts.Add(new Vector3(cx * floorR, sy * floorR, floorZ));
            norms.Add(Vector3.back);
            uvs.Add(new Vector2(0.5f + cx * 0.2f, 0.5f + sy * 0.2f));
        }
        for (int i = 0; i < segments; i++)
        {
            tris.Add(centerIndex);
            tris.Add(centerIndex + 2 + i);
            tris.Add(centerIndex + 1 + i);
        }

        // Revolved bevel & bezel strips
        for (int p = 0; p < profile.Length - 1; p++)
        {
            float r0 = profile[p].x;
            float z0 = profile[p].y;
            float r1 = profile[p + 1].x;
            float z1 = profile[p + 1].y;

            for (int i = 0; i < segments; i++)
            {
                float a0 = (float)i / segments * Mathf.PI * 2f;
                float a1 = (float)(i + 1) / segments * Mathf.PI * 2f;

                Vector3 p0 = new Vector3(Mathf.Cos(a0) * r0, Mathf.Sin(a0) * r0, z0);
                Vector3 p1 = new Vector3(Mathf.Cos(a1) * r0, Mathf.Sin(a1) * r0, z0);
                Vector3 q1 = new Vector3(Mathf.Cos(a1) * r1, Mathf.Sin(a1) * r1, z1);
                Vector3 q0 = new Vector3(Mathf.Cos(a0) * r1, Mathf.Sin(a0) * r1, z1);
                AddQuad(verts, norms, uvs, tris, p0, p1, q1, q0);
            }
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