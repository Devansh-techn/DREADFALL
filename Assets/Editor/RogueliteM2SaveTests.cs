#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Menu-driven test runner for the M2 save, reward and migration code (no assembly definitions, no extra packages).
/// Every test runs the REAL RogueliteSession / RogueliteSaveStore against an in-memory file system that can crash or fail at any
/// storage operation, and asserts values read back from "disk", never just return values.
/// Menu: AI Quest Generator > Run M2 Save Tests.  Batch: -executeMethod RogueliteM2SaveTests.RunBatch
/// Tests that exercise error paths intentionally write [Roguelite] error lines to the Console; the runner checks for them and reports unexpected ones.
/// </summary>
public static class RogueliteM2SaveTests
{
    private class TestFailure : Exception { public TestFailure(string message) : base(message) { } }

    private const string Root = "mem/AIQuestGenerator";
    private const string R1 = "11111111111111111111111111111111";
    private const string R2 = "22222222222222222222222222222222";
    private const string R3 = "33333333333333333333333333333333";

    private static readonly List<string> errorLog = new List<string>();
    private static readonly List<string> warnLog = new List<string>();

    // ===================================================================== infrastructure
    private class Env
    {
        public InMemorySaveFileSystem fs = new InMemorySaveFileSystem();
        public RogueliteSaveStore p;                    // path accessor + evaluator on the same file system
        public RogueliteSaveStore store;
        public RogueliteSession session;
        public List<string> notices = new List<string>();

        public Env() { p = new RogueliteSaveStore(fs, Root); }

        /// <summary>Simulates a process start: new store, new session, load from "disk".</summary>
        public RogueliteSession Boot(bool revive)
        {
            if (revive) fs.Revive();
            store = new RogueliteSaveStore(fs, Root);
            notices = new List<string>();
            List<string> sink = notices;
            session = new RogueliteSession(store, delegate (string text) { sink.Add(text); });
            session.Startup();
            return session;
        }

        public RogueliteSession Boot() { return Boot(true); }
    }

    private static void Check(bool condition, string message) { if (!condition) throw new TestFailure(message); }
    private static void AreEqual(int expected, int actual, string what) { if (expected != actual) throw new TestFailure(what + ": expected " + expected + " but was " + actual); }
    private static void AreEqual(string expected, string actual, string what) { if (expected != actual) throw new TestFailure(what + ": expected '" + expected + "' but was '" + actual + "'"); }

    private static void ExpectError(string fragment)
    {
        for (int i = 0; i < errorLog.Count; i++)
        {
            if (errorLog[i].Contains(fragment)) { errorLog.RemoveAt(i); return; }
        }
        throw new TestFailure("expected a [Roguelite] error log containing '" + fragment + "' but none was written");
    }

    /// <summary>True if the player was told (live notice, or a startup notice that the manager delivers to the HUD a few frames after start).</summary>
    /// <summary>Asserts that a [Roguelite] warning containing the fragment was logged (a diagnostic) and consumes it.</summary>
    private static void ExpectWarning(string fragment)
    {
        for (int i = 0; i < warnLog.Count; i++)
        {
            if (warnLog[i].Contains(fragment)) { warnLog.RemoveAt(i); return; }
        }
        throw new TestFailure("expected a [Roguelite] warning containing '" + fragment + "' but none was written");
    }

    private static bool NoticeContains(Env e, string fragment)
    {
        for (int i = 0; i < e.notices.Count; i++) if (e.notices[i].Contains(fragment)) return true;
        if (e.session != null)
        {
            for (int i = 0; i < e.session.StartupNotices.Count; i++) if (e.session.StartupNotices[i].Contains(fragment)) return true;
        }
        return false;
    }

    private static string Q(string singleQuoted) { return singleQuoted.Replace('\'', '"'); }

    private static PlayerProfileData Persisted(Env e)
    {
        ProfileEval ev = e.p.EvaluateProfile(e.p.ProfilePath);
        Check(ev.state == FileState.Valid, "profile.json on disk should be a valid v1 save but is " + ev.state + " (" + ev.reason + ")");
        return ev.profile;
    }

    private static RunStateData PersistedRun(Env e)
    {
        RunEval ev = e.p.EvaluateRun(e.p.RunPath);
        Check(ev.state == FileState.Valid, "active-run.json on disk should be a valid v1 save but is " + ev.state + " (" + ev.reason + ")");
        return ev.run;
    }

    private static RogueliteSession StartRun(Env e, string runId)
    {
        RogueliteSession s = e.Boot();
        Check(!s.ProfileFault, "profile should load");
        Check(s.StartNewRun("LostKingdom", 7, 4242, runId), "StartNewRun should succeed");
        return s;
    }

    private static void Unlock(RogueliteSession s) { s.ReachRoom(s.ActiveRun.roomsTotal - 1); Check(s.ActiveRun.extractionUnlocked, "extraction should be unlocked in the final chamber"); }

    private static RewardOutcome Grant(RogueliteSession s, string id, int gold, int xp) { return s.GrantReward(id, gold, xp); }

    private static bool Exists(Env e, string path) { return e.fs.FileExists(path); }

    private static bool HasQuarantineFor(Env e, string fileName)
    {
        List<string> paths = e.fs.Paths();
        for (int i = 0; i < paths.Count; i++) if (paths[i].Contains("corrupt") && paths[i].Contains(fileName)) return true;
        return false;
    }

    private static bool HasPathContaining(Env e, string fragment)
    {
        List<string> paths = e.fs.Paths();
        for (int i = 0; i < paths.Count; i++) if (paths[i].Contains(fragment)) return true;
        return false;
    }

    private static bool ArchiveHasBytes(Env e, byte[] bytes)
    {
        List<string> paths = e.fs.Paths();
        for (int i = 0; i < paths.Count; i++)
        {
            if (paths[i].Contains("legacy-m1") && SaveMigration.SameBytes(e.fs.ReadAllBytes(paths[i]), bytes)) return true;
        }
        return false;
    }

    /// <summary>
    /// Crash sweep: from the state produced by setup, run act() with the process "killed" at storage step 1, 2, 3 ... (once with clean
    /// crashes and once leaving a half-written file), restart, and let verify() assert the invariants. Returns the number of crash points covered.
    /// </summary>
    private static int SweepCrashPoints(Func<Env> setup, Action<Env> act, Action<Env> verifyAfterRestart)
    {
        Env baseEnv = setup();
        Dictionary<string, byte[]> snapshot = baseEnv.fs.Snapshot();
        int covered = 0;
        for (int mode = 0; mode < 2; mode++)
        {
            for (int k = 1; k < 300; k++)
            {
                Env e = new Env();
                e.fs.Restore(snapshot);
                e.Boot();                                  // process start
                e.fs.OpCount = 0;
                e.fs.CrashAtOp = k;
                e.fs.PartialWriteOnCrash = mode == 1;
                act(e);
                if (!e.fs.Crashed)
                {
                    Check(k > 1, "the crash sweep found no storage operations to interrupt");
                    break;                                 // the action completed: every earlier step was covered
                }
                errorLog.Clear();                          // a crash during a save legitimately logs 'saving failed'
                covered++;
                e.fs.Revive();                             // the process restarts
                verifyAfterRestart(e);
            }
        }
        return covered;
    }

    /// <summary>Same idea for a startup/migration: the crash is armed BEFORE the session boots.</summary>
    private static int SweepBootCrashPoints(Func<Env> setup, Action<Env> verifyAfterRestart)
    {
        Env baseEnv = setup();
        Dictionary<string, byte[]> snapshot = baseEnv.fs.Snapshot();
        int covered = 0;
        for (int mode = 0; mode < 2; mode++)
        {
            for (int k = 1; k < 300; k++)
            {
                Env e = new Env();
                e.fs.Restore(snapshot);
                e.fs.Revive();
                e.fs.OpCount = 0;
                e.fs.CrashAtOp = k;
                e.fs.PartialWriteOnCrash = mode == 1;
                e.Boot(false);
                if (!e.fs.Crashed) { Check(k > 1, "the boot sweep found no storage operations to interrupt"); break; }
                errorLog.Clear();
                covered++;
                e.fs.Revive();
                verifyAfterRestart(e);
            }
        }
        return covered;
    }

    // ===================================================================== A. core profile / XP / settlement
    private static void T01_FirstProfileCreation()
    {
        Env e = new Env();
        RogueliteSession s = e.Boot();
        Check(!s.ProfileFault, "a first run must not fault");
        PlayerProfileData p = Persisted(e);
        AreEqual(0, p.totalXp, "totalXp");
        AreEqual(1, p.level, "level");
        AreEqual(0, p.settlements.Count, "settlements");
        Check(!Exists(e, e.p.ProfileBakPath), "first creation must not invent a backup");
        Check(!Exists(e, e.p.ProfileTmpPath), "no temporary file may remain");
        Check(!s.InRun, "no run exists");
    }

    private static void T02_SaveAndReloadRoundTrip()
    {
        Env e = new Env();
        RogueliteSession s = StartRun(e, R1);
        Check(Grant(s, "E:3:0", 12, 15) == RewardOutcome.Granted, "enemy reward");
        Check(Grant(s, "C:3:0", 50, 20) == RewardOutcome.Granted, "chest reward");
        Unlock(s);
        Check(s.Extract() == SettleResult.Settled, "extraction");
        PlayerProfileData p = Persisted(e);
        AreEqual(62, p.bankedGold, "persisted bankedGold");
        AreEqual(35, p.totalXp, "persisted totalXp");
        AreEqual(1, p.settlements.Count, "persisted settlements");
        AreEqual(SettlementOutcome.Extracted, p.settlements[0].outcome, "outcome");
        AreEqual(62, p.stats.lifetimeGoldBanked, "lifetime gold");
        RogueliteSession s2 = e.Boot();
        AreEqual(62, s2.Profile.bankedGold, "reloaded bankedGold");
        AreEqual(35, s2.Profile.totalXp, "reloaded totalXp");
        AreEqual(1, s2.Profile.level, "reloaded level");
        AreEqual(35, s2.Profile.xp, "reloaded progress");
        Check(!s2.InRun, "no run after extraction");
    }

    private static void T03_XpRetainedAfterDeath()
    {
        Env e = new Env();
        RogueliteSession s = StartRun(e, R1);
        Grant(s, "E:3:0", 12, 15);
        Grant(s, "C:3:0", 50, 20);
        AreEqual(35, Persisted(e).totalXp, "XP is permanent the moment it is earned (before death)");
        Check(s.Die() == SettleResult.Settled, "death");
        PlayerProfileData p = Persisted(e);
        AreEqual(35, p.totalXp, "XP after death");
        AreEqual(0, p.bankedGold, "unbanked gold is lost");
        AreEqual(SettlementOutcome.Died, p.settlements[0].outcome, "outcome");
        Check(p.lostCache.present, "a Lost Cache is recorded");
        AreEqual(15, p.lostCache.gold, "25% of 62 gold");
        AreEqual(0, p.expedition.events.Count, "reward ledger cleared");
        RogueliteSession s2 = e.Boot();
        AreEqual(35, s2.Profile.totalXp, "XP after restart");
        Check(!s2.InRun, "no run after death");
    }

    private static void T04_NoXpDuplicationAfterResume()
    {
        Env e = new Env();
        RogueliteSession s = StartRun(e, R1);
        Check(Grant(s, "E:3:0", 12, 15) == RewardOutcome.Granted, "first kill");
        RogueliteSession s2 = e.Boot();                       // resume
        Check(s2.InRun && s2.ActiveRun.runId == R1, "the run resumes");
        AreEqual(15, s2.Profile.totalXp, "resume must not change XP");
        AreEqual(15, s2.ActiveRun.temporaryXP, "run view derived from the ledger");
        AreEqual(12, s2.ActiveRun.temporaryGold, "unbanked gold derived from the ledger");
        AreEqual(1, s2.ActiveRun.enemiesDefeated, "enemy counter derived from the ledger");
        Check(Grant(s2, "E:3:0", 12, 15) == RewardOutcome.Duplicate, "the regenerated enemy pays nothing");
        Check(NoticeContains(e, "Reward already claimed."), "player is told 'Reward already claimed.'");
        AreEqual(15, Persisted(e).totalXp, "XP after the re-kill");
        RogueliteSession s3 = e.Boot();
        AreEqual(15, s3.Profile.totalXp, "XP after a second restart");
        AreEqual(12, s3.ActiveRun.temporaryGold, "gold after a second restart");
    }

    private static void T05_ExtractionCreditsOnce()
    {
        Env e = new Env();
        RogueliteSession s = StartRun(e, R1);
        Grant(s, "E:3:0", 12, 15);
        Grant(s, "C:3:0", 50, 20);
        Unlock(s);
        Check(s.Extract() == SettleResult.Settled, "extraction");
        AreEqual(62, Persisted(e).bankedGold, "banked gold on disk");
        Check(!Exists(e, e.p.RunPath) && !Exists(e, e.p.RunBakPath), "run checkpoint files are removed after settlement");
        AreEqual(62, e.Boot().Profile.bankedGold, "banked gold after restart");
    }

    private static void T06_RepeatedExtractionAndStaleRunFile()
    {
        Env e = new Env();
        RogueliteSession s = StartRun(e, R1);
        Grant(s, "E:3:0", 12, 15);
        Unlock(s);
        byte[] staleRun = e.fs.ReadAllBytes(e.p.RunPath);     // the run file as it was before settlement
        Check(s.Extract() == SettleResult.Settled, "extraction");
        Check(s.Extract() == SettleResult.NotInRun, "a second extraction request is a no-op");
        AreEqual(12, Persisted(e).bankedGold, "gold banked once");
        // crash-leftover: the settled run's file reappears
        e.fs.PutBytes(e.p.RunPath, staleRun);
        RogueliteSession s2 = e.Boot();
        Check(!s2.InRun, "a run already marked settled must NEVER resume");
        Check(!Exists(e, e.p.RunPath), "the stale run file is removed");
        AreEqual(12, s2.Profile.bankedGold, "gold is not paid again");
        Check(Grant(s2, "E:3:0", 12, 15) == RewardOutcome.Ignored, "no rewards can be earned without a live run");
        AreEqual(15, Persisted(e).totalXp, "XP unchanged");
    }

