using System;
using System.Collections.Generic;
using UnityEngine;

public enum RewardOutcome { Granted, Duplicate, Failed, Ignored }
public enum SettleResult { NotInRun, Locked, Settled, AlreadySettled, SaveFailed }

/// <summary>What the player sees on the expedition summary screen (filled at settlement; display only).</summary>
public class ExpeditionSummary
{
    public bool extracted;
    public string biome = "";
    public int goldBanked;
    public int goldLost;
    public int xpEarned;
    public int shardsEarned;
    public int enemies;
    public int chests;
    public int objectives;
    public bool bossDefeated;
    public int itemsBanked;
    public int itemsLost;
    public int cacheCreated;
    public int cacheForfeited;
    public string realmUnlocked = "";
    public int roomsReached;
    public int roomsTotal;
    // ---- adaptive-difficulty inputs (derived at settlement; display + next-expedition API request only)
    public int deaths;              // 1 if this expedition ended in defeat, else 0
    public int damageTaken;         // total damage absorbed this expedition
    public float expeditionSeconds; // approximate wall-clock duration of this expedition
    public int flasksUsed;          // healing flasks drunk this expedition
}

/// <summary>
/// All rules for loading, rewarding, settling and starting expeditions, as plain C# (no scene objects).
/// RogueliteGameManager is a thin MonoBehaviour around this class, and the editor test runner drives the same class
/// against an in-memory file system, so the tests exercise the code the game actually runs.
///
/// Core rules:
///  * Every state change is built on a CLONE of the profile, committed atomically, and only then adopted. If the commit
///    fails nothing is reported as granted/settled and the in-memory state is unchanged.
///  * Rewards are logical events keyed by (runId, reward id). Credit + record are one commit, so a replay can never pay twice.
///  * Settlement is keyed by the stable runId in the profile's ledger. A settled run can never resume or earn again.
///  * A profile that cannot be loaded safely puts the session in a fault state in which NOTHING is written.
/// </summary>
public class RogueliteSession
{
    private readonly RogueliteSaveStore store;
    private readonly Action<string> notify;

    public PlayerProfileData Profile { get; private set; }
    public RunStateData ActiveRun { get; private set; }
    public bool ProfileFault { get; private set; }
    public bool RunFault { get; private set; }
    /// <summary>The profile's reward ledger belongs to a different expedition than the saved run file. Everything is preserved; see ResolveMismatchByForfeiting.</summary>
    public bool ExpeditionMismatch { get; private set; }
    public string MismatchProfileRunId { get; private set; }
    public string MismatchRunId { get; private set; }
    public int MismatchGold { get; private set; }
    public string FaultMessage { get; private set; }
    public int CommitFailureStreak { get; private set; }
    public bool PendingDeath { get; private set; }
    public readonly List<string> StartupNotices = new List<string>();
    public ExpeditionSummary LastSummary { get; private set; }
    /// <summary>Time.unscaledTime of the last successful save (profile commit or checkpoint); drives the "Progress saved" indicator.</summary>
    public static float LastSaveTime;

    public bool InRun { get { return ActiveRun != null; } }

    public RogueliteSession(RogueliteSaveStore saveStore, Action<string> notifier)
    {
        store = saveStore;
        notify = notifier;
        Profile = new PlayerProfileData();   // inert placeholder so UI code never sees null; never written to disk
        FaultMessage = "";
        MismatchProfileRunId = "";
        MismatchRunId = "";
    }

    private void Notify(string text)
    {
        if (notify != null) notify(text);
    }

    // ============================================================================== startup
    public void Startup()
    {
        StartupLoadResult all = store.LoadAll();   // PLAN (read-only) first; nothing is written while a mismatch or unreadable run blocks
        ProfileLoadResult pr = all.profile;
        if (!pr.IsUsable)
        {
            ProfileFault = true;
            FaultMessage = "Save data could not be read safely. Nothing was changed or deleted. See the Console and docs/SAVE_RECOVERY.md.";
            Debug.LogError("[Roguelite] " + pr.message);
            StartupNotices.Add(FaultMessage);
            return;
        }
        Profile = pr.profile;
        if (!string.IsNullOrEmpty(pr.message))
        {
            Debug.LogWarning("[Roguelite] " + pr.message);
            StartupNotices.Add(pr.message);
        }

        ApplyRunLoad(all.run);
    }

