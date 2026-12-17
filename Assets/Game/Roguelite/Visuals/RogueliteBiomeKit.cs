using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Biome environment kits (original procedural geometry). Runs AFTER GenerateRooms: the generic room cubes keep their colliders
/// (gameplay, collision and reward ids are unchanged) but their renderers are hidden and replaced by biome-specific geometry.
/// Placement uses RogueliteModelBuilder.Hash (never UnityEngine.Random), so it is deterministic and cannot disturb generation.
/// Each room is merged into a few meshes (one per material).
/// </summary>
public static class RogueliteBiomeKit
{
    private const float Half = 7.5f;      // half room length
    private const float Inner = 7.3f;     // inner face of the side-wall colliders
    private static float H(int a, int b, int c = 0) { return RogueliteModelBuilder.Hash(a, b, c); }
    private static Matrix4x4 M(float x, float y, float z) { return Matrix4x4.Translate(new Vector3(x, y, z)); }
    private static Matrix4x4 M(float x, float y, float z, float ex, float ey, float ez) { return Matrix4x4.TRS(new Vector3(x, y, z), Quaternion.Euler(ex, ey, ez), Vector3.one); }
    private static Matrix4x4 M(float x, float y, float z, float ex, float ey, float ez, float s) { return Matrix4x4.TRS(new Vector3(x, y, z), Quaternion.Euler(ex, ey, ez), Vector3.one * s); }

    public static int LastVertexCount;

    public static void Dress(Transform root, RogueliteLook look, int rooms)
    {
        LastVertexCount = 0;
        var props = new List<Transform>();
        var hidden = new List<Renderer>();
        foreach (Transform t in root)
        {
            string n = t.name;
            if (n.StartsWith("RoomFloor_") || n.StartsWith("RoomLeftWall_") || n.StartsWith("RoomRightWall_") || n.StartsWith("RoomGate_")
                || n == "RoomBackWall" || n == "RoomFrontWall" || n == "Ruin_Prop")
            {
                Renderer r = t.GetComponent<Renderer>();
                if (r != null) { r.enabled = false; hidden.Add(r); }
                if (n == "Ruin_Prop") props.Add(t);
            }
        }
        float endZ = (rooms - 1) * RogueliteWorldBuilder.RoomSize;
        for (int i = 0; i < rooms; i++)
        {
            float z = i * RogueliteWorldBuilder.RoomSize;
            var b = new RogueliteModelBuilder { uvScale = 0.5f };
            var holder = new GameObject("Room_" + i + "_Visual").transform;
            holder.SetParent(root, false);
            switch (look.biome)
            {
                case "InfernalArena": Infernal(b, holder, look, i, z, rooms); break;
                case "EnchantedForest": Forest(b, holder, look, i, z, rooms); break;
                case "ForgottenDungeon": Dungeon(b, holder, look, i, z, rooms); break;
                case "SkyboundKingdom": Sky(b, holder, look, i, z, rooms); break;
                case "FrozenWasteland": Frozen(b, holder, look, i, z, rooms); break;
                default: LostKingdom(b, holder, look, i, z, rooms); break;
            }
            // Props that fall in this room (same bounds as their colliders).
            foreach (Transform p in props)
                if (!RogueliteP4Dressing.ReskinsProps && p.position.z >= z - Half && p.position.z < z + Half) Prop(b, look, p.position, p.localScale, Mathf.RoundToInt(p.position.x * 13 + p.position.z * 7));
            LastVertexCount += b.VertexCount;
            b.Build(holder, "Room_" + i);
        }
        // End caps (back and front walls) as solid biome walls.
        var caps = new RogueliteModelBuilder { uvScale = 0.5f };
        EndCap(caps, look, -Half - 0.4f);
        EndCap(caps, look, endZ + Half + 0.4f);
        caps.Build(root, "EndCaps");
        // Animated liquids.
        if (look.liquid != null) { var sc = root.gameObject.AddComponent<RogueliteScroll>(); sc.target = look.liquid; sc.speed = look.biome == "InfernalArena" ? new Vector2(0.02f, 0.01f) : new Vector2(0f, -0.35f); }
        // P4: modelled architecture, props and scenery (decoration only).
        RogueliteP4Dressing.Dress(root, look, rooms);
    }

    private static void EndCap(RogueliteModelBuilder b, RogueliteLook look, float z)
    {
        float y = look.openSky ? 0.6f : 1.9f;
        b.Box(look.wall, M(0, y, z), new Vector3(16.6f, look.openSky ? 1.2f : 3.8f, 0.8f), 0.08f);
        b.Box(look.trim, M(0, look.openSky ? 1.25f : 3.85f, z), new Vector3(17f, 0.2f, 1.1f), 0.06f);
    }

    // ------------------------------------------------------------------ shared pieces
    private static void FloorTiles(RogueliteModelBuilder b, RogueliteLook look, int i, float z, float pathWidth)
    {
        b.Floor(look.floor, new Vector3(0, 0.002f, z), 15f, 15f);
        if (pathWidth > 0f) b.Floor(look.floorAlt, new Vector3(0, 0.006f, z), pathWidth, 15f);
    }

