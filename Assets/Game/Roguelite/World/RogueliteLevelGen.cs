using System;
using System.Collections.Generic;
using UnityEngine;

// ---------------------------------------------------------------------------------------------
// Level generator v2 (designed rooms). PURE planning: no scene objects and no UnityEngine.Random, so the plan
// (and therefore every reward id) depends only on (seed, biome, room count). The world builder instantiates
// exactly this plan, and VerifyPlanIds re-plans to prove the ids are stable after a resume.
//
// Reward ids: E:room:n enemy, C:room:n chest, O:room:n objective, B:room:0 boss.
// ---------------------------------------------------------------------------------------------

public enum RoomTemplate { Entry, Hall, Pillars, Lanes, Hazard, Vault, Shrine, Ambush, Boss }
public enum EnemyArchetype { Grunt, Brute, Skirmisher, Caster, Boss }
public enum HazardKind { None, SpikeTrap, LavaPool, Thorns, FloorGap, IcePatch, Blizzard, DartTrap }

public class EnemyPlan
{
    public string id;
    public EnemyArchetype archetype;
    public bool elite;
    public Vector3 pos;
}

public class ChestPlan { public string id; public Vector3 pos; public bool rich; }

public class ObjectivePlan { public string id; public Vector3 pos; }

public class HazardPlan { public HazardKind kind; public Vector3 center; public Vector2 size; }

public class RoomPlan
{
    public int index;
    public RoomTemplate template;
    public readonly List<EnemyPlan> enemies = new List<EnemyPlan>();
    public readonly List<ChestPlan> chests = new List<ChestPlan>();
    public readonly List<ObjectivePlan> objectives = new List<ObjectivePlan>();
    public readonly List<HazardPlan> hazards = new List<HazardPlan>();
    public readonly List<Vector3> pillars = new List<Vector3>();      // solid columns (x, z, radius in y)
    public readonly List<Vector4> blocks = new List<Vector4>();       // solid wall blocks (x, z, width, depth)
    public EnemyPlan boss;
}

public class LevelPlan
{
    public string biome;
    public int seed;
    public int tier;
    public int roomsTotal;
    public int objectivesRequired;
    public float enemyCountMult = 1f;     // adaptive-difficulty: multiplies each room's generated enemy count (1f = unmodified)
    public float hazardDensityMult = 1f;  // adaptive-difficulty: multiplies each hazard room's trap count (1f = unmodified)
    public readonly List<RoomPlan> rooms = new List<RoomPlan>();

    public List<string> RewardIds()
    {
        var ids = new List<string>();
        foreach (RoomPlan r in rooms)
        {
            foreach (EnemyPlan e in r.enemies) ids.Add(e.id);
            if (r.boss != null) ids.Add(r.boss.id);
            foreach (ChestPlan c in r.chests) ids.Add(c.id);
            foreach (ObjectivePlan o in r.objectives) ids.Add(o.id);
        }
        return ids;
    }
}

/// <summary>Deterministic xorshift PRNG (identical on every runtime, unlike System.Random).</summary>
public struct LevelRng
{
    private uint state;
    public LevelRng(uint seed) { state = seed == 0 ? 0x9E3779B9u : seed; Next(); Next(); }
    public uint Next() { state ^= state << 13; state ^= state >> 17; state ^= state << 5; return state; }
    public float Value() { return (Next() & 0xFFFFFF) / 16777216f; }
    public float Range(float a, float b) { return a + (b - a) * Value(); }
    public int Range(int a, int bExclusive) { return bExclusive <= a ? a : a + (int)(Next() % (uint)(bExclusive - a)); }
}

public static class RogueliteLevelGen
{
    public const int DefaultRooms = 8;
    public const int ObjectivesPerRun = 3;
    private const float Half = 6.2f;   // usable half-extent of a 15 m room (walls at +/-7.3)

    public static int BiomeTier(string biome)
    {
        int i = Array.IndexOf(RogueliteSettlement.RealmOrder, biome);
        return i < 0 ? 0 : i;
    }

