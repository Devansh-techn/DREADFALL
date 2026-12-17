using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Original procedural geometry for the P3 visuals (no external assets).
/// A ModelBuilder collects faceted (flat-shaded) shapes per material in a local space and bakes them into one mesh per
/// material, so a whole room or character part is a handful of draw calls. Shapes carry planar/cylindrical UVs scaled in
/// metres, so tiling textures keep a constant texel density.
/// Nothing here touches gameplay, colliders, saves or rewards.
/// </summary>
public class RogueliteModelBuilder
{
    private class Part
    {
        public readonly List<Vector3> v = new List<Vector3>();
        public readonly List<Vector3> n = new List<Vector3>();
        public readonly List<Vector2> uv = new List<Vector2>();
        public readonly List<int> t = new List<int>();
    }

    private readonly Dictionary<Material, Part> parts = new Dictionary<Material, Part>();
    private readonly List<Material> order = new List<Material>();
    public float uvScale = 0.5f;   // texture repeats per metre

    public bool IsEmpty { get { return order.Count == 0; } }

    private Part Get(Material m)
    {
        Part p;
        if (!parts.TryGetValue(m, out p)) { p = new Part(); parts[m] = p; order.Add(m); }
        return p;
    }

    // ------------------------------------------------------------------ primitives (flat-shaded)
    /// <summary>One flat quad (a,b,c,d counter-clockwise seen from the front).</summary>
    public void Quad(Material m, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        Part p = Get(m);
        // Diagonal cross product: stays valid when one edge collapses (cone tips, horn points).
        Vector3 nrm = SafeNormal(Vector3.Cross(c - a, d - b), Vector3.Cross(b - a, d - a));
        int i = p.v.Count;
        p.v.Add(a); p.v.Add(b); p.v.Add(c); p.v.Add(d);
        for (int k = 0; k < 4; k++) p.n.Add(nrm);
        // Planar UV on the dominant axis of the normal, in metres.
        p.uv.Add(PlanarUV(a, nrm)); p.uv.Add(PlanarUV(b, nrm)); p.uv.Add(PlanarUV(c, nrm)); p.uv.Add(PlanarUV(d, nrm));
        p.t.Add(i); p.t.Add(i + 1); p.t.Add(i + 2);
        p.t.Add(i); p.t.Add(i + 2); p.t.Add(i + 3);
    }

    /// <summary>Unit normal from the first non-degenerate candidate; never returns a zero or NaN vector
    /// (a zero normal makes the Standard shader output NaN, which bloom then spreads into black blocks).</summary>
    private static Vector3 SafeNormal(Vector3 first, Vector3 second)
    {
        if (first.sqrMagnitude > 1e-12f && !float.IsNaN(first.x)) return first.normalized;
        if (second.sqrMagnitude > 1e-12f && !float.IsNaN(second.x)) return second.normalized;
        return Vector3.up;
    }

    public void Tri(Material m, Vector3 a, Vector3 b, Vector3 c)
    {
        Part p = Get(m);
        Vector3 nrm = SafeNormal(Vector3.Cross(b - a, c - a), Vector3.Cross(c - b, a - b));
        int i = p.v.Count;
        p.v.Add(a); p.v.Add(b); p.v.Add(c);
        for (int k = 0; k < 3; k++) p.n.Add(nrm);
        p.uv.Add(PlanarUV(a, nrm)); p.uv.Add(PlanarUV(b, nrm)); p.uv.Add(PlanarUV(c, nrm));
        p.t.Add(i); p.t.Add(i + 1); p.t.Add(i + 2);
    }

    private Vector2 PlanarUV(Vector3 p, Vector3 n)
    {
        Vector3 a = new Vector3(Mathf.Abs(n.x), Mathf.Abs(n.y), Mathf.Abs(n.z));
        if (a.y >= a.x && a.y >= a.z) return new Vector2(p.x, p.z) * uvScale;
        if (a.x >= a.z) return new Vector2(p.z, p.y) * uvScale;
        return new Vector2(p.x, p.y) * uvScale;
    }