    private static void Column(RogueliteModelBuilder b, RogueliteLook look, Vector3 p, float height, float r)
    {
        b.Box(look.trim, M(p.x, p.y + 0.15f, p.z), new Vector3(r * 2.6f, 0.3f, r * 2.6f), 0.04f);
        b.Lathe(look.trim, M(p.x, p.y + 0.3f, p.z), new[] { new Vector2(r * 1.15f, 0), new Vector2(r, 0.15f) }, 10, false);
        b.Cylinder(look.wall, M(p.x, p.y + 0.45f, p.z), r, r * 0.88f, 0f, height - 0.9f, 10, false, false);
        b.Lathe(look.trim, M(p.x, p.y + height - 0.45f, p.z), new[] { new Vector2(r * 0.9f, 0), new Vector2(r * 1.25f, 0.25f) }, 10, false);
        b.Box(look.trim, M(p.x, p.y + height - 0.1f, p.z), new Vector3(r * 2.9f, 0.2f, r * 2.9f), 0.04f);
    }

    private static void Brazier(RogueliteModelBuilder b, Transform holder, RogueliteLook look, Vector3 p, bool light, float lightRange = 7f)
    {
        b.Lathe(look.metal, M(p.x, p.y, p.z), new[] { new Vector2(0.12f, 0), new Vector2(0.08f, 0.9f), new Vector2(0.35f, 1.05f), new Vector2(0.42f, 1.25f) }, 8, false);
        b.Cylinder(look.glow, M(p.x, p.y + 1.05f, p.z), 0.3f, 0.3f, 0f, 0.12f, 8, true, false);
        var fire = RogueliteParticles.Create(holder, "Fire", p + Vector3.up * 1.25f, true, 40);
        fire.shape = RogueliteParticles.Shape.Box; fire.boxSize = new Vector3(0.4f, 0.05f, 0.4f); fire.rate = 24; fire.lifetime = new Vector2(0.5f, 0.9f);
        fire.size = new Vector2(0.12f, 0.26f); fire.velocity = Vector3.up * 1.6f; fire.velocityRandom = new Vector3(0.2f, 0.4f, 0.2f);
        fire.color = RogueliteParticles.Fade(new Color(1f, .7f, .25f), new Color(1f, .15f, .02f));
        if (light) TorchLight(holder, p + Vector3.up * 1.6f, look.glowColor, lightRange);
    }

    private static void TorchLight(Transform holder, Vector3 p, Color c, float range)
    {
        var go = new GameObject("TorchLight", typeof(Light));
        go.transform.SetParent(holder, false);
        go.transform.position = p;
        var l = go.GetComponent<Light>();
        l.type = LightType.Point; l.color = c; l.range = range; l.intensity = 1.6f; l.shadows = LightShadows.None;
        l.renderMode = LightRenderMode.Auto;
        var f = go.AddComponent<RogueliteFlicker>(); f.baseIntensity = 1.6f;
    }

    private static void Ambient(Transform holder, float z, RogueliteLook look, string kind)
    {
        var p = RogueliteParticles.Create(holder, "Ambient_" + kind, new Vector3(0, 2f, z), kind != "snow" && kind != "mist", 120);
        p.shape = RogueliteParticles.Shape.Box; p.boxSize = new Vector3(14f, 3.5f, 15f);
        switch (kind)
        {
            case "embers": p.rate = 14; p.lifetime = new Vector2(2f, 4f); p.size = new Vector2(0.025f, 0.06f); p.velocity = new Vector3(0, 0.7f, 0); p.velocityRandom = new Vector3(0.3f, 0.3f, 0.3f); p.swirl = 0.4f; p.color = RogueliteParticles.Fade(new Color(1f, .5f, .15f)); break;
            case "fireflies": p.rate = 6; p.lifetime = new Vector2(3f, 6f); p.size = new Vector2(0.03f, 0.06f); p.velocity = Vector3.zero; p.velocityRandom = new Vector3(0.2f, 0.15f, 0.2f); p.swirl = 0.6f; p.color = RogueliteParticles.Fade(look.glowColor); break;
            case "dust": p.rate = 5; p.lifetime = new Vector2(4f, 7f); p.size = new Vector2(0.02f, 0.04f); p.velocity = new Vector3(0, -0.05f, 0); p.velocityRandom = new Vector3(0.08f, 0.05f, 0.08f); p.swirl = 0.2f; p.color = RogueliteParticles.Fade(new Color(1f, .9f, .7f), 0.5f); break;
            case "snow": p.additive = false; p.maxParticles = 220; p.rate = 55; p.lifetime = new Vector2(2.5f, 4f); p.size = new Vector2(0.025f, 0.06f); p.velocity = new Vector3(1.6f, -1.4f, 0.4f); p.velocityRandom = new Vector3(0.6f, 0.3f, 0.6f); p.swirl = 1f; p.color = RogueliteParticles.Fade(new Color(1f, 1f, 1f), 0.9f); p.boxSize = new Vector3(16f, 4f, 15f); break;
            case "mist": p.additive = false; p.rate = 2.5f; p.lifetime = new Vector2(6f, 9f); p.size = new Vector2(1.2f, 2.2f); p.velocity = new Vector3(0.1f, 0.02f, 0); p.velocityRandom = new Vector3(0.1f, 0.02f, 0.1f); p.color = RogueliteParticles.Fade(new Color(look.fogColor.r + .2f, look.fogColor.g + .2f, look.fogColor.b + .2f), 0.25f); p.transform.localPosition = new Vector3(0, 0.4f, z); p.boxSize = new Vector3(14f, 0.4f, 15f); break;
            case "motes": p.rate = 4; p.lifetime = new Vector2(4f, 7f); p.size = new Vector2(0.03f, 0.05f); p.velocity = new Vector3(0, 0.15f, 0); p.velocityRandom = new Vector3(0.1f, 0.1f, 0.1f); p.swirl = 0.3f; p.color = RogueliteParticles.Fade(new Color(1f, .95f, .8f), 0.6f); break;
        }
    }