    // ----- crash windows around settlement
    private static Env SetupExtractionReady()
    {
        Env e = new Env();
        RogueliteSession s = StartRun(e, R1);
        Grant(s, "E:3:0", 12, 15);
        Grant(s, "C:3:0", 50, 20);
        Unlock(s);
        return e;
    }

    private static void VerifyExtractionConverges(Env e)
    {
        RogueliteSession s = e.Boot();
        if (s.InRun)
        {
            AreEqual(0, s.Profile.bankedGold, "a run that is still live has not been paid yet");
            Check(s.ActiveRun.extractionUnlocked, "unlock flag survived");
            Check(s.Extract() == SettleResult.Settled, "retrying the extraction after the crash");
        }
        PlayerProfileData p = Persisted(e);
        AreEqual(62, p.bankedGold, "gold banked exactly once");
        AreEqual(35, p.totalXp, "XP exactly once");
        AreEqual(1, p.settlements.Count, "one settlement");
        Check(!Exists(e, e.p.RunPath), "no run file remains");
        Check(!e.Boot().InRun, "nothing resumes after settlement");
        AreEqual(62, Persisted(e).bankedGold, "still once after another restart");
    }

    private static void CrashDuringExtraction(int offset)
    {
        Env e = SetupExtractionReady();
        e.fs.OpCount = 0;
        e.fs.CrashAtOp = offset;
        e.session.Extract();
        Check(e.fs.Crashed, "the injected crash should have happened");
        errorLog.Clear();
        e.fs.Revive();
        VerifyExtractionConverges(e);
    }

    private static void T07_CrashBeforeSettlement() { CrashDuringExtraction(1); }     // while the temp file is being written
    private static void T08_CrashDuringSettlement() { CrashDuringExtraction(2); }     // at the atomic replace itself
    private static void T09_CrashAfterSettlement() { CrashDuringExtraction(3); }      // after the commit, while removing the run file

    private static void T09b_ExtractionCrashSweep()
    {
        int covered = SweepCrashPoints(SetupExtractionReady, delegate (Env e) { e.session.Extract(); }, VerifyExtractionConverges);
        Check(covered >= 6, "expected at least 6 crash points, covered " + covered);
    }

    private static void T10_RepeatedDeathProcessing()
    {
        Env e = new Env();
        RogueliteSession s = StartRun(e, R1);
        Grant(s, "E:3:0", 12, 15);
        Grant(s, "C:3:0", 50, 20);
        byte[] staleRun = e.fs.ReadAllBytes(e.p.RunPath);
        Check(s.Die() == SettleResult.Settled, "first death");
        Check(s.Die() == SettleResult.NotInRun, "a repeated death request is a no-op");
        e.fs.PutBytes(e.p.RunPath, staleRun);                 // crash leftover
        RogueliteSession s2 = e.Boot();
        Check(!s2.InRun, "the dead run never resumes");
        Check(s2.Die() == SettleResult.NotInRun, "and cannot die again");
        PlayerProfileData p = Persisted(e);
        AreEqual(35, p.totalXp, "XP once");
        AreEqual(1, p.stats.runsDied, "one death recorded");
        AreEqual(15, p.lostCache.gold, "one cache of 15");
        AreEqual(1, p.settlements.Count, "one settlement");
    }

    private static Env SetupDeathReady()
    {
        Env e = new Env();
        RogueliteSession s = StartRun(e, R1);
        Grant(s, "E:3:0", 12, 15);
        Grant(s, "C:3:0", 50, 20);
        return e;
    }

    private static void VerifyDeathConverges(Env e)
    {
        RogueliteSession s = e.Boot();
        if (s.InRun) Check(s.Die() == SettleResult.Settled, "retrying the death after the crash");
        PlayerProfileData p = Persisted(e);
        AreEqual(35, p.totalXp, "XP is kept exactly once");
        AreEqual(0, p.bankedGold, "unbanked gold lost");
        AreEqual(1, p.settlements.Count, "one settlement");
        AreEqual(1, p.stats.runsDied, "one death");
        Check(p.lostCache.present && p.lostCache.gold == 15, "exactly one cache of 15");
        Check(!e.Boot().InRun, "no resume after death");
    }

    private static void T10b_DeathCrashSweep()
    {
        int covered = SweepCrashPoints(SetupDeathReady, delegate (Env e) { e.session.Die(); }, VerifyDeathConverges);
        Check(covered >= 6, "expected at least 6 crash points, covered " + covered);
    }

    // ===================================================================== B. XP / reward-event idempotency (the owner's mandatory scenario)
    private static void X1_CrashAfterXpCreditBeforeRunCheckpoint_Enemy()
    {
        Env e = new Env();
        RogueliteSession s = StartRun(e, R1);
        byte[] runBefore = e.fs.ReadAllBytes(e.p.RunPath);
        Check(Grant(s, "E:3:0", 12, 15) == RewardOutcome.Granted, "the enemy dies and pays");
        Check(SaveMigration.SameBytes(runBefore, e.fs.ReadAllBytes(e.p.RunPath)), "the reward commit must not depend on any run-file write");
        // The process dies here: the active-run file was never updated after the XP credit.
        RogueliteSession s2 = e.Boot();
        Check(s2.InRun, "the expedition resumes");
        AreEqual(15, s2.Profile.totalXp, "XP credit survived");
        Check(Grant(s2, "E:3:0", 12, 15) == RewardOutcome.Duplicate, "the regenerated enemy is killed again");
        PlayerProfileData p = Persisted(e);
        AreEqual(15, p.totalXp, "persisted XP after the second kill");
        AreEqual(1, p.expedition.events.Count, "exactly one reward event");
        AreEqual(12, s2.ActiveRun.temporaryGold, "unbanked gold counted once");
    }

    private static void X2_CrashAfterCreditBeforeRunCheckpoint_Chest()
    {
        Env e = new Env();
        RogueliteSession s = StartRun(e, R1);
        Check(Grant(s, "C:3:0", 50, 20) == RewardOutcome.Granted, "chest opened");
        RogueliteSession s2 = e.Boot();
        Check(Grant(s2, "C:3:0", 77, 20) == RewardOutcome.Duplicate, "the regenerated chest is opened again (even with a different random roll)");
        PlayerProfileData p = Persisted(e);
        AreEqual(20, p.totalXp, "chest XP once");
        AreEqual(50, p.expedition.events[0].gold, "the FIRST roll is the one that counts");
        Unlock(s2);
        Check(s2.Extract() == SettleResult.Settled, "extraction");
        AreEqual(50, Persisted(e).bankedGold, "chest gold banked once, at the stored amount");
    }

    private static Env SetupRunOnly() { Env e = new Env(); StartRun(e, R1); return e; }

    private static void FullRewardFlow(Env e)
    {
        RogueliteSession s = e.session;
        s.GrantReward("E:3:0", 12, 15);
        s.GrantReward("C:3:0", 50, 20);
        if (s.InRun) { s.ReachRoom(6); s.Extract(); }
    }

    private static void VerifyFullFlowAfterReplay(Env e)
    {
        RogueliteSession s = e.Boot();
        if (s.InRun)
        {
            s.GrantReward("E:3:0", 12, 15);     // the player kills the regenerated enemy again...
            s.GrantReward("C:3:0", 50, 20);     // ...and opens the regenerated chest again
            if (!s.ActiveRun.extractionUnlocked) Unlock(s);
            Check(s.Extract() == SettleResult.Settled, "extraction after the replay");
        }
        PlayerProfileData p = Persisted(e);
        AreEqual(35, p.totalXp, "XP exactly once (15 + 20)");
        AreEqual(62, p.bankedGold, "gold exactly once (12 + 50)");
        AreEqual(1, p.settlements.Count, "one settlement");
        Check(!Exists(e, e.p.RunPath), "no run file remains");
    }

    private static void X3_ReplayAfterEveryCrashPoint()
    {
        int covered = SweepCrashPoints(SetupRunOnly, FullRewardFlow, VerifyFullFlowAfterReplay);
        Check(covered >= 12, "expected a dozen crash points across two rewards, a room checkpoint and an extraction; covered " + covered);
    }

    private static void X4_CrashBeforeCommitGrantsExactlyOnce()
    {
        int covered = SweepCrashPoints(SetupRunOnly, delegate (Env e) { e.session.GrantReward("E:3:0", 12, 15); }, delegate (Env e)
        {
            RogueliteSession s = e.Boot();
            Check(s.InRun, "the run is still live");
            s.GrantReward("E:3:0", 12, 15);      // either the first payment (crash was before the commit) or a duplicate (after)
            AreEqual(15, Persisted(e).totalXp, "XP is 15, never 0 and never 30");
            AreEqual(1, Persisted(e).expedition.events.Count, "one event");
            Check(s.GrantReward("E:3:0", 12, 15) == RewardOutcome.Duplicate, "any further attempt is a duplicate");
        });
        Check(covered >= 4, "expected at least 4 crash points, covered " + covered);
    }

    private static void X5_StableIdsDriveTheEconomy()
    {
        List<string> ids = RogueliteWorldBuilder.PlanRewardSourceIds(12345, 7);
        Check(ids.Count > 0, "the seeded expedition spawns reward sources");
        Env e = new Env();
        RogueliteSession s = StartRun(e, R1);
        for (int i = 0; i < ids.Count; i++) Check(Grant(s, ids[i], 10, 5) == RewardOutcome.Granted, "first pass " + ids[i]);
        int xpAfterFirst = Persisted(e).totalXp;
        AreEqual(5 * ids.Count, xpAfterFirst, "XP after the first pass");
        RogueliteSession s2 = e.Boot();                                                    // resume: the world is regenerated from the same seed
        List<string> again = RogueliteWorldBuilder.PlanRewardSourceIds(12345, 7);
        Check(again.Count == ids.Count, "same number of sources after regeneration");
        for (int i = 0; i < again.Count; i++)
        {
            AreEqual(ids[i], again[i], "regenerated id #" + i);
            Check(Grant(s2, again[i], 10, 5) == RewardOutcome.Duplicate, "regenerated source " + again[i] + " pays nothing");
        }
        AreEqual(xpAfterFirst, Persisted(e).totalXp, "XP unchanged by the replay");
        Unlock(s2);
        s2.Extract();
        AreEqual(10 * ids.Count, Persisted(e).bankedGold, "gold banked once");
    }

    private static void X6_RewardsWithoutStableIdAreRefused()
    {
        Env e = new Env();
        RogueliteSession s = StartRun(e, R1);
        Dictionary<string, byte[]> before = e.fs.Snapshot();
        string[] bad = new string[] { "", null, "bad id!", new string('x', 81) };
        for (int i = 0; i < bad.Length; i++)
        {
            Check(s.GrantReward(bad[i], 1, 1) == RewardOutcome.Ignored, "an id-less reward must be refused (case " + i + ")");
            ExpectError("stable id");
        }
        Check(InMemorySaveFileSystem.SameContent(before, e.fs.Snapshot()), "nothing was written");
        AreEqual(0, s.Profile.totalXp, "no XP");
    }

    // ===================================================================== C. a failed commit is never reported as success
    private static void X7_FailedRewardCommitIsNotGranted()
    {
        Env e = new Env();
        RogueliteSession s = StartRun(e, R1);
        Dictionary<string, byte[]> before = e.fs.Snapshot();
        e.fs.OpCount = 0;
        e.fs.FailAtOp = 1;
        Check(Grant(s, "E:3:0", 12, 15) == RewardOutcome.Failed, "the save failed, so the reward is Failed");
        ExpectError("Saving the profile failed");
        AreEqual(0, s.Profile.totalXp, "in-memory XP unchanged");
        AreEqual(0, s.ActiveRun.temporaryGold, "in-memory gold unchanged");
        Check(NoticeContains(e, "NOT granted"), "the player is told it was not granted");
        Check(InMemorySaveFileSystem.SameContent(before, e.fs.Snapshot()), "nothing changed on disk");
        Check(Grant(s, "E:3:0", 12, 15) == RewardOutcome.Granted, "once the disk works, the same reward can still be earned");
        AreEqual(15, Persisted(e).totalXp, "granted exactly once");
    }

    private static void X8_FailedExtractionKeepsTheRunIntact()
    {
        for (int failStep = 1; failStep <= 2; failStep++)        // 1 = temp-file write, 2 = the atomic replace
        {
            Env e = SetupExtractionReady();
            e.fs.OpCount = 0;
            e.fs.FailAtOp = failStep;
            Check(e.session.Extract() == SettleResult.SaveFailed, "extraction must report SaveFailed (step " + failStep + ")");
            ExpectError("Saving the profile failed");
            Check(e.session.InRun, "the expedition is intact and still live");
            AreEqual(0, Persisted(e).bankedGold, "nothing was banked on disk");
            AreEqual(0, e.session.Profile.bankedGold, "nothing was banked in memory");
            Check(Exists(e, e.p.RunPath), "the run file is still there");
            Check(NoticeContains(e, "Extraction could not be saved"), "player is told");
            Check(e.session.Extract() == SettleResult.Settled, "retry succeeds (step " + failStep + ")");
            AreEqual(62, Persisted(e).bankedGold, "banked once after the retry");
        }
    }

    private static void X9_FailedDeathIsRetriedUntilSaved()
    {
        Env e = SetupDeathReady();
        e.fs.OpCount = 0;
        e.fs.FailAtOp = 1;
        Check(e.session.Die() == SettleResult.SaveFailed, "death save failed");
        ExpectError("Saving the profile failed");
        Check(e.session.PendingDeath && e.session.InRun, "the defeat is pending and the run is not silently dropped");
        Check(Grant(e.session, "E:9:0", 12, 15) == RewardOutcome.Ignored, "rewards are paused while the defeat is unsaved");
        Check(e.session.Die() == SettleResult.Settled, "the retry settles");
        PlayerProfileData p = Persisted(e);
        AreEqual(1, p.stats.runsDied, "one death");
        AreEqual(35, p.totalXp, "XP kept");
        Check(!e.session.PendingDeath, "pending flag cleared");
    }

