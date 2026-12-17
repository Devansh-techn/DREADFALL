#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;

/// <summary>
/// Automated Play-mode gameplay test of the 3D roguelite (editor only; compiled out of player builds).
/// Started by "AI Quest Generator > Run 3D Gameplay Smoke Test" (RoguelitePlayMenu), which sets a SessionState flag and enters Play mode.
///
/// SAVE SAFETY: before the game manager exists, the save store is replaced by an InMemorySaveFileSystem, so the whole
/// run reads and writes memory only. Nothing under Application.persistentDataPath is read, created, changed or deleted.
/// No save code is modified: the private RogueliteSaveService.store field is set by reflection for this Play session only.
///
/// It drives the real components (portals, player, enemies, chests, extraction, death) and checks the profile and
/// run values after each step. Player input is simulated by placing the player and calling the same private methods
/// the keyboard and mouse call (Attack, Interact). Results: <project>/TestResults/p1-gameplay-smoke.txt
/// </summary>
public class RogueliteGameplaySmokeTest : MonoBehaviour
{
    public const string FlagKey = "AIQG_P1_GameplaySmokeTest";

    private readonly List<string> lines = new List<string>();
    private readonly List<string> unexpectedErrors = new List<string>();
    private int passed, failed;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void MaybeStart()
    {
        if (!UnityEditor.SessionState.GetBool(FlagKey, false)) return;
        UnityEditor.SessionState.SetBool(FlagKey, false);

        // Isolate saves BEFORE anything can touch the disk store.
        FieldInfo field = typeof(RogueliteSaveService).GetField("store", BindingFlags.NonPublic | BindingFlags.Static);
        if (field == null) { Debug.LogError("[SmokeTest] RogueliteSaveService.store not found; test aborted without starting the game."); UnityEditor.EditorApplication.isPlaying = false; return; }
        field.SetValue(null, new RogueliteSaveStore(new InMemorySaveFileSystem(), "mem/AIQuestGenerator"));
        // The project setting runInBackground is off, so the Editor pauses Play mode whenever another window has focus.
        // Automated runs must keep going unattended: enable it for this Play session only (not saved to ProjectSettings).
        Application.runInBackground = true;
        // The P1/P2 smoke suite checks the original corridor flow (hub start, P1 corridor levels). The complete game is covered by
        // RogueliteFullGameTest; legacy mode keeps these 48 checks exactly as accepted for P2.
        RogueliteBootstrap.SkipMainMenu = true;
        RogueliteGameManager.UseDesignedLevels = false;

        var go = new GameObject("__GameplaySmokeTest");
        DontDestroyOnLoad(go);
        go.AddComponent<RogueliteGameplaySmokeTest>();
        if (UnityEngine.Object.FindObjectOfType<RogueliteBootstrap>() == null) go.AddComponent<RogueliteBootstrap>();
    }

    private void OnEnable() { Application.logMessageReceived += OnLog; }
    private void OnDisable() { Application.logMessageReceived -= OnLog; }

    private void OnLog(string message, string stack, LogType type)
    {
        if (type == LogType.Exception || type == LogType.Error || type == LogType.Assert)
            unexpectedErrors.Add(type + ": " + message);
    }

    private void Check(string id, bool ok, string detail)
    {
        if (ok) passed++; else failed++;
        string line = (ok ? "PASS  " : "FAIL  ") + id + "  " + detail;
        lines.Add(line);
        if (ok) Debug.Log("[SmokeTest] " + line); else Debug.LogWarning("[SmokeTest] " + line);
    }

    private static T Find<T>() where T : UnityEngine.Object { return UnityEngine.Object.FindObjectOfType<T>(); }
    private static int Count<T>() where T : UnityEngine.Object { return UnityEngine.Object.FindObjectsOfType<T>().Length; }
    private static RogueliteGameManager M { get { return RogueliteGameManager.Instance; } }