    private static void Foliage(RogueliteModelBuilder b, Material m, Vector3 p, float size, int seed)
    {
        for (int k = 0; k < 3; k++) b.Card(m, M(p.x, p.y, p.z, 0, k * 60 + H(seed, k) * 30, 0), size, size * (0.7f + 0.4f * H(seed, k + 5)));
    }

    // ------------------------------------------------------------------ props (replace "Ruin_Prop" visuals, same footprint)
    private static void Prop(RogueliteModelBuilder b, RogueliteLook look, Vector3 pos, Vector3 size, int seed)
    {
        float hgt = size.y; Vector3 basePos = new Vector3(pos.x, 0, pos.z);
        float r = Mathf.Min(size.x, size.z) * 0.5f;
        switch (look.biome)
        {
            case "InfernalArena":
                b.Cylinder(look.wallDark, M(basePos.x, 0, basePos.z, 0, H(seed, 1) * 60, 0), r * 1.05f, r * 0.55f, 0f, hgt, 6, true, false, 0.3f);
                b.Box(look.glow, M(basePos.x, hgt * 0.45f, basePos.z, 0, H(seed, 2) * 90, 0), new Vector3(0.05f, hgt * 0.7f, r * 2.05f), 0f);
                break;
            case "EnchantedForest":
                b.Sphere(look.wallDark, M(basePos.x, hgt * 0.35f, basePos.z, 0, 0, 0), Mathf.Max(r, 0.4f), 4, 7);
                b.Box(look.floorAlt, M(basePos.x, hgt * 0.5f, basePos.z, 0, H(seed, 3) * 90, 0), new Vector3(size.x * 0.9f, hgt * 0.5f, size.z * 0.9f), 0.15f);
                b.Crystal(look.crystal, M(basePos.x + r * 0.4f, hgt * 0.6f, basePos.z, 0, 0, 15), 0.1f, 0.6f, 5);
                b.Crystal(look.crystal, M(basePos.x - r * 0.3f, hgt * 0.6f, basePos.z + 0.1f, 0, 30, -20), 0.08f, 0.45f, 5);
                break;
            case "ForgottenDungeon":
                // crates and barrels
                b.uvScale = 1f;
                b.Box(look.wood, M(basePos.x, Mathf.Min(hgt, 1.1f) * 0.5f, basePos.z, 0, H(seed, 4) * 30, 0), new Vector3(size.x, Mathf.Min(hgt, 1.1f), size.z), 0.05f);
                if (hgt > 1.1f) b.Lathe(look.wood, M(basePos.x, 1.1f, basePos.z), new[] { new Vector2(r * 0.6f, 0), new Vector2(r * 0.72f, (hgt - 1.1f) * 0.5f), new Vector2(r * 0.6f, hgt - 1.1f) }, 10);
                b.uvScale = 0.5f;
                break;
            case "SkyboundKingdom":
                b.Box(look.wall, M(basePos.x, hgt * 0.5f, basePos.z), new Vector3(size.x, hgt, size.z), 0.1f);
                b.Box(look.accent, M(basePos.x, hgt - 0.05f, basePos.z), new Vector3(size.x * 1.08f, 0.1f, size.z * 1.08f), 0.03f);
                b.Crystal(look.crystal, M(basePos.x, hgt, basePos.z), 0.12f, 0.5f, 6);
                break;
            case "FrozenWasteland":
                b.Box(look.wall, M(basePos.x, hgt * 0.5f, basePos.z, 0, H(seed, 5) * 40, H(seed, 6) * 6 - 3), new Vector3(size.x, hgt, size.z), 0.12f);
                b.Crystal(look.crystal, M(basePos.x, hgt, basePos.z, 0, 0, 10), 0.14f, 0.7f, 6);
                b.Box(look.floor, M(basePos.x, hgt + 0.02f, basePos.z), new Vector3(size.x * 0.9f, 0.08f, size.z * 0.9f), 0.03f);
                break;
            default: // Lost Kingdom: broken temple column / fallen block
                if (hgt > 1.8f) { Column(b, look, basePos, hgt, r * 0.8f); b.Box(look.floorAlt, M(basePos.x, hgt * 0.6f, basePos.z, 0, 0, 5), new Vector3(r * 1.7f, 0.25f, r * 1.7f), 0.05f); }
                else { b.Box(look.wall, M(basePos.x, hgt * 0.5f, basePos.z, 0, H(seed, 7) * 20, 0), size, 0.1f); b.Box(look.rune, M(basePos.x, hgt * 0.5f, basePos.z + size.z * 0.5f + 0.005f), new Vector3(size.x * 0.7f, hgt * 0.5f, 0.01f), 0f); }
                break;
        }
    }

