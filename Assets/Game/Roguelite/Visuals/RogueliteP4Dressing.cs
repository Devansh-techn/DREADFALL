using UnityEngine;

/// <summary>
/// P4 environment layer: modelled KayKit (CC0) architecture, props and scenery added on top of the P3 biome kits, plus
/// atmosphere. Decoration only: nothing here has a collider, nothing is placed on the walkable floor between the side walls
/// (|x| &lt; 6.2 m in a room), and placement uses RogueliteModelBuilder.Hash, so level generation, reward ids, pathing and
/// gameplay space are exactly as before. The gameplay prop colliders ("Ruin_Prop") are re-skinned with a fitted model of the
/// same footprint.
/// </summary>
public static class RogueliteP4Dressing
{
    public static bool Enabled { get { return RogueliteAssetLib.Ensure(); } }
    private static float H(int a, int b, int c = 0) { return RogueliteModelBuilder.Hash(a, b, c); }
    private const float Inner = 7.3f;

    /// <summary>Places a prop scaled to a target height (metres). Returns null if the asset is missing.</summary>
    private static Transform P(string name, Transform parent, Vector3 pos, float yaw, float height, Color tint, Color? emission = null, bool shadows = true)
    {
        if (!RogueliteAssetLib.HasProp(name)) return null;
        float h = Mathf.Max(0.01f, RogueliteAssetLib.PropSize(name).y);
        // Small props do not cast shadows (draw-call budget); large architecture does.
        return RogueliteAssetLib.PlaceProp(name, parent, pos, yaw, height / h, tint, emission, shadows && height >= 1.4f);
    }

    /// <summary>Fits a prop into a box footprint (x, y, z metres) at ground position.</summary>
    private static Transform Fit(string name, Transform parent, Vector3 basePos, Vector3 size, float yaw, Color tint)
    {
        Transform t = P(name, parent, basePos, yaw, size.y, tint);
        if (t == null) return null;
        Vector3 ps = RogueliteAssetLib.PropSize(name);
        float sy = t.localScale.y;
        t.localScale = new Vector3(size.x / Mathf.Max(ps.x, .01f), sy, size.z / Mathf.Max(ps.z, .01f));
        return t;
    }

    private static void Fire(Transform parent, Vector3 pos, float scale, bool light, Color glow, float range = 7f, bool shadows = false)
    {
        var fire = RogueliteParticles.Create(parent, "P4Flame", Vector3.zero, true, 30);
        fire.transform.position = pos;   // pos is a world position
        fire.shape = RogueliteParticles.Shape.Point; fire.rate = 22; fire.lifetime = new Vector2(0.3f, 0.55f); fire.size = new Vector2(0.07f, 0.15f) * scale;
        fire.velocity = Vector3.up * 1.1f * scale; fire.velocityRandom = new Vector3(0.1f, 0.25f, 0.1f) * scale;
        fire.color = RogueliteParticles.Fade(new Color(1f, .72f, .3f), new Color(1f, .18f, .03f));
        if (!light) return;
        var l = new GameObject("P4FlameLight", typeof(Light)).GetComponent<Light>();
        l.transform.SetParent(parent, false); l.transform.position = pos + Vector3.up * 0.3f;
        l.type = LightType.Point; l.color = glow; l.range = range; l.intensity = 1.5f;
        l.shadows = shadows ? LightShadows.Soft : LightShadows.None; l.shadowStrength = 0.85f;
        var f = l.gameObject.AddComponent<RogueliteFlicker>(); f.baseIntensity = 1.5f; f.amount = 0.3f; f.speed = 8f;
    }

    // =================================================================== realms
    public static void Dress(Transform root, RogueliteLook look, int rooms)
    {
        if (!Enabled) return;
        var holder = new GameObject("P4_Dressing").transform;
        holder.SetParent(root, false);
        // Gameplay props (colliders unchanged) get a fitted model of the same footprint.
        foreach (Transform t in root)
            if (t.name == "Ruin_Prop") Reskin(holder, look, t);
        for (int i = 0; i < rooms; i++)
        {
            float z = i * RogueliteWorldBuilder.RoomSize;
            var room = new GameObject("P4_Room_" + i).transform;
            room.SetParent(holder, false);
            switch (look.biome)
            {
                case "InfernalArena": Infernal(room, look, i, z); break;
                case "EnchantedForest": Forest(room, look, i, z); break;
                case "ForgottenDungeon": Dungeon(room, look, i, z); break;
                case "SkyboundKingdom": Sky(room, look, i, z); break;
                case "FrozenWasteland": Frozen(room, look, i, z); break;
                default: LostKingdom(room, look, i, z); break;
            }
        }
        Vista(holder, look, rooms);
        // Static batching: every prop is static decoration, so merge them per material (far fewer draw calls).
        BatchProps(holder);
    }