    private static void X10_FailedRunStartDoesNotStartAndCanBeRetried()
    {
        Env e = new Env();
        RogueliteSession s = e.Boot();
        e.fs.OpCount = 0;
        e.fs.FailAtOp = 1;
        Check(!s.StartNewRun("LostKingdom", 7, 1, R1), "the expedition could not be saved, so it must not start");
        ExpectError("could not be saved");
        Check(!s.InRun && !Exists(e, e.p.RunPath), "no run, no file");
        Check(s.StartNewRun("LostKingdom", 7, 1, R1), "an immediate retry works (no permanent lock-out)");
        Check(s.InRun, "started");
    }

    // ===================================================================== C2. enemy defeat -> reward path (integration)
    // These drive the REAL RogueliteEnemy.TakeDamage / defeat logic. The only seam is the hook that replaces the RogueliteGameManager hop
    // (a one-line pass-through to RogueliteSession.GrantReward) and Destroy (not allowed in edit mode), so the production decision logic runs.
    private class EnemyProbe
    {
        public GameObject go;
        public RogueliteEnemy enemy;
        public int despawnCalls;
    }

    private static EnemyProbe MakeEnemy(RogueliteSession session, string rewardId)
    {
        EnemyProbe probe = new EnemyProbe();
        probe.go = new GameObject("M2TestEnemy");
        probe.go.hideFlags = HideFlags.HideAndDontSave;
        probe.enemy = probe.go.AddComponent<RogueliteEnemy>();
        probe.enemy.rewardId = rewardId;
        probe.enemy.SetRewardHooks(
            delegate (string id, int gold, int xp) { return session.GrantReward(id, gold, xp); },
            delegate (GameObject victim) { probe.despawnCalls++; });
        return probe;
    }

    private static void DisposeEnemy(EnemyProbe probe)
    {
        if (probe != null && probe.go != null) UnityEngine.Object.DestroyImmediate(probe.go);
    }

    private static void X11_FailedWriteKeepsTheEnemyAndTheRetryPaysExactlyOnce()
    {
        Env e = new Env();
        RogueliteSession s = StartRun(e, R1);
        EnemyProbe probe = MakeEnemy(s, "E:3:0");
        EnemyProbe regenerated = null;
        try
        {
            Dictionary<string, byte[]> before = e.fs.Snapshot();
            e.fs.FailEveryOp = true;                                   // the disk stops accepting writes

            probe.enemy.TakeDamage(35);                                // survives: health 35
            Check(probe.despawnCalls == 0 && !probe.enemy.AwaitingReward, "a non-lethal hit neither rewards nor destroys");

            probe.enemy.TakeDamage(35);                                // lethal -> the reward commit FAILS
            ExpectError("Saving the profile failed");
            Check(probe.despawnCalls == 0, "the enemy must NOT be destroyed when its reward could not be saved");
            Check(probe.go != null && !probe.enemy.IsResolved, "the enemy object still exists and is unresolved");
            Check(probe.enemy.AwaitingReward, "it is marked as awaiting its reward");
            AreEqual(0, s.Profile.totalXp, "in-memory XP");
            AreEqual(0, s.ActiveRun.temporaryGold, "in-memory gold");
            Check(InMemorySaveFileSystem.SameContent(before, e.fs.Snapshot()), "storage is byte-identical: nothing was written");
            AreEqual(0, Persisted(e).expedition.events.Count, "the reward is NOT recorded on disk");
            AreEqual(0, Persisted(e).totalXp, "no XP on disk");
            Check(NoticeContains(e, "NOT granted"), "the player is told the reward was not granted");

            probe.enemy.TakeDamage(10);                                // another hit while storage is still broken
            ExpectError("Saving the profile failed");
            Check(probe.despawnCalls == 0 && probe.enemy.AwaitingReward, "still kept after a second failed retry");
            Check(InMemorySaveFileSystem.SameContent(before, e.fs.Snapshot()), "still nothing written");

            e.fs.FailEveryOp = false;                                  // storage restored
            probe.enemy.TakeDamage(10);                                // the retry
            Check(probe.despawnCalls == 1, "the enemy is destroyed exactly once, only after the reward was granted");
            Check(probe.enemy.IsResolved && !probe.enemy.AwaitingReward, "resolved");
            PlayerProfileData p = Persisted(e);
            AreEqual(15, p.totalXp, "XP granted exactly once (persisted)");
            AreEqual(1, p.expedition.events.Count, "exactly one reward event recorded");
            AreEqual(12, p.expedition.events[0].gold, "the event holds the enemy's gold");
            AreEqual(12, s.ActiveRun.temporaryGold, "unbanked gold granted exactly once");

            probe.enemy.TakeDamage(10);                                // further hits on the resolved enemy change nothing
            AreEqual(15, Persisted(e).totalXp, "no extra XP from extra hits");
            AreEqual(1, probe.despawnCalls, "no second despawn");

            // a resume regenerates the enemy with the same id: it pays nothing and is simply removed
            RogueliteSession s2 = e.Boot();
            regenerated = MakeEnemy(s2, "E:3:0");
            regenerated.enemy.TakeDamage(70);
            Check(regenerated.despawnCalls == 1, "Duplicate: the regenerated enemy is removed");
            AreEqual(15, Persisted(e).totalXp, "no XP from the regenerated enemy");
            Unlock(s2);
            Check(s2.Extract() == SettleResult.Settled, "extraction");
            AreEqual(12, Persisted(e).bankedGold, "gold banked exactly once");
        }
        finally
        {
            DisposeEnemy(probe);
            DisposeEnemy(regenerated);
        }
    }

    private static void X12_IgnoredOutcomeNeverSilentlyDestroysTheRewardSource()
    {
        Env e = new Env();
        RogueliteSession s = StartRun(e, R1);
        Env idleEnv = new Env();
        RogueliteSession idle = idleEnv.Boot();                        // a session with no live expedition
        EnemyProbe noId = MakeEnemy(s, "");
        EnemyProbe noRun = MakeEnemy(idle, "E:1:0");
        try
        {
            noId.enemy.TakeDamage(70);                                 // invalid reward id -> Ignored
            ExpectError("stable id");
            Check(noId.despawnCalls == 0, "an enemy whose id prevents the grant is NOT destroyed");
            Check(noId.enemy.AwaitingReward && !noId.enemy.IsResolved, "it stays, awaiting its reward");
            AreEqual(0, Persisted(e).totalXp, "nothing was granted");
            AreEqual(0, Persisted(e).expedition.events.Count, "nothing recorded");

            noId.enemy.rewardId = "E:3:0";                             // the cause is fixed; the next hit retries
            noId.enemy.TakeDamage(1);
            Check(noId.despawnCalls == 1, "after the retry succeeds it is destroyed once");
            AreEqual(15, Persisted(e).totalXp, "XP granted exactly once");

            noRun.enemy.TakeDamage(70);                                // game state prevents the grant: no live expedition
            Check(noRun.despawnCalls == 0, "an enemy is NOT destroyed when the game state refuses rewards");
            Check(noRun.enemy.AwaitingReward, "it stays awaiting its reward");
            AreEqual(0, idle.Profile.totalXp, "no XP");
        }
        finally
        {
            DisposeEnemy(noId);
            DisposeEnemy(noRun);
        }
    }

    private static void X13_GrantedAndDuplicateBothFinishTheEnemy()
    {
        Env e = new Env();
        RogueliteSession s = StartRun(e, R1);
        EnemyProbe first = MakeEnemy(s, "E:3:0");
        EnemyProbe again = MakeEnemy(s, "E:3:0");
        try
        {
            first.enemy.TakeDamage(70);
            Check(first.despawnCalls == 1 && first.enemy.IsResolved, "Granted: the enemy is destroyed");
            AreEqual(15, Persisted(e).totalXp, "paid once");
            again.enemy.TakeDamage(70);
            Check(again.despawnCalls == 1 && again.enemy.IsResolved, "Duplicate: the enemy is destroyed too");
            AreEqual(15, Persisted(e).totalXp, "not paid twice");
            Check(NoticeContains(e, "Reward already claimed."), "the duplicate is announced");
        }
        finally
        {
            DisposeEnemy(first);
            DisposeEnemy(again);
        }
    }

    // ===================================================================== C3. chest interaction -> reward path (integration)
    // These drive the REAL RogueliteChest.Interact() decision logic. Only the RogueliteGameManager hop and the visual change are replaced by hooks.
    private class ChestProbe
    {
        public GameObject go;
        public RogueliteChest chest;
        public int openCalls;
        public List<int> goldPassed = new List<int>();
    }

    private static ChestProbe MakeChest(RogueliteSession session, string rewardId)
    {
        ChestProbe probe = new ChestProbe();
        probe.go = new GameObject("M2TestChest");
        probe.go.hideFlags = HideFlags.HideAndDontSave;
        probe.chest = probe.go.AddComponent<RogueliteChest>();
        probe.chest.rewardId = rewardId;
        probe.chest.SetRewardHooks(
            delegate (string id, int gold, int xp) { probe.goldPassed.Add(gold); return session.GrantReward(id, gold, xp); },
            delegate (GameObject opened) { probe.openCalls++; });
        return probe;
    }

    private static void DisposeChest(ChestProbe probe)
    {
        if (probe != null && probe.go != null) UnityEngine.Object.DestroyImmediate(probe.go);
    }

    private static void X14_ChestGrantedAndDuplicateOpenIt()
    {
        Env e = new Env();
        RogueliteSession s = StartRun(e, R1);
        ChestProbe first = MakeChest(s, "C:3:0");
        ChestProbe regenerated = MakeChest(s, "C:3:0");
        try
        {
            first.chest.Interact();
            Check(first.chest.IsOpen && first.openCalls == 1, "Granted: the chest opens");
            AreEqual(1, first.goldPassed.Count, "one grant attempt");
            Check(first.goldPassed[0] >= 35 && first.goldPassed[0] <= 80, "the roll is within 35..80");
            PlayerProfileData p = Persisted(e);
            AreEqual(20, p.totalXp, "chest XP granted once");
            AreEqual(first.goldPassed[0], p.expedition.events[0].gold, "the stored gold is the chest's roll");

            first.chest.Interact();                                  // already open: nothing happens
            AreEqual(1, first.goldPassed.Count, "an open chest does not ask for a reward again");
            AreEqual(1, first.openCalls, "and does not open twice");

            regenerated.chest.Interact();                            // a regenerated chest with the same id (after a resume)
            Check(regenerated.chest.IsOpen && regenerated.openCalls == 1, "Duplicate: the chest opens");
            AreEqual(20, Persisted(e).totalXp, "but pays nothing again");
            AreEqual(1, Persisted(e).expedition.events.Count, "still one reward event");
            Check(NoticeContains(e, "Reward already claimed."), "announced");
        }
        finally
        {
            DisposeChest(first);
            DisposeChest(regenerated);
        }
    }

    private static void X15_ChestFailedWriteKeepsItClosedAndRetryPaysOnceWithTheSameRoll()
    {
        Env e = new Env();
        RogueliteSession s = StartRun(e, R1);
        ChestProbe probe = MakeChest(s, "C:3:0");
        try
        {
            Dictionary<string, byte[]> before = e.fs.Snapshot();
            e.fs.FailEveryOp = true;
            probe.chest.Interact();
            ExpectError("Saving the profile failed");
            ExpectWarning("stays closed");
            Check(!probe.chest.IsOpen && probe.openCalls == 0, "Failed: the chest stays closed");
            Check(InMemorySaveFileSystem.SameContent(before, e.fs.Snapshot()), "nothing written");
            AreEqual(0, Persisted(e).expedition.events.Count, "reward not recorded");

            probe.chest.Interact();                                  // second failed attempt
            ExpectError("Saving the profile failed");
            ExpectWarning("stays closed");
            Check(!probe.chest.IsOpen, "still closed");
            AreEqual(2, probe.goldPassed.Count, "two attempts");
            AreEqual(probe.goldPassed[0], probe.goldPassed[1], "a retry cannot re-roll the amount");

            e.fs.FailEveryOp = false;                                // storage restored
            probe.chest.Interact();
            Check(probe.chest.IsOpen && probe.openCalls == 1, "the retry opens the chest exactly once");
            PlayerProfileData p = Persisted(e);
            AreEqual(20, p.totalXp, "XP exactly once");
            AreEqual(1, p.expedition.events.Count, "one event");
            AreEqual(probe.goldPassed[0], p.expedition.events[0].gold, "gold is the same roll");
            probe.chest.Interact();
            AreEqual(20, Persisted(e).totalXp, "extra interactions change nothing");
            AreEqual(1, probe.openCalls, "no second open");
        }
        finally
        {
            DisposeChest(probe);
        }
    }

    private static void X16_ChestIgnoredOutcomeKeepsItClosedWithADiagnostic()
    {
        Env e = new Env();
        RogueliteSession s = StartRun(e, R1);
        Env idleEnv = new Env();
        RogueliteSession idle = idleEnv.Boot();                      // a session with no live expedition
        ChestProbe noId = MakeChest(s, "");
        ChestProbe noRun = MakeChest(idle, "C:1:0");
        try
        {
            noId.chest.Interact();                                   // invalid id -> Ignored
            ExpectError("stable id");
            ExpectWarning("stays closed");
            Check(!noId.chest.IsOpen && noId.openCalls == 0, "an unpayable chest is NOT opened");
            AreEqual(0, Persisted(e).totalXp, "nothing granted");

            noId.chest.rewardId = "C:3:0";                           // the cause is fixed; the next interaction retries
            noId.chest.Interact();
            Check(noId.chest.IsOpen && noId.openCalls == 1, "after the retry it opens once");
            AreEqual(20, Persisted(e).totalXp, "XP exactly once");

            noRun.chest.Interact();                                  // game state refuses rewards: no live expedition
            ExpectWarning("stays closed");
            Check(!noRun.chest.IsOpen, "closed when the game state refuses rewards");
            AreEqual(0, idle.Profile.totalXp, "no XP");
        }
        finally
        {
            DisposeChest(noId);
            DisposeChest(noRun);
        }
    }

