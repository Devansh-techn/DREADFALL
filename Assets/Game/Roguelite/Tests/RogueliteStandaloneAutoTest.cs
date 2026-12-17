using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;

/// <summary>
/// Standalone (built player) autotest. Inert unless the executable is started with "-aiqg-autotest" or "-aiqg-verify".
/// SAFETY: it refuses to run unless Application.productName ends with "_QA" (the QA build's own product name, so its saves live in
/// LocalLow/&lt;company&gt;/&lt;product&gt;_QA and can never be the real save folder).
///   -aiqg-autotest : main menu, New Game, hub, Lost Kingdom expedition (fight, objectives, guardian, extraction), summary, equip,
///                    return to menu, quit. Screenshots and a report go to &lt;build folder&gt;/AutoTest/.
///   -aiqg-verify   : a second launch after the first one quit: Continue is offered and the banked progress, unlocked realm and
///                    equipment survived closing and reopening the game.
/// </summary>
public class RogueliteStandaloneAutoTest : MonoBehaviour
{
    private static string mode = "";
    private readonly List<string> lines = new List<string>();
    private int pass, fail;
    private string dir;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void MaybeStart()
    {
        foreach (string a in Environment.GetCommandLineArgs())
        {
            if (a == "-aiqg-autotest") mode = "autotest";
            if (a == "-aiqg-verify") mode = "verify";
        }
        if (mode == "") return;
        var go = new GameObject("__StandaloneAutoTest");
        DontDestroyOnLoad(go);
        go.AddComponent<RogueliteStandaloneAutoTest>();
    }

    private void Check(string id, bool ok, string detail)
    {
        if (ok) pass++; else fail++;
        lines.Add((ok ? "PASS  " : "FAIL  ") + id + "  " + detail);
    }

