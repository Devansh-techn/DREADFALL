using System;
using System.IO;
using UnityEngine;

/// <summary>
/// New Game support: MOVES (never deletes) the current save files into "archive-newgame-&lt;utc&gt;" inside the save folder.
/// Uses only the store's ISaveFileSystem, so the editor tests run it against an in-memory file system.
/// </summary>
public static class RogueliteSaveArchive
{
    public static bool ArchiveForNewGame(RogueliteSaveStore store, DateTime utcNow, out string archiveDir)
    {
        ISaveFileSystem fs = store.FileSystem;
        archiveDir = Path.Combine(store.Root, "archive-newgame-" + utcNow.ToString("yyyyMMddTHHmmss"));
        string[] names = { store.ProfilePath, store.ProfileBakPath, store.ProfileTmpPath, store.RunPath, store.RunBakPath, store.RunTmpPath, store.TransactionPath };
        try
        {
            fs.CreateDirectory(archiveDir);
            foreach (string path in names)
                if (fs.FileExists(path)) fs.Move(path, Path.Combine(archiveDir, Path.GetFileName(path)));
            return true;
        }
        catch (Exception e)
        {
            Debug.LogError("[Roguelite] Archiving the save for New Game failed: " + e.Message);
            return false;
        }
    }
}
