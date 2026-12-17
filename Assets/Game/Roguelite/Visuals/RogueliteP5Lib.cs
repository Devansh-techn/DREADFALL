using System.Collections.Generic;
using System.IO;
using UnityEngine;

/// <summary>
/// P5 asset library: realistic-proportion CC0 characters (Quaternius Universal Base Characters, Modular Character Outfits,
/// Fantasy Races, Bestiary), the Universal Animation Library clip set and PBR weapons, baked by tools/p5bake into
/// Resources/P5/*.bytes. Characters are multi-material (albedo + normal + mask maps through the Roguelite/PBR shader).
/// If anything is missing, Available stays false and callers keep the P4 KayKit visuals, so gameplay never depends on it.
/// </summary>
public static class RogueliteP5Lib
{
    public class MatDef { public string name, albedo, normal, mask; public float smooth, metal; public bool hair; }
    public class CharacterDef
    {
        public string name; public MatDef[] mats; public RogueliteAssetLib.NodeDef[] nodes;
        public Mesh mesh; public int[] subMat; public int[] jointNodes; public Matrix4x4[] bindPoses; public float height;
    }
    public class WeaponDef { public string name, slot; public Matrix4x4 grip; public MatDef[] mats; public List<KeyValuePair<Mesh, int>> parts = new List<KeyValuePair<Mesh, int>>(); public float length; public Bounds bounds; }

    public static bool Available { get; private set; }
    public static string LoadError { get; private set; }
    public static string[] Joints { get; private set; }
    public static readonly Dictionary<string, RogueliteAssetLib.Clip> Clips = new Dictionary<string, RogueliteAssetLib.Clip>();
    public static readonly string[] CharacterNames = { "Hero", "Warborn", "Orc", "Elf", "Imp" };
    private static readonly Dictionary<string, CharacterDef> characters = new Dictionary<string, CharacterDef>();
    private static readonly Dictionary<string, WeaponDef> weapons = new Dictionary<string, WeaponDef>();
    private static readonly Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>();
    private static readonly Dictionary<string, Material> materials = new Dictionary<string, Material>();
    private static bool attempted;
    private static Shader pbr;

