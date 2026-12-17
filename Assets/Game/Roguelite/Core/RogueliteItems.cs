using System;
using System.Collections.Generic;
using UnityEngine;

// ---------------------------------------------------------------------------------------------
// Items, equipment and character progression rules (pure C#, no scene access).
//
// A saved item is only (uid, baseId, rarity, level). Every stat is DERIVED from those four values
// by the tables below, so stats can never disagree with the save and old saves pick up balance
// changes automatically. Item codes inside reward events use the compact form "baseId|rarity|level".
// ---------------------------------------------------------------------------------------------

public enum ItemSlot { Weapon = 0, Armor = 1, Trinket = 2 }

public enum ItemRarity { Common = 0, Uncommon = 1, Rare = 2, Epic = 3, Legendary = 4 }

[Serializable]
public class ItemData
{
    public string uid = "";      // unique per profile: "<run id prefix>:<reward id>" for looted items
    public string baseId = "";   // key into RogueliteItems.Bases
    public int rarity;           // ItemRarity
    public int level = 1;        // 1..30
}

/// <summary>Static description of one item base (weapon, armour or trinket type).</summary>
public class ItemBase
{
    public string id;
    public string name;
    public ItemSlot slot;
    public string description;

    // Weapons
    public float damage;          // per hit, before rarity/level/might
    public float swingTime;       // seconds for one attack (lower = faster)
    public float range;           // reach in metres
    public float arc;             // full hit arc in degrees
    public float knockback;       // metres of push on hit
    public float staminaCost;     // per swing

    // Armour
    public int health;            // bonus max health
    public float damageReduction; // 0..0.5
    public float moveSpeed;       // fraction, can be negative

    // Trinkets (fractions)
    public float damageBonus;
    public float goldBonus;
    public float staminaRegenBonus;
    public float healthRegen;     // health per second
}

/// <summary>Final combat numbers for the player, derived from the profile (attributes, upgrades, equipment).</summary>
public class PlayerStats
{
    public int maxHealth;
    public float damage;
    public float swingTime;
    public float range;
    public float arc;
    public float knockback;
    public float attackStaminaCost;
    public float damageReduction;
    public float moveSpeedMultiplier;
    public float maxStamina;
    public float staminaRegen;
    public float healthRegen;
    public float goldMultiplier;
    public int flasks;
    public int dashCharges;
    public string weaponName;
    public string weaponBaseId;
}

/// <summary>A permanent upgrade bought at the Ancient Crystal with banked gold and Ancient Shards.</summary>
public class CrystalUpgrade
{
    public string id;
    public string name;
    public string description;
    public int maxRank;
    public int goldCostBase;
    public int shardCostBase;
}

public static class RogueliteItems
{
    public const int MaxStash = 60;
    public const int MaxItemLevel = 30;
    public const string StarterWeaponId = "longsword";

    public static readonly string[] RarityNames = { "Common", "Uncommon", "Rare", "Epic", "Legendary" };
    public static readonly float[] RarityMultiplier = { 1.00f, 1.12f, 1.26f, 1.42f, 1.60f };
    public static readonly Color[] RarityColors =
    {
        new Color(.82f, .82f, .80f), new Color(.35f, .85f, .40f), new Color(.30f, .60f, 1f), new Color(.72f, .40f, .95f), new Color(1f, .62f, .18f)
    };

    public static readonly Dictionary<string, ItemBase> Bases = BuildBases();

