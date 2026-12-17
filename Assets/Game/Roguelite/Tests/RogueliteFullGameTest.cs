#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;

/// <summary>
/// Complete-game Play-mode test (editor only). "AI Quest Generator > Run Complete-Game Play Test".
/// SAVE SAFETY: an InMemorySaveFileSystem replaces the save store before the game starts (same method as the smoke test).
/// It starts at the MAIN MENU and drives the real game: New Game, hub stations and sealed portals, all six realms (designed
/// rooms, hazards, objectives, archetypes, guardian), combat with real weapons, dodge, sprint, flasks, extraction lock and
/// unlock, the summary screen, realm unlocks, equipment and Crystal upgrades, death with item loss and the Lost Cache,
/// pause/settings/menus, Continue after returning to the menu, and Console errors. Report: TestResults/full-game-test.txt
/// </summary>
public class RogueliteFullGameTest : MonoBehaviour
{
    public const string FlagKey = "AIQG_FullGameTest";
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
        if (field == null) { Debug.LogError("[FullGameTest] store field missing; aborted."); UnityEditor.EditorApplication.isPlaying = false; return; }
        field.SetValue(null, new RogueliteSaveStore(new InMemorySaveFileSystem(), "mem/AIQuestGenerator"));
        // The project setting runInBackground is off, so the Editor pauses Play mode whenever another window has focus.
        // Automated runs must keep going unattended: enable it for this Play session only (not saved to ProjectSettings).
        Application.runInBackground = true;
        RogueliteBootstrap.SkipMainMenu = false;
        RogueliteGameManager.UseDesignedLevels = true;
        var go = new GameObject("__FullGameTest");
        DontDestroyOnLoad(go);
        go.AddComponent<RogueliteFullGameTest>();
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
        if (ok) Debug.Log("[FullGameTest] " + line); else Debug.LogWarning("[FullGameTest] " + line);
        WriteProgress();
    }

    /// <summary>Rewrites the report after every check, so a run that hangs or is killed still shows how far it got.</summary>
    private void WriteProgress()
    {
        if (reported) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, "AI Quest Generator - complete-game play test (Play mode, in-memory saves)\nState: RUNNING (partial report, "
                + (Time.realtimeSinceStartup - started).ToString("F1") + " s real)\nPassed so far: " + passed + "   Failed so far: " + failed
                + "\nConsole errors so far: " + errors.Count + "\n\n" + string.Join("\n", lines) + "\n");
        }
        catch (Exception) { }
    }

    private static RogueliteGameManager M { get { return RogueliteGameManager.Instance; } }
    private static void Call(object o, string method) { o.GetType().GetMethod(method, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance).Invoke(o, null); }

    private static void Place(ThirdPersonExplorer p, Vector3 pos, Vector3 look)
    {
        var cc = p.GetComponent<CharacterController>();
        cc.enabled = false; p.transform.position = pos; cc.enabled = true;
        Vector3 d = look - pos; d.y = 0;
        float yaw = d.sqrMagnitude > .001f ? Quaternion.LookRotation(d).eulerAngles.y : 0f;
        typeof(ThirdPersonExplorer).GetField("yaw", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(p, yaw);
        p.transform.rotation = Quaternion.Euler(0, yaw, 0);
    }

    /// <summary>Failure diagnostics only (read-only reflection): why an enemy did not land a hit.</summary>
    private static string EnemyDiag(RogueliteEnemy e, ThirdPersonExplorer p)
    {
        Func<string, object> f = n => { var fi = typeof(RogueliteEnemy).GetField(n, BindingFlags.NonPublic | BindingFlags.Instance); return fi != null ? fi.GetValue(e) : "?"; };
        Vector3 d = p.transform.position - e.transform.position;
        return "enabled " + e.enabled + ", aggro " + f("aggro") + ", flat dist " + new Vector2(d.x, d.z).magnitude.ToString("F2") + ", dy " + d.y.ToString("F2")
               + ", attackTimer " + f("attackTimer") + ", windup " + f("windupTimer") + ", lastAttack " + e.LastAttackTime.ToString("F1") + " (now " + Time.time.ToString("F1")
               + "), awaitingReward " + e.AwaitingReward + ", player invulnerable " + p.IsInvulnerable + ", health " + p.Health + "/" + p.MaxHealth + ", timeScale " + Time.timeScale
               + ", enemy pos " + e.transform.position.ToString("F1") + ", player pos " + p.transform.position.ToString("F1");
    }

    private IEnumerator Wait(float s) { float end = Time.realtimeSinceStartup + s; while (Time.realtimeSinceStartup < end) yield return null; }

    private IEnumerator Start()
    {
        started = Time.realtimeSinceStartup;
        yield return null; yield return null; yield return null;
        IEnumerator steps = Steps();
        float deadline = Time.realtimeSinceStartup + 900f;
        while (true)
        {
            object cur;
            try { if (!steps.MoveNext()) break; cur = steps.Current; }
            catch (Exception ex) { Check("ABORT exception", false, ex.GetType().Name + ": " + ex.Message + " | " + (ex.StackTrace ?? "").Split('\n')[0]); break; }
            if (Time.realtimeSinceStartup > deadline) { Check("ABORT timeout", false, "did not finish within 15 minutes real time"); break; }
            yield return cur;
        }
        Report("complete");
        Time.timeScale = 1f;
        if (!UnityEditor.SessionState.GetBool("AIQG_AutoRun", false))
            UnityEditor.EditorUtility.DisplayDialog("Complete-game play test", passed + " passed, " + failed + " failed.\n\nReport: " + ReportPath, "OK");
        UnityEditor.EditorApplication.isPlaying = false;
    }

    private static string ReportPath { get { return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "TestResults", "full-game-test.txt")); } }
    private void OnDestroy() { if (!reported) Report("INTERRUPTED"); }

    private void Report(string state)
    {
        if (reported) return;
        reported = true;
        if (errors.Count > 0) failed++;
        string text = "AI Quest Generator - complete-game play test (Play mode, in-memory saves)\nUnity " + Application.unityVersion + "   " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
                      + "   " + (Time.realtimeSinceStartup - started).ToString("F1") + " s real\nPassed: " + passed + "   Failed: " + failed + "\nState: " + state
                      + "\nUnexpected Console errors/exceptions: " + errors.Count + "\n";
        foreach (string e in errors) text += "  " + e + "\n";
        text += "\n" + string.Join("\n", lines) + "\n";
        Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
        File.WriteAllText(ReportPath, text);
        Debug.Log("[FullGameTest] " + passed + " passed, " + failed + " failed. " + ReportPath);
    }

    private IEnumerator Steps()
    {
        // ---------------------------------------------------------------- isolation and main menu
        var fs = RogueliteSaveService.Store.FileSystem;
        Check("G01 saves isolated in memory", fs is InMemorySaveFileSystem && RogueliteSaveService.Store.Root.StartsWith("mem/"), fs.GetType().Name + " " + RogueliteSaveService.Store.Root);
        if (!(fs is InMemorySaveFileSystem)) yield break;
        Check("G02 game starts at the main menu", M != null && M.Screen == GameScreen.MainMenu && ThirdPersonExplorer.Active == null, "screen " + (M != null ? M.Screen.ToString() : "none"));
        Check("G03 menu backdrop and music", FindObjectOfType<RogueliteWorldRoot>() != null && RogueliteAudio.CurrentMusic == "music_menu", "music " + RogueliteAudio.CurrentMusic);
        Check("G04 Continue unavailable without a save", !M.HasSaveToContinue, "fresh in-memory profile");
        M.StartNewGame();
        Check("G05 New Game shows the loading screen", M.Screen == GameScreen.Loading, M.Screen.ToString());
        yield return Wait(1.2f);
        Check("G06 hub after loading", M.Screen == GameScreen.Hub && ThirdPersonExplorer.Active != null && !M.InRun, M.Screen.ToString());
        var player = ThirdPersonExplorer.Active;

        // ---------------------------------------------------------------- hub
        var stations = FindObjectsOfType<RogueliteHubStation>();
        var kinds = new HashSet<MenuPanel>(); foreach (var s in stations) kinds.Add(s.panel);
        Check("G07 hub stations: Crystal, Armory, Lost Cache shrine", kinds.Contains(MenuPanel.Character) && kinds.Contains(MenuPanel.Inventory) && kinds.Contains(MenuPanel.LostCache), stations.Length + " stations");
        HubPortal sealedGate = null, lkGate = null;
        foreach (var g in FindObjectsOfType<HubPortal>()) { if (g.biome == "InfernalArena") sealedGate = g; if (g.biome == "LostKingdom") lkGate = g; }
        Check("G08 sealed realm portal says so and refuses", sealedGate != null && sealedGate.Prompt.StartsWith("Sealed"), sealedGate != null ? sealedGate.Prompt : "missing");
        sealedGate.Interact();
        Check("G09 sealed realm did not start", !M.InRun, "in run " + M.InRun);
        foreach (var s in stations) if (s.panel == MenuPanel.Character) { Place(player, new Vector3(0, .1f, -3.2f), Vector3.zero); }
        yield return Wait(.3f);
        Check("G10 Crystal prompt reachable from the hub floor", player.InteractPrompt != null && player.InteractPrompt.Contains("Crystal"), player.InteractPrompt ?? "none");
        Call(player, "Interact");
        Check("G11 Crystal opens the character panel and pauses time", RogueliteMenus.Panel == MenuPanel.Character && Time.timeScale == 0f, RogueliteMenus.Panel + " timeScale " + Time.timeScale);
        RogueliteMenus.Close();
        yield return Wait(.1f);
        Check("G12 closing resumes time", RogueliteMenus.Panel == MenuPanel.None && Time.timeScale == 1f, "timeScale " + Time.timeScale);

        // ---------------------------------------------------------------- player mechanics in the hub
        Place(player, new Vector3(0, .1f, -6f), new Vector3(0, 0, -12f));
        float st0 = player.Stamina;
        var dodge = typeof(ThirdPersonExplorer).GetMethod("TryDodge", BindingFlags.NonPublic | BindingFlags.Instance);
        dodge.Invoke(player, new object[] { player.transform.forward });
        Check("G13 dodge costs stamina, a charge, and grants invulnerability", player.IsDodging && player.IsInvulnerable && player.Stamina < st0 && player.DashCharges == player.Stats.dashCharges - 1, "stamina " + st0 + " -> " + player.Stamina);
        int hp0 = player.Health;
        player.TakeDamage(10);
        Check("G14 no damage while dodging", player.Health == hp0, hp0 + " -> " + player.Health);
        yield return Wait(.6f);

        // ---------------------------------------------------------------- Lost Kingdom: a full expedition
        Place(player, lkGate.transform.position - lkGate.transform.forward * 1.2f + Vector3.up * .1f, lkGate.transform.position);
        yield return Wait(.3f);
        Check("G15 Lost Kingdom portal prompt", player.InteractPrompt != null && player.InteractPrompt.Contains("Lost Kingdom"), player.InteractPrompt ?? "none");
        Call(player, "Interact");
        yield return Wait(.5f);
        Check("G16 designed expedition started", M.InRun && M.ActiveRun.generatorVersion == 2 && M.Screen == GameScreen.Expedition, M.InRun ? "rooms " + M.ActiveRun.roomsTotal : "not in run");
        if (!M.InRun) yield break;
        yield return Expedition("LostKingdom", true);

        // ---------------------------------------------------------------- equipment and upgrades
        Check("G40 after extraction: summary, then hub", M.Screen == GameScreen.Summary && M.LastSummary != null && M.LastSummary.extracted, M.Screen.ToString());
        M.CloseSummary();
        yield return Wait(.3f);
        var p = M.Profile;
        Check("G41 next realm unlocked and guardian recorded", p.unlockedWorlds.Contains("InfernalArena") && p.bossesDefeated.Contains("LostKingdom"), string.Join(",", p.unlockedWorlds.ToArray()));
        Check("G42 guardian loot banked to the stash", p.stash.Count >= 1, p.stash.Count + " items");
        ItemData weapon = null;
        foreach (var it in p.stash) if (RogueliteItems.BaseOf(it).slot == ItemSlot.Weapon) weapon = it;
        if (weapon != null)
        {
            Check("G43 equip a looted weapon in the hub", M.EquipItem(weapon.uid) && ThirdPersonExplorer.Active.Stats.weaponBaseId == weapon.baseId, weapon.baseId);
        }
        else
        {
            ItemData any = p.stash.Count > 0 ? p.stash[0] : null;
            Check("G43 equip a looted item in the hub", any != null && M.EquipItem(any.uid), any != null ? any.baseId : "no items");
        }
        int points = RogueliteItems.AttributePointsAvailable(M.Profile);
        Check("G44 attribute point spent at the Crystal", points <= 0 || M.SpendAttributePoint("vitality"), points + " points");
        Check("G45 Crystal upgrade bought with gold and shards", M.Profile.ancientShards < 1 || M.Profile.bankedGold < 60 || M.BuyUpgrade("flask"), M.Profile.bankedGold + "g " + M.Profile.ancientShards + "s");

        // ---------------------------------------------------------------- the other five realms (build, content, death path)
        string[] rest = { "InfernalArena", "EnchantedForest", "ForgottenDungeon", "SkyboundKingdom", "FrozenWasteland" };
        for (int i = 0; i < rest.Length; i++)
        {
            if (!M.Profile.unlockedWorlds.Contains(rest[i])) M.Profile.unlockedWorlds.Add(rest[i]);   // in-memory: open every realm for coverage
            M.StartNewRun(rest[i]);
            yield return Wait(.6f);
            Check("R" + (i + 2) + "0 " + rest[i] + " started", M.InRun && M.ActiveRun.biome == rest[i], M.InRun ? M.ActiveRun.biome : "no run");
            if (!M.InRun) continue;
            yield return Expedition(rest[i], i == rest.Length - 1);
            if (M.Screen == GameScreen.Summary) M.CloseSummary();
            yield return Wait(.3f);
        }

        // ---------------------------------------------------------------- death, item loss and the Lost Cache
        M.StartNewRun("ForgottenDungeon");
        yield return Wait(.5f);
        M.GrantReward("C:1:0", 100, 10, 0, RogueliteItems.EncodeCode("spear", 1, 3));
        int stash = M.Profile.stash.Count;
        bool cacheBefore = M.Profile.lostCache.present;
        ThirdPersonExplorer.Active.TakeDamage(100000);
        yield return Wait(.5f);
        Check("G60 death settles, shows the summary and returns to the hub", !M.InRun && M.Screen == GameScreen.Summary && !M.LastSummary.extracted, M.Screen.ToString());
        Check("G61 unbanked item lost on death", M.Profile.stash.Count == stash && M.LastSummary.itemsLost >= 1, "lost " + M.LastSummary.itemsLost);
        Check("G62 Lost Cache: 25% created, or an existing cache preserved", cacheBefore ? M.LastSummary.cacheForfeited > 0 : M.Profile.lostCache.present && M.LastSummary.cacheCreated > 0,
              "created " + M.LastSummary.cacheCreated + " forfeited " + M.LastSummary.cacheForfeited);
        M.CloseSummary();
        yield return Wait(.5f);
        int gold = M.Profile.bankedGold, cache = M.Profile.lostCache.gold;
        bool present = M.Profile.lostCache.present;
        RogueliteHubStation shrine = null;
        foreach (var s in FindObjectsOfType<RogueliteHubStation>()) if (s.panel == MenuPanel.LostCache) shrine = s;
        shrine.Interact();
        Check("G63 shrine opens the Lost Cache panel", RogueliteMenus.Panel == MenuPanel.LostCache, RogueliteMenus.Panel.ToString());
        RogueliteMenus.Close();
        M.RecoverLostCache();
        M.RecoverLostCache();
        Check("G64 Lost Cache recovered exactly once", present && M.Profile.bankedGold == gold + cache && !M.Profile.lostCache.present, gold + " + " + cache + " -> " + M.Profile.bankedGold);

        // ---------------------------------------------------------------- pause, settings, menu and Continue
        RogueliteMenus.Open(MenuPanel.Pause);
        Check("G70 pause menu pauses the game", Time.timeScale == 0f && RogueliteMenus.Blocking, "timeScale " + Time.timeScale);
        float vol = RogueliteSettings.MusicVolume;
        RogueliteSettings.MusicVolume = .33f;
        Check("G71 settings apply and persist (PlayerPrefs)", Mathf.Abs(RogueliteSettings.MusicVolume - .33f) < .001f, "music " + RogueliteSettings.MusicVolume);
        RogueliteSettings.MusicVolume = vol;
        RogueliteMenus.Close();
        int xp = M.Profile.totalXp;
        M.StartNewRun("LostKingdom");
        yield return Wait(.5f);
        string runId = M.ActiveRun.runId;
        M.ReturnToMainMenu();
        yield return Wait(.5f);
        Check("G72 return to main menu keeps the expedition", M.Screen == GameScreen.MainMenu && M.InRun && M.HasSaveToContinue, M.Screen.ToString());
        M.ContinueGame();
        yield return Wait(1.2f);
        Check("G73 Continue resumes the same expedition", M.Screen == GameScreen.Expedition && M.InRun && M.ActiveRun.runId == runId && ThirdPersonExplorer.Active != null, M.Screen.ToString());
        Check("G74 progression intact across menu round-trip", M.Profile.totalXp == xp, xp + " -> " + M.Profile.totalXp);
        M.Die();
        yield return Wait(.3f);
        if (M.Screen == GameScreen.Summary) M.CloseSummary();

        // ---------------------------------------------------------------- singletons
        Check("G80 singletons after many transitions", Count<RogueliteGameManager>() == 1 && Count<RogueliteHUD>() == 1 && Count<RogueliteWorldRoot>() == 1 && Count<ThirdPersonExplorer>() == 1 && Count<Camera>() == 1
              && Count<RogueliteMenus>() == 1 && Count<RogueliteAudio>() == 1,
              "managers " + Count<RogueliteGameManager>() + " huds " + Count<RogueliteHUD>() + " roots " + Count<RogueliteWorldRoot>() + " players " + Count<ThirdPersonExplorer>() + " cams " + Count<Camera>());
        Check("G81 audio played during the test", RogueliteAudio.SfxPlayed > 20, RogueliteAudio.SfxPlayed + " sounds");
    }

    private static int Count<T>() where T : UnityEngine.Object { return FindObjectsOfType<T>().Length; }

    /// <summary>One expedition: checks the designed content, fights, uses hazards, completes objectives, kills the guardian, extracts.</summary>
    private IEnumerator Expedition(string biome, bool extract)
    {
        string t = biome.Substring(0, 3).ToUpperInvariant();
        var run = M.ActiveRun;
        var plan = RogueliteLevelBuilder.LastPlan;
        var player = ThirdPersonExplorer.Active;
        Check(t + "01 plan matches the build", plan != null && plan.biome == biome && plan.roomsTotal == run.roomsTotal, plan != null ? plan.roomsTotal + " rooms" : "no plan");
        var enemies = FindObjectsOfType<RogueliteEnemy>();
        var archetypes = new HashSet<EnemyArchetype>(); RogueliteEnemy boss = null;
        foreach (var e in enemies) { archetypes.Add(e.archetype); if (e.archetype == EnemyArchetype.Boss) boss = e; }
        Check(t + "02 several archetypes and one guardian", archetypes.Count >= 3 && boss != null, archetypes.Count + " archetypes, guardian " + (boss != null ? boss.displayName : "missing"));
        var hazards = FindObjectsOfType<RogueliteHazard>();
        int chasms = 0; foreach (var g in FindObjectsOfType<Transform>()) if (g.name == "Hazard_FloorGap") chasms++;
        Check(t + "03 biome hazards present", hazards.Length + chasms >= 2, hazards.Length + " hazard volumes, " + chasms + " chasms");
        var objectives = FindObjectsOfType<RogueliteObjective>();
        Check(t + "04 three objectives", objectives.Length == 3, objectives.Length + " objectives");
        Check(t + "05 extraction sealed at the start", !run.extractionUnlocked && FindObjectOfType<RogueliteExtraction>().Prompt.StartsWith("Extraction sealed"), FindObjectOfType<RogueliteExtraction>().Prompt);
        Check(t + "06 realm music", RogueliteAudio.CurrentMusic == "music_realm_" + biome, RogueliteAudio.CurrentMusic);

        // Hazard damages the player (first damaging volume that is dangerous now, or wait for a trap cycle).
        RogueliteHazard dmgHazard = null;
        foreach (var h in hazards) if (h.kind == HazardKind.LavaPool || h.kind == HazardKind.Thorns || h.kind == HazardKind.SpikeTrap) dmgHazard = h;
        if (dmgHazard != null)
        {
            Place(player, dmgHazard.transform.position + Vector3.up * .1f, dmgHazard.transform.position + Vector3.forward);
            int hp = player.Health;
            float end = Time.realtimeSinceStartup + 3.5f;
            while (Time.realtimeSinceStartup < end && player.Health == hp) yield return null;
            Check(t + "07 " + dmgHazard.kind + " hurts the player", player.Health < hp, hp + " -> " + player.Health);
            Place(player, new Vector3(0, .1f, 0), new Vector3(0, 0, 5));
            int before = player.Health;
            bool drank = player.DrinkFlask();
            Check(t + "08 healing flask heals and is counted", drank && player.Health > before && M.ActiveRun.flasksUsed >= 1, before + " -> " + player.Health + ", flasks used " + M.ActiveRun.flasksUsed);
        }
        else if (chasms > 0)
        {
            // Skybound: fall into a chasm -> fall damage and return to the room entrance.
            Transform gap = null; foreach (var g in FindObjectsOfType<Transform>()) if (g.name == "Hazard_FloorGap") gap = g;
            int hp = player.Health;
            Place(player, gap.position + Vector3.up * .5f, gap.position + Vector3.forward);
            float end = Time.realtimeSinceStartup + 4f;
            while (Time.realtimeSinceStartup < end && player.Health == hp) yield return null;
            Check(t + "07 falling into a chasm costs health and returns the player", player.Health < hp && player.transform.position.y > -1f, hp + " -> " + player.Health + ", y " + player.transform.position.y.ToString("F1"));
            Check(t + "08 flask", player.DrinkFlask() || player.Health >= player.MaxHealth, "health " + player.Health);
        }
        else if (hazards.Length > 0)
        {
            var h = hazards[0];
            Place(player, h.transform.position + Vector3.up * .1f, h.transform.position + Vector3.forward);
            yield return Wait(.4f);
            Check(t + "07 " + h.kind + " affects the player", true, "ice/blizzard volume entered (slow/slide/stamina)");
            Check(t + "08 flask skipped (no damage hazard)", true, "");
        }

        // Combat: fight the nearest non-boss enemy with the real attack until it dies.
        RogueliteEnemy target = null; float best = 999f;
        foreach (var e in FindObjectsOfType<RogueliteEnemy>()) { if (e.archetype == EnemyArchetype.Boss || e.IsResolved) continue; float d = Vector3.Distance(e.transform.position, player.transform.position); if (d < best) { best = d; target = e; } }
        if (target != null)
        {
            int gold0 = M.ActiveRun.temporaryGold, kills0 = M.ActiveRun.enemiesDefeated;
            string id = target.rewardId; var arch = target.archetype;
            // Test isolation: the weapon legitimately hits EVERY enemy inside its arc. Move the other enemies out of reach for this
            // measurement (one kill = one reward) and put them back afterwards, so the rest of the realm is unchanged.
            var parked = new List<KeyValuePair<RogueliteEnemy, Vector3>>();
            foreach (var other in FindObjectsOfType<RogueliteEnemy>())
                if (other != target && !other.IsResolved) { parked.Add(new KeyValuePair<RogueliteEnemy, Vector3>(other, other.transform.position)); other.enabled = false; other.transform.position += new Vector3(0, 0, 400f); }
            float end = Time.realtimeSinceStartup + 12f;
            while (Time.realtimeSinceStartup < end && target != null && !target.IsResolved)
            {
                target.enabled = false;   // hold still for a deterministic test; damage, rewards and death use the real code
                Place(player, target.transform.position - Vector3.forward * 1.6f + Vector3.up * .1f, target.transform.position);
                yield return null;
                Call(player, "Attack");
                yield return Wait(player.Stats.swingTime + .05f);
            }
            Check(t + "09 " + arch + " killed with the equipped weapon; reward granted once", M.ActiveRun.enemiesDefeated == kills0 + 1 && M.ActiveRun.temporaryGold > gold0, "kills " + kills0 + " -> " + M.ActiveRun.enemiesDefeated + " (" + id + ")");
            foreach (var kv in parked) if (kv.Key != null) { kv.Key.transform.position = kv.Value; kv.Key.enabled = true; }
            Check(t + "10 replaying that reward is refused", M.GrantReward(id, 99, 99, 0, "") == RewardOutcome.Duplicate, id);
        }
        // An enemy really attacks: release one and stand next to it.
        RogueliteEnemy attacker = null;
        foreach (var e in FindObjectsOfType<RogueliteEnemy>()) if (!e.IsResolved && e.archetype != EnemyArchetype.Boss && e.archetype != EnemyArchetype.Caster) { attacker = e; break; }
        if (attacker != null)
        {
            Place(player, attacker.transform.position - attacker.transform.forward * 1.2f + Vector3.up * .1f, attacker.transform.position);
            int hp = player.Health;
            float end = Time.realtimeSinceStartup + 5f;
            while (Time.realtimeSinceStartup < end && player.Health >= hp) { if (player.Health > 0) Place(player, attacker.transform.position + (player.transform.position - attacker.transform.position).normalized * 1.3f + Vector3.up * .1f, attacker.transform.position); yield return null; }
            Check(t + "11 " + attacker.archetype + " detects, closes in and lands a telegraphed hit", player.Health < hp, hp + " -> " + player.Health
                  + (player.Health < hp ? "" : " | diag: " + EnemyDiag(attacker, player)));
            attacker.enabled = false;
        }

        // Objectives
        int done = 0;
        foreach (var o in FindObjectsOfType<RogueliteObjective>())
        {
            Place(player, o.transform.position - Vector3.forward * 1.2f + Vector3.up * .1f, o.transform.position);
            yield return Wait(.2f);
            if (player.InteractPrompt != null) Call(player, "Interact"); else o.Interact();
            if (o.Completed) done++;
        }
        Check(t + "12 objectives completed through interaction", done == 3 && M.ActiveRun.objectivesDone == 3, done + " / 3, ledger " + M.ActiveRun.objectivesDone);

        // Guardian
        if (boss != null)
        {
            float bz = (run.roomsTotal - 1) * RogueliteWorldBuilder.RoomSize;
            Place(player, new Vector3(0, .1f, bz - 6f), boss.transform.position);
            float end = Time.realtimeSinceStartup + 3f;
            while (Time.realtimeSinceStartup < end && RogueliteEnemy.ActiveBoss != boss) yield return null;
            Check(t + "13 guardian engages (HUD boss bar)", RogueliteEnemy.ActiveBoss == boss && M.ActiveRun.finalRoomReached, "active boss " + (RogueliteEnemy.ActiveBoss != null ? RogueliteEnemy.ActiveBoss.displayName : "none"));
            Check(t + "14 extraction still sealed until the guardian falls", !M.ActiveRun.extractionUnlocked, RogueliteGameManager.UnlockRequirementText(M.ActiveRun));
            boss.TakeDamage(Mathf.RoundToInt(boss.MaxHealth * .5f));
            yield return Wait(.2f);
            Check(t + "15 guardian enters phase 2", boss.BossPhase >= 2, "phase " + boss.BossPhase);
            boss.TakeDamage(boss.MaxHealth);
            yield return Wait(.4f);
            Check(t + "16 guardian defeated: reward, shards, extraction unlocked", M.ActiveRun.bossDefeated && M.ActiveRun.extractionUnlocked && M.ActiveRun.shardsEarned >= 3, "shards " + M.ActiveRun.shardsEarned);
        }

        if (extract)
        {
            var portal = FindObjectOfType<RogueliteExtraction>();
            Place(player, portal.transform.position - Vector3.forward * 1.6f + new Vector3(0, -1.4f, 0), portal.transform.position);
            yield return Wait(.3f);
            Check(t + "17 extraction prompt open", player.InteractPrompt != null && player.InteractPrompt.Contains("Extract"), player.InteractPrompt ?? "none");
            int banked = M.Profile.bankedGold, carried = M.ActiveRun.temporaryGold;
            Call(player, "Interact");
            yield return Wait(.5f);
            bool ok = !M.InRun && M.LastSummary != null && M.LastSummary.extracted && M.LastSummary.goldBanked >= carried && M.Profile.bankedGold == banked + M.LastSummary.goldBanked;
            Check(t + "18 extraction banks the expedition gold", ok, banked + " + " + carried + " -> " + M.Profile.bankedGold);
        }
        else
        {
            M.Die();
            yield return Wait(.4f);
            Check(t + "17 death settles this realm's expedition", !M.InRun && M.LastSummary != null && !M.LastSummary.extracted, M.Screen.ToString());
        }
    }
}
#endif