    /// <summary>Applies the outcome of loading the expedition checkpoint (at startup, and again after a mismatch was resolved).</summary>
    private void ApplyRunLoad(RunLoadResult rr)
    {
        if (rr.profile != null) Profile = rr.profile;
        if (!string.IsNullOrEmpty(rr.message))
        {
            if (rr.status == RunLoadStatus.Unreadable || rr.status == RunLoadStatus.Unsupported || rr.status == RunLoadStatus.IoError || rr.status == RunLoadStatus.Mismatch)
                Debug.LogError("[Roguelite] " + rr.message);
            else
                Debug.LogWarning("[Roguelite] " + rr.message);
        }

        ExpeditionMismatch = false;
        switch (rr.status)
        {
            case RunLoadStatus.Ok:
            case RunLoadStatus.Recovered:
            case RunLoadStatus.MigratedLegacy:
                ActiveRun = rr.run;
                RunFault = false;
                if (!ProfileFault) FaultMessage = "";
                if (!string.IsNullOrEmpty(rr.message)) StartupNotices.Add(rr.message);
                break;
            case RunLoadStatus.None:
                ActiveRun = null;
                RunFault = false;
                if (!ProfileFault) FaultMessage = "";
                if (!string.IsNullOrEmpty(rr.message)) StartupNotices.Add(rr.message);
                ResolveOrphanExpedition();
                break;
            case RunLoadStatus.Mismatch:
                // The profile holds unbanked rewards of expedition A but the saved run is expedition B. Nothing is resumed, repaired,
                // forfeited or deleted; new expeditions are blocked until the player restores the matching file or resolves it explicitly.
                ActiveRun = null;
                RunFault = true;
                ExpeditionMismatch = true;
                MismatchProfileRunId = rr.mismatchProfileRunId;
                MismatchRunId = rr.mismatchRunId;
                MismatchGold = rr.mismatchGold;
                FaultMessage = "Your saved expedition does not match your profile's pending rewards (" + rr.mismatchGold + " gold). Nothing was changed or forfeited. See the Console and docs/SAVE_RECOVERY.md.";
                StartupNotices.Add(FaultMessage);
                break;
            default:
                // Unreadable / unsupported / I/O error: the expedition files are preserved untouched and new expeditions are blocked.
                ActiveRun = null;
                RunFault = true;
                FaultMessage = "Your expedition save could not be read. Its files were preserved and new expeditions are blocked. See the Console and docs/SAVE_RECOVERY.md.";
                StartupNotices.Add(FaultMessage);
                break;
        }
        RefreshRunView();
    }

    /// <summary>
    /// EXPLICIT resolution of a profile/run mismatch: the profile's pending expedition (whose run file is not the saved one) is closed
    /// with an 'Abandoned' ledger entry that records the exact gold forfeited, the player is told that amount, XP is kept,
    /// and the saved expedition is then loaded under the normal rules. Nothing happens unless this is called deliberately.
    /// Idempotent: once resolved there is no mismatch, so a repeat does nothing.
    /// </summary>
    public bool ResolveMismatchByForfeiting()
    {
        if (ProfileFault || !ExpeditionMismatch) return false;
        string blockRunId = MismatchProfileRunId;
        PlayerProfileData next = RogueliteSettlement.Clone(Profile);
        if (next.expedition.runId != blockRunId || RogueliteSettlement.IsSettled(next, blockRunId))
        {
            Debug.LogError("[Roguelite] The mismatch could not be resolved: the profile changed since it was detected. Nothing was changed. Restart the game.");
            return false;
        }
        SettlementRecord record = RogueliteSettlement.ApplyAbandon(next);
        if (record == null || !TryCommitProfile(next))
        {
            Notify("Saving failed, so the mismatch was NOT resolved and nothing was forfeited.");
            return false;
        }
        string text = "Forfeited " + record.gold + " unbanked gold of expedition " + RogueliteSaveStore.ShortId(blockRunId) +
                      " (recorded as Abandoned in your ledger). Your XP is kept.";
        Debug.LogWarning("[Roguelite] " + text);
        ApplyRunLoad(store.LoadRun(Profile));
        Notify(text);
        return true;
    }