    private static Dictionary<string, ItemBase> BuildBases()
    {
        var d = new Dictionary<string, ItemBase>();
        // Weapons: meaningful trade-offs between speed, damage and reach.
        Add(d, new ItemBase { id = "longsword", name = "Runed Longsword", slot = ItemSlot.Weapon, description = "Balanced blade. Good reach and speed.",
                              damage = 35, swingTime = .45f, range = 2.4f, arc = 145, knockback = .6f, staminaCost = 12 });
        Add(d, new ItemBase { id = "daggers", name = "Twin Daggers", slot = ItemSlot.Weapon, description = "Very fast, short reach, low stamina cost.",
                              damage = 19, swingTime = .24f, range = 1.8f, arc = 95, knockback = .2f, staminaCost = 7 });
        Add(d, new ItemBase { id = "spear", name = "Hunter's Spear", slot = ItemSlot.Weapon, description = "Long, narrow thrust. Hit enemies before they reach you.",
                              damage = 30, swingTime = .42f, range = 3.4f, arc = 45, knockback = .9f, staminaCost = 11 });
        Add(d, new ItemBase { id = "greataxe", name = "Greataxe", slot = ItemSlot.Weapon, description = "Slow, wide, heavy cleave.",
                              damage = 62, swingTime = .72f, range = 2.6f, arc = 150, knockback = 1.2f, staminaCost = 20 });
        Add(d, new ItemBase { id = "warhammer", name = "Warhammer", slot = ItemSlot.Weapon, description = "Slowest swing, highest damage, huge knock-back.",
                              damage = 78, swingTime = .86f, range = 2.4f, arc = 120, knockback = 2.2f, staminaCost = 24 });
        // Armour
        Add(d, new ItemBase { id = "leather", name = "Ranger Leathers", slot = ItemSlot.Armor, description = "Light armour. More health, faster movement.",
                              health = 20, damageReduction = .03f, moveSpeed = .06f });
        Add(d, new ItemBase { id = "chain", name = "Chain Hauberk", slot = ItemSlot.Armor, description = "Medium armour. Solid protection.",
                              health = 40, damageReduction = .08f, moveSpeed = 0f });
        Add(d, new ItemBase { id = "plate", name = "Warden Plate", slot = ItemSlot.Armor, description = "Heavy armour. Most protection, slower movement.",
                              health = 70, damageReduction = .15f, moveSpeed = -.07f });
        // Trinkets
        Add(d, new ItemBase { id = "ember", name = "Ember Charm", slot = ItemSlot.Trinket, description = "Increases weapon damage.", damageBonus = .12f });
        Add(d, new ItemBase { id = "swift", name = "Swiftwind Band", slot = ItemSlot.Trinket, description = "Faster movement and stamina recovery.",
                              moveSpeed = .08f, staminaRegenBonus = .25f });
        Add(d, new ItemBase { id = "vital", name = "Heartstone Amulet", slot = ItemSlot.Trinket, description = "Slowly regenerates health.", healthRegen = 1.2f, health = 10 });
        Add(d, new ItemBase { id = "idol", name = "Gilded Idol", slot = ItemSlot.Trinket, description = "More gold from enemies and chests.", goldBonus = .18f });
        return d;
    }

    private static void Add(Dictionary<string, ItemBase> d, ItemBase b) { d[b.id] = b; }

    public static readonly string[] LootTable = { "daggers", "spear", "greataxe", "warhammer", "longsword", "leather", "chain", "plate", "ember", "swift", "vital", "idol" };

    // ------------------------------------------------------------------ crystal upgrades
    public static readonly CrystalUpgrade[] Upgrades =
    {
        new CrystalUpgrade { id = "flask", name = "Healing Flask", description = "+1 healing flask per expedition (restores 40% health).", maxRank = 3, goldCostBase = 60, shardCostBase = 1 },
        new CrystalUpgrade { id = "dash", name = "Second Wind", description = "+1 dodge charge.", maxRank = 1, goldCostBase = 150, shardCostBase = 2 },
        new CrystalUpgrade { id = "fortune", name = "Treasure Sense", description = "+10% gold per rank from enemies and chests.", maxRank = 3, goldCostBase = 120, shardCostBase = 1 },
        new CrystalUpgrade { id = "vigor", name = "Crystal Vigor", description = "+15 maximum health per rank.", maxRank = 5, goldCostBase = 80, shardCostBase = 1 },
    };

    public static CrystalUpgrade FindUpgrade(string id)
    {
        for (int i = 0; i < Upgrades.Length; i++) if (Upgrades[i].id == id) return Upgrades[i];
        return null;
    }

