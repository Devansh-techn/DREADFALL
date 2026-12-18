using System;
using System.Collections.Generic;

// ---------------------------------------------------------------------------------------------
// Save data model, schema version 1 (see Saving/SaveEnvelope.cs for the versioned container).
//
//   PlayerProfileData  = permanent progress + the settlement ledger + the reward ledger of the
//                        CURRENT expedition. Everything that must change atomically with XP/gold
//                        lives here, so one atomic file write can never leave it inconsistent.
//   RunStateData       = expedition PROGRESS only (seed, room, health, unlock flag). It holds no
//                        economy, so a stale or missing run file can never create or lose rewards.
// ---------------------------------------------------------------------------------------------

public static class SettlementOutcome
{
    public const int Extracted = 1;
    public const int Died = 2;
    public const int Abandoned = 3;
}

/// <summary>One logical reward (enemy kill or chest). Identity = (expedition runId, id).</summary>
[Serializable]
public class RewardEventData
{
    public string id;
    public int gold;
    public int xp;
    // Schema 2 (additive): Ancient Shards are permanent on grant, like XP. 'item' is run loot ("baseId|rarity|level"):
    // it moves to the stash on extraction and is lost on death, like unbanked gold.
    public int shards;
    public string item = "";
}

/// <summary>Rank of one permanent Ancient Crystal upgrade (schema 2).</summary>
[Serializable]
public class UpgradeRankData
{
    public string id = "";
    public int rank;
}

/// <summary>Rewards granted so far during the expedition identified by runId. Cleared at settlement.</summary>
[Serializable]
public class ExpeditionLedgerData
{
    public string runId = "";
    public List<RewardEventData> events = new List<RewardEventData>();
}

/// <summary>One settled expedition. Retained for a bounded number of entries (RogueliteSettlement.LedgerRetention).</summary>
[Serializable]
public class SettlementRecord
{
    public string runId;
    public int outcome;              // SettlementOutcome
    public int gold;                 // gold banked (Extracted) or unbanked gold lost/forfeited (Died, Abandoned)
    public int xp;                   // XP earned during that run (already permanent; informational)
    public int cacheGoldCreated;     // Died: gold placed into a new Lost Cache
    public int cacheGoldForfeited;   // Died: cache gold that could not be stored because a Lost Cache already existed
    public long utcTicks;            // informational only; never used for logic
}

[Serializable]
public class ProfileStats
{
    public int runsExtracted;
    public int runsDied;
    public int runsAbandoned;
    public int lifetimeGoldBanked;
    public int cachesSkipped;
}

/// <summary>Data structure only. The physical pickup gameplay is a later milestone.</summary>
[Serializable]
public class LostCacheData
{
    public bool present;
    public string cacheId = "";
    public string biome = "";
    public int gold;
    public string sourceRunId = "";
}

[Serializable]
public class PlayerProfileData
{
    public int totalXp;                       // authoritative lifetime XP. Level and progress are derived from it.
    public int bankedGold;
    public int ancientShards;
    public int permanentHealthBonus;
    public List<string> unlockedWorlds = new List<string> { "LostKingdom" };
    public List<string> achievements = new List<string>();
    public LostCacheData lostCache = new LostCacheData();
    public ExpeditionLedgerData expedition = new ExpeditionLedgerData();
    public List<SettlementRecord> settlements = new List<SettlementRecord>();
    public ProfileStats stats = new ProfileStats();

    // ---- Schema 2 (additive; absent in schema-1 files, which load with these defaults)
    public List<ItemData> stash = new List<ItemData>();          // banked equipment
    public string equippedWeapon = "";                           // item uid, "" = starter Runed Longsword
    public string equippedArmor = "";
    public string equippedTrinket = "";
    public int vitality;                                          // attribute points (earned by levelling)
    public int might;
    public int agility;
    public List<UpgradeRankData> upgrades = new List<UpgradeRankData>();   // Ancient Crystal upgrades
    public List<string> bossesDefeated = new List<string>();     // biome ids whose boss was defeated at least once
    public int itemsLost;                                         // informational: run loot lost on death
    public int itemsSalvaged;

