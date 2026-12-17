using System.Collections.Generic;
using UnityEngine;

/// <summary>Meshes created for the current world (destroyed on every rebuild) and long-lived cached assets.</summary>
public static class RogueliteVisualCache
{
    private static readonly List<Mesh> worldMeshes = new List<Mesh>();
    private static readonly Dictionary<string, List<KeyValuePair<Material, Mesh>>> models = new Dictionary<string, List<KeyValuePair<Material, Mesh>>>();

    public static void TrackMesh(Mesh m) { if (m != null) worldMeshes.Add(m); }

    /// <summary>Called by RogueliteWorldBuilder.Clear(): frees per-world meshes (cached models are kept).</summary>
    public static void ReleaseWorld()
    {
        for (int i = 0; i < worldMeshes.Count; i++) if (worldMeshes[i] != null && !IsCached(worldMeshes[i])) Object.Destroy(worldMeshes[i]);
        worldMeshes.Clear();
    }

    private static bool IsCached(Mesh m)
    {
        foreach (var list in models.Values) foreach (var kv in list) if (kv.Value == m) return true;
        return false;
    }

    /// <summary>Bakes a model once (per key) and returns its (material, mesh) pairs; later calls reuse the same meshes.</summary>
    public static List<KeyValuePair<Material, Mesh>> Model(string key, System.Action<RogueliteModelBuilder> build)
    {
        List<KeyValuePair<Material, Mesh>> list;
        if (models.TryGetValue(key, out list)) return list;
        var b = new RogueliteModelBuilder();
        build(b);
        var holder = new GameObject("__bake");
        var renderers = b.Build(holder.transform, key, true);
        list = new List<KeyValuePair<Material, Mesh>>();
        foreach (var r in renderers)
        {
            Mesh mesh = r.GetComponent<MeshFilter>().sharedMesh;
            worldMeshes.Remove(mesh);   // cached: survives world rebuilds
            list.Add(new KeyValuePair<Material, Mesh>(r.sharedMaterial, mesh));
        }
        Object.Destroy(holder);
        models[key] = list;
        return list;
    }

    /// <summary>Adds renderers for a cached model under parent (one child per material).</summary>
    public static Transform Place(List<KeyValuePair<Material, Mesh>> model, Transform parent, string name, Vector3 localPos, Quaternion localRot, bool castShadows = true)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localRotation = localRot;
        for (int i = 0; i < model.Count; i++)
        {
            var child = new GameObject(name + "_" + i);
            child.transform.SetParent(go.transform, false);
            child.AddComponent<MeshFilter>().sharedMesh = model[i].Value;
            var r = child.AddComponent<MeshRenderer>();
            r.sharedMaterial = model[i].Key;
            r.shadowCastingMode = castShadows ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        return go.transform;
    }
}

/// <summary>
/// Art direction per biome: materials (procedural textures + Standard shader), lighting, fog, sky and colour grading.
/// Materials are created once per biome and cached for the session (6 biomes + hub, ~15 materials each).
/// </summary>
public class RogueliteLook
{
    public string biome;
    // materials
    public Material floor, floorAlt, wall, wallDark, trim, accent, glow, glowSoft, metal, dark, wood, cloth, foliage, grass, liquid, crystal, gold, bone, rune;
    // enemy materials
    public Material enemyBody, enemySkin, enemyArmor, enemyGlow;
    // lighting
    public Color sunColor = Color.white; public float sunIntensity = 1.2f; public Vector3 sunEuler = new Vector3(48, -32, 0);
    public Color ambientSky, ambientEquator, ambientGround;
    public Color fogColor; public float fogDensity = 0.012f;
    public Color skyZenith, skyHorizon, skyGround;
    // grading
    public Color gradeTint = Color.white, gradeLift = Color.black; public float saturation = 1.1f, contrast = 1.08f, bloom = 0.8f, bloomThreshold = 0.75f, vignette = 0.45f, exposure = 1.0f;
    public bool hasCeiling, openSky;
    public Color glowColor;
    public string floorKind = "flagstone", wallKind = "stoneblocks";

    private static readonly Dictionary<string, RogueliteLook> cache = new Dictionary<string, RogueliteLook>();