    // ------------------------------------------------------------------ 1. LOST KINGDOM: jungle temple ruins, waterfalls, treasure
    private static void LostKingdom(RogueliteModelBuilder b, Transform holder, RogueliteLook look, int i, float z, int rooms)
    {
        FloorTiles(b, look, i, z, 0f);
        b.Floor(look.trim, new Vector3(0, 0.006f, z), 3.4f, 15f);                                    // processional path
        for (int k = 0; k < 6; k++) b.Floor(look.floorAlt, new Vector3((H(i, k) - .5f) * 12f, 0.009f, z + (H(i, k + 9) - .5f) * 13f), 1.5f + H(i, k + 3) * 2f, 1.5f + H(i, k + 4) * 2f);   // moss patches
        for (int s = -1; s <= 1; s += 2)
        {
            float x = s * (Inner + 0.45f);
            b.Box(look.trim, M(x, 0.3f, z), new Vector3(0.9f, 0.6f, 15f), 0.06f);                     // plinth
            for (int k = 0; k < 5; k++)                                                                 // stepped blocks
            {
                float bz = z - 6f + k * 3f, d = 0.7f + H(i * 5 + k, s) * 0.25f;
                b.Box(H(i, k, s) > 0.5f ? look.wall : look.wallDark, M(s * (Inner + d * 0.5f), 1.9f, bz), new Vector3(d, 2.6f, 2.95f), 0.08f);
            }
            b.Box(look.rune, M(s * (Inner + 0.02f), 2.55f, z), new Vector3(0.04f, 0.45f, 14f), 0f);      // carved frieze
            b.Box(look.trim, M(x, 3.35f, z), new Vector3(1.1f, 0.3f, 15.2f), 0.08f);                  // cornice
            for (int k = 0; k < 6; k++)                                                                 // hanging vines
            {
                float vz = z - 6.5f + k * 2.6f + H(i, k, 4) * 0.8f;
                b.Card(look.foliage, M(s * (Inner - 0.02f), 3.3f - 1.6f, vz, 0, 90, 180), 0.9f, 1.6f * (0.6f + H(i, k, 5) * 0.6f));
            }
            Column(b, look, new Vector3(s * 6.6f, 0, z - 7.2f), 3.6f, 0.32f);
            for (int k = 0; k < 3; k++) Foliage(b, look.grass, new Vector3(s * (6.2f - H(i, k, 7) * 0.6f), 0, z - 5f + k * 4.5f), 0.9f, i * 31 + k + s);
        }
        b.Box(look.trim, M(0, 3.75f, z - 7.2f), new Vector3(14.8f, 0.4f, 0.7f), 0.08f);              // seam beam
        // Waterfall niche every other room
        if (i % 2 == 1)
        {
            int s = (i % 4 == 1) ? -1 : 1;
            b.Box(look.wallDark, M(s * (Inner + 0.75f), 1.7f, z + 3f), new Vector3(0.3f, 3.4f, 2.6f), 0.05f);
            b.Card(look.liquid, M(s * (Inner + 0.55f), 0.05f, z + 3f, 0, 90, 0), 2.2f, 3.2f);
            b.Box(look.trim, M(s * (Inner - 0.2f), 0.18f, z + 3f), new Vector3(1.2f, 0.36f, 2.8f), 0.06f);   // basin rim
            b.Floor(look.liquid, new Vector3(s * (Inner - 0.2f), 0.3f, z + 3f), 0.9f, 2.4f);
            var mist = RogueliteParticles.Create(holder, "WaterfallMist", new Vector3(s * (Inner - 0.3f), 0.5f, z + 3f), false, 30);
            mist.boxSize = new Vector3(0.8f, 0.2f, 2f); mist.rate = 6; mist.lifetime = new Vector2(1.5f, 2.5f); mist.size = new Vector2(0.3f, 0.6f);
            mist.velocity = new Vector3(-s * 0.3f, 0.4f, 0); mist.velocityRandom = new Vector3(0.2f, 0.1f, 0.3f); mist.color = RogueliteParticles.Fade(new Color(.8f, .95f, 1f), 0.25f);
        }
        // Treasure piles and a broken statue
        if (i > 0)
        {
            int s = H(i, 50) > 0.5f ? 1 : -1;
            Vector3 c = new Vector3(s * 5.9f, 0, z - 5.5f);
            for (int k = 0; k < 9; k++) b.Cylinder(look.accent, M(c.x + (H(i, k, 51) - .5f) * 0.9f, 0.02f + k * 0.012f, c.z + (H(i, k, 52) - .5f) * 0.9f, H(i, k) * 30, 0, H(i, k, 3) * 30), 0.07f, 0.07f, 0f, 0.015f, 8, true, false);
            b.Sphere(look.accent, M(c.x, 0.05f, c.z, 0, 0, 0), 0.32f, 3, 8);
            b.Box(look.wood, M(c.x + 0.6f * -s, 0.25f, c.z + 0.4f, 0, 25, 0), new Vector3(0.7f, 0.5f, 0.45f), 0.04f);   // chest-like coffer
            Vector3 st = new Vector3(-s * 6.1f, 0, z + 5.6f);
            b.Box(look.trim, M(st.x, 0.4f, st.z), new Vector3(1.1f, 0.8f, 1.1f), 0.06f);
            b.Box(look.wall, M(st.x, 1.45f, st.z, 0, 0, 8), new Vector3(0.6f, 1.3f, 0.45f), 0.1f);               // statue torso
            b.Sphere(look.wall, M(st.x + 0.15f, 2.3f, st.z, 0, 0, 0), 0.25f, 4, 7);
            b.Box(look.wall, M(st.x - 0.7f, 0.15f, st.z + 0.5f, 20, 40, 70), new Vector3(0.2f, 0.7f, 0.2f), 0.05f);        // fallen arm
        }
        Ambient(holder, z, look, "dust");
        if (i % 2 == 0) Ambient(holder, z, look, "fireflies");
    }