    private static void X17_ChestWithoutAGameManagerStaysClosedAndLaterRetryPaysOnce()
    {
        Check(RogueliteGameManager.Instance == null, "precondition: no live game manager (run the tests in Edit mode)");
        Env e = new Env();
        RogueliteSession s = StartRun(e, R1);
        GameObject go = new GameObject("M2TestChestNoManager");
        go.hideFlags = HideFlags.HideAndDontSave;
        try
        {
            RogueliteChest chest = go.AddComponent<RogueliteChest>();
            chest.rewardId = "C:3:0";
            chest.Interact();                                        // production path: no hooks, no RogueliteGameManager.Instance
            ExpectWarning("no game manager");
            Check(!chest.IsOpen, "with no game manager the chest stays closed");
            AreEqual(0, Persisted(e).totalXp, "nothing granted");
            AreEqual(0, Persisted(e).expedition.events.Count, "nothing recorded");

            int openCalls = 0;
            chest.SetRewardHooks(delegate (string id, int gold, int xp) { return s.GrantReward(id, gold, xp); }, delegate (GameObject opened) { openCalls++; });
            chest.Interact();                                        // the manager "arrives": the same chest can still be opened
            Check(chest.IsOpen && openCalls == 1, "it opens once the reward path exists");
            AreEqual(20, Persisted(e).totalXp, "XP exactly once");
            chest.Interact();
            AreEqual(20, Persisted(e).totalXp, "no duplicate");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(go);
        }
    }

    // ===================================================================== D. Lost Cache
    private static void L1_ExistingCacheIsPreservedAndNotReplaced()
    {
        Env e = new Env();
        RogueliteSession s = StartRun(e, R1);
        Grant(s, "E:3:0", 12, 15); Grant(s, "C:3:0", 50, 20);
        s.Die();
        LostCacheData first = Persisted(e).lostCache;
        AreEqual(15, first.gold, "first cache = 25% of 62");
        string firstId = first.cacheId;

        RogueliteSession s2 = e.Boot();
        Check(s2.StartNewRun("LostKingdom", 7, 9, R2), "second expedition");
        Grant(s2, "C:2:0", 80, 20);
        Check(s2.Die() == SettleResult.Settled, "second death");
        PlayerProfileData p = Persisted(e);
        Check(p.lostCache.present, "a cache still exists");
        AreEqual(15, p.lostCache.gold, "the EXISTING cache was preserved");
        AreEqual(firstId, p.lostCache.cacheId, "same cache, not replaced");
        AreEqual(R1, p.lostCache.sourceRunId, "still the first run's cache");
        AreEqual(1, p.stats.cachesSkipped, "the skip is recorded");
        SettlementRecord rec = RogueliteSettlement.FindSettlement(p, R2);
        AreEqual(20, rec.cacheGoldForfeited, "the forfeited cache gold is recorded");
        AreEqual(0, rec.cacheGoldCreated, "no second cache");
        Check(NoticeContains(e, "could not be created"), "the player is told");
        AreEqual(55, p.totalXp, "XP from both runs kept (35 + 20)");
    }

    private static void L2_NoCacheWhenNothingToKeepAndRepeatDeathChangesNothing()
    {
        Env e = new Env();
        RogueliteSession s = StartRun(e, R1);
        Grant(s, "E:3:0", 0, 15);                        // XP only
        byte[] staleRun = e.fs.ReadAllBytes(e.p.RunPath);
        s.Die();
        Check(!Persisted(e).lostCache.present, "no gold means no cache");
        e.fs.PutBytes(e.p.RunPath, staleRun);
        e.Boot().Die();
        Check(!Persisted(e).lostCache.present, "still none");
        AreEqual(1, Persisted(e).stats.runsDied, "one death only");
    }

    private static void L3_CachePersistsAndDebugClaimIsAtomic()
    {
        Env e = new Env();
        RogueliteSession s = StartRun(e, R1);
        Grant(s, "C:3:0", 80, 20);
        s.Die();
        LostCacheData before = Persisted(e).lostCache;
        RogueliteSession s2 = e.Boot();
        AreEqual(before.cacheId, s2.Profile.lostCache.cacheId, "cache id survives a restart");
        AreEqual(20, s2.Profile.lostCache.gold, "25% of 80");
        AreEqual("LostKingdom", s2.Profile.lostCache.biome, "biome recorded");
        Check(s2.RecoverLostCache(), "the (debug-only) claim works once");
        PlayerProfileData p = Persisted(e);
        AreEqual(20, p.bankedGold, "gold added");
        Check(!p.lostCache.present, "and the cache cleared in the SAME commit");
        Check(!s2.RecoverLostCache(), "a second claim finds nothing");
        AreEqual(20, Persisted(e).bankedGold, "no double claim");
    }

    // ===================================================================== E. corruption, backups, fail-safe states
    private static Env SetupThreeGenerations()
    {
        // profile commits: [new profile], [E reward], [C reward]  ->  primary = latest, .bak = previous generation
        Env e = new Env();
        RogueliteSession s = StartRun(e, R1);
        Grant(s, "E:3:0", 12, 15);
        Grant(s, "C:3:0", 50, 20);
        return e;
    }

    private static void F1_CorruptPrimaryRecoversFromBackupAndKeepsEvidence()
    {
        Env e = SetupThreeGenerations();
        byte[] backupBefore = e.fs.ReadAllBytes(e.p.ProfileBakPath);
        e.fs.Truncate(e.p.ProfilePath, e.fs.ReadAllBytes(e.p.ProfilePath).Length / 2);
        RogueliteSession s = e.Boot();
        Check(!s.ProfileFault, "a valid backup exists, so the game must load");
        AreEqual(15, s.Profile.totalXp, "state = previous generation (only the first kill)");
        Check(NoticeContains(e, "restored from its backup"), "the player is told");
        Check(HasQuarantineFor(e, "profile.json"), "the damaged file is preserved in corrupt/");
        Check(e.p.EvaluateProfile(e.p.ProfilePath).state == FileState.Valid, "the primary is valid again");
        Check(SaveMigration.SameBytes(backupBefore, e.fs.ReadAllBytes(e.p.ProfileBakPath)), "recovery did NOT touch the valid backup");
        Check(s.GrantReward("C:3:0", 50, 20) == RewardOutcome.Granted, "play continues; the lost second reward can be earned again");
        AreEqual(35, Persisted(e).totalXp, "XP after continuing");
        Check(e.p.EvaluateProfile(e.p.ProfileBakPath).state == FileState.Valid, "a valid backup still exists after the next commit");
    }

    private static void F2_BothCorruptFailsSafely()
    {
        Env e = SetupThreeGenerations();
        e.fs.Truncate(e.p.ProfilePath, 40);
        e.fs.FlipByte(e.p.ProfileBakPath, 120);
        e.fs.Truncate(e.p.ProfileBakPath, e.fs.ReadAllBytes(e.p.ProfileBakPath).Length - 30);
        Dictionary<string, byte[]> before = e.fs.Snapshot();
        RogueliteSession s = e.Boot();
        Check(s.ProfileFault, "unrecoverable");
        ExpectError("could not be read");
        Check(!s.InRun, "no expedition can run");
        Check(!s.StartNewRun("LostKingdom", 7, 5, R2), "a new expedition must not start");
        Check(s.GrantReward("E:1:0", 1, 1) == RewardOutcome.Ignored, "no rewards");
        Check(s.Extract() == SettleResult.NotInRun && s.Die() == SettleResult.NotInRun, "no settlement");
        Check(InMemorySaveFileSystem.SameContent(before, e.fs.Snapshot()), "EVERY file (primary, backup, run, tmp) is byte-identical: nothing created, replaced or deleted");
        Check(s.FaultMessage.Length > 0, "a clear message exists");
        // even a buggy caller cannot overwrite: the store itself refuses
        bool refused = false;
        try { e.store.CommitProfile(new PlayerProfileData()); } catch (SaveCommitException) { refused = true; }
        Check(refused, "the store refuses to write a default profile over unreadable saves");
        Check(InMemorySaveFileSystem.SameContent(before, e.fs.Snapshot()), "still unchanged");
    }

    private static void F3_UnsupportedFutureVersionIsPreservedAndNotDowngraded()
    {
        Env e = SetupThreeGenerations();
        SaveEnvelope env = JsonUtility.FromJson<SaveEnvelope>(e.fs.GetText(e.p.ProfilePath));
        env.schemaVersion = 99;
        e.fs.PutText(e.p.ProfilePath, JsonUtility.ToJson(env, true));
        Dictionary<string, byte[]> before = e.fs.Snapshot();
        RogueliteSession s = e.Boot();
        Check(s.ProfileFault, "a newer-version save must not be loaded");
        ExpectError("newer version");
        AreEqual(0, s.Profile.totalXp, "the older valid backup is NOT silently used");
        Check(InMemorySaveFileSystem.SameContent(before, e.fs.Snapshot()), "all files untouched");
    }

    private static void F4_GenuinelyMissingRunIsForfeitedExplicitly()
    {
        Env e = new Env();
        RogueliteSession s = StartRun(e, R1);
        Grant(s, "E:3:0", 12, 15);
        e.fs.Remove(e.p.RunPath);
        e.fs.Remove(e.p.RunBakPath);
        RogueliteSession s2 = e.Boot();
        Check(!s2.InRun && !s2.RunFault, "no run, and not a fault");
        PlayerProfileData p = Persisted(e);
        AreEqual(15, p.totalXp, "XP is kept");
        AreEqual(1, p.settlements.Count, "one ledger entry");
        AreEqual(SettlementOutcome.Abandoned, p.settlements[0].outcome, "an explicit Abandoned entry");
        AreEqual(12, p.settlements[0].gold, "the forfeited gold is recorded");
        AreEqual(0, p.bankedGold, "and never banked");
        AreEqual(0, p.expedition.events.Count, "reward ledger closed");
        Check(NoticeContains(e, "forfeited") || s2.StartupNotices.Exists(delegate (string n) { return n.Contains("forfeited"); }), "the player is notified");
        Check(s2.StartNewRun("LostKingdom", 7, 5, R2), "a new expedition can start afterwards");
    }

    private static void F5_MissingRunWithoutRewardsChangesNothing()
    {
        Env e = new Env();
        StartRun(e, R1);
        e.fs.Remove(e.p.RunPath);
        RogueliteSession s = e.Boot();
        Check(!s.InRun && !s.RunFault, "no run");
        AreEqual(0, Persisted(e).settlements.Count, "nothing to forfeit, so no ledger entry");
    }

    private static void F6_UnreadableRunSaveBlocksNewExpeditionsAndIsNeverForfeited()
    {
        Env e = new Env();
        RogueliteSession s = StartRun(e, R1);
        Grant(s, "E:3:0", 12, 15);
        e.fs.Truncate(e.p.RunPath, 30);
        Dictionary<string, byte[]> before = e.fs.Snapshot();
        RogueliteSession s2 = e.Boot();
        ExpectError("could not be read");
        Check(s2.RunFault && !s2.InRun, "run fault");
        Check(!s2.ProfileFault, "the profile itself is fine");
        Check(!s2.StartNewRun("LostKingdom", 7, 5, R2), "new expeditions are blocked");
        Check(InMemorySaveFileSystem.SameContent(before, e.fs.Snapshot()), "every file preserved byte-for-byte");
        PlayerProfileData p = Persisted(e);
        AreEqual(0, p.settlements.Count, "the unbanked gold was NOT forfeited (the Abandoned rule never applies to unreadable files)");
        AreEqual(1, p.expedition.events.Count, "the reward ledger is untouched");
        AreEqual(15, p.totalXp, "XP intact");
    }

    private static void F7_CorruptRunPrimaryRecoversFromRunBackup()
    {
        Env e = new Env();
        RogueliteSession s = StartRun(e, R1);
        s.ReachRoom(2);
        s.ReachRoom(4);                                   // run generations: .bak = room 2, primary = room 4
        e.fs.Truncate(e.p.RunPath, 30);
        RogueliteSession s2 = e.Boot();
        Check(s2.InRun, "recovered");
        AreEqual(2, s2.ActiveRun.roomIndex, "the previous checkpoint");
        Check(HasQuarantineFor(e, "active-run.json"), "the damaged run file is preserved");
        Check(e.p.EvaluateRun(e.p.RunPath).state == FileState.Valid, "the primary run file is valid again");
    }

    private static void F8_InterruptedTemporaryWritesAreIgnored()
    {
        Env e = SetupThreeGenerations();
        byte[] good = e.fs.ReadAllBytes(e.p.ProfilePath);
        byte[] half = new byte[good.Length / 2];
        Array.Copy(good, half, half.Length);
        e.fs.PutBytes(e.p.ProfileTmpPath, half);
        e.fs.PutBytes(e.p.RunTmpPath, half);
        RogueliteSession s = e.Boot();
        Check(!s.ProfileFault && s.InRun, "the valid primary files win over half-written temp files");
        AreEqual(35, s.Profile.totalXp, "latest committed state");
        Check(s.GrantReward("E:9:0", 5, 5) == RewardOutcome.Granted, "the next commit works");
        Check(!Exists(e, e.p.ProfileTmpPath), "the stale temp file was consumed by the commit");
        AreEqual(40, Persisted(e).totalXp, "persisted");
    }

