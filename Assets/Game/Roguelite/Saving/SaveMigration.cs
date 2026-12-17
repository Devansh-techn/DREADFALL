using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

// ---- Exact shapes of the M1 / M1.1 save files (what JsonUtility wrote). Read-only: M2 never writes these. ----
[Serializable]
public class LegacyLostCacheV0
{
    public string biome;
    public int gold;
    public string cacheId;
}

[Serializable]
public class LegacyProfileV0
{
    public int version;
    public int level;
    public int xp;                       // progress INSIDE the current level, not lifetime XP
    public int bankedGold;
    public int ancientShards;
    public int permanentHealthBonus;
    public List<string> unlockedWorlds;
    public List<string> achievements;
    public List<string> processedTransactions;
    public LegacyLostCacheV0 lostCache;  // JsonUtility writes a default object instead of null
}

[Serializable]
public class LegacyRunV0
{
    public int version;
    public string runId;
    public int seed;
    public string biome;
    public int roomIndex;
    public int roomsTotal;
    public int currentHealth;
    public int temporaryGold;
    public int temporaryXP;
    public int enemiesDefeated;
    public int chestsOpened;
    public bool bossDefeated;
    public bool extractionUnlocked;
}

/// <summary>
/// M1 -> schema v1 migration. Rules:
///  * every legacy file is copied byte-for-byte into legacy-m1/ (content-addressed, so repeating it creates nothing new) BEFORE any write;
///  * the converted profile is ONE atomic commit that also carries the credit/ledger effects, so every step is idempotent;
///  * a live legacy run's XP is credited exactly once, keyed by the reward event "LEGACY:{runId}";
///  * a legacy pending transaction is applied only if it was not already credited, and the run it belongs to is recorded as settled.
/// </summary>
public static class SaveMigration
{
    // ------------------------------------------------------------------ parsing
    public static bool TryParseLegacyProfile(string text, out LegacyProfileV0 legacy, out string reason)
    {
        legacy = null;
        reason = "";
        LegacyProfileV0 parsed;
        try { parsed = JsonUtility.FromJson<LegacyProfileV0>(text); }
        catch (Exception e) { reason = "legacy profile is not valid JSON (" + e.Message + ")"; return false; }
        if (parsed == null) { reason = "legacy profile is empty"; return false; }
        if (parsed.level < 1 || parsed.level > 5000) { reason = "legacy level is out of range"; return false; }
        if (parsed.xp < 0 || parsed.xp > RogueliteSettlement.MaxValue) { reason = "legacy xp is out of range"; return false; }
        if (parsed.bankedGold < 0 || parsed.bankedGold > RogueliteSettlement.MaxValue) { reason = "legacy gold is out of range"; return false; }
        if (parsed.ancientShards < 0 || parsed.permanentHealthBonus < 0) { reason = "legacy values are negative"; return false; }
        legacy = parsed;
        return true;
    }

    public static bool TryParseLegacyRun(string text, out LegacyRunV0 legacy, out string reason)
    {
        legacy = null;
        reason = "";
        LegacyRunV0 parsed;
        try { parsed = JsonUtility.FromJson<LegacyRunV0>(text); }
        catch (Exception e) { reason = "legacy run is not valid JSON (" + e.Message + ")"; return false; }
        if (parsed == null) { reason = "legacy run is empty"; return false; }
        if (!RogueliteSettlement.IsValidRunId(parsed.runId)) { reason = "legacy run id is malformed"; return false; }
        if (!RogueliteSettlement.IsValidBiome(parsed.biome)) { reason = "legacy biome is invalid"; return false; }
        if (parsed.roomsTotal < 5 || parsed.roomsTotal > 12) { reason = "legacy roomsTotal is out of range"; return false; }
        if (parsed.roomIndex < 0 || parsed.roomIndex >= parsed.roomsTotal) { reason = "legacy roomIndex is out of range"; return false; }
        if (parsed.currentHealth < 0 || parsed.currentHealth > 100000) { reason = "legacy health is out of range"; return false; }
        if (parsed.temporaryGold < 0 || parsed.temporaryGold > RogueliteSettlement.MaxValue) { reason = "legacy run gold is out of range"; return false; }
        if (parsed.temporaryXP < 0 || parsed.temporaryXP > RogueliteSettlement.MaxValue) { reason = "legacy run xp is out of range"; return false; }
        legacy = parsed;
        return true;
    }

