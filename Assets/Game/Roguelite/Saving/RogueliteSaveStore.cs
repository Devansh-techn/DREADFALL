using System;
using System.IO;
using UnityEngine;

public enum LoadStatus { Ok, NewProfile, Recovered, Migrated, Deferred, Unrecoverable, UnsupportedVersion, IoError }   // Deferred: usable in memory, its repair/migration is postponed because the run side is blocked

public class ProfileLoadResult
{
    public LoadStatus status;
    public PlayerProfileData profile;
    public string message = "";

    public bool IsUsable
    {
        get { return status == LoadStatus.Ok || status == LoadStatus.NewProfile || status == LoadStatus.Recovered || status == LoadStatus.Migrated || status == LoadStatus.Deferred; }
    }
}

public enum RunLoadStatus { None, Ok, Recovered, MigratedLegacy, Unreadable, Unsupported, IoError, Mismatch }

/// <summary>Result of the whole startup load. run is null when the profile could not be used.</summary>
public class StartupLoadResult
{
    public ProfileLoadResult profile;
    public RunLoadResult run;
}

public class RunLoadResult
{
    public RunLoadStatus status = RunLoadStatus.None;
    public RunStateData run;
    public PlayerProfileData profile;   // the profile after any migration credit (may be a newer object than the one passed in)
    public string message = "";
    // Mismatch only: the profile's reward ledger belongs to mismatchProfileRunId, but the selected run file is mismatchRunId.
    public string mismatchProfileRunId = "";
    public string mismatchRunId = "";
    public int mismatchGold;
    public int mismatchXp;
}

/// <summary>Thrown when a save is REFUSED (not writable, invalid data, newer schema). I/O failures surface as their own exceptions.</summary>
public class SaveCommitException : Exception
{
    public SaveCommitException(string message) : base(message) { }
}

public class ProfileEval
{
    public string path;
    public FileState state = FileState.Missing;
    public string reason = "";
    public PlayerProfileData profile;
    public LegacyProfileV0 legacy;
}

public class RunEval
{
    public string path;
    public FileState state = FileState.Missing;
    public string reason = "";
    public RunStateData run;
    public LegacyRunV0 legacy;
}

/// <summary>
/// Reads and writes the two save files (profile, active run) with these guarantees:
///  * every write is temp-file + flush + read-back verification + atomic replace/move;
///  * a valid primary is rotated into .bak; an INVALID primary is copied to corrupt/ and replaced without touching .bak;
///  * nothing invalid, incomplete or default is ever written over an existing save (profileWritable / runFault guards);
///  * unreadable or unsupported saves are preserved untouched and reported, never reset.
/// </summary>
public class RogueliteSaveStore
{
    private readonly ISaveFileSystem fs;
    private readonly string root;
    private bool profileWritable;
    private bool runFault;

    public RogueliteSaveStore(ISaveFileSystem fileSystem, string rootFolder)
    {
        fs = fileSystem;
        root = rootFolder;
    }

    public ISaveFileSystem FileSystem { get { return fs; } }
    public string Root { get { return root; } }
    public bool ProfileWritable { get { return profileWritable; } }
    public string ProfilePath { get { return Path.Combine(root, "profile.json"); } }
    public string ProfileBakPath { get { return ProfilePath + ".bak"; } }
    public string ProfileTmpPath { get { return ProfilePath + ".tmp"; } }
    public string RunPath { get { return Path.Combine(root, "active-run.json"); } }
    public string RunBakPath { get { return RunPath + ".bak"; } }
    public string RunTmpPath { get { return RunPath + ".tmp"; } }
    public string TransactionPath { get { return Path.Combine(root, "pending-transaction.json"); } }
    public string CorruptDir { get { return Path.Combine(root, "corrupt"); } }
    public string LegacyDir { get { return Path.Combine(root, "legacy-m1"); } }

    private string RecoveryText()
    {
        return "No save file was changed or deleted. To recover: (1) close the game, (2) copy the whole folder '" + root +
               "' somewhere safe, (3) restore a known-good copy of profile.json (or profile.json.bak) into it and start the game again. " +
               "If nothing can be restored, use the Unity menu 'AI Quest Generator > Save Tools > Archive Corrupt Saves and Start Fresh'. " +
               "That creates a NEW empty profile and does NOT recover lost progress. See docs/SAVE_RECOVERY.md.";
    }

