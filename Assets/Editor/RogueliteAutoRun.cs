#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// One-click validation pipeline for the development copy, so the whole validation runs without further input once the project
/// is open (the remote desktop control was unreliable: windows lost focus, the task switcher appeared, clicks were refused).
///
/// Runs ONLY when both files exist next to the Assets folder: QA_ISOLATED_SAVES.txt (the dev/QA copy marker) and AUTORUN_TESTS.txt.
/// Stages, each with its own report in TestResults/:
///   0 isolation check (guarded QA store + dev product name; aborts everything otherwise)
///   1 M2 save tests            2 complete-game system tests     3 P1/P2 gameplay smoke test (Play mode, in-memory saves)
///   4 complete-game play test (Play mode)   5 showcase screenshots + performance (Play mode)
///   6 QA standalone build (product name AIQuestGenerator3D_QA)  7 standalone autotest + restart/persistence check
/// Console errors and warnings are counted per stage. Summary: TestResults/AUTORUN_SUMMARY.txt. The trigger file is renamed when done.
/// Menu: AI Quest Generator > Run Full Validation Pipeline (starts it manually).
/// </summary>
[InitializeOnLoad]
public static class RogueliteAutoRun
{
    public const string ActiveKey = "AIQG_AutoRun";
    private const string StageKey = "AIQG_AutoRun_Stage";
    private const string ModeKey = "AIQG_AutoRun_Mode";
    private const string LogKey = "AIQG_AutoRun_Log";
    private static int errors, warnings;
    private static readonly List<string> errorSamples = new List<string>();
    private static System.Diagnostics.Process process;
    private static int processStage;
    private static double waitUntil;

    private static string ProjectRoot { get { return Path.GetFullPath(Path.Combine(Application.dataPath, "..")); } }
    private static string Trigger { get { return Path.Combine(ProjectRoot, "AUTORUN_TESTS.txt"); } }
    private static string SummaryPath { get { return Path.Combine(ProjectRoot, "TestResults", "AUTORUN_SUMMARY.txt"); } }

    private const string PlayStartKey = "AIQG_AutoRun_PlayStart";
    private const string PlayLimitKey = "AIQG_AutoRun_PlayLimit";
    private static double nextFileCheck;
    private static string RefreshTrigger { get { return Path.Combine(ProjectRoot, "REFRESH_REQUEST.txt"); } }

    static RogueliteAutoRun()
    {
        Application.logMessageReceived += OnLog;
        EditorApplication.playModeStateChanged += OnPlayMode;
        EditorApplication.update -= Watch;
        EditorApplication.update += Watch;
        if (!SessionState.GetBool(ActiveKey, false))
        {
            if (File.Exists(Trigger) && File.Exists(Path.Combine(ProjectRoot, "QA_ISOLATED_SAVES.txt")))
            {
                SessionState.SetBool(ActiveKey, true);
                SessionState.SetInt(StageKey, 0);
                SessionState.SetString(LogKey, "");
                EditorApplication.delayCall += () => Schedule(5.0);
            }
            return;
        }
        // Domain reload in the middle of the pipeline (entering/leaving Play mode): continue when back in edit mode.
        if (!EditorApplication.isPlayingOrWillChangePlaymode) EditorApplication.delayCall += () => Schedule(2.0);
    }

    [MenuItem("AI Quest Generator/Run Full Validation Pipeline", false, 50)]
    public static void StartFromMenu()
    {
        if (!File.Exists(Path.Combine(ProjectRoot, "QA_ISOLATED_SAVES.txt"))) { EditorUtility.DisplayDialog("Validation pipeline", "Only available in the dev/QA copy (QA_ISOLATED_SAVES.txt missing).", "OK"); return; }
        SessionState.SetBool(ActiveKey, true);
        SessionState.SetInt(StageKey, 0);
        SessionState.SetString(LogKey, "");
        Schedule(1.0);
    }

    private static void OnLog(string m, string s, LogType t)
    {
        if (!SessionState.GetBool(ActiveKey, false)) return;
        if (t == LogType.Error || t == LogType.Exception || t == LogType.Assert)
        {
            errors++;
            if (errorSamples.Count < 20) errorSamples.Add(t + ": " + m + (t == LogType.Exception && !string.IsNullOrEmpty(s) ? "  @ " + s.Split('\n')[0] : ""));
        }
        else if (t == LogType.Warning) warnings++;
    }

