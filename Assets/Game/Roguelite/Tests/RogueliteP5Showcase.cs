#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;

/// <summary>
/// P5 vertical-slice capture (editor only, in-memory saves). Real Unity renders, never concept art:
///   stills  - P4 vs P5 hero in the same spot, P5 hero portraits, the Proving Grounds, and combat moments;
///   reel    - scripted fights rendered off-screen at 1280x720, 24 fps (Time.captureFramerate), one PNG sequence per scene,
///             encoded to MP4 afterwards outside Unity.
/// The fights use the real combat code (Attack, heavy/charge, guard/parry, dodge, execution, ability, ultimate) and the
/// real enemy AI. Output: TestResults/p5showcase (stills + p5-showcase.txt) and TestResults/p5reel/<scene>/f_####.png (deflate-compressed PNG frames, encoded to MP4 with ffmpeg outside Unity)
/// </summary>
public class RogueliteP5Showcase : MonoBehaviour
{
    public const string FlagKey = "AIQG_P5Showcase";
    private string dir, reelDir;
    private readonly StringBuilder report = new StringBuilder();
    private readonly List<string> errors = new List<string>();
    private bool finished;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void MaybeStart()
    {
        if (!UnityEditor.SessionState.GetBool(FlagKey, false)) return;
        UnityEditor.SessionState.SetBool(FlagKey, false);
        FieldInfo field = typeof(RogueliteSaveService).GetField("store", BindingFlags.NonPublic | BindingFlags.Static);
        if (field == null) { Debug.LogError("[P5Showcase] store field missing; aborted."); UnityEditor.EditorApplication.isPlaying = false; return; }
        field.SetValue(null, new RogueliteSaveStore(new InMemorySaveFileSystem(), "mem/AIQuestGenerator"));
        Application.runInBackground = true;
        RogueliteBootstrap.SkipMainMenu = true;
        var go = new GameObject("__P5Showcase");
        DontDestroyOnLoad(go);
        go.AddComponent<RogueliteP5Showcase>();
        if (FindObjectOfType<RogueliteBootstrap>() == null) go.AddComponent<RogueliteBootstrap>();
    }

    private void OnEnable() { Application.logMessageReceived += OnLog; }
    private void OnDisable() { Application.logMessageReceived -= OnLog; }
    private void OnLog(string m, string st, LogType t) { if (t == LogType.Error || t == LogType.Exception || t == LogType.Assert) errors.Add(t + ": " + m + (t == LogType.Exception && !string.IsNullOrEmpty(st) ? "  @ " + st.Split('\n')[0] : "")); }

    private static RogueliteGameManager M { get { return RogueliteGameManager.Instance; } }

    private IEnumerator Start()
    {
        IEnumerator steps = Capture();
        while (true)
        {
            object cur;
            try { if (!steps.MoveNext()) break; cur = steps.Current; }
            catch (Exception ex) { report.AppendLine("ABORT: " + ex.GetType().Name + ": " + ex.Message + "  @ " + (ex.StackTrace ?? "").Split('\n')[0].Trim()); break; }
            yield return cur;
        }
        if (!finished) Finish();
    }

    private void Finish()
    {
        finished = true;
        Time.captureFramerate = 0;
        Time.timeScale = 1f;
        report.AppendLine();
        report.AppendLine("Console errors/exceptions during capture: " + errors.Count);
        foreach (string e in errors) report.AppendLine("  " + e);
        File.WriteAllText(Path.Combine(dir, "p5-showcase.txt"), report.ToString());
        // The Game view is left maximized: restoring it while Play mode exits crashed the Editor once (native UIElements repaint).
        UnityEditor.EditorApplication.isPlaying = false;
    }

