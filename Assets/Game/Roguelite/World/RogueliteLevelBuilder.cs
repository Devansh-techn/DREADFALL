using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Instantiates a RogueliteLevelGen plan (designed rooms, v2): room shells (named like the P3 corridor so the biome art dresses
/// them), template structures, biome hazards, objectives, enemies by archetype, the realm boss, chests with seeded loot, the
/// extraction shrine and the camera ceiling. Reward ids come only from the plan; VerifyPlan proves a re-plan gives the same ids.
/// </summary>
public static class RogueliteLevelBuilder
{
    private const float Size = RogueliteWorldBuilder.RoomSize;
    public static LevelPlan LastPlan { get; private set; }

    public static void Build(RunStateData run)
    {
        float t0 = Time.realtimeSinceStartup;
        RogueliteWorldBuilder.BeginWorld();
        RogueliteEnemy.KeepOut.Clear();
        RogueliteLook look = RogueliteLook.For(run.biome);
        RogueliteWorldBuilder.CurrentLook = look;
        RogueliteWorldBuilder.SetupMaterials(look);
        RogueliteWorldBuilder.ApplyLighting(look);
        Transform root = RogueliteWorldBuilder.root.transform;

        LevelPlan plan = RogueliteLevelGen.Plan(run.seed, run.biome, run.roomsTotal, run.enemyCountMult, run.hazardDensityMult);
        LastPlan = plan;
        int rooms = plan.roomsTotal;
        var spawned = new List<string>();
        var holes = new List<Rect>();
        var completed = new HashSet<string>();
        var m = RogueliteGameManager.Instance;
        if (m != null && m.Profile != null && m.Profile.expedition.runId == run.runId)
            foreach (RewardEventData ev in m.Profile.expedition.events) completed.Add(ev.id);

        foreach (RoomPlan room in plan.rooms)
        {
            float z = room.index * Size;
            holes.Clear();
            foreach (HazardPlan h in room.hazards)
                if (h.kind == HazardKind.FloorGap) holes.Add(new Rect(h.center.x - h.size.x * .5f, h.center.z - h.size.y * .5f, h.size.x, h.size.y));
            BuildFloor(room.index, z, holes);
            RogueliteWorldBuilder.Cube("RoomLeftWall_" + room.index, new Vector3(-7.7f, 1.4f, z), new Vector3(.8f, 3.8f, 15), RogueliteWorldBuilder.wallMat);
            RogueliteWorldBuilder.Cube("RoomRightWall_" + room.index, new Vector3(7.7f, 1.4f, z), new Vector3(.8f, 3.8f, 15), RogueliteWorldBuilder.wallMat);
            if (room.index > 0) RogueliteWorldBuilder.Cube("RoomGate_" + room.index, new Vector3(0, 3.3f, z - 7.4f), new Vector3(4.5f, .6f, .7f), RogueliteWorldBuilder.accentMat);

            // Template structures: named Ruin_Prop so the biome kit restyles them in the realm's architecture (pillars, statues, ruins).
            foreach (Vector3 p in room.pillars)
                RogueliteWorldBuilder.Cube("Ruin_Prop", new Vector3(p.x, 1.4f, p.y), new Vector3(p.z * 2f, 2.8f, p.z * 2f), RogueliteWorldBuilder.wallMat);
            foreach (Vector4 b in room.blocks)
                RogueliteWorldBuilder.Cube("Ruin_Prop", new Vector3(b.x, 1.2f, b.y), new Vector3(b.z, 2.4f, b.w), RogueliteWorldBuilder.wallMat);

            foreach (HazardPlan h in room.hazards) BuildHazard(root, look, h, room.index);
            foreach (ObjectivePlan o in room.objectives)
            {
                spawned.Add(o.id);
                BuildObjective(root, look, plan, o, completed.Contains(o.id));
            }
            foreach (EnemyPlan e in room.enemies)
            {
                spawned.Add(e.id);
                if (!completed.Contains(e.id)) SpawnEnemy(plan, e, room.index);
            }
            if (room.boss != null)
            {
                spawned.Add(room.boss.id);
                if (!completed.Contains(room.boss.id)) SpawnEnemy(plan, room.boss, room.index);
                BossArenaDressing(root, look, z);
            }
            foreach (ChestPlan c in room.chests)
            {
                spawned.Add(c.id);
                GameObject chest = RogueliteWorldBuilder.CreateChest(c.pos, c.id);
                var rc = chest.GetComponent<RogueliteChest>();
                int gold, xp;
                RogueliteLevelGen.ChestRewards(plan.tier, room.index, c.rich, RogueliteItems.Hash(run.seed + "/" + c.id), out gold, out xp);
                rc.fixedGold = gold; rc.fixedXp = xp;
                rc.lootCode = RogueliteItems.RollLootCode(run.seed, c.id, plan.tier, room.index, false);
            }
        }

        float endZ = (rooms - 1) * Size;
        RogueliteWorldBuilder.Cube("RoomBackWall", new Vector3(0, 1.4f, -Size * .5f - .4f), new Vector3(16.6f, 3.8f, .8f), RogueliteWorldBuilder.wallMat);
        RogueliteWorldBuilder.Cube("RoomFrontWall", new Vector3(0, 1.4f, endZ + Size * .5f + .4f), new Vector3(16.6f, 3.8f, .8f), RogueliteWorldBuilder.wallMat);
        RogueliteBiomeKit.Dress(root, look, rooms);
        RogueliteWorldBuilder.CameraCeiling(look, rooms);

        RogueliteWorldBuilder.CreatePlayer(new Vector3(0, .1f, 0), false, true);
        var player = ThirdPersonExplorer.Active != null ? ThirdPersonExplorer.Active : Object.FindObjectOfType<ThirdPersonExplorer>();
        if (player != null) player.killPlaneY = -7f;
        // Extraction shrine sits at the back of the guardian's chamber.
        RogueliteWorldBuilder.CreateExtraction(new Vector3(0, 1.5f, endZ + 5.2f), look);
        RogueliteWorldBuilder.CreateHud();

        VerifyPlan(run, spawned);
        RogueliteWorldBuilder.LastBuildStats = RogueliteWorldBuilder.BiomeDisplayName(run.biome) + ": " + rooms + " designed rooms, " + spawned.Count + " reward sources, "
            + RogueliteBiomeKit.LastVertexCount + " environment vertices, built in " + ((Time.realtimeSinceStartup - t0) * 1000f).ToString("F0") + " ms";
        Debug.Log("[Roguelite] " + RogueliteWorldBuilder.LastBuildStats);
    }

    /// <summary>Safeguard: re-plans from the seed and logs an error if the reward ids would differ (they never should).</summary>
    public static bool VerifyPlan(RunStateData run, List<string> spawned)
    {
        List<string> again = RogueliteLevelGen.Plan(run.seed, run.biome, run.roomsTotal, run.enemyCountMult, run.hazardDensityMult).RewardIds();
        bool same = again.Count == spawned.Count;
        var a = new HashSet<string>(again);
        for (int i = 0; same && i < spawned.Count; i++) same = a.Contains(spawned[i]);
        if (!same) Debug.LogError("[Roguelite] Designed-level reward ids are NOT stable for seed " + run.seed + ".");
        Debug.Log("[Roguelite] Reward sources (" + spawned.Count + ", seed " + run.seed + ", designed): " + string.Join(", ", spawned.ToArray()));
        return same;
    }

    // ------------------------------------------------------------------ floor with chasms
    private static void BuildFloor(int index, float z, List<Rect> holes)
    {
        if (holes.Count == 0)
        {
            RogueliteWorldBuilder.Cube("RoomFloor_" + index, new Vector3(0, -.5f, z), new Vector3(15, 1, 15), RogueliteWorldBuilder.floorMat);
            return;
        }
        // Split the 15 x 15 slab into grid cells along every hole edge; keep the cells that are not inside a hole.
        var xs = new List<float> { -7.5f, 7.5f };
        var zs = new List<float> { z - 7.5f, z + 7.5f };
        foreach (Rect r in holes) { xs.Add(Mathf.Clamp(r.xMin, -7.5f, 7.5f)); xs.Add(Mathf.Clamp(r.xMax, -7.5f, 7.5f)); zs.Add(Mathf.Clamp(r.yMin, z - 7.5f, z + 7.5f)); zs.Add(Mathf.Clamp(r.yMax, z - 7.5f, z + 7.5f)); }
        xs.Sort(); zs.Sort();
        int piece = 0;
        for (int i = 0; i + 1 < xs.Count; i++)
            for (int j = 0; j + 1 < zs.Count; j++)
            {
                float w = xs[i + 1] - xs[i], d = zs[j + 1] - zs[j];
                if (w < .01f || d < .01f) continue;
                Vector2 c = new Vector2((xs[i] + xs[i + 1]) * .5f, (zs[j] + zs[j + 1]) * .5f);
                bool inHole = false;
                foreach (Rect r in holes) if (r.Contains(c)) { inHole = true; break; }
                if (inHole) continue;
                RogueliteWorldBuilder.Cube("RoomFloor_" + index + "_" + piece++, new Vector3(c.x, -.5f, c.y), new Vector3(w, 1, d), RogueliteWorldBuilder.floorMat);
            }
    }

    // ------------------------------------------------------------------ hazards
    private static void BuildHazard(Transform root, RogueliteLook look, HazardPlan h, int room)
    {
        var go = new GameObject("Hazard_" + h.kind);
        go.transform.SetParent(root, false);
        go.transform.position = new Vector3(h.center.x, 0, h.center.z);
        int tier = RogueliteLevelGen.BiomeTier(look.biome);
        int dmg = Mathf.RoundToInt((h.kind == HazardKind.LavaPool ? 9 : h.kind == HazardKind.Thorns ? 4 : h.kind == HazardKind.DartTrap ? 12 : 14) * (1f + tier * .15f));
        var b = new RogueliteModelBuilder { uvScale = .5f };
        Transform moving = null, bolt = null;
        Rect area = new Rect(h.center.x - h.size.x * .5f, h.center.z - h.size.y * .5f, h.size.x, h.size.y);
        switch (h.kind)
        {
            case HazardKind.FloorGap:
            {
                // Chasm: the floor colliders have a hole here. Visual: an abyss surface with a stone lip and drifting cloud.
                b.Floor(RogueliteHazardFX.GlowMaterial(new Color(.55f, .7f, .9f) * .35f), new Vector3(0, -2.5f, 0), h.size.x, h.size.y);
                for (int s = -1; s <= 1; s += 2)
                {
                    b.Box(look.trim, Matrix4x4.Translate(new Vector3(0, -.15f, s * (h.size.y * .5f + .08f))), new Vector3(h.size.x + .3f, .3f, .16f), .02f);
                    b.Box(look.trim, Matrix4x4.Translate(new Vector3(s * (h.size.x * .5f + .08f), -.15f, 0)), new Vector3(.16f, .3f, h.size.y), .02f);
                }
                var clouds = RogueliteParticles.Create(go.transform, "Abyss", go.transform.position + Vector3.down * 2f, false, 30);
                clouds.shape = RogueliteParticles.Shape.Box; clouds.boxSize = new Vector3(h.size.x, .5f, h.size.y); clouds.rate = 6; clouds.lifetime = new Vector2(2f, 4f);
                clouds.size = new Vector2(.4f, .9f); clouds.velocity = Vector3.up * .15f; clouds.velocityRandom = new Vector3(.2f, .05f, .2f); clouds.color = RogueliteParticles.Fade(new Color(1f, 1f, 1f, .35f));
                RogueliteEnemy.KeepOut.Add(Inflate(area, .6f));
                b.Build(go.transform, "Chasm", false);
                return;   // no trigger: the fall itself is the hazard (fall damage + return to the room entrance)
            }
            case HazardKind.LavaPool:
                b.Floor(look.liquid != null ? look.liquid : RogueliteHazardFX.GlowMaterial(new Color(1f, .35f, .05f)), new Vector3(0, .03f, 0), h.size.x, h.size.y);
                b.Box(look.wallDark, Matrix4x4.Translate(new Vector3(0, .01f, 0)), new Vector3(h.size.x + .5f, .06f, h.size.y + .5f), .1f);
                var heat = RogueliteParticles.Create(go.transform, "Embers", go.transform.position + Vector3.up * .2f, true, 40);
                heat.shape = RogueliteParticles.Shape.Box; heat.boxSize = new Vector3(h.size.x, .1f, h.size.y); heat.rate = 12; heat.lifetime = new Vector2(.6f, 1.4f);
                heat.size = new Vector2(.04f, .1f); heat.velocity = Vector3.up * 1.4f; heat.velocityRandom = new Vector3(.2f, .4f, .2f); heat.color = RogueliteParticles.Fade(new Color(1f, .5f, .1f));
                Light lava = new GameObject("LavaGlow", typeof(Light)).GetComponent<Light>();
                lava.transform.SetParent(go.transform, false); lava.transform.localPosition = Vector3.up * .8f; lava.type = LightType.Point; lava.color = new Color(1f, .4f, .1f); lava.range = 5f; lava.intensity = 1.5f;
                RogueliteEnemy.KeepOut.Add(area);
                break;
            case HazardKind.Thorns:
                for (int k = 0; k < 9; k++)
                {
                    float px = ((k % 3) - 1) * h.size.x * .32f, pz = ((k / 3) - 1) * h.size.y * .32f;
                    b.Horn(look.wood != null ? look.wood : look.wallDark, Matrix4x4.TRS(new Vector3(px, 0, pz), Quaternion.Euler(-10 + k * 7 % 25, k * 47, 0), Vector3.one), .14f, .9f + (k % 3) * .25f, 25f, 5, 5);
                    b.Horn(look.foliage != null ? look.foliage : look.floorAlt, Matrix4x4.TRS(new Vector3(px + .2f, 0, pz - .15f), Quaternion.Euler(20, k * 31, 15), Vector3.one), .08f, .6f, 40f, 4, 5);
                }
                RogueliteEnemy.KeepOut.Add(area);
                break;
            case HazardKind.IcePatch:
                b.Floor(look.liquid != null ? look.liquid : look.crystal, new Vector3(0, .015f, 0), h.size.x, h.size.y);
                break;
            case HazardKind.Blizzard:
                var snow = RogueliteParticles.Create(go.transform, "Blizzard", go.transform.position + Vector3.up * 2f, false, 160);
                snow.shape = RogueliteParticles.Shape.Box; snow.boxSize = new Vector3(h.size.x, 3f, h.size.y); snow.rate = 70; snow.lifetime = new Vector2(.8f, 1.6f);
                snow.size = new Vector2(.03f, .07f); snow.velocity = new Vector3(5f, -1.5f, 0); snow.velocityRandom = new Vector3(1f, .5f, 1f); snow.color = RogueliteParticles.Fade(new Color(.95f, .97f, 1f, .85f));
                break;
            case HazardKind.SpikeTrap:
            {
                b.Box(look.metal, Matrix4x4.Translate(new Vector3(0, .02f, 0)), new Vector3(h.size.x, .04f, h.size.y), .02f);
                var sb = new RogueliteModelBuilder();
                for (float sx = -h.size.x * .5f + .3f; sx < h.size.x * .5f; sx += .5f)
                    for (float sz = -h.size.y * .5f + .3f; sz < h.size.y * .5f; sz += .5f)
                        sb.Horn(look.metal, Matrix4x4.Translate(new Vector3(sx, 0, sz)), .07f, .45f, 0f, 3, 4);
                var spikes = new GameObject("Spikes").transform;
                spikes.SetParent(go.transform, false);
                spikes.localPosition = new Vector3(0, -.35f, 0);
                sb.Build(spikes, "Spikes", true);
                moving = spikes;
                break;
            }
            case HazardKind.DartTrap:
            {
                // Launchers in both side walls; a bolt crosses the room on a timer. Warning glyphs mark the lane on the floor.
                for (int s = -1; s <= 1; s += 2)
                    b.Box(look.metal, Matrix4x4.Translate(new Vector3(s * 7.1f - h.center.x, 1.1f, 0)), new Vector3(.3f, .5f, .5f), .03f);
                for (float x = -6f; x <= 6f; x += 2f) b.Box(look.rune != null ? look.rune : look.trim, Matrix4x4.Translate(new Vector3(x - h.center.x, .012f, 0)), new Vector3(.6f, .01f, .25f), 0f);
                var boltGo = new GameObject("Bolt");
                boltGo.transform.SetParent(go.transform, false);
                var bb = new RogueliteModelBuilder();
                bb.Cylinder(look.metal, Matrix4x4.TRS(Vector3.zero, Quaternion.Euler(0, 0, 90), Vector3.one), .05f, .05f, -.4f, .4f, 6, true, true);
                bb.Build(boltGo.transform, "Bolt", false);
                go.transform.position = new Vector3(0, 0, h.center.z);
                bolt = boltGo.transform;
                boltGo.SetActive(false);
                break;
            }
        }
        b.Build(go.transform, "HazardVisual", h.kind == HazardKind.SpikeTrap);
        var col = go.AddComponent<BoxCollider>();
        col.isTrigger = true;
        col.center = new Vector3(0, h.kind == HazardKind.Blizzard ? 1.5f : .6f, 0);
        col.size = new Vector3(h.kind == HazardKind.DartTrap ? 14f : h.size.x, h.kind == HazardKind.Blizzard ? 3f : 1.2f, h.size.y);
        var hz = go.AddComponent<RogueliteHazard>();
        hz.Init(h.kind, h.size, dmg, (room * 0.7f + h.center.x * .13f), moving, bolt);
    }

    private static Rect Inflate(Rect r, float by) { return new Rect(r.xMin - by, r.yMin - by, r.width + 2 * by, r.height + 2 * by); }

    // ------------------------------------------------------------------ objectives
    private static void BuildObjective(Transform root, RogueliteLook look, LevelPlan plan, ObjectivePlan o, bool alreadyDone)
    {
        var go = new GameObject("Objective " + o.id);
        go.transform.SetParent(root, false);
        go.transform.position = o.pos;
        var col = go.AddComponent<BoxCollider>();
        col.center = new Vector3(0, .8f, 0); col.size = new Vector3(1.3f, 1.6f, 1.3f);
        var b = new RogueliteModelBuilder { uvScale = .8f };
        // Pedestal shared by every realm, prize themed per realm.
        b.Cylinder(look.trim, Matrix4x4.identity, .75f, .65f, 0f, .25f, 10, true, false);
        b.Cylinder(look.wall, Matrix4x4.Translate(Vector3.up * .25f), .45f, .4f, 0f, .7f, 10, true, false);
        b.Cylinder(look.trim, Matrix4x4.Translate(Vector3.up * .95f), .55f, .55f, 0f, .12f, 10, true, false);
        b.Build(go.transform, "Pedestal", true);
        var prize = new GameObject("ObjectivePrize").transform;
        prize.SetParent(go.transform, false);
        prize.localPosition = Vector3.up * 1.1f;
        var pb = new RogueliteModelBuilder();
        switch (plan.biome)
        {
            case "InfernalArena": pb.Lathe(look.metal, Matrix4x4.identity, new[] { new Vector2(.2f, 0), new Vector2(.35f, .25f), new Vector2(.4f, .35f) }, 10, false); pb.Crystal(RogueliteHazardFX.GlowMaterial(new Color(1f, .4f, .1f)), Matrix4x4.Translate(Vector3.up * .3f), .2f, .5f, 5); break;
            case "EnchantedForest": pb.Crystal(look.crystal, Matrix4x4.identity, .25f, 1.0f, 6); break;
            case "ForgottenDungeon": pb.Box(look.metal, Matrix4x4.identity, new Vector3(.7f, .12f, .12f), .02f); pb.Box(look.metal, Matrix4x4.Translate(Vector3.up * .2f), new Vector3(.12f, .4f, .12f), .02f); break;
            case "SkyboundKingdom": pb.Lathe(look.gold, Matrix4x4.identity, new[] { new Vector2(.12f, 0), new Vector2(.3f, .3f), new Vector2(.15f, .6f) }, 8, true); break;
            case "FrozenWasteland": pb.Lathe(look.metal, Matrix4x4.identity, new[] { new Vector2(.35f, 0), new Vector2(.4f, .2f), new Vector2(.3f, .25f) }, 10, false); pb.Crystal(look.crystal, Matrix4x4.Translate(Vector3.up * .2f), .15f, .45f, 5); break;
            default: pb.Lathe(look.gold, Matrix4x4.identity, new[] { new Vector2(.18f, 0), new Vector2(.12f, .25f), new Vector2(.2f, .45f), new Vector2(.08f, .7f) }, 8, true); break;
        }
        pb.Build(prize, "Prize", true);
        prize.gameObject.AddComponent<RogueliteSpin>().degreesPerSecond = 35f;
        var marker = RogueliteParticles.Create(go.transform, "ObjectiveMarker", o.pos + Vector3.up * 1.4f, true, 40);
        marker.shape = RogueliteParticles.Shape.Sphere; marker.boxSize = Vector3.one * .8f; marker.rate = 10; marker.lifetime = new Vector2(1f, 2f);
        marker.size = new Vector2(.04f, .08f); marker.velocity = Vector3.up * .6f; marker.velocityRandom = Vector3.one * .2f; marker.color = RogueliteParticles.Fade(new Color(1f, .9f, .5f));
        Light l = new GameObject("ObjectiveLight", typeof(Light)).GetComponent<Light>();
        l.transform.SetParent(go.transform, false); l.transform.localPosition = Vector3.up * 2f; l.type = LightType.Point; l.color = new Color(1f, .85f, .45f); l.range = 5f; l.intensity = 1.4f;
        var obj = go.AddComponent<RogueliteObjective>();
        obj.rewardId = o.id; obj.biome = plan.biome;
        RogueliteLevelGen.ObjectiveRewards(plan.tier, out obj.gold, out obj.xp, out obj.shards);
        if (alreadyDone) obj.MarkDone();
    }

    // ------------------------------------------------------------------ enemies and boss
    private static void SpawnEnemy(LevelPlan plan, EnemyPlan e, int room)
    {
        int hp, dmg, gold, xp, shards; float speed;
        RogueliteLevelGen.EnemyStats(e.archetype, e.elite, plan.tier, room, out hp, out dmg, out speed, out gold, out xp, out shards);
        RogueliteEnemy enemy = RogueliteWorldBuilder.CreateEnemy(e.pos, e.id);
        string loot = RogueliteItems.RollLootCode(plan.seed, e.id, plan.tier, room, e.archetype == EnemyArchetype.Boss);
        string name = e.archetype == EnemyArchetype.Boss ? RogueliteLevelGen.BossName(plan.biome) : (e.elite ? "Elite " : "") + e.archetype;
        enemy.Configure(e.archetype, e.elite, hp, dmg, speed, gold, xp, shards, loot, name);
        // Archetype silhouettes on the biome design: brutes are bulky, skirmishers lean, casters robed with a glowing focus, the boss huge.
        Transform t = enemy.transform;
        float s = e.archetype == EnemyArchetype.Boss ? 2.1f : e.archetype == EnemyArchetype.Brute ? 1.3f : e.archetype == EnemyArchetype.Skirmisher ? .85f : 1f;
        Transform visual = t.Find("EnemyVisual");
        if (visual != null) visual.localScale = new Vector3(s * (e.archetype == EnemyArchetype.Brute ? 1.15f : 1f), s, s * (e.archetype == EnemyArchetype.Brute ? 1.15f : 1f));
        var cap = t.GetComponent<CapsuleCollider>();
        if (cap != null) { cap.height = 2.2f * s; cap.radius = .55f * Mathf.Max(1f, s * .9f); cap.center = new Vector3(0, 1.1f * s, 0); }
        Transform bar = t.Find("HealthBar");
        if (bar != null) { bar.localPosition = new Vector3(0, 2.75f * s, 0); if (e.archetype == EnemyArchetype.Boss) bar.gameObject.SetActive(false); }
        RogueliteLook look = RogueliteWorldBuilder.CurrentLook;
        if (e.archetype == EnemyArchetype.Caster || e.elite || e.archetype == EnemyArchetype.Boss)
        {
            Color c = e.archetype == EnemyArchetype.Boss ? new Color(1f, .35f, .15f) : e.elite ? new Color(1f, .8f, .2f) : (look != null ? look.glowColor : Color.cyan);
            var aura = RogueliteParticles.Create(t, "Aura", t.position + Vector3.up * 1.2f * s, true, 40);
            aura.shape = RogueliteParticles.Shape.Sphere; aura.boxSize = Vector3.one * .9f * s; aura.rate = e.archetype == EnemyArchetype.Boss ? 22 : 8; aura.lifetime = new Vector2(.6f, 1.2f);
            aura.size = new Vector2(.04f, .1f); aura.velocity = Vector3.up * .7f; aura.velocityRandom = Vector3.one * .3f; aura.color = RogueliteParticles.Fade(c);
        }
        if (e.archetype == EnemyArchetype.Boss)
        {
            Light l = new GameObject("BossLight", typeof(Light)).GetComponent<Light>();
            l.transform.SetParent(t, false); l.transform.localPosition = Vector3.up * 4f; l.type = LightType.Point; l.color = new Color(1f, .45f, .25f); l.range = 9f; l.intensity = 1.6f;
        }
    }

    private static void BossArenaDressing(Transform root, RogueliteLook look, float z)
    {
        var b = new RogueliteModelBuilder { uvScale = .6f };
        // Ritual circle under the guardian.
        for (int k = 0; k < 16; k++)
        {
            float a = k * Mathf.PI / 8f;
            b.Box(look.rune != null ? look.rune : look.trim, Matrix4x4.TRS(new Vector3(Mathf.Cos(a) * 4.2f, .015f, z + 2f + Mathf.Sin(a) * 4.2f), Quaternion.Euler(0, -k * 22.5f, 0), Vector3.one), new Vector3(.9f, .01f, .22f), 0f);
        }
        b.Cylinder(look.trim, Matrix4x4.Translate(new Vector3(0, 0, z + 2f)), 1.6f, 1.5f, 0f, .08f, 16, true, false);
        b.Build(root, "BossArena", false);
        RogueliteFeedback.CreateLabel(RogueliteLevelGen.BossName(look.biome).ToUpperInvariant(), new Vector3(0, 4.2f, z - 6.8f), new Color(1f, .5f, .3f), .045f, root, true);
    }
}