    // ------------------------------------------------------------------ archive (byte-for-byte, idempotent)
    public static bool SameBytes(byte[] a, byte[] b)
    {
        if (a == null || b == null || a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
        return true;
    }

    /// <summary>Copies the file into legacy-m1/ under a name derived from its content hash. Returns the archive path, or null if the file does not exist.</summary>
    public static string ArchiveLegacyFile(RogueliteSaveStore store, string path, string kindLabel)
    {
        ISaveFileSystem fs = store.FileSystem;
        if (!fs.FileExists(path)) return null;
        byte[] bytes = fs.ReadAllBytes(path);
        fs.CreateDirectory(store.LegacyDir);
        string dest = Path.Combine(store.LegacyDir, kindLabel + "-" + SaveCodec.Sha256Hex(bytes).Substring(0, 16) + ".json");

        if (fs.FileExists(dest) && SameBytes(bytes, fs.ReadAllBytes(dest))) return dest;   // already archived: nothing to do

        // The name is the content hash, so an existing file with different bytes can only be an interrupted earlier copy: overwrite it.
        fs.Copy(path, dest, true);
        if (!SameBytes(bytes, fs.ReadAllBytes(dest))) throw new SaveCommitException("verification of the legacy archive copy failed for " + path);
        return dest;
    }

    private static void ArchiveIfLegacy(RogueliteSaveStore store, string path, string kind, string label)
    {
        ISaveFileSystem fs = store.FileSystem;
        if (!fs.FileExists(path)) return;
        DecodeResult d = SaveCodec.Decode(fs.ReadAllBytes(path), kind);
        if (d.state == FileState.Legacy) ArchiveLegacyFile(store, path, label);
    }

    public static void ArchiveAllLegacyFiles(RogueliteSaveStore store)
    {
        ArchiveIfLegacy(store, store.ProfilePath, SaveCodec.KindProfile, "profile");
        ArchiveIfLegacy(store, store.ProfileBakPath, SaveCodec.KindProfile, "profile");
        ArchiveIfLegacy(store, store.RunPath, SaveCodec.KindRun, "run");
        ArchiveIfLegacy(store, store.RunBakPath, SaveCodec.KindRun, "run");
        ArchiveLegacyFile(store, store.TransactionPath, "tx");
    }

    // ------------------------------------------------------------------ reading leftovers of the old build
    public static RunTransactionData ReadLegacyTransaction(RogueliteSaveStore store)
    {
        ISaveFileSystem fs = store.FileSystem;
        if (!fs.FileExists(store.TransactionPath)) return null;
        try
        {
            string text = new System.Text.UTF8Encoding(false, true).GetString(fs.ReadAllBytes(store.TransactionPath));
            RunTransactionData tx = JsonUtility.FromJson<RunTransactionData>(text);
            if (tx == null || string.IsNullOrEmpty(tx.transactionId) || !RogueliteSettlement.IsValidRunId(tx.runId)) return null;
            return tx;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Roguelite] The legacy pending transaction could not be read and is ignored (it is preserved in the legacy archive): " + e.Message);
            return null;
        }
    }

    public static LegacyRunV0 ReadLegacyLiveRun(RogueliteSaveStore store)
    {
        string[] paths = new string[] { store.RunPath, store.RunBakPath };
        for (int i = 0; i < paths.Length; i++)
        {
            RunEval ev = store.EvaluateRun(paths[i]);
            if (ev.state == FileState.Legacy) return ev.legacy;
        }
        return null;
    }

    /// <summary>Archives and removes the M1 pending-transaction file. The bytes are always archived first, so nothing is lost.</summary>
    public static void RetireLegacyTransaction(RogueliteSaveStore store)
    {
        ISaveFileSystem fs = store.FileSystem;
        if (!fs.FileExists(store.TransactionPath)) return;
        ArchiveLegacyFile(store, store.TransactionPath, "tx");
        fs.Delete(store.TransactionPath);
        Debug.Log("[Roguelite] Legacy pending-transaction file archived to " + store.LegacyDir + " and removed.");
    }