    private static ProfileLoadResult Fail(LoadStatus status, string message)
    {
        ProfileLoadResult r = new ProfileLoadResult();
        r.status = status;
        r.message = message;
        return r;
    }

    private static ProfileLoadResult Success(LoadStatus status, PlayerProfileData profile, string message)
    {
        ProfileLoadResult r = new ProfileLoadResult();
        r.status = status;
        r.profile = profile;
        r.message = message;
        return r;
    }

    // =================================================================================== evaluation
    public ProfileEval EvaluateProfile(string path)
    {
        ProfileEval ev = new ProfileEval();
        ev.path = path;
        if (!fs.FileExists(path)) return ev;

        byte[] bytes;
        try { bytes = fs.ReadAllBytes(path); }
        catch (Exception e) { ev.state = FileState.Invalid; ev.reason = "could not be read: " + e.Message; return ev; }

        DecodeResult d = SaveCodec.Decode(bytes, SaveCodec.KindProfile);
        if (d.state == FileState.Valid)
        {
            PlayerProfileData p = null;
            try { p = JsonUtility.FromJson<PlayerProfileData>(d.payload); }
            catch (Exception e) { ev.state = FileState.Invalid; ev.reason = "profile data is malformed (" + e.Message + ")"; return ev; }
            if (p != null) p.Normalize();
            string why;
            if (!SaveValidator.ValidateProfile(p, out why)) { ev.state = FileState.Invalid; ev.reason = why; return ev; }
            ev.state = FileState.Valid;
            ev.profile = p;
            return ev;
        }
        if (d.state == FileState.Legacy)
        {
            LegacyProfileV0 legacy;
            string whyLegacy;
            if (!SaveMigration.TryParseLegacyProfile(d.rawText, out legacy, out whyLegacy)) { ev.state = FileState.Invalid; ev.reason = whyLegacy; return ev; }
            ev.state = FileState.Legacy;
            ev.legacy = legacy;
            return ev;
        }
        ev.state = d.state;
        ev.reason = d.reason;
        return ev;
    }

    public RunEval EvaluateRun(string path)
    {
        RunEval ev = new RunEval();
        ev.path = path;
        if (!fs.FileExists(path)) return ev;

        byte[] bytes;
        try { bytes = fs.ReadAllBytes(path); }
        catch (Exception e) { ev.state = FileState.Invalid; ev.reason = "could not be read: " + e.Message; return ev; }

        DecodeResult d = SaveCodec.Decode(bytes, SaveCodec.KindRun);
        if (d.state == FileState.Valid)
        {
            RunStateData r = null;
            try { r = JsonUtility.FromJson<RunStateData>(d.payload); }
            catch (Exception e) { ev.state = FileState.Invalid; ev.reason = "run data is malformed (" + e.Message + ")"; return ev; }
            string why;
            if (!SaveValidator.ValidateRun(r, out why)) { ev.state = FileState.Invalid; ev.reason = why; return ev; }
            ev.state = FileState.Valid;
            ev.run = r;
            return ev;
        }
        if (d.state == FileState.Legacy)
        {
            LegacyRunV0 legacy;
            string whyLegacy;
            if (!SaveMigration.TryParseLegacyRun(d.rawText, out legacy, out whyLegacy)) { ev.state = FileState.Invalid; ev.reason = whyLegacy; return ev; }
            ev.state = FileState.Legacy;
            ev.legacy = legacy;
            return ev;
        }
        ev.state = d.state;
        ev.reason = d.reason;
        return ev;
    }

    // =================================================================================== startup loading: PLAN (read-only), then APPLY
    // Loading is split into two phases so that NO file can change before every mismatch and every unresolved condition is decided:
    //   PLAN  (PlanProfile, PlanRun, Evaluate*, SaveMigration.Read*/Build*): only reads. It selects the profile and the run to use,
    //         reconciles their expedition ids, and records every repair, migration and cleanup step that WOULD be needed.
    //   APPLY (ApplyProfilePlan, ApplyRunPlan): the only code that writes, archives, retires, deletes, replaces or cleans up.
    //         It is reached only when the plan is not blocked. A blocked plan returns its state and leaves EVERY file as it was.

    private enum ProfileAction { UseAsIs, RecoverFromBackup, MigrateFromLegacy, CreateNew, PromoteTemp }
    private enum RunCandidateAction { None, DeleteSettled, ConvertLegacy }

