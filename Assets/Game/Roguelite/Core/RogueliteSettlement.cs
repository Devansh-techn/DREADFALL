using System;
using System.Collections.Generic;
using UnityEngine;

public enum GrantResult { Granted, Duplicate, Rejected }

/// <summary>
/// Pure rules for XP/level math, reward events and settlement. No file or scene access, so the
/// exact same code is used by the game and by the editor test runner.
/// All Apply* methods mutate the profile they are given; callers pass a CLONE and only adopt it
/// after the atomic commit succeeded.
/// </summary>
public static class RogueliteSettlement
{
    public const int LedgerRetention = 64;      // settled runs kept. Only one run can be live, so this is far beyond what idempotency needs.
    public const int MaxEventsPerRun = 256;     // a run naturally has ~24 reward sources
    public const int MaxValue = 1000000000;     // sanity ceiling for gold/XP values
    public const int CacheDivisor = 4;          // existing M1 rule: the death cache is 25% of unbanked gold

    // ------------------------------------------------------------------ level math
    /// <summary>Level L needs L*100 XP to reach L+1 (the M1 rule). Level and progress are derived from lifetime XP.</summary>
    public static void ComputeLevel(int totalXp, out int level, out int xpIntoLevel)
    {
        level = 1;
        long remaining = totalXp < 0 ? 0 : totalXp;
        while (remaining >= (long)level * 100L)
        {
            remaining -= (long)level * 100L;
            level++;
        }
        xpIntoLevel = (int)remaining;
    }

    /// <summary>Converts the M1 representation (level + progress inside that level) to lifetime XP.</summary>
    public static int TotalXpFromLevelAndProgress(int level, int progress)
    {
        long lvl = level < 1 ? 1 : level;
        long prog = progress < 0 ? 0 : progress;
        while (prog >= lvl * 100L)
        {
            prog -= lvl * 100L;
            lvl++;
        }
        long total = 50L * lvl * (lvl - 1L) + prog;
        return total > MaxValue ? MaxValue : (int)total;
    }

    public static int SafeAdd(int current, long amount)
    {
        long sum = (long)current + amount;
        if (sum > MaxValue) sum = MaxValue;
        if (sum < 0) sum = 0;
        return (int)sum;
    }

    // ------------------------------------------------------------------ identity helpers
    public static bool IsValidRunId(string id)
    {
        if (id == null || id.Length != 32) return false;
        for (int i = 0; i < id.Length; i++)
        {
            char c = id[i];
            bool hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
            if (!hex) return false;
        }
        return true;
    }