    private bool ForeignLedgerBlocks(string runId)
    {
        string foreign;
        int gold;
        int xp;
        if (!RogueliteSettlement.FindExpeditionMismatch(Profile, runId, out foreign, out gold, out xp)) return false;
        Debug.LogError("[Roguelite] Refused: the profile's reward ledger belongs to expedition " + RogueliteSaveStore.ShortId(foreign) + " (" + gold +
                       " unbanked gold), not to the live expedition " + RogueliteSaveStore.ShortId(runId) + ". Nothing was changed or forfeited.");
        return true;
    }

    /// <summary>
    /// The profile still holds a reward ledger for an expedition whose run file is GENUINELY missing (both files absent, nothing unreadable).
    /// Its unbanked gold is forfeited through an explicit, ledgered 'Abandoned' entry and the player is told. XP stays.
    /// This is never applied while an unreadable run save exists (RunFault).
    /// </summary>
    private bool ResolveOrphanExpedition()
    {
        if (ProfileFault || RunFault || InRun) return true;
        string orphan = Profile.expedition.runId;
        if (string.IsNullOrEmpty(orphan)) return true;
        if (RogueliteSettlement.IsSettled(Profile, orphan))
        {
            // Should not happen (settlement clears the block). Clear it safely.
            PlayerProfileData clean = RogueliteSettlement.Clone(Profile);
            clean.expedition = new ExpeditionLedgerData();
            return TryCommitProfile(clean);
        }

        PlayerProfileData next = RogueliteSettlement.Clone(Profile);
        SettlementRecord rec = RogueliteSettlement.ApplyAbandon(next);
        if (!TryCommitProfile(next)) return false;
        string text = "Your last expedition's save file was missing, so its " + (rec != null ? rec.gold : 0) + " unbanked gold was forfeited. Your XP is kept.";
        Debug.LogWarning("[Roguelite] " + text);
        StartupNotices.Add(text);
        Notify(text);
        return true;
    }

    // ============================================================================== commit helper
    /// <summary>Commits next atomically. On success it becomes the live profile; on failure the live profile is unchanged.</summary>
    private bool TryCommitProfile(PlayerProfileData next)
    {
        try
        {
            store.CommitProfile(next);
        }
        catch (Exception e)
        {
            CommitFailureStreak++;
            Debug.LogError("[Roguelite] Saving the profile failed; nothing was granted or settled: " + e.GetType().Name + ": " + e.Message);
            return false;
        }
        Profile = next;
        CommitFailureStreak = 0;
        LastSaveTime = Time.unscaledTime;
        return true;
    }

    private void RefreshRunView()
    {
        if (ActiveRun == null) return;
        int gold, xp, enemies, chests;
        RogueliteSettlement.SumEvents(Profile, ActiveRun.runId, out gold, out xp, out enemies, out chests);
        ActiveRun.temporaryGold = gold;
        ActiveRun.temporaryXP = xp;
        ActiveRun.enemiesDefeated = enemies;
        ActiveRun.chestsOpened = chests;
        int objectives, shards, items; bool boss;
        RogueliteSettlement.SumExtras(Profile, ActiveRun.runId, out objectives, out shards, out items, out boss);
        ActiveRun.objectivesDone = objectives;
        ActiveRun.shardsEarned = shards;
        ActiveRun.itemsFound = items;
        if (boss) ActiveRun.bossDefeated = true;
    }

