using System.Collections.Generic;
using System.IO;
using UnityEngine;

/// <summary>
/// P4 asset library. Loads the CC0 KayKit characters, weapons, animation clips and props that tools/p4bake converted from
/// glTF into compact binary TextAssets (Resources/P4/*.bytes). Everything is parsed once and shared: one Mesh per model part,
/// one Material per texture/tint. If a file is missing or malformed, Available stays false and the game keeps the P3
/// procedural visuals, so gameplay can never depend on these assets.
/// </summary>
public static class RogueliteAssetLib
{
    // ------------------------------------------------------------------ parsed data
    public class NodeDef { public string name; public int parent; public Vector3 t; public Quaternion r; public Vector3 s; }
    public class Part { public int node; public bool skinned; public bool glow; public Color emission; public Mesh mesh; }
    public class CharacterDef
    {
        public string name, texture;
        public NodeDef[] nodes;
        public List<Part> rigid = new List<Part>();   // accessories attached to a bone (helmet, cape, hat)
        public Mesh skinMesh;                          // every skinned part merged: submesh 0 textured, submesh 1 glow (eyes)
        public bool skinHasGlow;
        public Color glowEmission;
        public int[] jointNodes;
        public Matrix4x4[] bindPoses;
        public float height;                           // rest-pose height (model units)
    }
    public class WeaponDef { public string name, texture; public Vector3 t; public Quaternion r; public Vector3 s; public List<Part> parts = new List<Part>(); }
    public class PropDef { public string name, texture; public Vector3 min, max; public List<Part> parts = new List<Part>(); public Vector3 Size { get { return max - min; } } }
    public class Clip
    {
        public string name; public float duration; public int frames; public bool loop;
        public Vector3[] pos; public Quaternion[] rot; public Vector3[] scale;   // frames * joints
    }

    public static bool Available { get; private set; }
    public static string LoadError { get; private set; }
    public static string[] Joints { get; private set; }
    public static readonly Dictionary<string, Clip> Clips = new Dictionary<string, Clip>();
    private static readonly Dictionary<string, CharacterDef> characters = new Dictionary<string, CharacterDef>();
    private static readonly Dictionary<string, WeaponDef> weapons = new Dictionary<string, WeaponDef>();
    private static readonly Dictionary<string, PropDef> props = new Dictionary<string, PropDef>();
    private static readonly Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>();
    private static readonly Dictionary<string, Material> materials = new Dictionary<string, Material>();
    private static bool attempted;

    public static readonly string[] CharacterNames = { "Knight", "Barbarian", "RogueHooded", "Skeleton_Warrior", "Skeleton_Mage", "Skeleton_Rogue", "Skeleton_Minion" };

    /// <summary>Loads everything once. Safe to call repeatedly; returns Available.</summary>
    public static bool Ensure()
    {
        if (attempted) return Available;
        attempted = true;
        try
        {
            LoadAnims(Bytes("anims"));
            foreach (string n in CharacterNames) characters[n] = LoadCharacter(Bytes("chr_" + n));
            LoadWeapons(Bytes("weapons"));
            LoadProps(Bytes("props"));
            Available = true;
            Debug.Log("[Roguelite] P4 assets loaded: " + characters.Count + " characters, " + weapons.Count + " weapons, " + Clips.Count + " clips, " + props.Count + " props.");
        }
        catch (System.Exception e)
        {
            Available = false;
            LoadError = e.Message;
            Debug.LogWarning("[Roguelite] P4 assets unavailable (" + e.Message + "); keeping the procedural P3 visuals.");
        }
        return Available;
    }

    internal static byte[] Bytes(string name) { return BytesAt("P4/" + name); }
    internal static byte[] BytesAt(string path)
    {
        var ta = Resources.Load<TextAsset>(path);
        if (ta == null) throw new IOException("missing Resources/" + path + ".bytes");
        return ta.bytes;
    }