    /// <summary>Static-batches only the prop meshes (particle emitters build their meshes every frame and must stay dynamic).</summary>
    private static void BatchProps(Transform root)
    {
        var list = new System.Collections.Generic.List<GameObject>();
        foreach (var mf in root.GetComponentsInChildren<MeshFilter>())
        {
            Transform t = mf.transform;
            bool prop = false;
            for (Transform a = t; a != null && a != root; a = a.parent) if (a.name.StartsWith("Prop_")) { prop = true; break; }
            if (prop) list.Add(mf.gameObject);
        }
        if (list.Count > 0) StaticBatchingUtility.Combine(list.ToArray(), root.gameObject);
    }

    /// <summary>True when the P4 layer re-skins the gameplay prop colliders (the P3 procedural prop is then skipped).</summary>
    public static bool ReskinsProps { get { return Enabled; } }

    private static void Reskin(Transform holder, RogueliteLook look, Transform prop)
    {
        Vector3 s = prop.localScale, p = prop.position;
        Vector3 basePos = new Vector3(p.x, p.y - s.y * 0.5f, p.z);
        int seed = Mathf.RoundToInt(p.x * 13 + p.z * 7);
        float yaw = Mathf.Round(H(seed, 1) * 4f) * 90f;
        bool tall = s.y > 1.8f;
        switch (look.biome)
        {
            case "ForgottenDungeon":
                Fit(tall ? "d_crates_stacked" : (H(seed, 2) > .5f ? "d_barrel_small_stack" : "d_box_stacked"), holder, basePos, s, yaw, new Color(.85f, .8f, .75f)); break;
            case "InfernalArena":
                Fit(tall ? "d_pillar" : "d_rubble_half", holder, basePos, s, yaw, new Color(.45f, .3f, .27f)); break;
            case "EnchantedForest":
                Fit("x_rock_single_" + "ACE"[(seed & 1) + ((seed >> 3) & 1)], holder, basePos, s, yaw, new Color(.55f, .75f, .62f));
                P("x_waterplant_B", holder, basePos + new Vector3(s.x * .3f, s.y * .9f, 0), yaw, .6f, new Color(.4f, 1f, .85f), new Color(.05f, .3f, .25f), false); break;
            case "SkyboundKingdom":
                Fit(tall ? "d_pillar_decorated" : "d_barrier_column", holder, basePos, s, yaw, new Color(1f, .98f, .95f)); break;
            case "FrozenWasteland":
                Fit("x_rock_single_" + "BDE"[seed % 3 < 0 ? 0 : seed % 3], holder, basePos, s, yaw, new Color(.78f, .9f, 1.05f)); break;
            default:
                Fit(tall ? "d_pillar_decorated" : "d_rubble_half", holder, basePos, s, yaw, new Color(.82f, .85f, .7f)); break;
        }
    }

