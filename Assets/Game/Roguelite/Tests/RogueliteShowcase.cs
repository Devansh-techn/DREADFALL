#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;

/// <summary>
/// Editor-only showcase capture (compiled out of player builds). Started by "AI Quest Generator > Capture Showcase Screenshots".
/// SAVE SAFETY: like the smoke test, the save store is replaced by an InMemorySaveFileSystem before the game starts; nothing
/// under Application.persistentDataPath is touched. It saves real Game-view screenshots (PNG) and per-scene performance
/// (frame time, batches, triangles) to &lt;project&gt;/TestResults/showcase/.
/// </summary>
public class RogueliteShowcase : MonoBehaviour
{
    public const string FlagKey = "AIQG_Showcase";
    private string dir;
    private readonly StringBuilder report = new StringBuilder();
    private readonly List<string> errors = new List<string>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void MaybeStart()
    {
        if (!UnityEditor.SessionState.GetBool(FlagKey, false)) return;
        UnityEditor.SessionState.SetBool(FlagKey, false);
        FieldInfo field = typeof(RogueliteSaveService).GetField("store", BindingFlags.NonPublic | BindingFlags.Static);
        if (field == null) { Debug.LogError("[Showcase] RogueliteSaveService.store not found; aborted before the game started."); UnityEditor.EditorApplication.isPlaying = false; return; }
        field.SetValue(null, new RogueliteSaveStore(new InMemorySaveFileSystem(), "mem/AIQuestGenerator"));
        // The project setting runInBackground is off, so the Editor pauses Play mode whenever another window has focus.
        // Automated runs must keep going unattended: enable it for this Play session only (not saved to ProjectSettings).
        Application.runInBackground = true;
        RogueliteBootstrap.SkipMainMenu = true;   // the showcase starts in the hub; it captures designed levels (UseDesignedLevels stays true)
        var go = new GameObject("__Showcase");
        DontDestroyOnLoad(go);
        go.AddComponent<RogueliteShowcase>();
        if (FindObjectOfType<RogueliteBootstrap>() == null) go.AddComponent<RogueliteBootstrap>();
    }

    private void OnEnable() { Application.logMessageReceived += OnLog; }
    private void OnDisable() { Application.logMessageReceived -= OnLog; }
    private void OnLog(string m, string st, LogType t)
    {
        if (t == LogType.Error || t == LogType.Exception || t == LogType.Assert)
            errors.Add(t + ": " + m + (t == LogType.Exception && !string.IsNullOrEmpty(st) ? "  @ " + st.Split('\n')[0] : ""));
    }

    private bool finished;

    /// <summary>
    /// Runs the capture steps and catches any exception: it is reported (with its first stack frame) and the stage ends
    /// normally, instead of the coroutine dying silently and Play mode running until the pipeline watchdog stops it.
    /// </summary>
    private IEnumerator Start()
    {
        IEnumerator steps = Capture();
        while (true)
        {
            object cur;
            try { if (!steps.MoveNext()) break; cur = steps.Current; }
            catch (Exception ex)
            {
                report.AppendLine("ABORT: " + ex.GetType().Name + ": " + ex.Message + "  @ " + (ex.StackTrace ?? "").Split('\n')[0].Trim());
                break;
            }
            yield return cur;
        }
        if (!finished) Finish();
    }

    /// <summary>True when the expedition is still active; otherwise records why it ended (death, extraction) for this realm.</summary>
    private bool StillInRun(string biome, string step)
    {
        if (M != null && M.InRun) return true;
        report.AppendLine(biome + ": expedition ended before step '" + step + "'"
                          + (M != null && M.LastSummary != null ? " (" + (M.LastSummary.extracted ? "extracted" : "died") + ", reached room " + M.LastSummary.roomsReached + ")" : ""));
        return false;
    }

    private static RogueliteGameManager M { get { return RogueliteGameManager.Instance; } }