    public static int UpgradeGoldCost(CrystalUpgrade u, int currentRank) { return u.goldCostBase * (currentRank + 1); }
    public static int UpgradeShardCost(CrystalUpgrade u, int currentRank) { return u.shardCostBase * (currentRank + 1); }

    // ------------------------------------------------------------------ attributes
    public static readonly string[] AttributeIds = { "vitality", "might", "agility" };
    public const int MaxAttributeRank = 20;

    public static string AttributeDescription(string id)
    {
        switch (id)
        {
            case "vitality": return "+10 maximum health per point";
            case "might": return "+5% weapon damage per point";
            case "agility": return "+8 stamina and +2% movement speed per point";
        }
        return "";
    }

    /// <summary>One attribute point per level gained. Spent points are the sum of the three attributes.</summary>
    public static int AttributePointsEarned(int level) { return Mathf.Max(0, level - 1); }
    public static int AttributePointsSpent(PlayerProfileData p) { return p.vitality + p.might + p.agility; }
    public static int AttributePointsAvailable(PlayerProfileData p) { return AttributePointsEarned(p.level) - AttributePointsSpent(p); }

    public static int GetAttribute(PlayerProfileData p, string id)
    {
        switch (id) { case "vitality": return p.vitality; case "might": return p.might; case "agility": return p.agility; }
        return 0;
    }

    public static int GetUpgradeRank(PlayerProfileData p, string id)
    {
        if (p.upgrades == null) return 0;
        for (int i = 0; i < p.upgrades.Count; i++) if (p.upgrades[i] != null && p.upgrades[i].id == id) return p.upgrades[i].rank;
        return 0;
    }

    // ------------------------------------------------------------------ items
    public static ItemBase BaseOf(ItemData item)
    {
        ItemBase b;
        return item != null && item.baseId != null && Bases.TryGetValue(item.baseId, out b) ? b : null;
    }

    public static float Scale(ItemData item)
    {
        int r = Mathf.Clamp(item.rarity, 0, 4);
        return RarityMultiplier[r] * (1f + .04f * (Mathf.Clamp(item.level, 1, MaxItemLevel) - 1));
    }

    public static string DisplayName(ItemData item)
    {
        ItemBase b = BaseOf(item);
        if (b == null) return "Unknown item";
        return RarityNames[Mathf.Clamp(item.rarity, 0, 4)] + " " + b.name;
    }

    public static string EncodeCode(string baseId, int rarity, int level) { return baseId + "|" + rarity + "|" + level; }

    public static bool TryDecodeCode(string code, out string baseId, out int rarity, out int level)
    {
        baseId = ""; rarity = 0; level = 1;
        if (string.IsNullOrEmpty(code) || code.Length > 40) return false;
        string[] parts = code.Split('|');
        if (parts.Length != 3) return false;
        if (!Bases.ContainsKey(parts[0])) return false;
        if (!int.TryParse(parts[1], out rarity) || !int.TryParse(parts[2], out level)) return false;
        if (rarity < 0 || rarity > 4 || level < 1 || level > MaxItemLevel) return false;
        baseId = parts[0];
        return true;
    }

    public static bool IsValidItem(ItemData item)
    {
        if (item == null || string.IsNullOrEmpty(item.uid) || item.uid.Length > 96) return false;
        if (!Bases.ContainsKey(item.baseId ?? "")) return false;
        return item.rarity >= 0 && item.rarity <= 4 && item.level >= 1 && item.level <= MaxItemLevel;
    }

    /// <summary>Stable 32-bit hash (FNV-1a); never string.GetHashCode, which differs between runtimes.</summary>
    public static uint Hash(string s)
    {
        uint h = 2166136261u;
        for (int i = 0; i < s.Length; i++) { h ^= s[i]; h *= 16777619u; }
        return h;
    }