    public static string ObjectiveName(string biome)
    {
        switch (biome)
        {
            case "InfernalArena": return "Quench the Fire Altars";
            case "EnchantedForest": return "Awaken the Moonstone Shrines";
            case "ForgottenDungeon": return "Free the Chained Prisoners";
            case "SkyboundKingdom": return "Light the Sky Beacons";
            case "FrozenWasteland": return "Rekindle the Frozen Hearths";
            default: return "Recover the Golden Idols";
        }
    }

    public static string ObjectiveItemName(string biome)
    {
        switch (biome)
        {
            case "InfernalArena": return "Fire Altar";
            case "EnchantedForest": return "Moonstone Shrine";
            case "ForgottenDungeon": return "Chained Prisoner";
            case "SkyboundKingdom": return "Sky Beacon";
            case "FrozenWasteland": return "Frozen Hearth";
            default: return "Golden Idol";
        }
    }

    public static string BossName(string biome)
    {
        switch (biome)
        {
            case "InfernalArena": return "Pyrelord Vashkar";
            case "EnchantedForest": return "The Elderthorn";
            case "ForgottenDungeon": return "The Gaoler King";
            case "SkyboundKingdom": return "Tempest Colossus";
            case "FrozenWasteland": return "Rimeheart Matriarch";
            default: return "Guardian of the Sunken Throne";
        }
    }

    public static HazardKind BiomeHazard(string biome, bool secondary)
    {
        switch (biome)
        {
            case "InfernalArena": return LavaPoolOr(secondary, HazardKind.SpikeTrap);
            case "EnchantedForest": return HazardKind.Thorns;
            case "ForgottenDungeon": return secondary ? HazardKind.DartTrap : HazardKind.SpikeTrap;
            case "SkyboundKingdom": return HazardKind.FloorGap;
            case "FrozenWasteland": return secondary ? HazardKind.Blizzard : HazardKind.IcePatch;
            default: return secondary ? HazardKind.SpikeTrap : HazardKind.DartTrap;
        }
    }

    private static HazardKind LavaPoolOr(bool secondary, HazardKind other) { return secondary ? other : HazardKind.LavaPool; }

    /// <summary>Encounter weights per biome: grunt, brute, skirmisher, caster.</summary>
    private static float[] Weights(string biome)
    {
        switch (biome)
        {
            case "InfernalArena": return new[] { 3f, 3f, 1f, 2f };
            case "EnchantedForest": return new[] { 2f, 1f, 3f, 2f };
            case "ForgottenDungeon": return new[] { 3f, 2f, 2f, 1f };
            case "SkyboundKingdom": return new[] { 2f, 1f, 2f, 3f };
            case "FrozenWasteland": return new[] { 2f, 3f, 1f, 2f };
            default: return new[] { 4f, 1f, 2f, 1f };
        }
    }

    public static LevelPlan Plan(int seed, string biome, int roomsTotal, float enemyCountMult = 1f, float hazardDensityMult = 1f)
    {
        var plan = new LevelPlan { biome = biome, seed = seed, tier = BiomeTier(biome), roomsTotal = Mathf.Clamp(roomsTotal, 6, 12), objectivesRequired = ObjectivesPerRun, enemyCountMult = enemyCountMult, hazardDensityMult = hazardDensityMult };
        var rng = new LevelRng(RogueliteItems.Hash("lvl2/" + biome + "/" + seed));

        // Middle rooms (1 .. n-2): guarantee a hazard room, a vault and enough shrine rooms for the objectives; fill the rest.
        int middle = plan.roomsTotal - 2;
        var templates = new List<RoomTemplate> { RoomTemplate.Hazard, RoomTemplate.Vault };
        RoomTemplate[] fill = { RoomTemplate.Hall, RoomTemplate.Pillars, RoomTemplate.Lanes, RoomTemplate.Ambush, RoomTemplate.Hazard };
        while (templates.Count < middle) templates.Add(fill[rng.Range(0, fill.Length)]);
        // Shuffle (Fisher-Yates) then mark objective rooms.
        for (int i = templates.Count - 1; i > 0; i--) { int j = rng.Range(0, i + 1); var t = templates[i]; templates[i] = templates[j]; templates[j] = t; }
        var objectiveRooms = new HashSet<int>();
        while (objectiveRooms.Count < Mathf.Min(ObjectivesPerRun, middle)) objectiveRooms.Add(1 + rng.Range(0, middle));

        for (int i = 0; i < plan.roomsTotal; i++)
        {
            var room = new RoomPlan { index = i };
            room.template = i == 0 ? RoomTemplate.Entry : i == plan.roomsTotal - 1 ? RoomTemplate.Boss : templates[i - 1];
            if (objectiveRooms.Contains(i) && room.template != RoomTemplate.Vault) room.template = room.template == RoomTemplate.Hazard ? RoomTemplate.Hazard : RoomTemplate.Shrine;
            PlanRoom(plan, room, ref rng, objectiveRooms.Contains(i));
            plan.rooms.Add(room);
        }
        return plan;
    }

