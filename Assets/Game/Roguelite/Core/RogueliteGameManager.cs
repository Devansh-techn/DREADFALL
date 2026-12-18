using System;
using System.IO;
using UnityEngine;

public enum GameScreen { MainMenu, Loading, Hub, Expedition, Summary }

/// <summary>
/// Scene-facing wrapper around RogueliteSession (which holds every save/reward/settlement rule).
/// This class adds what needs Unity: the singleton, the game-flow state (menu, loading, hub, expedition, summary),
/// world rebuilds, HUD notices and the retry timer.
/// </summary>
public class RogueliteGameManager : MonoBehaviour
{
    public static RogueliteGameManager Instance { get; private set; }
    public PlayerProfileData Profile { get { return session != null ? session.Profile : null; } }
    public RunStateData ActiveRun { get { return session != null ? session.ActiveRun : null; } }
    public bool InRun { get { return session != null && session.InRun; } }
    public RogueliteSession Session { get { return session; } }
    public ExpeditionSummary LastSummary { get { return session != null ? session.LastSummary : null; } }
    public event Action<string> Message;

    /// <summary>Current screen. The main menu is shown first in a normal launch; tests and the legacy flow go straight to the hub.</summary>
    public GameScreen Screen { get; private set; } = GameScreen.Hub;
    public string LoadingText { get; private set; } = "";
    public float LoadingStarted { get; private set; }
    /// <summary>Set before the manager wakes to start on the main menu (RogueliteBootstrap does this for a normal launch).</summary>
    public static bool StartOnMainMenu;
    public static bool UseDesignedLevels = true;

    private RogueliteSession session;
    private bool noticesDelivered;
    private int noticeFrame;
    private float nextDeathRetry;
    private Action pendingLoad;
    private int loadFrames;

