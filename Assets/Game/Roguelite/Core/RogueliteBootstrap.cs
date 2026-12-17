using UnityEngine;

public class RogueliteBootstrap : MonoBehaviour
{
    /// <summary>Automated tests (smoke test, showcase) set this so the game starts straight in the hub, as before.</summary>
    public static bool SkipMainMenu;

    private void Awake()
    {
        if (RogueliteGameManager.Instance == null)
        {
            RogueliteGameManager.StartOnMainMenu = !SkipMainMenu;
            new GameObject("RogueliteGameManager").AddComponent<RogueliteGameManager>();
        }
        RogueliteAudio.Ensure();
        RogueliteMenus.Ensure();
    }

    private void Start()
    {
        var manager = RogueliteGameManager.Instance;
        if (manager == null) return;
        if (manager.Screen == GameScreen.MainMenu) { RogueliteWorldBuilder.BuildMenuBackdrop(); RogueliteAudio.SetContext("menu"); return; }
        if (manager.InRun) manager.ResumeRun();
        else { RogueliteWorldBuilder.BuildHub(); RogueliteAudio.SetContext("hub"); }
    }

    private void OnApplicationFocus(bool hasFocus)
    {
        // Re-assert the intended cursor state after alt-tab / clicking out of the Game view.
        if (hasFocus) RogueliteCursor.Apply();
    }
}