    // ------------------------------------------------------------------ 2. INFERNAL ARENA: volcanic fortress, lava sea, banners
    private static void Infernal(RogueliteModelBuilder b, Transform holder, RogueliteLook look, int i, float z, int rooms)
    {
        FloorTiles(b, look, i, z, 4f);
        for (int k = 0; k < 8; k++) b.Box(look.glow, M((H(i, k) - .5f) * 11f, 0.003f, z + (H(i, k, 1) - .5f) * 13f, 0, H(i, k, 2) * 180, 0), new Vector3(0.05f, 0.01f, 1f + H(i, k, 3) * 2f), 0f);   // glowing cracks
        b.Floor(look.liquid, new Vector3(0, -1.6f, z), 70f, 15f);                                   // lava sea beyond the walls
        for (int s = -1; s <= 1; s += 2)
        {
            float x = s * (Inner + 0.4f);
            b.Box(look.wall, M(x, 0.7f, z), new Vector3(0.8f, 1.4f + 0.3f, 15f), 0.08f);              // parapet
            b.Box(look.wallDark, M(x, -0.9f, z), new Vector3(1.4f, 1.6f, 15f), 0.1f);                 // foundation into the lava
            for (int k = 0; k < 7; k++) b.Box(look.wall, M(x, 1.7f, z - 6.4f + k * 2.15f), new Vector3(0.9f, 0.6f, 1.1f), 0.06f);   // crenellations
            // banner pole + burning banner
            float bz = z + (s > 0 ? 3.5f : -3.5f);
            b.Cylinder(look.trim, M(x, 1.4f, bz), 0.06f, 0.05f, 0f, 3.2f, 6, true, false);
            b.Card(look.cloth, M(x - s * 0.08f, 2.4f, bz, 0, 90, 0), 1.1f, 2.1f);
            Brazier(b, holder, look, new Vector3(s * 6.4f, 0, z + (s > 0 ? -4.5f : 4.5f)), i % 2 == 0, 8f);
            // distant spires out in the lava sea
            for (int k = 0; k < 2; k++)
            {
                float sx = s * (16f + H(i, k, s + 9) * 14f), sz = z + (H(i, k, s + 11) - .5f) * 14f, sh = 5f + H(i, k, s + 13) * 9f;
                b.Cylinder(look.wallDark, M(sx, -1.6f, sz, 0, H(i, k) * 60, 0), 1.4f + H(i, k, 3) * 1.2f, 0.2f, 0f, sh, 6, true, false, 0.5f);
            }
        }
        // chains hanging across the gate beam
        b.Box(look.trim, M(0, 3.4f, z - 7.2f), new Vector3(15.2f, 0.45f, 0.6f), 0.06f);
        for (int k = 0; k < 4; k++) b.Cylinder(look.metal, M(-5.25f + k * 3.5f, 2.2f, z - 7.2f), 0.04f, 0.04f, 0f, 1.2f, 4, true, true);
        if (i % 3 == 1) { b.Box(look.metal, M(0, 4.2f, z), new Vector3(0.12f, 0.12f, 14f), 0.02f); }
        Ambient(holder, z, look, "embers");
    }

