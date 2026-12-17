using UnityEngine;

/// <summary>
/// Player options, stored in PlayerPrefs (never in the save files, so options can never affect save integrity).
/// Applied immediately when changed.
/// </summary>
public static class RogueliteSettings
{
    private const string Prefix = "aiqg.settings.";

    public static float MasterVolume { get { return Get("master", .8f); } set { Set("master", value); Apply(); } }
    public static float MusicVolume { get { return Get("music", .55f); } set { Set("music", value); Apply(); } }
    public static float SfxVolume { get { return Get("sfx", .8f); } set { Set("sfx", value); Apply(); } }
    public static float AmbienceVolume { get { return Get("ambience", .6f); } set { Set("ambience", value); Apply(); } }
    public static float MouseSensitivity { get { return Get("mouse", 1f); } set { Set("mouse", Mathf.Clamp(value, .2f, 3f)); } }
    public static bool InvertY { get { return PlayerPrefs.GetInt(Prefix + "invertY", 0) == 1; } set { PlayerPrefs.SetInt(Prefix + "invertY", value ? 1 : 0); PlayerPrefs.Save(); } }
    public static float FieldOfView { get { return Get("fov", 62f); } set { Set("fov", Mathf.Clamp(value, 50f, 90f)); Apply(); } }
    public static bool ShowDamageNumbers { get { return PlayerPrefs.GetInt(Prefix + "dmgNumbers", 1) == 1; } set { PlayerPrefs.SetInt(Prefix + "dmgNumbers", value ? 1 : 0); PlayerPrefs.Save(); } }
    /// <summary>P5: right mouse button guards and parries (default). Off: right mouse dodges as in earlier versions and V guards.</summary>
    public static bool RightMouseGuard { get { return PlayerPrefs.GetInt(Prefix + "rmbGuard", 1) == 1; } set { PlayerPrefs.SetInt(Prefix + "rmbGuard", value ? 1 : 0); PlayerPrefs.Save(); } }
    public static bool ScreenShake { get { return PlayerPrefs.GetInt(Prefix + "shake", 1) == 1; } set { PlayerPrefs.SetInt(Prefix + "shake", value ? 1 : 0); PlayerPrefs.Save(); } }
    public static bool PostEffects { get { return PlayerPrefs.GetInt(Prefix + "postfx", 1) == 1; } set { PlayerPrefs.SetInt(Prefix + "postfx", value ? 1 : 0); PlayerPrefs.Save(); Apply(); } }

    public static int Quality
    {
        get { return Mathf.Clamp(PlayerPrefs.GetInt(Prefix + "quality", QualitySettings.names.Length - 1), 0, Mathf.Max(0, QualitySettings.names.Length - 1)); }
        set { PlayerPrefs.SetInt(Prefix + "quality", value); PlayerPrefs.Save(); Apply(); }
    }

    public static bool Fullscreen
    {
        get { return PlayerPrefs.GetInt(Prefix + "fullscreen", 1) == 1; }
        set { PlayerPrefs.SetInt(Prefix + "fullscreen", value ? 1 : 0); PlayerPrefs.Save(); Apply(); }
    }

    private static float Get(string key, float def) { return PlayerPrefs.GetFloat(Prefix + key, def); }
    private static void Set(string key, float v) { PlayerPrefs.SetFloat(Prefix + key, v); PlayerPrefs.Save(); }

    public static void ResetToDefaults()
    {
        foreach (string k in new[] { "master", "music", "sfx", "ambience", "mouse", "invertY", "fov", "dmgNumbers", "shake", "postfx", "quality", "fullscreen" })
            PlayerPrefs.DeleteKey(Prefix + k);
        PlayerPrefs.Save();
        Apply();
    }

    /// <summary>Pushes the stored options into the engine (audio volume, quality, FOV, fullscreen in a player build).</summary>
    public static void Apply()
    {
        AudioListener.volume = MasterVolume;
        RogueliteAudio.ApplyVolumes();
        if (QualitySettings.GetQualityLevel() != Quality) QualitySettings.SetQualityLevel(Quality, true);
        Camera cam = Camera.main;
        if (cam != null) cam.fieldOfView = FieldOfView;
        if (cam != null)
        {
            var fx = cam.GetComponent<RoguelitePostFX>();
            if (fx != null) fx.enabled = PostEffects;
        }
#if !UNITY_EDITOR
        if (Screen.fullScreen != Fullscreen) Screen.fullScreen = Fullscreen;
#endif
    }
}
