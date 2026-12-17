#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;

/// <summary>
/// P5 combat Play-mode test (editor only). SAVE SAFETY: an InMemorySaveFileSystem replaces the save store before the game
/// starts (same method as the other Play-mode tests). Drives the real game into the Proving Grounds and checks the P5 action
/// combat with the real code paths: assets and hero model, five distinct movesets, combo chains and timing, input
/// buffering, heavy/charged attacks, hit detection arcs, poise/stagger/execution, guard, timed parry (unit and live enemy),
/// guard break, riposte, perfect dodge with slow motion and counter, abilities and cooldowns, ultimate and unlock gating,
/// boss phases and stagger, enemy death without rewards in training, profile untouched, animation wiring and frame time.
/// Report: TestResults/p5-combat-test.txt
/// </summary>
public class RogueliteP5CombatTest : MonoBehaviour
{
    public const string FlagKey = "AIQG_P5CombatTest";
    private readonly List<string> lines = new List<string>();
    private readonly List<string> errors = new List<string>();
    private int passed, failed;
    private float started;
    private bool reported;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void MaybeStart()
    {
        if (!UnityEditor.SessionState.GetBool(FlagKey, false)) return;
        UnityEditor.SessionState.SetBool(FlagKey, false);
        FieldInfo field = typeof(RogueliteSaveService).GetField("store", BindingFlags.NonPublic | BindingFlags.Static);
        if (field == null) { Debug.LogError("[P5CombatTest] store field missing; aborted."); UnityEditor.EditorApplication.isPlaying = false; return; }
        field.SetValue(null, new RogueliteSaveStore(new InMemorySaveFileSystem(), "mem/AIQuestGenerator"));
        Application.runInBackground = true;
        RogueliteBootstrap.SkipMainMenu = false;
        RogueliteGameManager.UseDesignedLevels = true;
        var go = new GameObject("__P5CombatTest");
        DontDestroyOnLoad(go);
        go.AddComponent<RogueliteP5CombatTest>();
        if (FindObjectOfType<RogueliteBootstrap>() == null) go.AddComponent<RogueliteBootstrap>();
    }

    private void OnEnable() { Application.logMessageReceived += OnLog; }
    private void OnDisable() { Application.logMessageReceived -= OnLog; }
    private void OnLog(string m, string s, LogType t) { if (t == LogType.Exception || t == LogType.Error || t == LogType.Assert) errors.Add(t + ": " + m); }

    private void Check(string id, bool ok, string detail)
    {
        if (ok) passed++; else failed++;
        string line = (ok ? "PASS  " : "FAIL  ") + id + "  " + detail;
        lines.Add(line);
        if (ok) Debug.Log("[P5CombatTest] " + line); else Debug.LogWarning("[P5CombatTest] " + line);
        WriteProgress();
    }

    private void Note(string text) { lines.Add("INFO  " + text); WriteProgress(); }