    // ------------------------------------------------------------------ binary helpers
    internal static string Str(BinaryReader r) { int n = r.ReadInt32(); return System.Text.Encoding.UTF8.GetString(r.ReadBytes(n)); }
    internal static Vector3 V3(BinaryReader r) { return new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()); }
    internal static Quaternion Q(BinaryReader r) { return new Quaternion(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle()); }
    internal static void Magic(BinaryReader r, string m) { string got = System.Text.Encoding.ASCII.GetString(r.ReadBytes(4)); if (got != m) throw new IOException("bad header " + got + " (expected " + m + ")"); }

    private class RawPrim { public bool glow; public Color emis; public Vector3[] pos, nrm; public Vector2[] uv; public int[] joints; public float[] weights; public int[] idx; }

    private static RawPrim ReadPrim(BinaryReader r, bool skinned)
    {
        var p = new RawPrim();
        p.glow = r.ReadByte() != 0;
        p.emis = new Color(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        int n = r.ReadInt32();
        p.pos = new Vector3[n]; p.nrm = new Vector3[n]; p.uv = new Vector2[n];
        for (int i = 0; i < n; i++) p.pos[i] = V3(r);
        for (int i = 0; i < n; i++) p.nrm[i] = V3(r);
        for (int i = 0; i < n; i++) p.uv[i] = new Vector2(r.ReadSingle(), r.ReadSingle());
        if (skinned)
        {
            p.joints = new int[n * 4]; p.weights = new float[n * 4];
            for (int i = 0; i < n * 4; i++) p.joints[i] = r.ReadInt32();
            for (int i = 0; i < n * 4; i++) p.weights[i] = r.ReadSingle();
        }
        int k = r.ReadInt32();
        p.idx = new int[k];
        for (int i = 0; i < k; i++) p.idx[i] = r.ReadInt32();
        return p;
    }

    private static Mesh MeshOf(string name, RawPrim p)
    {
        var m = new Mesh { name = name };
        if (p.pos.Length > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        m.vertices = p.pos; m.normals = p.nrm; m.uv = p.uv; m.triangles = p.idx;
        m.RecalculateBounds();
        return m;
    }

    // ------------------------------------------------------------------ loaders
    private static void LoadAnims(byte[] data)
    {
        string[] joints;
        ParseLibrary(data, "P4A1", Clips, out joints);
        Joints = joints;
    }

    /// <summary>Parses a baked clip library (P4A1 KayKit / P5A1 Universal Animation Library): joint names + 30 fps clips.</summary>
    public static void ParseLibrary(byte[] data, string magic, Dictionary<string, Clip> into, out string[] jointNames)
    {
        using (var r = new BinaryReader(new MemoryStream(data)))
        {
            Magic(r, magic);
            int J = r.ReadInt32();
            var Joints = new string[J];
            jointNames = Joints;
            for (int j = 0; j < J; j++) Joints[j] = Str(r);
            int C = r.ReadInt32();
            for (int c = 0; c < C; c++)
            {
                var clip = new Clip { name = Str(r), duration = r.ReadSingle(), frames = r.ReadInt32() };
                clip.loop = r.ReadByte() != 0;
                bool hasScale = r.ReadByte() != 0;
                clip.pos = new Vector3[clip.frames * J]; clip.rot = new Quaternion[clip.frames * J];
                if (hasScale) clip.scale = new Vector3[clip.frames * J];
                for (int f = 0; f < clip.frames; f++)
                {
                    for (int j = 0; j < J; j++) clip.pos[f * J + j] = V3(r);
                    for (int j = 0; j < J; j++)
                    {
                        float x = r.ReadInt16() / 32767f, y = r.ReadInt16() / 32767f, z = r.ReadInt16() / 32767f, w = r.ReadInt16() / 32767f;
                        float len = Mathf.Sqrt(x * x + y * y + z * z + w * w);
                        if (len < 1e-6f) { x = y = z = 0f; w = 1f; len = 1f; }
                        clip.rot[f * J + j] = new Quaternion(x / len, y / len, z / len, w / len);
                    }
                    if (hasScale) for (int j = 0; j < J; j++) clip.scale[f * J + j] = V3(r);
                }
                into[clip.name] = clip;
            }
        }
    }

    private static CharacterDef LoadCharacter(byte[] data)
    {
        var def = new CharacterDef();
        using (var r = new BinaryReader(new MemoryStream(data)))
        {
            Magic(r, "P4M1");
            def.texture = Str(r);
            int N = r.ReadInt32();
            def.nodes = new NodeDef[N];
            for (int i = 0; i < N; i++)
                def.nodes[i] = new NodeDef { name = Str(r), parent = r.ReadInt32(), t = V3(r), r = Q(r), s = V3(r) };
            int M = r.ReadInt32();
            var skinPrims = new List<RawPrim>();
            for (int m = 0; m < M; m++)
            {
                int node = r.ReadInt32();
                bool skinned = r.ReadByte() != 0;
                RawPrim p = ReadPrim(r, skinned);
                if (skinned) skinPrims.Add(p);
                else def.rigid.Add(new Part { node = node, skinned = false, glow = p.glow, emission = p.emis, mesh = MeshOf(def.nodes[node].name, p) });
            }
            int J = r.ReadInt32();
            def.jointNodes = new int[J]; def.bindPoses = new Matrix4x4[J];
            for (int j = 0; j < J; j++)
            {
                def.jointNodes[j] = r.ReadInt32();
                var mtx = new Matrix4x4();
                for (int k = 0; k < 16; k++) mtx[k] = r.ReadSingle();   // column-major, same order as the baker wrote
                def.bindPoses[j] = mtx;
            }
            def.skinMesh = MergeSkinned(skinPrims, def);
        }
        def.name = def.nodes.Length > 0 ? def.nodes[0].name : "character";
        return def;
    }

    /// <summary>All skinned parts become one mesh (one SkinnedMeshRenderer per character): textured submesh + optional glow submesh.</summary>
    private static Mesh MergeSkinned(List<RawPrim> prims, CharacterDef def)
    {
        var pos = new List<Vector3>(); var nrm = new List<Vector3>(); var uv = new List<Vector2>(); var bw = new List<BoneWeight>();
        var tex = new List<int>(); var glow = new List<int>();
        foreach (var p in prims)
        {
            int baseV = pos.Count;
            pos.AddRange(p.pos); nrm.AddRange(p.nrm); uv.AddRange(p.uv);
            for (int v = 0; v < p.pos.Length; v++)
            {
                // Four influences, already normalised by the baker; Unity wants them sorted by weight.
                var pairs = new List<KeyValuePair<int, float>>(4);
                for (int k = 0; k < 4; k++) pairs.Add(new KeyValuePair<int, float>(p.joints[v * 4 + k], p.weights[v * 4 + k]));
                pairs.Sort((a, b) => b.Value.CompareTo(a.Value));
                bw.Add(new BoneWeight
                {
                    boneIndex0 = pairs[0].Key, weight0 = pairs[0].Value, boneIndex1 = pairs[1].Key, weight1 = pairs[1].Value,
                    boneIndex2 = pairs[2].Key, weight2 = pairs[2].Value, boneIndex3 = pairs[3].Key, weight3 = pairs[3].Value
                });
            }
            var dst = p.glow ? glow : tex;
            for (int i = 0; i < p.idx.Length; i++) dst.Add(baseV + p.idx[i]);
            if (p.glow) { def.skinHasGlow = true; def.glowEmission = p.emis; }
        }
        var m = new Mesh { name = "skin" };
        if (pos.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        m.SetVertices(pos); m.SetNormals(nrm); m.SetUVs(0, uv);
        m.boneWeights = bw.ToArray();
        m.bindposes = def.bindPoses;
        m.subMeshCount = def.skinHasGlow ? 2 : 1;
        m.SetTriangles(tex, 0);
        if (def.skinHasGlow) m.SetTriangles(glow, 1);
        m.RecalculateBounds();
        float minY = float.MaxValue, maxY = float.MinValue;
        foreach (var p in pos) { minY = Mathf.Min(minY, p.y); maxY = Mathf.Max(maxY, p.y); }
        def.height = maxY - minY;
        return m;
    }

    private static void LoadWeapons(byte[] data)
    {
        using (var r = new BinaryReader(new MemoryStream(data)))
        {
            Magic(r, "P4W1");
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++)
            {
                var w = new WeaponDef { name = Str(r), texture = Str(r), t = V3(r), r = Q(r), s = V3(r) };
                int k = r.ReadInt32();
                for (int p = 0; p < k; p++) { RawPrim raw = ReadPrim(r, false); w.parts.Add(new Part { glow = raw.glow, emission = raw.emis, mesh = MeshOf(w.name, raw) }); }
                weapons[w.name] = w;
            }
        }
    }

    private static void LoadProps(byte[] data)
    {
        using (var r = new BinaryReader(new MemoryStream(data)))
        {
            Magic(r, "P4P1");
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++)
            {
                var p = new PropDef { name = Str(r), texture = Str(r) };
                int k = r.ReadInt32();
                p.min = V3(r); p.max = V3(r);
                for (int q = 0; q < k; q++) { RawPrim raw = ReadPrim(r, false); p.parts.Add(new Part { glow = raw.glow, emission = raw.emis, mesh = MeshOf(p.name, raw) }); }
                props[p.name] = p;
            }
        }
    }

    // ------------------------------------------------------------------ textures and materials
    public static Texture2D Texture(string name)
    {
        Texture2D t;
        if (textures.TryGetValue(name, out t) && t != null) return t;
        byte[] d = Bytes("tex_" + name);
        using (var r = new BinaryReader(new MemoryStream(d)))
        {
            Magic(r, "P4T1");
            int w = r.ReadInt32(), h = r.ReadInt32();
            byte[] px = r.ReadBytes(w * h * 3);
            t = new Texture2D(w, h, TextureFormat.RGB24, true) { name = "P4_" + name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, anisoLevel = 2 };
            // Level 0 only (LoadRawTextureData would expect the whole mip chain); Apply then builds the mipmaps.
            t.SetPixelData(px, 0);
            t.Apply(true, true);
        }
        textures[name] = t;
        return t;
    }

    /// <summary>Shared material for a KayKit texture with an optional colour tint and emission (biome identity).</summary>
    public static Material Mat(string texture, Color tint, float smooth = 0.22f, float metal = 0f, Color? emission = null)
    {
        string key = texture + "|" + ColorUtility.ToHtmlStringRGBA(tint) + "|" + smooth.ToString("F2") + "|" + metal.ToString("F2") + "|" + (emission.HasValue ? ColorUtility.ToHtmlStringRGBA(emission.Value) : "-");
        Material m;
        if (materials.TryGetValue(key, out m) && m != null) return m;
        m = new Material(Shader.Find("Standard")) { name = "P4_" + texture, color = tint, mainTexture = Texture(texture) };
        m.SetFloat("_Glossiness", smooth);
        m.SetFloat("_Metallic", metal);
        if (emission.HasValue)
        {
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", emission.Value);
            m.SetTexture("_EmissionMap", m.mainTexture);
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        }
        m.enableInstancing = true;
        materials[key] = m;
        return m;
    }

    /// <summary>Untextured emissive material (skeleton eyes, rune glows).</summary>
    public static Material GlowMat(Color color, float intensity)
    {
        string key = "glow|" + ColorUtility.ToHtmlStringRGBA(color) + "|" + intensity.ToString("F2");
        Material m;
        if (materials.TryGetValue(key, out m) && m != null) return m;
        m = new Material(Shader.Find("Standard")) { name = "P4_Glow", color = color * 0.4f };
        m.EnableKeyword("_EMISSION");
        m.SetColor("_EmissionColor", color * intensity);
        m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        materials[key] = m;
        return m;
    }

    // ------------------------------------------------------------------ instantiation
    public class Look
    {
        public Color tint = Color.white;
        public float smooth = 0.22f, metal = 0.05f;
        public Color? emission;
        public Color eyeGlow = new Color(1f, .85f, .2f);
        public float eyeIntensity = 2.2f;
    }

    /// <summary>
    /// Instantiates a rigged character under parent, scaled so its rest height is targetHeight metres, facing +Z.
    /// Returns the RogueliteRig that animates it (null when assets are unavailable).
    /// </summary>
    public static RogueliteRig SpawnCharacter(string name, Transform parent, float targetHeight, Look look)
    {
        if (!Ensure()) return null;
        CharacterDef def;
        if (!characters.TryGetValue(name, out def)) return null;
        if (look == null) look = new Look();

        var root = new GameObject("Rig_" + name).transform;
        root.SetParent(parent, false);
        float scale = def.height > 0.01f ? targetHeight / def.height : 1f;
        root.localScale = Vector3.one * scale;

        var nodes = new Transform[def.nodes.Length];
        for (int i = 0; i < def.nodes.Length; i++)
        {
            NodeDef n = def.nodes[i];
            var t = new GameObject(n.name).transform;
            t.SetParent(n.parent >= 0 ? nodes[n.parent] : root, false);
            t.localPosition = n.t; t.localRotation = n.r; t.localScale = n.s;
            nodes[i] = t;
        }
        Material body = Mat(def.texture, look.tint, look.smooth, look.metal, look.emission);
        Material eyes = GlowMat(look.eyeGlow, look.eyeIntensity);

        // Skinned body: one renderer.
        var skinGo = new GameObject("Body");
        skinGo.transform.SetParent(root, false);
        var smr = skinGo.AddComponent<SkinnedMeshRenderer>();
        smr.sharedMesh = def.skinMesh;
        var bones = new Transform[def.jointNodes.Length];
        for (int j = 0; j < bones.Length; j++) bones[j] = nodes[def.jointNodes[j]];
        smr.bones = bones;
        smr.rootBone = FindIn(nodes, "hips") ?? nodes[0];
        smr.sharedMaterials = def.skinHasGlow ? new[] { body, eyes } : new[] { body };
        smr.updateWhenOffscreen = false;
        smr.localBounds = new Bounds(Vector3.up * 0.0f, Vector3.one * 2.5f);   // generous: covers attacks and death poses

        // Rigid accessories (helmet, cape, hat) follow their bone.
        foreach (Part p in def.rigid)
        {
            var go = new GameObject(p.mesh.name);
            go.transform.SetParent(nodes[p.node], false);
            go.AddComponent<MeshFilter>().sharedMesh = p.mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = p.glow ? eyes : body;
        }

        var rig = root.gameObject.AddComponent<RogueliteRig>();
        rig.Bind(nodes, Joints, scale);
        rig.body = smr;
        rig.bodyMaterial = body;
        return rig;
    }

    private static Transform FindIn(Transform[] nodes, string name)
    {
        for (int i = 0; i < nodes.Length; i++) if (nodes[i].name == name) return nodes[i];
        return null;
    }

    /// <summary>Attaches a weapon model to a hand slot. Returns its root (null if unknown).</summary>
    public static Transform AttachWeapon(string name, Transform slot, Color tint, Color? emission = null)
    {
        WeaponDef w;
        if (!Ensure() || slot == null || !weapons.TryGetValue(name, out w)) return null;
        var root = new GameObject("Weapon_" + name).transform;
        root.SetParent(slot, false);
        root.localPosition = w.t; root.localRotation = w.r; root.localScale = w.s;
        Material m = Mat(w.texture, tint, 0.35f, 0.25f, emission);
        foreach (Part p in w.parts)
        {
            var go = new GameObject("Mesh");
            go.transform.SetParent(root, false);
            go.AddComponent<MeshFilter>().sharedMesh = p.mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = p.glow ? GlowMat(emission ?? Color.white, 2f) : m;
        }
        return root;
    }

    public static bool HasProp(string name) { return Ensure() && props.ContainsKey(name); }
    public static Vector3 PropSize(string name) { PropDef p; return Ensure() && props.TryGetValue(name, out p) ? p.Size : Vector3.one; }

    /// <summary>
    /// Places a decorative prop (no collider: decoration never changes gameplay space). Position is the prop's ground centre.
    /// </summary>
    public static Transform PlaceProp(string name, Transform parent, Vector3 position, float yaw, float scale, Color tint, Color? emission = null, bool shadows = true)
    {
        PropDef p;
        if (!Ensure() || !props.TryGetValue(name, out p)) return null;
        var root = new GameObject("Prop_" + name).transform;
        root.SetParent(parent, false);
        root.position = position;
        root.rotation = Quaternion.Euler(0f, yaw, 0f);
        root.localScale = Vector3.one * scale;
        Material m = Mat(p.texture, tint, 0.12f, 0f, emission);
        Vector3 centre = (p.min + p.max) * 0.5f;
        foreach (Part part in p.parts)
        {
            var go = new GameObject("Mesh");
            go.transform.SetParent(root, false);
            go.transform.localPosition = new Vector3(-centre.x, -p.min.y, -centre.z);
            go.AddComponent<MeshFilter>().sharedMesh = part.mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = part.glow ? GlowMat(emission ?? new Color(1f, .7f, .3f), 2.2f) : m;
            mr.shadowCastingMode = shadows ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        return root;
    }
}