    /// <summary>
    /// Deterministic loot roll for one reward source. Same (seed, rewardId, tier) always gives the same item,
    /// so a resumed expedition offers exactly the same loot. Returns "" when the source drops no item.
    /// </summary>
    public static string RollLootCode(int seed, string rewardId, int biomeTier, int depth, bool boss)
    {
        uint h = Hash(seed.ToString() + "/" + rewardId);
        float dropRoll = (h & 0xFFFF) / 65535f;
        bool chest = rewardId.StartsWith("C:", StringComparison.Ordinal);
        float dropChance = boss ? 1f : chest ? .55f : .12f;
        if (dropRoll > dropChance) return "";
        uint h2 = Hash(rewardId + "#" + seed);
        string baseId = LootTable[(int)(h2 % (uint)LootTable.Length)];
        float r = ((h2 >> 8) & 0xFFFF) / 65535f;
        // Rarity odds improve with biome tier, depth and bosses.
        float luck = biomeTier * .05f + depth * .015f + (boss ? .35f : 0f) + (chest ? .05f : 0f);
        int rarity = r < .02f + luck * .25f ? 4 : r < .08f + luck * .5f ? 3 : r < .25f + luck ? 2 : r < .55f + luck ? 1 : 0;
        if (boss && rarity < 2) rarity = 2;
        int level = Mathf.Clamp(1 + biomeTier * 4 + depth / 2 + (boss ? 2 : 0), 1, MaxItemLevel);
        return EncodeCode(baseId, rarity, level);
    }

    // ------------------------------------------------------------------ derived player stats
    public static ItemData FindItem(PlayerProfileData p, string uid)
    {
        if (p == null || p.stash == null || string.IsNullOrEmpty(uid)) return null;
        for (int i = 0; i < p.stash.Count; i++) if (p.stash[i] != null && p.stash[i].uid == uid) return p.stash[i];
        return null;
    }

    public static ItemData Equipped(PlayerProfileData p, ItemSlot slot)
    {
        if (p == null) return null;
        string uid = slot == ItemSlot.Weapon ? p.equippedWeapon : slot == ItemSlot.Armor ? p.equippedArmor : p.equippedTrinket;
        return FindItem(p, uid);
    }

    public static PlayerStats ComputeStats(PlayerProfileData p)
    {
        PlayerStats s = new PlayerStats();
        ItemData weapon = Equipped(p, ItemSlot.Weapon);
        ItemBase wb = weapon != null ? BaseOf(weapon) : Bases[StarterWeaponId];
        float wscale = weapon != null ? Scale(weapon) : 1f;
        ItemData armor = Equipped(p, ItemSlot.Armor);
        ItemBase ab = armor != null ? BaseOf(armor) : null;
        float ascale = armor != null ? Scale(armor) : 1f;
        ItemData trinket = Equipped(p, ItemSlot.Trinket);
        ItemBase tb = trinket != null ? BaseOf(trinket) : null;
        float tscale = trinket != null ? Scale(trinket) : 1f;

        s.weaponName = weapon != null ? DisplayName(weapon) : wb.name;
        s.weaponBaseId = wb.id;
        s.maxHealth = 100 + p.permanentHealthBonus + p.vitality * 10 + GetUpgradeRank(p, "vigor") * 15
                      + (ab != null ? Mathf.RoundToInt(ab.health * ascale) : 0) + (tb != null ? Mathf.RoundToInt(tb.health * tscale) : 0);
        float trinketDamage = tb != null ? tb.damageBonus * tscale : 0f;
        s.damage = wb.damage * wscale * (1f + p.might * .05f + trinketDamage);
        s.swingTime = wb.swingTime;
        s.range = wb.range;
        s.arc = wb.arc;
        s.knockback = wb.knockback;
        s.attackStaminaCost = wb.staminaCost;
        s.damageReduction = ab != null ? Mathf.Min(.5f, ab.damageReduction * ascale) : 0f;
        s.moveSpeedMultiplier = 1f + p.agility * .02f + (ab != null ? ab.moveSpeed : 0f) + (tb != null ? tb.moveSpeed * tscale : 0f);
        s.maxStamina = 100f + p.agility * 8f;
        s.staminaRegen = 32f * (1f + (tb != null ? tb.staminaRegenBonus * tscale : 0f));
        s.healthRegen = tb != null ? tb.healthRegen * tscale : 0f;
        s.goldMultiplier = 1f + GetUpgradeRank(p, "fortune") * .10f + (tb != null ? tb.goldBonus * tscale : 0f);
        s.flasks = 1 + GetUpgradeRank(p, "flask");
        s.dashCharges = 1 + GetUpgradeRank(p, "dash");
        return s;
    }