    // ================================================================== capture plan
    private IEnumerator Capture()
    {
        dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "TestResults", "p5showcase"));
        reelDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "TestResults", "p5reel"));
        Directory.CreateDirectory(dir); Directory.CreateDirectory(reelDir);
        yield return null; yield return null; yield return null;
        MaximizeGameView(true);
        yield return new WaitForSecondsRealtime(1.5f);
        var fs = RogueliteSaveService.Store != null ? RogueliteSaveService.Store.FileSystem : null;
        report.AppendLine("AI Quest Generator - P5 vertical slice capture (Play mode in the Unity Editor, in-memory saves)");
        report.AppendLine("Unity " + Application.unityVersion + "   " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "   GPU " + SystemInfo.graphicsDeviceName + "   Game view " + Screen.width + "x" + Screen.height);
        if (fs == null || fs.GetType() != typeof(InMemorySaveFileSystem)) { report.AppendLine("ABORT: saves are not isolated."); yield break; }
        yield return WaitFor(() => M != null && M.Screen == GameScreen.Hub && ThirdPersonExplorer.Active != null, 20f);

        // ---------------- before / after: the same spot in the Sanctuary, P4 knight then P5 warrior
        RogueliteCharacters.UseP5Hero = false;
        M.EnterHub();
        yield return WaitFor(() => M.Screen == GameScreen.Hub && ThirdPersonExplorer.Active != null, 20f);
        yield return Hero("a01_before_P4_hero_front", 200f, new Vector3(-1.2f, 1.55f, -2.4f));
        RogueliteCharacters.UseP5Hero = true;
        M.EnterHub();
        yield return WaitFor(() => M.Screen == GameScreen.Hub && ThirdPersonExplorer.Active != null && ThirdPersonExplorer.Active.GetComponentInChildren<RogueliteP5Hero>() != null, 20f);
        yield return Hero("a02_after_P5_hero_front", 200f, new Vector3(-1.2f, 1.55f, -2.4f));
        yield return Hero("a03_P5_hero_closeup", 200f, new Vector3(-0.55f, 1.65f, -1.25f), 1.45f);
        yield return Hero("a04_P5_hero_back", 200f, new Vector3(1.4f, 1.7f, 2.6f));
        yield return Hero("a05_P5_hero_side_guard", 290f, new Vector3(-1.6f, 1.4f, -1.6f), 1.1f, true);

        // ---------------- Proving Grounds
        M.EnterProvingGrounds();
        yield return WaitFor(() => RogueliteProvingGrounds.Active && ThirdPersonExplorer.Active != null, 20f);
        yield return Settle(1.0f);
        var p = ThirdPersonExplorer.Active;
        yield return Shot("b01_proving_grounds_overview", new Vector3(-5.5f, 3.6f, -6.5f), new Vector3(1.5f, 0.6f, 12f));
        yield return Shot("b02_proving_grounds_props", new Vector3(-1.5f, 1.7f, -5.5f), new Vector3(-6.2f, 0.9f, -1f));
        RogueliteWaveHorn.Wave = 3;
        FindObjectOfType<RogueliteWaveHorn>().Interact();
        Place(p, new Vector3(0, .1f, 3f), new Vector3(0, 0, 9f));
        yield return Settle(2.5f);
        yield return Shot("b03_orc_warband", p.transform.position + new Vector3(2.4f, 1.8f, -2.4f), new Vector3(0, 1.1f, 10f), false);
        yield return Perf("Proving Grounds (4 P5 enemies)");
        ClearEnemies();
        yield return Settle(0.3f);

        // ---------------- reel (scripted fights)
        IEnumerator reel = Reel();
        while (true)
        {
            object cur;
            try { if (!reel.MoveNext()) break; cur = reel.Current; }
            catch (Exception ex) { report.AppendLine("REEL ABORT: " + ex.GetType().Name + ": " + ex.Message + "  @ " + (ex.StackTrace ?? "").Split('\n')[0].Trim()); break; }
            yield return cur;
        }
        Time.captureFramerate = 0;
    }

    private IEnumerator Hero(string name, float yaw, Vector3 camOffset, float lookHeight = 1.0f, bool guard = false)
    {
        var p = ThirdPersonExplorer.Active;
        if (p == null) yield break;
        Place(p, new Vector3(0, .1f, -6.5f), new Vector3(0, 0, -6.5f) + Quaternion.Euler(0, yaw, 0) * Vector3.forward);
        if (guard) p.DebugGuard(true);
        yield return Settle(1.2f);
        Vector3 pp = p.transform.position;
        Vector3 cam = pp + Quaternion.Euler(0, yaw - 200f, 0) * camOffset;
        yield return Shot(name, cam, pp + Vector3.up * lookHeight);
        if (guard) p.DebugGuard(false);
    }

    // ================================================================== reel
    private const int RW = 1280, RH = 720, FPS = 24;
    private RenderTexture rt; private Texture2D tex; private string scene; private int frame, total;
    private Camera cam;

    private IEnumerator Reel()
    {
        cam = Camera.main;
        var follow = cam.GetComponent<RogueliteFollowCamera>();
        if (follow != null) follow.enabled = false;
        rt = new RenderTexture(RW, RH, 24) { antiAliasing = 4 };
        tex = new Texture2D(RW, RH, TextureFormat.RGB24, false);
        Time.captureFramerate = FPS;
        var p = ThirdPersonExplorer.Active;
        Func<Vector3> look = () => p.transform.position + Vector3.up * 1.1f;

        // 1. hero turntable and walk
        Begin("01_hero");
        Place(p, new Vector3(0, .1f, -1f), new Vector3(0, 0, 6f));
        for (int k = 0; k < FPS * 4; k++) { float a = k / (float)(FPS * 4) * 300f; yield return F(look() + Quaternion.Euler(0, a, 0) * new Vector3(0, 0.5f, 3.2f), look()); }
        var cc = p.GetComponent<CharacterController>();
        for (int k = 0; k < FPS * 2; k++) { cc.Move(p.transform.forward * 4.8f / FPS); yield return F(p.transform.position + p.transform.right * 3f + p.transform.forward * 1.5f + Vector3.up * 1.6f, look()); }
        End();

        // 2. light combo, heavy, charged
        Begin("02_combo_heavy_charge");
        p.DebugResetCombat();
        Place(p, new Vector3(0, .1f, 4f), new Vector3(0, 0, 10f));
        var e = Spawn(EnemyArchetype.Grunt, p.transform.position + p.transform.forward * 1.8f, 4000, false);
        yield return Hold(0.4f, () => Side(p, e), () => Mid(p, e));
        for (int i = 0; i < 4; i++)
        {
            p.DebugPressLight();
            yield return Hold(p.Stats.swingTime * p.Moves.light[i].recovery + 0.02f, () => Side(p, e), () => Mid(p, e));
            Keep(p, e);
        }
        yield return Hold(0.6f, () => Side(p, e), () => Mid(p, e));
        p.DebugHeavy(false);
        yield return Hold(1.1f, () => Front(p, e), () => Mid(p, e));
        Keep(p, e);
        p.DebugHeavy(true);
        yield return Hold(1.4f, () => Front(p, e), () => Mid(p, e));
        p.DebugReleaseHeavy();
        yield return Hold(1.3f, () => Front(p, e), () => Mid(p, e));
        End();

        // 3. parry and riposte against the live AI
        Begin("03_parry_riposte");
        Keep(p, e);
        p.DebugResetCombat();
        e.ClearStagger(); e.enabled = true;
        float until = Time.time + 6f; float parry0 = p.LastParryTime; bool down = false;
        while (Time.time < until && p.LastParryTime <= parry0)
        {
            if (!down && e.WindupProgress > 0.72f) { p.DebugGuard(true); down = true; }
            if (down && e.WindupProgress <= 0f && Time.time - p.GuardStartTime > 0.6f) { p.DebugGuard(false); down = false; }
            yield return F(Side(p, e), Mid(p, e));
        }
        yield return Hold(0.25f, () => Side(p, e), () => Mid(p, e));
        p.DebugGuard(false);
        p.DebugPressLight();
        yield return Hold(1.6f, () => Side(p, e), () => Mid(p, e));
        End();

        // 4. perfect dodge and counter against a brute
        Begin("04_perfect_dodge_counter");
        DestroyImmediate(e.gameObject);
        p.DebugResetCombat();
        Place(p, new Vector3(0, .1f, 4f), new Vector3(0, 0, 10f));
        var b = Spawn(EnemyArchetype.Brute, p.transform.position + p.transform.forward * 2.2f, 4000, true);
        until = Time.time + 8f; float pd0 = p.LastPerfectDodgeTime; bool dodged = false;
        while (Time.time < until && p.LastPerfectDodgeTime <= pd0)
        {
            if (!dodged && b.WindupProgress > 0.84f) { SetProp(p, "DashCharges", p.Stats.dashCharges); Invoke(p, "TryDodge", -p.transform.right); dodged = true; }
            if (dodged && b.WindupProgress <= 0f && Time.time - p.LastDodgeTime > 1f) dodged = false;
            yield return F(Front(p, b), Mid(p, b));
        }
        yield return Hold(ThirdPersonExplorer.DodgeDuration + 0.05f, () => Front(p, b), () => Mid(p, b));
        p.DebugPressLight();
        yield return Hold(1.8f, () => Side(p, b), () => Mid(p, b));
        End();

        // 5. stagger and execution
        Begin("05_execution");
        b.enabled = false;
        p.DebugResetCombat();
        Keep(p, b);
        b.Stagger(3f, false);
        yield return Hold(0.5f, () => Side(p, b), () => Mid(p, b));
        p.TryExecution();
        yield return Hold(2.2f, () => Close(p, b), () => Mid(p, b));
        End();

        // 6. ability and ultimate against a group
        Begin("06_ability_ultimate");
        DestroyImmediate(b.gameObject);
        p.DebugResetCombat();
        SetProp(p, "Stamina", p.MaxStamina);
        Place(p, new Vector3(0, .1f, 1.5f), new Vector3(0, 0, 10f));
        var o1 = Spawn(EnemyArchetype.Grunt, new Vector3(0.6f, 0, 7f), 4000, false);
        var o2 = Spawn(EnemyArchetype.Grunt, new Vector3(-1.2f, 0, 9f), 4000, false);
        var o3 = Spawn(EnemyArchetype.Skirmisher, new Vector3(2.2f, 0, 9.5f), 4000, false);
        yield return Hold(0.5f, () => Wide(p), look);
        p.TryAbility();
        yield return Hold(1.4f, () => Wide(p), look);
        p.DebugResetCombat();
        p.DebugFillUltimate();
        p.TryUltimate();
        yield return Hold(2.4f, () => Wide(p), look);
        End();

        // 7. Orc Warlord: phases, specials, staggers
        Begin("07_warlord");
        foreach (var x in new[] { o1, o2, o3 }) if (x != null) DestroyImmediate(x.gameObject);
        p.DebugResetCombat();
        SetProp(p, "Stamina", p.MaxStamina);
        Place(p, new Vector3(0, .1f, 3f), new Vector3(0, 0, 10f));
        var boss = Spawn(EnemyArchetype.Boss, new Vector3(0, 0, 10f), 950, true);
        float end = Time.time + 10f, nextPress = 0f;
        while (Time.time < end && boss != null && !boss.IsResolved)
        {
            // simple scripted fighter: guard the telegraphs, strike in between, execute when possible
            if (boss.WindupProgress > 0.7f && !p.IsGuarding) p.DebugGuard(true);
            else if (boss.WindupProgress <= 0f && p.IsGuarding && Time.time - p.GuardStartTime > 0.5f) p.DebugGuard(false);
            if (!p.IsGuarding && Time.time >= nextPress) { if (!p.TryExecution()) p.DebugPressLight(); nextPress = Time.time + 0.5f; }
            Vector3 to = boss.transform.position - p.transform.position; to.y = 0f;
            if (to.magnitude > 2.4f && !p.IsGuarding) cc.Move(to.normalized * 4f / FPS);
            yield return F(Boss(p, boss), (p.transform.position + boss.transform.position) * 0.5f + Vector3.up * 1.6f);
        }
        p.DebugGuard(false);
        End();

        Time.captureFramerate = 0;
        report.AppendLine("REEL: " + total + " frames at " + RW + "x" + RH + ", " + FPS + " fps in " + reelDir);
    }

    private void Keep(ThirdPersonExplorer p, RogueliteEnemy e)
    {
        if (e == null) return;
        Vector3 to = p.transform.position - e.transform.position; to.y = 0f;
        if (to.magnitude > 2.1f || to.magnitude < 1.2f) Place(p, e.transform.position + (to.sqrMagnitude > 0.01f ? to.normalized : -Vector3.forward) * 1.6f + Vector3.up * .1f, e.transform.position);
    }

    private static Vector3 Side(ThirdPersonExplorer p, RogueliteEnemy e) { Vector3 m = (p.transform.position + e.transform.position) * .5f; Vector3 d = e.transform.position - p.transform.position; d.y = 0; Vector3 s = Vector3.Cross(Vector3.up, d.normalized); return m - s * 4.2f + Vector3.up * 1.7f - d.normalized * 0.6f; }
    private static Vector3 Front(ThirdPersonExplorer p, RogueliteEnemy e) { Vector3 d = e.transform.position - p.transform.position; d.y = 0; d.Normalize(); return p.transform.position - d * 3.2f + Vector3.Cross(Vector3.up, d) * 1.6f + Vector3.up * 2.0f; }
    private static Vector3 Close(ThirdPersonExplorer p, RogueliteEnemy e) { Vector3 d = e.transform.position - p.transform.position; d.y = 0; d.Normalize(); return p.transform.position - Vector3.Cross(Vector3.up, d) * 2.6f + d * 0.4f + Vector3.up * 1.4f; }
    private static Vector3 Mid(ThirdPersonExplorer p, RogueliteEnemy e) { return (p.transform.position + (e != null ? e.transform.position : p.transform.position + p.transform.forward)) * .5f + Vector3.up * 1.15f; }
    private static Vector3 Wide(ThirdPersonExplorer p) { return p.transform.position + new Vector3(5f, 3.6f, -3f); }
    private static Vector3 Boss(ThirdPersonExplorer p, RogueliteEnemy b) { Vector3 d = b.transform.position - p.transform.position; d.y = 0; d.Normalize(); return p.transform.position - d * 4.5f + Vector3.Cross(Vector3.up, d) * 2.5f + Vector3.up * 2.6f; }

    private IEnumerator Hold(float seconds, Func<Vector3> camPos, Func<Vector3> camLook)
    {
        int n = Mathf.Max(1, Mathf.RoundToInt(seconds * FPS));
        for (int k = 0; k < n; k++) yield return F(camPos(), camLook());
    }

    private void Begin(string name) { scene = Path.Combine(reelDir, name); Directory.CreateDirectory(scene); frame = 0; }
    private void End() { report.AppendLine("REEL scene " + Path.GetFileName(scene) + ": " + frame + " frames"); total += frame; }

    private IEnumerator F(Vector3 camPos, Vector3 look)
    {
        yield return new WaitForEndOfFrame();
        cam.transform.position = camPos;
        cam.transform.LookAt(look);
        cam.targetTexture = rt;
        cam.Render();
        RenderTexture.active = rt;
        tex.ReadPixels(new Rect(0, 0, RW, RH), 0, 0, false);
        RenderTexture.active = null;
        cam.targetTexture = null;
        File.WriteAllBytes(Path.Combine(scene, "f_" + frame.ToString("0000") + ".png"), RogueliteShowcase.DeflatePng(tex.GetPixels32(), RW, RH));
        frame++;
    }

    // ================================================================== helpers
    private static RogueliteEnemy Spawn(EnemyArchetype type, Vector3 pos, int hp, bool ai)
    {
        pos.y = 0f;
        var e = RogueliteProvingGrounds.Spawn(type, pos, false, type == EnemyArchetype.Boss ? "Orc Warlord" : "Orc " + type);
        e.Configure(type, false, hp, type == EnemyArchetype.Boss ? 18 : type == EnemyArchetype.Brute ? 16 : 9, type == EnemyArchetype.Skirmisher ? 3.4f : 2.3f, 0, 0, 0, "", type == EnemyArchetype.Boss ? "Orc Warlord" : "Orc " + type);
        e.health = hp;
        e.enabled = ai;
        return e;
    }

    private static void ClearEnemies() { foreach (var e in FindObjectsOfType<RogueliteEnemy>()) Destroy(e.gameObject); }

    private IEnumerator WaitFor(Func<bool> cond, float seconds) { float end = Time.realtimeSinceStartup + seconds; while (!cond() && Time.realtimeSinceStartup < end) yield return null; yield return null; }
    private IEnumerator Settle(float seconds) { yield return null; yield return new WaitForSecondsRealtime(seconds); }

    private IEnumerator Shot(string name, Vector3 camPos, Vector3 lookAt, bool freezeFollow = true)
    {
        Camera c = Camera.main;
        if (c == null) yield break;
        var follow = c.GetComponent<RogueliteFollowCamera>();
        if (follow != null) follow.enabled = false;
        RogueliteCursor.SetUiMode(false);
        c.transform.position = camPos;
        c.transform.LookAt(lookAt);
        yield return null; yield return null;
        yield return new WaitForEndOfFrame();
        var t = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
        t.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0, false);
        t.Apply(false);
        File.WriteAllBytes(Path.Combine(dir, name + ".png"), MiniPng.Encode(t.GetPixels32(), t.width, t.height));
        Destroy(t);
        report.AppendLine("Screenshot " + name + ".png  (" + Screen.width + " x " + Screen.height + ")");
        if (follow != null && freezeFollow) follow.enabled = true;
    }

    private IEnumerator Perf(string label)
    {
        var times = new List<float>();
        float end = Time.realtimeSinceStartup + 3f;
        int batches = 0, tris = 0;
        while (Time.realtimeSinceStartup < end)
        {
            yield return null;
            times.Add(Time.unscaledDeltaTime * 1000f);
            batches = Mathf.Max(batches, UnityEditor.UnityStats.batches);
            tris = Mathf.Max(tris, UnityEditor.UnityStats.triangles);
        }
        times.Sort();
        float avg = 0; foreach (float x in times) avg += x; avg /= Mathf.Max(1, times.Count);
        float p95 = times.Count > 0 ? times[Mathf.Min(times.Count - 1, (int)(times.Count * 0.95f))] : 0;
        report.AppendLine(string.Format("PERF {0}: frames {1}  avg {2:F2} ms ({3:F0} fps)  p95 {4:F2} ms  batches {5}  tris {6}", label, times.Count, avg, 1000f / Mathf.Max(avg, .01f), p95, batches, tris));
    }

    private static void Place(ThirdPersonExplorer p, Vector3 pos, Vector3 look)
    {
        var cc = p.GetComponent<CharacterController>();
        cc.enabled = false; p.transform.position = pos; cc.enabled = true;
        Vector3 d = look - pos; d.y = 0;
        float yaw = d.sqrMagnitude > .001f ? Quaternion.LookRotation(d).eulerAngles.y : 0f;
        typeof(ThirdPersonExplorer).GetField("yaw", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(p, yaw);
        p.transform.rotation = Quaternion.Euler(0, yaw, 0);
    }

    private static void SetProp(object o, string name, object v) { o.GetType().GetProperty(name).SetValue(o, v, null); }
    private static void Invoke(object o, string method, params object[] args) { o.GetType().GetMethod(method, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance).Invoke(o, args); }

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
