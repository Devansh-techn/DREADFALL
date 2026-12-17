#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// One-click launch of the 3D roguelite from the Unity Editor.
/// The project ships Assets/Scenes/RoguelitePrototype.unity (a camera plus a RogueliteBootstrap). If that scene is missing
/// it is recreated here; if it exists but has no bootstrap, nothing is overwritten and the Console says how to fix it.
/// Nothing here touches Main.unity, Game.unity, the build settings or any save file.
/// </summary>
public static class RoguelitePlayMenu
{
    public const string ScenePath = "Assets/Scenes/RoguelitePrototype.unity";

    [MenuItem("AI Quest Generator/Play 3D Roguelite", false, 0)]
    public static void Play()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.Log("[Roguelite] Already in Play mode.");
            return;
        }
        if (!TryOpenScene()) return;
        EditorApplication.isPlaying = true;
    }

    [MenuItem("AI Quest Generator/Open 3D Roguelite Scene", false, 1)]
    public static void OpenScene()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogWarning("[Roguelite] Stop Play mode before opening the roguelite scene.");
            return;
        }
        TryOpenScene();
    }

    /// <summary>
    /// Automated Play-mode test of the whole 3D loop (hub, gates, enemies, combat, chests, rooms, extraction, death, all six worlds).
    /// Saves go to an in-memory store for that Play session only: your real save folder is never touched.
    /// Report: TestResults/p1-gameplay-smoke.txt. Implemented in Assets/Game/Roguelite/Tests/RogueliteGameplaySmokeTest.cs.
    /// </summary>
    [MenuItem("AI Quest Generator/Run 3D Gameplay Smoke Test", false, 20)]
    public static void RunSmokeTest()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogWarning("[Roguelite] Stop Play mode before running the smoke test.");
            return;
        }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);   // unsaved scene: the test adds its own bootstrap
        SessionState.SetBool(RogueliteGameplaySmokeTest.FlagKey, true);
        EditorApplication.isPlaying = true;
    }

    /// <summary>
    /// Editor-only: plays through the hub and all six realms with in-memory saves, saving Game-view screenshots and a
    /// performance report to TestResults/showcase/. Implemented in Assets/Game/Roguelite/Tests/RogueliteShowcase.cs.
    /// </summary>
    [MenuItem("AI Quest Generator/Capture Showcase Screenshots", false, 21)]
    public static void CaptureShowcase()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogWarning("[Roguelite] Stop Play mode first."); return; }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        SessionState.SetBool(RogueliteShowcase.FlagKey, true);
        EditorApplication.isPlaying = true;
    }

    /// <summary>
    /// Windows standalone build of the 3D roguelite only. The scene list is passed directly to the build, so
    /// File > Build Settings (which still starts the 2D game at Game.unity) is not changed.
    /// </summary>
    // The shipped game uses its OWN save folder (LocalLow/DefaultCompany/AI Quest Generator 3D/AIQuestGenerator), so playing it never
    // reads, converts or overwrites the saves of the earlier P1/P2/P3 test builds (LocalLow/DefaultCompany/UnityProject/...).
    public const string ReleaseProductName = "AI Quest Generator 3D";
    public const string QAProductName = "AIQuestGenerator3D_QA";      // QA build: its own save folder, autotest allowed

    [MenuItem("AI Quest Generator/Build 3D Roguelite (Windows)", false, 2)]
    public static void BuildWindows() { Build("Roguelite3D", ReleaseProductName, true); }

    [MenuItem("AI Quest Generator/Build QA Standalone (isolated saves)", false, 3)]
    public static void BuildQA() { Build("Roguelite3D_QA", QAProductName, true); }

    /// <summary>
    /// Builds only RoguelitePrototype.unity. The product name (which decides the player's save folder) is set for the build and
    /// restored afterwards, so a QA build can never share the real game's save folder and the release build always uses the real one.
    /// </summary>
    public static string Build(string folderName, string productName, bool reveal)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogWarning("[Roguelite] Stop Play mode before building."); return null; }
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null)
        {
            Debug.LogError("[Roguelite] " + ScenePath + " is missing. Run 'AI Quest Generator > Open 3D Roguelite Scene' first.");
            return null;
        }
        string folder = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "..", "Builds", folderName));
        var options = new BuildPlayerOptions
        {
            scenes = new[] { ScenePath },
            locationPathName = System.IO.Path.Combine(folder, "AIQuestGenerator3D.exe"),
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.None
        };
        string savedName = PlayerSettings.productName;
        bool savedRunInBackground = PlayerSettings.runInBackground;
        UnityEditor.Build.Reporting.BuildReport report;
        try
        {
            PlayerSettings.productName = productName;
            PlayerSettings.runInBackground = true;
            report = UnityEditor.BuildPipeline.BuildPlayer(options);
        }
        finally
        {
            PlayerSettings.productName = savedName;
            PlayerSettings.runInBackground = savedRunInBackground;
            AssetDatabase.SaveAssets();
        }
        if (report.summary.result == UnityEditor.Build.Reporting.BuildResult.Succeeded)
        {
            Debug.Log("[Roguelite] Build succeeded (" + productName + "): " + options.locationPathName + " (" + report.summary.totalSize / (1024 * 1024) + " MB, " + report.summary.totalErrors + " errors, " + report.summary.totalWarnings + " warnings).");
            System.IO.File.WriteAllText(System.IO.Path.Combine(folder, "build-info.txt"), "product=" + productName + "\nunity=" + Application.unityVersion + "\nresult=" + report.summary.result
                + "\nsizeBytes=" + report.summary.totalSize + "\nerrors=" + report.summary.totalErrors + "\nwarnings=" + report.summary.totalWarnings + "\ntime=" + System.DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\n");
            if (reveal) EditorUtility.RevealInFinder(options.locationPathName);
            return options.locationPathName;
        }
        Debug.LogError("[Roguelite] Build " + report.summary.result + " with " + report.summary.totalErrors + " error(s). See the Console.");
        return null;
    }

    private static System.Diagnostics.Process qaProcess;
    private static int qaStage;

    /// <summary>
    /// Launches the QA build twice, one after the other: "-aiqg-autotest" plays a real expedition, then quits; "-aiqg-verify" relaunches
    /// it and checks the progress survived closing and reopening. Reports and screenshots: Builds/Roguelite3D_QA/AutoTest/.
    /// </summary>
    [MenuItem("AI Quest Generator/Run QA Standalone Autotest + Restart Check", false, 4)]
    public static void LaunchQAAutotest()
    {
        string exe = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "..", "Builds", "Roguelite3D_QA", "AIQuestGenerator3D.exe"));
        if (!System.IO.File.Exists(exe)) { EditorUtility.DisplayDialog("QA standalone", "Build it first: AI Quest Generator > Build QA Standalone (isolated saves).", "OK"); return; }
        string auto = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(exe), "AutoTest");
        if (System.IO.Directory.Exists(auto))
            foreach (string f in System.IO.Directory.GetFiles(auto)) System.IO.File.Move(f, f + ".previous-" + System.DateTime.Now.ToString("HHmmss"));
        qaStage = 1;
        qaProcess = System.Diagnostics.Process.Start(exe, "-aiqg-autotest -screen-fullscreen 0 -screen-width 1600 -screen-height 900 -logFile \"" + System.IO.Path.Combine(System.IO.Path.GetDirectoryName(exe), "autotest-player.log") + "\"");
        EditorApplication.update -= PollQA;
        EditorApplication.update += PollQA;
        Debug.Log("[Roguelite] QA standalone autotest started: " + exe);
    }

    private static void PollQA()
    {
        if (qaProcess == null || !qaProcess.HasExited) return;
        string exe = qaProcess.StartInfo.FileName;
        int code = qaProcess.ExitCode;
        qaProcess = null;
        if (qaStage == 1)
        {
            Debug.Log("[Roguelite] QA autotest run 1 exited (" + code + "). Relaunching for the restart/persistence check.");
            qaStage = 2;
            qaProcess = System.Diagnostics.Process.Start(exe, "-aiqg-verify -screen-fullscreen 0 -screen-width 1600 -screen-height 900 -logFile \"" + System.IO.Path.Combine(System.IO.Path.GetDirectoryName(exe), "verify-player.log") + "\"");
            return;
        }
        EditorApplication.update -= PollQA;
        qaStage = 0;
        string dir = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(exe), "AutoTest");
        string a = System.IO.File.Exists(System.IO.Path.Combine(dir, "standalone-autotest.txt")) ? System.IO.File.ReadAllLines(System.IO.Path.Combine(dir, "standalone-autotest.txt"))[2] : "no report";
        string v = System.IO.File.Exists(System.IO.Path.Combine(dir, "standalone-verify.txt")) ? System.IO.File.ReadAllLines(System.IO.Path.Combine(dir, "standalone-verify.txt"))[2] : "no report";
        EditorUtility.DisplayDialog("QA standalone", "Autotest: " + a + "\nRestart check: " + v + "\n\nReports: " + dir, "OK");
    }

    [MenuItem("AI Quest Generator/Run Complete-Game Play Test", false, 22)]
    public static void RunFullGameTest()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogWarning("[Roguelite] Stop Play mode first."); return; }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        SessionState.SetBool(RogueliteFullGameTest.FlagKey, true);
        EditorApplication.isPlaying = true;
    }

    private static bool TryOpenScene()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return false;

        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null)
        {
            Debug.LogWarning("[Roguelite] " + ScenePath + " was missing; recreating it (camera + RogueliteBootstrap).");
            var created = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            new GameObject("RogueliteBootstrap").AddComponent<RogueliteBootstrap>();
            var camera = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener));
            camera.tag = "MainCamera";
            camera.transform.position = new Vector3(0, 4, -12);
            if (!EditorSceneManager.SaveScene(created, ScenePath))
            {
                Debug.LogError("[Roguelite] Could not save " + ScenePath + ".");
                return false;
            }
            AssetDatabase.SaveAssets();
        }

        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        if (!scene.IsValid())
        {
            Debug.LogError("[Roguelite] Could not open " + ScenePath + ".");
            return false;
        }

        int bootstraps = Object.FindObjectsOfType<RogueliteBootstrap>().Length;
        if (bootstraps != 1)
        {
            Debug.LogError("[Roguelite] " + ScenePath + " contains " + bootstraps + " RogueliteBootstrap components (expected exactly 1). " +
                           "Fix it by hand or run 'AI Quest Generator > Create Roguelite Prototype Scene' to rebuild it.");
            return false;
        }
        return true;
    }
}
#endif