    private static void PlanRoom(LevelPlan plan, RoomPlan room, ref LevelRng rng, bool hasObjective)
    {
        float z = room.index * RogueliteWorldBuilder.RoomSize;
        var taken = new List<Vector3>();   // (x, z, radius) keep-out discs
        taken.Add(new Vector3(0, z - 6.5f, 2.2f));   // doorway in
        taken.Add(new Vector3(0, z + 6.5f, 2.2f));   // doorway out
        if (room.index == 0) taken.Add(new Vector3(0, z, 3.2f));   // spawn

        // ---- layout
        switch (room.template)
        {
            case RoomTemplate.Pillars:
                for (int gx = -1; gx <= 1; gx += 2)
                    for (int gz = -1; gz <= 1; gz += 2)
                        AddPillar(room, taken, new Vector3(gx * 3.6f, z + gz * 3.2f, 0.75f));
                break;
            case RoomTemplate.Lanes:
                room.blocks.Add(new Vector4(0, z, 3.2f, 7.5f));      // central wall splits the room into two lanes
                taken.Add(new Vector3(0, z, 4.2f));
                break;
            case RoomTemplate.Shrine:
                AddPillar(room, taken, new Vector3(-4.8f, z - 4.5f, 0.6f));
                AddPillar(room, taken, new Vector3(4.8f, z - 4.5f, 0.6f));
                AddPillar(room, taken, new Vector3(-4.8f, z + 4.5f, 0.6f));
                AddPillar(room, taken, new Vector3(4.8f, z + 4.5f, 0.6f));
                break;
            case RoomTemplate.Vault:
                room.blocks.Add(new Vector4(-4.6f, z + 1.5f, 3.6f, .9f));
                room.blocks.Add(new Vector4(4.6f, z + 1.5f, 3.6f, .9f));
                taken.Add(new Vector3(-4.6f, z + 1.5f, 2.2f));
                taken.Add(new Vector3(4.6f, z + 1.5f, 2.2f));
                break;
            case RoomTemplate.Ambush:
                AddPillar(room, taken, new Vector3(rng.Range(-4f, -2f), z + rng.Range(-2f, 2f), 0.9f));
                AddPillar(room, taken, new Vector3(rng.Range(2f, 4f), z + rng.Range(-2f, 2f), 0.9f));
                break;
            case RoomTemplate.Boss:
                for (int k = 0; k < 6; k++)
                {
                    float a = k * Mathf.PI / 3f;   // 0, 60, 120 ... degrees: the 90 degree slot (extraction shrine) stays free
                    AddPillar(room, taken, new Vector3(Mathf.Cos(a) * 5.6f, z + Mathf.Sin(a) * 5.2f, 0.55f));
                }
                break;
        }

        // ---- hazards (biome specific)
        if (room.template == RoomTemplate.Hazard || (room.template == RoomTemplate.Lanes && rng.Value() < .5f) || (room.template == RoomTemplate.Boss && plan.tier >= 2))
        {
            HazardKind main = BiomeHazard(plan.biome, false), second = BiomeHazard(plan.biome, true);
            int count = Mathf.Max(0, Mathf.RoundToInt((room.template == RoomTemplate.Hazard ? 3 : 2) * plan.hazardDensityMult));
            for (int k = 0; k < count; k++)
            {
                HazardKind kind = k == 1 ? second : main;
                Vector2 size = kind == HazardKind.FloorGap ? new Vector2(rng.Range(2.2f, 3.2f), rng.Range(2.4f, 3.4f))
                             : kind == HazardKind.Blizzard ? new Vector2(6f, 5f)
                             : kind == HazardKind.DartTrap ? new Vector2(12.5f, 1.2f)
                             : new Vector2(rng.Range(2f, 3.2f), rng.Range(2f, 3.2f));
                Vector3 c;
                if (kind == HazardKind.DartTrap) c = new Vector3(0, 0, z + rng.Range(-3f, 3f));
                else if (!FindSpot(ref rng, taken, z, Mathf.Max(size.x, size.y) * .5f + .4f, out c)) continue;
                if (room.template == RoomTemplate.Boss && kind == HazardKind.FloorGap) kind = HazardKind.SpikeTrap;   // no pits in boss arenas
                room.hazards.Add(new HazardPlan { kind = kind, center = c, size = size });
                if (kind != HazardKind.DartTrap && kind != HazardKind.Blizzard) taken.Add(new Vector3(c.x, c.z, Mathf.Max(size.x, size.y) * .5f + .3f));
            }
        }

        // ---- objective
        int objOrdinal = 0;
        if (hasObjective)
        {
            Vector3 p;
            if (room.template == RoomTemplate.Shrine) p = new Vector3(0, 0, z + 1.5f);
            else FindSpot(ref rng, taken, z, 1.4f, out p);
            room.objectives.Add(new ObjectivePlan { id = "O:" + room.index + ":" + objOrdinal++, pos = p });
            taken.Add(new Vector3(p.x, p.z, 1.6f));
        }

        // ---- boss
        if (room.template == RoomTemplate.Boss)
        {
            room.boss = new EnemyPlan { id = "B:" + room.index + ":0", archetype = EnemyArchetype.Boss, pos = new Vector3(0, 0, z + 2f) };
            taken.Add(new Vector3(0, z + 2f, 2.5f));
        }

        // ---- enemies
        int enemyCount;
        switch (room.template)
        {
            case RoomTemplate.Entry: enemyCount = 0; break;
            case RoomTemplate.Ambush: enemyCount = 4 + (plan.tier >= 3 ? 1 : 0); break;
            case RoomTemplate.Boss: enemyCount = plan.tier >= 2 ? 2 : 0; break;
            case RoomTemplate.Vault: enemyCount = 2; break;
            case RoomTemplate.Shrine: enemyCount = 2; break;
            case RoomTemplate.Hazard: enemyCount = 1 + rng.Range(0, 2); break;
            default: enemyCount = 2 + rng.Range(0, 2) + (room.index >= 4 ? 1 : 0); break;
        }
        enemyCount = Mathf.Max(0, Mathf.RoundToInt(enemyCount * plan.enemyCountMult));
        float[] w = Weights(plan.biome);
        int enemyOrdinal = 0;
        for (int k = 0; k < enemyCount; k++)
        {
            Vector3 p;
            if (!FindSpot(ref rng, taken, z, 1.1f, out p)) continue;
            EnemyArchetype arch = room.template == RoomTemplate.Boss ? EnemyArchetype.Skirmisher : Pick(ref rng, w);
            bool elite = room.template != RoomTemplate.Boss && room.index >= 3 && rng.Value() < .12f + plan.tier * .03f;
            room.enemies.Add(new EnemyPlan { id = "E:" + room.index + ":" + enemyOrdinal++, archetype = arch, elite = elite, pos = p });
            taken.Add(new Vector3(p.x, p.z, 1.2f));
        }

        // ---- chests
        int chestCount = room.template == RoomTemplate.Vault ? 3 : room.template == RoomTemplate.Entry || room.template == RoomTemplate.Boss ? 0 : rng.Value() < .55f ? 1 : 0;
        int chestOrdinal = 0;
        for (int k = 0; k < chestCount; k++)
        {
            Vector3 p;
            if (room.template == RoomTemplate.Vault) p = new Vector3((k - 1) * 3.2f, 0, z + 4.3f);
            else if (!FindSpot(ref rng, taken, z, 1.1f, out p)) continue;
            room.chests.Add(new ChestPlan { id = "C:" + room.index + ":" + chestOrdinal++, pos = p, rich = room.template == RoomTemplate.Vault });
            taken.Add(new Vector3(p.x, p.z, 1.2f));
        }
    }