    public static bool Ensure()
    {
        if (attempted) return Available;
        attempted = true;
        try
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            string[] j;
            RogueliteAssetLib.ParseLibrary(B("anims_ual"), "P5A1", Clips, out j);
            Joints = j;
            foreach (string n in CharacterNames) characters[n] = LoadCharacter(n, B("chr_" + n));
            LoadWeapons(B("weapons_p5"));
            pbr = Shader.Find("Roguelite/PBR");
            Available = true;
            Debug.Log("[Roguelite] P5 assets loaded: " + characters.Count + " characters, " + weapons.Count + " weapons, " + Clips.Count + " clips (" + sw.ElapsedMilliseconds + " ms)" + (pbr == null ? "; PBR shader missing, using Standard" : ""));
        }
        catch (System.Exception e)
        {
            Available = false; LoadError = e.Message;
            Debug.LogWarning("[Roguelite] P5 assets unavailable (" + e.Message + "); keeping the P4 visuals.");
        }
        return Available;
    }

    private static byte[] B(string name) { return RogueliteAssetLib.BytesAt("P5/" + name); }

    private static MatDef ReadMat(BinaryReader r, bool named)
    {
        var m = new MatDef();
        if (named) m.name = RogueliteAssetLib.Str(r);
        m.albedo = RogueliteAssetLib.Str(r); m.normal = RogueliteAssetLib.Str(r); m.mask = RogueliteAssetLib.Str(r);
        m.smooth = r.ReadSingle(); m.metal = r.ReadSingle();
        if (named) m.hair = r.ReadByte() != 0;
        return m;
    }

    private static Vector3[] V3s(BinaryReader r, int n) { var a = new Vector3[n]; for (int i = 0; i < n; i++) a[i] = RogueliteAssetLib.V3(r); return a; }
    private static Vector2[] V2s(BinaryReader r, int n) { var a = new Vector2[n]; for (int i = 0; i < n; i++) a[i] = new Vector2(r.ReadSingle(), r.ReadSingle()); return a; }
    private static int[] I32s(BinaryReader r, int n) { var a = new int[n]; for (int i = 0; i < n; i++) a[i] = r.ReadInt32(); return a; }

    private static CharacterDef LoadCharacter(string name, byte[] data)
    {
        var def = new CharacterDef { name = name };
        using (var r = new BinaryReader(new MemoryStream(data)))
        {
            RogueliteAssetLib.Magic(r, "P4M2");
            def.mats = new MatDef[r.ReadInt32()];
            for (int i = 0; i < def.mats.Length; i++) def.mats[i] = ReadMat(r, true);
            def.nodes = new RogueliteAssetLib.NodeDef[r.ReadInt32()];
            for (int i = 0; i < def.nodes.Length; i++)
                def.nodes[i] = new RogueliteAssetLib.NodeDef { name = RogueliteAssetLib.Str(r), parent = r.ReadInt32(), t = RogueliteAssetLib.V3(r), r = RogueliteAssetLib.Q(r), s = RogueliteAssetLib.V3(r) };
            int P = r.ReadInt32();
            var pos = new List<Vector3>(); var nrm = new List<Vector3>(); var uv = new List<Vector2>(); var bw = new List<BoneWeight>();
            var perMat = new List<int>[def.mats.Length];
            for (int i = 0; i < perMat.Length; i++) perMat[i] = new List<int>();
            for (int p = 0; p < P; p++)
            {
                int mat = r.ReadInt32(), n = r.ReadInt32();
                int baseV = pos.Count;
                pos.AddRange(V3s(r, n)); nrm.AddRange(V3s(r, n)); uv.AddRange(V2s(r, n));
                int[] jj = I32s(r, n * 4);
                var ww = new float[n * 4]; for (int i = 0; i < ww.Length; i++) ww[i] = r.ReadSingle();
                for (int v = 0; v < n; v++)
                {
                    // Four influences sorted by weight (Unity expects descending order).
                    int a0 = 0, a1 = 1, a2 = 2, a3 = 3; int[] o = { a0, a1, a2, a3 };
                    System.Array.Sort(o, (x, y) => ww[v * 4 + y].CompareTo(ww[v * 4 + x]));
                    bw.Add(new BoneWeight
                    {
                        boneIndex0 = jj[v * 4 + o[0]], weight0 = ww[v * 4 + o[0]], boneIndex1 = jj[v * 4 + o[1]], weight1 = ww[v * 4 + o[1]],
                        boneIndex2 = jj[v * 4 + o[2]], weight2 = ww[v * 4 + o[2]], boneIndex3 = jj[v * 4 + o[3]], weight3 = ww[v * 4 + o[3]]
                    });
                }
                int k = r.ReadInt32();
                var list = perMat[mat];
                for (int i = 0; i < k; i++) list.Add(baseV + r.ReadInt32());
            }
            int J = r.ReadInt32();
            def.jointNodes = new int[J]; def.bindPoses = new Matrix4x4[J];
            for (int j = 0; j < J; j++)
            {
                def.jointNodes[j] = r.ReadInt32();
                var m = new Matrix4x4();
                for (int q = 0; q < 16; q++) m[q] = r.ReadSingle();
                def.bindPoses[j] = m;
            }
            var mesh = new Mesh { name = "P5_" + name };
            if (pos.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(pos); mesh.SetNormals(nrm); mesh.SetUVs(0, uv);
            mesh.boneWeights = bw.ToArray(); mesh.bindposes = def.bindPoses;
            var used = new List<int>();
            for (int i = 0; i < perMat.Length; i++) if (perMat[i].Count > 0) used.Add(i);
            mesh.subMeshCount = used.Count;
            for (int s = 0; s < used.Count; s++) mesh.SetTriangles(perMat[used[s]], s);
            def.subMat = used.ToArray();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            float minY = float.MaxValue, maxY = float.MinValue;
            foreach (var v in pos) { minY = Mathf.Min(minY, v.y); maxY = Mathf.Max(maxY, v.y); }
            def.height = maxY - minY;
            mesh.UploadMeshData(false);
            def.mesh = mesh;
        }
        return def;
    }

    private static void LoadWeapons(byte[] data)
    {
        using (var r = new BinaryReader(new MemoryStream(data)))
        {
            RogueliteAssetLib.Magic(r, "P5W1");
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++)
            {
                var w = new WeaponDef { name = RogueliteAssetLib.Str(r), slot = RogueliteAssetLib.Str(r) };
                var m = new Matrix4x4(); for (int q = 0; q < 16; q++) m[q] = r.ReadSingle(); w.grip = m;
                w.mats = new MatDef[r.ReadInt32()];
                for (int k = 0; k < w.mats.Length; k++) w.mats[k] = ReadMat(r, false);
                int P = r.ReadInt32(); float maxLen = 0f; bool first = true; var bb = new Bounds();
                for (int p = 0; p < P; p++)
                {
                    int mat = r.ReadInt32(), nv = r.ReadInt32();
                    Vector3[] pos = V3s(r, nv), nrm = V3s(r, nv); Vector2[] uv = V2s(r, nv);
                    var col = new Color[nv]; for (int v = 0; v < nv; v++) col[v] = new Color(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                    int[] idx = I32s(r, r.ReadInt32());
                    var mesh = new Mesh { name = w.name };
                    mesh.vertices = pos; mesh.normals = nrm; mesh.uv = uv; mesh.colors = col; mesh.triangles = idx;
                    mesh.RecalculateTangents(); mesh.RecalculateBounds();
                    foreach (var v in pos) { maxLen = Mathf.Max(maxLen, v.magnitude); if (first) { bb = new Bounds(v, Vector3.zero); first = false; } else bb.Encapsulate(v); }
                    w.parts.Add(new KeyValuePair<Mesh, int>(mesh, mat));
                }
                w.length = maxLen; w.bounds = bb;
                weapons[w.name] = w;
            }
        }
    }

    // ------------------------------------------------------------------ textures and materials
    public static Texture2D Texture(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        Texture2D t;
        if (textures.TryGetValue(name, out t) && t != null) return t;
        using (var r = new BinaryReader(new MemoryStream(B("tex_" + name))))
        {
            RogueliteAssetLib.Magic(r, "P4T2");
            int w = r.ReadInt32(), h = r.ReadInt32();
            bool rgba = r.ReadByte() != 0, linear = r.ReadByte() != 0;
            byte[] px = r.ReadBytes(w * h * (rgba ? 4 : 3));
            t = new Texture2D(w, h, rgba ? TextureFormat.RGBA32 : TextureFormat.RGB24, true, linear)
            { name = "P5_" + name, wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
            t.SetPixelData(px, 0);
            t.Apply(true, false);
            if (!linear) t.Compress(true);   // albedo -> DXT1 (GPU memory); normal and mask maps stay uncompressed for precision
            t.Apply(false, true);
        }
        textures[name] = t;
        return t;
    }

    public class Look
    {
        public Color tint = Color.white;
        public float smoothScale = 1f, metalScale = 1f, normalStrength = 1f;
        public Color emission = Color.black;
        public Color rim = new Color(0.32f, 0.35f, 0.42f);
        public Color eyeGlow = Color.black;       // non-black: eyes glow (undead / enraged)
    }

    public static Material Mat(MatDef d, Look look, bool vertexColour = false)
    {
        bool eye = d.name != null && d.name.Contains("Eye");
        Color emis = eye && look.eyeGlow.maxColorComponent > 0f ? look.eyeGlow : look.emission;
        string key = d.albedo + "|" + d.normal + "|" + d.mask + "|" + ColorUtility.ToHtmlStringRGBA(look.tint) + "|" + look.smoothScale.ToString("F2") + look.metalScale.ToString("F2")
                     + ColorUtility.ToHtmlStringRGB(emis) + ColorUtility.ToHtmlStringRGB(look.rim) + (vertexColour ? "v" : "");
        Material m;
        if (materials.TryGetValue(key, out m) && m != null) return m;
        Texture2D alb = Texture(d.albedo), nrm = Texture(d.normal), msk = Texture(d.mask);
        if (pbr != null)
        {
            m = new Material(pbr) { name = "P5_" + d.name };
            if (alb != null) m.SetTexture("_MainTex", alb);
            if (nrm != null) m.SetTexture("_BumpMap", nrm);
            if (msk != null) m.SetTexture("_MaskMap", msk);
            else { m.SetFloat("_Glossiness", 1f); m.SetFloat("_Metallic", 1f); }
            m.SetColor("_Color", look.tint);
            m.SetFloat("_Glossiness", (msk != null ? 1f : d.smooth) * look.smoothScale);
            m.SetFloat("_Metallic", (msk != null ? 1f : d.metal) * look.metalScale);
            m.SetFloat("_BumpScale", look.normalStrength);
            m.SetFloat("_UseVertexColor", vertexColour ? 1f : 0f);
            m.SetColor("_EmissionColor", emis);
            m.SetColor("_RimColor", look.rim);
        }
        else
        {
            m = new Material(Shader.Find("Standard")) { name = "P5_" + d.name, color = look.tint, mainTexture = alb };
            if (nrm != null) { m.EnableKeyword("_NORMALMAP"); m.SetTexture("_BumpMap", nrm); }
            m.SetFloat("_Glossiness", 0.35f * look.smoothScale); m.SetFloat("_Metallic", d.metal * look.metalScale);
        }
        m.enableInstancing = true;
        materials[key] = m;
        return m;
    }

    // ------------------------------------------------------------------ instantiation
    /// <summary>Spawns a P5 character scaled to targetHeight metres facing +Z, animated by a RogueliteRig on the UAL clip set.</summary>
    public static RogueliteRig SpawnCharacter(string name, Transform parent, float targetHeight, Look look = null)
    {
        CharacterDef def;
        if (!Ensure() || !characters.TryGetValue(name, out def)) return null;
        if (look == null) look = new Look();
        var root = new GameObject("RigP5_" + name).transform;
        root.SetParent(parent, false);
        float scale = def.height > 0.01f ? targetHeight / def.height : 1f;
        root.localScale = Vector3.one * scale;
        var nodes = new Transform[def.nodes.Length];
        for (int i = 0; i < def.nodes.Length; i++)
        {
            var n = def.nodes[i];
            var t = new GameObject(n.name).transform;
            t.SetParent(n.parent >= 0 ? nodes[n.parent] : root, false);
            t.localPosition = n.t; t.localRotation = n.r; t.localScale = n.s;
            nodes[i] = t;
        }
        var go = new GameObject("Body"); go.transform.SetParent(root, false);
        var smr = go.AddComponent<SkinnedMeshRenderer>();
        smr.sharedMesh = def.mesh;
        var bones = new Transform[def.jointNodes.Length];
        for (int j = 0; j < bones.Length; j++) bones[j] = nodes[def.jointNodes[j]];
        smr.bones = bones;
        Transform pelvis = null; foreach (var t in nodes) if (t.name == "pelvis") pelvis = t;
        smr.rootBone = pelvis ?? nodes[0];
        var mats = new Material[def.subMat.Length];
        for (int s = 0; s < mats.Length; s++) mats[s] = Mat(def.mats[def.subMat[s]], look);
        smr.sharedMaterials = mats;
        smr.quality = SkinQuality.Bone4;
        smr.localBounds = new Bounds(Vector3.zero, Vector3.one * 2.6f / Mathf.Max(scale, 0.01f) * 1.0f);
        var rig = root.gameObject.AddComponent<RogueliteRig>();
        rig.Bind(nodes, Joints, scale, Clips);
        rig.body = smr;
        rig.bodyMaterial = mats[0];
        rig.bodyMaterials = mats;
        return rig;
    }

    public static bool HasWeapon(string name) { return Ensure() && weapons.ContainsKey(name); }
    public static float WeaponLength(string name) { WeaponDef w; return Ensure() && weapons.TryGetValue(name, out w) ? w.length : 1f; }

    /// <summary>Attaches a P5 weapon to its baked hand bone (hand_r / hand_l) under rig root. Returns its transform.</summary>
    public static Transform AttachWeapon(string name, Transform rigRoot, Look look = null, string slotOverride = null)
    {
        WeaponDef w;
        if (!Ensure() || rigRoot == null || !weapons.TryGetValue(name, out w)) return null;
        Transform slot = FindDeep(rigRoot, slotOverride ?? w.slot);
        if (slot == null) return null;
        if (look == null) look = new Look { rim = Color.black };
        var root = new GameObject("WeaponP5_" + name).transform;
        root.SetParent(slot, false);
        Matrix4x4 g = w.grip;
        root.localPosition = g.GetColumn(3);
        root.localRotation = Quaternion.LookRotation(g.GetColumn(2), g.GetColumn(1));
        root.localScale = Vector3.one;
        foreach (var kv in w.parts)
        {
            var go = new GameObject("Mesh"); go.transform.SetParent(root, false);
            go.AddComponent<MeshFilter>().sharedMesh = kv.Key;
            go.AddComponent<MeshRenderer>().sharedMaterial = Mat(w.mats[kv.Value], look, true);
        }
        return root;
    }

    public static bool HasProp(string name) { WeaponDef w; return Ensure() && weapons.TryGetValue(name, out w) && w.slot == "prop"; }
    public static Vector3 PropSize(string name) { WeaponDef w; return Ensure() && weapons.TryGetValue(name, out w) ? w.bounds.size : Vector3.one; }

    /// <summary>Places a P5 PBR prop with its base on the ground at position (decoration: no collider unless asked).</summary>
    public static Transform PlaceProp(string name, Transform parent, Vector3 position, float yaw, float scale = 1f, bool collider = false, Look look = null)
    {
        WeaponDef w;
        if (!Ensure() || !weapons.TryGetValue(name, out w)) return null;
        if (look == null) look = new Look { rim = Color.black };
        var root = new GameObject("PropP5_" + name).transform;
        root.SetParent(parent, false);
        root.position = position; root.rotation = Quaternion.Euler(0f, yaw, 0f); root.localScale = Vector3.one * scale;
        Vector3 off = new Vector3(-w.bounds.center.x, -w.bounds.min.y, -w.bounds.center.z);
        foreach (var kv in w.parts)
        {
            var go = new GameObject("Mesh"); go.transform.SetParent(root, false); go.transform.localPosition = off;
            go.AddComponent<MeshFilter>().sharedMesh = kv.Key;
            go.AddComponent<MeshRenderer>().sharedMaterial = Mat(w.mats[kv.Value], look, true);
        }
        if (collider)
        {
            var bc = root.gameObject.AddComponent<BoxCollider>();
            bc.size = w.bounds.size; bc.center = new Vector3(0f, w.bounds.size.y * 0.5f, 0f);
        }
        return root;
    }

    public static Transform FindDeep(Transform t, string name)
    {
        if (t.name == name) return t;
        for (int i = 0; i < t.childCount; i++) { var r = FindDeep(t.GetChild(i), name); if (r != null) return r; }
        return null;
    }
}