    private static void Log(string line)
    {
        string all = SessionState.GetString(LogKey, "") + DateTime.Now.ToString("HH:mm:ss") + "  " + line + "\n";
        SessionState.SetString(LogKey, all);
        Debug.Log("[AutoRun] " + line);
        Directory.CreateDirectory(Path.GetDirectoryName(SummaryPath));
        File.WriteAllText(SummaryPath, "AI Quest Generator - validation pipeline (in progress or finished)\nUnity " + Application.unityVersion + "\n\n" + all);
    }

    private static bool tickScheduled;
    private static double lastProgress;

    private static void Schedule(double delay)
    {
        waitUntil = EditorApplication.timeSinceStartup + delay;
        tickScheduled = true;
        lastProgress = EditorApplication.timeSinceStartup;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
    }

    private static void Tick()
    {
        if (EditorApplication.timeSinceStartup < waitUntil || EditorApplication.isCompiling || EditorApplication.isUpdating) return;
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        EditorApplication.update -= Tick;
        tickScheduled = false;
        lastProgress = EditorApplication.timeSinceStartup;
        try { RunStage(SessionState.GetInt(StageKey, 0)); }
        catch (Exception ex) { Log("STAGE EXCEPTION: " + ex.GetType().Name + ": " + ex.Message); Next(); }
    }

    private static void Next() { SessionState.SetInt(StageKey, SessionState.GetInt(StageKey, 0) + 1); Schedule(2.0); }

    private static void StageConsole(string stage)
    {
        Log("   console during " + stage + ": " + errors + " errors, " + warnings + " warnings" + (errorSamples.Count > 0 ? " | " + string.Join(" | ", errorSamples.ToArray()) : ""));
        errors = 0; warnings = 0; errorSamples.Clear();
    }

    private static void EnterPlay(string flagKey, double limitSeconds)
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        SessionState.SetBool(flagKey, true);
        SessionState.SetString(PlayStartKey, EditorApplication.timeSinceStartup.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
        SessionState.SetFloat(PlayLimitKey, (float)limitSeconds);
        EditorApplication.isPlaying = true;
    }