    // ------------------------------------------------------------------ Lost Kingdom: ruined temples, overgrowth, gold
    private static void LostKingdom(Transform r, RogueliteLook look, int i, float z)
    {
        Color mossy = new Color(.6f, .72f, .52f), gold = new Color(1f, .85f, .55f);
        for (int s = -1; s <= 1; s += 2)
        {
            float yawIn = s > 0 ? -90f : 90f;
            // temple banners on the friezes (gold-trimmed, faded green)
            P("d_banner_patternA_red", r, new Vector3(s * (Inner - 0.05f), 0.9f, z + (s > 0 ? -2.5f : 2.5f)), yawIn, 2.4f, new Color(.55f, .9f, .5f));
            // golden war relics leaning against the plinth
            if (H(i, 3, s) > .45f) P("d_sword_shield_gold", r, new Vector3(s * 6.65f, 0f, z + (H(i, 4, s) - .5f) * 8f), yawIn, 1.1f, gold);
            // overgrowth: tree line and ferns behind the walls (outside the play space)
            for (int k = 0; k < 3; k++)
            {
                // hexagon-pack tree clusters are ~2x wider than tall: keep them small and well outside the wall line
                float tx = s * (12f + H(i, k, s + 2) * 4f), tz = z - 6f + k * 5.5f + (H(i, k, s + 3) - .5f) * 2f;
                P(H(i, k, s + 4) > .5f ? "x_trees_A_large" : "x_trees_B_large", r, new Vector3(tx, 0f, tz), H(i, k) * 360f, 3.2f + H(i, k, 9) * 1.2f, new Color(.7f, .95f, .65f));
            }
            for (int k = 0; k < 4; k++) P("x_waterplant_A", r, new Vector3(s * (6.55f + H(i, k, s + 7) * .3f), 0f, z - 6f + k * 4f), H(i, k, 8) * 360f, .55f, new Color(.6f, .95f, .5f), null, false);
        }
        // ruined towers rising behind the walls
        if (i % 2 == 0)
        {
            int s = H(i, 20) > .5f ? 1 : -1;
            P(H(i, 21) > .5f ? "x_building_tower_base_red" : "x_building_destroyed", r, new Vector3(s * (16f + H(i, 22) * 6f), -0.5f, z + 2f), H(i, 23) * 360f, 9f + H(i, 24) * 4f, mossy * new Color(.95f, .95f, .9f));
        }
        if (i > 0 && H(i, 30) > .5f) P("d_coin_stack_large", r, new Vector3((H(i, 50) > 0.5f ? 1 : -1) * 6.7f, 0f, z - 6.5f), 0f, .6f, gold, new Color(.12f, .08f, .01f));
    }

    // ------------------------------------------------------------------ Infernal Arena: volcanic architecture, charred bones
    private static void Infernal(Transform r, RogueliteLook look, int i, float z)
    {
        Color basalt = new Color(.38f, .3f, .28f), ember = new Color(.35f, .08f, 0f), charred = new Color(.3f, .24f, .22f);
        for (int s = -1; s <= 1; s += 2)
        {
            float yawIn = s > 0 ? -90f : 90f;
            // volcanoes in the lava sea (emissive cracks via the ember tint)
            if (H(i, 1, s) > .35f)
                P("x_mountain_" + "ABC"[(int)(H(i, 2, s) * 2.99f)], r, new Vector3(s * (22f + H(i, 3, s) * 16f), -2f, z + (H(i, 4, s) - .5f) * 12f), H(i, 5, s) * 360f, 12f + H(i, 6, s) * 10f, basalt, ember);
            // charred dead trees and bone piles on the parapet foundation outside the walls
            if (H(i, 7, s) > .5f) P("h_tree_dead_large", r, new Vector3(s * (9f + H(i, 8, s) * 2f), -0.8f, z + (H(i, 9, s) - .5f) * 10f), H(i, 10, s) * 360f, 4.5f, charred);
            for (int k = 0; k < 2; k++)
                if (H(i, k + 11, s) > .4f) P(k == 0 ? "h_skull" : "h_ribcage", r, new Vector3(s * (6.6f + H(i, k + 12, s) * .3f), 0f, z - 5f + k * 6f + H(i, k + 13, s) * 2f), H(i, k, 14) * 360f, .45f, new Color(.75f, .62f, .55f), null, false);
            // war banners (crimson triple banner on the parapet)
            if (i % 2 == 1) P("d_banner_triple_red", r, new Vector3(s * (Inner + 0.2f), 0.4f, z), yawIn, 2.6f, new Color(.75f, .45f, .4f));
        }
        if (i % 2 == 0) { P("d_sword_shield_broken", r, new Vector3(-6.6f, 0f, z + 4f), 90f, 1.1f, charred); }
    }