    // ------------------------------------------------------------------ 3. ENCHANTED FOREST: tree walls, crystals, shrines
    private static void Forest(RogueliteModelBuilder b, Transform holder, RogueliteLook look, int i, float z, int rooms)
    {
        FloorTiles(b, look, i, z, 0f);
        for (int k = 0; k < 7; k++) b.Floor(look.floorAlt, new Vector3((H(i, k) - .5f) * 2.4f, 0.006f, z - 6.4f + k * 2.1f), 1.3f, 1.2f);   // stepping-stone path
        for (int s = -1; s <= 1; s += 2)
        {
            // dense tree line along the wall collider
            for (int k = 0; k < 4; k++)
            {
                float tz = z - 6f + k * 4f + (H(i, k, s) - .5f) * 1.2f, tx = s * (Inner + 0.3f + H(i, k, s + 3) * 0.8f);
                float th = 5.5f + H(i, k, s + 5) * 2.5f, tr = 0.45f + H(i, k, s + 7) * 0.25f;
                b.Cylinder(look.wall, M(tx, 0, tz, 0, H(i, k) * 90, 0), tr * 1.6f, tr, 0f, 1.0f, 7, false, false, 0.2f);   // root flare
                b.Cylinder(look.wall, M(tx, 1.0f, tz, 0, H(i, k) * 90, 0), tr, tr * 0.6f, 0f, th - 1f, 7, false, false, 0.5f);
                for (int c = 0; c < 4; c++)
                    b.Sphere(look.foliage == null ? look.floor : look.enemySkin, M(tx + (H(i, k, c) - .5f) * 2f, th - 0.4f + c * 0.35f, tz + (H(i, k, c + 4) - .5f) * 2f, 0, 0, 0), 1.2f + H(i, k, c + 8) * 0.6f, 4, 7);
                for (int c = 0; c < 3; c++)
                    b.Horn(look.trim, M(tx - s * 0.1f, 0.3f, tz + (c - 1) * 0.4f, 90 - c * 20, s > 0 ? 270 : 90, 0), 0.12f, 1.4f, 40f, 4, 5);   // roots reaching in
            }
            for (int k = 0; k < 4; k++) Foliage(b, look.foliage, new Vector3(s * (6.3f - H(i, k, 20) * 0.8f), 0, z - 6f + k * 4f + H(i, k, 21)), 1.3f, i * 17 + k + s * 5);
            for (int k = 0; k < 4; k++) Foliage(b, look.grass, new Vector3(s * (5.4f - H(i, k, 22)), 0, z - 5f + k * 3.3f), 0.8f, i * 19 + k + s * 3);
            // glowing crystal cluster
            Vector3 cc = new Vector3(s * 6.0f, 0, z + (s > 0 ? 2.5f : -2.5f));
            for (int k = 0; k < 4; k++) b.Crystal(look.crystal, M(cc.x + (H(i, k, 30) - .5f) * 0.8f, 0, cc.z + (H(i, k, 31) - .5f) * 0.8f, (H(i, k, 32) - .5f) * 40, H(i, k) * 90, (H(i, k, 33) - .5f) * 40), 0.12f + H(i, k, 34) * 0.1f, 0.6f + H(i, k, 35) * 0.9f, 6);
            if (k_shrine(i, s))
            {   // ancient shrine menhir with runes
                Vector3 sh = new Vector3(s * 5.8f, 0, z - 5.5f);
                b.Box(look.wallDark, M(sh.x, 1.2f, sh.z, 0, 15 * s, 3), new Vector3(0.8f, 2.4f, 0.5f), 0.12f);
                b.Box(look.rune, M(sh.x - s * 0.01f, 1.3f, sh.z + 0.255f, 0, 15 * s, 3), new Vector3(0.6f, 1.6f, 0.01f), 0f);
                b.Box(look.floorAlt, M(sh.x, 0.1f, sh.z), new Vector3(1.6f, 0.2f, 1.2f), 0.06f);
            }
        }
        // glowing mushrooms
        for (int k = 0; k < 5; k++)
        {
            float mx = (H(i, k, 40) > .5f ? 1 : -1) * (4.6f + H(i, k, 41) * 1.6f), mz = z + (H(i, k, 42) - .5f) * 13f;
            b.Cylinder(look.bone, M(mx, 0, mz), 0.05f, 0.04f, 0f, 0.3f, 6, false, false);
            b.Lathe(look.glowSoft, M(mx, 0.28f, mz), new[] { new Vector2(0.2f, 0f), new Vector2(0.16f, 0.08f), new Vector2(0f, 0.12f) }, 8);
        }
        Ambient(holder, z, look, "fireflies");
        Ambient(holder, z, look, "mist");
        if (i % 2 == 0) TorchLight(holder, new Vector3(0, 2.5f, z), look.glowColor * 0.8f, 9f);
    }
    private static bool k_shrine(int i, int s) { return (i + (s > 0 ? 1 : 0)) % 2 == 0; }