    private static void F9_RepeatedRestartsAreStable()
    {
        Env e = new Env();
        StartRun(e, R1);
        int expectedXp = 0;
        for (int round = 0; round < 6; round++)
        {
            RogueliteSession s = e.Boot();
            Check(s.InRun && s.ActiveRun.runId == R1, "round " + round + ": resumes");
            RewardOutcome a = s.GrantReward("E:3:0", 12, 15);
            RewardOutcome b = s.GrantReward("C:3:0", 50, 20);
            if (round == 0) { Check(a == RewardOutcome.Granted && b == RewardOutcome.Granted, "paid in round 0"); expectedXp = 35; }
            else Check(a == RewardOutcome.Duplicate && b == RewardOutcome.Duplicate, "round " + round + ": every replay is a duplicate");
            AreEqual(expectedXp, Persisted(e).totalXp, "XP in round " + round);
            AreEqual(62, s.ActiveRun.temporaryGold, "gold view in round " + round);
        }
        RogueliteSession last = e.Boot();
        Unlock(last);
        last.Extract();
        AreEqual(62, Persisted(e).bankedGold, "banked once after six restarts");
    }

    private static void F10_InterruptedFirstSaveIsRecoveredOrPreserved()
    {
        Env a = new Env();
        a.Boot();
        byte[] good = a.fs.ReadAllBytes(a.p.ProfilePath);
        Env e = new Env();
        e.fs.PutBytes(e.p.ProfileTmpPath, good);          // only a complete temp file exists
        RogueliteSession s = e.Boot();
        Check(!s.ProfileFault, "a complete temp file from an interrupted first save is promoted");
        Check(e.p.EvaluateProfile(e.p.ProfilePath).state == FileState.Valid, "primary created");

        Env bad = new Env();
        byte[] half = new byte[good.Length / 2];
        Array.Copy(good, half, half.Length);
        bad.fs.PutBytes(bad.p.ProfileTmpPath, half);
        Dictionary<string, byte[]> before = bad.fs.Snapshot();
        RogueliteSession s2 = bad.Boot();
        Check(s2.ProfileFault, "a lone damaged temp file is not silently replaced by a fresh profile");
        ExpectError("could not be read");
        Check(InMemorySaveFileSystem.SameContent(before, bad.fs.Snapshot()), "preserved");
    }

    // ===================================================================== F. legacy (M1 / M1.1) migration
    private static string LegacyProfile(int level, int xp, int gold, string processedIds, string cache)
    {
        return Q("{ 'version': 1, 'level': " + level + ", 'xp': " + xp + ", 'bankedGold': " + gold +
                 ", 'ancientShards': 0, 'permanentHealthBonus': 0, 'unlockedWorlds': [ 'LostKingdom' ], 'achievements': [], 'processedTransactions': [" + processedIds +
                 "], 'lostCache': " + cache + " }");
    }

    private const string NoCache = "{ 'biome': '', 'gold': 0, 'cacheId': '' }";

    private static string LegacyRun(string runId, int gold, int xp)
    {
        return Q("{ 'version': 1, 'runId': '" + runId + "', 'seed': 777, 'biome': 'LostKingdom', 'roomIndex': 2, 'roomsTotal': 7, 'currentHealth': 80, 'temporaryGold': " + gold +
                 ", 'temporaryXP': " + xp + ", 'enemiesDefeated': 3, 'chestsOpened': 1, 'bossDefeated': false, 'extractionUnlocked': false }");
    }

    private static string LegacyTx(string txId, string runId, int gold, int xp, bool applied)
    {
        return Q("{ 'transactionId': '" + txId + "', 'runId': '" + runId + "', 'gold': " + gold + ", 'xp': " + xp + ", 'applied': " + (applied ? "true" : "false") + " }");
    }

    private static Env LegacyEnv(string profile, string run, string tx)
    {
        Env e = new Env();
        if (profile != null) e.fs.PutText(e.p.ProfilePath, profile);
        if (run != null) e.fs.PutText(e.p.RunPath, run);
        if (tx != null) e.fs.PutText(e.p.TransactionPath, tx);
        return e;
    }

    private static void AssertPreserved(Env e, params string[] originals)
    {
        for (int i = 0; i < originals.Length; i++)
            if (originals[i] != null) Check(ArchiveHasBytes(e, new UTF8Encoding(false).GetBytes(originals[i])), "legacy file #" + i + " is preserved byte-for-byte in legacy-m1/");
    }

    private static void AssertIdempotent(Env e)
    {
        Dictionary<string, byte[]> afterFirst = e.fs.Snapshot();
        e.Boot();
        e.Boot();
        Check(InMemorySaveFileSystem.SameContent(afterFirst, e.fs.Snapshot()), "repeated startups change nothing (migration is idempotent)");
    }

    private static void M1_ProfileOnly()
    {
        string lp = LegacyProfile(3, 40, 500, "", NoCache);
        Env e = LegacyEnv(lp, null, null);
        RogueliteSession s = e.Boot();
        Check(!s.ProfileFault, "migrates");
        PlayerProfileData p = Persisted(e);
        AreEqual(340, p.totalXp, "lifetime XP = 100+200 (levels 1,2) + 40");
        AreEqual(3, p.level, "level derived");
        AreEqual(40, p.xp, "progress derived");
        AreEqual(500, p.bankedGold, "gold carried over");
        Check(!p.lostCache.present, "M1 wrote an EMPTY cache object: it must not become a phantom cache");
        Check(NoticeContains(e, "upgraded") || s.StartupNotices.Exists(delegate (string n) { return n.Contains("upgraded"); }), "the player is told");
        AssertPreserved(e, lp);
        AssertIdempotent(e);
    }

    private static void M2_ProfilePlusActiveRun()
    {
        string lp = LegacyProfile(3, 40, 500, "", NoCache);
        string lr = LegacyRun(R1, 60, 20);
        Env e = LegacyEnv(lp, lr, null);
        RogueliteSession s = e.Boot();
        Check(s.InRun && s.ActiveRun.runId == R1, "the live expedition continues");
        AreEqual(2, s.ActiveRun.roomIndex, "progress kept");
        AreEqual(80, s.ActiveRun.currentHealth, "health kept");
        AreEqual(360, s.Profile.totalXp, "the run's XP (20) was credited once");
        AreEqual(500, s.Profile.bankedGold, "banked gold unchanged");
        AreEqual(60, s.ActiveRun.temporaryGold, "unbanked gold preserved as an escrow event");
        Check(e.p.EvaluateRun(e.p.RunPath).state == FileState.Valid, "run file converted");
        AssertPreserved(e, lp, lr);
        AssertIdempotent(e);
        RogueliteSession s2 = e.Boot();
        AreEqual(360, s2.Profile.totalXp, "still 360 after more restarts");
        Unlock(s2);
        Check(s2.Extract() == SettleResult.Settled, "extraction");
        AreEqual(560, Persisted(e).bankedGold, "500 + 60");
        AreEqual(360, Persisted(e).totalXp, "XP unchanged by extraction");
    }

    private static void M3_ProfilePlusPendingTransaction_Uncredited()
    {
        string lp = LegacyProfile(3, 40, 500, "", NoCache);
        string lr = LegacyRun(R1, 60, 20);
        string tx = LegacyTx("T1", R1, 60, 20, false);
        Env e = LegacyEnv(lp, lr, tx);
        RogueliteSession s = e.Boot();
        Check(!s.InRun, "the run it belonged to is settled and must not resume");
        PlayerProfileData p = Persisted(e);
        AreEqual(560, p.bankedGold, "the transaction is applied once: 500 + 60");
        AreEqual(360, p.totalXp, "XP 340 + 20 once (not also via the run)");
        AreEqual(1, p.settlements.Count, "settled in the ledger");
        AreEqual(R1, p.settlements[0].runId, "for that run");
        Check(!Exists(e, e.p.TransactionPath) && !Exists(e, e.p.RunPath), "legacy transaction and run files are removed from the live folder");
        AssertPreserved(e, lp, lr, tx);
        AssertIdempotent(e);
    }

    private static void M3b_PendingTransactionAlreadyCredited()
    {
        string lp = LegacyProfile(3, 60, 560, "'T1'", NoCache);         // M1 had already credited it (saved the profile first)
        string lr = LegacyRun(R1, 60, 20);
        string tx = LegacyTx("T1", R1, 60, 20, false);
        Env e = LegacyEnv(lp, lr, tx);
        RogueliteSession s = e.Boot();
        Check(!s.InRun, "settled run does not resume");
        PlayerProfileData p = Persisted(e);
        AreEqual(560, p.bankedGold, "NOT credited a second time");
        AreEqual(360, p.totalXp, "XP NOT credited a second time");
        AreEqual(1, p.settlements.Count, "recorded as settled");
        AssertPreserved(e, lp, lr, tx);
    }

    private static void M3c_PendingTransactionMarkedApplied()
    {
        string lp = LegacyProfile(3, 60, 560, "'T1'", NoCache);
        string lr = LegacyRun(R1, 60, 20);
        string tx = LegacyTx("T1", R1, 60, 20, true);
        Env e = LegacyEnv(lp, lr, tx);
        e.Boot();
        PlayerProfileData p = Persisted(e);
        AreEqual(560, p.bankedGold, "applied transaction is not applied again");
        AreEqual(360, p.totalXp, "XP unchanged");
        Check(!e.Boot().InRun, "no resume");
    }

    private static void M4_InterruptedMigrationConvergesAtEveryStep()
    {
        string lp = LegacyProfile(3, 40, 500, "", NoCache);
        string lr = LegacyRun(R1, 60, 20);
        string tx = LegacyTx("T1", R1, 60, 20, false);

        int coveredRun = SweepBootCrashPoints(delegate { return LegacyEnv(lp, lr, null); }, delegate (Env e)
        {
            RogueliteSession s = e.Boot();
            Check(!s.ProfileFault, "migration resumes after the interruption");
            AreEqual(360, s.Profile.totalXp, "XP credited exactly once");
            AreEqual(500, s.Profile.bankedGold, "banked gold");
            Check(s.InRun && s.ActiveRun.runId == R1, "the run continues");
            AreEqual(60, s.ActiveRun.temporaryGold, "escrow preserved");
            AssertPreserved(e, lp, lr);
            AssertIdempotent(e);
        });
        Check(coveredRun >= 8, "expected at least 8 interruption points (profile + run), covered " + coveredRun);

        int coveredTx = SweepBootCrashPoints(delegate { return LegacyEnv(lp, lr, tx); }, delegate (Env e)
        {
            RogueliteSession s = e.Boot();
            Check(!s.ProfileFault && !s.InRun, "settled by the pending transaction; the run does not resume");
            AreEqual(560, s.Profile.bankedGold, "applied exactly once");
            AreEqual(360, s.Profile.totalXp, "XP exactly once");
            AreEqual(1, s.Profile.settlements.Count, "one ledger entry");
            Check(!Exists(e, e.p.TransactionPath) && !Exists(e, e.p.RunPath), "legacy leftovers removed");
            AssertPreserved(e, lp, lr, tx);
            AssertIdempotent(e);
        });
        Check(coveredTx >= 8, "expected at least 8 interruption points (profile + run + tx), covered " + coveredTx);
    }

    private static void M5_LegacyCacheMapsToARealCache()
    {
        string lp = LegacyProfile(2, 10, 100, "", Q("{ 'biome': 'FrozenWasteland', 'gold': 40, 'cacheId': 'abc123' }"));
        Env e = LegacyEnv(lp, null, null);
        PlayerProfileData p = e.Boot().Profile;
        Check(p.lostCache.present, "a real M1 cache survives");
        AreEqual(40, p.lostCache.gold, "gold");
        AreEqual("abc123", p.lostCache.cacheId, "id");
        AreEqual(110, p.totalXp, "level 2 progress 10 = 100 + 10");
    }

    private static void M6_UnrecognisedFileIsNotMistakenForEmptyDefaults()
    {
        string junk = Q("{ 'foo': 1 }");
        Env e = LegacyEnv(junk, null, null);
        Dictionary<string, byte[]> before = e.fs.Snapshot();
        RogueliteSession s = e.Boot();
        Check(s.ProfileFault, "JsonUtility would happily return defaults for this; the loader must refuse it");
        ExpectError("could not be read");
        Check(InMemorySaveFileSystem.SameContent(before, e.fs.Snapshot()), "untouched");
    }

    private static void M7_DamagedLegacyPrimaryUsesLegacyBackup()
    {
        string damaged = Q("{ 'bankedGold': 'not a number', 'level': }");     // looks like an M1 profile but cannot be parsed
        Env e = LegacyEnv(damaged, null, null);
        e.fs.PutText(e.p.ProfileBakPath, LegacyProfile(2, 10, 100, "", NoCache));
        RogueliteSession s = e.Boot();
        Check(!s.ProfileFault, "the older backup is usable");
        AreEqual(110, s.Profile.totalXp, "taken from the legacy backup");
        Check(s.StartupNotices.Exists(delegate (string n) { return n.Contains("older (M1) backup"); }), "the player is told");
        Check(HasQuarantineFor(e, "profile.json"), "the damaged primary is preserved");
    }

    // ===================================================================== H. profile / run id reconciliation
    private static byte[] ValidRunBytes(string runId)
    {
        Env other = new Env();
        StartRun(other, runId);
        return other.fs.ReadAllBytes(other.p.RunPath);
    }

    /// <summary>A valid profile whose reward ledger belongs to R1 (12 gold, 15 XP) next to a valid run file of a DIFFERENT expedition (R2).</summary>
    private static Env SetupProfileOfR1WithRunOfR2()
    {
        Env e = new Env();
        RogueliteSession s = StartRun(e, R1);
        Grant(s, "E:3:0", 12, 15);
        e.fs.PutBytes(e.p.RunPath, ValidRunBytes(R2));
        return e;
    }