    // ---- adaptive difficulty: resolved multipliers for the NEXT expedition (1f,1f = neutral; always valid and playable)
    private float pendingEnemyCountMult = 1f;
    private float pendingHazardDensityMult = 1f;
    // Bumped every time a run starts, so a difficulty response that arrives after its target run already started
    // (and already consumed the pending multipliers) is recognised as stale and dropped instead of misapplied.
    private int difficultyGen;

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this; DontDestroyOnLoad(gameObject);
        session = new RogueliteSession(RogueliteSaveService.Store, Emit);
        session.Startup();
        noticeFrame = Time.frameCount + 3;   // the HUD subscribes a frame or two after startup
        if (StartOnMainMenu) Screen = GameScreen.MainMenu;
        RogueliteSettings.Apply();
    }

    private void Update()
    {
        if (session == null) return;
        if (!noticesDelivered && Time.frameCount >= noticeFrame)
        {
            noticesDelivered = true;
            for (int i = 0; i < session.StartupNotices.Count; i++) Emit(session.StartupNotices[i]);
            session.StartupNotices.Clear();
        }
        if (session.PendingDeath && Time.unscaledTime >= nextDeathRetry)
        {
            // The defeat could not be saved yet: keep retrying (rewards are paused meanwhile) until it commits.
            nextDeathRetry = Time.unscaledTime + 1.5f;
            SettleResult result = session.Die();
            if (result == SettleResult.Settled || result == SettleResult.AlreadySettled) AfterSettlement();
        }
        // Loading screen: show it for at least two rendered frames (and ~0.6 s) before the synchronous world build.
        if (pendingLoad != null)
        {
            loadFrames++;
            if (loadFrames >= 2 && Time.unscaledTime - LoadingStarted >= 0.6f)
            {
                Action a = pendingLoad;
                pendingLoad = null;
                a();
            }
        }
    }

    private void BeginLoading(string text, Action build)
    {
        LoadingText = text;
        LoadingStarted = Time.unscaledTime;
        loadFrames = 0;
        Screen = GameScreen.Loading;
        pendingLoad = build;
    }

    // ============================================================================== main menu
    public bool HasSaveToContinue { get { return session != null && !session.ProfileFault && (session.Profile.totalXp > 0 || session.Profile.bankedGold > 0 || session.Profile.settlements.Count > 0 || InRun); } }

    public void ContinueGame()
    {
        if (InRun) BeginLoading("Returning to " + RogueliteWorldBuilder.BiomeDisplayName(ActiveRun.biome) + "...", () => { RogueliteWorldBuilder.BuildExpedition(ActiveRun); Screen = GameScreen.Expedition; RogueliteAudio.SetContext(ActiveRun.biome); Emit("Expedition restored from its last checkpoint."); });
        else EnterHub();
    }

    /// <summary>
    /// New Game. With an existing save, its files are MOVED (never deleted) into a timestamped "archive-..." folder inside the
    /// save folder, then a fresh profile starts. The archive can be restored by moving the files back.
    /// </summary>
    public bool StartNewGame()
    {
        if (HasSaveToContinue || InRun || session.ProfileFault || session.RunFault)
        {
            string archived;
            if (!ArchiveSaves(out archived)) { Emit("Your current save could not be archived, so New Game was cancelled. Nothing was changed."); return false; }
            Emit("Previous save archived to " + archived + ".");
        }
        session = new RogueliteSession(RogueliteSaveService.Store, Emit);
        session.Startup();
        EnterHub();
        Emit("A new legend begins. Enter the Lost Kingdom portal to start your first expedition.");
        return true;
    }

    private bool ArchiveSaves(out string archiveDir)
    {
        return RogueliteSaveArchive.ArchiveForNewGame(RogueliteSaveService.Store, DateTime.UtcNow, out archiveDir);
    }

    public void ReturnToMainMenu()
    {
        Checkpoint();
        RogueliteWorldBuilder.BuildMenuBackdrop();
        Screen = GameScreen.MainMenu;
        RogueliteAudio.SetContext("menu");
    }

    public void EnterHub()
    {
        BeginLoading("Entering the Sanctuary...", () => { RogueliteWorldBuilder.BuildHub(); Screen = GameScreen.Hub; RogueliteAudio.SetContext("hub"); });
    }

    /// <summary>P5: the Proving Grounds (training yard; no expedition, no rewards, no profile change).</summary>
    public void EnterProvingGrounds()
    {
        if (InRun) return;
        BeginLoading("Entering the Proving Grounds...", () => { RogueliteProvingGrounds.Build(); Screen = GameScreen.Hub; RogueliteAudio.SetContext("realm_ForgottenDungeon"); });
    }

    // ============================================================================== expeditions
    public bool IsRealmUnlocked(string biome)
    {
        return Profile != null && (Profile.unlockedWorlds.Contains(biome) || !UseDesignedLevels);
    }

    public void StartNewRun(string biome = "LostKingdom", int roomCount = 7)
    {
        if (session == null) return;
        if (UseDesignedLevels && !IsRealmUnlocked(biome))
        {
            Emit(RogueliteWorldBuilder.BiomeDisplayName(biome) + " is sealed. Extract from the previous realm to unlock it.");
            RogueliteAudio.PlayUI("ui_error");
            return;
        }
        int seed = Guid.NewGuid().GetHashCode();
        string runId = Guid.NewGuid().ToString("N");
        int version = UseDesignedLevels ? 2 : 0;
        int rooms = version == 2 ? RogueliteLevelGen.DefaultRooms : roomCount;
        float enemyMult = pendingEnemyCountMult, hazardMult = pendingHazardDensityMult;
        pendingEnemyCountMult = 1f; pendingHazardDensityMult = 1f;
        difficultyGen++;   // invalidate any still-in-flight request from the expedition that just ended
        if (!session.StartNewRun(biome, rooms, seed, runId, version, enemyMult, hazardMult)) return;
        if (Screen == GameScreen.MainMenu || pendingLoad != null || !Application.isPlaying)
        {
            RogueliteWorldBuilder.BuildExpedition(session.ActiveRun);
            Screen = GameScreen.Expedition;
        }
        else
        {
            RogueliteAudio.Play("portal", Vector3.zero, .8f);
            // Build immediately (tests and resumes rely on it), then show the loading card briefly over the new world.
            RogueliteWorldBuilder.BuildExpedition(session.ActiveRun);
            Screen = GameScreen.Expedition;
            LoadingText = RogueliteWorldBuilder.BiomeDisplayName(biome);
            LoadingStarted = Time.unscaledTime;
        }
        RogueliteAudio.SetContext(biome);
    }

    public void ResumeRun()
    {
        if (!InRun) { Emit("No active expedition to resume."); return; }
        RogueliteWorldBuilder.BuildExpedition(ActiveRun);
        Screen = GameScreen.Expedition;
        RogueliteAudio.SetContext(ActiveRun.biome);
        Emit("Expedition restored from its last checkpoint.");
    }

    public void Checkpoint()
    {
        if (session != null) session.Checkpoint();
    }

    /// <summary>Grants a logical reward exactly once per (expedition, rewardId). See RogueliteSession.GrantReward.</summary>
    public RewardOutcome GrantReward(string rewardId, int gold, int xp)
    {
        return session != null ? session.GrantReward(rewardId, gold, xp) : RewardOutcome.Ignored;
    }

    /// <summary>Schema-2 grant (shards and item loot). Gold is scaled by the player's gold bonus before it is recorded.</summary>
    public RewardOutcome GrantReward(string rewardId, int gold, int xp, int shards, string itemCode)
    {
        if (session == null) return RewardOutcome.Ignored;
        int levelBefore = Profile.level;
        float mult = InRun && ActiveRun.generatorVersion == 2 ? RogueliteItems.ComputeStats(Profile).goldMultiplier : 1f;
        RewardOutcome r = session.GrantReward(rewardId, Mathf.RoundToInt(gold * mult), xp, shards, itemCode);
        if (r == RewardOutcome.Granted && Profile.level > levelBefore)
        {
            Emit("Level up! You reached level " + Profile.level + ". Spend your attribute point at the Ancient Crystal.");
            if (ThirdPersonExplorer.Active != null) RogueliteAudio.Play("levelup", ThirdPersonExplorer.Active.transform.position, .9f);
        }
        return r;
    }

    public bool UseFlask(int maxFlasks) { return session != null && session.UseFlask(maxFlasks); }

    public void AdvanceRoom()
    {
        if (session != null) session.AdvanceRoom();
    }

    /// <summary>
    /// Called by RogueliteRoomTracker when the player physically enters a chamber.
    /// Progress only ever moves forward, so wandering back does not lose it.
    /// </summary>
    public void ReachRoom(int index)
    {
        if (session != null) session.ReachRoom(index);
    }

    public void Extract()
    {
        if (session == null) return;
        SettleResult result = session.Extract();
        if (result == SettleResult.Settled || result == SettleResult.AlreadySettled)
        {
            if (Application.isPlaying) RogueliteAudio.Play("extract", ThirdPersonExplorer.Active != null ? ThirdPersonExplorer.Active.transform.position : Vector3.zero, 1f);
            AfterSettlement();
        }
    }

    public void Die()
    {
        if (session == null) return;
        SettleResult result = session.Die();
        if (result == SettleResult.Settled || result == SettleResult.AlreadySettled)
        {
            if (Application.isPlaying) RogueliteAudio.Play("death", Vector3.zero, .9f);
            AfterSettlement();
        }
    }

    private void AfterSettlement()
    {
        RogueliteWorldBuilder.BuildHub();
        RogueliteAudio.SetContext("hub");
        // Designed-level expeditions show the summary screen over the hub; the legacy flow goes straight back.
        Screen = session.LastSummary != null && UseDesignedLevels ? GameScreen.Summary : GameScreen.Hub;
        if (session.LastSummary != null && Application.isPlaying) RequestNextDifficulty(session.LastSummary);
    }

    /// <summary>
    /// Fires the adaptive-difficulty request for the expedition that just ended. Only ever changes
    /// pendingEnemyCountMult/pendingHazardDensityMult, which StartNewRun reads and clamps when the next expedition
    /// begins; if the backend/AI is unavailable or returns invalid data, those stay at (or return to) 1f, so the
    /// game generates exactly as it always has. gen guards against a late response landing on a later run.
    /// </summary>
    private void RequestNextDifficulty(ExpeditionSummary summary)
    {
        int gen = difficultyGen;
        var api = DifficultyApi.EnsureInstance();
        // No coroutine: DifficultyApi.RequestDifficulty runs entirely on UnityWebRequestAsyncOperation.completed
        // plus its own Update()-driven watchdog, so nothing about AfterSettlement()'s hub rebuild (or any other
        // scene/coroutine-host lifecycle event) can silently kill the request. gen still guards against a late
        // response landing on a later run, on top of DifficultyApi's own stale-response check.
        api.RequestDifficulty(summary,
            (enemyMult, hazardMult) => { if (gen == difficultyGen) { pendingEnemyCountMult = enemyMult; pendingHazardDensityMult = hazardMult; } },
            () => { if (gen == difficultyGen) { pendingEnemyCountMult = 1f; pendingHazardDensityMult = 1f; } });
    }

    public void CloseSummary()
    {
        session.ClearSummary();
        Screen = GameScreen.Hub;
    }

    /// <summary>Hub Lost Cache shrine: one atomic commit (gold added and cache cleared together), so it can never be claimed twice.</summary>
    public void RecoverLostCache()
    {
        if (session != null && session.RecoverLostCache() && Application.isPlaying) RogueliteAudio.Play("coin", Vector3.zero, .9f);
    }

    // ============================================================================== hub operations
    public bool EquipItem(string uid) { bool ok = session != null && session.EquipItem(uid); AfterProfileChange(ok); return ok; }
    public bool UnequipSlot(ItemSlot slot) { bool ok = session != null && session.UnequipSlot(slot); AfterProfileChange(ok); return ok; }
    public bool SalvageItem(string uid) { bool ok = session != null && session.SalvageItem(uid); AfterProfileChange(ok); return ok; }
    public bool SpendAttributePoint(string attribute) { bool ok = session != null && session.SpendAttributePoint(attribute); AfterProfileChange(ok); return ok; }
    public bool BuyUpgrade(string id) { bool ok = session != null && session.BuyUpgrade(id); AfterProfileChange(ok); return ok; }

    private void AfterProfileChange(bool ok)
    {
        if (ThirdPersonExplorer.Active != null) ThirdPersonExplorer.Active.RefreshStats();
        if (Application.isPlaying) RogueliteAudio.PlayUI(ok ? "ui_confirm" : "ui_error");
    }

    public static string UnlockRequirementText(RunStateData run)
    {
        if (run == null) return "";
        var parts = new System.Collections.Generic.List<string>();
        if (run.objectivesDone < run.objectivesRequired) parts.Add("objectives " + run.objectivesDone + "/" + run.objectivesRequired);
        if (!run.bossDefeated) parts.Add("defeat the guardian");
        if (!run.finalRoomReached) parts.Add("reach the guardian's chamber");
        return parts.Count == 0 ? "ready" : string.Join(", ", parts.ToArray());
    }

    private void Emit(string text) { Message?.Invoke(text); Debug.Log("[Roguelite] " + text); }
    private void OnApplicationPause(bool pause) { if (pause) Checkpoint(); }
    private void OnApplicationQuit() { Checkpoint(); }
}