    /// <summary>
    /// Runs on every editor update, also while another window has focus:
    ///  * watchdog: a Play-mode stage that exceeds its limit is stopped and recorded as TIMEOUT (never as a pass);
    ///  * REFRESH_REQUEST.txt next to Assets: imports changed scripts without needing window focus (the file is deleted).
    /// </summary>
    private static void Watch()
    {
        // Keep the Editor ticking while the pipeline runs, also when another window has focus (an idle unfocused Editor sleeps,
        // which stalled the stage timers).
        if (SessionState.GetBool(ActiveKey, false)) EditorApplication.QueuePlayerLoopUpdate();
        if (EditorApplication.timeSinceStartup < nextFileCheck) return;
        nextFileCheck = EditorApplication.timeSinceStartup + 2.0;
        if (!EditorApplication.isPlayingOrWillChangePlaymode && !EditorApplication.isCompiling && File.Exists(RefreshTrigger))
        {
            try { File.Delete(RefreshTrigger); } catch (Exception) { }
            Debug.Log("[AutoRun] REFRESH_REQUEST.txt found: importing changed assets.");
            AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);
            return;
        }
        if (!SessionState.GetBool(ActiveKey, false) && !EditorApplication.isPlayingOrWillChangePlaymode && !EditorApplication.isCompiling
            && File.Exists(Trigger) && File.Exists(Path.Combine(ProjectRoot, "QA_ISOLATED_SAVES.txt")))
        {
            Debug.Log("[AutoRun] AUTORUN_TESTS.txt found: starting the validation pipeline.");
            SessionState.SetBool(ActiveKey, true);
            SessionState.SetInt(StageKey, 0);
            SessionState.SetString(LogKey, "");
            Schedule(3.0);
            return;
        }
        // Recovery: the pipeline is marked active, the Editor is idle in edit mode, and no stage is scheduled or running
        // (e.g. the start callback was lost in a domain reload). Resume the current stage instead of waiting forever.
        if (SessionState.GetBool(ActiveKey, false) && !EditorApplication.isPlayingOrWillChangePlaymode && !EditorApplication.isCompiling
            && !EditorApplication.isUpdating && !tickScheduled && process == null && EditorApplication.timeSinceStartup - lastProgress > 20.0)
        {
            Debug.Log("[AutoRun] Pipeline active but nothing scheduled: resuming stage " + SessionState.GetInt(StageKey, 0) + ".");
            Schedule(1.0);
            return;
        }
        if (!SessionState.GetBool(ActiveKey, false) || !EditorApplication.isPlaying) return;
        double start;
        if (!double.TryParse(SessionState.GetString(PlayStartKey, ""), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out start)) return;
        float limit = SessionState.GetFloat(PlayLimitKey, 0f);
        if (limit > 0f && EditorApplication.timeSinceStartup - start > limit)
        {
            SessionState.SetString(PlayStartKey, "");
            Log("   WATCHDOG: Play-mode stage exceeded " + limit.ToString("F0") + " s and was stopped. Recorded as TIMEOUT (not a pass).");
            EditorApplication.isPlaying = false;
        }
    }

    private static void OnPlayMode(PlayModeStateChange change)
    {
        if (!SessionState.GetBool(ActiveKey, false)) return;
        // The stage counter was advanced before entering Play mode; just resume (idempotent with the static-constructor resume).
        if (change == PlayModeStateChange.EnteredEditMode) Schedule(2.0);
    }

    private static string FirstLines(string path, int n)
    {
        if (!File.Exists(path)) return "(report missing: " + path + ")";
        string[] all = File.ReadAllLines(path);
        return string.Join(" / ", all, 0, Math.Min(n, all.Length));
    }

    private static void RunStage(int stage)
    {
        string results = Path.Combine(ProjectRoot, "TestResults");
        switch (stage)
        {
            case 0:
            {
                errors = 0; warnings = 0; errorSamples.Clear();
                // P4: optional mode in the trigger file. "quick" = stages 0-5 (no builds); "showcase" = isolation check + showcase only.
                string mode = File.Exists(Trigger) ? File.ReadAllText(Trigger).Trim().ToLowerInvariant() : "";
                SessionState.SetString(ModeKey, mode.Contains("p5show") ? "p5show" : mode.Contains("showcase") ? "showcase" : mode.Contains("p5") ? "p5" : mode.Contains("quick") ? "quick" : "full");
                Log("   mode: " + SessionState.GetString(ModeKey, "full"));
                Log("Stage 0: isolation check. Product name '" + PlayerSettings.productName + "', save RootPath " + RogueliteSaveService.RootPath);
                FieldInfo f = typeof(RogueliteSaveService).GetField("store", BindingFlags.NonPublic | BindingFlags.Static);
                var s = f.GetValue(null) as RogueliteSaveStore;
                bool guarded = s != null && s.FileSystem is GuardedQADiskFileSystem && s.Root.Replace('\\', '/').Contains("/QASaves/");
                bool product = PlayerSettings.productName == RogueliteQAIsolatedSaves.QAProductName && !RogueliteSaveService.RootPath.Replace('\\', '/').Contains("/DefaultCompany/UnityProject/");
                Log("   guarded QA store: " + guarded + " (" + (s != null ? s.Root : "none") + "); dev product name isolation: " + product);
                if (!guarded || !product) { Log("ABORT: isolation could not be verified. Nothing else was run."); Finish(); return; }
                if (SessionState.GetString(ModeKey, "full") == "showcase") { Log("Stage 5: showcase screenshots and performance (Play mode)"); SessionState.SetInt(StageKey, 6); EnterPlay(RogueliteShowcase.FlagKey, 900); return; }
                if (SessionState.GetString(ModeKey, "full") == "p5show") { Log("Stage P5S: P5 vertical-slice capture (Play mode)"); SessionState.SetInt(StageKey, 12); EnterPlay(RogueliteP5Showcase.FlagKey, 1500); return; }
                if (SessionState.GetString(ModeKey, "full") == "p5") { Log("Stage P5: P5 combat test (Play mode)"); SessionState.SetInt(StageKey, 11); EnterPlay(RogueliteP5CombatTest.FlagKey, 600); return; }
                Next();
                return;
            }
            case 1:
            {
                Log("Stage 1: M2 save tests");
                MethodInfo runAll = typeof(RogueliteM2SaveTests).GetMethod("RunAll", BindingFlags.NonPublic | BindingFlags.Static);
                MethodInfo write = typeof(RogueliteM2SaveTests).GetMethod("WriteReport", BindingFlags.NonPublic | BindingFlags.Static);
                object sum = runAll.Invoke(null, null);
                string path = (string)write.Invoke(null, new[] { sum });
                Log("   " + FirstLines(path, 3));
                StageConsole("M2 tests");
                Next();
                return;
            }
            case 2:
            {
                Log("Stage 2: complete-game system tests");
                int p, fl;
                string path = RogueliteFinalSystemTests.Run(out p, out fl);
                Log("   " + p + " passed, " + fl + " failed (" + path + ")");
                StageConsole("system tests");
                Next();
                return;
            }
            case 3: Log("Stage 3: P1/P2 gameplay smoke test (Play mode)"); SessionState.SetInt(StageKey, 4); EnterPlay(RogueliteGameplaySmokeTest.FlagKey, 300); return;
            case 4:
                Log("   " + FirstLines(Path.Combine(results, "p1-gameplay-smoke.txt"), 4));
                StageConsole("smoke test");
                Log("Stage 4: complete-game play test (Play mode)"); SessionState.SetInt(StageKey, 5); EnterPlay(RogueliteFullGameTest.FlagKey, 1200); return;
            case 5:
                Log("   " + FirstLines(Path.Combine(results, "full-game-test.txt"), 5));
                StageConsole("complete-game play test");
                Log("Stage 5a: P5 combat test (Play mode)"); SessionState.SetInt(StageKey, 10); EnterPlay(RogueliteP5CombatTest.FlagKey, 600); return;
            case 10:
                Log("   " + FirstLines(Path.Combine(results, "p5-combat-test.txt"), 5));
                StageConsole("P5 combat test");
                Log("Stage 5: showcase screenshots and performance (Play mode)"); SessionState.SetInt(StageKey, 6); EnterPlay(RogueliteShowcase.FlagKey, 900); return;
            case 12:
            {
                string rep = Path.Combine(results, "p5showcase", "p5-showcase.txt");
                Log("   P5 capture report " + (File.Exists(rep) ? "written" : "MISSING") + ": " + FirstLines(rep, 40).Replace(" / Screenshot", " | Screenshot"));
                StageConsole("P5 capture");
                Finish(); return;
            }
            case 11:
                Log("   " + FirstLines(Path.Combine(results, "p5-combat-test.txt"), 5));
                StageConsole("P5 combat test");
                Finish(); return;
            case 6:
            {
                string perf = Path.Combine(results, "showcase", "showcase-performance.txt");
                Log("   showcase report " + (File.Exists(perf) ? "written" : "MISSING") + "; " + (Directory.Exists(Path.Combine(results, "showcase")) ? Directory.GetFiles(Path.Combine(results, "showcase"), "*.png").Length : 0) + " screenshots");
                StageConsole("showcase");
                if (SessionState.GetString(ModeKey, "full") != "full") { Log("   mode '" + SessionState.GetString(ModeKey, "full") + "': builds skipped."); Finish(); return; }
                Log("Stage 6: QA standalone build (AIQuestGenerator3D_QA)");
                string exe = RoguelitePlayMenu.Build("Roguelite3D_QA", RoguelitePlayMenu.QAProductName, false);
                Log("   build " + (exe != null ? "SUCCEEDED: " + exe : "FAILED"));
                StageConsole("QA build");
                if (exe == null) { Finish(); return; }
                SessionState.SetInt(StageKey, 7);
                Schedule(1.0);
                return;
            }
            case 7:
            {
                string exe = Path.Combine(ProjectRoot, "Builds", "Roguelite3D_QA", "AIQuestGenerator3D.exe");
                string dir = Path.Combine(ProjectRoot, "Builds", "Roguelite3D_QA", "AutoTest");
                if (Directory.Exists(dir)) foreach (string old in Directory.GetFiles(dir)) File.Move(old, old + ".previous-" + DateTime.Now.ToString("HHmmss"));
                Log("Stage 7: standalone autotest (launch 1) then restart/persistence check (launch 2)");
                processStage = 1;
                process = System.Diagnostics.Process.Start(exe, "-aiqg-autotest -screen-fullscreen 0 -screen-width 1600 -screen-height 900 -logFile \"" + Path.Combine(Path.GetDirectoryName(exe), "autotest-player.log") + "\"");
                EditorApplication.update += PollStandalone;
                return;
            }
            case 8:
            {
                // Release build from the SAME source; it is not launched (its save folder is the delivered game's own).
                // Evidence that it is the tested code: every managed game assembly is byte-identical to the QA build that passed stage 7.
                Log("Stage 8: release build (" + RoguelitePlayMenu.ReleaseProductName + ") and comparison with the tested QA build");
                string rel = RoguelitePlayMenu.Build("Roguelite3D", RoguelitePlayMenu.ReleaseProductName, false);
                Log("   build " + (rel != null ? "SUCCEEDED: " + rel : "FAILED"));
                StageConsole("release build");
                if (rel != null)
                {
                    string qaManaged = Path.Combine(ProjectRoot, "Builds", "Roguelite3D_QA", "AIQuestGenerator3D_Data", "Managed");
                    string relManaged = Path.Combine(ProjectRoot, "Builds", "Roguelite3D", "AIQuestGenerator3D_Data", "Managed");
                    int same = 0, differ = 0, missing = 0;
                    var detail = new List<string>();
                    foreach (string name in new[] { "Assembly-CSharp.dll", "UnityEngine.CoreModule.dll", "UnityEngine.PhysicsModule.dll", "UnityEngine.IMGUIModule.dll" })
                    {
                        string a1 = Path.Combine(qaManaged, name), b1 = Path.Combine(relManaged, name);
                        if (!File.Exists(a1) || !File.Exists(b1)) { missing++; detail.Add(name + " missing"); continue; }
                        string h1 = Sha(a1), h2 = Sha(b1);
                        if (h1 == h2) { same++; if (name == "Assembly-CSharp.dll") detail.Add("Assembly-CSharp.dll sha256 " + h1); } else { differ++; detail.Add(name + " DIFFERS"); }
                    }
                    Log("   managed assemblies identical to the tested QA build: " + same + " same, " + differ + " differ, " + missing + " missing | " + string.Join(" | ", detail.ToArray()));
                }
                Finish();
                return;
            }
            default: Finish(); return;
        }
    }

    private static double processDeadline;
    private static void PollStandalone()
    {
        if (processDeadline <= 0) processDeadline = EditorApplication.timeSinceStartup + 600;
        if (process != null && !process.HasExited && EditorApplication.timeSinceStartup < processDeadline) return;
        string exe = Path.Combine(ProjectRoot, "Builds", "Roguelite3D_QA", "AIQuestGenerator3D.exe");
        string dir = Path.Combine(ProjectRoot, "Builds", "Roguelite3D_QA", "AutoTest");
        if (process != null && !process.HasExited) { Log("   standalone launch " + processStage + " TIMED OUT after 10 minutes (killed)"); try { process.Kill(); } catch (Exception) { } }
        else Log("   standalone launch " + processStage + " exited with code " + (process != null ? process.ExitCode.ToString() : "?"));
        processDeadline = 0;
        if (processStage == 1)
        {
            Log("   " + FirstLines(Path.Combine(dir, "standalone-autotest.txt"), 4));
            processStage = 2;
            process = System.Diagnostics.Process.Start(exe, "-aiqg-verify -screen-fullscreen 0 -screen-width 1600 -screen-height 900 -logFile \"" + Path.Combine(Path.GetDirectoryName(exe), "verify-player.log") + "\"");
            return;
        }
        EditorApplication.update -= PollStandalone;
        Log("   " + FirstLines(Path.Combine(dir, "standalone-verify.txt"), 4));
        process = null;
        SessionState.SetInt(StageKey, 8);
        Schedule(2.0);
    }

    private static string Sha(string path)
    {
        using (var sha = System.Security.Cryptography.SHA256.Create())
        using (var fs = File.OpenRead(path))
            return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "").ToLowerInvariant();
    }

    private static void Finish()
    {
        Log("Pipeline finished.");
        SessionState.SetBool(ActiveKey, false);
        if (File.Exists(Trigger)) File.Move(Trigger, Trigger + ".done-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
    }
}
#endif
