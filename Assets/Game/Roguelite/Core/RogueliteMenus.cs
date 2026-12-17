using System;
using System.Collections.Generic;
using UnityEngine;

public enum MenuPanel { None, Pause, Settings, Controls, Credits, Inventory, Character, LostCache, ConfirmNewGame, ConfirmQuit }

/// <summary>
/// Every full-screen and panel UI of the game (IMGUI, no UI packages): main menu, loading screen, pause menu, settings,
/// controls, credits, inventory and equipment, character progression at the Ancient Crystal, the Lost Cache shrine,
/// the expedition summary (extraction / death) and the save indicator. Every button performs its action; game logic
/// triggered by a button is queued and run in Update (never inside OnGUI).
/// </summary>
public class RogueliteMenus : MonoBehaviour
{
    public static RogueliteMenus Instance { get; private set; }
    public static MenuPanel Panel { get; private set; }
    public static bool Blocking { get { var m = RogueliteGameManager.Instance; return Panel != MenuPanel.None || (m != null && (m.Screen == GameScreen.MainMenu || m.Screen == GameScreen.Loading || m.Screen == GameScreen.Summary)); } }

    private MenuPanel returnPanel = MenuPanel.None;
    private Action pending;
    private Vector2 scroll, scroll2;
    private string selectedUid = "";
    private GUIStyle title, heading, label, small, button, buttonBig, panel, center, tooltip, rarity;
    private Texture2D white, panelTex, vignette;
    private bool pausedTime;

    private static readonly Color Gold = new Color(.96f, .76f, .38f);

    public static RogueliteMenus Ensure()
    {
        if (Instance != null) return Instance;
        var go = new GameObject("__RogueliteMenus");
        DontDestroyOnLoad(go);
        Instance = go.AddComponent<RogueliteMenus>();
        return Instance;
    }

    public static void Open(MenuPanel p)
    {
        Ensure();
        Instance.returnPanel = Panel == MenuPanel.Pause ? MenuPanel.Pause : MenuPanel.None;
        Panel = p;
        Instance.selectedUid = "";
        RogueliteCursor.SetUiMode(true);
        RogueliteAudio.PlayUI("ui_click");
        Instance.ApplyTimePause();   // pause in the same frame the panel opens (not one frame later)
    }

    /// <summary>Game time stops while a panel is open during play (hub and expedition) and resumes when it closes.</summary>
    private void ApplyTimePause()
    {
        var m = RogueliteGameManager.Instance;
        bool play = m != null && (m.Screen == GameScreen.Hub || m.Screen == GameScreen.Expedition);
        bool shouldPause = play && Panel != MenuPanel.None;
        if (shouldPause && !pausedTime) { pausedTime = true; Time.timeScale = 0f; }
        else if (!shouldPause && pausedTime) { pausedTime = false; Time.timeScale = 1f; }
    }

    public static void Close()
    {
        Panel = MenuPanel.None;
        if (Instance != null) Instance.returnPanel = MenuPanel.None;
        var m = RogueliteGameManager.Instance;
        if (m != null && (m.Screen == GameScreen.Hub || m.Screen == GameScreen.Expedition)) RogueliteCursor.SetUiMode(false);
        if (Instance != null) Instance.ApplyTimePause();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
    }