    private static void R1_MismatchRuleMatchingAndDifferentIds()
    {
        string block;
        int gold, xp;
        PlayerProfileData empty = new PlayerProfileData();
        Check(!RogueliteSettlement.FindExpeditionMismatch(empty, R1, out block, out gold, out xp), "empty ledger: no mismatch");
        PlayerProfileData p = new PlayerProfileData();
        string error;
        RogueliteSettlement.ApplyGrant(p, R1, "E:3:0", 12, 15, out error);
        Check(!RogueliteSettlement.FindExpeditionMismatch(p, R1, out block, out gold, out xp), "matching ids: no mismatch");
        Check(RogueliteSettlement.FindExpeditionMismatch(p, R2, out block, out gold, out xp), "different ids: mismatch");
        AreEqual(R1, block, "the ledger's run");
        AreEqual(12, gold, "exact gold at stake");
        AreEqual(15, xp, "exact XP recorded");
        PlayerProfileData noEvents = new PlayerProfileData();
        noEvents.expedition.runId = R1;
        Check(!RogueliteSettlement.FindExpeditionMismatch(noEvents, R2, out block, out gold, out xp), "a ledger with no events has nothing at stake");
        PlayerProfileData settled = RogueliteSettlement.Clone(p);
        RogueliteSettlement.ApplyExtraction(settled, R1);
        Check(!RogueliteSettlement.FindExpeditionMismatch(settled, R2, out block, out gold, out xp), "a settled run holds no live ledger");
    }

    private static void R2_MismatchBlocksContinuationAndPreservesEveryFile()
    {
        Env e = SetupProfileOfR1WithRunOfR2();
        Dictionary<string, byte[]> before = e.fs.Snapshot();
        RogueliteSession s = e.Boot();
        ExpectError("holds 12 unbanked gold");
        Check(s.ExpeditionMismatch && s.RunFault && !s.InRun && !s.ProfileFault, "blocked, not resumed, profile itself fine");
        AreEqual(12, s.MismatchGold, "exact gold at stake");
        AreEqual(R1, s.MismatchProfileRunId, "profile's run");
        AreEqual(R2, s.MismatchRunId, "saved run");
        Check(InMemorySaveFileSystem.SameContent(before, e.fs.Snapshot()), "EVERY file is byte-identical after startup");
        Check(NoticeContains(e, "does not match your profile"), "the player is told");
        Check(!s.StartNewRun("LostKingdom", 7, 5, R3), "new expeditions are blocked");
        Check(s.GrantReward("E:1:0", 5, 5) == RewardOutcome.Ignored, "no rewards");
        Check(s.Extract() == SettleResult.NotInRun && s.Die() == SettleResult.NotInRun, "no settlement");
        Check(InMemorySaveFileSystem.SameContent(before, e.fs.Snapshot()), "still byte-identical");
        PlayerProfileData p = Persisted(e);
        AreEqual(0, p.settlements.Count, "NOTHING was forfeited");
        AreEqual(1, p.expedition.events.Count, "the reward ledger is intact");
        AreEqual(15, p.totalXp, "XP intact");
        RogueliteSession s2 = e.Boot();
        ExpectError("holds 12 unbanked gold");
        Check(s2.ExpeditionMismatch, "a restart finds the same, unchanged situation");
        Check(InMemorySaveFileSystem.SameContent(before, e.fs.Snapshot()), "and still changes nothing");
    }

    private static void R3_ExplicitResolutionForfeitsTheExactGoldOnceAndNeverRepeats()
    {
        Env e = SetupProfileOfR1WithRunOfR2();
        RogueliteSession s = e.Boot();
        ExpectError("holds 12 unbanked gold");
        Check(s.ResolveMismatchByForfeiting(), "explicit resolution");
        PlayerProfileData p = Persisted(e);
        AreEqual(1, p.settlements.Count, "one ledger entry");
        AreEqual(SettlementOutcome.Abandoned, p.settlements[0].outcome, "recorded as Abandoned");
        AreEqual(R1, p.settlements[0].runId, "for the profile's expedition");
        AreEqual(12, p.settlements[0].gold, "with the exact gold forfeited");
        AreEqual(0, p.bankedGold, "never banked");
        AreEqual(15, p.totalXp, "XP is kept");
        AreEqual(0, p.expedition.events.Count, "ledger closed");
        Check(NoticeContains(e, "Forfeited 12 unbanked gold"), "the player is told the exact amount");
        Check(s.InRun && s.ActiveRun.runId == R2 && !s.RunFault && !s.ExpeditionMismatch, "the saved expedition continues");
        Check(!s.ResolveMismatchByForfeiting(), "a second call does nothing");
        AreEqual(1, Persisted(e).settlements.Count, "still one entry");

        Check(Grant(s, "E:2:0", 30, 15) == RewardOutcome.Granted, "rewards work for the continuing expedition");
        Unlock(s);
        Check(s.Extract() == SettleResult.Settled, "and so does extraction");
        AreEqual(30, Persisted(e).bankedGold, "only the saved expedition's gold is banked");
        AreEqual(2, Persisted(e).settlements.Count, "Abandoned(R1) + Extracted(R2)");

        RogueliteSession s2 = e.Boot();
        Check(!s2.ExpeditionMismatch && !s2.InRun, "restart after reconciliation");
        AreEqual(30, s2.Profile.bankedGold, "gold unchanged by the restart");
        AreEqual(2, s2.Profile.settlements.Count, "no repeated forfeit or settlement");
        Check(Grant(s2, "E:3:0", 12, 15) == RewardOutcome.Ignored, "the abandoned expedition can never earn again");
    }

    private static void R4_MismatchAfterProfileBackupRecoveryPreservesEveryFile()
    {
        Env e = new Env();
        RogueliteSession s = StartRun(e, R1);
        Grant(s, "E:3:0", 12, 15);                                   // generation 2 (becomes the backup)
        Grant(s, "C:3:0", 50, 20);                                   // generation 3 (primary)
        e.fs.PutBytes(e.p.RunPath, ValidRunBytes(R2));
        e.fs.Truncate(e.p.ProfilePath, e.fs.ReadAllBytes(e.p.ProfilePath).Length / 2);     // the primary profile is damaged
        Dictionary<string, byte[]> before = e.fs.Snapshot();
        int opsBefore = e.fs.OpCount;
        RogueliteSession s2 = e.Boot();
        ExpectError("holds 12 unbanked gold");
        Check(s2.ExpeditionMismatch && !s2.ProfileFault && !s2.InRun, "the backup profile is usable in memory, and the mismatch blocks the run");
        AreEqual(12, s2.MismatchGold, "the figures come from the backup profile (only the first reward)");
        AreEqual(15, s2.Profile.totalXp, "the in-memory profile is the backup's");
        Check(NoticeContains(e, "being used from its backup"), "the deferred recovery is announced");
        Check(InMemorySaveFileSystem.SameContent(before, e.fs.Snapshot()), "EVERY file is byte-identical: the damaged primary was NOT replaced or quarantined; backup and run file untouched");
        AreEqual(opsBefore, e.fs.OpCount, "zero storage operations were performed");
        Check(!HasQuarantineFor(e, "profile.json"), "no quarantine copy yet");
        Check(e.p.EvaluateProfile(e.p.ProfilePath).state != FileState.Valid, "the primary is still damaged on disk");

        // Only the explicit resolution repairs the profile (its first commit quarantines the damaged file and keeps the backup).
        Check(s2.ResolveMismatchByForfeiting(), "explicit resolution");
        Check(e.p.EvaluateProfile(e.p.ProfilePath).state == FileState.Valid, "the primary is valid again");
        Check(HasQuarantineFor(e, "profile.json"), "the damaged profile is preserved at that moment");
        Check(e.p.EvaluateProfile(e.p.ProfileBakPath).state == FileState.Valid, "the backup is still valid");
        PlayerProfileData p = Persisted(e);
        AreEqual(1, p.settlements.Count, "one Abandoned entry");
        AreEqual(12, p.settlements[0].gold, "the exact gold");
        Check(s2.InRun && s2.ActiveRun.runId == R2, "the saved expedition continues");
    }

    private static void R5_MismatchAfterRunBackupRecoveryMakesNoRepairWrite()
    {
        Env e = new Env();
        RogueliteSession s = StartRun(e, R1);
        Grant(s, "E:3:0", 12, 15);
        e.fs.PutBytes(e.p.RunBakPath, ValidRunBytes(R2));            // a valid run backup, but of ANOTHER expedition
        e.fs.Truncate(e.p.RunPath, 30);                              // the primary run file is damaged
        Dictionary<string, byte[]> before = e.fs.Snapshot();
        RogueliteSession s2 = e.Boot();
        ExpectError("holds 12 unbanked gold");
        Check(s2.ExpeditionMismatch && !s2.InRun, "the backup would have been recovered, but it does not belong to the profile");
        Check(InMemorySaveFileSystem.SameContent(before, e.fs.Snapshot()), "NO repair write: nothing quarantined, replaced or rotated");
        Check(!HasQuarantineFor(e, "active-run.json"), "no quarantine copy was made");
        AreEqual(0, Persisted(e).settlements.Count, "nothing forfeited");
    }

    private static void R6_MismatchWithALegacyRunFileDoesNotConvertOrCredit()
    {
        Env e = new Env();
        RogueliteSession s = StartRun(e, R1);
        Grant(s, "E:3:0", 12, 15);
        e.fs.PutText(e.p.RunPath, LegacyRun(R2, 60, 20));            // an M1-format run file of another expedition
        Dictionary<string, byte[]> before = e.fs.Snapshot();
        RogueliteSession s2 = e.Boot();
        ExpectError("holds 12 unbanked gold");
        Check(s2.ExpeditionMismatch && !s2.InRun, "blocked");
        Check(InMemorySaveFileSystem.SameContent(before, e.fs.Snapshot()), "the legacy file was neither converted nor archived");
        AreEqual(15, Persisted(e).totalXp, "the legacy run's 20 XP was NOT credited");
        AreEqual(0, Persisted(e).settlements.Count, "nothing forfeited");
    }

    private static void R7_ResolutionCrashSweepAndRestartNeverRepeatSettlement()
    {
        int covered = SweepCrashPoints(SetupProfileOfR1WithRunOfR2,
            delegate (Env e) { errorLog.Clear(); e.session.ResolveMismatchByForfeiting(); },
            delegate (Env e)
            {
                RogueliteSession s = e.Boot();
                errorLog.Clear();                                    // a still-unresolved mismatch logs its expected error on every start
                if (s.ExpeditionMismatch) Check(s.ResolveMismatchByForfeiting(), "resolving after the interruption");
                Check(s.InRun && s.ActiveRun.runId == R2 && !s.RunFault, "the saved expedition continues");
                PlayerProfileData p = Persisted(e);
                AreEqual(1, p.settlements.Count, "exactly one Abandoned entry, never two");
                AreEqual(SettlementOutcome.Abandoned, p.settlements[0].outcome, "Abandoned");
                AreEqual(12, p.settlements[0].gold, "the exact gold");
                AreEqual(0, p.bankedGold, "nothing banked");
                AreEqual(15, p.totalXp, "XP kept");
                RogueliteSession again = e.Boot();
                Check(!again.ExpeditionMismatch && again.InRun && again.ActiveRun.runId == R2, "restart after reconciliation");
                AreEqual(1, Persisted(e).settlements.Count, "a restart never repeats the forfeit");
            });
        Check(covered >= 4, "expected at least 4 crash points in the resolution commit, covered " + covered);
    }

    private static void R8_DefenseInDepthGuardsRefuseAForeignLedger()
    {
        Env e = new Env();
        RogueliteSession s = StartRun(e, R1);
        Unlock(s);
        // Simulate the profile's ledger changing underneath a live session (startup normally prevents this state).
        PlayerProfileData foreign = RogueliteSettlement.Clone(s.Profile);
        string error;
        RogueliteSettlement.ApplyGrant(foreign, R2, "E:1:0", 40, 5, out error);
        s.Profile.expedition = foreign.expedition;
        Dictionary<string, byte[]> before = e.fs.Snapshot();
        Check(s.GrantReward("E:3:0", 12, 15) == RewardOutcome.Ignored, "a reward is refused instead of silently abandoning the other ledger");
        ExpectError("Refused");
        Check(s.Extract() == SettleResult.NotInRun, "extraction is refused");
        ExpectError("Refused");
        Check(s.Die() == SettleResult.NotInRun, "death settlement is refused");
        ExpectError("Refused");
        Check(InMemorySaveFileSystem.SameContent(before, e.fs.Snapshot()), "nothing was written");
        AreEqual(0, Persisted(e).settlements.Count, "nothing was abandoned or settled");
    }

    // ===================================================================== I. nothing may change before reconciliation has decided (P1-P5)
    // Every blocked case asserts: all files byte-identical, AND the in-memory file system recorded zero storage operations
    // (OpCount counts every write, move, replace, copy and delete).
    private static void P1_MismatchWithLegacyTransactionPreservesTheTransaction()
    {
        Env e = SetupProfileOfR1WithRunOfR2();
        e.fs.PutText(e.p.TransactionPath, LegacyTx("T9", R3, 10, 5, false));
        byte[] txBytes = e.fs.ReadAllBytes(e.p.TransactionPath);
        Dictionary<string, byte[]> before = e.fs.Snapshot();
        int opsBefore = e.fs.OpCount;
        RogueliteSession s = e.Boot();
        ExpectError("holds 12 unbanked gold");
        Check(s.ExpeditionMismatch && !s.InRun, "loading is blocked");
        Check(Exists(e, e.p.TransactionPath) && SaveMigration.SameBytes(txBytes, e.fs.ReadAllBytes(e.p.TransactionPath)), "the legacy transaction is byte-for-byte unchanged and NOT retired");
        Check(InMemorySaveFileSystem.SameContent(before, e.fs.Snapshot()), "profile, backup, active-run and transaction files are all byte-identical");
        AreEqual(opsBefore, e.fs.OpCount, "zero storage operations");
        Check(!HasPathContaining(e, "legacy-m1") && !HasPathContaining(e, "corrupt"), "nothing archived, nothing quarantined");
        RogueliteSession s2 = e.Boot();
        ExpectError("holds 12 unbanked gold");
        Check(s2.ExpeditionMismatch && InMemorySaveFileSystem.SameContent(before, e.fs.Snapshot()), "a restart changes nothing either");
    }

