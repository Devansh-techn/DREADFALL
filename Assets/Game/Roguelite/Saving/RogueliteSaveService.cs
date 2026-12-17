using System.IO;
using UnityEngine;

/// <summary>Owns the single disk-backed save store used by the game. All logic lives in RogueliteSaveStore / RogueliteSession.</summary>
public static class RogueliteSaveService
{
    private static RogueliteSaveStore store;

    public static string RootPath
    {
        get { return Path.Combine(Application.persistentDataPath, "AIQuestGenerator"); }
    }

    public static RogueliteSaveStore Store
    {
        get
        {
            if (store == null) store = new RogueliteSaveStore(new DiskSaveFileSystem(), RootPath);
            return store;
        }
    }
}
