using UnityEngine;

/// <summary>
/// The Expedition Hub sanctuary (original procedural geometry): a ruined circular temple around an ancient crystal on a dais,
/// a colonnade with broken sections, six realm portals with swirling veils, banners of the six realms, a fallen statue,
/// braziers and a mosaic floor. Gameplay objects (portal colliders + HubPortal, walls, player) are created by RogueliteWorldBuilder.
/// </summary>
public static class RogueliteHubKit
{
    private static float H(int a, int b, int c = 0) { return RogueliteModelBuilder.Hash(a, b, c); }
    private static Matrix4x4 M(float x, float y, float z) { return Matrix4x4.Translate(new Vector3(x, y, z)); }
    private static Matrix4x4 M(float x, float y, float z, float ex, float ey, float ez) { return Matrix4x4.TRS(new Vector3(x, y, z), Quaternion.Euler(ex, ey, ez), Vector3.one); }
    private static readonly Material[] bannerMats = new Material[6];

    public static void Build(Transform root, RogueliteLook look)
    {
        var b = new RogueliteModelBuilder { uvScale = 0.4f };
        // Mosaic floor: outer flagstones, inner marble rings, central dais with steps.
        b.Floor(look.floor, new Vector3(0, 0.003f, 0), 28f, 28f);
        b.Cylinder(look.floorAlt, M(0, 0, 0), 11.5f, 11.5f, 0f, 0.01f, 48, true, false);
        b.Cylinder(look.trim, M(0, 0, 0), 9.2f, 9.2f, 0f, 0.016f, 48, true, false);
        b.Cylinder(look.floorAlt, M(0, 0, 0), 8.8f, 8.8f, 0f, 0.02f, 48, true, false);
        for (int k = 0; k < 12; k++) b.Box(look.accent, M(Mathf.Cos(k * Mathf.PI / 6) * 10.35f, 0.012f, Mathf.Sin(k * Mathf.PI / 6) * 10.35f, 0, -k * 30, 0), new Vector3(0.12f, 0.02f, 2.2f), 0f);   // bronze inlay spokes
        // Dais (solid steps; colliders are added by the builder as one cylinder-approximating box set)
        b.Cylinder(look.trim, M(0, 0, 0), 3.0f, 3.0f, 0f, 0.3f, 24, true, false);
        b.Cylinder(look.wall, M(0, 0.3f, 0), 2.3f, 2.3f, 0f, 0.3f, 24, true, false);
        b.Cylinder(look.trim, M(0, 0.6f, 0), 1.6f, 1.45f, 0f, 0.35f, 16, true, false);
        // Ancient crystal cradle: four curved bronze claws
        for (int k = 0; k < 4; k++) b.Horn(look.accent, M(Mathf.Cos(k * Mathf.PI / 2 + 0.4f) * 1.1f, 0.9f, Mathf.Sin(k * Mathf.PI / 2 + 0.4f) * 1.1f, 0, -(k * 90 + 23), 18), 0.12f, 1.8f, -55f, 6, 6);
        // Colonnade ring (radius 12.2) with gaps at the portal arc and a few broken columns.
        for (int k = 0; k < 20; k++)
        {
            float a = k * Mathf.PI * 2 / 20;
            float deg = a * Mathf.Rad2Deg;
            if (deg > 25 && deg < 155) continue;            // portals stand there
            Vector3 p = new Vector3(Mathf.Cos(a) * 12.4f, 0, Mathf.Sin(a) * 12.4f);
            bool broken = H(k, 3) > 0.7f;
            float hgt = broken ? 1.4f + H(k, 4) * 1.6f : 5.2f;
            Column(b, look, p, hgt, 0.38f, !broken);
            if (broken) { b.Box(look.wall, M(p.x * 0.9f + (H(k, 5) - .5f), 0.25f, p.z * 0.9f, 0, H(k, 6) * 90, 85), new Vector3(0.7f, 1.6f, 0.7f), 0.1f); }
        }
        // Architrave arcs over the southern colonnade
        for (int k = 0; k < 20; k++)
        {
            float a0 = k * Mathf.PI * 2 / 20, a1 = (k + 1) * Mathf.PI * 2 / 20;
            float d0 = a0 * Mathf.Rad2Deg, d1 = a1 * Mathf.Rad2Deg;
            if (d1 > 25 && d0 < 155) continue;
            if (H(k, 3) > 0.7f || H((k + 1) % 20, 3) > 0.7f) continue;
            Vector3 p0 = new Vector3(Mathf.Cos(a0), 0, Mathf.Sin(a0)) * 12.4f, p1 = new Vector3(Mathf.Cos(a1), 0, Mathf.Sin(a1)) * 12.4f;
            Vector3 mid = (p0 + p1) * 0.5f;
            b.Box(look.trim, Matrix4x4.TRS(mid + Vector3.up * 5.45f, Quaternion.LookRotation(p1 - p0), Vector3.one), new Vector3(1.0f, 0.5f, (p1 - p0).magnitude + 0.9f), 0.06f);
        }
        // Outer wall (behind the colonnade) with buttresses, at the wall colliders.
        for (int s = 0; s < 4; s++)
        {
            Quaternion r = Quaternion.Euler(0, s * 90, 0);
            for (int k = 0; k < 7; k++)
            {
                Vector3 p = r * new Vector3(-12f + k * 4f, 0, 14.25f);
                b.Box(look.wall, Matrix4x4.TRS(p + Vector3.up * 2.2f, r, Vector3.one), new Vector3(4.05f, 4.4f, 0.6f), 0.05f);
                b.Box(look.wallDark, Matrix4x4.TRS(r * new Vector3(-12f + k * 4f + 2f, 0, 13.85f) + Vector3.up * 2.4f, r, Vector3.one), new Vector3(0.7f, 4.8f, 0.6f), 0.08f);
            }
            b.Box(look.trim, Matrix4x4.TRS(r * new Vector3(0, 4.45f, 14.25f), r, Vector3.one), new Vector3(28.6f, 0.3f, 0.9f), 0.06f);
        }
        // Fallen statue (environmental storytelling): a toppled warden lies across the south-west.
        b.Box(look.trim, M(-6.5f, 0.35f, -8.5f), new Vector3(1.6f, 0.7f, 1.6f), 0.08f);
        b.Box(look.wall, M(-4.6f, 0.45f, -9.3f, 0, 70, 90), new Vector3(0.9f, 2.2f, 0.65f), 0.12f);
        b.Sphere(look.wall, M(-3.2f, 0.4f, -9.9f), 0.42f, 5, 8);
        b.Box(look.wall, M(-6.3f, 1.2f, -8.4f), new Vector3(0.85f, 0.9f, 0.6f), 0.1f);   // legs still on the plinth
        // Six realm banners along the south wall + braziers
        for (int k = 0; k < 6; k++)
        {
            Color c, g2, glow;
            RogueliteWorldBuilder.BiomePalette(RogueliteWorldBuilder.BiomeIds[k], out c, out g2, out glow);
            float x = -10f + k * 4f;
            b.Cylinder(look.accent, M(x, 2.6f, -13.6f, 0, 0, 90), 0.04f, 0.04f, -0.7f, 0.7f, 6, true, true);
            if (bannerMats[k] == null) bannerMats[k] = RogueliteLook.Std("Hub_Banner_" + k, Color.Lerp(glow, Color.black, 0.45f), "cloth", 1f, 0.1f, 0f, glow * 0.25f);
            Material banner = bannerMats[k];
            b.Card(banner, M(x, 1.0f, -13.62f), 1.2f, 1.6f);
        }
        b.Build(root, "HubSanctuary");

        // Ancient crystal (separate so it can rotate), orbiting rune ring and light.
        var crystalRoot = new GameObject("AncientCrystal").transform;
        crystalRoot.SetParent(root, false);
        crystalRoot.localPosition = new Vector3(0, 3.0f, 0);
        var cb = new RogueliteModelBuilder();
        cb.Crystal(look.crystal, M(0, -1.6f, 0), 0.75f, 3.4f, 6, 0.3f);
        cb.Crystal(look.crystal, M(0.7f, -1.5f, 0.2f, 0, 0, -25), 0.3f, 1.4f, 6);
        cb.Crystal(look.crystal, M(-0.6f, -1.5f, -0.3f, 0, 40, 28), 0.28f, 1.2f, 6);
        cb.Crystal(look.crystal, M(0.1f, -1.5f, -0.7f, 30, 0, 0), 0.22f, 1.0f, 6);
        cb.Build(crystalRoot, "CrystalCore");
        crystalRoot.gameObject.AddComponent<RogueliteSpin>().degreesPerSecond = 9f;
        var ring = new GameObject("RuneRing").transform;
        ring.SetParent(root, false);
        ring.localPosition = new Vector3(0, 2.6f, 0);
        var rb = new RogueliteModelBuilder();
        for (int k = 0; k < 16; k++) rb.Box(look.glow, Matrix4x4.TRS(new Vector3(Mathf.Cos(k * Mathf.PI / 8) * 1.9f, 0, Mathf.Sin(k * Mathf.PI / 8) * 1.9f), Quaternion.Euler(0, -k * 22.5f, 0), Vector3.one), new Vector3(0.05f, 0.18f, 0.45f), 0f);
        rb.Build(ring, "Runes", false);
        var spin = ring.gameObject.AddComponent<RogueliteSpin>(); spin.degreesPerSecond = -25f; spin.bobHeight = 0.25f; spin.bobSpeed = 0.7f;
        var motes = RogueliteParticles.Create(root, "CrystalMotes", new Vector3(0, 2.5f, 0), true, 80);
        motes.shape = RogueliteParticles.Shape.Sphere; motes.boxSize = Vector3.one * 2.5f; motes.rate = 18; motes.lifetime = new Vector2(2f, 4f);
        motes.size = new Vector2(0.03f, 0.07f); motes.velocity = Vector3.up * 0.4f; motes.velocityRandom = Vector3.one * 0.25f; motes.swirl = 0.6f;
        motes.color = RogueliteParticles.Fade(look.glowColor);

        // Braziers in the south half
        var bz = new RogueliteModelBuilder();
        for (int k = 0; k < 4; k++)
        {
            float a = Mathf.Deg2Rad * (200f + k * 46.67f);
            Vector3 p = new Vector3(Mathf.Cos(a) * 9.6f, 0, Mathf.Sin(a) * 9.6f);
            bz.Lathe(look.accent, M(p.x, 0, p.z), new[] { new Vector2(0.3f, 0), new Vector2(0.14f, 0.2f), new Vector2(0.1f, 1.1f), new Vector2(0.45f, 1.3f), new Vector2(0.55f, 1.5f) }, 10, false);
            bz.Cylinder(look.glow, M(p.x, 1.3f, p.z), 0.42f, 0.42f, 0f, 0.12f, 10, true, false);
            var fire = RogueliteParticles.Create(root, "BrazierFire", p + Vector3.up * 1.5f, true, 40);
            fire.boxSize = new Vector3(0.5f, 0.05f, 0.5f); fire.rate = 26; fire.lifetime = new Vector2(0.5f, 0.9f); fire.size = new Vector2(0.14f, 0.3f);
            fire.velocity = Vector3.up * 1.6f; fire.velocityRandom = new Vector3(0.2f, 0.4f, 0.2f); fire.color = RogueliteParticles.Fade(new Color(1f, .7f, .25f), new Color(1f, .15f, .02f));
        }
        bz.Build(root, "Braziers");
        var embers = RogueliteParticles.Create(root, "HubDust", new Vector3(0, 2.5f, 0), true, 120);
        embers.boxSize = new Vector3(26f, 4f, 26f); embers.rate = 10; embers.lifetime = new Vector2(4f, 7f); embers.size = new Vector2(0.02f, 0.045f);
        embers.velocity = new Vector3(0, 0.1f, 0); embers.velocityRandom = new Vector3(0.1f, 0.05f, 0.1f); embers.swirl = 0.3f; embers.color = RogueliteParticles.Fade(new Color(1f, .85f, .6f), 0.6f);        RogueliteP4Dressing.Hub(root, look);   // P4: modelled props, torches, banners and scenery
    }