    // ------------------------------------------------------------------ conversion
    public static PlayerProfileData BuildProfileFromLegacy(LegacyProfileV0 legacy, LegacyRunV0 liveRun, RunTransactionData pendingTx)
    {
        PlayerProfileData p = new PlayerProfileData();
        p.totalXp = RogueliteSettlement.TotalXpFromLevelAndProgress(legacy.level, legacy.xp);
        p.bankedGold = Math.Max(0, legacy.bankedGold);
        p.ancientShards = Math.Max(0, legacy.ancientShards);
        p.permanentHealthBonus = Math.Max(0, legacy.permanentHealthBonus);
        p.unlockedWorlds = (legacy.unlockedWorlds != null && legacy.unlockedWorlds.Count > 0)
            ? new List<string>(legacy.unlockedWorlds)
            : new List<string> { "LostKingdom" };
        p.achievements = legacy.achievements != null ? new List<string>(legacy.achievements) : new List<string>();

        if (legacy.lostCache != null && legacy.lostCache.gold > 0 && !string.IsNullOrEmpty(legacy.lostCache.cacheId))
        {
            LostCacheData cache = new LostCacheData();
            cache.present = true;
            cache.cacheId = legacy.lostCache.cacheId;
            cache.biome = legacy.lostCache.biome ?? "";
            cache.gold = legacy.lostCache.gold;
            p.lostCache = cache;
        }

        if (pendingTx != null && RogueliteSettlement.IsValidRunId(pendingTx.runId))
        {
            // The M1 profile is saved BEFORE the transaction is marked applied, so "applied" OR "listed as processed" means already credited.
            bool credited = pendingTx.applied ||
                            (legacy.processedTransactions != null && legacy.processedTransactions.Contains(pendingTx.transactionId));
            int txGold = Math.Max(0, pendingTx.gold);
            int txXp = Math.Max(0, pendingTx.xp);
            if (!credited)
            {
                p.totalXp = RogueliteSettlement.SafeAdd(p.totalXp, txXp);
                p.bankedGold = RogueliteSettlement.SafeAdd(p.bankedGold, txGold);
                p.stats.lifetimeGoldBanked = RogueliteSettlement.SafeAdd(p.stats.lifetimeGoldBanked, txGold);
            }
            SettlementRecord rec = new SettlementRecord();
            rec.runId = pendingTx.runId;
            rec.outcome = SettlementOutcome.Extracted;
            rec.gold = txGold;
            rec.xp = txXp;
            rec.utcTicks = DateTime.UtcNow.Ticks;
            p.settlements.Add(rec);
            p.stats.runsExtracted++;
        }

        if (liveRun != null && !RogueliteSettlement.IsSettled(p, liveRun.runId))
        {
            string error;
            RogueliteSettlement.ApplyGrant(p, liveRun.runId, RogueliteSettlement.LegacyEventId(liveRun.runId),
                Math.Max(0, liveRun.temporaryGold), Math.Max(0, liveRun.temporaryXP), out error);
        }

        p.Normalize();
        return p;
    }

    /// <summary>
    /// Converts a legacy run file to the new format. Credits the run's XP at most once (reward event LEGACY:{runId}).
    /// Returns null if the run was already settled (its file is then removed). The legacy bytes are archived first.
    /// </summary>
    public static RunStateData ConvertLegacyRun(RogueliteSaveStore store, RunEval candidate, ref PlayerProfileData profile)
    {
        ArchiveLegacyFile(store, candidate.path, "run");
        LegacyRunV0 legacy = candidate.legacy;

        if (RogueliteSettlement.IsSettled(profile, legacy.runId))
        {
            store.FileSystem.Delete(candidate.path);
            return null;
        }

        string eventId = RogueliteSettlement.LegacyEventId(legacy.runId);
        if (!RogueliteSettlement.HasEvent(profile, legacy.runId, eventId))
        {
            PlayerProfileData next = RogueliteSettlement.Clone(profile);
            string error;
            RogueliteSettlement.ApplyGrant(next, legacy.runId, eventId, Math.Max(0, legacy.temporaryGold), Math.Max(0, legacy.temporaryXP), out error);
            store.CommitProfile(next);
            profile = next;
        }

        return LegacyRunToRunState(legacy);
    }

    /// <summary>Pure field mapping of an M1 run to the progress-only run format. Reads and writes nothing (used by the read-only PLAN phase).</summary>
    public static RunStateData LegacyRunToRunState(LegacyRunV0 legacy)
    {
        RunStateData run = new RunStateData();
        run.runId = legacy.runId;
        run.seed = legacy.seed;
        run.biome = legacy.biome;
        run.roomIndex = legacy.roomIndex;
        run.roomsTotal = legacy.roomsTotal;
        run.currentHealth = legacy.currentHealth;
        run.bossDefeated = legacy.bossDefeated;
        run.extractionUnlocked = legacy.extractionUnlocked;
        return run;
    }
}