    // ------------------------------------------------------------------ Enchanted Forest: dense magical growth, bioluminescence
    private static void Forest(Transform r, RogueliteLook look, int i, float z)
    {
        Color leaf = new Color(.5f, .85f, .72f), lum = new Color(.35f, 1f, .85f);
        for (int s = -1; s <= 1; s += 2)
        {
            for (int k = 0; k < 4; k++)
            {
                float tx = s * (12.5f + H(i, k, s) * 6f), tz = z - 7f + k * 4.5f + (H(i, k, s + 1) - .5f) * 2f;
                P(H(i, k, s + 2) > .5f ? "x_trees_B_large" : "x_trees_A_large", r, new Vector3(tx, 0f, tz), H(i, k, s + 3) * 360f, 3.6f + H(i, k, s + 4) * 1.4f, leaf);
            }
            // giant glowing "pines" deeper in the woods
            if (H(i, 9, s) > .4f) P("h_tree_pine_yellow_large", r, new Vector3(s * (17f + H(i, 10, s) * 6f), 0f, z + (H(i, 11, s) - .5f) * 10f), H(i, 12, s) * 360f, 10f, new Color(.4f, .9f, .85f), new Color(.02f, .12f, .1f));
            // bioluminescent fern clusters along the wall line
            for (int k = 0; k < 3; k++)
                P(k % 2 == 0 ? "x_waterplant_B" : "x_waterplant_A", r, new Vector3(s * (6.6f + H(i, k, s + 20) * .4f), 0f, z - 5f + k * 5f), H(i, k, s + 21) * 360f, .8f, lum, new Color(.05f, .35f, .3f), false);
            // lantern shrines (mystical structures)
            if ((i + (s > 0 ? 0 : 1)) % 2 == 0)
            {
                Transform l = P("h_post_lantern", r, new Vector3(s * 6.75f, 0f, z + 4.5f), s > 0 ? -90f : 90f, 2.8f, new Color(.6f, .75f, .7f), new Color(.1f, .4f, .35f));
                if (l != null) Fire(r, new Vector3(s * 6.4f, 2.3f, z + 4.5f), .6f, i % 2 == 0, lum, 6f);
            }
        }
    }

    // ------------------------------------------------------------------ Forgotten Dungeon: cells, torches, clutter, shadows
    private static void Dungeon(Transform r, RogueliteLook look, int i, float z)
    {
        Color stone = new Color(.8f, .78f, .76f), wood = new Color(.85f, .78f, .7f);
        for (int s = -1; s <= 1; s += 2)
        {
            float yawIn = s > 0 ? -90f : 90f;
            // iron cell gates in front of the cell niches
            for (int c = 0; c < 2; c++)
            {
                float cz = z - 3.5f + c * 7f;
                P("d_wall_gated", r, new Vector3(s * (Inner - 0.05f), 0f, cz), yawIn, 3.2f, stone);
            }
            // mounted torches (flame particles; the shadow-casting light is added once per room below)
            float tz = z + s * 3.5f;
            if (P("d_torch_mounted", r, new Vector3(s * (Inner - 0.2f), 1.75f, tz), yawIn, .9f, wood) != null)
                Fire(r, new Vector3(s * (Inner - 0.42f), 2.62f, tz), .8f, false, Color.white);
            // clutter against the walls between the cells
            string[] clutter = { "d_barrel_large", "d_crates_stacked", "d_shelves", "d_keg", "d_trunk_large_A" };
            float cz2 = z + (H(i, 5, s) - .5f) * 3f;
            string pick = clutter[(int)(H(i, 6, s) * 4.99f)];
            P(pick, r, new Vector3(s * 6.75f, 0f, cz2 + 6.6f * (H(i, 7, s) > .5f ? 1f : -1f)), yawIn + (H(i, 8, s) - .5f) * 20f, pick == "d_shelves" ? 1.6f : 1.0f, wood);
            if (H(i, 9, s) > .5f) P("h_skull_candle", r, new Vector3(s * 6.65f, 0f, z + (H(i, 10, s) - .5f) * 5f), H(i, 11, s) * 360f, .5f, stone, null, false);
            if (H(i, 12, s) > .6f) P("d_keyring_hanging", r, new Vector3(s * (Inner - 0.05f), 1.6f, z + 1.6f), yawIn, .6f, stone);
            P(s > 0 ? "d_banner_patternB_blue" : "d_banner_red", r, new Vector3(s * (Inner - 0.05f), 1.3f, z - 6.2f), yawIn, 2.1f, new Color(.7f, .65f, .7f));
        }
        // stone columns at the room seams and rubble
        P("h_pillar", r, new Vector3(-7.0f, 0f, z - 7.2f), 0f, 4.4f, stone);
        P("h_pillar", r, new Vector3(7.0f, 0f, z - 7.2f), 0f, 4.4f, stone);
        if (i > 0 && H(i, 40) > .5f) P("d_rubble_half", r, new Vector3((H(i, 41) > .5f ? 1 : -1) * 6.9f, 0f, z + 5f), H(i, 42) * 360f, .9f, stone);
        // shadowed torchlight: one shadow-casting torch per room, alternating sides
        int ts = i % 2 == 0 ? 1 : -1;
        Fire(r, new Vector3(ts * (Inner - 0.45f), 2.45f, z), .9f, true, new Color(1f, .62f, .3f), 9f, i % 2 == 0);   // shadowed every other room
    }

