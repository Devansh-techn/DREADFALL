using UnityEngine;

/// <summary>
/// Single owner of the mouse-cursor state for the 3D prototype.
/// UI mode  = cursor free and visible (HUD buttons clickable, no mouse-look, no click-attacks).
/// Play mode = cursor locked and hidden (mouse-look and attacks active).
/// Tab toggles, Esc opens UI mode. (Esc is not used as a toggle because the Unity Editor
/// already releases the cursor on Esc.)
/// </summary>
public static class RogueliteCursor
{
    public static bool UiMode { get; private set; } = true;

    public static void SetUiMode(bool uiMode)
    {
        UiMode = uiMode;
        Apply();
    }

    public static void Toggle()
    {
        SetUiMode(!UiMode);
    }

    public static void Apply()
    {
        Cursor.lockState = UiMode ? CursorLockMode.None : CursorLockMode.Locked;
        Cursor.visible = UiMode;
    }
}
