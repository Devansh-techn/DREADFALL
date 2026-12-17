#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Editor-only recovery helpers. Nothing here ever deletes a save file: files are MOVED into a timestamped archive folder
/// inside the save folder, so every action can be undone by moving them back.
/// </summary>
public static class RogueliteSaveTools
{
    private static string Root { get { return RogueliteSaveService.RootPath; } }

    [MenuItem("AI Quest Generator/Save Tools/Open Save Folder")]
    public static void OpenSaveFolder()
    {
        Directory.CreateDirectory(Root);
        EditorUtility.RevealInFinder(Root);
    }

    [MenuItem("AI Quest Generator/Save Tools/Archive Corrupt Saves and Start Fresh...")]
    public static void ArchiveEverythingAndStartFresh()
    {
        if (!Directory.Exists(Root) || Directory.GetFileSystemEntries(Root).Length == 0)
        {
            EditorUtility.DisplayDialog("Nothing to archive", "The save folder is empty or does not exist:\n" + Root, "OK");
            return;
        }
        string archive = NewArchiveFolder();
        string message =
            "This creates a NEW, EMPTY profile the next time the game starts.\n\n" +
            "It does NOT recover lost progress.\n\n" +
            "Every file in the save folder (profile, backups, expedition save, 'corrupt' and 'legacy-m1' folders) will be MOVED, not deleted, to:\n" +
            archive + "\n\n" +
            "If your progress is only damaged, try docs/SAVE_RECOVERY.md first: restoring profile.json or profile.json.bak keeps your progress.";

        // The FIRST button is the default (Enter) button, so it is the safe one. DisplayDialog returns true when it is pressed.
        bool cancelled = EditorUtility.DisplayDialog("Archive saves and start a NEW profile?", message, "Cancel (keep my files)", "Archive and start a NEW profile");
        if (cancelled) return;

        int moved = MoveIntoArchive(archive, null);
        Debug.Log("[Roguelite] Moved " + moved + " save item(s) to " + archive + ". The next Play creates a new, empty profile.");
        EditorUtility.DisplayDialog("Done", "Moved " + moved + " item(s) to:\n" + archive + "\n\nThe next time you press Play a NEW, EMPTY profile is created. Your old files are untouched in that folder.", "OK");
    }

    [MenuItem("AI Quest Generator/Save Tools/Archive Unreadable Expedition Save...")]
    public static void ArchiveExpeditionSaveOnly()
    {
        if (!Directory.Exists(Root))
        {
            EditorUtility.DisplayDialog("Nothing to archive", "The save folder does not exist:\n" + Root, "OK");
            return;
        }
        string archive = NewArchiveFolder();
        string message =
            "This moves ONLY the expedition checkpoint files (active-run.json and its backup/temp files) to:\n" + archive + "\n\n" +
            "Your profile, XP and banked gold are NOT touched.\n\n" +
            "That expedition cannot be continued. At the next start, its unbanked gold is forfeited and recorded in your ledger as 'Abandoned'. XP already earned is kept.\n\n" +
            "This does NOT recover the expedition.";
        bool cancelled = EditorUtility.DisplayDialog("Archive the unreadable expedition save?", message, "Cancel (keep my files)", "Archive the expedition save");
        if (cancelled) return;

        int moved = MoveIntoArchive(archive, delegate (string name) { return name.StartsWith("active-run.json", StringComparison.Ordinal); });
        Debug.Log("[Roguelite] Moved " + moved + " expedition save file(s) to " + archive + ".");
        EditorUtility.DisplayDialog("Done", "Moved " + moved + " file(s) to:\n" + archive, "OK");
    }

    [MenuItem("AI Quest Generator/Save Tools/Resolve Expedition Mismatch...")]
    public static void ResolveExpeditionMismatch()
    {
        if (EditorApplication.isPlaying)
        {
            EditorUtility.DisplayDialog("Stop Play mode first", "Leave Play mode before resolving a save mismatch.", "OK");
            return;
        }
        // This runs the normal startup on the real save folder (the same loading and repairs the game performs).
        RogueliteSession session = new RogueliteSession(RogueliteSaveService.Store, delegate (string text) { Debug.Log("[Roguelite] " + text); });
        session.Startup();
        if (session.ProfileFault)
        {
            EditorUtility.DisplayDialog("The profile cannot be read", "The profile itself is unreadable, so a mismatch cannot be resolved here.\n\nSee docs/SAVE_RECOVERY.md. Nothing was changed.", "OK");
            return;
        }
        if (!session.ExpeditionMismatch)
        {
            EditorUtility.DisplayDialog("No mismatch found", "Your profile and your saved expedition belong together. Nothing was changed.", "OK");
            return;
        }
        string message =
            "Your profile holds " + session.MismatchGold + " UNBANKED GOLD from expedition " + RogueliteSaveStore.ShortId(session.MismatchProfileRunId) + ",\n" +
            "but the saved expedition file belongs to a different expedition (" + RogueliteSaveStore.ShortId(session.MismatchRunId) + ").\n\n" +
            "NO LOSS option: Cancel, then restore the matching active-run.json (see docs/SAVE_RECOVERY.md).\n\n" +
            "If you continue, " + session.MismatchGold + " gold is FORFEITED. It is recorded as 'Abandoned' in your ledger. Your XP is kept, nothing else changes, " +
            "and the saved expedition can then continue.";
        // The FIRST button is the default (Enter) button, so it is the safe one. DisplayDialog returns true when it is pressed.
        bool cancelled = EditorUtility.DisplayDialog("Forfeit " + session.MismatchGold + " gold to resolve the mismatch?", message, "Cancel (keep everything)", "Forfeit " + session.MismatchGold + " gold");
        if (cancelled) return;

        int gold = session.MismatchGold;
        bool resolved = session.ResolveMismatchByForfeiting();
        EditorUtility.DisplayDialog(resolved ? "Resolved" : "Not resolved",
            resolved ? "Forfeited " + gold + " gold (recorded as Abandoned). Your saved expedition can now continue." : "Nothing was forfeited. See the Console.", "OK");
    }

    private static string NewArchiveFolder()
    {
        return Path.Combine(Root, "archive-" + DateTime.UtcNow.ToString("yyyyMMddTHHmmss"));
    }

    private static int MoveIntoArchive(string archiveDir, Func<string, bool> include)
    {
        Directory.CreateDirectory(archiveDir);
        int moved = 0;
        string[] entries = Directory.GetFileSystemEntries(Root);
        for (int i = 0; i < entries.Length; i++)
        {
            string name = Path.GetFileName(entries[i]);
            if (name.StartsWith("archive-", StringComparison.Ordinal)) continue;     // never nest or move earlier archives
            if (include != null && !include(name)) continue;
            string destination = Path.Combine(archiveDir, name);
            if (Directory.Exists(entries[i])) Directory.Move(entries[i], destination);
            else File.Move(entries[i], destination);
            moved++;
        }
        return moved;
    }
}
#endif