    // ------------------------------------------------------------------ Skybound Kingdom: floating architecture, clouds, height
    private static void Sky(Transform r, RogueliteLook look, int i, float z)
    {
        Color cloud = new Color(1f, 1f, 1f);
        for (int s = -1; s <= 1; s += 2)
        {
            // cloud banks far below and level with the walkway
            for (int k = 0; k < 2; k++)
                // clouds stay well clear of the walkway: below the deck and at least ~16 m out (cloud meshes are ~1.5x wider than tall)
                P(k == 0 ? "x_cloud_big" : "x_cloud_small", r, new Vector3(s * (22f + H(i, k, s) * 18f), -16f + H(i, k, s + 1) * 9f, z + (H(i, k, s + 2) - .5f) * 14f), H(i, k, s + 3) * 360f, 4f + H(i, k, s + 4) * 4f, cloud, new Color(.18f, .2f, .24f), false);
            // floating islands with castles and towers
            if (H(i, 10, s) > .45f)
            {
                Vector3 c = new Vector3(s * (24f + H(i, 11, s) * 18f), -6f + H(i, 12, s) * 10f, z + (H(i, 13, s) - .5f) * 10f);
                P("x_hill_single_A", r, c + Vector3.down * 2.5f, H(i, 14, s) * 360f, 3.5f, new Color(.85f, .95f, .8f));
                P("x_mountain_C", r, c + Vector3.down * 7f, 180f, 5f, new Color(.75f, .72f, .7f));
                string b = H(i, 15, s) > .66f ? "x_building_castle_red" : H(i, 15, s) > .33f ? "x_building_church_blue" : "x_building_tower_B_blue";
                P(b, r, c + Vector3.down * 1.2f, H(i, 16, s) * 360f, 7f + H(i, 17, s) * 4f, new Color(.95f, .95f, 1f));
            }
            // pennants on the balustrade
            if (i % 2 == 0) P("x_flag_red", r, new Vector3(s * (Inner + 0.6f), 0.4f, z + 4f), s > 0 ? -90f : 90f, 1.5f, new Color(.6f, .75f, 1f));
        }
    }

    // ------------------------------------------------------------------ Frozen Wasteland: snowbound ruins, ice, cold peaks
    private static void Frozen(Transform r, RogueliteLook look, int i, float z)
    {
        Color snow = new Color(.9f, .95f, 1.05f), ice = new Color(.7f, .88f, 1.08f), frostTree = new Color(.95f, 1.05f, 1.2f);
        for (int s = -1; s <= 1; s += 2)
        {
            if (H(i, 1, s) > .3f)
                P("x_mountain_" + "ABC"[(int)(H(i, 2, s) * 2.99f)], r, new Vector3(s * (20f + H(i, 3, s) * 14f), -1f, z + (H(i, 4, s) - .5f) * 12f), H(i, 5, s) * 360f, 14f + H(i, 6, s) * 10f, snow);
            for (int k = 0; k < 2; k++)
                P(k == 0 ? "h_tree_dead_large" : "h_tree_dead_medium", r, new Vector3(s * (10f + H(i, k, s + 7) * 5f), 0f, z - 4f + k * 8f + (H(i, k, s + 8) - .5f) * 2f), H(i, k, s + 9) * 360f, 4.5f + H(i, k, s + 10) * 2f, frostTree);
            // frost-bitten ruins at the wall line
            if (H(i, 12, s) > .5f) P("d_pillar_decorated", r, new Vector3(s * 6.8f, 0f, z + (H(i, 13, s) - .5f) * 9f), s > 0 ? -90f : 90f, 2.6f, ice);
            for (int k = 0; k < 2; k++) P("x_rock_single_" + "ACE"[k], r, new Vector3(s * (6.7f + H(i, k, s + 14) * .3f), 0f, z - 3f + k * 6f), H(i, k, s + 15) * 360f, .5f + H(i, k, s + 16) * .4f, ice, null, false);
            if (H(i, 18, s) > .55f) P("h_gravemarker_A", r, new Vector3(s * 6.7f, 0f, z + 5.5f), s > 0 ? -90f : 90f, 1.1f, snow);
        }
    }