    private ExpeditionSummary BuildSummary(bool extracted)
    {
        RefreshRunView();
        ExpeditionSummary s = new ExpeditionSummary();
        s.extracted = extracted;
        s.biome = ActiveRun.biome;
        s.xpEarned = ActiveRun.temporaryXP;
        s.shardsEarned = ActiveRun.shardsEarned;
        s.enemies = ActiveRun.enemiesDefeated;
        s.chests = ActiveRun.chestsOpened;
        s.objectives = ActiveRun.objectivesDone;
        s.bossDefeated = ActiveRun.bossDefeated;
        s.itemsLost = extracted ? 0 : ActiveRun.itemsFound;
        s.roomsReached = ActiveRun.roomIndex + 1;
        s.roomsTotal = ActiveRun.roomsTotal;
        s.deaths = extracted ? 0 : 1;
        s.damageTaken = ActiveRun.damageTaken;
        s.expeditionSeconds = Mathf.Max(0f, Time.unscaledTime - ActiveRun.runStartTime);
        s.flasksUsed = ActiveRun.flasksUsed;
        return s;
    }

    private void FinalizeRun()
    {
        ActiveRun = null;
        PendingDeath = false;
        try
        {
            store.DeleteRunFiles();
        }
        catch (Exception e)
        {
            // The settlement is already committed. A leftover file is reconciled against the ledger and removed at the next startup.
            Debug.LogWarning("[Roguelite] The settled expedition's save file could not be removed now (it is ignored and removed at the next start): " + e.Message);
        }
    }

    // ============================================================================== expedition start
    public bool StartNewRun(string biome, int roomCount, int seed, string runId)
    {
        return StartNewRun(biome, roomCount, seed, runId, 0);
    }

    /// <summary>generatorVersion 2 = designed-room levels; 0 = the P3 corridor (kept for old saves and the M2 tests).</summary>
    public bool StartNewRun(string biome, int roomCount, int seed, string runId, int generatorVersion)
    {
        return StartNewRun(biome, roomCount, seed, runId, generatorVersion, 1f, 1f);
    }

    /// <summary>enemyCountMult/hazardDensityMult: resolved adaptive-difficulty multipliers for this run (1f = neutral,
    /// i.e. unmodified generation). Always 1f unless an AI difficulty response was fetched and applied by the caller.</summary>
    public bool StartNewRun(string biome, int roomCount, int seed, string runId, int generatorVersion, float enemyCountMult, float hazardDensityMult)
    {
        if (ProfileFault || RunFault) { Notify(FaultMessage); return false; }
        if (InRun) { Notify("An expedition is already active. Resume or abandon it first."); return false; }
        if (!RogueliteSettlement.IsValidBiome(biome) || !RogueliteSettlement.IsValidRunId(runId))
        {
            Debug.LogError("[Roguelite] StartNewRun refused: invalid biome or run id.");
            return false;
        }
        if (RogueliteSettlement.IsSettled(Profile, runId)) { Debug.LogError("[Roguelite] StartNewRun refused: run id was already used."); return false; }
        if (!ResolveOrphanExpedition()) return false;

        RunStateData run = new RunStateData();
        run.runId = runId;
        run.seed = seed;
        run.biome = biome;
        run.roomIndex = 0;
        run.roomsTotal = Mathf.Clamp(roomCount, 5, 12);
        run.currentHealth = generatorVersion == 0 ? 100 + Profile.permanentHealthBonus : RogueliteItems.ComputeStats(Profile).maxHealth;
        run.generatorVersion = generatorVersion == 2 ? 2 : 0;
        run.objectivesRequired = run.generatorVersion == 2 ? RogueliteLevelGen.ObjectivesPerRun : 0;
        run.extractionUnlocked = false;
        run.damageTaken = 0;
        run.runStartTime = Time.unscaledTime;
        run.enemyCountMult = Mathf.Clamp(enemyCountMult, 0.5f, 2f);
        run.hazardDensityMult = Mathf.Clamp(hazardDensityMult, 0.5f, 2f);
        try
        {
            store.CommitRun(run);
        }
        catch (Exception e)
        {
            CommitFailureStreak++;
            Debug.LogError("[Roguelite] The new expedition could not be saved and was not started: " + e.GetType().Name + ": " + e.Message);
            Notify("The new expedition could not be saved, so it was not started. Check disk space and permissions.");
            return false;
        }
        CommitFailureStreak = 0;   // the disk accepted a write again
        ActiveRun = run;
        RefreshRunView();
        Notify("Expedition started. Seed: " + seed);
        return true;
    }