    private static void AddPillar(RoomPlan room, List<Vector3> taken, Vector3 xzr)
    {
        room.pillars.Add(xzr);
        taken.Add(new Vector3(xzr.x, xzr.y, xzr.z + 0.9f));
    }

    private static EnemyArchetype Pick(ref LevelRng rng, float[] w)
    {
        float total = 0; for (int i = 0; i < w.Length; i++) total += w[i];
        float r = rng.Range(0f, total);
        for (int i = 0; i < w.Length; i++) { if (r < w[i]) return (EnemyArchetype)i; r -= w[i]; }
        return EnemyArchetype.Grunt;
    }

    /// <summary>Rejection-samples a free ground point in the room (deterministic: fixed number of attempts).</summary>
    private static bool FindSpot(ref LevelRng rng, List<Vector3> taken, float roomZ, float radius, out Vector3 pos)
    {
        for (int attempt = 0; attempt < 24; attempt++)
        {
            float x = rng.Range(-Half + radius, Half - radius), zz = roomZ + rng.Range(-Half + radius, Half - radius);
            bool ok = true;
            for (int i = 0; i < taken.Count && ok; i++)
            {
                float dx = taken[i].x - x, dz = taken[i].y - zz, rr = taken[i].z + radius;
                if (dx * dx + dz * dz < rr * rr) ok = false;
            }
            if (ok) { pos = new Vector3(x, 0, zz); return true; }
        }
        pos = new Vector3(0, 0, roomZ);
        return false;
    }

