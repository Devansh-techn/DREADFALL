#if UNITY_EDITOR
using System;
using System.IO;
using System.Reflection;
using UnityEngine;

/// <summary>
/// Manual-QA save isolation (editor only, absent from player builds). It does nothing unless the file
/// QA_ISOLATED_SAVES.txt exists next to the Assets folder (the QA copy of the project has it; normal copies do not).
///
/// When the marker exists, RogueliteSaveService's private store is replaced by reflection, before the game starts and after every
/// script reload, with a RogueliteSaveStore on a guarded disk file system rooted at &lt;project&gt;/QASaves/AIQuestGenerator.
/// The guard refuses (throws) any operation whose path is outside that folder and logs every operation to QASaves/qa-save-ops.log.
/// No save code, schema or folder logic is changed; the real save folder is never computed, opened, read or written by this class.
/// Automated tests (M2 tests, smoke test, showcase) still install their own in-memory stores and take precedence.
/// </summary>
public class RogueliteQAIsolatedSaves : MonoBehaviour
{
    public const string MarkerName = "QA_ISOLATED_SAVES.txt";

    public static string ProjectRoot { get { return Path.GetFullPath(Path.Combine(Application.dataPath, "..")); } }
    public static string MarkerPath { get { return Path.Combine(ProjectRoot, MarkerName); } }
    public static string QAFolder { get { return Path.Combine(ProjectRoot, "QASaves"); } }
    public static string QARoot { get { return Path.Combine(QAFolder, "AIQuestGenerator"); } }
    public static string OpsLog { get { return Path.Combine(QAFolder, "qa-save-ops.log"); } }
    public static bool Enabled { get { return File.Exists(MarkerPath); } }

    private static FieldInfo StoreField
    {
        get { return typeof(RogueliteSaveService).GetField("store", BindingFlags.NonPublic | BindingFlags.Static); }
    }

    /// <summary>Product name used only in the QA copy, so Application.persistentDataPath (and RogueliteSaveService.RootPath, used by
    /// the Save Tools menu) cannot resolve to the real save folder of the shipped product name.</summary>
    public const string QAProductName = "UnityProject_DevQA";
    private const string RealProductName = "UnityProject";

    [UnityEditor.InitializeOnLoadMethod]
    private static void OnEditorLoad()
    {
        if (!Enabled) return;
        if (UnityEditor.PlayerSettings.productName != QAProductName)
        {
            Debug.Log("[QA] Setting this QA copy's product name from '" + UnityEditor.PlayerSettings.productName + "' to '" + QAProductName + "'.");
            UnityEditor.PlayerSettings.productName = QAProductName;
            UnityEditor.AssetDatabase.SaveAssets();
        }
        UnityEditor.EditorApplication.playModeStateChanged -= GuardPlay;
        UnityEditor.EditorApplication.playModeStateChanged += GuardPlay;
        Install("editor load");
    }

    /// <summary>True when the default (non-QA) save path cannot be the real one: product name differs from the shipped one.</summary>
    public static bool DefaultPathIsolated
    {
        get
        {
            string root = RogueliteSaveService.RootPath; // string only, no file access
            string productDir = Path.GetFileName(Path.GetDirectoryName(root));
            return Application.productName == QAProductName && productDir == QAProductName;
        }
    }