    public static bool IsValidEventId(string id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 80) return false;
        for (int i = 0; i < id.Length; i++)
        {
            char c = id[i];
            bool ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == ':' || c == '_' || c == '-';
            if (!ok) return false;
        }
        return true;
    }

    public static bool IsValidBiome(string biome)
    {
        if (string.IsNullOrEmpty(biome) || biome.Length > 64) return false;
        for (int i = 0; i < biome.Length; i++)
        {
            if (!char.IsLetterOrDigit(biome[i])) return false;
        }
        return true;
    }

    public static string LegacyEventId(string runId)
    {
        return "LEGACY:" + runId;
    }

    // ------------------------------------------------------------------ ledger queries
    public static PlayerProfileData Clone(PlayerProfileData source)
    {
        PlayerProfileData copy = JsonUtility.FromJson<PlayerProfileData>(JsonUtility.ToJson(source));
        copy.Normalize();
        return copy;
    }

    public static bool IsSettled(PlayerProfileData profile, string runId)
    {
        if (profile == null || profile.settlements == null || string.IsNullOrEmpty(runId)) return false;
        for (int i = 0; i < profile.settlements.Count; i++)
        {
            if (profile.settlements[i] != null && profile.settlements[i].runId == runId) return true;
        }
        return false;
    }

    public static SettlementRecord FindSettlement(PlayerProfileData profile, string runId)
    {
        if (profile == null || profile.settlements == null) return null;
        for (int i = 0; i < profile.settlements.Count; i++)
        {
            if (profile.settlements[i] != null && profile.settlements[i].runId == runId) return profile.settlements[i];
        }
        return null;
    }

    public static bool HasEvent(PlayerProfileData profile, string runId, string eventId)
    {
        if (profile == null || profile.expedition == null || profile.expedition.runId != runId) return false;
        for (int i = 0; i < profile.expedition.events.Count; i++)
        {
            if (profile.expedition.events[i].id == eventId) return true;
        }
        return false;
    }

    /// <summary>
    /// True when the profile's reward ledger holds unbanked rewards for a DIFFERENT, unsettled expedition than runId
    /// (a profile and a run file that do not belong together, e.g. after a backup recovery or hand-copied files).
    /// Continuing would make the next reward or settlement close that ledger as 'Abandoned', so callers must stop instead.
    /// </summary>
    public static bool FindExpeditionMismatch(PlayerProfileData profile, string runId, out string blockRunId, out int gold, out int xp)
    {
        blockRunId = "";
        gold = 0;
        xp = 0;
        if (profile == null || profile.expedition == null || string.IsNullOrEmpty(runId)) return false;
        string block = profile.expedition.runId;
        if (string.IsNullOrEmpty(block) || block == runId) return false;
        if (profile.expedition.events.Count == 0) return false;      // nothing at stake
        if (IsSettled(profile, block)) return false;                 // a settled run can never hold live rewards
        int enemies, chests;
        SumEvents(profile, block, out gold, out xp, out enemies, out chests);
        blockRunId = block;
        return true;
    }

    public static void SumEvents(PlayerProfileData profile, string runId, out int gold, out int xp, out int enemies, out int chests)
    {
        long g = 0, x = 0;
        gold = 0; xp = 0; enemies = 0; chests = 0;
        if (profile == null || profile.expedition == null || profile.expedition.runId != runId) return;
        for (int i = 0; i < profile.expedition.events.Count; i++)
        {
            RewardEventData ev = profile.expedition.events[i];
            g += ev.gold;
            x += ev.xp;
            if (ev.id.StartsWith("E:", StringComparison.Ordinal)) enemies++;
            else if (ev.id.StartsWith("C:", StringComparison.Ordinal)) chests++;
        }
        gold = g > MaxValue ? MaxValue : (int)g;
        xp = x > MaxValue ? MaxValue : (int)x;
    }

    /// <summary>Schema-2 view of the current expedition ledger (objectives, shards and item loot).</summary>
    public static void SumExtras(PlayerProfileData profile, string runId, out int objectives, out int shards, out int items, out bool boss)
    {
        objectives = 0; shards = 0; items = 0; boss = false;
        if (profile == null || profile.expedition == null || profile.expedition.runId != runId) return;
        for (int i = 0; i < profile.expedition.events.Count; i++)
        {
            RewardEventData ev = profile.expedition.events[i];
            if (ev.id.StartsWith("O:", StringComparison.Ordinal)) objectives++;
            else if (ev.id.StartsWith("B:", StringComparison.Ordinal)) boss = true;
            shards += ev.shards;
            if (!string.IsNullOrEmpty(ev.item)) items++;
        }
    }

    /// <summary>Stable unique id of an item looted from reward event eventId of run runId.</summary>
    public static string LootUid(string runId, string eventId) { return runId.Substring(0, 12) + ":" + eventId; }

    /// <summary>Extraction: run loot moves into the stash (a full stash salvages the overflow into gold, recorded).</summary>
    private static int BankRunItems(PlayerProfileData profile, string runId)
    {
        int salvageGold = 0;
        for (int i = 0; i < profile.expedition.events.Count; i++)
        {
            RewardEventData ev = profile.expedition.events[i];
            string b; int r, l;
            if (string.IsNullOrEmpty(ev.item) || !RogueliteItems.TryDecodeCode(ev.item, out b, out r, out l)) continue;
            ItemData item = new ItemData { uid = LootUid(runId, ev.id), baseId = b, rarity = r, level = l };
            if (RogueliteItems.FindItem(profile, item.uid) != null) continue;    // never twice
            if (profile.stash.Count >= RogueliteItems.MaxStash)
            {
                salvageGold += RogueliteItems.SalvageValue(item);
                profile.itemsSalvaged++;
            }
            else profile.stash.Add(item);
        }
        return salvageGold;
    }

    /// <summary>Order in which realms unlock: extracting from one realm unlocks the next.</summary>
    public static readonly string[] RealmOrder = { "LostKingdom", "InfernalArena", "EnchantedForest", "ForgottenDungeon", "SkyboundKingdom", "FrozenWasteland" };

    public static string UnlockNextRealm(PlayerProfileData profile, string biome)
    {
        int idx = Array.IndexOf(RealmOrder, biome);
        if (idx < 0 || idx + 1 >= RealmOrder.Length) return "";
        string next = RealmOrder[idx + 1];
        if (profile.unlockedWorlds.Contains(next)) return "";
        profile.unlockedWorlds.Add(next);
        return next;
    }

    // ------------------------------------------------------------------ mutations (always on a clone)
    private static void AddRecord(PlayerProfileData profile, SettlementRecord record)
    {
        profile.settlements.Add(record);
        while (profile.settlements.Count > LedgerRetention) profile.settlements.RemoveAt(0);
    }

    /// <summary>
    /// Makes the expedition ledger belong to runId. If it belonged to another run that was never settled
    /// (its run file vanished), that run is closed with an explicit, ledgered 'Abandoned' record first.
    /// Returns that record, or null.
    /// </summary>
    public static SettlementRecord EnsureExpeditionBlock(PlayerProfileData profile, string runId)
    {
        if (profile.expedition.runId == runId) return null;
        SettlementRecord abandoned = null;
        if (!string.IsNullOrEmpty(profile.expedition.runId) && !IsSettled(profile, profile.expedition.runId))
        {
            abandoned = ApplyAbandon(profile);
        }
        profile.expedition = new ExpeditionLedgerData();
        profile.expedition.runId = runId;
        return abandoned;
    }

    /// <summary>XP credit and the event record happen on the same profile object, hence in the same atomic commit.</summary>
    public static GrantResult ApplyGrant(PlayerProfileData profile, string runId, string eventId, int gold, int xp, out string error)
    {
        return ApplyGrant(profile, runId, eventId, gold, xp, 0, "", out error);
    }

    /// <summary>
    /// Schema 2 grant: XP and Ancient Shards become permanent immediately; gold and the optional item stay unbanked
    /// (in the expedition ledger) until extraction. Event record, XP and shards are one atomic commit.
    /// </summary>
    public static GrantResult ApplyGrant(PlayerProfileData profile, string runId, string eventId, int gold, int xp, int shards, string itemCode, out string error)
    {
        error = "";
        if (itemCode == null) itemCode = "";
        if (shards < 0 || shards > 1000) { error = "shard amount out of range"; return GrantResult.Rejected; }
        string ib; int ir, il;
        if (itemCode.Length > 0 && !RogueliteItems.TryDecodeCode(itemCode, out ib, out ir, out il)) { error = "invalid item code"; return GrantResult.Rejected; }
        if (!IsValidRunId(runId)) { error = "invalid run id"; return GrantResult.Rejected; }
        if (!IsValidEventId(eventId)) { error = "invalid reward id"; return GrantResult.Rejected; }
        if (gold < 0 || xp < 0 || gold > MaxValue || xp > MaxValue) { error = "reward amount out of range"; return GrantResult.Rejected; }
        if (IsSettled(profile, runId)) { error = "this expedition is already settled"; return GrantResult.Rejected; }

        if (HasEvent(profile, runId, eventId)) return GrantResult.Duplicate;
        EnsureExpeditionBlock(profile, runId);
        if (profile.expedition.events.Count >= MaxEventsPerRun) { error = "too many reward events in one expedition"; return GrantResult.Rejected; }

        RewardEventData ev = new RewardEventData();
        ev.id = eventId;
        ev.gold = gold;
        ev.xp = xp;
        ev.shards = shards;
        ev.item = itemCode;
        profile.expedition.events.Add(ev);
        profile.totalXp = SafeAdd(profile.totalXp, xp);
        profile.ancientShards = SafeAdd(profile.ancientShards, shards);
        profile.RefreshDerived();
        return GrantResult.Granted;
    }

    /// <summary>Banks the unbanked gold of this run's reward events. Caller guarantees the run is not settled yet.</summary>
    public static SettlementRecord ApplyExtraction(PlayerProfileData profile, string runId)
    {
        return ApplyExtraction(profile, runId, "");
    }

    /// <summary>Schema 2: also banks run loot into the stash, records a defeated boss and unlocks the next realm.</summary>
    public static SettlementRecord ApplyExtraction(PlayerProfileData profile, string runId, string biome)
    {
        EnsureExpeditionBlock(profile, runId);
        int gold, xp, enemies, chests;
        SumEvents(profile, runId, out gold, out xp, out enemies, out chests);
        int objectives, shards, items; bool boss;
        SumExtras(profile, runId, out objectives, out shards, out items, out boss);
        gold = (int)Math.Min((long)MaxValue, (long)gold + BankRunItems(profile, runId));
        if (!string.IsNullOrEmpty(biome))
        {
            if (boss && !profile.bossesDefeated.Contains(biome)) profile.bossesDefeated.Add(biome);
            UnlockNextRealm(profile, biome);
        }

        profile.bankedGold = SafeAdd(profile.bankedGold, gold);
        profile.stats.runsExtracted++;
        profile.stats.lifetimeGoldBanked = SafeAdd(profile.stats.lifetimeGoldBanked, gold);

        SettlementRecord rec = new SettlementRecord();
        rec.runId = runId;
        rec.outcome = SettlementOutcome.Extracted;
        rec.gold = gold;
        rec.xp = xp;
        rec.utcTicks = DateTime.UtcNow.Ticks;
        AddRecord(profile, rec);
        profile.expedition = new ExpeditionLedgerData();
        return rec;
    }

    /// <summary>
    /// Death: unbanked gold is lost, XP is untouched (already permanent). 25% of the gold becomes a Lost Cache,
    /// unless one already exists: then the existing cache is PRESERVED and the new one is not created (recorded).
    /// </summary>
    public static SettlementRecord ApplyDeath(PlayerProfileData profile, string runId, string biome)
    {
        EnsureExpeditionBlock(profile, runId);
        int gold, xp, enemies, chests;
        SumEvents(profile, runId, out gold, out xp, out enemies, out chests);

        int dObjectives, dShards, dItems; bool dBoss;
        SumExtras(profile, runId, out dObjectives, out dShards, out dItems, out dBoss);
        profile.itemsLost += dItems;     // run loot is lost with the unbanked gold

        SettlementRecord rec = new SettlementRecord();
        rec.runId = runId;
        rec.outcome = SettlementOutcome.Died;
        rec.gold = gold;
        rec.xp = xp;
        rec.utcTicks = DateTime.UtcNow.Ticks;

        int cacheGold = gold / CacheDivisor;
        if (cacheGold > 0)
        {
            if (profile.lostCache.present)
            {
                rec.cacheGoldForfeited = cacheGold;
                profile.stats.cachesSkipped++;
            }
            else
            {
                LostCacheData cache = new LostCacheData();
                cache.present = true;
                cache.cacheId = Guid.NewGuid().ToString("N");
                cache.biome = biome ?? "";
                cache.gold = cacheGold;
                cache.sourceRunId = runId;
                profile.lostCache = cache;
                rec.cacheGoldCreated = cacheGold;
            }
        }
        profile.stats.runsDied++;
        AddRecord(profile, rec);
        profile.expedition = new ExpeditionLedgerData();
        return rec;
    }

    /// <summary>Closes the expedition ledger of a run whose save file is genuinely missing: its unbanked gold is forfeited, XP stays.</summary>
    public static SettlementRecord ApplyAbandon(PlayerProfileData profile)
    {
        string runId = profile.expedition.runId;
        if (string.IsNullOrEmpty(runId)) return null;
        int gold, xp, enemies, chests;
        SumEvents(profile, runId, out gold, out xp, out enemies, out chests);

        SettlementRecord rec = new SettlementRecord();
        rec.runId = runId;
        rec.outcome = SettlementOutcome.Abandoned;
        rec.gold = gold;
        rec.xp = xp;
        rec.utcTicks = DateTime.UtcNow.Ticks;
        if (!IsSettled(profile, runId))
        {
            profile.stats.runsAbandoned++;
            AddRecord(profile, rec);
        }
        profile.expedition = new ExpeditionLedgerData();
        return rec;
    }
}