    // ------------------------------------------------------------------ reward values (scale with realm tier and depth)
    public static void EnemyStats(EnemyArchetype a, bool elite, int tier, int depth, out int health, out int damage, out float speed, out int gold, out int xp, out int shards)
    {
        float t = 1f + tier * .28f + depth * .04f;
        switch (a)
        {
            case EnemyArchetype.Brute: health = 150; damage = 16; speed = 1.6f; gold = 20; xp = 26; break;
            case EnemyArchetype.Skirmisher: health = 55; damage = 7; speed = 3.6f; gold = 11; xp = 16; break;
            case EnemyArchetype.Caster: health = 60; damage = 11; speed = 2.0f; gold = 15; xp = 20; break;
            case EnemyArchetype.Boss: health = 900; damage = 22; speed = 2.4f; gold = 160; xp = 220; break;
            default: health = 80; damage = 9; speed = 2.2f; gold = 13; xp = 16; break;
        }
        health = Mathf.RoundToInt(health * t * (elite ? 1.7f : 1f));
        damage = Mathf.RoundToInt(damage * (1f + tier * .2f) * (elite ? 1.25f : 1f));
        gold = Mathf.RoundToInt(gold * (1f + tier * .35f) * (elite ? 2f : 1f));
        xp = Mathf.RoundToInt(xp * (1f + tier * .3f) * (elite ? 1.8f : 1f));
        shards = a == EnemyArchetype.Boss ? 3 + tier : elite ? 1 : 0;
    }

    public static void ChestRewards(int tier, int depth, bool rich, uint hash, out int gold, out int xp)
    {
        gold = Mathf.RoundToInt((20 + (int)(hash % 26u) + depth * 3) * (1f + tier * .35f) * (rich ? 1.8f : 1f));
        xp = Mathf.RoundToInt(10 * (1f + tier * .3f));
    }

    public static void ObjectiveRewards(int tier, out int gold, out int xp, out int shards)
    {
        gold = Mathf.RoundToInt(30 * (1f + tier * .35f));
        xp = Mathf.RoundToInt(40 * (1f + tier * .3f));
        shards = 1;
    }
}