    private void WriteProgress()
    {
        if (reported) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, "AI Quest Generator - P5 combat test (Play mode, in-memory saves)\nState: RUNNING (partial report)\nPassed so far: " + passed + "   Failed so far: " + failed + "\n\n" + string.Join("\n", lines) + "\n");
        }
        catch (Exception) { }
    }

    private static string ReportPath { get { return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "TestResults", "p5-combat-test.txt")); } }
    private static RogueliteGameManager M { get { return RogueliteGameManager.Instance; } }
    private static object Call(object o, string method, params object[] args)
    {
        foreach (var mi in o.GetType().GetMethods(BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance))
            if (mi.Name == method && mi.GetParameters().Length == args.Length) return mi.Invoke(o, args);
        throw new MissingMethodException(method);
    }
    private IEnumerator Wait(float s) { float end = Time.realtimeSinceStartup + s; while (Time.realtimeSinceStartup < end) yield return null; }
    private IEnumerator WaitGame(float s) { float end = Time.time + s; float guard = Time.realtimeSinceStartup + s * 6f + 2f; while (Time.time < end && Time.realtimeSinceStartup < guard) yield return null; }

    private static void Place(ThirdPersonExplorer p, Vector3 pos, Vector3 look)
    {
        var cc = p.GetComponent<CharacterController>();
        cc.enabled = false; p.transform.position = pos; cc.enabled = true;
        Vector3 d = look - pos; d.y = 0;
        float yaw = d.sqrMagnitude > .001f ? Quaternion.LookRotation(d).eulerAngles.y : 0f;
        typeof(ThirdPersonExplorer).GetField("yaw", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(p, yaw);
        p.transform.rotation = Quaternion.Euler(0, yaw, 0);
    }

    private static void SetWeapon(ThirdPersonExplorer p, string weaponId)
    {
        // Test seam: the stats a weapon of this archetype would give (same item system), without changing the profile.
        var prof = new PlayerProfileData();
        PlayerStats st = RogueliteItems.ComputeStats(prof);
        PlayerStats w = RogueliteItems.StatsForWeaponBase(weaponId, st);
        typeof(ThirdPersonExplorer).GetProperty("Stats").SetValue(p, w, null);
    }

    private static void ClearEnemies() { foreach (var e in FindObjectsOfType<RogueliteEnemy>()) Destroy(e.gameObject); }

    private static RogueliteEnemy Dummy(ThirdPersonExplorer p, float ahead, EnemyArchetype type = EnemyArchetype.Grunt, int hp = 5000, bool ai = false)
    {
        Vector3 pos = p.transform.position + p.transform.forward * ahead; pos.y = 0f;
        var e = RogueliteProvingGrounds.Spawn(type, pos, false, "Test " + type);
        e.Configure(type, false, hp, type == EnemyArchetype.Boss ? 18 : 9, 2.4f, 0, 0, 0, "", "Test " + type);
        e.health = hp;
        e.enabled = ai;
        return e;
    }

    private IEnumerator Start()
    {
        started = Time.realtimeSinceStartup;
        yield return null; yield return null; yield return null;
        IEnumerator steps = Steps();
        float deadline = Time.realtimeSinceStartup + 600f;
        while (true)
        {
            object cur;
            try { if (!steps.MoveNext()) break; cur = steps.Current; }
            catch (Exception ex) { Check("ABORT exception", false, ex.GetType().Name + ": " + ex.Message + " | " + (ex.StackTrace ?? "").Split('\n')[0]); break; }
            if (Time.realtimeSinceStartup > deadline) { Check("ABORT timeout", false, "did not finish within 10 minutes real time"); break; }
            yield return cur;
        }
        Report("complete");
        Time.timeScale = 1f;
        if (!UnityEditor.SessionState.GetBool("AIQG_AutoRun", false))
            UnityEditor.EditorUtility.DisplayDialog("P5 combat test", passed + " passed, " + failed + " failed.\n\nReport: " + ReportPath, "OK");
        UnityEditor.EditorApplication.isPlaying = false;
    }

    private void OnDestroy() { if (!reported) Report("INTERRUPTED"); }

    private void Report(string state)
    {
        if (reported) return;
        reported = true;
        if (errors.Count > 0) failed++;
        string text = "AI Quest Generator - P5 combat test (Play mode, in-memory saves)\nUnity " + Application.unityVersion + "   " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
                      + "   " + (Time.realtimeSinceStartup - started).ToString("F1") + " s real\nPassed: " + passed + "   Failed: " + failed + "\nState: " + state
                      + "\nUnexpected Console errors/exceptions: " + errors.Count + "\n";
        foreach (string e in errors) text += "  " + e + "\n";
        text += "\n" + string.Join("\n", lines) + "\n";
        Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
        File.WriteAllText(ReportPath, text);
        Debug.Log("[P5CombatTest] " + passed + " passed, " + failed + " failed. " + ReportPath);
    }

    private IEnumerator Steps()
    {
        var fs = RogueliteSaveService.Store.FileSystem;
        Check("P00 saves isolated in memory", fs is InMemorySaveFileSystem && RogueliteSaveService.Store.Root.StartsWith("mem/"), fs.GetType().Name + " " + RogueliteSaveService.Store.Root);
        if (!(fs is InMemorySaveFileSystem)) yield break;
        M.StartNewGame();
        yield return Wait(1.5f);
        Check("P01 hub reached; Proving Grounds entrance present", M.Screen == GameScreen.Hub && FindObjectOfType<RogueliteGroundsEntrance>() != null, M.Screen.ToString());
        int xp0 = M.Profile.totalXp, gold0 = M.Profile.bankedGold, shards0 = M.Profile.ancientShards, settle0 = M.Profile.settlements.Count, stash0 = M.Profile.stash.Count;
        FindObjectOfType<RogueliteGroundsEntrance>().Interact();
        yield return Wait(1.5f);
        var p = ThirdPersonExplorer.Active;
        Check("P02 Proving Grounds built (training rules on, no expedition)", RogueliteProvingGrounds.Active && p != null && !M.InRun && ThirdPersonExplorer.TrainingUnlockAll && RogueliteCharacters.UseP5Enemies, RogueliteWorldBuilder.LastBuildStats);
        if (p == null) yield break;

        // ---------------------------------------------------------------- assets and hero model
        var drv = p.GetComponentInChildren<RogueliteP5Hero>();
        Check("P03 P5 assets loaded (4 characters, UAL clips, PBR weapons)", RogueliteP5Lib.Available && RogueliteP5Lib.Clips.Count >= 40 && RogueliteP5Lib.HasWeapon("p5_sword") && RogueliteP5Lib.HasWeapon("p5_shield"),
            "clips " + RogueliteP5Lib.Clips.Count + (RogueliteP5Lib.LoadError != null ? " error " + RogueliteP5Lib.LoadError : ""));
        var smr = drv != null && drv.rig != null ? drv.rig.body : null;
        Check("P04 hero is the P5 realistic warrior (multi-material PBR skinned mesh)", drv != null && smr != null && smr.sharedMaterials.Length >= 3 && smr.sharedMesh.vertexCount > 10000,
            smr != null ? smr.sharedMesh.vertexCount + " verts, " + smr.sharedMaterials.Length + " materials, shader " + smr.sharedMaterials[0].shader.name : "missing");
        Transform hand = drv != null ? drv.rig.Bone("hand_r") : null;
        Check("P05 sword and shield attached to the hand bones", hand != null && hand.Find("WeaponP5_p5_sword") != null && drv.rig.Bone("hand_l").Find("WeaponP5_p5_shield") != null, hand != null ? hand.childCount + " children on hand_r" : "no hand_r");

        // ---------------------------------------------------------------- movesets
        var ids = new[] { "longsword", "daggers", "spear", "greataxe", "warhammer" };
        var lens = new List<int>(); var abil = new HashSet<string>(); var ults = new HashSet<string>(); var sig = new HashSet<string>();
        foreach (var id in ids)
        {
            var mv = RogueliteMovesets.For(id);
            lens.Add(mv.light.Length); abil.Add(mv.ability.id); ults.Add(mv.ultimate.id);
            string s = mv.parryWindow + "|" + mv.guardReduction + "|" + mv.poisePower + "|" + mv.heavy.windup + "|" + mv.heavy.clip;
            foreach (var m in mv.light) s += "|" + m.clip + m.contact + m.arc + m.mult + m.recovery;
            sig.Add(s);
        }
        Check("P06 five distinct movesets (combo lengths 4/5/3/3/3, unique abilities and ultimates, distinct timing/reach)", string.Join(",", lens) == "4,5,3,3,3" && abil.Count == 5 && ults.Count == 5 && sig.Count == 5, string.Join(",", lens));
        var ls = RogueliteMovesets.For("longsword");
        Check("P07 starter keeps the P1 numbers on its opening strikes", Mathf.Approximately(ls.light[0].mult, 1f) && Mathf.Approximately(ls.light[1].mult, 1f) && p.Stats.weaponBaseId == "longsword" && Mathf.RoundToInt(p.Stats.damage) == 35, "damage " + p.Stats.damage);

        // ---------------------------------------------------------------- combo chain and damage
        ClearEnemies(); yield return null;
        Place(p, new Vector3(0, .1f, -6f), new Vector3(0, 0, 0));
        yield return WaitGame(0.3f);
        var e = Dummy(p, 1.6f);
        yield return null;
        var drops = new List<int>(); var steps = new List<int>(); var cds = new List<float>();
        for (int i = 0; i < 5; i++)
        {
            p.DebugResetCombat();
            int h0 = e.health;
            Call(p, "Attack");
            drops.Add(h0 - e.health); steps.Add(p.ComboStep); cds.Add((float)typeof(ThirdPersonExplorer).GetField("attackCooldown", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(p));
            yield return WaitGame(p.Stats.swingTime * 0.6f);
        }
        var expect = new List<int>(); for (int i = 0; i < 5; i++) expect.Add(Mathf.RoundToInt(35f * ls.light[i % 4].mult));
        Check("P08 longsword combo steps 1-2-3-4-1", string.Join(",", steps) == "1,2,3,4,1", string.Join(",", steps));
        Check("P09 combo damage per strike matches the moveset", string.Join(",", drops) == string.Join(",", expect), "dealt " + string.Join(",", drops) + " expected " + string.Join(",", expect));
        Check("P10 recovery grows into the finisher (timing differs per step)", cds[3] > cds[0] + 0.15f, "cooldowns " + string.Join(", ", cds.ConvertAll(c => c.ToString("F2")).ToArray()));
        yield return WaitGame(p.Stats.swingTime * 1.6f + 0.6f);
        Call(p, "Attack");
        Check("P11 combo resets after the chain window", p.ComboStep == 1, "step " + p.ComboStep);

        // ---------------------------------------------------------------- input buffer
        yield return WaitGame(1.2f);
        p.DebugResetCombat();
        Call(p, "Attack");
        yield return WaitGame(Mathf.Max(0.05f, p.Stats.swingTime - 0.2f));   // press 0.2 s before the recovery ends
        int hb = e.health;
        p.DebugPressLight();
        yield return null;
        bool heldBack = e.health == hb;
        yield return WaitGame(0.35f);
        int afterBuffer = hb - e.health;
        yield return WaitGame(0.4f);
        Check("P12 input buffer: a press during recovery waits, then fires exactly once", heldBack && afterBuffer > 0 && hb - e.health == afterBuffer, "held " + heldBack + ", dealt " + afterBuffer + ", total " + (hb - e.health));

        // ---------------------------------------------------------------- heavy and charged
        yield return WaitGame(1.0f);
        p.DebugResetCombat();
        int hh = e.health;
        p.DebugHeavy(false);
        yield return null;
        bool noEarly = e.health == hh;
        yield return WaitGame(ls.heavy.windup + 0.1f);
        int heavyDealt = hh - e.health;
        Check("P13 heavy: telegraphed wind-up, then 1.8x damage", noEarly && heavyDealt == Mathf.RoundToInt(35f * ls.heavy.mult), "early " + !noEarly + ", dealt " + heavyDealt);
        yield return WaitGame(1.6f);
        p.DebugResetCombat();
        e.Stagger(0f, false);
        int hc = e.health;
        p.DebugHeavy(true);
        yield return WaitGame(ls.heavy.windup + ls.chargeTime + 0.1f);
        bool charging = p.IsCharging && p.ChargeLevel > 0.85f;
        p.DebugReleaseHeavy();
        yield return null;
        int chargedDealt = hc - e.health;
        Check("P14 charged heavy: hold builds charge, release strikes at 2.0-2.8x", charging && chargedDealt >= Mathf.RoundToInt(35 * ls.chargeMinMult) && chargedDealt <= Mathf.RoundToInt(35 * ls.chargeMaxMult) + 1, "charging " + charging + ", dealt " + chargedDealt);

        // ---------------------------------------------------------------- arcs (hit detection)
        yield return WaitGame(1.6f);
        p.DebugResetCombat();
        Place(p, e.transform.position + Vector3.forward * 1.6f + Vector3.up * .1f, e.transform.position + Vector3.forward * 5f);   // enemy behind
        yield return null;
        int hbk = e.health;
        typeof(ThirdPersonExplorer).GetField("lastComboTime", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(p, -10f);
        Call(p, "Attack");
        Check("P15 light strike does not hit an enemy behind the hero", e.health == hbk, "health " + hbk + " -> " + e.health);
        Place(p, e.transform.position - Vector3.forward * 1.6f + Vector3.up * .1f, e.transform.position);

        // ---------------------------------------------------------------- poise, stagger, execution
        yield return WaitGame(1.2f);
        p.DebugResetCombat();
        var g = Dummy(p, 1.5f, EnemyArchetype.Grunt, 60000);
        e.transform.position += new Vector3(0, 0, 50f);
        yield return null;
        int strikes = 0;
        while (!g.IsStaggered && strikes < 12) { p.DebugResetCombat(); Call(p, "Attack"); strikes++; yield return WaitGame(0.12f); }
        Check("P16 poise breaks into a stagger (grunt, light strikes)", g.IsStaggered && strikes >= 2, strikes + " strikes, poise max " + g.MaxPoise);
        Check("P17 staggered enemy is offered for execution", p.ExecutionCandidate() == g && g.CanBeExecuted, "candidate " + (p.ExecutionCandidate() != null));
        int he = g.health;
        bool exec = p.TryExecution();
        yield return WaitGame(0.7f);
        Check("P18 execution: locks the hero, lands 4x damage on the staggered enemy", exec && he - g.health == Mathf.RoundToInt(35 * ls.execution.mult) && p.LastExecutionTime > 0f, "dealt " + (he - g.health));
        yield return WaitGame(1.2f);

        // ---------------------------------------------------------------- guard, parry, block, guard break, riposte
        p.DebugResetCombat();
        g.Stagger(0f, false);
        g.ClearStagger();
        int hp0 = p.Health;
        p.DebugGuard(true);
        var r1 = p.ReceiveMeleeAttack(g, 9);
        Check("P19 parry inside the window: no damage, attacker staggered, riposte open", r1 == HitResult.Parried && p.Health == hp0 && g.IsStaggered && p.RiposteReady, r1 + ", hp " + hp0 + "->" + p.Health);
        p.DebugGuard(false);
        int hr = g.health;
        p.DebugPressLight();
        yield return WaitGame(0.3f);
        Check("P20 riposte after a parry (2.5x)", p.LastStrikeName == ls.riposte.name && hr - g.health == Mathf.RoundToInt(35 * ls.riposte.mult), p.LastStrikeName + " dealt " + (hr - g.health));
        yield return WaitGame(1.0f);
        p.DebugResetCombat();
        g.ClearStagger();
        yield return WaitGame(0.5f);
        p.DebugGuard(true);
        yield return WaitGame(ls.parryWindow + 0.15f);
        float st0 = p.Stamina; int hp1 = p.Health;
        var r2 = p.ReceiveMeleeAttack(g, 20);
        Check("P21 block after the parry window: most damage stopped, stamina spent", r2 == HitResult.Blocked && hp1 - p.Health <= Mathf.CeilToInt(20 * (1f - ls.guardReduction)) + 1 && p.Stamina < st0, r2 + ", hp -" + (hp1 - p.Health) + ", stamina " + st0.ToString("F0") + "->" + p.Stamina.ToString("F0"));
        int tries = 0;
        while (p.LastGuardBreakTime < 0f && tries < 20) { p.ReceiveMeleeAttack(g, 30); tries++; yield return WaitGame(0.3f); if (!p.IsGuarding && p.LastGuardBreakTime < 0f) p.DebugGuard(true); }
        Check("P22 sustained blocking breaks the guard (stunned, guard dropped)", p.LastGuardBreakTime > 0f && !p.IsGuarding, tries + " blocked hits");
        p.DebugGuard(false);
        yield return WaitGame(1.5f);
        Call(p, "DrinkFlask"); p.DebugResetCombat();
        typeof(ThirdPersonExplorer).GetProperty("Stamina").SetValue(p, p.MaxStamina, null);

        // live enemy: guard pressed during the real telegraph
        g.ClearStagger();
        Place(p, g.transform.position - Vector3.forward * 1.3f + Vector3.up * .1f, g.transform.position);
        g.enabled = true;
        float until = Time.time + 6f; bool pressed = false; float parriesBefore = p.LastParryTime;
        while (Time.time < until && p.LastParryTime <= parriesBefore)
        {
            if (!pressed && g.WindupProgress > 0.75f) { p.DebugGuard(true); pressed = true; }
            if (pressed && g.WindupProgress <= 0f && Time.time - p.GuardStartTime > 0.6f) { p.DebugGuard(false); pressed = false; }
            yield return null;
        }
        Check("P23 live enemy: guard timed into its telegraph parries the blow", p.LastParryTime > parriesBefore && g.IsStaggered, "parry " + (p.LastParryTime > parriesBefore) + ", windup " + g.windupTime);
        p.DebugGuard(false);
        g.enabled = false;
        yield return WaitGame(0.5f);

        // ---------------------------------------------------------------- perfect dodge, counter
        p.DebugResetCombat();
        g.ClearStagger();
        Place(p, g.transform.position - Vector3.forward * 1.6f + Vector3.up * .1f, g.transform.position);
        yield return WaitGame(1.3f);
        typeof(ThirdPersonExplorer).GetProperty("DashCharges").SetValue(p, p.Stats.dashCharges, null);
        int hp2 = p.Health;
        Call(p, "TryDodge", Vector3.left);
        var r3 = p.ReceiveMeleeAttack(g, 9);
        float slow = Time.timeScale;
        Check("P24 perfect dodge: no damage, slow motion, counter open", r3 == HitResult.PerfectDodge && p.Health == hp2 && slow < 0.9f && p.CounterReady, r3 + ", timeScale " + slow.ToString("F2"));
        yield return WaitGame(ThirdPersonExplorer.DodgeDuration + 0.02f);
        int hco = g.health;
        Place(p, g.transform.position - Vector3.forward * 1.5f + Vector3.up * .1f, g.transform.position);
        p.DebugPressLight();
        yield return WaitGame(0.45f);
        Check("P25 counter strike after a perfect dodge (2.0x)", p.LastStrikeName == ls.counter.name && hco - g.health == Mathf.RoundToInt(35 * ls.counter.mult), p.LastStrikeName + " dealt " + (hco - g.health));
        yield return Wait(1.0f);
        Check("P26 time scale restored after slow motion", Mathf.Approximately(Time.timeScale, 1f), "timeScale " + Time.timeScale);
        yield return WaitGame(1.5f);
        typeof(ThirdPersonExplorer).GetProperty("DashCharges").SetValue(p, p.Stats.dashCharges, null);
        Call(p, "TryDodge", Vector3.left);
        yield return WaitGame(ThirdPersonExplorer.PerfectDodgeWindow + 0.04f);
        var r4 = p.ReceiveMeleeAttack(g, 9);
        Check("P27 late dodge still avoids the hit but is not perfect", r4 == HitResult.Dodged, r4.ToString());
        yield return WaitGame(1f);

        // ---------------------------------------------------------------- ability and ultimate
        p.DebugResetCombat();
        typeof(ThirdPersonExplorer).GetProperty("Stamina").SetValue(p, p.MaxStamina, null);
        Place(p, g.transform.position - Vector3.forward * 3.5f + Vector3.up * .1f, g.transform.position);
        yield return null;
        int ha = g.health;
        bool ab = p.TryAbility();
        yield return WaitGame(ls.ability.duration + 0.2f);
        Check("P28 Shield Charge: dash strikes the enemy in its path", ab && g.health < ha, "dealt " + (ha - g.health));
        Check("P29 ability cooldown blocks reuse", p.AbilityCooldownLeft > ls.ability.cooldown - 1f && !p.TryAbility(), "cooldown " + p.AbilityCooldownLeft.ToString("F1"));
        typeof(ThirdPersonExplorer).GetProperty("UltimateCharge").SetValue(p, 50f, null);
        Check("P30 ultimate refuses without full charge", !p.TryUltimate(), "charge 50");
        yield return WaitGame(0.5f);
        var g2 = Dummy(p, 2.5f, EnemyArchetype.Brute, 2000);
        g2.transform.position += Vector3.right * 2f;
        g.ClearStagger();
        p.DebugFillUltimate();
        int hu1 = g.health, hu2 = g2.health;
        bool ult = p.TryUltimate();
        float spent = p.UltimateCharge;
        yield return WaitGame(ls.ultimate.duration + 0.3f);
        Check("P31 Arcane Shockwave: consumes the charge, hits and staggers every enemy around", ult && spent < 1f && g.health < hu1 && g2.health < hu2 && g2.IsStaggered, "dealt " + (hu1 - g.health) + " / " + (hu2 - g2.health));
        ThirdPersonExplorer.TrainingUnlockAll = false;
        p.DebugFillUltimate();
        bool gated = !p.UltimateUnlocked && !p.TryUltimate() && p.ProfileLevel < RogueliteMovesets.UltimateUnlockLevel;
        ThirdPersonExplorer.TrainingUnlockAll = true;
        Check("P32 ultimate is level-gated outside training (new profile, level " + p.ProfileLevel + ")", gated, "unlock level " + RogueliteMovesets.UltimateUnlockLevel);
        Destroy(g2.gameObject);
        yield return WaitGame(0.5f);

        // ---------------------------------------------------------------- the other four weapons
        foreach (var id in new[] { "daggers", "spear", "greataxe", "warhammer" })
        {
            SetWeapon(p, id);
            p.DebugResetCombat();
            typeof(ThirdPersonExplorer).GetProperty("Stamina").SetValue(p, p.MaxStamina, null);
            typeof(ThirdPersonExplorer).GetField("lastComboTime", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(p, -10f);
            var mv = RogueliteMovesets.For(id);
            g.ClearStagger();
            Place(p, g.transform.position - Vector3.forward * 1.5f + Vector3.up * .1f, g.transform.position);
            yield return null;
            var seq = new List<int>(); var dealt = new List<int>();
            for (int i = 0; i < mv.light.Length; i++)
            {
                p.DebugResetCombat();
                Place(p, g.transform.position - Vector3.forward * 1.3f + Vector3.up * .1f, g.transform.position);   // every hit shoves the enemy 0.6 m
                int h = g.health; Call(p, "Attack"); seq.Add(p.ComboStep); dealt.Add(h - g.health);
                yield return WaitGame(Mathf.Min(0.3f, p.Stats.swingTime * 0.5f));
            }
            bool allHit = !dealt.Contains(0);
            yield return WaitGame(p.Stats.swingTime * 2f + 0.6f);
            p.DebugResetCombat();
            int hh2 = g.health; p.DebugHeavy(false);
            yield return WaitGame(mv.heavy.windup + 0.12f);
            int heavy2 = hh2 - g.health;
            yield return WaitGame(1.2f);
            p.DebugResetCombat();
            typeof(ThirdPersonExplorer).GetProperty("Stamina").SetValue(p, p.MaxStamina, null);
            Place(p, g.transform.position - Vector3.forward * (id == "greataxe" || id == "warhammer" ? 1.5f : 3f) + Vector3.up * .1f, g.transform.position);
            yield return null;
            int ha2 = g.health; bool ab2 = p.TryAbility();
            yield return WaitGame(mv.ability.duration + 0.4f);
            Check("P33 " + id + ": " + mv.light.Length + "-strike chain, heavy and " + mv.ability.name + " all connect",
                seq.Count == mv.light.Length && seq[seq.Count - 1] == mv.light.Length && allHit && heavy2 > 0 && ab2 && g.health < ha2,
                "steps " + string.Join(",", seq) + " dealt " + string.Join(",", dealt) + " heavy " + heavy2 + " ability " + (ha2 - g.health));
            yield return WaitGame(0.8f);
        }
        SetWeapon(p, "longsword");
        p.RefreshStats();

        // ---------------------------------------------------------------- boss phases, specials and stagger
        ClearEnemies(); yield return null;
        p.DebugResetCombat();
        Place(p, new Vector3(0, .1f, -3f), new Vector3(0, 0, 4f));
        var boss = Dummy(p, 6f, EnemyArchetype.Boss, 950, true);
        yield return WaitGame(0.6f);
        boss.health = Mathf.RoundToInt(950 * 0.5f);
        yield return WaitGame(0.4f);
        Check("P34 boss reaches phase II at 60% health", boss.BossPhase == 2, "phase " + boss.BossPhase);
        float specialUntil = Time.time + 12f;
        while (!boss.InSpecial && Time.time < specialUntil) yield return null;
        bool hadSpecial = boss.InSpecial;
        boss.Stagger(1.5f, true);
        Check("P35 stagger cancels a running boss special (counter opportunity)", hadSpecial && !boss.InSpecial && boss.IsStaggered, "special seen " + hadSpecial + ", kind " + boss.SpecialKind);
        boss.health = Mathf.RoundToInt(950 * 0.2f);
        yield return WaitGame(1.9f);   // a staggered boss changes phase when it recovers
        Check("P36 boss enrages (phase III) at 30%", boss.BossPhase == 3, "phase " + boss.BossPhase);

        // ---------------------------------------------------------------- training death: no rewards, profile untouched
        boss.enabled = false;
        boss.TakeDamage(5000);
        yield return WaitGame(0.6f);
        Check("P37 training enemy defeated and removed with its death animation", boss == null || boss.IsResolved, "removed " + (boss == null));
        Check("P38 Proving Grounds never changes the profile (XP, gold, shards, items, settlements)",
            M.Profile.totalXp == xp0 && M.Profile.bankedGold == gold0 && M.Profile.ancientShards == shards0 && M.Profile.stash.Count == stash0 && M.Profile.settlements.Count == settle0 && !M.InRun,
            "xp " + xp0 + "->" + M.Profile.totalXp + ", gold " + gold0 + "->" + M.Profile.bankedGold);

        // ---------------------------------------------------------------- presentation wiring
        p.DebugResetCombat();
        typeof(ThirdPersonExplorer).GetField("lastComboTime", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(p, -10f);
        Call(p, "Attack");
        yield return null; yield return null;
        string clipA = drv.rig.ActionName;
        yield return WaitGame(1.0f);
        p.DebugGuard(true);
        yield return null; yield return null; yield return null;
        string clipG = drv.rig.ActionName;
        p.DebugGuard(false);
        Check("P39 hero animation follows the combat stream (Rising Cut plays SwordA, guard raises the shield)", clipA == "SwordA" && clipG == "IdleGuard", clipA + " / " + clipG);

        // ---------------------------------------------------------------- frame time with a full wave
        ClearEnemies(); yield return null;
        RogueliteWaveHorn.Wave = 3;
        FindObjectOfType<RogueliteWaveHorn>().Interact();
        Place(p, new Vector3(0, .1f, -4f), new Vector3(0, 0, 3f));
        yield return Wait(1.0f);
        int frames = 0; float t0 = Time.realtimeSinceStartup, worst = 0f, last = t0;
        while (Time.realtimeSinceStartup - t0 < 3f) { yield return null; frames++; float now = Time.realtimeSinceStartup; worst = Mathf.Max(worst, now - last); last = now; }
        float avg = (Time.realtimeSinceStartup - t0) / Mathf.Max(1, frames) * 1000f;
        Note("frame time in the Proving Grounds with 4 P5 enemies (editor, Game view): avg " + avg.ToString("F1") + " ms, worst " + (worst * 1000f).ToString("F1") + " ms over " + frames + " frames");
        Check("P40 editor frame time with a full P5 wave stays playable (avg < 33 ms)", avg < 33f, avg.ToString("F1") + " ms");

        // ---------------------------------------------------------------- back to the Sanctuary
        FindObjectOfType<RogueliteGroundsExit>().Interact();
        yield return Wait(1.5f);
        Check("P41 exit returns to the Sanctuary and turns the training rules off", M.Screen == GameScreen.Hub && !RogueliteProvingGrounds.Active && !ThirdPersonExplorer.TrainingUnlockAll && !RogueliteCharacters.UseP5Enemies && ThirdPersonExplorer.Active != null, M.Screen.ToString());
        Check("P42 time scale normal at the end", Mathf.Approximately(Time.timeScale, 1f), Time.timeScale.ToString());
    }
}
#endif