    /// <summary>Far scenery around the whole realm (beyond the end caps) so the horizon is never empty.</summary>
    private static void Vista(Transform holder, RogueliteLook look, int rooms)
    {
        float end = (rooms - 1) * RogueliteWorldBuilder.RoomSize;
        Color tint = look.biome == "InfernalArena" ? new Color(.35f, .27f, .25f) : look.biome == "FrozenWasteland" ? new Color(.9f, .95f, 1.05f) : look.biome == "SkyboundKingdom" ? new Color(1f, 1f, 1f) : new Color(.6f, .7f, .6f);
        Color? em = look.biome == "InfernalArena" ? (Color?)new Color(.3f, .07f, 0f) : null;
        if (look.biome == "ForgottenDungeon") return;   // enclosed: no horizon
        string kind = look.biome == "SkyboundKingdom" ? "x_cloud_big" : "x_mountain_" ;
        for (int k = 0; k < 6; k++)
        {
            float a = -60f + k * 24f;
            Vector3 dir = Quaternion.Euler(0, a, 0) * Vector3.forward;
            for (int end2 = 0; end2 < 2; end2++)
            {
                Vector3 c = end2 == 0 ? new Vector3(0, 0, end + 10f) + dir * (45f + H(k, end2) * 25f) : new Vector3(0, 0, -10f) - dir * (45f + H(k, end2 + 2) * 25f);
                string n = kind == "x_mountain_" ? kind + "ABC"[k % 3] : kind;
                P(n, holder, new Vector3(c.x, look.biome == "SkyboundKingdom" ? -18f : -3f, c.z), H(k, 5) * 360f, look.biome == "SkyboundKingdom" ? 12f : 14f + H(k, end2 + 6) * 8f, tint, em, false);
            }
        }
    }