    private IEnumerator Shot(string name)
    {
        yield return null;
        yield return new WaitForEndOfFrame();
        var tex = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0, false);
        tex.Apply(false);
        File.WriteAllBytes(Path.Combine(dir, name + ".png"), MiniPng.Encode(tex.GetPixels32(), tex.width, tex.height));
        Destroy(tex);
        lines.Add("      screenshot " + name + ".png (" + Screen.width + "x" + Screen.height + ")");
    }

    private IEnumerator Wait(float s) { float end = Time.realtimeSinceStartup + s; while (Time.realtimeSinceStartup < end) yield return null; }
    private static RogueliteGameManager M { get { return RogueliteGameManager.Instance; } }

    private static void Place(ThirdPersonExplorer p, Vector3 pos, Vector3 look)
    {
        var cc = p.GetComponent<CharacterController>();
        cc.enabled = false; p.transform.position = pos; cc.enabled = true;
        Vector3 d = look - pos; d.y = 0;
        float yaw = d.sqrMagnitude > .001f ? Quaternion.LookRotation(d).eulerAngles.y : 0f;
        typeof(ThirdPersonExplorer).GetField("yaw", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(p, yaw);
        p.transform.rotation = Quaternion.Euler(0, yaw, 0);
    }

    private static void Call(object o, string m) { o.GetType().GetMethod(m, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance).Invoke(o, null); }

    private IEnumerator Start()
    {
        dir = Path.Combine(Path.GetDirectoryName(Application.dataPath), "AutoTest");
        Directory.CreateDirectory(dir);
        float t0 = Time.realtimeSinceStartup;
        lines.Add("Product: " + Application.productName + "   Version: " + Application.version + "   Unity " + Application.unityVersion);
        lines.Add("Save folder: " + RogueliteSaveService.RootPath);
        lines.Add("GPU: " + SystemInfo.graphicsDeviceName + "   Resolution: " + Screen.width + "x" + Screen.height + "   Quality: " + QualitySettings.names[QualitySettings.GetQualityLevel()]);
        bool safe = Application.productName.EndsWith("_QA", StringComparison.Ordinal) && RogueliteSaveService.RootPath.Contains(Application.productName);
        Check("SA00 save folder is the QA build's own folder", safe, RogueliteSaveService.RootPath);
        if (!safe) { Finish(t0); yield break; }
        yield return Wait(2.5f);
        IEnumerator steps = mode == "verify" ? Verify() : AutoTest();
        while (true)
        {
            object cur;
            try { if (!steps.MoveNext()) break; cur = steps.Current; }
            catch (Exception ex) { Check("ABORT", false, ex.GetType().Name + ": " + ex.Message); break; }
            yield return cur;
        }
        Finish(t0);
    }

    private void Finish(float t0)
    {
        string name = mode == "verify" ? "standalone-verify.txt" : "standalone-autotest.txt";
        string text = "AI Quest Generator - standalone " + mode + " (built player)\n" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "   " + (Time.realtimeSinceStartup - t0).ToString("F1") + " s\nPassed: " + pass + "   Failed: " + fail + "\n\n" + string.Join("\n", lines) + "\n";
        File.WriteAllText(Path.Combine(dir, name), text);
        Debug.Log(text);
        Application.Quit();
    }

    private IEnumerator AutoTest()
    {
        Check("SA01 main menu shown at launch", M != null && M.Screen == GameScreen.MainMenu, M != null ? M.Screen.ToString() : "no manager");
        yield return Shot("sa_01_main_menu");
        M.StartNewGame();
        yield return Wait(1.6f);
        var player = ThirdPersonExplorer.Active;
        Check("SA02 New Game enters the Sanctuary", M.Screen == GameScreen.Hub && player != null, M.Screen.ToString());
        yield return Shot("sa_02_hub");
        M.StartNewRun("LostKingdom");
        yield return Wait(2.5f);
        player = ThirdPersonExplorer.Active;
        Check("SA03 Lost Kingdom expedition (designed rooms)", M.InRun && M.ActiveRun.generatorVersion == 2 && player != null, M.InRun ? M.ActiveRun.roomsTotal + " rooms" : "not in run");
        if (!M.InRun) yield break;
        Place(player, new Vector3(0, .1f, 8f), new Vector3(0, 0, 20f));
        yield return Wait(1f);
        yield return Shot("sa_03_expedition");
        // Fight the nearest enemy with the real attack.
        RogueliteEnemy target = null; float best = 999f;
        foreach (var e in FindObjectsOfType<RogueliteEnemy>()) if (e.archetype != EnemyArchetype.Boss) { float d = Vector3.Distance(e.transform.position, player.transform.position); if (d < best) { best = d; target = e; } }
        int kills = M.ActiveRun.enemiesDefeated;
        float end = Time.realtimeSinceStartup + 15f;
        bool shot = false;
        while (target != null && !target.IsResolved && Time.realtimeSinceStartup < end)
        {
            target.enabled = false;
            Place(player, target.transform.position - Vector3.forward * 1.6f + Vector3.up * .1f, target.transform.position);
            yield return null;
            Call(player, "Attack");
            if (!shot) { shot = true; yield return Wait(.08f); yield return Shot("sa_04_combat"); }
            yield return Wait(player.Stats.swingTime + .05f);
        }
        Check("SA04 enemy defeated in the built game", M.ActiveRun.enemiesDefeated == kills + 1, kills + " -> " + M.ActiveRun.enemiesDefeated);
        foreach (var o in FindObjectsOfType<RogueliteObjective>()) o.Interact();
        Check("SA05 objectives completed", M.ActiveRun.objectivesDone == 3, M.ActiveRun.objectivesDone + "/3");
        RogueliteEnemy boss = null;
        foreach (var e in FindObjectsOfType<RogueliteEnemy>()) if (e.archetype == EnemyArchetype.Boss) boss = e;
        float bz = (M.ActiveRun.roomsTotal - 1) * RogueliteWorldBuilder.RoomSize;
        Place(player, new Vector3(0, .1f, bz - 6f), boss != null ? boss.transform.position : new Vector3(0, 0, bz));
        yield return Wait(1.2f);
        yield return Shot("sa_05_guardian");
        if (boss != null) boss.TakeDamage(boss.MaxHealth * 2);
        yield return Wait(.6f);
        Check("SA06 guardian defeated, extraction unlocked", M.ActiveRun.bossDefeated && M.ActiveRun.extractionUnlocked, RogueliteGameManager.UnlockRequirementText(M.ActiveRun));
        var portal = FindObjectOfType<RogueliteExtraction>();
        Place(player, portal.transform.position - Vector3.forward * 1.6f + new Vector3(0, -1.4f, 0), portal.transform.position);
        yield return Wait(.4f);
        Call(player, "Interact");
        yield return Wait(1.2f);
        Check("SA07 extraction banked and the summary is shown", !M.InRun && M.Screen == GameScreen.Summary && M.Profile.bankedGold > 0, "banked " + M.Profile.bankedGold);
        yield return Shot("sa_06_summary");
        M.CloseSummary();
        yield return Wait(.6f);
        Check("SA08 next realm unlocked", M.Profile.unlockedWorlds.Contains("InfernalArena"), string.Join(",", M.Profile.unlockedWorlds.ToArray()));
        if (M.Profile.stash.Count > 0) M.EquipItem(M.Profile.stash[0].uid);
        RogueliteMenus.Open(MenuPanel.Inventory);
        yield return Wait(.3f);
        yield return Shot("sa_07_inventory");
        RogueliteMenus.Open(MenuPanel.Character);
        yield return Wait(.3f);
        yield return Shot("sa_08_character");
        RogueliteMenus.Close();
        lines.Add("      state before quit: banked " + M.Profile.bankedGold + ", stash " + M.Profile.stash.Count + ", equipped weapon '" + M.Profile.equippedWeapon + "', realms " + M.Profile.unlockedWorlds.Count + ", xp " + M.Profile.totalXp);
        File.WriteAllText(Path.Combine(dir, "expected-after-restart.txt"), M.Profile.bankedGold + "\n" + M.Profile.stash.Count + "\n" + M.Profile.equippedWeapon + "\n" + M.Profile.unlockedWorlds.Count + "\n" + M.Profile.totalXp + "\n");
        M.ReturnToMainMenu();
        yield return Wait(1f);
        Check("SA09 back at the main menu with Continue available", M.Screen == GameScreen.MainMenu && M.HasSaveToContinue, M.Screen.ToString());
        yield return Shot("sa_09_main_menu_continue");
    }

    private IEnumerator Verify()
    {
        string expectedPath = Path.Combine(dir, "expected-after-restart.txt");
        Check("SV01 first run left its expectations", File.Exists(expectedPath), expectedPath);
        if (!File.Exists(expectedPath)) yield break;
        string[] exp = File.ReadAllLines(expectedPath);
        Check("SV02 main menu offers Continue after relaunch", M != null && M.Screen == GameScreen.MainMenu && M.HasSaveToContinue, M != null ? M.Screen.ToString() : "no manager");
        var p = M.Profile;
        Check("SV03 banked gold persisted", p.bankedGold.ToString() == exp[0], p.bankedGold + " vs " + exp[0]);
        Check("SV04 stash persisted", p.stash.Count.ToString() == exp[1], p.stash.Count + " vs " + exp[1]);
        Check("SV05 equipment persisted", p.equippedWeapon == exp[2], "'" + p.equippedWeapon + "' vs '" + exp[2] + "'");
        Check("SV06 unlocked realms persisted", p.unlockedWorlds.Count.ToString() == exp[3], p.unlockedWorlds.Count + " vs " + exp[3]);
        Check("SV07 XP persisted", p.totalXp.ToString() == exp[4], p.totalXp + " vs " + exp[4]);
        M.ContinueGame();
        yield return Wait(1.8f);
        Check("SV08 Continue enters the Sanctuary", M.Screen == GameScreen.Hub && ThirdPersonExplorer.Active != null, M.Screen.ToString());
        yield return Shot("sv_01_continue_hub");
        M.StartNewRun("InfernalArena");
        yield return Wait(2.5f);
        Check("SV09 the realm unlocked in the first session can be entered", M.InRun && M.ActiveRun.biome == "InfernalArena", M.InRun ? M.ActiveRun.biome : "no run");
        yield return Shot("sv_02_infernal_arena");
        M.Die();
        yield return Wait(1f);
        if (M.Screen == GameScreen.Summary) M.CloseSummary();
    }
}