    private class ProfilePlan
    {
        public bool usable;
        public LoadStatus failStatus;
        public string failMessage = "";
        public ProfileAction action;
        public PlayerProfileData candidate;      // the profile as it will be after the planned repairs (not yet written)
        public string appliedMessage = "";
        public string deferredMessage = "";
    }

    private class RunPlan
    {
        public RunEval primary;
        public RunEval backup;
        public RunEval[] candidates;
        public RunCandidateAction[] actions;     // per candidate, executed in order ONLY after reconciliation succeeded
        public RunStateData chosen;
        public RunEval chosenFrom;
        public bool chosenFromLegacy;
        public bool unreadable;
        public bool unsupported;
        public bool mismatch;
        public string reasonText = "";
        public string note = "";
        public string mismatchBlockId = "";
        public string mismatchRunId = "";
        public int mismatchGold;
        public int mismatchXp;

        /// <summary>Mismatch, or no usable run while an unreadable/newer-version run file exists: nothing may be changed.</summary>
        public bool Blocked { get { return mismatch || (chosen == null && (unsupported || unreadable)); } }
    }

    /// <summary>
    /// Loads profile and run. Order: (1) read and validate the profile files, (2) read and validate the run candidates,
    /// (3) reconcile profile and run ids, (4) only if nothing is blocked: repair, migrate, retire legacy files and clean up.
    /// A fresh profile is created ONLY when the folder holds no profile files at all.
    /// </summary>
    public StartupLoadResult LoadAll()
    {
        profileWritable = false;
        runFault = false;
        StartupLoadResult all = new StartupLoadResult();

        // ------------------------------------------------ PLAN: reads only
        ProfilePlan profilePlan;
        RunPlan runPlan;
        try
        {
            profilePlan = PlanProfile();
            if (!profilePlan.usable)
            {
                all.profile = Fail(profilePlan.failStatus, profilePlan.failMessage);
                return all;
            }
            runPlan = PlanRun(profilePlan.candidate);
        }
        catch (Exception e)
        {
            all.profile = Fail(LoadStatus.IoError, "The save folder could not be read (" + e.GetType().Name + ": " + e.Message + "). " + RecoveryText());
            return all;
        }

        profileWritable = true;   // allows LATER explicit commits (the mismatch resolution); loading itself writes nothing when blocked
        if (runPlan.Blocked)
        {
            runFault = true;
            all.profile = DeferredProfileResult(profilePlan);
            all.run = BuildBlockedRunResult(runPlan, profilePlan.candidate);
            return all;
        }

        // ------------------------------------------------ APPLY: the only code that writes (reconciliation succeeded)
        try
        {
            all.profile = ApplyProfilePlan(profilePlan);
        }
        catch (Exception e)
        {
            profileWritable = false;
            all.profile = Fail(LoadStatus.IoError, "The save folder could not be written (" + e.GetType().Name + ": " + e.Message + "). " + RecoveryText());
            return all;
        }
        all.run = ApplyRunPlanGuarded(runPlan, all.profile.profile);
        return all;
    }

    /// <summary>Loads the run only (the profile is already loaded). Same two phases; used after a mismatch was resolved.</summary>
    public RunLoadResult LoadRun(PlayerProfileData profile)
    {
        runFault = false;
        RunPlan plan;
        try
        {
            plan = PlanRun(profile);
        }
        catch (Exception e)
        {
            runFault = true;
            return RunIoError(profile, e);
        }
        if (plan.Blocked)
        {
            runFault = true;
            return BuildBlockedRunResult(plan, profile);
        }
        return ApplyRunPlanGuarded(plan, profile);
    }