    // ------------------------------------------------------------------ 4. FORGOTTEN DUNGEON: vaulted corridors, cells, torches
    private static void Dungeon(RogueliteModelBuilder b, Transform holder, RogueliteLook look, int i, float z, int rooms)
    {
        FloorTiles(b, look, i, z, 0f);
        b.Floor(look.liquid, new Vector3(1.5f, 0.008f, z + 2f), 1.8f, 1.2f);                         // puddle
        b.Floor(look.floorAlt, new Vector3(0, 0.008f, z), 1f, 13f);                                   // drainage grate strip
        for (int s = -1; s <= 1; s += 2)
        {
            float x = s * (Inner + 0.4f);
            b.Box(look.wall, M(x, 2.25f, z), new Vector3(0.8f, 4.5f, 15f), 0.04f);
            // two prison cells per wall: recessed dark niche with iron bars
            for (int c = 0; c < 2; c++)
            {
                float cz = z - 3.5f + c * 7f;
                b.Box(look.wallDark, M(s * (Inner + 0.81f), 1.3f, cz), new Vector3(0.02f, 2.6f, 2.6f), 0f);
                b.Box(look.trim, M(s * (Inner + 0.02f), 2.7f, cz), new Vector3(0.25f, 0.25f, 3f), 0.04f);
                for (int k = 0; k < 9; k++) b.Cylinder(look.metal, M(s * (Inner - 0.02f), 0, cz - 1.2f + k * 0.3f), 0.025f, 0.025f, 0f, 2.6f, 5, true, false);
                b.Box(look.metal, M(s * (Inner - 0.02f), 1.3f, cz), new Vector3(0.05f, 0.06f, 2.5f), 0.01f);
                if (H(i, c, s) > 0.4f) { b.Sphere(look.bone, M(s * (Inner + 0.5f), 0.12f, cz + 0.6f), 0.12f, 4, 6); b.Cylinder(look.bone, M(s * (Inner + 0.4f), 0.05f, cz - 0.3f, 0, 0, 90), 0.03f, 0.03f, 0f, 0.5f, 5, true, true); }
            }
            // wall torch
            float tz = z;
            b.Box(look.metal, M(s * (Inner - 0.15f), 2.2f, tz), new Vector3(0.3f, 0.06f, 0.06f), 0.01f);
            b.Cylinder(look.wood, M(s * (Inner - 0.3f), 2.1f, tz, 0, 0, -s * 20), 0.04f, 0.05f, 0f, 0.45f, 6, true, true);
            var fire = RogueliteParticles.Create(holder, "TorchFire", new Vector3(s * (Inner - 0.45f), 2.6f, tz), true, 30);
            fire.shape = RogueliteParticles.Shape.Point; fire.rate = 20; fire.lifetime = new Vector2(0.35f, 0.6f); fire.size = new Vector2(0.08f, 0.16f);
            fire.velocity = Vector3.up * 1.2f; fire.velocityRandom = new Vector3(0.1f, 0.3f, 0.1f); fire.color = RogueliteParticles.Fade(new Color(1f, .7f, .25f), new Color(1f, .15f, .02f));
            if ((i + (s > 0 ? 1 : 0)) % 2 == 0) TorchLight(holder, new Vector3(s * (Inner - 0.8f), 2.7f, tz), look.glowColor, 9f);
            // spike trap plate (decoration only)
            if (i > 0 && H(i, 60, s) > 0.55f)
            {
                Vector3 tp = new Vector3(s * 4f, 0.01f, z + 5f);
                b.Box(look.metal, M(tp.x, 0.02f, tp.z), new Vector3(1.4f, 0.04f, 1.4f), 0.01f);
                for (int k = 0; k < 9; k++) b.Cylinder(look.metal, M(tp.x - 0.45f + (k % 3) * 0.45f, 0.04f, tp.z - 0.45f + (k / 3) * 0.45f), 0.04f, 0f, 0f, 0.12f, 4, false, false);
            }
        }
        // vaulted ceiling: ribs + slab
        b.Box(look.wallDark, M(0, 4.7f, z), new Vector3(16f, 0.4f, 15f), 0f);
        for (int k = 0; k < 3; k++)
        {
            float rz = z - 5f + k * 5f;
            b.Arch(look.trim, M(0, 2.1f, rz), 7.0f, 7.5f, 0.45f, 9);
        }
        Ambient(holder, z, look, "dust");
    }

    // ------------------------------------------------------------------ 5. SKYBOUND KINGDOM: floating platforms, balustrades, waterfalls
    private static void Sky(RogueliteModelBuilder b, Transform holder, RogueliteLook look, int i, float z, int rooms)
    {
        FloorTiles(b, look, i, z, 3f);
        b.Floor(look.floorAlt, new Vector3(-5.5f, 0.007f, z), 3f, 13f);
        b.Floor(look.floorAlt, new Vector3(5.5f, 0.007f, z), 3f, 13f);
        // rock underside of the platform (inverted cone)
        b.Cylinder(look.wallDark, M(0, -0.25f, z, 180, H(i, 1) * 60, 0), 8.6f, 2.2f, 0f, 7f + H(i, 2) * 3f, 8, false, false, 0.4f);
        b.Box(look.trim, M(0, -0.12f, z), new Vector3(15.6f, 0.24f, 15f), 0.05f);
        for (int s = -1; s <= 1; s += 2)
        {
            float x = s * (Inner + 0.2f);
            b.Box(look.trim, M(x, 0.12f, z), new Vector3(0.6f, 0.24f, 15f), 0.04f);
            b.Box(look.trim, M(x, 1.05f, z), new Vector3(0.45f, 0.14f, 15f), 0.04f);                  // rail
            for (int k = 0; k < 15; k++) b.Lathe(look.wall, M(x, 0.24f, z - 7f + k), new[] { new Vector2(0.09f, 0), new Vector2(0.13f, 0.25f), new Vector2(0.07f, 0.55f), new Vector2(0.1f, 0.74f) }, 6, false);   // balusters
            Column(b, look, new Vector3(s * 7.1f, 0, z - 7.2f), 4.2f, 0.3f);
            b.Sphere(look.accent, M(s * 7.1f, 4.45f, z - 7.2f), 0.22f, 4, 8);
            // waterfall pouring off the platform edge
            if ((i + (s > 0 ? 1 : 0)) % 3 == 0)
            {
                b.Card(look.liquid, M(s * 8.1f, -9f, z + 2f, 0, 90, 0), 2.2f, 9f);
                b.Floor(look.liquid, new Vector3(s * 6.6f, 0.012f, z + 2f), 1.2f, 2f);
            }
            // floating islands around
            for (int k = 0; k < 2; k++)
            {
                float ix = s * (18f + H(i, k, s + 2) * 20f), iy = -6f + H(i, k, s + 4) * 14f, iz = z + (H(i, k, s + 6) - .5f) * 16f, ir = 2f + H(i, k, s + 8) * 3f;
                b.Cylinder(look.wallDark, M(ix, iy, iz, 180, H(i, k) * 90, 0), ir, ir * 0.15f, 0f, ir * 1.6f, 7, false, false, 0.4f);
                b.Cylinder(look.floorAlt, M(ix, iy, iz), ir, ir * 0.95f, 0f, 0.3f, 7, true, false);
                if (H(i, k, s + 10) > 0.4f) { Column(b, look, new Vector3(ix - ir * 0.3f, iy + 0.3f, iz), 2.5f, 0.2f); Column(b, look, new Vector3(ix + ir * 0.3f, iy + 0.3f, iz), 2.5f, 0.2f); b.Box(look.trim, M(ix, iy + 2.9f, iz), new Vector3(ir * 0.9f, 0.25f, 0.6f), 0.05f); }
            }
        }
        // rope bridge feel at the seam
        if (i > 0) { for (int k = 0; k < 8; k++) b.Box(look.wood, M(-1.75f + k * 0.5f, 0.02f, z - 7.2f), new Vector3(0.45f, 0.05f, 1.4f), 0.01f); }
        // clouds (soft alpha particles drifting below)
        var clouds = RogueliteParticles.Create(holder, "Clouds", new Vector3(0, -6f, z), false, 25);
        clouds.boxSize = new Vector3(60f, 6f, 15f); clouds.rate = 2f; clouds.lifetime = new Vector2(10f, 16f); clouds.size = new Vector2(3f, 6f);
        clouds.velocity = new Vector3(0.6f, 0, 0); clouds.velocityRandom = new Vector3(0.2f, 0.05f, 0.1f); clouds.color = RogueliteParticles.Fade(new Color(1f, 1f, 1f), 0.35f);
        Ambient(holder, z, look, "motes");
    }