    private void Update()
    {
        var m = RogueliteGameManager.Instance;
        if (pending != null) { var a = pending; pending = null; a(); }
        if (m == null) return;

        // Escape: closes the open panel (or goes back to pause), otherwise opens the pause menu in play.
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            if (Panel != MenuPanel.None) { if (returnPanel == MenuPanel.Pause && Panel != MenuPanel.Pause) { Panel = MenuPanel.Pause; returnPanel = MenuPanel.None; } else Close(); }
            else if (m.Screen == GameScreen.Hub || m.Screen == GameScreen.Expedition) Open(MenuPanel.Pause);
        }
        bool play = m.Screen == GameScreen.Hub || m.Screen == GameScreen.Expedition;
        if (play && Panel == MenuPanel.None)
        {
            if (Input.GetKeyDown(KeyCode.I)) Open(MenuPanel.Inventory);
            if (Input.GetKeyDown(KeyCode.C)) Open(MenuPanel.Character);
        }
        // Pause game time while a panel is open during play (both hub and expedition); also covers screen changes.
        ApplyTimePause();
    }

    private void Q(Action a) { pending = a; RogueliteAudio.PlayUI("ui_click"); }

    // ------------------------------------------------------------------ styles
    private void Styles()
    {
        if (title != null) return;
        white = new Texture2D(1, 1); white.SetPixel(0, 0, Color.white); white.Apply();
        panelTex = new Texture2D(8, 8);
        for (int y = 0; y < 8; y++) for (int x = 0; x < 8; x++)
        {
            bool edge = x == 0 || y == 0 || x == 7 || y == 7;
            panelTex.SetPixel(x, y, edge ? new Color(.85f, .66f, .32f, .9f) : new Color(.04f, .05f, .07f, .9f));
        }
        panelTex.Apply();
        vignette = new Texture2D(64, 64);
        for (int y = 0; y < 64; y++) for (int x = 0; x < 64; x++)
        {
            float dx = (x - 31.5f) / 32f, dy = (y - 31.5f) / 32f;
            vignette.SetPixel(x, y, new Color(0, 0, 0, Mathf.Clamp01((dx * dx + dy * dy) * .9f)));
        }
        vignette.Apply();
        Font f = RogueliteFeedback.BuiltinFont;
        title = new GUIStyle { font = f, fontSize = 54, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, normal = { textColor = Gold } };
        heading = new GUIStyle { font = f, fontSize = 24, fontStyle = FontStyle.Bold, normal = { textColor = Gold } };
        label = new GUIStyle { font = f, fontSize = 15, wordWrap = true, normal = { textColor = new Color(.92f, .9f, .86f) } };
        small = new GUIStyle(label) { fontSize = 13, normal = { textColor = new Color(.75f, .74f, .7f) } };
        center = new GUIStyle(label) { alignment = TextAnchor.MiddleCenter };
        rarity = new GUIStyle(label) { fontStyle = FontStyle.Bold };
        panel = new GUIStyle { normal = { background = panelTex }, border = new RectOffset(2, 2, 2, 2), padding = new RectOffset(18, 18, 14, 14) };
        tooltip = new GUIStyle(panel) { padding = new RectOffset(12, 12, 10, 10) };
        button = new GUIStyle(GUI.skin.button) { font = f, fontSize = 15, fontStyle = FontStyle.Bold };
        button.normal.textColor = new Color(.95f, .9f, .8f);
        button.hover.textColor = Gold;
        buttonBig = new GUIStyle(button) { fontSize = 20 };
        // P4 typography (OFL fonts): Cinzel for titles and headings, Alegreya Sans for text and buttons.
        RogueliteUIFonts.Apply(title, true); RogueliteUIFonts.Apply(heading, true);
        RogueliteUIFonts.Apply(label); RogueliteUIFonts.Apply(small); RogueliteUIFonts.Apply(center); RogueliteUIFonts.Apply(rarity);
        RogueliteUIFonts.Apply(button); RogueliteUIFonts.Apply(buttonBig);
        button.fontSize += 1; buttonBig.fontSize += 1; label.fontSize += 1;
    }

    private void Fill(Rect r, Color c) { Color o = GUI.color; GUI.color = c; GUI.DrawTexture(r, white); GUI.color = o; }

    private Rect Centered(float w, float h) { return new Rect((Screen.width - w) * .5f, (Screen.height - h) * .5f, w, h); }

    // ------------------------------------------------------------------ draw
    private void OnGUI()
    {
        var m = RogueliteGameManager.Instance;
        if (m == null) return;
        Styles();
        GUI.depth = -10;
        switch (m.Screen)
        {
            case GameScreen.MainMenu: DrawMainMenu(m); break;
            case GameScreen.Loading: DrawLoading(m); break;
            case GameScreen.Summary: DrawSummary(m); break;
        }
        // Brief realm title card right after entering an expedition.
        if (m.Screen == GameScreen.Expedition && Time.unscaledTime - m.LoadingStarted < 2.2f && !string.IsNullOrEmpty(m.LoadingText))
        {
            float a = Mathf.Clamp01(2.2f - (Time.unscaledTime - m.LoadingStarted));
            Color o = GUI.color; GUI.color = new Color(1, 1, 1, a);
            GUI.Label(new Rect(0, Screen.height * .22f, Screen.width, 70), m.LoadingText.ToUpperInvariant(), title);
            if (m.InRun) GUI.Label(new Rect(0, Screen.height * .22f + 66, Screen.width, 30), RogueliteLevelGen.ObjectiveName(m.ActiveRun.biome) + "  ·  Defeat " + RogueliteLevelGen.BossName(m.ActiveRun.biome), center);
            GUI.color = o;
        }
        switch (Panel)
        {
            case MenuPanel.Pause: DrawPause(m); break;
            case MenuPanel.Settings: DrawSettings(); break;
            case MenuPanel.Controls: DrawControls(); break;
            case MenuPanel.Credits: DrawCredits(); break;
            case MenuPanel.Inventory: DrawInventory(m); break;
            case MenuPanel.Character: DrawCharacter(m); break;
            case MenuPanel.LostCache: DrawLostCache(m); break;
            case MenuPanel.ConfirmNewGame: DrawConfirmNewGame(m); break;
            case MenuPanel.ConfirmQuit: DrawConfirmQuit(); break;
        }
        DrawSaveIndicator();
    }

    private void DrawSaveIndicator()
    {
        float age = Time.unscaledTime - RogueliteSession.LastSaveTime;
        if (RogueliteSession.LastSaveTime <= 0f || age > 1.4f) return;
        Color o = GUI.color; GUI.color = new Color(1, 1, 1, Mathf.Clamp01(1.4f - age));
        Rect r = new Rect(Screen.width - 150, Screen.height - 132, 130, 24);
        GUI.Label(r, "◆ Progress saved", small);
        GUI.color = o;
    }

    private void DrawMainMenu(RogueliteGameManager m)
    {
        GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), vignette);
        Fill(new Rect(0, 0, Screen.width * .38f, Screen.height), new Color(0, 0, 0, .45f));
        float x = Mathf.Max(40, Screen.width * .06f), y = Screen.height * .14f;
        GUI.Label(new Rect(x - 40, y, Screen.width * .38f, 70), "AI QUEST", title);
        GUI.Label(new Rect(x - 40, y + 58, Screen.width * .38f, 60), "GENERATOR", title);
        GUI.Label(new Rect(x, y + 122, Screen.width * .3f, 24), "A dark-fantasy roguelite of six realms", center);
        if (Panel != MenuPanel.None) return;
        float by = y + 180, bw = Mathf.Min(320, Screen.width * .28f);
        bool canContinue = m.HasSaveToContinue;
        GUI.enabled = canContinue;
        if (GUI.Button(new Rect(x, by, bw, 48), canContinue ? (m.InRun ? "Continue Expedition" : "Continue") : "Continue (no save)", buttonBig)) Q(m.ContinueGame);
        GUI.enabled = true;
        if (GUI.Button(new Rect(x, by + 58, bw, 48), "New Game", buttonBig))
        {
            if (canContinue) Open(MenuPanel.ConfirmNewGame); else Q(() => m.StartNewGame());
        }
        if (GUI.Button(new Rect(x, by + 116, bw, 40), "Settings", button)) Open(MenuPanel.Settings);
        if (GUI.Button(new Rect(x, by + 164, bw, 40), "Controls", button)) Open(MenuPanel.Controls);
        if (GUI.Button(new Rect(x, by + 212, bw, 40), "Credits", button)) Open(MenuPanel.Credits);
        if (GUI.Button(new Rect(x, by + 260, bw, 40), "Quit", button)) Open(MenuPanel.ConfirmQuit);
        if (canContinue)
        {
            var p = m.Profile;
            GUI.Label(new Rect(x, by + 320, bw + 80, 60), "Level " + p.level + "   ·   " + p.bankedGold + " gold   ·   " + p.ancientShards + " shards   ·   " + p.unlockedWorlds.Count + "/6 realms", small);
        }
        GUI.Label(new Rect(x, Screen.height - 36, 500, 24), "Saves are kept automatically. Version " + Application.version, small);
    }

    private void DrawLoading(RogueliteGameManager m)
    {
        Fill(new Rect(0, 0, Screen.width, Screen.height), new Color(.02f, .02f, .03f, 1f));
        GUI.Label(new Rect(0, Screen.height * .4f, Screen.width, 70), m.LoadingText, title);
        float t = (Time.unscaledTime - m.LoadingStarted) / .6f;
        Rect bar = new Rect(Screen.width * .35f, Screen.height * .4f + 90, Screen.width * .3f, 6);
        Fill(bar, new Color(1, 1, 1, .12f));
        Fill(new Rect(bar.x, bar.y, bar.width * Mathf.Clamp01(t), bar.height), Gold);
        string[] tips =
        {
            "Gold you carry is lost if you fall. Extract to bank it.", "XP and Ancient Shards are permanent the moment you earn them.",
            "Dodge (Ctrl or right mouse) makes you briefly invulnerable.", "Heavy weapons stagger; daggers strike three times as often.",
            "Spend attribute points and shards at the Ancient Crystal.", "Defeat a realm's guardian and extract to unlock the next realm.",
            "Only one Lost Cache can wait for you. Recover it at the shrine in the Sanctuary."
        };
        GUI.Label(new Rect(Screen.width * .25f, Screen.height * .4f + 110, Screen.width * .5f, 40), tips[(int)(m.LoadingStarted * 7) % tips.Length], center);
    }

    private void DrawSummary(RogueliteGameManager m)
    {
        ExpeditionSummary s = m.LastSummary;
        GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), vignette);
        Fill(new Rect(0, 0, Screen.width, Screen.height), new Color(0, 0, 0, .55f));
        Rect r = Centered(560, 470);
        GUILayout.BeginArea(r, panel);
        if (s == null) { GUILayout.Label("No expedition summary.", label); if (GUILayout.Button("Continue", buttonBig, GUILayout.Height(44))) Q(m.CloseSummary); GUILayout.EndArea(); return; }
        GUIStyle t = new GUIStyle(title) { fontSize = 38, normal = { textColor = s.extracted ? Gold : new Color(.9f, .3f, .25f) } };
        GUILayout.Label(s.extracted ? "EXTRACTED" : "YOU HAVE FALLEN", t, GUILayout.Height(54));
        GUILayout.Label(RogueliteWorldBuilder.BiomeDisplayName(s.biome) + "   ·   rooms " + s.roomsReached + " / " + s.roomsTotal, center);
        GUILayout.Space(10);
        Row("Enemies defeated", s.enemies.ToString());
        Row("Chests opened", s.chests.ToString());
        Row("Objectives", s.objectives + " / " + RogueliteLevelGen.ObjectivesPerRun);
        Row("Realm guardian", s.bossDefeated ? "Defeated" : "Alive");
        Row("XP earned (permanent)", "+" + s.xpEarned);
        Row("Ancient Shards (permanent)", "+" + s.shardsEarned);
        if (s.extracted)
        {
            Row("Gold banked", "+" + s.goldBanked);
            Row("Equipment banked", s.itemsBanked.ToString());
            if (!string.IsNullOrEmpty(s.realmUnlocked)) Row("Realm unlocked", RogueliteWorldBuilder.BiomeDisplayName(s.realmUnlocked));
        }
        else
        {
            Row("Unbanked gold lost", s.goldLost.ToString());
            Row("Equipment lost", s.itemsLost.ToString());
            if (s.cacheCreated > 0) Row("Lost Cache created", s.cacheCreated + " gold (recover it at the shrine)");
            if (s.cacheForfeited > 0) Row("Lost Cache", "not created: one is already waiting (" + s.cacheForfeited + " gold forfeited)");
        }
        GUILayout.FlexibleSpace();
        if (GUILayout.Button("Return to the Sanctuary", buttonBig, GUILayout.Height(46))) Q(m.CloseSummary);
        GUILayout.EndArea();
    }

    private void Row(string k, string v)
    {
        GUILayout.BeginHorizontal();
        GUILayout.Label(k, label, GUILayout.Width(250));
        GUILayout.Label(v, new GUIStyle(label) { fontStyle = FontStyle.Bold, normal = { textColor = Gold } });
        GUILayout.EndHorizontal();
    }

    private void DrawPause(RogueliteGameManager m)
    {
        Fill(new Rect(0, 0, Screen.width, Screen.height), new Color(0, 0, 0, .55f));
        Rect r = Centered(360, 440);
        GUILayout.BeginArea(r, panel);
        GUILayout.Label("PAUSED", new GUIStyle(title) { fontSize = 34 }, GUILayout.Height(48));
        if (GUILayout.Button("Resume", buttonBig, GUILayout.Height(42))) Close();
        if (GUILayout.Button("Inventory & Equipment  (I)", button, GUILayout.Height(34))) { Panel = MenuPanel.Inventory; returnPanel = MenuPanel.Pause; }
        if (GUILayout.Button("Character  (C)", button, GUILayout.Height(34))) { Panel = MenuPanel.Character; returnPanel = MenuPanel.Pause; }
        if (GUILayout.Button("Settings", button, GUILayout.Height(34))) { Panel = MenuPanel.Settings; returnPanel = MenuPanel.Pause; }
        if (GUILayout.Button("Controls", button, GUILayout.Height(34))) { Panel = MenuPanel.Controls; returnPanel = MenuPanel.Pause; }
        GUILayout.Space(6);
        if (GUILayout.Button(m.InRun ? "Save & return to main menu" : "Return to main menu", button, GUILayout.Height(34))) { Close(); Q(m.ReturnToMainMenu); }
        if (GUILayout.Button("Quit game", button, GUILayout.Height(34))) { Panel = MenuPanel.ConfirmQuit; returnPanel = MenuPanel.Pause; }
        GUILayout.FlexibleSpace();
        GUILayout.Label(m.InRun ? "Your expedition is saved at its last checkpoint. Unbanked gold stays at risk until you extract." : "Everything is saved.", small);
        GUILayout.EndArea();
    }

    private void Back()
    {
        if (returnPanel == MenuPanel.Pause) { Panel = MenuPanel.Pause; returnPanel = MenuPanel.None; }
        else if (RogueliteGameManager.Instance != null && RogueliteGameManager.Instance.Screen == GameScreen.MainMenu) Panel = MenuPanel.None;
        else Close();
        RogueliteAudio.PlayUI("ui_click");
    }

    private void DrawSettings()
    {
        Rect r = Centered(560, 560);
        GUILayout.BeginArea(r, panel);
        GUILayout.Label("SETTINGS", heading);
        GUILayout.Space(6);
        RogueliteSettings.MasterVolume = Slider("Master volume", RogueliteSettings.MasterVolume, 0f, 1f, "P0");
        RogueliteSettings.MusicVolume = Slider("Music", RogueliteSettings.MusicVolume, 0f, 1f, "P0");
        RogueliteSettings.SfxVolume = Slider("Effects", RogueliteSettings.SfxVolume, 0f, 1f, "P0");
        RogueliteSettings.AmbienceVolume = Slider("Ambience", RogueliteSettings.AmbienceVolume, 0f, 1f, "P0");
        RogueliteSettings.MouseSensitivity = Slider("Mouse sensitivity", RogueliteSettings.MouseSensitivity, .2f, 3f, "0.00");
        RogueliteSettings.FieldOfView = Slider("Field of view", RogueliteSettings.FieldOfView, 50f, 90f, "0");
        bool inv = GUILayout.Toggle(RogueliteSettings.InvertY, "  Invert mouse Y", label); if (inv != RogueliteSettings.InvertY) RogueliteSettings.InvertY = inv;
        bool dn = GUILayout.Toggle(RogueliteSettings.ShowDamageNumbers, "  Damage numbers", label); if (dn != RogueliteSettings.ShowDamageNumbers) RogueliteSettings.ShowDamageNumbers = dn;
        bool sh = GUILayout.Toggle(RogueliteSettings.ScreenShake, "  Screen shake", label); if (sh != RogueliteSettings.ScreenShake) RogueliteSettings.ScreenShake = sh;
        bool pf = GUILayout.Toggle(RogueliteSettings.PostEffects, "  Bloom and colour grading", label); if (pf != RogueliteSettings.PostEffects) RogueliteSettings.PostEffects = pf;
        bool fs = GUILayout.Toggle(RogueliteSettings.Fullscreen, "  Fullscreen (standalone build)", label); if (fs != RogueliteSettings.Fullscreen) RogueliteSettings.Fullscreen = fs;
        GUILayout.BeginHorizontal();
        GUILayout.Label("Graphics quality", label, GUILayout.Width(170));
        string[] names = QualitySettings.names;
        int q = RogueliteSettings.Quality;
        if (GUILayout.Button("<", button, GUILayout.Width(34)) && q > 0) RogueliteSettings.Quality = q - 1;
        GUILayout.Label(names.Length > 0 ? names[q] : "-", center, GUILayout.Width(150));
        if (GUILayout.Button(">", button, GUILayout.Width(34)) && q < names.Length - 1) RogueliteSettings.Quality = q + 1;
        GUILayout.EndHorizontal();
        GUILayout.FlexibleSpace();
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Reset to defaults", button, GUILayout.Height(36))) RogueliteSettings.ResetToDefaults();
        if (GUILayout.Button("Back", button, GUILayout.Height(36))) Back();
        GUILayout.EndHorizontal();
        GUILayout.EndArea();
    }

    private float Slider(string name, float v, float min, float max, string fmt)
    {
        GUILayout.BeginHorizontal();
        GUILayout.Label(name, label, GUILayout.Width(170));
        float n = GUILayout.HorizontalSlider(v, min, max, GUILayout.Width(270));
        GUILayout.Label(fmt == "P0" ? Mathf.RoundToInt(n * 100) + "%" : n.ToString(fmt), small, GUILayout.Width(50));
        GUILayout.EndHorizontal();
        GUILayout.Space(4);
        return Mathf.Abs(n - v) > 0.0001f ? n : v;
    }

    private void DrawControls()
    {
        Rect r = Centered(560, 520);
        GUILayout.BeginArea(r, panel);
        GUILayout.Label("CONTROLS", heading);
        string[,] rows =
        {
            { "W A S D", "Move" }, { "Mouse", "Look" }, { "Left Shift (hold)", "Sprint (uses stamina)" }, { "Space", "Jump" },
            { "Left mouse", "Attack (every third quick hit is a finisher)" }, { "Left Ctrl / Right mouse", "Dodge roll (brief invulnerability)" },
            { "F or Q", "Drink a healing flask" }, { "E", "Interact: portals, chests, objectives, stations, extraction" },
            { "I", "Inventory & equipment" }, { "C", "Character & Ancient Crystal" }, { "Tab", "Free / capture the mouse" }, { "Esc", "Pause menu / close panel" }
        };
        for (int i = 0; i < rows.GetLength(0); i++)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(rows[i, 0], new GUIStyle(label) { fontStyle = FontStyle.Bold, normal = { textColor = Gold } }, GUILayout.Width(200));
            GUILayout.Label(rows[i, 1], label);
            GUILayout.EndHorizontal();
        }
        GUILayout.FlexibleSpace();
        if (GUILayout.Button("Back", button, GUILayout.Height(36))) Back();
        GUILayout.EndArea();
    }

    private void DrawCredits()
    {
        Rect r = Centered(560, 420);
        GUILayout.BeginArea(r, panel);
        GUILayout.Label("CREDITS", heading);
        GUILayout.Label("AI Quest Generator, a dark-fantasy roguelite.", label);
        GUILayout.Label("Design and development: Devansh Singh.", label);
        GUILayout.Label("Engine: Unity 2022.3 (Built-in Render Pipeline).", label);
        GUILayout.Space(8);
        GUILayout.Label("All 3D models, textures, shaders, music and sound effects in the 3D roguelite are original and generated procedurally in code at runtime. No third-party art or audio assets are used. See docs/ASSET_LICENCE_REGISTER.md.", small);
        GUILayout.FlexibleSpace();
        if (GUILayout.Button("Back", button, GUILayout.Height(36))) Back();
        GUILayout.EndArea();
    }

    private void DrawConfirmNewGame(RogueliteGameManager m)
    {
        Rect r = Centered(520, 240);
        GUILayout.BeginArea(r, panel);
        GUILayout.Label("START A NEW GAME?", heading);
        GUILayout.Label("Your current save is not deleted: its files are moved into an archive folder inside the save folder, and a fresh character starts.", label);
        GUILayout.FlexibleSpace();
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Archive and start new", button, GUILayout.Height(40))) { Panel = MenuPanel.None; Q(() => m.StartNewGame()); }
        if (GUILayout.Button("Cancel", button, GUILayout.Height(40))) Back();
        GUILayout.EndHorizontal();
        GUILayout.EndArea();
    }

    private void DrawConfirmQuit()
    {
        Rect r = Centered(440, 200);
        GUILayout.BeginArea(r, panel);
        GUILayout.Label("QUIT THE GAME?", heading);
        GUILayout.Label("Progress is saved automatically.", label);
        GUILayout.FlexibleSpace();
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Quit", button, GUILayout.Height(40)))
        {
            if (RogueliteGameManager.Instance != null) RogueliteGameManager.Instance.Checkpoint();
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
        if (GUILayout.Button("Cancel", button, GUILayout.Height(40))) Back();
        GUILayout.EndHorizontal();
        GUILayout.EndArea();
    }

    // ------------------------------------------------------------------ inventory & equipment
    private void DrawInventory(RogueliteGameManager m)
    {
        var p = m.Profile;
        bool canChange = !m.InRun;
        Rect r = Centered(Mathf.Min(980, Screen.width - 40), Mathf.Min(640, Screen.height - 40));
        GUILayout.BeginArea(r, panel);
        GUILayout.BeginHorizontal();
        GUILayout.Label("INVENTORY & EQUIPMENT", heading);
        GUILayout.FlexibleSpace();
        GUILayout.Label(p.stash.Count + " / " + RogueliteItems.MaxStash + " items   ·   " + p.bankedGold + " gold", small);
        GUILayout.EndHorizontal();
        if (!canChange) GUILayout.Label("You are on an expedition: equipment can be changed in the Sanctuary. Loot found now is banked when you extract.", small);
        GUILayout.BeginHorizontal();

        // Equipped slots
        GUILayout.BeginVertical(GUILayout.Width(300));
        GUILayout.Label("EQUIPPED", new GUIStyle(heading) { fontSize = 17 });
        foreach (ItemSlot slot in new[] { ItemSlot.Weapon, ItemSlot.Armor, ItemSlot.Trinket })
        {
            ItemData it = RogueliteItems.Equipped(p, slot);
            GUILayout.BeginVertical(tooltip);
            GUILayout.Label(slot.ToString().ToUpperInvariant(), small);
            if (it != null) { ItemLabel(it); GUILayout.Label(RogueliteItems.StatSummary(it), small); }
            else GUILayout.Label(slot == ItemSlot.Weapon ? "Runed Longsword (starter): 35 dmg | 2.2 hits/s | 2.4 m reach" : "(empty)", small);
            GUI.enabled = canChange && (it != null);
            if (GUILayout.Button("Unequip", button, GUILayout.Height(26))) Q(() => m.UnequipSlot(slot));
            GUI.enabled = true;
            GUILayout.EndVertical();
        }
        PlayerStats st = RogueliteItems.ComputeStats(p);
        GUILayout.Label("Health " + st.maxHealth + "   ·   Damage " + Mathf.RoundToInt(st.damage) + "   ·   Armour " + Mathf.RoundToInt(st.damageReduction * 100) + "%", small);
        GUILayout.Label("Speed " + Mathf.RoundToInt(st.moveSpeedMultiplier * 100) + "%   ·   Stamina " + Mathf.RoundToInt(st.maxStamina) + "   ·   Gold bonus " + Mathf.RoundToInt((st.goldMultiplier - 1) * 100) + "%", small);
        GUILayout.EndVertical();

        // Stash list
        GUILayout.BeginVertical();
        GUILayout.Label("STASH", new GUIStyle(heading) { fontSize = 17 });
        scroll = GUILayout.BeginScrollView(scroll, GUILayout.Height(r.height - 170));
        if (p.stash.Count == 0) GUILayout.Label("Your stash is empty. Loot from chests, elites and guardians is banked here when you extract.", small);
        List<ItemData> items = new List<ItemData>(p.stash);
        items.Sort((a, b) => a.baseId == b.baseId ? b.rarity.CompareTo(a.rarity) : string.CompareOrdinal(a.baseId, b.baseId));
        foreach (ItemData it in items)
        {
            ItemBase b = RogueliteItems.BaseOf(it);
            if (b == null) continue;
            bool equipped = it.uid == p.equippedWeapon || it.uid == p.equippedArmor || it.uid == p.equippedTrinket;
            GUILayout.BeginHorizontal(tooltip);
            GUILayout.BeginVertical();
            ItemLabel(it);
            GUILayout.Label(b.slot + "  ·  level " + it.level + "  ·  " + RogueliteItems.StatSummary(it), small);
            ItemData current = RogueliteItems.Equipped(p, b.slot);
            float cur = current != null ? RogueliteItems.Power(current) : (b.slot == ItemSlot.Weapon ? 35f / .45f : 0f);
            float diff = RogueliteItems.Power(it) - cur;
            if (!equipped) GUILayout.Label(diff >= 0 ? "▲ better than equipped (+" + Mathf.RoundToInt(diff) + " power)" : "▼ weaker than equipped (" + Mathf.RoundToInt(diff) + " power)",
                new GUIStyle(small) { normal = { textColor = diff >= 0 ? new Color(.45f, .95f, .5f) : new Color(.95f, .45f, .4f) } });
            else GUILayout.Label("● equipped", new GUIStyle(small) { normal = { textColor = Gold } });
            GUILayout.EndVertical();
            GUI.enabled = canChange && !equipped;
            if (GUILayout.Button("Equip", button, GUILayout.Width(80), GUILayout.Height(30))) { string uid = it.uid; Q(() => m.EquipItem(uid)); }
            GUI.enabled = canChange;
            if (GUILayout.Button(selectedUid == it.uid ? "Confirm +" + RogueliteItems.SalvageValue(it) + "g" : "Salvage", button, GUILayout.Width(130), GUILayout.Height(30)))
            {
                if (selectedUid == it.uid) { string uid = it.uid; selectedUid = ""; Q(() => m.SalvageItem(uid)); }
                else selectedUid = it.uid;
            }
            GUI.enabled = true;
            GUILayout.EndHorizontal();
        }
        GUILayout.EndScrollView();
        GUILayout.EndVertical();
        GUILayout.EndHorizontal();
        if (m.InRun && m.ActiveRun.itemsFound > 0) GUILayout.Label("Carried this expedition (not yet banked): " + m.ActiveRun.itemsFound + " item(s).", small);
        if (GUILayout.Button("Close", button, GUILayout.Height(34))) Back();
        GUILayout.EndArea();
    }

    private void ItemLabel(ItemData it)
    {
        GUIStyle s = new GUIStyle(rarity) { normal = { textColor = RogueliteItems.RarityColors[Mathf.Clamp(it.rarity, 0, 4)] } };
        GUILayout.Label(RogueliteItems.DisplayName(it), s);
    }

    // ------------------------------------------------------------------ character & Ancient Crystal
    private void DrawCharacter(RogueliteGameManager m)
    {
        var p = m.Profile;
        bool canChange = !m.InRun;
        Rect r = Centered(Mathf.Min(900, Screen.width - 40), Mathf.Min(620, Screen.height - 40));
        GUILayout.BeginArea(r, panel);
        GUILayout.Label("CHARACTER  ·  THE ANCIENT CRYSTAL", heading);
        GUILayout.Label("Level " + p.level + "   ·   XP " + p.xp + " / " + (p.level * 100) + "   ·   " + p.bankedGold + " banked gold   ·   " + p.ancientShards + " Ancient Shards", label);
        if (!canChange) GUILayout.Label("Training and upgrades are done at the Ancient Crystal in the Sanctuary.", small);
        GUILayout.BeginHorizontal();
        GUILayout.BeginVertical(GUILayout.Width(r.width * .45f));
        int points = RogueliteItems.AttributePointsAvailable(p);
        GUILayout.Label("ATTRIBUTES  (" + points + " point" + (points == 1 ? "" : "s") + " to spend)", new GUIStyle(heading) { fontSize = 17 });
        foreach (string a in RogueliteItems.AttributeIds)
        {
            GUILayout.BeginHorizontal(tooltip);
            GUILayout.BeginVertical();
            GUILayout.Label(char.ToUpperInvariant(a[0]) + a.Substring(1) + "  " + RogueliteItems.GetAttribute(p, a) + " / " + RogueliteItems.MaxAttributeRank, rarity);
            GUILayout.Label(RogueliteItems.AttributeDescription(a), small);
            GUILayout.EndVertical();
            GUI.enabled = canChange && points > 0 && RogueliteItems.GetAttribute(p, a) < RogueliteItems.MaxAttributeRank;
            if (GUILayout.Button("+1", button, GUILayout.Width(56), GUILayout.Height(34))) { string id = a; Q(() => m.SpendAttributePoint(id)); }
            GUI.enabled = true;
            GUILayout.EndHorizontal();
        }
        PlayerStats st = RogueliteItems.ComputeStats(p);
        GUILayout.Space(6);
        GUILayout.Label("Max health " + st.maxHealth + "  ·  Damage " + Mathf.RoundToInt(st.damage) + "  ·  Stamina " + Mathf.RoundToInt(st.maxStamina), small);
        GUILayout.Label("Flasks " + st.flasks + "  ·  Dodge charges " + st.dashCharges + "  ·  Gold bonus " + Mathf.RoundToInt((st.goldMultiplier - 1) * 100) + "%", small);
        GUILayout.Space(6);
        GUILayout.Label("Realms unlocked: " + p.unlockedWorlds.Count + " / 6   ·   Guardians defeated: " + p.bossesDefeated.Count + " / 6", small);
        GUILayout.Label("Expeditions: " + p.stats.runsExtracted + " extracted, " + p.stats.runsDied + " fallen   ·   Lifetime gold banked " + p.stats.lifetimeGoldBanked, small);
        GUILayout.EndVertical();

        GUILayout.BeginVertical();
        GUILayout.Label("CRYSTAL UPGRADES", new GUIStyle(heading) { fontSize = 17 });
        scroll2 = GUILayout.BeginScrollView(scroll2, GUILayout.Height(r.height - 170));
        foreach (CrystalUpgrade u in RogueliteItems.Upgrades)
        {
            int rank = RogueliteItems.GetUpgradeRank(p, u.id);
            GUILayout.BeginHorizontal(tooltip);
            GUILayout.BeginVertical();
            GUILayout.Label(u.name + "  " + rank + " / " + u.maxRank, rarity);
            GUILayout.Label(u.description, small);
            GUILayout.EndVertical();
            if (rank < u.maxRank)
            {
                int g = RogueliteItems.UpgradeGoldCost(u, rank), s = RogueliteItems.UpgradeShardCost(u, rank);
                GUI.enabled = canChange && p.bankedGold >= g && p.ancientShards >= s;
                if (GUILayout.Button(g + "g + " + s + "◆", button, GUILayout.Width(120), GUILayout.Height(34))) { string id = u.id; Q(() => m.BuyUpgrade(id)); }
                GUI.enabled = true;
            }
            else GUILayout.Label("MAX", new GUIStyle(rarity) { normal = { textColor = Gold } }, GUILayout.Width(60));
            GUILayout.EndHorizontal();
        }
        GUILayout.EndScrollView();
        GUILayout.EndVertical();
        GUILayout.EndHorizontal();
        if (GUILayout.Button("Close", button, GUILayout.Height(34))) Back();
        GUILayout.EndArea();
    }

    // ------------------------------------------------------------------ Lost Cache shrine
    private void DrawLostCache(RogueliteGameManager m)
    {
        var c = m.Profile.lostCache;
        Rect r = Centered(520, 280);
        GUILayout.BeginArea(r, panel);
        GUILayout.Label("SHRINE OF THE LOST", heading);
        if (c.present)
        {
            GUILayout.Label("A Lost Cache waits for you: " + c.gold + " gold, left behind when you fell in " + RogueliteWorldBuilder.BiomeDisplayName(c.biome) + ".", label);
            GUILayout.Label("Only one Lost Cache can exist. While this one waits, a new defeat cannot leave another cache.", small);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Recover " + c.gold + " gold", buttonBig, GUILayout.Height(44))) { Close(); Q(m.RecoverLostCache); }
        }
        else
        {
            GUILayout.Label("No Lost Cache is waiting. When you fall on an expedition, a quarter of your unbanked gold is kept here for you to recover.", label);
            GUILayout.FlexibleSpace();
        }
        if (GUILayout.Button("Close", button, GUILayout.Height(34))) Back();
        GUILayout.EndArea();
    }
}