    /// <summary>Box with optional bevel (chamfered edges catch the light: the main trick that stops shapes looking primitive).</summary>
    public void Box(Material m, Matrix4x4 tr, Vector3 size, float bevel = 0f)
    {
        Vector3 h = size * 0.5f;
        float b = Mathf.Clamp(bevel, 0f, Mathf.Min(h.x, Mathf.Min(h.y, h.z)) * 0.9f);
        if (b <= 0.0001f)
        {
            Vector3[] c = {
                new Vector3(-h.x,-h.y,-h.z), new Vector3(h.x,-h.y,-h.z), new Vector3(h.x,h.y,-h.z), new Vector3(-h.x,h.y,-h.z),
                new Vector3(-h.x,-h.y,h.z), new Vector3(h.x,-h.y,h.z), new Vector3(h.x,h.y,h.z), new Vector3(-h.x,h.y,h.z) };
            for (int i = 0; i < 8; i++) c[i] = tr.MultiplyPoint3x4(c[i]);
            Quad(m, c[0], c[3], c[2], c[1]); // -z
            Quad(m, c[5], c[6], c[7], c[4]); // +z
            Quad(m, c[4], c[7], c[3], c[0]); // -x
            Quad(m, c[1], c[2], c[6], c[5]); // +x
            Quad(m, c[3], c[7], c[6], c[2]); // +y
            Quad(m, c[4], c[0], c[1], c[5]); // -y
            return;
        }
        // Chamfered box: inner box faces + 12 edge strips + 8 corner triangles.
        Vector3 i0 = h - new Vector3(b, b, b);
        System.Func<float, float, float, Vector3> P = (x, y, z) => tr.MultiplyPoint3x4(new Vector3(x, y, z));
        // faces
        Quad(m, P(-i0.x, -i0.y, -h.z), P(-i0.x, i0.y, -h.z), P(i0.x, i0.y, -h.z), P(i0.x, -i0.y, -h.z));
        Quad(m, P(i0.x, -i0.y, h.z), P(i0.x, i0.y, h.z), P(-i0.x, i0.y, h.z), P(-i0.x, -i0.y, h.z));
        Quad(m, P(-h.x, -i0.y, i0.z), P(-h.x, i0.y, i0.z), P(-h.x, i0.y, -i0.z), P(-h.x, -i0.y, -i0.z));
        Quad(m, P(h.x, -i0.y, -i0.z), P(h.x, i0.y, -i0.z), P(h.x, i0.y, i0.z), P(h.x, -i0.y, i0.z));
        Quad(m, P(-i0.x, h.y, -i0.z), P(-i0.x, h.y, i0.z), P(i0.x, h.y, i0.z), P(i0.x, h.y, -i0.z));
        Quad(m, P(-i0.x, -h.y, i0.z), P(-i0.x, -h.y, -i0.z), P(i0.x, -h.y, -i0.z), P(i0.x, -h.y, i0.z));
        // edges parallel to x
        for (int sy = -1; sy <= 1; sy += 2)
            for (int sz = -1; sz <= 1; sz += 2)
            {
                Vector3 a = new Vector3(-i0.x, sy * h.y, sz * i0.z), bb = new Vector3(i0.x, sy * h.y, sz * i0.z);
                Vector3 c = new Vector3(i0.x, sy * i0.y, sz * h.z), d = new Vector3(-i0.x, sy * i0.y, sz * h.z);
                EdgeQuad(m, tr, a, bb, c, d, new Vector3(0, sy, sz));
            }
        // edges parallel to y
        for (int sx = -1; sx <= 1; sx += 2)
            for (int sz = -1; sz <= 1; sz += 2)
            {
                Vector3 a = new Vector3(sx * h.x, -i0.y, sz * i0.z), bb = new Vector3(sx * h.x, i0.y, sz * i0.z);
                Vector3 c = new Vector3(sx * i0.x, i0.y, sz * h.z), d = new Vector3(sx * i0.x, -i0.y, sz * h.z);
                EdgeQuad(m, tr, a, bb, c, d, new Vector3(sx, 0, sz));
            }
        // edges parallel to z
        for (int sx = -1; sx <= 1; sx += 2)
            for (int sy = -1; sy <= 1; sy += 2)
            {
                Vector3 a = new Vector3(sx * h.x, sy * i0.y, -i0.z), bb = new Vector3(sx * h.x, sy * i0.y, i0.z);
                Vector3 c = new Vector3(sx * i0.x, sy * h.y, i0.z), d = new Vector3(sx * i0.x, sy * h.y, -i0.z);
                EdgeQuad(m, tr, a, bb, c, d, new Vector3(sx, sy, 0));
            }
        // corners
        for (int sx = -1; sx <= 1; sx += 2)
            for (int sy = -1; sy <= 1; sy += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                {
                    Vector3 a = tr.MultiplyPoint3x4(new Vector3(sx * h.x, sy * i0.y, sz * i0.z));
                    Vector3 bb = tr.MultiplyPoint3x4(new Vector3(sx * i0.x, sy * h.y, sz * i0.z));
                    Vector3 c = tr.MultiplyPoint3x4(new Vector3(sx * i0.x, sy * i0.y, sz * h.z));
                    Vector3 outward = tr.MultiplyVector(new Vector3(sx, sy, sz));
                    if (Vector3.Dot(Vector3.Cross(bb - a, c - a), outward) > 0f) Tri(m, a, bb, c); else Tri(m, a, c, bb);
                }
    }

    private void EdgeQuad(Material m, Matrix4x4 tr, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outwardLocal)
    {
        Vector3 A = tr.MultiplyPoint3x4(a), B = tr.MultiplyPoint3x4(b), C = tr.MultiplyPoint3x4(c), D = tr.MultiplyPoint3x4(d);
        Vector3 outward = tr.MultiplyVector(outwardLocal);
        // Quad() faces the side where cross(b-a, d-a) points; flip winding if needed.
        if (Vector3.Dot(Vector3.Cross(B - A, D - A), outward) > 0f) Quad(m, A, B, C, D); else Quad(m, A, D, C, B);
    }

    /// <summary>Faceted frustum/cylinder along +Y from y0 to y1 (r0 bottom, r1 top). Faces outward.</summary>
    public void Cylinder(Material m, Matrix4x4 tr, float r0, float r1, float y0, float y1, int sides, bool capTop = true, bool capBottom = false, float twist = 0f)
    {
        sides = Mathf.Max(3, sides);
        Vector3 top = tr.MultiplyPoint3x4(new Vector3(0, y1, 0));
        Vector3 bottom = tr.MultiplyPoint3x4(new Vector3(0, y0, 0));
        for (int i = 0; i < sides; i++)
        {
            float a0 = (i / (float)sides) * Mathf.PI * 2f, a1 = ((i + 1) / (float)sides) * Mathf.PI * 2f;
            float t0 = a0 + twist, t1 = a1 + twist;
            Vector3 p00 = tr.MultiplyPoint3x4(new Vector3(Mathf.Cos(a0) * r0, y0, Mathf.Sin(a0) * r0));
            Vector3 p01 = tr.MultiplyPoint3x4(new Vector3(Mathf.Cos(a1) * r0, y0, Mathf.Sin(a1) * r0));
            Vector3 p10 = tr.MultiplyPoint3x4(new Vector3(Mathf.Cos(t0) * r1, y1, Mathf.Sin(t0) * r1));
            Vector3 p11 = tr.MultiplyPoint3x4(new Vector3(Mathf.Cos(t1) * r1, y1, Mathf.Sin(t1) * r1));
            // Outward winding: (p00, p10, p11, p01) seen from outside.
            Vector3 mid = (p00 + p01 + p10 + p11) * 0.25f;
            Vector3 axisPoint = tr.MultiplyPoint3x4(new Vector3(0, (y0 + y1) * 0.5f, 0));
            Vector3 outward = mid - axisPoint;
            if (Vector3.Dot(Vector3.Cross(p10 - p00, p01 - p00), outward) > 0f) Quad(m, p00, p10, p11, p01); else Quad(m, p00, p01, p11, p10);
            if (capTop && r1 > 0.0001f) { if (Vector3.Dot(Vector3.Cross(p10 - top, p11 - top), tr.MultiplyVector(Vector3.up)) > 0f) Tri(m, top, p10, p11); else Tri(m, top, p11, p10); }
            if (capBottom && r0 > 0.0001f) { if (Vector3.Dot(Vector3.Cross(p00 - bottom, p01 - bottom), tr.MultiplyVector(Vector3.down)) > 0f) Tri(m, bottom, p00, p01); else Tri(m, bottom, p01, p00); }
        }
    }

    /// <summary>Surface of revolution through profile points (radius, height), bottom to top.</summary>
    public void Lathe(Material m, Matrix4x4 tr, Vector2[] profile, int sides, bool capTop = true)
    {
        for (int i = 0; i < profile.Length - 1; i++)
            Cylinder(m, tr, profile[i].x, profile[i + 1].x, profile[i].y, profile[i + 1].y, sides, capTop && i == profile.Length - 2, false);
    }

    /// <summary>Faceted crystal: hexagonal prism with pointed ends.</summary>
    public void Crystal(Material m, Matrix4x4 tr, float radius, float height, int sides = 6, float tipRatio = 0.28f)
    {
        float tip = height * tipRatio;
        Cylinder(m, tr, 0f, radius, 0f, tip, sides, false, false);
        Cylinder(m, tr, radius, radius * 0.92f, tip, height - tip, sides, false, false);
        Cylinder(m, tr, radius * 0.92f, 0f, height - tip, height, sides, false, false);
    }

    /// <summary>Low-poly sphere (UV sphere with flat facets), centred on the origin of tr.</summary>
    public void Sphere(Material m, Matrix4x4 tr, float radius, int rings = 6, int sides = 8)
    {
        Vector2[] prof = new Vector2[rings + 1];
        for (int i = 0; i <= rings; i++)
        {
            float a = -Mathf.PI * 0.5f + Mathf.PI * i / rings;
            prof[i] = new Vector2(Mathf.Cos(a) * radius, Mathf.Sin(a) * radius);
        }
        Lathe(m, tr, prof, sides, false);
    }

    /// <summary>Curved horn: a chain of tapering segments bending along an arc.</summary>
    public void Horn(Material m, Matrix4x4 tr, float baseRadius, float length, float bendDegrees, int segments = 5, int sides = 6)
    {
        Matrix4x4 cur = tr;
        float seg = length / segments;
        for (int i = 0; i < segments; i++)
        {
            float r0 = baseRadius * (1f - i / (float)segments);
            float r1 = baseRadius * (1f - (i + 1) / (float)segments);
            Cylinder(m, cur, r0, Mathf.Max(r1, 0.002f), 0f, seg * 1.02f, sides, i == segments - 1, i == 0);
            cur = cur * Matrix4x4.TRS(new Vector3(0, seg, 0), Quaternion.Euler(0, 0, bendDegrees / segments), Vector3.one);
        }
    }

    /// <summary>Arch (half-ring) in the XY plane of tr, thickness along Z.</summary>
    public void Arch(Material m, Matrix4x4 tr, float innerRadius, float outerRadius, float depth, int segments = 9)
    {
        for (int i = 0; i < segments; i++)
        {
            float a0 = Mathf.PI * i / segments, a1 = Mathf.PI * (i + 1) / segments;
            Vector3 dir0 = new Vector3(Mathf.Cos(a0), Mathf.Sin(a0), 0), dir1 = new Vector3(Mathf.Cos(a1), Mathf.Sin(a1), 0);
            float mid = (innerRadius + outerRadius) * 0.5f, th = outerRadius - innerRadius;
            Vector3 c = (dir0 + dir1).normalized * mid;
            float chord = Vector3.Distance(dir0 * outerRadius, dir1 * outerRadius);
            Quaternion rot = Quaternion.LookRotation(Vector3.forward, (dir0 + dir1).normalized);
            Box(m, tr * Matrix4x4.TRS(c, rot, Vector3.one), new Vector3(chord * 1.05f, th, depth), th * 0.12f);
        }
    }

    /// <summary>Thin double-sided card (foliage, banners, veils).</summary>
    public void Card(Material m, Matrix4x4 tr, float width, float height)
    {
        Vector3 a = tr.MultiplyPoint3x4(new Vector3(-width * 0.5f, 0, 0)), b = tr.MultiplyPoint3x4(new Vector3(width * 0.5f, 0, 0));
        Vector3 c = tr.MultiplyPoint3x4(new Vector3(width * 0.5f, height, 0)), d = tr.MultiplyPoint3x4(new Vector3(-width * 0.5f, height, 0));
        Part p = Get(m);
        Vector3 nrm = Vector3.Cross(c - a, b - a).normalized;
        int i = p.v.Count;
        p.v.Add(a); p.v.Add(b); p.v.Add(c); p.v.Add(d);
        for (int k = 0; k < 4; k++) p.n.Add(nrm);
        p.uv.Add(new Vector2(0, 0)); p.uv.Add(new Vector2(1, 0)); p.uv.Add(new Vector2(1, 1)); p.uv.Add(new Vector2(0, 1));
        p.t.Add(i); p.t.Add(i + 2); p.t.Add(i + 1); p.t.Add(i); p.t.Add(i + 3); p.t.Add(i + 2);
        // back face
        int j = p.v.Count;
        p.v.Add(a); p.v.Add(b); p.v.Add(c); p.v.Add(d);
        for (int k = 0; k < 4; k++) p.n.Add(-nrm);
        p.uv.Add(new Vector2(0, 0)); p.uv.Add(new Vector2(1, 0)); p.uv.Add(new Vector2(1, 1)); p.uv.Add(new Vector2(0, 1));
        p.t.Add(j); p.t.Add(j + 1); p.t.Add(j + 2); p.t.Add(j); p.t.Add(j + 2); p.t.Add(j + 3);
    }

    /// <summary>A flat horizontal rectangle at height y (floors, water, lava), UVs in metres.</summary>
    public void Floor(Material m, Vector3 centre, float sizeX, float sizeZ)
    {
        Vector3 a = centre + new Vector3(-sizeX * 0.5f, 0, -sizeZ * 0.5f), b = centre + new Vector3(sizeX * 0.5f, 0, -sizeZ * 0.5f);
        Vector3 c = centre + new Vector3(sizeX * 0.5f, 0, sizeZ * 0.5f), d = centre + new Vector3(-sizeX * 0.5f, 0, sizeZ * 0.5f);
        Quad(m, a, d, c, b);
    }

    // ------------------------------------------------------------------ bake
    /// <summary>Creates one child object per material under parent. Returns the created renderers.</summary>
    public List<MeshRenderer> Build(Transform parent, string name, bool castShadows = true)
    {
        var made = new List<MeshRenderer>();
        foreach (Material m in order)
        {
            Part p = parts[m];
            if (p.v.Count == 0) continue;
            Mesh mesh = new Mesh();
            mesh.name = name + "_" + (m != null ? m.name : "mat");
            if (p.v.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(p.v);
            for (int k = 0; k < p.n.Count; k++)
            {
                Vector3 nk = p.n[k];
                if (float.IsNaN(nk.x) || float.IsNaN(nk.y) || float.IsNaN(nk.z) || nk.sqrMagnitude < 1e-8f) p.n[k] = Vector3.up;
            }
            mesh.SetNormals(p.n);
            mesh.SetUVs(0, p.uv);
            mesh.SetTriangles(p.t, 0);
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            RogueliteVisualCache.TrackMesh(mesh);
            GameObject go = new GameObject(name + (order.Count > 1 ? "_" + made.Count : ""));
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = m;
            r.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            made.Add(r);
        }
        return made;
    }

    /// <summary>Total vertex count queued (performance reporting).</summary>
    public int VertexCount
    {
        get { int c = 0; foreach (var p in parts.Values) c += p.v.Count; return c; }
    }

    // ------------------------------------------------------------------ helpers
    public static Matrix4x4 TRS(Vector3 p, Vector3 euler, Vector3 s) { return Matrix4x4.TRS(p, Quaternion.Euler(euler), s); }
    public static Matrix4x4 At(Vector3 p) { return Matrix4x4.Translate(p); }
    public static Matrix4x4 At(Vector3 p, float yaw) { return Matrix4x4.TRS(p, Quaternion.Euler(0, yaw, 0), Vector3.one); }

    /// <summary>Deterministic hash in [0,1) for decoration placement (never touches UnityEngine.Random).</summary>
    public static float Hash(int a, int b = 0, int c = 0)
    {
        unchecked
        {
            uint h = (uint)(a * 73856093) ^ (uint)(b * 19349663) ^ (uint)(c * 83492791) ^ 0x9E3779B9u;
            h ^= h >> 16; h *= 0x7feb352d; h ^= h >> 15; h *= 0x846ca68b; h ^= h >> 16;
            return (h & 0xFFFFFF) / 16777216f;
        }
    }
}