/// <summary>Structural validation of loaded or about-to-be-saved data. A failure means the data must not be used or written.</summary>
public static class SaveValidator
{
    public static bool ValidateProfile(PlayerProfileData p, out string reason)
    {
        reason = "";
        if (p == null) { reason = "profile data is missing"; return false; }
        if (p.totalXp < 0 || p.totalXp > RogueliteSettlement.MaxValue) { reason = "totalXp is out of range"; return false; }
        if (p.bankedGold < 0 || p.bankedGold > RogueliteSettlement.MaxValue) { reason = "bankedGold is out of range"; return false; }
        if (p.ancientShards < 0 || p.ancientShards > RogueliteSettlement.MaxValue) { reason = "ancientShards is out of range"; return false; }
        if (p.permanentHealthBonus < 0 || p.permanentHealthBonus > 100000) { reason = "permanentHealthBonus is out of range"; return false; }
        if (p.unlockedWorlds == null || p.achievements == null || p.lostCache == null || p.expedition == null ||
            p.expedition.events == null || p.settlements == null || p.stats == null)
        {
            reason = "a required section is missing";
            return false;
        }

        if (p.lostCache.present)
        {
            if (p.lostCache.gold <= 0 || p.lostCache.gold > RogueliteSettlement.MaxValue) { reason = "lost cache gold is out of range"; return false; }
            if (string.IsNullOrEmpty(p.lostCache.cacheId)) { reason = "lost cache has no id"; return false; }
        }

        if (!string.IsNullOrEmpty(p.expedition.runId) && !RogueliteSettlement.IsValidRunId(p.expedition.runId)) { reason = "expedition run id is malformed"; return false; }
        if (p.expedition.events.Count > RogueliteSettlement.MaxEventsPerRun) { reason = "too many reward events"; return false; }
        if (p.expedition.events.Count > 0 && string.IsNullOrEmpty(p.expedition.runId)) { reason = "reward events without a run id"; return false; }
        HashSet<string> seenEvents = new HashSet<string>();
        for (int i = 0; i < p.expedition.events.Count; i++)
        {
            RewardEventData ev = p.expedition.events[i];
            if (ev == null || !RogueliteSettlement.IsValidEventId(ev.id)) { reason = "a reward event id is malformed"; return false; }
            if (ev.gold < 0 || ev.gold > RogueliteSettlement.MaxValue || ev.xp < 0 || ev.xp > RogueliteSettlement.MaxValue) { reason = "a reward event amount is out of range"; return false; }
            if (!seenEvents.Add(ev.id)) { reason = "duplicate reward event id " + ev.id; return false; }
        }

        // Schema 2 sections
        if (p.stash == null || p.upgrades == null || p.bossesDefeated == null) { reason = "a required section is missing"; return false; }
        if (p.stash.Count > RogueliteItems.MaxStash) { reason = "stash holds too many items"; return false; }
        HashSet<string> uids = new HashSet<string>();
        for (int i = 0; i < p.stash.Count; i++)
        {
            if (!RogueliteItems.IsValidItem(p.stash[i])) { reason = "a stash item is malformed"; return false; }
            if (!uids.Add(p.stash[i].uid)) { reason = "duplicate stash item " + p.stash[i].uid; return false; }
        }
        if (!EquipOk(p, p.equippedWeapon, ItemSlot.Weapon) || !EquipOk(p, p.equippedArmor, ItemSlot.Armor) || !EquipOk(p, p.equippedTrinket, ItemSlot.Trinket))
        { reason = "equipped item is missing or in the wrong slot"; return false; }
        int maxAttr = RogueliteItems.MaxAttributeRank;
        if (p.vitality < 0 || p.might < 0 || p.agility < 0 || p.vitality > maxAttr || p.might > maxAttr || p.agility > maxAttr) { reason = "an attribute is out of range"; return false; }
        HashSet<string> ups = new HashSet<string>();
        for (int i = 0; i < p.upgrades.Count; i++)
        {
            CrystalUpgrade u = RogueliteItems.FindUpgrade(p.upgrades[i].id);
            if (u == null || p.upgrades[i].rank < 0 || p.upgrades[i].rank > u.maxRank || !ups.Add(u.id)) { reason = "an upgrade entry is invalid"; return false; }
        }
        for (int i = 0; i < p.expedition.events.Count; i++)
        {
            RewardEventData ev = p.expedition.events[i];
            string b; int r, l;
            if (ev.shards < 0 || ev.shards > 1000) { reason = "a reward event shard amount is out of range"; return false; }
            if (!string.IsNullOrEmpty(ev.item) && !RogueliteItems.TryDecodeCode(ev.item, out b, out r, out l)) { reason = "a reward event item is malformed"; return false; }
        }

        if (p.settlements.Count > 1024) { reason = "settlement ledger is implausibly large"; return false; }
        HashSet<string> seenRuns = new HashSet<string>();
        for (int i = 0; i < p.settlements.Count; i++)
        {
            SettlementRecord s = p.settlements[i];
            if (s == null || !RogueliteSettlement.IsValidRunId(s.runId)) { reason = "a settlement run id is malformed"; return false; }
            if (s.outcome < SettlementOutcome.Extracted || s.outcome > SettlementOutcome.Abandoned) { reason = "a settlement outcome is invalid"; return false; }
            if (s.gold < 0 || s.xp < 0 || s.cacheGoldCreated < 0 || s.cacheGoldForfeited < 0) { reason = "a settlement amount is negative"; return false; }
            if (!seenRuns.Add(s.runId)) { reason = "duplicate settlement for run " + s.runId; return false; }
        }
        // The expedition ledger of a run that is already settled must be empty.
        if (!string.IsNullOrEmpty(p.expedition.runId) && seenRuns.Contains(p.expedition.runId) && p.expedition.events.Count > 0)
        {
            reason = "reward events exist for an already-settled run";
            return false;
        }
        return true;
    }