    private IEnumerator Capture()
    {
        dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "TestResults", "showcase"));
        Directory.CreateDirectory(dir);
        yield return null; yield return null; yield return null;
        MaximizeGameView(true);
        yield return new WaitForSecondsRealtime(1.5f);

        var fs = RogueliteSaveService.Store != null ? RogueliteSaveService.Store.FileSystem : null;
        report.AppendLine("AI Quest Generator - P4 showcase capture and performance (Play mode in the Unity Editor, in-memory saves)");
        report.AppendLine("Unity " + Application.unityVersion + "   " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        report.AppendLine("GPU: " + SystemInfo.graphicsDeviceName + " (" + SystemInfo.graphicsMemorySize + " MB, " + SystemInfo.graphicsDeviceType + ")");
        report.AppendLine("CPU: " + SystemInfo.processorType + "   RAM: " + SystemInfo.systemMemorySize + " MB");
        report.AppendLine("Save store: " + (fs != null ? fs.GetType().Name : "null"));
        report.AppendLine("Game view: " + Screen.width + " x " + Screen.height + "   Quality level: " + QualitySettings.names[QualitySettings.GetQualityLevel()]);
        report.AppendLine("Note: Editor Play-mode timings include editor overhead; a standalone build is faster.");
        report.AppendLine();
        if (fs == null || fs.GetType() != typeof(InMemorySaveFileSystem)) { report.AppendLine("ABORT: saves are not isolated."); Finish(); yield break; }

        // ---------------- hub
        yield return Settle(1.0f);
        yield return Shot("01_hub_overview", new Vector3(0, 10f, -15.5f), new Vector3(0, 2f, 4f));
        yield return Shot("02_hub_portals", new Vector3(0, 3.0f, 1.5f), new Vector3(0, 2.4f, 11f));
        yield return Shot("03_hub_crystal", new Vector3(5.5f, 2.2f, -6f), new Vector3(0, 2.8f, 0));
        var p = ThirdPersonExplorer.Active;
        if (p != null)
        {
            Vector3 pp = p.transform.position;
            p.transform.rotation = Quaternion.Euler(0, 200, 0);
            SetYaw(p, 200f);
            yield return Shot("04_hero_closeup", pp + new Vector3(-1.1f, 1.6f, -2.6f), pp + new Vector3(0, 1.15f, 0));
        }
        yield return Perf("Hub");

        // ---------------- menus and panels (in-memory profile: all realms opened and some loot added for the screenshots)
        foreach (string b in RogueliteSettlement.RealmOrder) if (!M.Profile.unlockedWorlds.Contains(b)) M.Profile.unlockedWorlds.Add(b);
        M.Profile.stash.Add(new ItemData { uid = "showcase:1", baseId = "greataxe", rarity = 3, level = 9 });
        M.Profile.stash.Add(new ItemData { uid = "showcase:2", baseId = "chain", rarity = 2, level = 7 });
        M.Profile.stash.Add(new ItemData { uid = "showcase:3", baseId = "ember", rarity = 4, level = 12 });
        M.Profile.totalXp = 950; M.Profile.RefreshDerived(); M.Profile.bankedGold = 640; M.Profile.ancientShards = 7;
        M.ReturnToMainMenu();
        yield return Settle(1.5f);
        yield return ShotFree("05_main_menu");
        M.EnterHub();
        yield return Settle(1.4f);
        RogueliteMenus.Open(MenuPanel.Inventory);
        yield return Settle(0.3f);
        yield return ShotFree("06_inventory");
        RogueliteMenus.Open(MenuPanel.Character);
        yield return Settle(0.3f);
        yield return ShotFree("07_character");
        RogueliteMenus.Close();
        yield return Settle(0.2f);

        // ---------------- six realms
        foreach (string biome in RogueliteWorldBuilder.BiomeIds)
        {
            M.StartNewRun(biome);
            yield return Settle(1.0f);
            if (!M.InRun) { report.AppendLine(biome + ": FAILED to start"); continue; }
            p = ThirdPersonExplorer.Active;
            string tag = biome;
            // corridor view from behind/above the player, into room 1
            Place(p, new Vector3(0.5f, 0.1f, 9f), new Vector3(0, 0, 30f));
            yield return Settle(0.3f);
            yield return Shot("10_" + tag + "_corridor", new Vector3(-2.2f, 3.6f, 4.5f), new Vector3(0.8f, 1.2f, 22f));
            // enemy close-up (AI paused for the shot)
            RogueliteEnemy enemy = Nearest(p.transform.position);
            if (enemy != null)
            {
                enemy.enabled = false;
                Vector3 e = enemy.transform.position;
                enemy.transform.rotation = Quaternion.Euler(0, 180, 0);
                yield return Shot("11_" + tag + "_enemy", e + new Vector3(1.4f, 1.9f, -3.3f), e + new Vector3(0, 1.2f, 0));
                // combat: player swings at the enemy; capture mid-swing with the hit flash and sparks
                Place(p, e + new Vector3(0, 0.1f, -1.8f), e);
                yield return Settle(0.2f);
                Call(p, "Attack");
                yield return new WaitForSeconds(0.09f);
                yield return Shot("12_" + tag + "_combat", e + new Vector3(-3.2f, 2.3f, -3.6f), e + new Vector3(0, 1.1f, -0.8f), false);
                enemy.enabled = true;
            }
            // performance with the normal follow camera at the start of room 1
            if (!StillInRun(tag, "performance")) { M.CloseSummary(); yield return Settle(0.5f); continue; }
            Place(p, new Vector3(0, 0.1f, 9f), new Vector3(0, 0, 30f));
            yield return Perf(tag);
            if (!StillInRun(tag, "guardian")) { M.CloseSummary(); yield return Settle(0.5f); continue; }

            // the realm guardian in its arena
            float bossZ = (M.ActiveRun.roomsTotal - 1) * RogueliteWorldBuilder.RoomSize;
            RogueliteEnemy boss = null;
            foreach (var en in FindObjectsOfType<RogueliteEnemy>()) if (en.archetype == EnemyArchetype.Boss) boss = en;
            if (boss != null)
            {
                boss.enabled = false;
                Place(p, new Vector3(0, 0.1f, bossZ - 5.5f), boss.transform.position);
                yield return Settle(0.3f);
                yield return Shot("13_" + tag + "_boss", new Vector3(2.5f, 3.2f, bossZ - 8.5f), boss.transform.position + Vector3.up * 2.2f, false);
                boss.enabled = true;
            }

            if (biome == "LostKingdom")
            {
                // A complete expedition: every objective, the guardian, the final chamber, extraction, then the summary screen.
                foreach (var o in FindObjectsOfType<RogueliteObjective>()) o.Interact();
                if (boss != null) boss.TakeDamage(100000);
                M.ReachRoom(M.ActiveRun.roomsTotal - 1);
                yield return Settle(0.3f);
                M.Extract();
                yield return Settle(1.0f);
                yield return ShotFree("14_summary_extracted");
                M.CloseSummary();
            }
            else
            {
                M.Die();
                yield return Settle(1.0f);
                if (biome == "InfernalArena") yield return ShotFree("15_summary_death");
                M.CloseSummary();
            }
            yield return Settle(0.5f);
        }
        // ---------------- P4 animation reel (frame sequences -> MP4 on the device). Run inline so an exception is reported
        // (and the capture ends normally) instead of silently killing a nested coroutine.
        IEnumerator reel = Reel();
        while (true)
        {
            object cur;
            try { if (!reel.MoveNext()) break; cur = reel.Current; }
            catch (Exception ex) { report.AppendLine("REEL ABORT: " + ex.GetType().Name + ": " + ex.Message + "  @ " + (ex.StackTrace ?? "").Split('\n')[0].Trim()); break; }
            yield return cur;
        }
        Time.captureFramerate = 0;
        report.AppendLine();
        report.AppendLine("Console errors/exceptions during capture: " + errors.Count);
        foreach (string e in errors) report.AppendLine("  " + e);
        Finish();
    }

    private void Finish()
    {
        finished = true;
        Time.captureFramerate = 0;
        string file = Path.Combine(dir, "showcase-performance.txt");
        File.WriteAllText(file, report.ToString());
        Debug.Log("[Showcase] Done. " + file + "\n" + report);
        MaximizeGameView(false);
        if (!UnityEditor.SessionState.GetBool("AIQG_AutoRun", false))
            UnityEditor.EditorUtility.DisplayDialog("Showcase capture", "Screenshots and performance report written to:\n" + dir, "OK");
        UnityEditor.EditorApplication.isPlaying = false;
    }

    private IEnumerator Settle(float seconds) { yield return null; yield return new WaitForSecondsRealtime(seconds); }

    /// <summary>Screenshot of whatever is on screen now (menus, panels, summaries), without moving the camera.</summary>
    private IEnumerator ShotFree(string name)
    {
        yield return null; yield return null;
        yield return new WaitForEndOfFrame();
        string path = Path.Combine(dir, name + ".png");
        var tex = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0, false);
        tex.Apply(false);
        File.WriteAllBytes(path, MiniPng.Encode(tex.GetPixels32(), tex.width, tex.height));
        Destroy(tex);
        report.AppendLine("Screenshot " + name + ".png  (" + Screen.width + " x " + Screen.height + ")");
    }

    private IEnumerator Shot(string name, Vector3 camPos, Vector3 lookAt, bool freezeFollow = true)
    {
        Camera cam = Camera.main;
        if (cam == null) yield break;
        var follow = cam.GetComponent<RogueliteFollowCamera>();
        if (follow != null) follow.enabled = false;
        RogueliteCursor.SetUiMode(false);
        cam.transform.position = camPos;
        cam.transform.LookAt(lookAt);
        yield return null; yield return null;
        yield return new WaitForEndOfFrame();
        string path = Path.Combine(dir, name + ".png");
        // ScreenCapture / ImageConversion modules are not part of this project's package set,
        // so read the back buffer and encode a PNG locally (no new dependency).
        var tex = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0, false);
        tex.Apply(false);
        File.WriteAllBytes(path, MiniPng.Encode(tex.GetPixels32(), tex.width, tex.height));
        Destroy(tex);
        yield return new WaitForSecondsRealtime(0.1f);
        report.AppendLine("Screenshot " + name + ".png  (" + Screen.width + " x " + Screen.height + ")");
        if (follow != null) follow.enabled = true;
    }

    private IEnumerator Perf(string label)
    {
        Camera cam = Camera.main;
        var follow = cam != null ? cam.GetComponent<RogueliteFollowCamera>() : null;
        if (follow != null) { follow.enabled = true; follow.SnapNextFrame(); }
        yield return new WaitForSecondsRealtime(0.5f);
        var times = new List<float>();
        float end = Time.realtimeSinceStartup + 3f;
        int batches = 0, tris = 0, setPass = 0;
        while (Time.realtimeSinceStartup < end)
        {
            yield return null;
            times.Add(Time.unscaledDeltaTime * 1000f);
            batches = Mathf.Max(batches, UnityEditor.UnityStats.batches);
            tris = Mathf.Max(tris, UnityEditor.UnityStats.triangles);
            setPass = Mathf.Max(setPass, UnityEditor.UnityStats.setPassCalls);
        }
        times.Sort();
        float avg = 0; foreach (float t in times) avg += t; avg /= Mathf.Max(1, times.Count);
        float p95 = times.Count > 0 ? times[Mathf.Min(times.Count - 1, (int)(times.Count * 0.95f))] : 0;
        report.AppendLine(string.Format("PERF {0,-18} frames {1,4}  avg {2,6:F2} ms ({3,5:F0} fps)  p95 {4,6:F2} ms  batches {5,5}  setpass {6,4}  tris {7,8}  | {8}",
            label, times.Count, avg, 1000f / Mathf.Max(avg, 0.01f), p95, batches, setPass, tris, RogueliteWorldBuilder.LastBuildStats));
    }

    private static void Place(ThirdPersonExplorer player, Vector3 position, Vector3 lookAt)
    {
        if (player == null) return;
        var cc = player.GetComponent<CharacterController>();
        cc.enabled = false; player.transform.position = position; cc.enabled = true;
        Vector3 d = lookAt - position; d.y = 0;
        float yaw = d.sqrMagnitude > 0.001f ? Quaternion.LookRotation(d).eulerAngles.y : 0f;
        SetYaw(player, yaw);
        player.transform.rotation = Quaternion.Euler(0, yaw, 0);
    }

    private static void SetYaw(ThirdPersonExplorer p, float yaw)
    {
        FieldInfo f = typeof(ThirdPersonExplorer).GetField("yaw", BindingFlags.NonPublic | BindingFlags.Instance);
        if (f != null) f.SetValue(p, yaw);
    }

    private static void Call(object target, string method)
    {
        MethodInfo m = target.GetType().GetMethod(method, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
        if (m != null) m.Invoke(target, null);
    }

    private static RogueliteEnemy Nearest(Vector3 from)
    {
        RogueliteEnemy best = null; float bd = float.MaxValue;
        foreach (var e in FindObjectsOfType<RogueliteEnemy>())
        {
            float d = (e.transform.position - from).sqrMagnitude;
            if (d < bd) { bd = d; best = e; }
        }
        return best;
    }

    // =====================================================================================  P4 animation reel
    // Frame sequences rendered off-screen at 854x480 with Time.captureFramerate = 24 (game time advances exactly 1/24 s per
    // captured frame, so the footage is smooth however long encoding takes). PNGs use real deflate compression (editor only).
    // The device turns each folder into an MP4 with ffmpeg. Inputs are driven through the real gameplay methods (Attack,
    // TryDodge, TakeDamage, boss specials) or by moving the CharacterController, never by editing rules.
    private const int ReelW = 854, ReelH = 480, ReelFps = 24;
    private RenderTexture reelRT;
    private Texture2D reelTex;
    private string reelDir;
    private int reelFrame;

    private IEnumerator Reel()
    {
        reelDir = Path.Combine(dir, "reel");
        Directory.CreateDirectory(reelDir);
        reelRT = new RenderTexture(ReelW, ReelH, 24) { antiAliasing = 4 };
        reelTex = new Texture2D(ReelW, ReelH, TextureFormat.RGB24, false);
        Time.captureFramerate = ReelFps;
        int total = 0;
        if (M.InRun) { M.Die(); M.CloseSummary(); }
        if (M.Screen != GameScreen.Hub) M.EnterHub();
        // Wait for the hub world (and its player) to finish building and stay stable.
        for (int w = 0; w < 120 && (M.Screen != GameScreen.Hub || ThirdPersonExplorer.Active == null); w++) yield return new WaitForSeconds(0.1f);
        yield return new WaitForSeconds(1.5f);
        var p = ThirdPersonExplorer.Active;
        Camera cam = Camera.main;
        if (p == null || cam == null) { report.AppendLine("REEL: no player/camera"); yield break; }
        var follow = cam.GetComponent<RogueliteFollowCamera>();
        if (follow != null) follow.enabled = false;
        var cc = p.GetComponent<CharacterController>();
        // A clear lane across the south of the sanctuary (away from the dais, stations and braziers), facing +X.
        Vector3 start = new Vector3(-7f, 0.1f, -5f);

        // ---- A: locomotion (idle, walk, run, strafe, backwards, stop)
        Place(p, start, start + Vector3.right);
        yield return Begin("A_hero_locomotion");
        float[] dur = { 1.2f, 1.6f, 1.6f, 1.3f, 1.3f, 1.4f, 1.2f };
        Vector3[] dirs = { Vector3.zero, Vector3.forward, Vector3.forward, Vector3.left, Vector3.right, Vector3.back, Vector3.zero };
        float[] spd = { 0f, 2.0f, 5.5f, 5.0f, 5.0f, 3.0f, 0f };
        for (int seg = 0; seg < dur.Length; seg++)
            for (float t = 0; t < dur[seg]; t += 1f / ReelFps)
            {
                cc.Move(p.transform.TransformDirection(dirs[seg]) * spd[seg] / ReelFps);
                yield return Frame(cam, p.transform.position + p.transform.right * 3.6f + Vector3.up * 1.6f + p.transform.forward * 0.6f, p.transform.position + Vector3.up * 1.0f);
            }
        total += End();

        // ---- B: jump and four dodge rolls
        Place(p, start, start + Vector3.right);
        yield return Begin("B_hero_jump_dodge");
        for (int k = 0; k < 6; k++) yield return Frame(cam, Side(p), Look(p));
        SetField(p, "velocity", new Vector3(0, Mathf.Sqrt(p.jumpHeight * -2f * p.gravity), 0));
        for (int k = 0; k < 34; k++) yield return Frame(cam, Side(p), Look(p));
        foreach (Vector3 d in new[] { Vector3.forward, Vector3.back, Vector3.left, Vector3.right })
        {
            SetProp(p, "DashCharges", 3); SetProp(p, "Stamina", 100f);
            Invoke(p, "TryDodge", p.transform.TransformDirection(d));
            for (int k = 0; k < 22; k++) yield return Frame(cam, Side(p), Look(p));
        }
        total += End();

        // ---- C: attack combos, one clip set per weapon class (visual weapon + swing timing of that weapon)
        foreach (string w in new[] { "longsword", "daggers", "spear", "greataxe", "warhammer" })
        {
            Place(p, start, start + Vector3.right);
            if (p.Stats != null) { p.Stats.weaponBaseId = w; p.Stats.swingTime = RogueliteItems.Bases[w].swingTime; }
            yield return Begin("C_combo_" + w);
            for (int k = 0; k < 8; k++) yield return Frame(cam, Front(p), Look(p));
            for (int hit = 0; hit < 3; hit++)
            {
                SetProp(p, "Stamina", 100f); SetField(p, "attackCooldown", 0f);
                Invoke(p, "Attack");
                float wait = (p.Stats != null ? p.Stats.swingTime : .45f) + 0.08f;
                for (float t = 0; t < wait; t += 1f / ReelFps) yield return Frame(cam, Front(p), Look(p));
            }
            for (int k = 0; k < 18; k++) yield return Frame(cam, Front(p), Look(p));
            total += End();
        }
        p.RefreshStats();

        // ---- D: hub fly-through (crystal, portals, sanctuary)
        yield return Begin("D_hub_flythrough");
        for (int k = 0; k < ReelFps * 8; k++)
        {
            float a = (200f + k * 0.9f) * Mathf.Deg2Rad;
            yield return Frame(cam, new Vector3(Mathf.Cos(a) * 9f, 3.2f + Mathf.Sin(k * 0.02f) * 0.6f, Mathf.Sin(a) * 9f), new Vector3(0, 2.4f, 0));
        }
        total += End();

        // ---- E: combat against a regular enemy, then F: a realm guardian (specials, phases, death), per sample realms
        foreach (string biome in new[] { "LostKingdom", "InfernalArena" })
        {
            M.StartNewRun(biome);
            yield return new WaitForSeconds(1f);
            for (int w = 0; w < 60 && ThirdPersonExplorer.Active == null; w++) yield return new WaitForSeconds(0.1f);
            if (!M.InRun) { report.AppendLine("REEL: " + biome + " did not start"); continue; }
            p = ThirdPersonExplorer.Active; cc = p.GetComponent<CharacterController>();
            if (follow != null) follow.enabled = false;
            RogueliteEnemy enemy = Nearest(new Vector3(0, 0, 15f));
            if (enemy != null)
            {
                foreach (var other in FindObjectsOfType<RogueliteEnemy>()) if (other != enemy) other.enabled = false;
                Vector3 e = enemy.transform.position;
                Place(p, e + new Vector3(0, 0.1f, -2.6f), e);
                yield return Begin("E_combat_" + biome);
                for (int k = 0; k < ReelFps * 3; k++) yield return Frame(cam, Combat(p, enemy), Mid(p, enemy));   // the enemy winds up and strikes
                for (int hit = 0; hit < 8 && enemy != null && !enemy.IsResolved; hit++)
                {
                    SetProp(p, "Stamina", 100f); SetField(p, "attackCooldown", 0f);
                    if (enemy != null) { Vector3 to = enemy.transform.position - p.transform.position; to.y = 0; SetYaw(p, Quaternion.LookRotation(to).eulerAngles.y); }
                    Invoke(p, "Attack");
                    for (int k = 0; k < 14; k++) yield return Frame(cam, enemy != null ? Combat(p, enemy) : Side(p), enemy != null ? Mid(p, enemy) : Look(p));
                }
                for (int k = 0; k < ReelFps * 2; k++) yield return Frame(cam, Side(p), Look(p));   // death collapse
                total += End();
            }
            RogueliteEnemy boss = null;
            foreach (var en in FindObjectsOfType<RogueliteEnemy>()) if (en.archetype == EnemyArchetype.Boss) boss = en;
            if (boss != null)
            {
                foreach (var other in FindObjectsOfType<RogueliteEnemy>()) if (other != boss) other.enabled = false;
                Vector3 b = boss.transform.position;
                Place(p, b + new Vector3(0, 0.1f, -7f), b);
                yield return Begin("F_boss_" + biome);
                Vector3 camPos = new Vector3(Mathf.Clamp(b.x + 2.5f, -5f, 5f), 3.0f, b.z - 9f);   // inside the arena, behind the hero
                for (int k = 0; k < ReelFps * 2; k++) yield return Frame(cam, camPos, b + Vector3.up * 2.2f);
                foreach (string sp in new[] { "BeginSlam", "BeginVolley", "BeginCharge" })
                {
                    if (boss == null || boss.IsResolved) break;
                    if (sp == "BeginCharge") Invoke(boss, sp, p.transform.position - boss.transform.position); else Invoke(boss, sp);
                    for (int k = 0; k < ReelFps * 2.2f; k++) yield return Frame(cam, camPos, (boss != null ? boss.transform.position : b) + Vector3.up * 2f);
                    SetProp(p, "Health", 0); SetField(p, "health", p.MaxHealth);   // keep the hero alive for the footage
                }
                for (int ph = 0; ph < 2 && boss != null && !boss.IsResolved; ph++)
                {
                    boss.TakeDamage(Mathf.CeilToInt(boss.MaxHealth * (ph == 0 ? .42f : .3f)));
                    for (int k = 0; k < ReelFps * 2; k++) yield return Frame(cam, camPos, (boss != null ? boss.transform.position : b) + Vector3.up * 2f);
                }
                if (boss != null && !boss.IsResolved) boss.TakeDamage(boss.MaxHealth * 2);
                for (int k = 0; k < ReelFps * 4; k++) yield return Frame(cam, camPos, b + Vector3.up * 1.5f);
                total += End();
            }
            if (M.InRun) { M.Die(); yield return new WaitForSeconds(0.5f); M.CloseSummary(); }
            yield return new WaitForSeconds(0.5f);
        }

        // ---- G: a short dolly through every realm's first rooms (environment footage)
        foreach (string biome in RogueliteWorldBuilder.BiomeIds)
        {
            M.StartNewRun(biome);
            yield return new WaitForSeconds(1f);
            if (!M.InRun) continue;
            foreach (var en in FindObjectsOfType<RogueliteEnemy>()) en.enabled = false;
            yield return Begin("G_realm_" + biome);
            for (int k = 0; k < ReelFps * 5; k++)
            {
                float z = -4f + k * 0.18f;
                yield return Frame(cam, new Vector3(Mathf.Sin(k * 0.03f) * 2.5f, 2.4f, z), new Vector3(0, 1.6f, z + 8f));
            }
            total += End();
            M.Die(); yield return new WaitForSeconds(0.5f); M.CloseSummary(); yield return new WaitForSeconds(0.3f);
        }
        Time.captureFramerate = 0;
        if (follow != null) follow.enabled = true;
        cam.targetTexture = null;
        report.AppendLine("REEL: " + total + " frames at " + ReelW + "x" + ReelH + ", " + ReelFps + " fps, in " + reelDir);
    }

    private string reelScene;
    private IEnumerator Begin(string scene) { reelScene = Path.Combine(reelDir, scene); Directory.CreateDirectory(reelScene); reelFrame = 0; yield return null; }
    private int End() { report.AppendLine("REEL scene " + Path.GetFileName(reelScene) + ": " + reelFrame + " frames"); return reelFrame; }

    private IEnumerator Frame(Camera cam, Vector3 camPos, Vector3 look)
    {
        yield return new WaitForEndOfFrame();
        cam.transform.position = camPos;
        cam.transform.LookAt(look);
        cam.targetTexture = reelRT;
        cam.Render();
        RenderTexture.active = reelRT;
        reelTex.ReadPixels(new Rect(0, 0, ReelW, ReelH), 0, 0, false);
        RenderTexture.active = null;
        cam.targetTexture = null;
        File.WriteAllBytes(Path.Combine(reelScene, "f_" + reelFrame.ToString("0000") + ".png"), DeflatePng(reelTex.GetPixels32(), ReelW, ReelH));
        reelFrame++;
    }

    private static Vector3 Look(ThirdPersonExplorer p) { return p.transform.position + Vector3.up * 1.0f; }
    private static Vector3 Side(ThirdPersonExplorer p) { return p.transform.position + p.transform.right * 3.8f + Vector3.up * 1.5f + p.transform.forward * 0.8f; }
    private static Vector3 Front(ThirdPersonExplorer p) { return p.transform.position + p.transform.forward * 3.4f + p.transform.right * 1.8f + Vector3.up * 1.5f; }
    private static Vector3 Mid(ThirdPersonExplorer p, RogueliteEnemy e) { return (p.transform.position + e.transform.position) * 0.5f + Vector3.up * 1.1f; }
    private static Vector3 Combat(ThirdPersonExplorer p, RogueliteEnemy e)
    {
        Vector3 a = p.transform.position, b = e.transform.position, d = (b - a); d.y = 0;
        Vector3 side = Vector3.Cross(Vector3.up, d.normalized);
        Vector3 c = (a + b) * 0.5f + side * 3.2f + Vector3.up * 2.4f - d.normalized * 1.2f;
        c.x = Mathf.Clamp(c.x, -5.8f, 5.8f);   // stay inside the room walls
        return c;
    }

    private static void SetField(object o, string name, object v)
    {
        FieldInfo f = o.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
        if (f != null) f.SetValue(o, v);
    }
    private static void SetProp(object o, string name, object v)
    {
        PropertyInfo pi = o.GetType().GetProperty(name, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
        if (pi != null && pi.GetSetMethod(true) != null) pi.GetSetMethod(true).Invoke(o, new[] { v });
    }
    private static void Invoke(object o, string method, params object[] args)
    {
        foreach (MethodInfo m in o.GetType().GetMethods(BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance))
            if (m.Name == method && m.GetParameters().Length == args.Length) { m.Invoke(o, args); return; }
    }

    /// <summary>PNG with real deflate compression (System.IO.Compression; editor-only code).</summary>
    internal static byte[] DeflatePng(Color32[] px, int w, int h)
    {
        int stride = w * 3 + 1;
        byte[] raw = new byte[stride * h];
        for (int y = 0; y < h; y++)
        {
            int src = (h - 1 - y) * w, dst = y * stride;
            raw[dst++] = 0;
            for (int x = 0; x < w; x++) { Color32 c = px[src + x]; raw[dst++] = c.r; raw[dst++] = c.g; raw[dst++] = c.b; }
        }
        var z = new MemoryStream();
        z.WriteByte(0x78); z.WriteByte(0x9C);
        using (var ds = new System.IO.Compression.DeflateStream(z, System.IO.Compression.CompressionLevel.Fastest, true)) ds.Write(raw, 0, raw.Length);
        uint a = 1, b = 0;
        for (int i = 0; i < raw.Length; i++) { a = (a + raw[i]) % 65521; b = (b + a) % 65521; }
        uint adler = (b << 16) | a;
        z.WriteByte((byte)(adler >> 24)); z.WriteByte((byte)(adler >> 16)); z.WriteByte((byte)(adler >> 8)); z.WriteByte((byte)adler);
        var ms = new MemoryStream();
        ms.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, 0, 8);
        var ihdr = new byte[13];
        BeW(ihdr, 0, (uint)w); BeW(ihdr, 4, (uint)h); ihdr[8] = 8; ihdr[9] = 2;
        ChunkW(ms, "IHDR", ihdr); ChunkW(ms, "IDAT", z.ToArray()); ChunkW(ms, "IEND", new byte[0]);
        return ms.ToArray();
    }
    private static void BeW(byte[] d, int o, uint v) { d[o] = (byte)(v >> 24); d[o + 1] = (byte)(v >> 16); d[o + 2] = (byte)(v >> 8); d[o + 3] = (byte)v; }
    private static uint[] crcT;
    private static void ChunkW(Stream s, string type, byte[] data)
    {
        if (crcT == null) { crcT = new uint[256]; for (uint n = 0; n < 256; n++) { uint c = n; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1; crcT[n] = c; } }
        var len = new byte[4]; BeW(len, 0, (uint)data.Length); s.Write(len, 0, 4);
        byte[] t = Encoding.ASCII.GetBytes(type); s.Write(t, 0, 4); s.Write(data, 0, data.Length);
        uint crc = 0xFFFFFFFFu;
        foreach (byte x in t) crc = crcT[(crc ^ x) & 0xFF] ^ (crc >> 8);
        foreach (byte x in data) crc = crcT[(crc ^ x) & 0xFF] ^ (crc >> 8);
        crc ^= 0xFFFFFFFFu;
        var c4 = new byte[4]; BeW(c4, 0, crc); s.Write(c4, 0, 4);
    }

    private static void MaximizeGameView(bool on)
    {
        try
        {
            Type t = typeof(UnityEditor.Editor).Assembly.GetType("UnityEditor.GameView");
            if (t == null) return;
            var w = UnityEditor.EditorWindow.GetWindow(t, false, null, false);
            if (w != null) w.maximized = on;
        }
        catch (Exception) { }
    }
}

#endif