    private static void GuardPlay(UnityEditor.PlayModeStateChange change)
    {
        if (change != UnityEditor.PlayModeStateChange.ExitingEditMode || !Enabled) return;
        if (!DefaultPathIsolated)
        {
            Debug.LogError("[QA] Play refused: default save path is not isolated: " + RogueliteSaveService.RootPath);
            UnityEditor.EditorApplication.isPlaying = false;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void BeforeSceneLoad()
    {
        if (!Enabled) return;
        Install("enter play");
        // Only show the banner when the QA store is the active one (automated tests replace it with an in-memory store).
        if (IsQAStoreActive())
        {
            var go = new GameObject("__QAIsolatedSavesBanner");
            DontDestroyOnLoad(go);
            go.AddComponent<RogueliteQAIsolatedSaves>();
        }
    }

    /// <summary>Installs the guarded QA store if the marker exists and no store is set yet (an automated test's store is left alone).</summary>
    private static void Install(string when)
    {
        if (!Enabled) return;
        FieldInfo field = StoreField;
        if (field == null)
        {
            Debug.LogError("[QA] RogueliteSaveService.store not found. Play is stopped so the real save folder cannot be used.");
            if (UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode) UnityEditor.EditorApplication.isPlaying = false;
            return;
        }
        if (field.GetValue(null) != null) return;
        Directory.CreateDirectory(QAFolder);
        field.SetValue(null, new RogueliteSaveStore(new GuardedQADiskFileSystem(QARoot, OpsLog), QARoot));
        string msg = "[QA] Isolated saves active (" + when + "): " + QARoot;
        Debug.Log(msg);
        GuardedQADiskFileSystem.AppendLog(OpsLog, "INSTALL " + when + " root=" + QARoot);
    }

    public static bool IsQAStoreActive()
    {
        // Read the field directly: the public Store getter would create the default (real-folder) store if none is set.
        FieldInfo field = StoreField;
        var s = field != null ? field.GetValue(null) as RogueliteSaveStore : null;
        return s != null && s.FileSystem is GuardedQADiskFileSystem && string.Equals(s.Root, QARoot, StringComparison.OrdinalIgnoreCase);
    }

    [UnityEditor.MenuItem("AI Quest Generator/QA: Show Save Isolation Status", false, 40)]
    private static void ShowStatus()
    {
        FieldInfo field = StoreField;
        var s = field != null ? field.GetValue(null) as RogueliteSaveStore : null;
        string fs = s != null && s.FileSystem != null ? s.FileSystem.GetType().Name : "(no store yet)";
        string text = "Marker " + MarkerName + ": " + (Enabled ? "PRESENT" : "absent") +
                      "\nStore file system: " + fs + "\nStore root: " + (s != null ? s.Root : "(none)") +
                      "\nQA root: " + QARoot + "\nIsolated: " + (IsQAStoreActive() ? "YES" : "NO") +
                      "\n\nProduct name: " + Application.productName +
                      "\npersistentDataPath: " + Application.persistentDataPath +
                      "\nRogueliteSaveService.RootPath (Save Tools): " + RogueliteSaveService.RootPath +
                      "\nDefault path isolated from '" + RealProductName + "': " + (DefaultPathIsolated ? "YES" : "NO");
        Debug.Log("[QA] " + text.Replace("\n", " | "));
        UnityEditor.EditorUtility.DisplayDialog("QA save isolation", text, "OK");
    }

    // ---- on-screen proof during manual play
    private GUIStyle style;
    private void OnGUI()
    {
        if (style == null) style = new GUIStyle(GUI.skin.label) { fontSize = 12, alignment = TextAnchor.MiddleCenter, normal = { textColor = new Color(0.6f, 1f, 0.6f) } };
        bool ok = IsQAStoreActive();
        string t = ok ? "QA ISOLATED SAVES  " + QARoot : "QA: ISOLATION NOT ACTIVE";
        if (!ok) style.normal.textColor = Color.red;
        Rect r = new Rect(Screen.width * 0.5f - 360, Screen.height - 22, 720, 20);
        GUI.color = new Color(0, 0, 0, 0.55f); GUI.DrawTexture(r, Texture2D.whiteTexture); GUI.color = Color.white;
        GUI.Label(r, t, style);
    }
}

/// <summary>Disk file system that only works inside one folder. Any path outside it throws before touching the disk.</summary>
public class GuardedQADiskFileSystem : ISaveFileSystem
{
    private readonly string rootFull;
    private readonly string logPath;
    private readonly DiskSaveFileSystem disk = new DiskSaveFileSystem();

    public GuardedQADiskFileSystem(string root, string log)
    {
        rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        logPath = log;
    }

    public string RootFull { get { return rootFull; } }

    private string Check(string op, string path)
    {
        string full = Path.GetFullPath(path);
        bool inside = string.Equals(full, rootFull, StringComparison.OrdinalIgnoreCase) ||
                      full.StartsWith(rootFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        AppendLog(logPath, (inside ? "OK    " : "BLOCK ") + op + " " + full);
        if (!inside) throw new UnauthorizedAccessException("[QA] blocked save operation outside the QA folder: " + full);
        return path;
    }

    public static void AppendLog(string log, string line)
    {
        try { File.AppendAllText(log, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + line + Environment.NewLine); }
        catch (Exception) { }
    }

    public bool FileExists(string path) { return disk.FileExists(Check("exists", path)); }
    public byte[] ReadAllBytes(string path) { return disk.ReadAllBytes(Check("read", path)); }
    public void WriteAllBytesDurable(string path, byte[] bytes) { disk.WriteAllBytesDurable(Check("write", path), bytes); }
    public void Move(string from, string to) { Check("move-to", to); disk.Move(Check("move", from), to); }
    public void ReplaceFile(string source, string destination, string backupOrNull)
    {
        Check("replace-src", source);
        if (backupOrNull != null) Check("replace-bak", backupOrNull);
        disk.ReplaceFile(source, Check("replace", destination), backupOrNull);
    }
    public void Copy(string from, string to, bool overwrite) { Check("copy-to", to); disk.Copy(Check("copy", from), to, overwrite); }
    public void Delete(string path) { disk.Delete(Check("delete", path)); }
    public void CreateDirectory(string path) { disk.CreateDirectory(Check("mkdir", path)); }
}
#endif