    // ============================================================================== rewards
    /// <summary>
    /// Grants a logical reward once. rewardId must be stable across regeneration of the same seeded expedition
    /// (enemies: E:{room}:{n}, chests: C:{room}:{n}). XP, gold and the "already granted" record are ONE atomic commit.
    /// </summary>
    public RewardOutcome GrantReward(string rewardId, int gold, int xp)
    {
        return GrantReward(rewardId, gold, xp, 0, "");
    }

    /// <summary>Schema 2: shards become permanent with the grant; the item is run loot (banked on extraction, lost on death).</summary>
    public RewardOutcome GrantReward(string rewardId, int gold, int xp, int shards, string itemCode)
    {
        if (ProfileFault || !InRun || PendingDeath) return RewardOutcome.Ignored;
        if (!RogueliteSettlement.IsValidEventId(rewardId))
        {
            Debug.LogError("[Roguelite] A reward without a valid stable id was refused and NOT granted (id='" + rewardId + "'). This is a bug.");
            return RewardOutcome.Ignored;
        }
        string runId = ActiveRun.runId;
        if (RogueliteSettlement.IsSettled(Profile, runId))
        {
            Debug.LogWarning("[Roguelite] Reward refused: this expedition is already settled.");
            return RewardOutcome.Ignored;
        }
        if (ForeignLedgerBlocks(runId)) return RewardOutcome.Ignored;

        PlayerProfileData next = RogueliteSettlement.Clone(Profile);
        string error;
        GrantResult result = RogueliteSettlement.ApplyGrant(next, runId, rewardId, gold, xp, shards, itemCode, out error);
        if (result == GrantResult.Duplicate)
        {
            Notify("Reward already claimed.");
            return RewardOutcome.Duplicate;
        }
        if (result == GrantResult.Rejected)
        {
            Debug.LogError("[Roguelite] Reward '" + rewardId + "' was rejected: " + error);
            return RewardOutcome.Ignored;
        }
        if (!TryCommitProfile(next))
        {
            Notify("Saving failed, so this reward was NOT granted. Check disk space and permissions.");
            return RewardOutcome.Failed;
        }
        RefreshRunView();
        if (gold > 0) Notify("Found " + gold + " expedition gold.");
        if (shards > 0) Notify("+" + shards + " Ancient Shard" + (shards == 1 ? "" : "s") + " (permanent).");
        if (ActiveRun.generatorVersion == 2)
        {
            if (rewardId.StartsWith("B:", StringComparison.Ordinal)) Notify("The realm guardian has fallen!");
            else if (rewardId.StartsWith("O:", StringComparison.Ordinal)) Notify("Objective complete (" + ActiveRun.objectivesDone + "/" + ActiveRun.objectivesRequired + ").");
            EvaluateUnlock();
        }
        string ib; int ir, il;
        if (!string.IsNullOrEmpty(itemCode) && RogueliteItems.TryDecodeCode(itemCode, out ib, out ir, out il))
            Notify("Found " + RogueliteItems.DisplayName(new ItemData { baseId = ib, rarity = ir, level = il }) + " (extract to keep it).");
        return RewardOutcome.Granted;
    }