    // ------------------------------------------------------------------ profile: PLAN (reads only)
    private ProfilePlan PlanProfile()
    {
        ProfilePlan plan = new ProfilePlan();
        ProfileEval primary = EvaluateProfile(ProfilePath);
        ProfileEval backup = EvaluateProfile(ProfileBakPath);

        bool primaryUsable = primary.state == FileState.Valid || primary.state == FileState.Legacy;
        if (primary.state == FileState.Unsupported || (!primaryUsable && backup.state == FileState.Unsupported))
        {
            string detail = primary.state == FileState.Unsupported ? primary.reason : backup.reason;
            plan.failStatus = LoadStatus.UnsupportedVersion;
            plan.failMessage = "Your save was written by a newer version of the game (" + detail + "). Update the game; the save was not touched. " + RecoveryText();
            return plan;
        }

        if (primary.state == FileState.Valid)
        {
            plan.usable = true;
            plan.action = ProfileAction.UseAsIs;
            plan.candidate = primary.profile;
            return plan;
        }
        if (primary.state == FileState.Legacy)
        {
            return PlanMigration(plan, primary.legacy, "");
        }

        // primary is missing or invalid
        if (backup.state == FileState.Valid)
        {
            string why = primary.state == FileState.Invalid ? primary.reason : "the file was missing";
            plan.usable = true;
            plan.action = ProfileAction.RecoverFromBackup;
            plan.candidate = backup.profile;
            plan.appliedMessage = "Your profile was restored from its backup because the main save could not be read (" + why + "). Progress since that backup may be missing.";
            if (primary.state == FileState.Invalid) plan.appliedMessage += " The damaged file was preserved in: " + CorruptDir;
            plan.deferredMessage = "Your profile is being used from its backup (in memory) because the main save could not be read (" + why +
                                   "). No file was changed; the repair happens once the expedition save problem is resolved.";
            return plan;
        }
        if (backup.state == FileState.Legacy)
        {
            return PlanMigration(plan, backup.legacy, "The main save was unreadable, so your older (M1) backup was used. ");
        }
        if (primary.state == FileState.Missing && backup.state == FileState.Missing)
        {
            ProfileEval temp = EvaluateProfile(ProfileTmpPath);
            if (temp.state == FileState.Missing)
            {
                PlayerProfileData fresh = new PlayerProfileData();
                fresh.Normalize();
                plan.usable = true;
                plan.action = ProfileAction.CreateNew;
                plan.candidate = fresh;
                plan.deferredMessage = "No profile file exists yet. A new profile is created once the expedition save problem is resolved. No file was changed.";
                return plan;
            }
            if (temp.state == FileState.Valid)
            {
                plan.usable = true;
                plan.action = ProfileAction.PromoteTemp;
                plan.candidate = temp.profile;
                plan.appliedMessage = "Your profile was recovered from an interrupted first save.";
                plan.deferredMessage = "A complete profile from an interrupted first save is being used (in memory). No file was changed yet.";
                return plan;
            }
        }

        string whyFail = primary.state == FileState.Invalid ? primary.reason : backup.reason;
        plan.failStatus = LoadStatus.Unrecoverable;
        plan.failMessage = "Your profile could not be read and no valid backup exists (" + whyFail + "). " + RecoveryText();
        return plan;
    }

    private ProfilePlan PlanMigration(ProfilePlan plan, LegacyProfileV0 legacy, string prefix)
    {
        // Reads the old build's leftovers (live run, pending transaction) and builds the converted profile IN MEMORY. Nothing is archived or written here.
        RunTransactionData pendingTx = SaveMigration.ReadLegacyTransaction(this);
        LegacyRunV0 liveRun = SaveMigration.ReadLegacyLiveRun(this);
        plan.usable = true;
        plan.action = ProfileAction.MigrateFromLegacy;
        plan.candidate = SaveMigration.BuildProfileFromLegacy(legacy, liveRun, pendingTx);
        plan.appliedMessage = prefix + "Your existing save was upgraded to the new format. The original files are preserved in: " + LegacyDir;
        plan.deferredMessage = prefix + "Your existing (M1) save is being used in memory. Its upgrade and the archive of the old files happen once the expedition save problem is resolved. No file was changed.";
        return plan;
    }

    private static ProfileLoadResult DeferredProfileResult(ProfilePlan plan)
    {
        if (plan.action == ProfileAction.UseAsIs) return Success(LoadStatus.Ok, plan.candidate, "");
        return Success(LoadStatus.Deferred, plan.candidate, plan.deferredMessage);
    }