    private static void Column(RogueliteModelBuilder b, RogueliteLook look, Vector3 p, float height, float r, bool capital)
    {
        b.Box(look.trim, M(p.x, 0.2f, p.z), new Vector3(r * 2.8f, 0.4f, r * 2.8f), 0.05f);
        b.Lathe(look.trim, M(p.x, 0.4f, p.z), new[] { new Vector2(r * 1.2f, 0), new Vector2(r, 0.2f) }, 12, false);
        b.Cylinder(look.wall, M(p.x, 0.6f, p.z), r, r * 0.88f, 0f, height - (capital ? 1.1f : 0.6f), 12, !capital, false);
        if (capital)
        {
            b.Lathe(look.trim, M(p.x, height - 0.5f, p.z), new[] { new Vector2(r * 0.9f, 0), new Vector2(r * 1.3f, 0.3f) }, 12, false);
            b.Box(look.trim, M(p.x, height - 0.1f, p.z), new Vector3(r * 3f, 0.25f, r * 3f), 0.05f);
        }
    }

    /// <summary>A realm portal: themed frame + swirling veil (visual). The builder adds the collider and HubPortal on the veil.</summary>
    public static GameObject Portal(Transform gate, string biome, RogueliteLook hubLook)
    {
        Color ground, stone, glow;
        RogueliteWorldBuilder.BiomePalette(biome, out ground, out stone, out glow);
        RogueliteLook realm = RogueliteLook.For(biome);
        var b = new RogueliteModelBuilder { uvScale = 0.8f };
        // plinth and steps
        b.Box(hubLook.trim, M(0, 0.12f, 0.35f), new Vector3(3.6f, 0.24f, 1.6f), 0.05f);
        b.Box(hubLook.trim, M(0, 0.06f, 1.2f), new Vector3(3.2f, 0.12f, 0.6f), 0.03f);
        // themed frame
        switch (biome)
        {
            case "InfernalArena":
                b.Box(realm.wall, M(-1.5f, 1.7f, 0), new Vector3(0.5f, 3.4f, 0.7f), 0.08f); b.Box(realm.wall, M(1.5f, 1.7f, 0), new Vector3(0.5f, 3.4f, 0.7f), 0.08f);
                b.Horn(realm.dark, M(-1.5f, 3.3f, 0, 0, 180, -20), 0.22f, 1.4f, 80f, 6, 6); b.Horn(realm.dark, M(1.5f, 3.3f, 0, 0, 0, -20), 0.22f, 1.4f, 80f, 6, 6);
                break;
            case "EnchantedForest":
                b.Cylinder(realm.wall, M(-1.5f, 0, 0), 0.38f, 0.26f, 0f, 3.4f, 7, false, false, 0.6f); b.Cylinder(realm.wall, M(1.5f, 0, 0), 0.38f, 0.26f, 0f, 3.4f, 7, false, false, -0.6f);
                b.Horn(realm.wall, M(-1.5f, 3.2f, 0, 0, 0, -10), 0.22f, 2.2f, -95f, 6, 6);
                for (int k = 0; k < 3; k++) b.Sphere(realm.enemySkin, M(-1f + k, 3.9f + (k % 2) * 0.2f, 0), 0.55f, 4, 7);
                break;
            case "ForgottenDungeon":
                b.Box(realm.wall, M(-1.55f, 1.7f, 0), new Vector3(0.55f, 3.4f, 0.8f), 0.04f); b.Box(realm.wall, M(1.55f, 1.7f, 0), new Vector3(0.55f, 3.4f, 0.8f), 0.04f);
                b.Box(realm.wall, M(0, 3.6f, 0), new Vector3(3.7f, 0.6f, 0.8f), 0.04f);
                for (int k = 0; k < 7; k++) b.Cylinder(realm.metal, M(-1.05f + k * 0.35f, 3.0f, 0.35f), 0.03f, 0.0f, 0f, 0.4f, 4, false, false);   // portcullis teeth
                b.Sphere(realm.bone, M(0, 3.95f, 0.3f), 0.22f, 4, 7);
                break;
            case "SkyboundKingdom":
                b.Lathe(realm.wall, M(-1.5f, 0, 0), new[] { new Vector2(0.3f, 0), new Vector2(0.22f, 0.3f), new Vector2(0.2f, 3.2f), new Vector2(0.32f, 3.4f) }, 10); b.Lathe(realm.wall, M(1.5f, 0, 0), new[] { new Vector2(0.3f, 0), new Vector2(0.22f, 0.3f), new Vector2(0.2f, 3.2f), new Vector2(0.32f, 3.4f) }, 10);
                b.Arch(realm.trim, M(0, 3.3f, 0), 1.3f, 1.65f, 0.5f, 9);
                for (int s = -1; s <= 1; s += 2) for (int f = 0; f < 4; f++) b.Box(realm.wall, M(s * (1.9f + f * 0.25f), 3.2f + f * 0.2f, -0.1f, 0, 0, s * (20 + f * 12)), new Vector3(0.5f, 0.06f, 0.25f), 0.02f);
                break;
            case "FrozenWasteland":
                b.Crystal(realm.crystal, M(-1.5f, 0, 0, 0, 0, 5), 0.35f, 3.8f, 6); b.Crystal(realm.crystal, M(1.5f, 0, 0, 0, 0, -5), 0.35f, 3.8f, 6);
                b.Crystal(realm.crystal, M(-0.6f, 3.1f, 0, 0, 0, 62), 0.22f, 1.8f, 6); b.Crystal(realm.crystal, M(0.6f, 3.1f, 0, 0, 0, -62), 0.22f, 1.8f, 6);
                break;
            default:   // Lost Kingdom: stepped temple gate with gold
                b.Box(realm.wall, M(-1.55f, 1.6f, 0), new Vector3(0.6f, 3.2f, 0.8f), 0.08f); b.Box(realm.wall, M(1.55f, 1.6f, 0), new Vector3(0.6f, 3.2f, 0.8f), 0.08f);
                b.Box(realm.trim, M(0, 3.35f, 0), new Vector3(4.0f, 0.4f, 0.95f), 0.06f); b.Box(realm.trim, M(0, 3.7f, 0), new Vector3(3.2f, 0.3f, 0.8f), 0.06f);
                b.Box(realm.accent, M(0, 3.35f, 0.48f), new Vector3(0.5f, 0.3f, 0.04f), 0.02f);
                b.Card(realm.foliage, M(-1.8f, 1.2f, 0.3f, 0, 20, 0), 0.8f, 2.2f);
                break;
        }
        b.Build(gate, "Frame_" + biome);
        // Swirling veil
        var veilVisual = new RogueliteModelBuilder();
        Material veilMat = PortalMaterial(biome, glow);
        veilVisual.Card(veilMat, M(0, 0.15f, 0.02f), 2.5f, 3.0f);
        veilVisual.Build(gate, "Veil_" + biome, false);
        var mist = RogueliteParticles.Create(gate, "PortalMotes", new Vector3(0, 1.6f, 0.2f), true, 40);
        mist.boxSize = new Vector3(2.2f, 2.8f, 0.2f); mist.rate = 10; mist.lifetime = new Vector2(1f, 2f); mist.size = new Vector2(0.03f, 0.07f);
        mist.velocity = new Vector3(0, 0.3f, 0.4f); mist.velocityRandom = new Vector3(0.2f, 0.2f, 0.1f); mist.color = RogueliteParticles.Fade(glow);
        RogueliteP4Dressing.PortalDressing(gate, biome);
        return gate.gameObject;
    }

    private static readonly System.Collections.Generic.Dictionary<string, Material> portalMats = new System.Collections.Generic.Dictionary<string, Material>();
    private static Material PortalMaterial(string biome, Color glow)
    {
        Material m;
        if (portalMats.TryGetValue(biome, out m) && m != null) return m;
        Shader s = Shader.Find("Roguelite/Portal");
        if (s == null) { m = RogueliteLook.Std("Portal_" + biome, glow, null, 1f, 0.5f, 0f, glow * 2f); }
        else
        {
            m = new Material(s) { name = "Portal_" + biome };
            m.SetTexture("_Noise", RogueliteProcTextures.Albedo("moss"));
            m.SetColor("_ColorA", Color.Lerp(glow, Color.white, 0.15f));
            m.SetColor("_ColorB", Color.Lerp(glow, Color.black, 0.6f));
            m.SetFloat("_Intensity", 0.75f); // keeps the swirl readable instead of clipping to white
        }
        portalMats[biome] = m;
        return m;
    }
}