    private static void P2_MismatchWithASettledStaleRunMakesNoCleanup()
    {
        Env e = new Env();
        RogueliteSession s0 = StartRun(e, R3);
        Grant(s0, "E:1:0", 5, 5);
        Unlock(s0);
        byte[] staleSettled = e.fs.ReadAllBytes(e.p.RunPath);        // the run file of expedition R3
        Check(s0.Extract() == SettleResult.Settled, "R3 is settled (it is in the ledger)");
        RogueliteSession s1 = e.Boot();
        Check(s1.StartNewRun("LostKingdom", 7, 9, R1), "a new expedition R1");
        Grant(s1, "E:3:0", 12, 15);                                  // the profile's reward ledger now belongs to R1
        e.fs.PutBytes(e.p.RunPath, staleSettled);                    // a stale run file of the SETTLED expedition: a cleanup candidate
        e.fs.PutBytes(e.p.RunBakPath, ValidRunBytes(R2));            // a valid run file of ANOTHER expedition: the mismatch
        Dictionary<string, byte[]> before = e.fs.Snapshot();
        int opsBefore = e.fs.OpCount;
        RogueliteSession s = e.Boot();
        ExpectError("holds 12 unbanked gold");
        Check(s.ExpeditionMismatch && !s.InRun, "loading is blocked");
        Check(Exists(e, e.p.RunPath) && SaveMigration.SameBytes(staleSettled, e.fs.ReadAllBytes(e.p.RunPath)), "NO settled-run cleanup: the stale file is still there, byte-identical");
        Check(InMemorySaveFileSystem.SameContent(before, e.fs.Snapshot()), "every relevant file is byte-identical");
        AreEqual(opsBefore, e.fs.OpCount, "zero storage operations");

        // after the explicit resolution reconciliation has succeeded, so the cleanup now happens
        Check(s.ResolveMismatchByForfeiting(), "explicit resolution");
        Check(s.InRun && s.ActiveRun.runId == R2, "the saved expedition continues");
        Check(!SaveMigration.SameBytes(staleSettled, e.fs.ReadAllBytes(e.p.RunPath)), "the settled stale run file was cleaned up");
        AreEqual(R2, PersistedRun(e).runId, "the primary run file is now the continuing expedition");
        AreEqual(2, Persisted(e).settlements.Count, "Extracted(R3) + Abandoned(R1), nothing repeated");
    }

    private static void P3_SuccessfulReconciliationRetiresTheLegacyTransactionOnce()
    {
        Env e = new Env();
        RogueliteSession s = StartRun(e, R1);
        Grant(s, "E:3:0", 12, 15);
        e.fs.PutText(e.p.TransactionPath, LegacyTx("T9", R3, 10, 5, true));
        byte[] txBytes = e.fs.ReadAllBytes(e.p.TransactionPath);
        RogueliteSession s1 = e.Boot();
        Check(!s1.ExpeditionMismatch && s1.InRun && s1.ActiveRun.runId == R1, "matching ids continue normally");
        Check(!Exists(e, e.p.TransactionPath), "the legacy transaction was retired (removed from the live folder)");
        Check(ArchiveHasBytes(e, txBytes), "and archived byte-for-byte");
        AreEqual(15, s1.Profile.totalXp, "nothing was credited by retiring it");
        AreEqual(12, s1.ActiveRun.temporaryGold, "unbanked gold unchanged");
        Dictionary<string, byte[]> afterFirst = e.fs.Snapshot();
        int opsAfterFirst = e.fs.OpCount;
        e.Boot();
        e.Boot();
        Check(InMemorySaveFileSystem.SameContent(afterFirst, e.fs.Snapshot()), "restart: the retirement is not repeated");
        AreEqual(opsAfterFirst, e.fs.OpCount, "later starts perform no storage operations");
    }

    private static void P4_SettledRunCleanupAfterSuccessfulReconciliation()
    {
        Env e = new Env();
        RogueliteSession s = StartRun(e, R1);
        Grant(s, "E:3:0", 12, 15);
        Unlock(s);                                                   // two checkpoints: primary AND .bak exist
        byte[] stale = e.fs.ReadAllBytes(e.p.RunPath);
        Check(Exists(e, e.p.RunBakPath), "precondition: a run backup exists");
        Check(s.Extract() == SettleResult.Settled, "settled");
        e.fs.PutBytes(e.p.RunPath, stale);                           // crash leftovers of the settled run
        e.fs.PutBytes(e.p.RunBakPath, stale);
        RogueliteSession s1 = e.Boot();
        Check(!s1.InRun && !s1.ExpeditionMismatch && !s1.RunFault, "no mismatch, and the settled run does not resume");
        Check(!Exists(e, e.p.RunPath) && !Exists(e, e.p.RunBakPath), "both settled leftovers were cleaned up");
        AreEqual(12, Persisted(e).bankedGold, "gold banked once");
        AreEqual(1, Persisted(e).settlements.Count, "one settlement");
        Dictionary<string, byte[]> afterFirst = e.fs.Snapshot();
        int opsAfterFirst = e.fs.OpCount;
        RogueliteSession s2 = e.Boot();
        e.Boot();
        Check(InMemorySaveFileSystem.SameContent(afterFirst, e.fs.Snapshot()), "restart: no repeated cleanup side effects");
        AreEqual(opsAfterFirst, e.fs.OpCount, "no storage operations on later starts");
        AreEqual(12, s2.Profile.bankedGold, "no duplicate gold");
        AreEqual(1, s2.Profile.settlements.Count, "no duplicate settlement");
    }

    private static void P5_BackupRecoveryFollowedByMismatchPreservesEverythingUntilResolution()
    {
        Env e = SetupThreeGenerations();                             // primary = gen 3 (R1: E + C), .bak = gen 2 (R1: E)
        e.fs.PutBytes(e.p.RunPath, ValidRunBytes(R2));               // an active run with a DIFFERENT id
        e.fs.PutText(e.p.TransactionPath, LegacyTx("T9", R3, 10, 5, false));
        e.fs.Truncate(e.p.ProfilePath, e.fs.ReadAllBytes(e.p.ProfilePath).Length / 2);    // corrupt primary profile
        byte[] corruptPrimary = e.fs.ReadAllBytes(e.p.ProfilePath);
        byte[] validBackup = e.fs.ReadAllBytes(e.p.ProfileBakPath);
        byte[] runBytes = e.fs.ReadAllBytes(e.p.RunPath);
        byte[] txBytes = e.fs.ReadAllBytes(e.p.TransactionPath);
        Dictionary<string, byte[]> before = e.fs.Snapshot();
        int opsBefore = e.fs.OpCount;
        RogueliteSession s = e.Boot();
        ExpectError("holds 12 unbanked gold");
        Check(s.ExpeditionMismatch && !s.ProfileFault && !s.InRun, "the mismatch is detected on the backup profile");
        AreEqual(12, s.MismatchGold, "exact gold at stake");
        Check(SaveMigration.SameBytes(corruptPrimary, e.fs.ReadAllBytes(e.p.ProfilePath)), "the corrupt primary profile is byte-identical (not replaced, not quarantined)");
        Check(SaveMigration.SameBytes(validBackup, e.fs.ReadAllBytes(e.p.ProfileBakPath)), "the valid backup is byte-identical");
        Check(SaveMigration.SameBytes(runBytes, e.fs.ReadAllBytes(e.p.RunPath)), "the active run is byte-identical");
        Check(SaveMigration.SameBytes(txBytes, e.fs.ReadAllBytes(e.p.TransactionPath)), "the legacy transaction is byte-identical and not retired");
        Check(InMemorySaveFileSystem.SameContent(before, e.fs.Snapshot()), "the whole folder is unchanged");
        AreEqual(opsBefore, e.fs.OpCount, "zero storage operations");
        Check(!HasPathContaining(e, "corrupt") && !HasPathContaining(e, "legacy-m1"), "no quarantine folder, no legacy archive");

        // Only the explicit resolution may repair the profile and retire the transaction.
        Check(s.ResolveMismatchByForfeiting(), "explicit resolution");
        Check(e.p.EvaluateProfile(e.p.ProfilePath).state == FileState.Valid, "the profile is repaired");
        Check(HasQuarantineFor(e, "profile.json"), "the damaged primary is preserved in corrupt/");
        Check(e.p.EvaluateProfile(e.p.ProfileBakPath).state == FileState.Valid, "the backup is still valid");
        Check(!Exists(e, e.p.TransactionPath) && ArchiveHasBytes(e, txBytes), "cleanup happens after reconciliation: the transaction is archived and retired");
        Check(s.InRun && s.ActiveRun.runId == R2, "the saved expedition continues");
    }

    // ===================================================================== G. validation, level math, ledger growth, stable ids
    private static void V1_LevelMath()
    {
        int level, into;
        int[][] cases = new int[][] { new int[] { 0, 1, 0 }, new int[] { 99, 1, 99 }, new int[] { 100, 2, 0 }, new int[] { 299, 2, 199 }, new int[] { 300, 3, 0 }, new int[] { 340, 3, 40 }, new int[] { 600, 4, 0 } };
        for (int i = 0; i < cases.Length; i++)
        {
            RogueliteSettlement.ComputeLevel(cases[i][0], out level, out into);
            AreEqual(cases[i][1], level, "level for " + cases[i][0]);
            AreEqual(cases[i][2], into, "progress for " + cases[i][0]);
        }
        AreEqual(340, RogueliteSettlement.TotalXpFromLevelAndProgress(3, 40), "legacy conversion");
        for (int lvl = 1; lvl <= 40; lvl++)
        {
            for (int prog = 0; prog < lvl * 100; prog += 37)
            {
                int total = RogueliteSettlement.TotalXpFromLevelAndProgress(lvl, prog);
                RogueliteSettlement.ComputeLevel(total, out level, out into);
                Check(level == lvl && into == prog, "round trip level " + lvl + " progress " + prog);
            }
        }
    }

    private static void V2_ValidationRejectsBadData()
    {
        Env e = new Env();
        e.Boot();
        Dictionary<string, byte[]> before = e.fs.Snapshot();
        PlayerProfileData bad = new PlayerProfileData();
        bad.bankedGold = -5;
        string why;
        Check(!SaveValidator.ValidateProfile(bad, out why), "negative gold is invalid");
        bool refused = false;
        try { e.store.CommitProfile(bad); } catch (SaveCommitException) { refused = true; }
        Check(refused, "the store refuses to write it");
        RunStateData run = new RunStateData();
        run.runId = "not-a-run-id"; run.biome = "LostKingdom"; run.roomsTotal = 7;
        Check(!SaveValidator.ValidateRun(run, out why), "malformed run id is invalid");
        run.runId = R1; run.roomsTotal = 3;
        Check(!SaveValidator.ValidateRun(run, out why), "roomsTotal out of range is invalid");
        Check(InMemorySaveFileSystem.SameContent(before, e.fs.Snapshot()), "nothing was written");
        Check(!RogueliteSettlement.IsValidRunId("zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz"), "non-hex run id");
        Check(RogueliteSettlement.IsValidRunId(Guid.NewGuid().ToString("N")), "a real Guid 'N' id is valid");
    }

    private static void V3_StoreWithoutSafeLoadCannotWrite()
    {
        Env e = new Env();
        RogueliteSaveStore raw = new RogueliteSaveStore(e.fs, Root);     // LoadProfile was never called
        bool refused = false;
        try { raw.CommitProfile(new PlayerProfileData()); } catch (SaveCommitException) { refused = true; }
        Check(refused, "a store that has not loaded safely must refuse to write");
        Check(e.fs.Paths().Count == 0, "nothing created");
    }

    private static void V4_LedgerIsBounded()
    {
        Env e = new Env();
        RogueliteSession s = e.Boot();
        string first = 1.ToString("x32");
        string last = null;
        for (int i = 1; i <= 70; i++)
        {
            last = i.ToString("x32");
            Check(s.StartNewRun("LostKingdom", 7, i, last), "start " + i);
            s.GrantReward("E:1:0", 1, 1);
            Unlock(s);
            Check(s.Extract() == SettleResult.Settled, "extract " + i);
        }
        PlayerProfileData p = Persisted(e);
        AreEqual(64, p.settlements.Count, "retention window");
        Check(!RogueliteSettlement.IsSettled(p, first), "the oldest entry was pruned");
        Check(RogueliteSettlement.IsSettled(p, last), "the newest entry is kept");
        AreEqual(70, p.stats.runsExtracted, "lifetime counters are not pruned");
        AreEqual(70, p.bankedGold, "gold from all 70 runs");
    }

    private static void V5_RewardEventCapIsEnforced()
    {
        Env e = new Env();
        RogueliteSession s = StartRun(e, R1);
        for (int i = 0; i < RogueliteSettlement.MaxEventsPerRun; i++) Check(s.GrantReward("E:" + i + ":0", 0, 1) == RewardOutcome.Granted, "event " + i);
        Check(s.GrantReward("E:999:0", 0, 1) == RewardOutcome.Ignored, "event beyond the cap is refused");
        ExpectError("rejected");
        AreEqual(RogueliteSettlement.MaxEventsPerRun, Persisted(e).totalXp, "no XP for the refused event");
    }