    // =================================================================== hub
    public static void Hub(Transform root, RogueliteLook look)
    {
        if (!Enabled) return;
        var r = new GameObject("P4_HubDressing").transform;
        r.SetParent(root, false);
        Color stone = new Color(.85f, .84f, .82f), gold = new Color(1f, .86f, .6f), wood = new Color(.85f, .78f, .7f);
        // banners and mounted torches on the inner face of the outer walls (between buttresses)
        for (int s = 0; s < 4; s++)
        {
            Quaternion q = Quaternion.Euler(0, s * 90, 0);
            for (int k = 0; k < 6; k++)
            {
                Vector3 p = q * new Vector3(-10f + k * 4f, 0, 13.85f);
                float yaw = s * 90f + 180f;
                if (s == 0 && k >= 1 && k <= 4) continue;              // north: the portal arc
                if (k % 2 == 0) P("d_banner_patternB_blue", r, p + Vector3.up * 1.2f, yaw, 2.6f, new Color(.6f, .7f, 1f));
                else
                {
                    P("d_torch_mounted", r, p + Vector3.up * 1.9f, yaw, .85f, wood);
                    Fire(r, q * new Vector3(-10f + k * 4f, 2.75f, 13.45f), .8f, s == 2, new Color(1f, .65f, .35f), 9f);
                }
            }
        }
        // sanctuary furniture: offerings at the crystal, relic stands, an armory corner
        P("d_sword_shield_gold", r, new Vector3(-12.6f, 0f, -12.6f), 45f, 1.6f, gold);
        P("d_coin_stack_large", r, new Vector3(12.3f, 0f, -12.3f), -45f, .9f, gold, new Color(.12f, .08f, .01f));
        P("d_barrel_small_stack", r, new Vector3(13f, 0f, -9.5f), -90f, 1.2f, wood);
        P("d_crates_stacked", r, new Vector3(-13f, 0f, -9.3f), 90f, 1.5f, wood);
        P("h_shrine_candles", r, new Vector3(-12.8f, 0f, 6.5f), 90f, 1.6f, stone);
        P("h_shrine_candles", r, new Vector3(12.8f, 0f, 6.5f), -90f, 1.6f, stone);
        for (int k = 0; k < 8; k++)
        {
            float a = (200f + k * 20f) * Mathf.Deg2Rad;
            P("d_candle_triple", r, new Vector3(Mathf.Cos(a) * 3.4f, 0.0f, Mathf.Sin(a) * 3.4f), k * 40f, .45f, stone, null, false);
        }
        // the world beyond the walls: peaks, a ruined keep and drifting clouds
        for (int k = 0; k < 10; k++)
        {
            float a = k * 36f + 10f;
            Vector3 d = Quaternion.Euler(0, a, 0) * Vector3.forward;
            P("x_mountain_" + "ABC"[k % 3], r, d * (70f + H(k, 1) * 20f) + Vector3.down * 4f, H(k, 2) * 360f, 11f + H(k, 3) * 6f, new Color(.3f, .3f, .4f), null, false);
        }
        P("x_building_tower_A_red", r, new Vector3(-30f, -1f, 36f), 30f, 13f, new Color(.55f, .55f, .62f), null, false);
        P("x_building_tower_B_blue", r, new Vector3(34f, -1f, 30f), -20f, 14f, new Color(.6f, .6f, .7f), null, false);
        P("x_building_castle_red", r, new Vector3(0f, -2f, -48f), 180f, 20f, new Color(.5f, .5f, .58f), null, false);
        // crystal glory: a slow light pulse and a column of rising light motes
        var pulse = new GameObject("CrystalPulseLight", typeof(Light)).GetComponent<Light>();
        pulse.transform.SetParent(r, false); pulse.transform.localPosition = new Vector3(0, 3.2f, 0);
        pulse.type = LightType.Point; pulse.color = look.glowColor; pulse.range = 12f; pulse.intensity = 1.1f; pulse.shadows = LightShadows.None;
        var f = pulse.gameObject.AddComponent<RogueliteFlicker>(); f.baseIntensity = 1.1f; f.amount = 0.35f; f.speed = 1.2f;
        var beam = RogueliteParticles.Create(r, "CrystalBeam", new Vector3(0, 1.5f, 0), true, 120);
        beam.shape = RogueliteParticles.Shape.Box; beam.boxSize = new Vector3(.9f, .2f, .9f); beam.rate = 30; beam.lifetime = new Vector2(2.5f, 4f);
        beam.size = new Vector2(.03f, .08f); beam.velocity = Vector3.up * 2.2f; beam.velocityRandom = new Vector3(.15f, .3f, .15f); beam.swirl = .3f;
        beam.color = RogueliteParticles.Fade(Color.Lerp(look.glowColor, Color.white, .3f));
        BatchProps(r);
    }

    /// <summary>Flanking torches and themed offerings at each realm gate (gate-local frame: +Z faces the sanctuary centre).</summary>
    public static void PortalDressing(Transform gate, string biome)
    {
        if (!Enabled) return;
        Color stone = new Color(.85f, .84f, .82f);
        for (int s = -1; s <= 1; s += 2)
        {
            Transform t = P("d_torch_lit", gate, gate.TransformPoint(new Vector3(s * 2.3f, 0f, 0.7f)), gate.eulerAngles.y, 1.5f, new Color(.85f, .8f, .75f));
            if (t != null) Fire(gate, gate.TransformPoint(new Vector3(s * 2.3f, 1.55f, 0.7f)), .7f, false, Color.white);
        }
        string offering = biome == "InfernalArena" ? "h_skull_candle" : biome == "EnchantedForest" ? "x_waterplant_B" : biome == "ForgottenDungeon" ? "d_keyring_hanging"
                        : biome == "SkyboundKingdom" ? "x_cloud_small" : biome == "FrozenWasteland" ? "x_rock_single_E" : "d_coin_stack_large";
        P(offering, gate, gate.TransformPoint(new Vector3(1.75f, 0.24f, 0.9f)), gate.eulerAngles.y + 20f, .5f, biome == "FrozenWasteland" ? new Color(.75f, .9f, 1.05f) : stone);
    }
}
