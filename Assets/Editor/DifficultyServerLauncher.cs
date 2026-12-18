#if UNITY_EDITOR
using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

/// <summary>
/// Auto-starts the DREADFALL difficulty backend (Node/Express + Phi-3.5 via Ollama) whenever the Unity Editor
/// enters Play mode, so nobody has to open a terminal and run restart-phi35.bat by hand each session. Runs the
/// node process fully hidden (no console window), pipes its stdout/stderr into the Unity Console so its status is
/// still visible, and checks /api/difficulty/health first so it never spawns a duplicate if one is already running
/// (e.g. started manually, or left over from a previous Play session). The spawned process is killed when the
/// Editor quits so node processes never accumulate across sessions. Purely a dev-convenience: if this ever fails to
/// find or start the backend, the game still runs fine on the neutral {1,1} fallback, same as always.
/// </summary>
[InitializeOnLoad]
public static class DifficultyServerLauncher
{
    private const string HealthUrl = "http://127.0.0.1:5050/api/difficulty/health";
    private const string Model = "phi3.5:3.8b-mini-instruct-q4_K_M";

    private static Process spawnedProcess;
    private static bool checkInFlight;

    static DifficultyServerLauncher()
    {
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
        EditorApplication.quitting += KillSpawnedProcess;
    }

    private static void OnPlayModeChanged(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.EnteredPlayMode) EnsureBackendRunning();
    }

    private static async void EnsureBackendRunning()
    {
        if (checkInFlight) return;
        checkInFlight = true;
        try
        {
            bool alive = await IsHealthy();
            if (alive)
            {
                Debug.Log("[DifficultyServer] Already running, health check OK.");
                return;
            }
            LaunchBackend();
        }
        finally
        {
            checkInFlight = false;
        }
    }

    private static async Task<bool> IsHealthy()
    {
        try
        {
            using (var client = new HttpClient { Timeout = TimeSpan.FromSeconds(1.5) })
            {
                var response = await client.GetAsync(HealthUrl);
                return response.IsSuccessStatusCode;
            }
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static void LaunchBackend()
    {
        // UnityProject/.. -> DREADFALL/, sibling of UnityProject: DREADFALL/DifficultyServer
        string projectRoot = Directory.GetParent(Application.dataPath).Parent.FullName;
        string serverDir = Path.GetFullPath(Path.Combine(projectRoot, "DifficultyServer"));

        if (!Directory.Exists(serverDir) || !File.Exists(Path.Combine(serverDir, "server.js")))
        {
            Debug.LogWarning("[DifficultyServer] server.js not found at \"" + serverDir +
                "\". Start it manually, or move/relink the DifficultyServer folder next to UnityProject. " +
                "The game will use the neutral difficulty fallback until then.");
            return;
        }

        var psi = new ProcessStartInfo
        {
            FileName = "node",
            Arguments = "server.js",
            WorkingDirectory = serverDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psi.EnvironmentVariables["DREADFALL_DIFFICULTY_MODEL"] = Model;

        try
        {
            var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
            process.OutputDataReceived += (s, e) => { if (!string.IsNullOrEmpty(e.Data)) Debug.Log("[DifficultyServer] " + e.Data); };
            process.ErrorDataReceived += (s, e) => { if (!string.IsNullOrEmpty(e.Data)) Debug.LogWarning("[DifficultyServer] " + e.Data); };
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            spawnedProcess = process;
            Debug.Log("[DifficultyServer] Auto-started (hidden) from \"" + serverDir + "\", model=" + Model);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[DifficultyServer] Failed to auto-start: " + e.Message +
                " (is Node.js installed and on PATH?). Using the neutral difficulty fallback until it's started manually.");
        }
    }

    private static void KillSpawnedProcess()
    {
        if (spawnedProcess == null) return;
        try
        {
            if (!spawnedProcess.HasExited) spawnedProcess.Kill();
        }
        catch (Exception)
        {
            // Already exited or inaccessible; nothing to clean up.
        }
        finally
        {
            spawnedProcess = null;
        }
    }
}
#endif