    private static bool EquipOk(PlayerProfileData p, string uid, ItemSlot slot)
    {
        if (string.IsNullOrEmpty(uid)) return true;
        ItemData item = RogueliteItems.FindItem(p, uid);
        ItemBase b = RogueliteItems.BaseOf(item);
        return b != null && b.slot == slot;
    }

    public static bool ValidateRun(RunStateData r, out string reason)
    {
        reason = "";
        if (r == null) { reason = "run data is missing"; return false; }
        if (!RogueliteSettlement.IsValidRunId(r.runId)) { reason = "run id is malformed"; return false; }
        if (!RogueliteSettlement.IsValidBiome(r.biome)) { reason = "biome is invalid"; return false; }
        if (r.roomsTotal < 5 || r.roomsTotal > 12) { reason = "roomsTotal is out of range"; return false; }
        if (r.roomIndex < 0 || r.roomIndex >= r.roomsTotal) { reason = "roomIndex is out of range"; return false; }
        if (r.currentHealth < 0 || r.currentHealth > 100000) { reason = "currentHealth is out of range"; return false; }
        if (r.generatorVersion != 0 && r.generatorVersion != 2) { reason = "unknown level generator version"; return false; }
        if (r.flasksUsed < 0 || r.flasksUsed > 100) { reason = "flasksUsed is out of range"; return false; }
        if (r.objectivesRequired < 0 || r.objectivesRequired > 32) { reason = "objectivesRequired is out of range"; return false; }
        return true;
    }
}