    // ------------------------------------------------------------------ profile: APPLY (writes)
    private ProfileLoadResult ApplyProfilePlan(ProfilePlan plan)
    {
        switch (plan.action)
        {
            case ProfileAction.UseAsIs:
                return Success(LoadStatus.Ok, plan.candidate, "");
            case ProfileAction.RecoverFromBackup:
                CommitProfile(plan.candidate);   // quarantines an invalid primary first, never touches the valid backup
                return Success(LoadStatus.Recovered, plan.candidate, plan.appliedMessage);
            case ProfileAction.MigrateFromLegacy:
                SaveMigration.ArchiveAllLegacyFiles(this);   // preserve every legacy file byte-for-byte BEFORE anything is written
                CommitProfile(plan.candidate);
                return Success(LoadStatus.Migrated, plan.candidate, plan.appliedMessage);
            case ProfileAction.CreateNew:
                CommitProfile(plan.candidate);
                return Success(LoadStatus.NewProfile, plan.candidate, "");
            case ProfileAction.PromoteTemp:
                CommitProfile(plan.candidate);
                return Success(LoadStatus.Recovered, plan.candidate, plan.appliedMessage);
            default:
                throw new SaveCommitException("unknown profile load action");
        }
    }

    /// <summary>Atomically replaces the profile. The profile must already be valid; the store must have loaded the profile safely.</summary>
    public void CommitProfile(PlayerProfileData profile)
    {
        if (!profileWritable) throw new SaveCommitException("saving the profile is disabled because it could not be loaded safely");
        if (profile != null) profile.Normalize();
        string why;
        if (!SaveValidator.ValidateProfile(profile, out why)) throw new SaveCommitException("refusing to save an invalid profile: " + why);
        FileState state = EvaluateProfile(ProfilePath).state;
        CommitFile(ProfilePath, SaveCodec.KindProfile, "profile", JsonUtility.ToJson(profile), state);
    }

    // ------------------------------------------------------------------ run: PLAN (reads only)
    private RunPlan PlanRun(PlayerProfileData profile)
    {
        RunPlan plan = new RunPlan();
        plan.primary = EvaluateRun(RunPath);
        plan.backup = EvaluateRun(RunBakPath);
        plan.candidates = new RunEval[] { plan.primary, plan.backup };
        plan.actions = new RunCandidateAction[plan.candidates.Length];

        // 'view' is the profile as it will look after the planned legacy conversions (each adds a LEGACY reward event), so that
        // every candidate is reconciled against the final ledger BEFORE anything is converted.
        PlayerProfileData view = profile;

        for (int i = 0; i < plan.candidates.Length; i++)
        {
            RunEval c = plan.candidates[i];
            switch (c.state)
            {
                case FileState.Valid:
                {
                    // Ledger reconciliation: a settled run must NEVER resume or earn again, even if its file survived a crash.
                    if (RogueliteSettlement.IsSettled(profile, c.run.runId))
                    {
                        plan.actions[i] = RunCandidateAction.DeleteSettled;     // deleted only AFTER reconciliation succeeded
                        plan.note += "A leftover save of an already-settled expedition was removed. ";
                    }
                    else if (plan.chosen == null)
                    {
                        plan.chosen = c.run;
                        plan.chosenFrom = c;
                    }
                    break;
                }
                case FileState.Legacy:
                {
                    if (plan.mismatch) break;
                    string legacyBlockId;
                    int legacyGold;
                    int legacyXp;
                    if (RogueliteSettlement.FindExpeditionMismatch(view, c.legacy.runId, out legacyBlockId, out legacyGold, out legacyXp))
                    {
                        // Converting would credit this run and replace the profile's reward ledger. Leave the legacy file untouched instead.
                        plan.mismatch = true;
                        plan.mismatchBlockId = legacyBlockId;
                        plan.mismatchRunId = c.legacy.runId;
                        plan.mismatchGold = legacyGold;
                        plan.mismatchXp = legacyXp;
                        break;
                    }
                    plan.actions[i] = RunCandidateAction.ConvertLegacy;
                    if (!RogueliteSettlement.IsSettled(view, c.legacy.runId))
                    {
                        string legacyEventId = RogueliteSettlement.LegacyEventId(c.legacy.runId);
                        if (!RogueliteSettlement.HasEvent(view, c.legacy.runId, legacyEventId))
                        {
                            if (object.ReferenceEquals(view, profile)) view = RogueliteSettlement.Clone(profile);
                            string ignored;
                            RogueliteSettlement.ApplyGrant(view, c.legacy.runId, legacyEventId, Math.Max(0, c.legacy.temporaryGold), Math.Max(0, c.legacy.temporaryXP), out ignored);
                        }
                        if (plan.chosen == null)
                        {
                            plan.chosen = SaveMigration.LegacyRunToRunState(c.legacy);
                            plan.chosenFrom = c;
                            plan.chosenFromLegacy = true;
                        }
                    }
                    break;
                }
                case FileState.Invalid:
                {
                    plan.unreadable = true;
                    plan.reasonText = c.reason;
                    break;
                }
                case FileState.Unsupported:
                {
                    plan.unsupported = true;
                    plan.reasonText = c.reason;
                    break;
                }
                default:
                    break;
            }
        }

        if (!plan.mismatch && plan.chosen != null)
        {
            string chosenBlockId;
            int chosenGold;
            int chosenXp;
            if (RogueliteSettlement.FindExpeditionMismatch(view, plan.chosen.runId, out chosenBlockId, out chosenGold, out chosenXp))
            {
                plan.mismatch = true;
                plan.mismatchBlockId = chosenBlockId;
                plan.mismatchRunId = plan.chosen.runId;
                plan.mismatchGold = chosenGold;
                plan.mismatchXp = chosenXp;
            }
        }
        return plan;
    }