    // ------------------------------------------------------------------ material helpers
    public static Material Std(string name, Color color, string texKind, float tiling, float smooth, float metal = 0f, Color? emission = null, float bump = 1f)
    {
        Shader s = Shader.Find("Standard");
        var m = new Material(s) { name = name, color = color };
        if (!string.IsNullOrEmpty(texKind))
        {
            m.mainTexture = RogueliteProcTextures.Albedo(texKind);
            m.mainTextureScale = new Vector2(tiling, tiling);
            m.SetTexture("_BumpMap", RogueliteProcTextures.Normal(texKind));
            m.SetFloat("_BumpScale", bump);
            m.EnableKeyword("_NORMALMAP");
        }
        m.SetFloat("_Glossiness", smooth);
        m.SetFloat("_Metallic", metal);
        if (emission.HasValue)
        {
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", emission.Value);
            if (!string.IsNullOrEmpty(texKind)) m.SetTexture("_EmissionMap", m.mainTexture);
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        }
        m.enableInstancing = true;
        return m;
    }

    public static Material Cutout(string name, Color color, Texture2D tex)
    {
        var m = new Material(Shader.Find("Standard")) { name = name, color = color, mainTexture = tex };
        m.SetFloat("_Mode", 1f);
        m.SetOverrideTag("RenderType", "TransparentCutout");
        m.SetFloat("_Cutoff", 0.5f);
        m.EnableKeyword("_ALPHATEST_ON");
        m.renderQueue = 2450;
        m.SetFloat("_Glossiness", 0.15f);
        m.SetInt("_Cull", 0);
        m.enableInstancing = true;
        return m;
    }

