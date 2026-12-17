using UnityEngine;

/// <summary>
/// P4 typography: Cinzel (titles) and Alegreya Sans (body), both SIL Open Font License 1.1, shipped in Resources/P4/Fonts.
/// Falls back to the built-in font when a file is missing, so UI never breaks.
/// </summary>
public static class RogueliteUIFonts
{
    private static Font title, body, bold;
    private static bool loaded;
    private static void Load()
    {
        if (loaded) return;
        loaded = true;
        title = Resources.Load<Font>("P4/Fonts/Cinzel");
        body = Resources.Load<Font>("P4/Fonts/AlegreyaSans-Regular");
        bold = Resources.Load<Font>("P4/Fonts/AlegreyaSans-Bold");
    }
    public static Font Title { get { Load(); return title != null ? title : RogueliteFeedback.BuiltinFont; } }
    public static Font Body { get { Load(); return body != null ? body : RogueliteFeedback.BuiltinFont; } }
    public static Font Bold { get { Load(); return bold != null ? bold : Body; } }

    /// <summary>Applies the P4 fonts to a style: bold styles get the bold face (no synthetic bold), titles get Cinzel.</summary>
    public static GUIStyle Apply(GUIStyle s, bool isTitle = false)
    {
        if (s == null) return null;
        if (isTitle) { s.font = Title; s.fontStyle = FontStyle.Normal; }
        else if (s.fontStyle == FontStyle.Bold) { s.font = Bold; s.fontStyle = FontStyle.Normal; }
        else s.font = Body;
        return s;
    }
}