    private static void I1_RewardIdsAreStableAcrossRepeatedGeneration()
    {
        int[] seeds = new int[] { 0, 1, 42, -7, 123456789, int.MinValue, int.MaxValue };
        int[] roomCounts = new int[] { 5, 7, 12 };
        List<string> signatures = new List<string>();
        for (int si = 0; si < seeds.Length; si++)
        {
            for (int ri = 0; ri < roomCounts.Length; ri++)
            {
                List<string> a = RogueliteWorldBuilder.PlanRewardSourceIds(seeds[si], roomCounts[ri]);
                List<string> b = RogueliteWorldBuilder.PlanRewardSourceIds(seeds[si], roomCounts[ri]);
                List<string> c = RogueliteWorldBuilder.PlanRewardSourceIds(seeds[si], roomCounts[ri]);
                Check(a.Count == b.Count && b.Count == c.Count, "same count for seed " + seeds[si]);
                HashSet<string> unique = new HashSet<string>();
                for (int i = 0; i < a.Count; i++)
                {
                    Check(a[i] == b[i] && b[i] == c[i], "same id #" + i + " for seed " + seeds[si] + " rooms " + roomCounts[ri]);
                    Check(unique.Add(a[i]), "ids are unique: " + a[i]);
                    Check(RogueliteSettlement.IsValidEventId(a[i]), "id is well-formed: " + a[i]);
                    string[] parts = a[i].Split(':');
                    Check(parts.Length == 3 && (parts[0] == "E" || parts[0] == "C"), "id shape E|C:room:n -> " + a[i]);
                    int room = int.Parse(parts[1]);
                    Check(room >= 1 && room <= roomCounts[ri] - 1, "no rewards in the start room; room in range: " + a[i]);
                    if (parts[0] == "E") Check(room <= roomCounts[ri] - 2, "no enemies in the extraction room: " + a[i]);
                }
                if (roomCounts[ri] == 7) signatures.Add(string.Join(",", a.ToArray()));
            }
        }
        HashSet<string> distinct = new HashSet<string>(signatures);
        Check(distinct.Count > 1, "different seeds give different reward layouts (variation)");
    }

    private static void I2_PlanningDoesNotDisturbTheGlobalRandomState()
    {
        UnityEngine.Random.InitState(2024);
        UnityEngine.Random.State saved = UnityEngine.Random.state;
        RogueliteWorldBuilder.PlanRewardSourceIds(42, 7);
        float afterPlan = UnityEngine.Random.value;
        UnityEngine.Random.state = saved;
        float expected = UnityEngine.Random.value;
        Check(afterPlan == expected, "planning restored UnityEngine.Random exactly (chest rolls and other systems are unaffected)");
    }

    // ===================================================================== runner
    private static List<KeyValuePair<string, Action>> BuildTests()
    {
        List<KeyValuePair<string, Action>> t = new List<KeyValuePair<string, Action>>();
        Action<string, Action> add = delegate (string name, Action test) { t.Add(new KeyValuePair<string, Action>(name, test)); };
        add("T01 first-time profile creation", T01_FirstProfileCreation);
        add("T02 normal save and reload (persisted values)", T02_SaveAndReloadRoundTrip);
        add("T03 XP awarded and retained after death", T03_XpRetainedAfterDeath);
        add("T04 XP not duplicated after resume", T04_NoXpDuplicationAfterResume);
        add("T05 extraction credits gold exactly once", T05_ExtractionCreditsOnce);
        add("T06 repeated extraction + stale settled run file never pays or resumes", T06_RepeatedExtractionAndStaleRunFile);
        add("T07 crash immediately before settlement", T07_CrashBeforeSettlement);
        add("T08 crash during settlement (atomic replace)", T08_CrashDuringSettlement);
        add("T09 crash immediately after settlement", T09_CrashAfterSettlement);
        add("T09b extraction: crash sweep (every storage step, clean + half-written)", T09b_ExtractionCrashSweep);
        add("T10 death processed repeatedly", T10_RepeatedDeathProcessing);
        add("T10b death: crash sweep", T10b_DeathCrashSweep);
        add("T11 corrupt primary + valid backup", F1_CorruptPrimaryRecoversFromBackupAndKeepsEvidence);
        add("T12 both primary and backup corrupt (fail-safe, nothing written)", F2_BothCorruptFailsSafely);
        add("T13 unsupported future schema version", F3_UnsupportedFutureVersionIsPreservedAndNotDowngraded);
        add("T14 missing active-run save -> explicit Abandoned", F4_GenuinelyMissingRunIsForfeitedExplicitly);
        add("T14b missing run with no rewards changes nothing", F5_MissingRunWithoutRewardsChangesNothing);
        add("T15 interrupted temporary-file writes", F8_InterruptedTemporaryWritesAreIgnored);
        add("T16 repeated restart and resume", F9_RepeatedRestartsAreStable);
        add("X1 crash after XP credit, before run checkpoint, re-kill (enemy)", X1_CrashAfterXpCreditBeforeRunCheckpoint_Enemy);
        add("X2 crash after credit, re-open regenerated chest", X2_CrashAfterCreditBeforeRunCheckpoint_Chest);
        add("X3 replay every kill/chest after every crash point", X3_ReplayAfterEveryCrashPoint);
        add("X4 crash before/after the reward commit grants exactly once", X4_CrashBeforeCommitGrantsExactlyOnce);
        add("X5 stable reward ids drive the economy across a resume", X5_StableIdsDriveTheEconomy);
        add("X6 rewards without a stable id are refused", X6_RewardsWithoutStableIdAreRefused);
        add("X7 failed reward commit is not reported as granted", X7_FailedRewardCommitIsNotGranted);
        add("X8 failed extraction keeps the run intact, retry banks once", X8_FailedExtractionKeepsTheRunIntact);
        add("X9 failed death save is retried until committed", X9_FailedDeathIsRetriedUntilSaved);
        add("X10 failed expedition start does not start, retry works", X10_FailedRunStartDoesNotStartAndCanBeRetried);
        add("X11 enemy defeat: failed write keeps the enemy, retry after restore pays exactly once", X11_FailedWriteKeepsTheEnemyAndTheRetryPaysExactlyOnce);
        add("X12 enemy defeat: Ignored outcome never silently destroys the reward source", X12_IgnoredOutcomeNeverSilentlyDestroysTheRewardSource);
        add("X13 enemy defeat: Granted and Duplicate both finish the enemy", X13_GrantedAndDuplicateBothFinishTheEnemy);
        add("X14 chest: Granted and Duplicate open it; the roll is stored once", X14_ChestGrantedAndDuplicateOpenIt);
        add("X15 chest: failed write keeps it closed; retry after restore pays once with the same roll", X15_ChestFailedWriteKeepsItClosedAndRetryPaysOnceWithTheSameRoll);
        add("X16 chest: Ignored outcome keeps it closed with a diagnostic", X16_ChestIgnoredOutcomeKeepsItClosedWithADiagnostic);
        add("X17 chest: missing game manager keeps it closed; a later retry pays once", X17_ChestWithoutAGameManagerStaysClosedAndLaterRetryPaysOnce);
        add("L1 existing Lost Cache preserved, not replaced", L1_ExistingCacheIsPreservedAndNotReplaced);
        add("L2 no cache without gold; repeated death changes nothing", L2_NoCacheWhenNothingToKeepAndRepeatDeathChangesNothing);
        add("L3 cache persists; debug claim is atomic", L3_CachePersistsAndDebugClaimIsAtomic);
        add("F1 unreadable run save blocks new expeditions, never forfeited", F6_UnreadableRunSaveBlocksNewExpeditionsAndIsNeverForfeited);
        add("F2 corrupt run primary recovers from run backup", F7_CorruptRunPrimaryRecoversFromRunBackup);
        add("F3 interrupted first save: promoted or preserved", F10_InterruptedFirstSaveIsRecoveredOrPreserved);
        add("M1 migration: profile only", M1_ProfileOnly);
        add("M2 migration: profile + active run", M2_ProfilePlusActiveRun);
        add("M3 migration: profile + pending transaction (uncredited)", M3_ProfilePlusPendingTransaction_Uncredited);
        add("M3b migration: pending transaction already credited", M3b_PendingTransactionAlreadyCredited);
        add("M3c migration: pending transaction marked applied", M3c_PendingTransactionMarkedApplied);
        add("M4 migration: interrupted at every storage step + repeated attempts", M4_InterruptedMigrationConvergesAtEveryStep);
        add("M5 migration: legacy cache maps to a real cache", M5_LegacyCacheMapsToARealCache);
        add("M6 unrecognised JSON is not mistaken for empty defaults", M6_UnrecognisedFileIsNotMistakenForEmptyDefaults);
        add("M7 damaged legacy primary uses legacy backup", M7_DamagedLegacyPrimaryUsesLegacyBackup);
        add("R1 mismatch rule: matching / different / empty / settled ids", R1_MismatchRuleMatchingAndDifferentIds);
        add("R2 profile/run id mismatch blocks continuation and preserves every file", R2_MismatchBlocksContinuationAndPreservesEveryFile);
        add("R3 explicit resolution forfeits the exact gold once, records it, never repeats", R3_ExplicitResolutionForfeitsTheExactGoldOnceAndNeverRepeats);
        add("R4 mismatch after profile backup recovery: nothing is repaired until explicit resolution", R4_MismatchAfterProfileBackupRecoveryPreservesEveryFile);
        add("R5 mismatch after run backup recovery makes no repair write", R5_MismatchAfterRunBackupRecoveryMakesNoRepairWrite);
        add("R6 mismatch with a legacy run file: no conversion, no credit", R6_MismatchWithALegacyRunFileDoesNotConvertOrCredit);
        add("R7 resolution crash sweep: restart never repeats or duplicates settlement", R7_ResolutionCrashSweepAndRestartNeverRepeatSettlement);
        add("R8 defense in depth: guards refuse a foreign ledger at reward and settlement", R8_DefenseInDepthGuardsRefuseAForeignLedger);
        add("P1 mismatch + legacy transaction: transaction and all files byte-identical, zero storage operations", P1_MismatchWithLegacyTransactionPreservesTheTransaction);
        add("P2 mismatch + settled stale run: no cleanup before resolution, cleanup after", P2_MismatchWithASettledStaleRunMakesNoCleanup);
        add("P3 successful reconciliation retires the legacy transaction once, not repeated on restart", P3_SuccessfulReconciliationRetiresTheLegacyTransactionOnce);
        add("P4 settled-run cleanup after successful reconciliation, no repeated side effects", P4_SettledRunCleanupAfterSuccessfulReconciliation);
        add("P5 backup recovery then mismatch: every file preserved until explicit resolution", P5_BackupRecoveryFollowedByMismatchPreservesEverythingUntilResolution);
        add("V1 level math derived from lifetime XP", V1_LevelMath);
        add("V2 validation rejects bad data and the store refuses to write it", V2_ValidationRejectsBadData);
        add("V3 a store that has not loaded safely cannot write", V3_StoreWithoutSafeLoadCannotWrite);
        add("V4 settlement ledger is bounded (64) while counters are lifetime", V4_LedgerIsBounded);
        add("V5 reward-event cap enforced", V5_RewardEventCapIsEnforced);
        add("I1 reward ids stable across repeated generation of the same seed", I1_RewardIdsAreStableAcrossRepeatedGeneration);
        add("I2 planning does not disturb the global Random state", I2_PlanningDoesNotDisturbTheGlobalRandomState);
        return t;
    }

    private static void OnLog(string condition, string stackTrace, LogType type)
    {
        if ((type == LogType.Error || type == LogType.Exception || type == LogType.Assert) && condition.Contains("[Roguelite]")) errorLog.Add(condition);
        else if (type == LogType.Warning && condition.Contains("[Roguelite]")) warnLog.Add(condition);
    }

    private class Summary
    {
        public int passed;
        public int failed;
        public List<string> lines = new List<string>();
    }

    private static Summary RunAll()
    {
        Summary sum = new Summary();
        List<KeyValuePair<string, Action>> tests = BuildTests();
        Application.logMessageReceived += OnLog;
        try
        {
            for (int i = 0; i < tests.Count; i++)
            {
                errorLog.Clear();
                warnLog.Clear();
                try
                {
                    tests[i].Value();
                    if (errorLog.Count > 0) throw new TestFailure("unexpected [Roguelite] error log: " + errorLog[0]);
                    sum.passed++;
                    sum.lines.Add("PASS  " + tests[i].Key);
                }
                catch (Exception ex)
                {
                    sum.failed++;
                    sum.lines.Add("FAIL  " + tests[i].Key + "  ->  " + ex.GetType().Name + ": " + ex.Message);
                }
            }
        }
        finally
        {
            Application.logMessageReceived -= OnLog;
        }
        return sum;
    }

    private static string WriteReport(Summary sum)
    {
        string dir = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "TestResults");
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "m2-save-tests.txt");
        StringBuilder sb = new StringBuilder();
        sb.AppendLine("AI Quest Generator - M2 save tests");
        sb.AppendLine("Unity " + Application.unityVersion + "   " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        sb.AppendLine("Passed: " + sum.passed + "   Failed: " + sum.failed + "   Total: " + (sum.passed + sum.failed));
        sb.AppendLine();
        for (int i = 0; i < sum.lines.Count; i++) sb.AppendLine(sum.lines[i]);
        File.WriteAllText(path, sb.ToString());
        return path;
    }

    [MenuItem("AI Quest Generator/Run M2 Save Tests")]
    public static void RunFromMenu()
    {
        if (EditorApplication.isPlaying)
        {
            EditorUtility.DisplayDialog("M2 save tests", "Stop Play mode first. The tests use the Editor (edit mode) and create temporary scene objects.", "OK");
            return;
        }
        Summary sum = RunAll();
        string path = WriteReport(sum);
        for (int i = 0; i < sum.lines.Count; i++)
        {
            if (sum.lines[i].StartsWith("FAIL", StringComparison.Ordinal)) Debug.LogError("[M2 tests] " + sum.lines[i]);
            else Debug.Log("[M2 tests] " + sum.lines[i]);
        }
        Debug.Log("[M2 tests] " + sum.passed + " passed, " + sum.failed + " failed. Report: " + path);
        EditorUtility.DisplayDialog("M2 save tests", sum.passed + " passed, " + sum.failed + " failed.\n\nReport written to:\n" + path, "OK");
    }

    /// <summary>Command line: Unity -batchmode -projectPath UnityProject -executeMethod RogueliteM2SaveTests.RunBatch -quit</summary>
    public static void RunBatch()
    {
        Summary sum = RunAll();
        string path = WriteReport(sum);
        Debug.Log("[M2 tests] " + sum.passed + " passed, " + sum.failed + " failed. Report: " + path);
        EditorApplication.Exit(sum.failed == 0 ? 0 : 1);
    }
}
#endif