    /// <summary>Builds the result of a blocked plan. Reads only: no file is touched.</summary>
    private RunLoadResult BuildBlockedRunResult(RunPlan plan, PlayerProfileData profile)
    {
        RunLoadResult result = new RunLoadResult();
        result.profile = profile;
        result.run = null;
        if (plan.mismatch)
        {
            result.status = RunLoadStatus.Mismatch;
            result.mismatchProfileRunId = plan.mismatchBlockId;
            result.mismatchRunId = plan.mismatchRunId;
            result.mismatchGold = plan.mismatchGold;
            result.mismatchXp = plan.mismatchXp;
            result.message = "Your profile holds " + plan.mismatchGold + " unbanked gold from expedition " + ShortId(plan.mismatchBlockId) +
                             ", but the saved expedition is " + ShortId(plan.mismatchRunId) + ". Nothing was changed or forfeited and new expeditions are blocked. " +
                             "Restore the matching active-run.json (no loss), or use 'AI Quest Generator > Save Tools > Resolve Expedition Mismatch' " +
                             "(that explicitly forfeits the " + plan.mismatchGold + " gold and keeps your XP). See docs/SAVE_RECOVERY.md.";
        }
        else if (plan.unsupported)
        {
            result.status = RunLoadStatus.Unsupported;
            result.message = "Your expedition save was written by a newer version of the game (" + plan.reasonText + "). It was not touched and new expeditions are blocked. " + RecoveryText();
        }
        else
        {
            result.status = RunLoadStatus.Unreadable;
            result.message = "Your expedition save could not be read (" + plan.reasonText + "). Its files were preserved and new expeditions are blocked until you resolve this. " + RecoveryText();
        }
        return result;
    }

    private RunLoadResult RunIoError(PlayerProfileData profile, Exception e)
    {
        RunLoadResult result = new RunLoadResult();
        result.profile = profile;
        result.status = RunLoadStatus.IoError;
        result.message = "The expedition save could not be processed (" + e.GetType().Name + ": " + e.Message +
                         "). New expeditions are blocked and nothing was forfeited. Folder: " + root;
        return result;
    }

    // ------------------------------------------------------------------ run: APPLY (writes; reached only when the plan is not blocked)
    private RunLoadResult ApplyRunPlanGuarded(RunPlan plan, PlayerProfileData profile)
    {
        RunLoadResult result = new RunLoadResult();
        result.profile = profile;
        try
        {
            ApplyRunPlan(plan, result);
        }
        catch (Exception e)
        {
            runFault = true;
            RunLoadResult failed = RunIoError(result.profile, e);
            return failed;
        }
        return result;
    }