    public static Material Particle(bool additive, Color tint)
    {
        Shader s = Shader.Find("Roguelite/Particle");
        if (s == null) s = Shader.Find("Sprites/Default");
        var m = new Material(s) { name = additive ? "ParticleAdd" : "ParticleAlpha" };
        m.mainTexture = RogueliteProcTextures.SoftDot();
        if (m.HasProperty("_Tint")) m.SetColor("_Tint", tint);
        if (m.HasProperty("_SrcBlend"))
        {
            m.SetFloat("_SrcBlend", additive ? (float)UnityEngine.Rendering.BlendMode.One : (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", additive ? (float)UnityEngine.Rendering.BlendMode.One : (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        }
        return m;
    }

    private static Material particleAdd, particleAlpha;
    public static Material ParticleAdditive { get { if (particleAdd == null) particleAdd = Particle(true, Color.white); return particleAdd; } }
    public static Material ParticleAlphaBlend { get { if (particleAlpha == null) particleAlpha = Particle(false, Color.white); return particleAlpha; } }

    // ------------------------------------------------------------------ biome profiles
    public static RogueliteLook For(string biome)
    {
        RogueliteLook l;
        if (cache.TryGetValue(biome, out l)) return l;
        l = new RogueliteLook { biome = biome };
        switch (biome)
        {
            case "Hub": l.SetupHub(); break;
            case "InfernalArena": l.SetupInfernal(); break;
            case "EnchantedForest": l.SetupForest(); break;
            case "ForgottenDungeon": l.SetupDungeon(); break;
            case "SkyboundKingdom": l.SetupSky(); break;
            case "FrozenWasteland": l.SetupFrozen(); break;
            default: l.SetupLostKingdom(); break;
        }
        l.CommonMaterials();
        cache[biome] = l;
        return l;
    }

    private void CommonMaterials()
    {
        if (metal == null) metal = Std(biome + "_Metal", new Color(.55f, .56f, .6f), "metal", 1f, .7f, .85f);
        if (dark == null) dark = Std(biome + "_Dark", new Color(.09f, .085f, .09f), "metal", 1f, .35f, .3f);
        if (wood == null) wood = Std(biome + "_Wood", new Color(.55f, .4f, .3f), "planks", .5f, .2f);
        if (cloth == null) cloth = Std(biome + "_Cloth", new Color(.45f, .1f, .1f), "cloth", 1f, .1f);
        if (gold == null) gold = Std(biome + "_Gold", new Color(1f, .78f, .35f), "metal", 1f, .8f, 1f, new Color(.15f, .1f, .02f));
        if (bone == null) bone = Std(biome + "_Bone", new Color(.85f, .82f, .72f), "marble", 1f, .3f);
        if (glowSoft == null) glowSoft = Std(biome + "_GlowSoft", glowColor, null, 1f, .5f, 0f, glowColor * 0.8f);
        if (rune == null) rune = Std(biome + "_Rune", new Color(.25f, .25f, .25f), "runes", 1f, .3f, 0f, glowColor * 1.4f);
        if (crystal == null) crystal = Std(biome + "_Crystal", glowColor, "ice", 1f, .95f, .1f, glowColor * 1.6f);
        if (foliage == null) foliage = Cutout(biome + "_Leaf", new Color(.45f, .65f, .35f), RogueliteProcTextures.FoliageCard(false));
        if (grass == null) grass = Cutout(biome + "_Grass", new Color(.5f, .7f, .35f), RogueliteProcTextures.FoliageCard(true));
        if (enemyGlow == null) enemyGlow = Std(biome + "_EnemyGlow", new Color(1f, .25f, .1f), null, 1f, .6f, 0f, new Color(2f, .4f, .1f));
    }

    private void SetupHub()
    {
        glowColor = new Color(.45f, .8f, 1f);
        floor = Std("Hub_Floor", new Color(.62f, .6f, .58f), "flagstone", .3f, .35f);
        floorAlt = Std("Hub_Mosaic", new Color(.55f, .5f, .62f), "marble", .4f, .55f);
        wall = Std("Hub_Wall", new Color(.58f, .56f, .52f), "stoneblocks", .35f, .2f);
        wallDark = Std("Hub_WallDark", new Color(.3f, .3f, .32f), "stoneblocks", .35f, .2f);
        trim = Std("Hub_Trim", new Color(.78f, .74f, .66f), "marble", .5f, .45f);
        accent = Std("Hub_Bronze", new Color(.72f, .5f, .26f), "metal", 1f, .7f, .9f);
        glow = Std("Hub_Glow", glowColor, null, 1f, .5f, 0f, glowColor * 2.2f);
        liquid = Std("Hub_Water", new Color(.2f, .45f, .6f), "ice", .5f, .95f, 0f, new Color(.05f, .15f, .25f));
        sunColor = new Color(1f, .82f, .62f); sunIntensity = 1.05f; sunEuler = new Vector3(38, -40, 0);
        ambientSky = new Color(.32f, .38f, .55f); ambientEquator = new Color(.25f, .24f, .28f); ambientGround = new Color(.1f, .09f, .09f);
        fogColor = new Color(.13f, .14f, .2f); fogDensity = .012f;
        skyZenith = new Color(.05f, .07f, .16f); skyHorizon = new Color(.45f, .32f, .38f); skyGround = new Color(.06f, .06f, .08f);
        gradeTint = new Color(1f, .98f, .96f); gradeLift = new Color(.03f, .03f, .07f); saturation = 1.12f; contrast = 1.1f; bloom = .9f; bloomThreshold = .72f; vignette = .5f;
        enemyBody = Std("Hub_EnemyBody", new Color(.4f, .4f, .4f), "stoneblocks", 1f, .2f);
    }

    private void SetupLostKingdom()
    {
        glowColor = new Color(1f, .7f, .25f);
        floorKind = "cobbles"; wallKind = "stoneblocks";
        floor = Std("LK_Floor", new Color(.55f, .55f, .45f), "cobbles", .35f, .25f);
        floorAlt = Std("LK_Moss", new Color(.32f, .45f, .22f), "moss", .25f, .1f);
        wall = Std("LK_Wall", new Color(.6f, .58f, .48f), "stoneblocks", .3f, .15f);
        wallDark = Std("LK_WallMossy", new Color(.38f, .45f, .3f), "stoneblocks", .3f, .1f);
        trim = Std("LK_Trim", new Color(.72f, .66f, .5f), "flagstone", .5f, .25f);
        accent = Std("LK_Gold", new Color(.95f, .72f, .3f), "metal", 1f, .75f, .9f);
        glow = Std("LK_Glow", glowColor, null, 1f, .5f, 0f, glowColor * 2.4f);
        liquid = Std("LK_Water", new Color(.25f, .5f, .45f), "ice", .4f, .95f, 0f, new Color(.04f, .12f, .1f));
        enemyBody = Std("LK_GolemStone", new Color(.52f, .5f, .42f), "stoneblocks", 1f, .15f);
        enemySkin = Std("LK_GolemMoss", new Color(.3f, .48f, .22f), "moss", 1f, .1f);
        enemyArmor = accent;
        sunColor = new Color(1f, .88f, .66f); sunIntensity = 1.15f; sunEuler = new Vector3(48, -25, 0);
        ambientSky = new Color(.42f, .5f, .42f); ambientEquator = new Color(.3f, .32f, .24f); ambientGround = new Color(.1f, .1f, .06f);
        fogColor = new Color(.2f, .27f, .22f); fogDensity = .022f;   // P4: deeper, cooler jungle haze
        skyZenith = new Color(.2f, .35f, .4f); skyHorizon = new Color(.55f, .62f, .45f); skyGround = new Color(.1f, .12f, .08f);
        gradeTint = new Color(1f, .98f, .95f); gradeLift = new Color(.02f, .04f, .03f); saturation = 1.04f; contrast = 1.12f; bloom = .65f; bloomThreshold = .82f; vignette = .5f;   // P4: less yellow, more depth
    }

    private void SetupInfernal()
    {
        glowColor = new Color(1f, .35f, .08f);
        floorKind = "basalt"; wallKind = "basalt";
        floor = Std("IA_Floor", new Color(.3f, .24f, .22f), "basalt", .35f, .3f);
        floorAlt = Std("IA_Obsidian", new Color(.12f, .1f, .12f), "basalt", .5f, .8f, .2f);
        wall = Std("IA_Wall", new Color(.28f, .2f, .18f), "basalt", .3f, .2f);
        wallDark = Std("IA_WallDark", new Color(.15f, .1f, .1f), "basalt", .3f, .25f);
        trim = Std("IA_Iron", new Color(.25f, .22f, .22f), "metal", 1f, .55f, .8f);
        accent = Std("IA_Brass", new Color(.75f, .42f, .2f), "metal", 1f, .7f, .9f);
        glow = Std("IA_Glow", glowColor, null, 1f, .5f, 0f, glowColor * 3f);
        liquid = Std("IA_Lava", new Color(1f, .45f, .1f), "lava", .25f, .2f, 0f, new Color(2.2f, .75f, .15f), 0.6f);
        enemyBody = Std("IA_DemonSkin", new Color(.35f, .08f, .06f), "basalt", 1f, .35f);
        enemySkin = Std("IA_DemonDark", new Color(.12f, .06f, .06f), "basalt", 1f, .4f);
        enemyArmor = trim;
        cloth = Std("IA_Banner", new Color(.55f, .06f, .05f), "cloth", 1f, .1f);
        sunColor = new Color(1f, .55f, .3f); sunIntensity = .95f; sunEuler = new Vector3(35, 20, 0);
        ambientSky = new Color(.35f, .15f, .1f); ambientEquator = new Color(.28f, .1f, .06f); ambientGround = new Color(.25f, .07f, .02f);
        fogColor = new Color(.22f, .07f, .04f); fogDensity = .022f;
        skyZenith = new Color(.08f, .02f, .02f); skyHorizon = new Color(.55f, .15f, .05f); skyGround = new Color(.1f, .03f, .02f);
        gradeTint = new Color(1f, .93f, .88f); gradeLift = new Color(.07f, .02f, .01f); saturation = 1.15f; contrast = 1.15f; bloom = 1.1f; bloomThreshold = .7f; vignette = .55f;
    }

    private void SetupForest()
    {
        glowColor = new Color(.35f, 1f, .85f);
        floorKind = "moss"; wallKind = "bark";
        floor = Std("EF_Floor", new Color(.28f, .4f, .22f), "moss", .3f, .1f);
        floorAlt = Std("EF_Path", new Color(.45f, .38f, .28f), "cobbles", .4f, .15f);
        wall = Std("EF_Bark", new Color(.4f, .32f, .25f), "bark", .5f, .1f);
        wallDark = Std("EF_Stone", new Color(.35f, .42f, .38f), "stoneblocks", .3f, .15f);
        trim = Std("EF_Root", new Color(.3f, .24f, .18f), "bark", .8f, .1f);
        accent = Std("EF_Silver", new Color(.7f, .8f, .85f), "metal", 1f, .7f, .8f);
        glow = Std("EF_Glow", glowColor, null, 1f, .5f, 0f, glowColor * 2.4f);
        liquid = Std("EF_Pool", new Color(.15f, .4f, .4f), "ice", .4f, .95f, 0f, new Color(.03f, .15f, .14f));
        foliage = Cutout("EF_Leaf", new Color(.35f, .6f, .38f), RogueliteProcTextures.FoliageCard(false));
        enemyBody = Std("EF_TreantBark", new Color(.42f, .32f, .24f), "bark", 1.5f, .1f);
        enemySkin = Std("EF_TreantLeaf", new Color(.3f, .55f, .3f), "leaves", 1f, .1f);
        enemyArmor = wallDark;
        sunColor = new Color(.8f, 1f, .85f); sunIntensity = .85f; sunEuler = new Vector3(60, 30, 0);
        ambientSky = new Color(.2f, .4f, .42f); ambientEquator = new Color(.15f, .3f, .25f); ambientGround = new Color(.05f, .1f, .07f);
        fogColor = new Color(.08f, .2f, .2f); fogDensity = .028f;
        skyZenith = new Color(.03f, .1f, .14f); skyHorizon = new Color(.2f, .45f, .4f); skyGround = new Color(.03f, .07f, .06f);
        gradeTint = new Color(.94f, 1f, .98f); gradeLift = new Color(0f, .05f, .06f); saturation = 1.2f; contrast = 1.1f; bloom = 1.0f; bloomThreshold = .7f; vignette = .5f;
    }

    private void SetupDungeon()
    {
        glowColor = new Color(1f, .55f, .2f);
        floorKind = "flagstone"; wallKind = "darkbricks"; hasCeiling = true;
        floor = Std("FD_Floor", new Color(.38f, .37f, .36f), "flagstone", .4f, .3f);
        floorAlt = Std("FD_Grate", new Color(.2f, .2f, .2f), "metal", 1f, .5f, .7f);
        wall = Std("FD_Wall", new Color(.4f, .38f, .36f), "darkbricks", .4f, .2f);
        wallDark = Std("FD_WallDark", new Color(.22f, .21f, .21f), "darkbricks", .4f, .2f);
        trim = Std("FD_Trim", new Color(.45f, .43f, .4f), "stoneblocks", .5f, .2f);
        accent = Std("FD_Rust", new Color(.45f, .28f, .18f), "metal", 1f, .4f, .6f);
        glow = Std("FD_Glow", glowColor, null, 1f, .5f, 0f, glowColor * 2.8f);
        liquid = Std("FD_Sludge", new Color(.18f, .22f, .12f), "moss", .4f, .9f);
        enemyBody = bone = Std("FD_Bone", new Color(.82f, .78f, .66f), "marble", 1.5f, .3f);
        enemySkin = Std("FD_Rags", new Color(.25f, .22f, .2f), "cloth", 1f, .05f);
        enemyArmor = accent;
        sunColor = new Color(.55f, .6f, .8f); sunIntensity = .35f; sunEuler = new Vector3(70, -30, 0);
        ambientSky = new Color(.13f, .12f, .17f); ambientEquator = new Color(.1f, .085f, .09f); ambientGround = new Color(.045f, .035f, .035f);
        fogColor = new Color(.03f, .03f, .04f); fogDensity = .045f;
        skyZenith = skyHorizon = skyGround = new Color(.02f, .02f, .025f);
        gradeTint = new Color(1f, .96f, .9f); gradeLift = new Color(.02f, .02f, .04f); saturation = 1.0f; contrast = 1.18f; bloom = .9f; bloomThreshold = .7f; vignette = .6f; exposure = 1.25f;
    }

    private void SetupSky()
    {
        glowColor = new Color(1f, .9f, .55f);
        floorKind = "marble"; wallKind = "marble"; openSky = true;
        floor = Std("SK_Floor", new Color(.82f, .8f, .76f), "marble", .35f, .55f);
        floorAlt = Std("SK_Grass", new Color(.45f, .65f, .35f), "moss", .3f, .1f);
        wall = Std("SK_Marble", new Color(.85f, .83f, .8f), "marble", .4f, .5f);
        wallDark = Std("SK_Rock", new Color(.5f, .47f, .45f), "stoneblocks", .3f, .15f);
        trim = Std("SK_Trim", new Color(.9f, .88f, .82f), "marble", .6f, .6f);
        accent = Std("SK_Gold", new Color(1f, .82f, .4f), "metal", 1f, .8f, 1f);
        glow = Std("SK_Glow", glowColor, null, 1f, .5f, 0f, glowColor * 2.2f);
        liquid = Std("SK_Waterfall", new Color(.75f, .88f, 1f), "ice", .35f, .9f, 0f, new Color(.25f, .35f, .45f));
        enemyBody = Std("SK_SentinelStone", new Color(.85f, .84f, .8f), "marble", 1f, .6f);
        enemySkin = accent;
        enemyArmor = accent;
        sunColor = new Color(1f, .95f, .85f); sunIntensity = 1.35f; sunEuler = new Vector3(42, 60, 0);
        ambientSky = new Color(.55f, .65f, .85f); ambientEquator = new Color(.45f, .48f, .55f); ambientGround = new Color(.2f, .2f, .22f);
        fogColor = new Color(.62f, .72f, .86f); fogDensity = .007f;
        skyZenith = new Color(.22f, .42f, .78f); skyHorizon = new Color(.85f, .88f, .92f); skyGround = new Color(.55f, .65f, .8f);
        gradeTint = new Color(1f, .99f, .97f); gradeLift = new Color(.02f, .025f, .05f); saturation = 1.15f; contrast = 1.14f; bloom = .55f; bloomThreshold = .9f; vignette = .35f; exposure = .8f;   // P4: no wash-out
    }

    private void SetupFrozen()
    {
        glowColor = new Color(.45f, .85f, 1f);
        floorKind = "snow"; wallKind = "ice";
        floor = Std("FW_Snow", new Color(.85f, .9f, .95f), "snow", .3f, .25f);
        floorAlt = Std("FW_IceFloor", new Color(.55f, .75f, .9f), "ice", .3f, .9f);
        wall = Std("FW_IceWall", new Color(.55f, .72f, .85f), "ice", .3f, .85f, 0f, new Color(.02f, .06f, .1f));
        wallDark = Std("FW_Rock", new Color(.32f, .36f, .42f), "stoneblocks", .3f, .2f);
        trim = Std("FW_FrostStone", new Color(.7f, .78f, .85f), "flagstone", .4f, .4f);
        accent = Std("FW_Steel", new Color(.6f, .66f, .75f), "metal", 1f, .8f, .9f);
        glow = Std("FW_Glow", glowColor, null, 1f, .5f, 0f, glowColor * 2.2f);
        liquid = Std("FW_FrozenLake", new Color(.4f, .62f, .78f), "ice", .25f, .95f, .05f);
        enemyBody = Std("FW_WraithRobe", new Color(.25f, .32f, .45f), "cloth", 1f, .1f);
        enemySkin = Std("FW_WraithIce", new Color(.6f, .85f, 1f), "ice", 1f, .9f, 0f, new Color(.2f, .45f, .6f));
        enemyArmor = accent;
        sunColor = new Color(.82f, .9f, 1f); sunIntensity = 1.0f; sunEuler = new Vector3(25, -60, 0);
        ambientSky = new Color(.45f, .55f, .7f); ambientEquator = new Color(.38f, .45f, .55f); ambientGround = new Color(.3f, .35f, .42f);
        fogColor = new Color(.55f, .65f, .76f); fogDensity = .03f;
        skyZenith = new Color(.3f, .4f, .55f); skyHorizon = new Color(.7f, .78f, .86f); skyGround = new Color(.6f, .68f, .76f);
        gradeTint = new Color(.95f, .98f, 1.04f); gradeLift = new Color(.03f, .05f, .08f); saturation = .95f; contrast = 1.13f; bloom = .7f; bloomThreshold = .84f; vignette = .42f; exposure = .86f;
    }
}