    private static void Call(object target, string method)
    {
        MethodInfo m = target.GetType().GetMethod(method, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
        if (m == null) throw new MissingMethodException(target.GetType().Name, method);
        m.Invoke(target, null);
    }

    private static void Place(ThirdPersonExplorer player, Vector3 position, Vector3 lookAt)
    {
        var cc = player.GetComponent<CharacterController>();
        cc.enabled = false;
        player.transform.position = position;
        cc.enabled = true;
        Vector3 dir = lookAt - position; dir.y = 0f;
        float yaw = dir.sqrMagnitude > 0.001f ? Quaternion.LookRotation(dir).eulerAngles.y : 0f;
        FieldInfo yawField = typeof(ThirdPersonExplorer).GetField("yaw", BindingFlags.NonPublic | BindingFlags.Instance);
        if (yawField == null) throw new MissingFieldException("ThirdPersonExplorer", "yaw");
        yawField.SetValue(player, yaw);
        player.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
    }

    private void CheckSingletons(string id)
    {
        Check(id + " singletons", Count<RogueliteGameManager>() == 1 && Count<RogueliteHUD>() == 1 && Count<RogueliteWorldRoot>() == 1
            && Count<ThirdPersonExplorer>() == 1 && Count<Camera>() == 1 && Count<RogueliteBootstrap>() == 1,
            "managers=" + Count<RogueliteGameManager>() + " huds=" + Count<RogueliteHUD>() + " worldRoots=" + Count<RogueliteWorldRoot>()
            + " players=" + Count<ThirdPersonExplorer>() + " cameras=" + Count<Camera>() + " bootstraps=" + Count<RogueliteBootstrap>());
    }

    private float started;
    private bool reported;

    private IEnumerator Start()
    {
        started = Time.realtimeSinceStartup;
        yield return null; yield return null; yield return null;
        // Drive the steps by hand so an exception in any step is recorded as a FAIL and the report is still written.
        IEnumerator steps = RunSteps();
        // Game-time limit (the steps need about 60 s of game time). The editor slows Play mode down a lot while another
        // window is in front, so real time is only a generous backstop.
        float gameDeadline = Time.time + 180f;
        float realDeadline = Time.realtimeSinceStartup + 900f;
        while (true)
        {
            object current;
            try
            {
                if (!steps.MoveNext()) break;
                current = steps.Current;
            }
            catch (Exception ex)
            {
                Check("ABORT exception", false, ex.GetType().Name + ": " + ex.Message + " | " + FirstStackLine(ex));
                break;
            }
            if (Time.time > gameDeadline) { Check("ABORT timeout", false, "the test did not finish within 180 s of game time"); break; }
            if (Time.realtimeSinceStartup > realDeadline) { Check("ABORT timeout", false, "the test did not finish within 15 minutes of real time"); break; }
            yield return current;
        }
        WriteReport("complete");
        if (!UnityEditor.SessionState.GetBool("AIQG_AutoRun", false))
            UnityEditor.EditorUtility.DisplayDialog("3D gameplay smoke test", passed + " passed, " + failed + " failed.\n\nReport: " + ReportPath, "OK");
        UnityEditor.EditorApplication.isPlaying = false;
    }

    private static string FirstStackLine(Exception ex)
    {
        string st = ex.StackTrace ?? "";
        int nl = st.IndexOf('\n');
        return (nl > 0 ? st.Substring(0, nl) : st).Trim();
    }

    private static string ReportPath { get { return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "TestResults", "p1-gameplay-smoke.txt")); } }

    // Play mode stopped early (or the editor quit): still leave evidence.
    private void OnDestroy() { if (!reported) WriteReport("INTERRUPTED before completion"); }

    private void WriteReport(string state)
    {
        if (reported) return;
        reported = true;
        lines.Insert(0, "Unexpected Console errors/exceptions: " + unexpectedErrors.Count);
        foreach (string e in unexpectedErrors) lines.Insert(1, "  " + e);
        if (unexpectedErrors.Count > 0) failed++;
        string header = "AI Quest Generator - P1 3D gameplay smoke test (Play mode, in-memory saves)\n"
                      + "Unity " + Application.unityVersion + "   " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "   "
                      + (Time.realtimeSinceStartup - started).ToString("F1") + " s real, " + Time.time.ToString("F1") + " s game\n"
                      + "Passed: " + passed + "   Failed: " + failed + "\n";
        header += "State: " + state + "\n\n";
        string report = header + string.Join("\n", lines) + "\n";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, report);
        }
        catch (Exception ex) { Debug.LogError("[SmokeTest] Could not write the report: " + ex.Message + "\n" + report); }
        Debug.Log("[SmokeTest] " + passed + " passed, " + failed + " failed (" + state + "). Report: " + ReportPath + "\n" + report);
    }

    private IEnumerator RunSteps()
    {
        // ---------------------------------------------------------------- startup and hub
        Check("S1 manager created", M != null, "RogueliteGameManager.Instance " + (M != null ? "exists" : "is null"));
        if (M == null) yield break;
        var fsType = RogueliteSaveService.Store != null && RogueliteSaveService.Store.FileSystem != null ? RogueliteSaveService.Store.FileSystem.GetType() : null;
        FieldInfo rootField = typeof(RogueliteSaveStore).GetField("root", BindingFlags.NonPublic | BindingFlags.Instance);
        string storeRoot = rootField != null && RogueliteSaveService.Store != null ? rootField.GetValue(RogueliteSaveService.Store) as string : null;
        Check("S2 saves are isolated in memory", fsType == typeof(InMemorySaveFileSystem) && storeRoot != null && storeRoot.StartsWith("mem/"),
            "store file system = " + (fsType != null ? fsType.Name : "null") + ", root = " + (storeRoot ?? "null"));
        if (fsType != typeof(InMemorySaveFileSystem)) { Check("S3 abort", false, "saves are NOT isolated: stopping before any gameplay"); yield break; }
        if (M.Profile == null) { Check("S4 profile", false, "no profile loaded"); yield break; }
        Check("H1 hub built", Find<RogueliteWorldRoot>() != null && !M.InRun, "world root present, not in a run");
        CheckSingletons("H2");
        ThirdPersonExplorer player = ThirdPersonExplorer.Active;
        if (player == null) { Check("H3 player", false, "no ThirdPersonExplorer in the hub"); yield break; }
        Check("H3 player", player != null && player.GetComponent<CharacterController>() != null && player.transform.Find("PlayerVisual") != null && player.weaponPivot != null,
            "ThirdPersonExplorer + CharacterController + model + weapon");
        Camera cam = Camera.main;
        var follow = cam != null ? cam.GetComponent<RogueliteFollowCamera>() : null;
        Check("H4 camera", follow != null && follow.target != null && follow.target.parent == player.transform, "Main Camera follows the player's pivot");
        if (follow == null || follow.target == null) yield break;
        yield return new WaitForSeconds(0.3f);
        Check("H5 camera framing", cam != null && Vector3.Distance(cam.transform.position, follow.target.position) > 1f && Vector3.Distance(cam.transform.position, follow.target.position) < 6f,
            "camera " + (cam != null ? Vector3.Distance(cam.transform.position, follow.target.position).ToString("F2") : "?") + " m from the pivot");
        HubPortal[] portals = UnityEngine.Object.FindObjectsOfType<HubPortal>();
        var biomes = new HashSet<string>();
        foreach (var p in portals) biomes.Add(p.biome);
        Check("H6 six world gates", portals.Length == 6 && biomes.Count == 6, portals.Length + " gates, " + biomes.Count + " distinct worlds");
        Check("H7 lighting", Count<Light>() >= 1 && RenderSettings.fogColor.a > 0.99f, Count<Light>() + " lights, opaque fog colour");

        // Walk-up prompt and E at the Lost Kingdom gate (the real interaction selection).
        HubPortal gate = null;
        foreach (var p in portals) if (p.biome == "LostKingdom") gate = p;
        if (gate == null) { Check("H8 gate", false, "no Lost Kingdom gate"); yield break; }
        Vector3 gatePos = gate.transform.position; gatePos.y = 0f;
        Vector3 inFront = gatePos + (-gatePos.normalized) * 1.6f;
        Place(player, inFront + Vector3.up * 0.1f, gatePos);
        yield return new WaitForSeconds(0.3f);
        Check("H8 gate prompt", player.InteractPrompt != null && player.InteractPrompt.Contains("Lost Kingdom"), "prompt: " + (player.InteractPrompt ?? "(none)"));
        Call(player, "Interact");
        yield return null; yield return null;

        // ---------------------------------------------------------------- expedition
        Check("E1 expedition started", M.InRun && M.ActiveRun.biome == "LostKingdom" && M.ActiveRun.roomsTotal == 7, M.InRun ? ("biome " + M.ActiveRun.biome + ", rooms " + M.ActiveRun.roomsTotal) : "not in a run");
        if (!M.InRun) yield break;
        CheckSingletons("E2");
        player = ThirdPersonExplorer.Active;
        if (player == null) { Check("E2b player", false, "no player in the expedition"); yield break; }
        RogueliteEnemy[] enemies = UnityEngine.Object.FindObjectsOfType<RogueliteEnemy>();
        RogueliteChest[] chests = UnityEngine.Object.FindObjectsOfType<RogueliteChest>();
        Check("E3 world contents", enemies.Length > 0 && chests.Length > 0 && Find<RogueliteExtraction>() != null && player.GetComponent<RogueliteRoomTracker>() != null,
            enemies.Length + " enemies, " + chests.Length + " chests, extraction portal, room tracker");
        bool idsOk = true;
        foreach (var e in enemies) if (string.IsNullOrEmpty(e.rewardId) || !e.rewardId.StartsWith("E:")) idsOk = false;
        foreach (var c in chests) if (string.IsNullOrEmpty(c.rewardId) || !c.rewardId.StartsWith("C:")) idsOk = false;
        Check("E4 stable reward ids", idsOk, "every enemy has E:*, every chest has C:*");
        Check("E5 extraction locked at start", !M.ActiveRun.extractionUnlocked && M.ActiveRun.roomIndex == 0, "room " + (M.ActiveRun.roomIndex + 1) + "/7");

        // Enemy idle: nobody aggroes from across the map in the first second.
        Vector3[] before = new Vector3[enemies.Length];
        for (int i = 0; i < enemies.Length; i++) before[i] = enemies[i].transform.position;
        Place(player, new Vector3(0, 0.1f, -4f), new Vector3(0, 0, 10));
        yield return new WaitForSeconds(1.0f);
        int movedFar = 0;
        for (int i = 0; i < enemies.Length; i++)
            if (enemies[i] != null && (enemies[i].transform.position - player.transform.position).magnitude > 14f && Vector3.Distance(before[i], enemies[i].transform.position) > 0.2f) movedFar++;
        Check("A1 no aggro from afar", movedFar == 0, movedFar + " distant enemies moved");

        // Enemy AI: approach, stay on the ground, telegraph, hit the player.
        RogueliteEnemy target = Nearest(enemies, player.transform.position);
        if (target == null) { Check("A0 enemy", false, "no enemy to test"); yield break; }
        Vector3 ePos = target.transform.position;
        int hpBefore = player.Health;
        // Approach from a side with a clear line to the enemy (this step tests chasing and attacking; obstacles are A6).
        Vector3 approach = ClearApproach(ePos, 5.5f);
        Place(player, ePos + approach * 5.5f + new Vector3(0, 0.1f, 0), ePos);
        float startDist = Flat(target.transform.position - player.transform.position);
        float minY = 99f, maxY = -99f;
        for (float t = 0; t < 4.5f; t += Time.deltaTime)
        {
            if (target == null) break;
            minY = Mathf.Min(minY, target.transform.position.y); maxY = Mathf.Max(maxY, target.transform.position.y);
            yield return null;
        }
        float endDist = target != null ? Flat(target.transform.position - player.transform.position) : 0f;
        Check("A2 enemy chases", endDist < startDist - 1f, "distance " + startDist.ToString("F1") + " -> " + endDist.ToString("F1") + " m");
        Check("A3 enemy stays on the ground", Mathf.Abs(minY) < 0.05f && Mathf.Abs(maxY) < 0.05f, "y range " + minY.ToString("F2") + " .. " + maxY.ToString("F2"));
        Check("A4 enemy attack lands", player.Health < hpBefore && (hpBefore - player.Health) % RogueliteEnemy.AttackDamage == 0,
            "health " + hpBefore + " -> " + player.Health + " (8 per hit)");
        Check("A5 run health saved", M.ActiveRun.currentHealth == player.Health, "run currentHealth " + M.ActiveRun.currentHealth);

        // A6: an obstacle straight between the enemy and the player. The enemy must work its way round it and reach attack range.
        if (target != null)
        {
            Vector3 e6 = target.transform.position;
            Vector3 dir6 = ClearApproach(e6, 6f);
            GameObject wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wall.name = "SmokeTest_Obstacle";
            Transform worldRoot = RogueliteFeedback.WorldRoot();
            if (worldRoot != null) wall.transform.SetParent(worldRoot, true);
            wall.transform.position = e6 + dir6 * 2.6f + Vector3.up * 0.9f;
            wall.transform.rotation = Quaternion.LookRotation(dir6, Vector3.up);
            wall.transform.localScale = new Vector3(1.6f, 1.8f, 0.6f);   // chest/ruin-sized block facing the enemy
            Physics.SyncTransforms();
            Place(player, e6 + dir6 * 5.5f + new Vector3(0, 0.1f, 0), e6);
            float best6 = float.MaxValue;
            Vector3 start6 = target.transform.position;
            for (float t = 0; t < 8f && target != null; t += Time.deltaTime)
            {
                best6 = Mathf.Min(best6, Flat(target.transform.position - player.transform.position));
                if (best6 <= target.attackRange) break;
                yield return null;
            }
            Check("A6 enemy gets round an obstacle", best6 <= (target != null ? target.attackRange : 1.9f), "closest approach " + best6.ToString("F2") + " m (attack range 1.9 m); enemy moved " + (target != null ? Flat(target.transform.position - start6).ToString("F2") : "?") + " m");
            Destroy(wall);
            yield return null;
        }

        // A7 (deterministic): an enemy stands in a U-shaped pocket whose closed end faces the player, so straight and sideways
        // moves are all blocked. It must back out of the pocket and go round to reach attack range. The site is the middle of the
        // starting room; props there are set aside for the measurement. A CLONE of the test enemy is used (fresh state, its own spawn
        // point) and destroyed afterwards, so nothing the later checks use is changed.
        if (target != null)
        {
            Vector3 c7 = new Vector3(0f, 0f, -2.5f);
            Vector3 f7 = Vector3.forward;                             // towards the player
            Vector3 r7 = Vector3.right;
            Transform worldRoot7 = RogueliteFeedback.WorldRoot();
            var trap = new List<GameObject>();
            var setAside = new List<Collider>();
            foreach (var col in UnityEngine.Object.FindObjectsOfType<Collider>())
            {
                if (!col.enabled || col.GetComponentInParent<ThirdPersonExplorer>() != null || col.GetComponentInParent<RogueliteEnemy>() != null) continue;
                if (col.gameObject.name.StartsWith("Room")) continue;      // floor, walls, gates, end caps stay
                Vector3 cp = col.bounds.center;
                if (cp.z > -7.5f && cp.z < 7.5f && Mathf.Abs(cp.x) < 7.2f) { col.enabled = false; setAside.Add(col); }
            }
            Func<Vector3, Vector3, GameObject> block = (pos, size) =>
            {
                GameObject b7 = GameObject.CreatePrimitive(PrimitiveType.Cube);
                b7.name = "SmokeTest_Pocket";
                if (worldRoot7 != null) b7.transform.SetParent(worldRoot7, true);
                b7.transform.position = pos + Vector3.up * 0.9f;
                b7.transform.rotation = Quaternion.LookRotation(f7, Vector3.up);
                b7.transform.localScale = size;
                trap.Add(b7);
                return b7;
            };
            block(c7 + f7 * 1.0f, new Vector3(2.8f, 1.8f, 0.4f));                      // closed end, between enemy and player
            block(c7 + r7 * 1.15f - f7 * 0.4f, new Vector3(0.4f, 1.8f, 2.4f));         // right side
            block(c7 - r7 * 1.15f - f7 * 0.4f, new Vector3(0.4f, 1.8f, 2.4f));         // left side
            Physics.SyncTransforms();
            Vector3 playerBack7 = player.transform.position;
            GameObject cloneGo = Instantiate(target.gameObject, c7, Quaternion.LookRotation(f7), target.transform.parent);
            cloneGo.name = "SmokeTest_PocketEnemy";
            var clone = cloneGo.GetComponent<RogueliteEnemy>();
            clone.enabled = true;
            Place(player, c7 + f7 * 4.5f + new Vector3(0, 0.1f, 0), c7);
            float best7 = float.MaxValue, nextTrace = 0f;
            var trace = new List<string>();
            MethodInfo freeM = typeof(RogueliteEnemy).GetMethod("FreeDistance", BindingFlags.NonPublic | BindingFlags.Instance);
            Func<string, object> fld = n => { var fi = typeof(RogueliteEnemy).GetField(n, BindingFlags.NonPublic | BindingFlags.Instance); return fi != null ? fi.GetValue(clone) : "?"; };
            Func<Vector3, float, float> probe = (d, len) => { object[] a = { d, len, Vector3.zero }; return (float)freeM.Invoke(clone, a); };
            for (float t = 0; t < 14f && clone != null; t += Time.deltaTime)
            {
                best7 = Mathf.Min(best7, Flat(clone.transform.position - player.transform.position));
                if (best7 <= clone.attackRange) break;
                if (t >= nextTrace && trace.Count < 12)
                {
                    nextTrace = t + 0.25f;
                    Vector3 toP = player.transform.position - clone.transform.position; toP.y = 0; toP.Normalize();
                    Vector3 left = Vector3.Cross(Vector3.up, toP);
                    trace.Add("t" + t.ToString("F2") + " p" + clone.transform.position.ToString("F2") + " paths " + clone.PathsPlanned + " det " + ((float)fld("detourUntil")).ToString("F1")
                        + " since " + ((float)fld("progressSince")).ToString("F1") + " fwd " + probe(toP, 1f).ToString("F2") + " back " + probe(-toP, 3f).ToString("F2")
                        + " L " + probe(left, 3f).ToString("F2") + " R " + probe(-left, 3f).ToString("F2"));
                }
                yield return null;
            }
            bool ok7 = best7 <= 1.9f;
            Check("A7 enemy backs out of a dead-end pocket and reaches the player", ok7,
                  "closest approach " + best7.ToString("F2") + " m; enemy moved " + (clone != null ? Flat(clone.transform.position - c7).ToString("F2") : "?") + " m"
                  + (ok7 ? "" : " | trace: " + string.Join(" ; ", trace.ToArray())));
            // Restore: clone and test site removed, room contents re-enabled, player back where it was.
            if (cloneGo != null) Destroy(cloneGo);
            foreach (var b7 in trap) Destroy(b7);
            foreach (var col in setAside) if (col != null) col.enabled = true;
            Place(player, playerBack7, target != null ? target.transform.position : playerBack7 + Vector3.forward);
            yield return null;
            yield return null;
        }

        // Combat: two sword hits kill (35 + 35 vs 70), the reward is paid once, the enemy is removed.
        if (target == null) { Check("C0 enemy", false, "the test enemy disappeared before combat"); yield break; }
        // Test isolation: enemies from neighbouring rooms can follow the player and stand inside the sword arc; park them far away
        // so C1-C3 measure exactly one enemy (the sword legitimately hits every enemy inside its arc).
        foreach (var other in UnityEngine.Object.FindObjectsOfType<RogueliteEnemy>())
            if (other != target) { other.enabled = false; other.transform.position += new Vector3(0, 0, 400f); }
        int xp0 = M.Profile.totalXp, gold0 = M.ActiveRun.temporaryGold, kills0 = M.ActiveRun.enemiesDefeated;
        Place(player, target.transform.position + new Vector3(0, 0.1f, -1.2f), target.transform.position);
        int enemyHp0 = target.health;
        Call(player, "Attack");
        if (target == null) { Check("C1 sword hit", false, "enemy vanished after one hit"); yield break; }
        Check("C1 sword hit (enemy touching the player)", target.health == enemyHp0 - 35, "enemy health " + enemyHp0 + " -> " + target.health);
        yield return new WaitForSeconds(0.5f);   // attack cooldown is 0.45 s
        if (target != null) Place(player, target.transform.position + new Vector3(0, 0.1f, -1.2f), target.transform.position);
        Call(player, "Attack");
        yield return null; yield return null;
        Check("C2 enemy defeated and removed", target == null, target == null ? "destroyed" : "still present (health " + target.health + ")");
        Check("C3 enemy reward", M.Profile.totalXp == xp0 + RogueliteEnemy.RewardXp && M.ActiveRun.temporaryGold == gold0 + RogueliteEnemy.RewardGold && M.ActiveRun.enemiesDefeated == kills0 + 1,
            "XP +" + (M.Profile.totalXp - xp0) + ", unbanked gold +" + (M.ActiveRun.temporaryGold - gold0) + ", kills +" + (M.ActiveRun.enemiesDefeated - kills0));

        // Chest: E in front of it opens it once and pays 20 XP and 35..80 gold.
        RogueliteChest chest = Nearest(chests, player.transform.position);
        if (chest == null) { Check("C4 chest", false, "no chest to test"); yield break; }
        int xp1 = M.Profile.totalXp, gold1 = M.ActiveRun.temporaryGold;
        Vector3 cPos = chest.transform.position; cPos.y = 0f;
        Place(player, cPos + new Vector3(0, 0.1f, -1.5f), cPos);
        yield return new WaitForSeconds(0.2f);
        Check("C4 chest prompt", player.InteractPrompt == "[E] Open chest", "prompt: " + (player.InteractPrompt ?? "(none)"));
        Call(player, "Interact");
        int chestGold = M.ActiveRun.temporaryGold - gold1;
        Check("C5 chest opened and paid", chest.IsOpen && M.Profile.totalXp == xp1 + RogueliteChest.RewardXp && chestGold >= 35 && chestGold <= 80 && M.ActiveRun.chestsOpened >= 1,
            "open=" + chest.IsOpen + ", XP +" + (M.Profile.totalXp - xp1) + ", gold +" + chestGold);
        Transform lid = chest.transform.Find("LidPivot");
        Check("C6 chest lid opened", lid != null && Quaternion.Angle(lid.localRotation, Quaternion.identity) > 90f, lid != null ? "lid angle " + Quaternion.Angle(lid.localRotation, Quaternion.identity).ToString("F0") : "no lid");
        int gold2 = M.ActiveRun.temporaryGold;
        Call(player, "Interact");
        Check("C7 opened chest pays nothing more", M.ActiveRun.temporaryGold == gold2, "gold unchanged after a second E");

        // Extraction refuses before the final chamber.
        RogueliteExtraction exit = Find<RogueliteExtraction>();
        if (exit == null) { Check("X0 extraction", false, "no extraction portal"); yield break; }
        exit.Interact();
        yield return null;
        Check("X1 extraction locked before the final room", M.InRun, "still in the expedition");

        // Room progression through physical position (RogueliteRoomTracker).
        for (int room = 1; room < 7; room++)
        {
            Place(player, new Vector3(-5.5f, 0.1f, room * RogueliteWorldBuilder.RoomSize - 5f), new Vector3(-5.5f, 0, room * RogueliteWorldBuilder.RoomSize + 10f));
            yield return null; yield return null;
        }
        Check("R1 room progression", M.ActiveRun.roomIndex == 6 && M.ActiveRun.extractionUnlocked, "room " + (M.ActiveRun.roomIndex + 1) + "/7, extraction " + (M.ActiveRun.extractionUnlocked ? "open" : "locked"));

        // Extract: unbanked gold is banked exactly once, back to the hub.
        int banked0 = M.Profile.bankedGold, carried = M.ActiveRun.temporaryGold, xpBeforeExtract = M.Profile.totalXp;
        Vector3 xPos = exit.transform.position; xPos.y = 0f;
        Place(player, xPos + new Vector3(0, 0.1f, -2.2f), xPos);
        yield return new WaitForSeconds(0.3f);
        Check("X2 extraction prompt", player.InteractPrompt != null && player.InteractPrompt.Contains("Extract"), "prompt: " + (player.InteractPrompt ?? "(none)"));
        Call(player, "Interact");
        yield return null; yield return null;
        Check("X3 extraction banks gold once", !M.InRun && M.Profile.bankedGold == banked0 + carried && M.Profile.totalXp == xpBeforeExtract,
            "banked " + banked0 + " -> " + M.Profile.bankedGold + " (carried " + carried + "), XP unchanged");
        CheckSingletons("X4 back in hub");
        exit.Interact();   // stale portal from the destroyed world
        Check("X5 repeated extraction pays nothing", M.Profile.bankedGold == banked0 + carried, "banked gold unchanged");

        // ---------------------------------------------------------------- death
        M.StartNewRun("FrozenWasteland");
        yield return null; yield return null;
        Check("D1 second world", M.InRun && M.ActiveRun.biome == "FrozenWasteland", M.InRun ? "Frozen Wasteland started" : "not started");
        player = ThirdPersonExplorer.Active;
        if (player == null) { Check("D1b player", false, "no player in the second world"); yield break; }
        RogueliteEnemy victim = Nearest(UnityEngine.Object.FindObjectsOfType<RogueliteEnemy>(), player.transform.position);
        if (victim == null) { Check("D1c enemy", false, "no enemy in the second world"); yield break; }
        Place(player, victim.transform.position + new Vector3(0, 0.1f, -1.2f), victim.transform.position);
        victim.TakeDamage(35); victim.TakeDamage(35);
        yield return null;
        int xpBeforeDeath = M.Profile.totalXp, bankedBeforeDeath = M.Profile.bankedGold, lostGold = M.ActiveRun.temporaryGold;
        player.TakeDamage(1000);
        yield return null; yield return null;
        Check("D2 death returns to hub", !M.InRun && Find<RogueliteWorldRoot>() != null, M.InRun ? "still in run" : "hub rebuilt");
        Check("D3 death keeps XP, loses unbanked gold", M.Profile.totalXp == xpBeforeDeath && M.Profile.bankedGold == bankedBeforeDeath,
            "XP " + xpBeforeDeath + " -> " + M.Profile.totalXp + ", banked " + bankedBeforeDeath + " -> " + M.Profile.bankedGold + ", lost " + lostGold);
        Check("D4 Lost Cache", M.Profile.lostCache.present == (lostGold >= 4), "cache present=" + M.Profile.lostCache.present + " (" + M.Profile.lostCache.gold + " gold)");
        CheckSingletons("D5 after death");
        Check("D6 player restored", ThirdPersonExplorer.Active != null && ThirdPersonExplorer.Active.Health == ThirdPersonExplorer.Active.MaxHealth, "hub player health " + (ThirdPersonExplorer.Active != null ? ThirdPersonExplorer.Active.Health.ToString() : "?"));

        // ---------------------------------------------------------------- every world builds
        foreach (string biome in RogueliteWorldBuilder.BiomeIds)
        {
            M.StartNewRun(biome);
            yield return null; yield return null;
            bool ok = M.InRun && M.ActiveRun.biome == biome && UnityEngine.Object.FindObjectsOfType<RogueliteEnemy>().Length > 0 && Find<RogueliteExtraction>() != null;
            Check("W " + biome, ok, ok ? "built" : "failed to build");
            if (M.InRun) { M.Die(); yield return null; yield return null; }
        }
        CheckSingletons("W end");
        Check("P1 profile counters", M.Profile.stats != null, "level " + M.Profile.level + ", lifetime XP " + M.Profile.totalXp + ", banked " + M.Profile.bankedGold);
    }

    private static float Flat(Vector3 v) { v.y = 0f; return v.magnitude; }

    /// <summary>A horizontal direction from 'from' along which nothing solid (except enemies and the player) lies within 'distance'.</summary>
    private static Vector3 ClearApproach(Vector3 from, float distance)
    {
        Vector3[] dirs = { Vector3.back, Vector3.forward, Vector3.left, Vector3.right,
                           new Vector3(-1, 0, -1).normalized, new Vector3(1, 0, -1).normalized, new Vector3(-1, 0, 1).normalized, new Vector3(1, 0, 1).normalized };
        foreach (Vector3 d in dirs)
        {
            bool clear = true;
            foreach (RaycastHit h in Physics.SphereCastAll(from + Vector3.up * 1.0f, 0.5f, d, distance + 0.5f, Physics.AllLayers, QueryTriggerInteraction.Ignore))
            {
                if (h.distance <= 0f) continue;
                if (h.collider.GetComponentInParent<RogueliteEnemy>() != null || h.collider.GetComponentInParent<ThirdPersonExplorer>() != null) continue;
                clear = false; break;
            }
            if (clear) return d;
        }
        return Vector3.back;
    }

    private static T Nearest<T>(T[] items, Vector3 from) where T : Component
    {
        T best = null; float bestD = float.MaxValue;
        foreach (T it in items)
        {
            if (it == null) continue;
            float d = Flat(it.transform.position - from);
            if (d < bestD) { bestD = d; best = it; }
        }
        return best;
    }
}
#endif