    // Derived from totalXp (never persisted, so they can never disagree with it). The HUD reads these.
    [NonSerialized] public int level = 1;
    [NonSerialized] public int xp;

    public PlayerProfileData()
    {
        RefreshDerived();
    }

    public void RefreshDerived()
    {
        RogueliteSettlement.ComputeLevel(totalXp, out level, out xp);
    }

    /// <summary>Repairs null sections that JsonUtility can leave behind, then recomputes derived values.</summary>
    public void Normalize()
    {
        if (unlockedWorlds == null) unlockedWorlds = new List<string> { "LostKingdom" };
        if (achievements == null) achievements = new List<string>();
        if (lostCache == null) lostCache = new LostCacheData();
        if (lostCache.cacheId == null) lostCache.cacheId = "";
        if (lostCache.biome == null) lostCache.biome = "";
        if (lostCache.sourceRunId == null) lostCache.sourceRunId = "";
        if (expedition == null) expedition = new ExpeditionLedgerData();
        if (expedition.runId == null) expedition.runId = "";
        if (expedition.events == null) expedition.events = new List<RewardEventData>();
        if (settlements == null) settlements = new List<SettlementRecord>();
        if (stats == null) stats = new ProfileStats();
        if (stash == null) stash = new List<ItemData>();
        stash.RemoveAll(i => i == null);
        if (equippedWeapon == null) equippedWeapon = "";
        if (equippedArmor == null) equippedArmor = "";
        if (equippedTrinket == null) equippedTrinket = "";
        if (upgrades == null) upgrades = new List<UpgradeRankData>();
        upgrades.RemoveAll(u => u == null);
        if (bossesDefeated == null) bossesDefeated = new List<string>();
        for (int i = 0; i < expedition.events.Count; i++)
            if (expedition.events[i] != null && expedition.events[i].item == null) expedition.events[i].item = "";
        RefreshDerived();
    }
}

/// <summary>Expedition progress checkpoint. Persisted fields only; the [NonSerialized] ones are views derived from the profile's reward ledger.</summary>
[Serializable]
public class RunStateData
{
    public string runId;
    public int seed;
    public string biome;
    public int roomIndex;
    public int roomsTotal;
    public int currentHealth;
    public bool bossDefeated;
    public bool extractionUnlocked;
    // ---- Schema 2 (additive)
    public int generatorVersion;     // 0 = P3 corridor generator (legacy runs), 2 = designed-room generator
    public int flasksUsed;           // healing flasks drunk this expedition (progress only)
    public int objectivesRequired;   // v2: objectives that must be completed before extraction opens
    public bool finalRoomReached;    // v2: the boss chamber was entered
    // ---- Schema 3 (additive): adaptive-difficulty inputs/outputs. Neutral defaults keep old saves and the game fully
    // functional with no AI service: damageTaken/runStartTime feed the next expedition's difficulty request;
    // enemyCountMult/hazardDensityMult are this run's resolved multipliers (1f = unmodified generation).
    public int damageTaken;          // total damage absorbed this expedition (adaptive-difficulty input)
    public float runStartTime;       // Time.unscaledTime when this run started (approximate; resets across app restarts)
    public float enemyCountMult = 1f;
    public float hazardDensityMult = 1f;

    [NonSerialized] public int temporaryGold;     // unbanked gold = sum of this run's reward events
    [NonSerialized] public int temporaryXP;       // XP earned this expedition (ALREADY permanent; display only)
    [NonSerialized] public int enemiesDefeated;   // count of "E:" reward events
    [NonSerialized] public int chestsOpened;      // count of "C:" reward events
    [NonSerialized] public int objectivesDone;    // count of "O:" reward events
    [NonSerialized] public int shardsEarned;      // shards granted this expedition (ALREADY permanent)
    [NonSerialized] public int itemsFound;        // run loot that will be banked on extraction
}

/// <summary>M1 pending-transaction file. Used ONLY to migrate legacy saves; M2 never writes it.</summary>
[Serializable]
public class RunTransactionData
{
    public string transactionId;
    public string runId;
    public int gold;
    public int xp;
    public bool applied;
}