    // ============================================================================== progress (run file only, no economy)
    public void Checkpoint()
    {
        if (!InRun || RunFault) return;
        try
        {
            store.CommitRun(ActiveRun);
            LastSaveTime = Time.unscaledTime;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Roguelite] Expedition checkpoint failed (progress only, no rewards are affected): " + e.Message);
        }
    }

    public void AdvanceRoom()
    {
        if (!InRun) return;
        ActiveRun.roomIndex = Mathf.Min(ActiveRun.roomIndex + 1, ActiveRun.roomsTotal - 1);
        if (ActiveRun.roomIndex >= ActiveRun.roomsTotal - 1)
        {
            if (ActiveRun.generatorVersion == 2) { ActiveRun.finalRoomReached = true; EvaluateUnlock(); }
            else ActiveRun.extractionUnlocked = true;
        }
        Checkpoint();
    }

    /// <summary>
    /// Designed levels (v2): extraction opens only when the boss chamber was reached, the realm boss is defeated and every
    /// objective is complete. Boss and objectives come from the reward ledger, so they cannot be faked by the run file.
    /// </summary>
    public bool EvaluateUnlock()
    {
        if (!InRun || ActiveRun.generatorVersion != 2 || ActiveRun.extractionUnlocked) return InRun && ActiveRun.extractionUnlocked;
        RefreshRunView();
        if (ActiveRun.finalRoomReached && ActiveRun.bossDefeated && ActiveRun.objectivesDone >= ActiveRun.objectivesRequired)
        {
            ActiveRun.extractionUnlocked = true;
            Notify("The extraction portal awakens. Return to it to bank your loot.");
            Checkpoint();
        }
        return ActiveRun.extractionUnlocked;
    }

    public void ReachRoom(int index)
    {
        if (!InRun) return;
        int clamped = Mathf.Clamp(index, 0, ActiveRun.roomsTotal - 1);
        if (clamped <= ActiveRun.roomIndex) return;
        ActiveRun.roomIndex = clamped;
        if (clamped >= ActiveRun.roomsTotal - 1)
        {
            if (ActiveRun.generatorVersion == 2)
            {
                ActiveRun.finalRoomReached = true;
                Notify("You enter the guardian's chamber.");
                EvaluateUnlock();
            }
            else
            {
                ActiveRun.extractionUnlocked = true;
                Notify("Final chamber reached. The extraction portal is active.");
            }
        }
        Checkpoint();
    }

    // ============================================================================== settlement
    public SettleResult Extract()
    {
        if (ProfileFault || !InRun) return SettleResult.NotInRun;
        if (!ActiveRun.extractionUnlocked)
        {
            Notify("Extraction is locked. Reach the final chamber first.");
            return SettleResult.Locked;
        }
        string runId = ActiveRun.runId;
        if (RogueliteSettlement.IsSettled(Profile, runId))
        {
            FinalizeRun();
            Notify("This expedition was already settled.");
            return SettleResult.AlreadySettled;
        }
        if (ForeignLedgerBlocks(runId))
        {
            Notify("Your profile and expedition do not match, so nothing was settled. See the Console.");
            return SettleResult.NotInRun;
        }

        PlayerProfileData next = RogueliteSettlement.Clone(Profile);
        ExpeditionSummary summary = BuildSummary(true);
        bool hadNext = false;
        int idx = Array.IndexOf(RogueliteSettlement.RealmOrder, ActiveRun.biome);
        if (idx >= 0 && idx + 1 < RogueliteSettlement.RealmOrder.Length) hadNext = Profile.unlockedWorlds.Contains(RogueliteSettlement.RealmOrder[idx + 1]);
        int stashBefore = next.stash.Count;
        SettlementRecord rec = RogueliteSettlement.ApplyExtraction(next, runId, ActiveRun.generatorVersion == 2 ? ActiveRun.biome : "");
        if (!TryCommitProfile(next))
        {
            Notify("Extraction could not be saved. Your expedition is intact; try again.");
            return SettleResult.SaveFailed;
        }
        summary.goldBanked = rec.gold;
        summary.itemsBanked = Profile.stash.Count - stashBefore;
        if (!hadNext && idx >= 0 && idx + 1 < RogueliteSettlement.RealmOrder.Length && Profile.unlockedWorlds.Contains(RogueliteSettlement.RealmOrder[idx + 1]))
            summary.realmUnlocked = RogueliteSettlement.RealmOrder[idx + 1];
        LastSummary = summary;
        FinalizeRun();
        Notify("Extraction successful. Rewards banked.");
        if (summary.realmUnlocked.Length > 0) Notify("New realm unlocked: " + summary.realmUnlocked + ".");
        return SettleResult.Settled;
    }

    public SettleResult Die()
    {
        if (ProfileFault || !InRun) return SettleResult.NotInRun;
        string runId = ActiveRun.runId;
        if (RogueliteSettlement.IsSettled(Profile, runId))
        {
            FinalizeRun();
            return SettleResult.AlreadySettled;
        }
        if (ForeignLedgerBlocks(runId))
        {
            Notify("Your profile and expedition do not match, so nothing was settled. See the Console.");
            return SettleResult.NotInRun;
        }

        PlayerProfileData next = RogueliteSettlement.Clone(Profile);
        ExpeditionSummary summary = BuildSummary(false);
        SettlementRecord rec = RogueliteSettlement.ApplyDeath(next, runId, ActiveRun.biome);
        if (!TryCommitProfile(next))
        {
            PendingDeath = true;   // rewards are paused and the game retries until the defeat is saved
            Notify("Your defeat could not be saved yet. Retrying...");
            return SettleResult.SaveFailed;
        }
        summary.goldLost = rec.gold;
        summary.cacheCreated = rec.cacheGoldCreated;
        summary.cacheForfeited = rec.cacheGoldForfeited;
        LastSummary = summary;
        FinalizeRun();

        string text = "You were defeated. Unbanked loot was lost; permanent XP remains.";
        if (rec.cacheGoldCreated > 0) text += " You left a Lost Cache behind.";
        else if (rec.cacheGoldForfeited > 0)
        {
            text += " Another Lost Cache could not be created: an unrecovered cache already exists.";
            Debug.LogWarning("[Roguelite] A new Lost Cache (" + rec.cacheGoldForfeited + " gold) was NOT created because an unrecovered cache already exists. The existing cache was preserved.");
        }
        Notify(text);
        return SettleResult.Settled;
    }

    /// <summary>Editor/development tool only. One atomic commit: gold is added and the cache cleared together, so it cannot be claimed twice.</summary>
    public bool RecoverLostCache()
    {
        if (ProfileFault || !Profile.lostCache.present)
        {
            Notify("No lost cache is waiting.");
            return false;
        }
        PlayerProfileData next = RogueliteSettlement.Clone(Profile);
        int gold = next.lostCache.gold;
        next.bankedGold = RogueliteSettlement.SafeAdd(next.bankedGold, gold);
        next.lostCache = new LostCacheData();
        if (!TryCommitProfile(next))
        {
            Notify("Saving failed, so the lost cache was NOT claimed.");
            return false;
        }
        Notify("Recovered " + gold + " gold from the Lost Cache.");
        return true;
    }
    // ============================================================================== schema 2: hub operations (each one atomic commit)
    private bool HubOnly(string what)
    {
        if (ProfileFault) { Notify(FaultMessage); return false; }
        if (InRun) { Notify(what + " is only possible in the hub."); return false; }
        return true;
    }

    private bool CommitHub(PlayerProfileData next, string failText)
    {
        string reason;
        if (!SaveValidator.ValidateProfile(next, out reason)) { Debug.LogError("[Roguelite] Refused an invalid profile change: " + reason); Notify(failText); return false; }
        if (!TryCommitProfile(next)) { Notify(failText + " Saving failed; nothing changed."); return false; }
        return true;
    }

    public bool EquipItem(string uid)
    {
        if (!HubOnly("Changing equipment")) return false;
        ItemData item = RogueliteItems.FindItem(Profile, uid);
        ItemBase b = RogueliteItems.BaseOf(item);
        if (b == null) { Notify("That item is not in your stash."); return false; }
        PlayerProfileData next = RogueliteSettlement.Clone(Profile);
        if (b.slot == ItemSlot.Weapon) next.equippedWeapon = uid;
        else if (b.slot == ItemSlot.Armor) next.equippedArmor = uid;
        else next.equippedTrinket = uid;
        if (!CommitHub(next, "Could not equip the item.")) return false;
        Notify("Equipped " + RogueliteItems.DisplayName(item) + ".");
        return true;
    }

    public bool UnequipSlot(ItemSlot slot)
    {
        if (!HubOnly("Changing equipment")) return false;
        PlayerProfileData next = RogueliteSettlement.Clone(Profile);
        if (slot == ItemSlot.Weapon) next.equippedWeapon = "";
        else if (slot == ItemSlot.Armor) next.equippedArmor = "";
        else next.equippedTrinket = "";
        if (!CommitHub(next, "Could not unequip the item.")) return false;
        Notify(slot == ItemSlot.Weapon ? "Weapon unequipped (Runed Longsword in hand)." : slot + " slot emptied.");
        return true;
    }

    public bool SalvageItem(string uid)
    {
        if (!HubOnly("Salvaging")) return false;
        ItemData item = RogueliteItems.FindItem(Profile, uid);
        if (item == null) { Notify("That item is not in your stash."); return false; }
        PlayerProfileData next = RogueliteSettlement.Clone(Profile);
        int value = RogueliteItems.SalvageValue(item);
        next.stash.RemoveAll(i => i.uid == uid);
        if (next.equippedWeapon == uid) next.equippedWeapon = "";
        if (next.equippedArmor == uid) next.equippedArmor = "";
        if (next.equippedTrinket == uid) next.equippedTrinket = "";
        next.bankedGold = RogueliteSettlement.SafeAdd(next.bankedGold, value);
        next.itemsSalvaged++;
        if (!CommitHub(next, "Could not salvage the item.")) return false;
        Notify("Salvaged " + RogueliteItems.DisplayName(item) + " for " + value + " gold.");
        return true;
    }

    public bool SpendAttributePoint(string attribute)
    {
        if (!HubOnly("Training")) return false;
        if (RogueliteItems.AttributePointsAvailable(Profile) <= 0) { Notify("No attribute points available. Earn XP to level up."); return false; }
        PlayerProfileData next = RogueliteSettlement.Clone(Profile);
        switch (attribute)
        {
            case "vitality": next.vitality++; break;
            case "might": next.might++; break;
            case "agility": next.agility++; break;
            default: return false;
        }
        if (RogueliteItems.GetAttribute(next, attribute) > RogueliteItems.MaxAttributeRank) { Notify("That attribute is at its maximum."); return false; }
        if (!CommitHub(next, "Could not spend the attribute point.")) return false;
        Notify("+1 " + attribute + ".");
        return true;
    }

    public bool BuyUpgrade(string upgradeId)
    {
        if (!HubOnly("Crystal upgrades")) return false;
        CrystalUpgrade u = RogueliteItems.FindUpgrade(upgradeId);
        if (u == null) return false;
        int rank = RogueliteItems.GetUpgradeRank(Profile, upgradeId);
        if (rank >= u.maxRank) { Notify(u.name + " is already at its maximum rank."); return false; }
        int gold = RogueliteItems.UpgradeGoldCost(u, rank), shards = RogueliteItems.UpgradeShardCost(u, rank);
        if (Profile.bankedGold < gold || Profile.ancientShards < shards) { Notify("Not enough banked gold or Ancient Shards (" + gold + " gold, " + shards + " shards)."); return false; }
        PlayerProfileData next = RogueliteSettlement.Clone(Profile);
        next.bankedGold -= gold;
        next.ancientShards -= shards;
        UpgradeRankData entry = next.upgrades.Find(x => x.id == upgradeId);
        if (entry == null) { entry = new UpgradeRankData { id = upgradeId }; next.upgrades.Add(entry); }
        entry.rank = rank + 1;
        if (!CommitHub(next, "Could not buy the upgrade.")) return false;
        Notify(u.name + " rank " + entry.rank + " unlocked.");
        return true;
    }

    // ============================================================================== schema 2: expedition progress (run file only, no economy)
    public bool UseFlask(int maxFlasks)
    {
        if (!InRun || ActiveRun.flasksUsed >= maxFlasks) return false;
        ActiveRun.flasksUsed++;
        Checkpoint();
        return true;
    }

    public void SetRunHealth(int health)
    {
        if (!InRun) return;
        ActiveRun.currentHealth = Mathf.Clamp(health, 0, 100000);
    }

    public void ClearSummary() { LastSummary = null; }
}