    // ------------------------------------------------------------------ 6. FROZEN WASTELAND: ice cave, stalactites, blizzard
    private static void Frozen(RogueliteModelBuilder b, Transform holder, RogueliteLook look, int i, float z, int rooms)
    {
        FloorTiles(b, look, i, z, 0f);
        for (int k = 0; k < 4; k++) b.Floor(look.floorAlt, new Vector3((H(i, k) - .5f) * 9f, 0.006f, z + (H(i, k, 1) - .5f) * 12f), 1.5f + H(i, k, 2) * 2.5f, 1.5f + H(i, k, 3) * 2f);   // ice patches
        for (int s = -1; s <= 1; s += 2)
        {
            // jagged rock + ice wall
            for (int k = 0; k < 6; k++)
            {
                float wz = z - 6.3f + k * 2.5f, d = 0.8f + H(i, k, s) * 0.7f, h = 3.2f + H(i, k, s + 2) * 1.8f;
                b.Box(look.wallDark, M(s * (Inner + d * 0.5f), h * 0.5f, wz, H(i, k, s + 3) * 8 - 4, H(i, k, s + 4) * 20 - 10, s * (H(i, k, s + 5) * 6)), new Vector3(d, h, 2.7f), 0.2f);
                b.Box(look.wall, M(s * (Inner + 0.1f), 1.2f + H(i, k, s + 6) * 1.5f, wz + 0.4f, 0, 0, s * 4), new Vector3(0.35f, 1.5f + H(i, k, s + 7), 1.6f), 0.12f);   // ice sheets
            }
            for (int k = 0; k < 3; k++)
            {
                Vector3 cc = new Vector3(s * (6.2f - H(i, k, 40) * 0.5f), 0, z - 5f + k * 5f);
                for (int c = 0; c < 3; c++) b.Crystal(look.crystal, M(cc.x + (H(i, k, c) - .5f) * 0.6f, 0, cc.z + (H(i, k, c + 3) - .5f) * 0.6f, (H(i, k, c + 6) - .5f) * 50, 0, (H(i, k, c + 9) - .5f) * 50), 0.1f + H(i, k, c + 12) * 0.12f, 0.6f + H(i, k, c + 15) * 1.2f, 6);
            }
            // ceiling ledge with stalactites
            b.Box(look.wallDark, M(s * 5.8f, 5.4f, z), new Vector3(4.5f, 0.8f, 15f), 0.2f);
            for (int k = 0; k < 7; k++) b.Cylinder(look.wall, M(s * (4f + H(i, k, s + 20) * 3f), 5.0f, z - 6.5f + k * 2.1f, 180, 0, 0), 0.18f + H(i, k, s + 21) * 0.15f, 0f, 0f, 0.8f + H(i, k, s + 22) * 1.3f, 5, false, false);
            // frozen pillar at the seam
            b.Cylinder(look.wall, M(s * 6.8f, 0, z - 7.2f), 0.55f, 0.45f, 0f, 5.4f, 7, false, false, 0.6f);
        }
        if (i > 0 && i % 2 == 0)
        {   // frozen statue of a fallen adventurer
            Vector3 st = new Vector3(H(i, 70) > .5f ? 4.8f : -4.8f, 0, z + 4.5f);
            b.Box(look.trim, M(st.x, 0.3f, st.z), new Vector3(1f, 0.6f, 1f), 0.05f);
            b.Cylinder(look.wall, M(st.x, 0.6f, st.z), 0.28f, 0.22f, 0f, 1.1f, 7, false, false);
            b.Sphere(look.wall, M(st.x, 1.95f, st.z), 0.2f, 4, 7);
            b.Box(look.wall, M(st.x + 0.35f, 1.5f, st.z + 0.2f, -40, 0, -20), new Vector3(0.12f, 0.7f, 0.12f), 0.04f);
        }
        Ambient(holder, z, look, "snow");
        Ambient(holder, z, look, "mist");
    }
}