    private void ApplyRunPlan(RunPlan plan, RunLoadResult result)
    {
        fs.CreateDirectory(root);
        PlayerProfileData profile = result.profile;

        // Reconciliation succeeded, so cleanup may now happen. A leftover M1 pending-transaction file is archived byte-for-byte, then removed.
        SaveMigration.RetireLegacyTransaction(this);

        bool chosenConverted = true;
        for (int i = 0; i < plan.candidates.Length; i++)
        {
            RunEval c = plan.candidates[i];
            if (plan.actions[i] == RunCandidateAction.DeleteSettled)
            {
                fs.Delete(c.path);
            }
            else if (plan.actions[i] == RunCandidateAction.ConvertLegacy)
            {
                RunStateData convertedRun = SaveMigration.ConvertLegacyRun(this, c, ref profile);
                result.profile = profile;
                if (plan.chosenFromLegacy && plan.chosenFrom == c && convertedRun == null) chosenConverted = false;
            }
        }

        if (plan.chosen != null && chosenConverted)
        {
            bool primaryIsFine = plan.chosenFrom == plan.primary && plan.primary.state == FileState.Valid;
            if (!primaryIsFine)
            {
                // Recovered from the backup or converted from legacy: re-establish the primary (an invalid primary is quarantined first).
                CommitRun(plan.chosen);
            }
            result.run = plan.chosen;
            if (plan.chosenFromLegacy)
            {
                result.status = RunLoadStatus.MigratedLegacy;
                result.message = plan.note + "Your expedition was converted to the new save format.";
            }
            else if (!primaryIsFine)
            {
                result.status = RunLoadStatus.Recovered;
                result.message = plan.note + "Your expedition was restored from its backup checkpoint.";
            }
            else
            {
                result.status = RunLoadStatus.Ok;
                result.message = plan.note;
            }
            return;
        }
        result.status = RunLoadStatus.None;
        result.message = plan.note;
    }

    /// <summary>Atomically replaces the active-run checkpoint. Refused while an unreadable run save is being preserved.</summary>
    public void CommitRun(RunStateData run)
    {
        if (runFault) throw new SaveCommitException("saving the expedition is disabled because an unreadable expedition save is being preserved");
        string why;
        if (!SaveValidator.ValidateRun(run, out why)) throw new SaveCommitException("refusing to save an invalid expedition: " + why);
        FileState state = EvaluateRun(RunPath).state;
        CommitFile(RunPath, SaveCodec.KindRun, "run", JsonUtility.ToJson(run), state);
    }

    /// <summary>Removes the run checkpoint and its backup. Call only after the settlement was committed.</summary>
    public void DeleteRunFiles()
    {
        if (runFault) return;
        fs.Delete(RunPath);
        fs.Delete(RunBakPath);
        fs.Delete(RunTmpPath);
    }

    // =================================================================================== shared atomic write
    private void CommitFile(string path, string kind, string legacyLabel, string json, FileState primaryState)
    {
        fs.CreateDirectory(root);
        string tmp = path + ".tmp";
        byte[] bytes = SaveCodec.Encode(kind, json);

        // 1. temp file, flushed to the device
        fs.WriteAllBytesDurable(tmp, bytes);

        // 2. read it back and prove it is a valid save before it can replace anything
        byte[] back = fs.ReadAllBytes(tmp);
        if (!SaveMigration.SameBytes(bytes, back) || SaveCodec.Decode(back, kind).state != FileState.Valid)
        {
            fs.Delete(tmp);
            throw new SaveCommitException("read-back verification of the temporary save failed; the existing save was not touched");
        }

        // 3. promote atomically, choosing the move that can never destroy the only valid copy
        switch (primaryState)
        {
            case FileState.Missing:
                fs.Move(tmp, path);
                break;
            case FileState.Valid:
                fs.ReplaceFile(tmp, path, path + ".bak");        // the valid primary becomes the new backup
                break;
            case FileState.Invalid:
                Quarantine(path);                                  // keep the damaged file as evidence
                fs.ReplaceFile(tmp, path, null);                   // and do NOT touch the existing backup
                break;
            case FileState.Legacy:
                SaveMigration.ArchiveLegacyFile(this, path, legacyLabel);   // defence in depth: legacy bytes are archived before replacement
                fs.ReplaceFile(tmp, path, null);
                break;
            default:
                fs.Delete(tmp);
                throw new SaveCommitException("refusing to overwrite a save written by a newer version of the game");
        }
    }

    public static string ShortId(string id)
    {
        if (string.IsNullOrEmpty(id)) return "(none)";
        return id.Length > 8 ? id.Substring(0, 8) : id;
    }

    private void Quarantine(string path)
    {
        fs.CreateDirectory(CorruptDir);
        string stamp = DateTime.UtcNow.ToString("yyyyMMddTHHmmssfff");
        string baseName = Path.GetFileName(path) + "." + stamp + ".corrupt";
        string dest = Path.Combine(CorruptDir, baseName);
        int n = 1;
        while (fs.FileExists(dest))
        {
            dest = Path.Combine(CorruptDir, baseName + "." + n);
            n++;
        }
        fs.Copy(path, dest, false);
    }
}