    /// <summary>
    /// P5 test seam: the stats 'baseline' would have with a common, level-1 weapon of this base equipped (same formula as
    /// ComputeStats for the weapon part). Never touches a profile.
    /// </summary>
    public static PlayerStats StatsForWeaponBase(string baseId, PlayerStats baseline)
    {
        ItemBase wb;
        if (!Bases.TryGetValue(baseId, out wb) || wb.slot != ItemSlot.Weapon) wb = Bases[StarterWeaponId];
        PlayerStats s = (PlayerStats)baseline.GetType().GetMethod("MemberwiseClone", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(baseline, null);
        s.weaponName = wb.name; s.weaponBaseId = wb.id;
        s.damage = wb.damage; s.swingTime = wb.swingTime; s.range = wb.range; s.arc = wb.arc; s.knockback = wb.knockback; s.attackStaminaCost = wb.staminaCost;
        return s;
    }

    /// <summary>Short stat line for tooltips and comparison.</summary>
    public static string StatSummary(ItemData item)
    {
        ItemBase b = BaseOf(item);
        if (b == null) return "";
        float k = Scale(item);
        switch (b.slot)
        {
            case ItemSlot.Weapon:
                return Mathf.RoundToInt(b.damage * k) + " dmg  |  " + (1f / b.swingTime).ToString("0.0") + " hits/s  |  " + b.range.ToString("0.0") + " m reach";
            case ItemSlot.Armor:
                return "+" + Mathf.RoundToInt(b.health * k) + " health  |  " + Mathf.RoundToInt(Mathf.Min(.5f, b.damageReduction * k) * 100f) + "% damage reduction"
                       + (b.moveSpeed != 0 ? "  |  " + (b.moveSpeed > 0 ? "+" : "") + Mathf.RoundToInt(b.moveSpeed * 100) + "% speed" : "");
            default:
                List<string> parts = new List<string>();
                if (b.damageBonus > 0) parts.Add("+" + Mathf.RoundToInt(b.damageBonus * k * 100) + "% damage");
                if (b.goldBonus > 0) parts.Add("+" + Mathf.RoundToInt(b.goldBonus * k * 100) + "% gold");
                if (b.moveSpeed > 0) parts.Add("+" + Mathf.RoundToInt(b.moveSpeed * k * 100) + "% speed");
                if (b.staminaRegenBonus > 0) parts.Add("+" + Mathf.RoundToInt(b.staminaRegenBonus * k * 100) + "% stamina regen");
                if (b.healthRegen > 0) parts.Add("+" + (b.healthRegen * k).ToString("0.0") + " health/s");
                if (b.health > 0) parts.Add("+" + Mathf.RoundToInt(b.health * k) + " health");
                return string.Join("  |  ", parts.ToArray());
        }
    }

    /// <summary>Single number used to compare two items of the same slot (higher is better).</summary>
    public static float Power(ItemData item)
    {
        ItemBase b = BaseOf(item);
        if (b == null) return 0f;
        float k = Scale(item);
        switch (b.slot)
        {
            case ItemSlot.Weapon: return b.damage * k / b.swingTime;
            case ItemSlot.Armor: return b.health * k + b.damageReduction * k * 400f + b.moveSpeed * 200f;
            default: return (b.damageBonus * 300f + b.goldBonus * 200f + b.moveSpeed * 250f + b.staminaRegenBonus * 100f + b.healthRegen * 40f + b.health) * k;
        }
    }

    public static int SalvageValue(ItemData item)
    {
        return Mathf.RoundToInt(12f * RarityMultiplier[Mathf.Clamp(item.rarity, 0, 4)] * RarityMultiplier[Mathf.Clamp(item.rarity, 0, 4)] * (1 + item.level));
    }
}
