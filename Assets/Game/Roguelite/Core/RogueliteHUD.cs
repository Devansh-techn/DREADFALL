using System;
using UnityEngine;

/// <summary>
/// Action-RPG HUD (IMGUI; no UI packages needed). Shows only what the game actually has:
/// health, level and XP progress, banked gold, Ancient Shards, the expedition's unbanked gold / XP / kills / chests,
/// current realm and objective, the equipped weapon (the sword: 35 damage, left click), the interaction prompt and notices.
/// The menu (world selection, debug tools) appears only while the cursor is free (Tab).
/// Button clicks never run game logic inside OnGUI: the action is queued and executed in Update, because rebuilding the
/// world mid-OnGUI makes IMGUI's Layout and Repaint passes disagree.
/// </summary>
public class RogueliteHUD : MonoBehaviour
{
    private string notice = "Welcome to the Expedition Hub.";
    private float noticeTime;
    private RogueliteGameManager manager;
    private bool subscribed;
    private Action pending;
    private GUIStyle labelStyle, buttonStyle, panelStyle, titleStyle, smallStyle, promptStyle, noticeStyle, barTextStyle, bigStyle, keyStyle, numberStyle, levelStyle, levelCaption, keySmall;
    private Texture2D white, panelTex, coinTex, shardTex, swordTex, ringTex;
    private Vector2 scroll;
    private float shownHealth = -1f;

    private static readonly Color Panel = new Color(.04f, .05f, .07f, .82f);
    private static readonly Color Edge = new Color(.85f, .66f, .32f, .9f);
    private static readonly Color Accent = new Color(.96f, .76f, .38f);

    private void Start() { TrySubscribe(); }

    private void Update()
    {
        if (!subscribed) TrySubscribe();
        if (pending != null)
        {
            var action = pending;
            pending = null;
            action();
        }
    }

    private void TrySubscribe()
    {
        manager = RogueliteGameManager.Instance;
        if (manager != null && !subscribed) { manager.Message += OnMessage; subscribed = true; }
    }

    private void OnDestroy()
    {
        if (manager != null && subscribed) manager.Message -= OnMessage;
        foreach (var t in new[] { white, panelTex, coinTex, shardTex, swordTex, ringTex }) if (t != null) Destroy(t);
    }

    private void OnMessage(string value) { notice = value; noticeTime = Time.unscaledTime; }

    // ------------------------------------------------------------------ styles & procedural icons
    private void EnsureStyles()
    {
        if (labelStyle != null) return;
        white = Solid(Color.white);
        panelTex = PanelTexture();
        coinTex = Icon(0); shardTex = Icon(1); swordTex = Icon(2); ringTex = Icon(3);

        labelStyle = new GUIStyle(GUI.skin.label) { fontSize = 15, wordWrap = true };
        labelStyle.normal.textColor = new Color(.93f, .92f, .88f);
        smallStyle = new GUIStyle(labelStyle) { fontSize = 12 };
        smallStyle.normal.textColor = new Color(.7f, .72f, .74f);
        titleStyle = new GUIStyle(labelStyle) { fontSize = 17, fontStyle = FontStyle.Bold };
        titleStyle.normal.textColor = Accent;
        bigStyle = new GUIStyle(labelStyle) { fontSize = 22, fontStyle = FontStyle.Bold, wordWrap = false };
        bigStyle.normal.textColor = new Color(1f, .95f, .85f);
        numberStyle = new GUIStyle(labelStyle) { fontSize = 17, fontStyle = FontStyle.Bold, wordWrap = false, alignment = TextAnchor.MiddleLeft };
        numberStyle.normal.textColor = new Color(1f, .95f, .85f);
        buttonStyle = new GUIStyle(GUI.skin.button) { fontSize = 15 };
        panelStyle = new GUIStyle(GUI.skin.box) { wordWrap = true, alignment = TextAnchor.UpperLeft, padding = new RectOffset(14, 14, 12, 12), border = new RectOffset(6, 6, 6, 6) };
        panelStyle.normal.background = panelTex;
        noticeStyle = new GUIStyle(panelStyle) { fontSize = 15, alignment = TextAnchor.MiddleCenter, padding = new RectOffset(14, 14, 9, 9) };
        noticeStyle.normal.textColor = new Color(1f, .9f, .65f);
        promptStyle = new GUIStyle(labelStyle) { fontSize = 18, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft, wordWrap = false };
        promptStyle.normal.textColor = new Color(1f, .95f, .85f);
        keyStyle = new GUIStyle(labelStyle) { fontSize = 16, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, wordWrap = false };
        keyStyle.normal.textColor = new Color(.08f, .08f, .1f);
        barTextStyle = new GUIStyle(labelStyle) { fontSize = 13, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, wordWrap = false };
        levelStyle = new GUIStyle(bigStyle) { alignment = TextAnchor.MiddleCenter };
        levelCaption = new GUIStyle(smallStyle) { alignment = TextAnchor.MiddleCenter };
        keySmall = new GUIStyle(keyStyle) { fontSize = 12 };
        // P4 typography (OFL fonts)
        foreach (var st in new[] { labelStyle, smallStyle, bigStyle, numberStyle, buttonStyle, panelStyle, noticeStyle, promptStyle, keyStyle, barTextStyle, levelStyle, levelCaption, keySmall }) RogueliteUIFonts.Apply(st);
        RogueliteUIFonts.Apply(titleStyle, true);
        bossTitle = RogueliteUIFonts.Apply(new GUIStyle(labelStyle) { fontSize = 22, alignment = TextAnchor.MiddleCenter, wordWrap = false }, true);
        bossTitle.normal.textColor = new Color(1f, .86f, .62f);
    }

    private GUIStyle bossTitle;
    private float bossGhost = 1f, bossShown = -1f;
    private int fadeScreen = -1; private object fadePlayer; private float fadeStart = -10f;

    /// <summary>P4 loading transition: a short fade from black whenever the screen or the world (player instance) changes.</summary>
    private void DrawFade()
    {
        var m = RogueliteGameManager.Instance;
        int scr = m != null ? (int)m.Screen : -1;
        object pl = ThirdPersonExplorer.Active;
        if (scr != fadeScreen || !ReferenceEquals(pl, fadePlayer)) { fadeScreen = scr; fadePlayer = pl; fadeStart = Time.unscaledTime; }
        float t = (Time.unscaledTime - fadeStart) / 0.45f;
        if (t < 1f) Fill(new Rect(0, 0, Screen.width, Screen.height), new Color(0, 0, 0, 1f - t * t));
    }

    private static Texture2D Solid(Color c) { var t = new Texture2D(1, 1); t.SetPixel(0, 0, c); t.Apply(); return t; }

    /// <summary>Dark panel with a thin bronze rim (9-sliced by panelStyle.border).</summary>
    private static Texture2D PanelTexture()
    {
        const int s = 16;
        var t = new Texture2D(s, s) { filterMode = FilterMode.Bilinear };
        for (int y = 0; y < s; y++)
            for (int x = 0; x < s; x++)
            {
                bool rim = x == 0 || y == 0 || x == s - 1 || y == s - 1;
                bool inner = x == 1 || y == 1 || x == s - 2 || y == s - 2;
                t.SetPixel(x, y, rim ? new Color(Edge.r, Edge.g, Edge.b, .75f) : inner ? new Color(0, 0, 0, .9f) : Panel);
            }
        t.Apply();
        return t;
    }

    /// <summary>Small procedural icons: 0 coin, 1 shard, 2 sword, 3 ring (level badge).</summary>
    private static Texture2D Icon(int kind)
    {
        const int s = 64;
        var t = new Texture2D(s, s, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear };
        for (int y = 0; y < s; y++)
            for (int x = 0; x < s; x++)
            {
                float u = (x + .5f) / s * 2 - 1, v = (y + .5f) / s * 2 - 1, r = Mathf.Sqrt(u * u + v * v);
                Color c = Color.clear;
                if (kind == 0)
                {
                    if (r < .9f) c = Color.Lerp(new Color(1f, .85f, .35f), new Color(.75f, .5f, .12f), Mathf.Clamp01((u + v) * .5f + .5f));
                    if (r > .62f && r < .72f) c = new Color(.6f, .38f, .08f);
                    if (r < .9f && r > .86f) c = new Color(.45f, .28f, .05f);
                }
                else if (kind == 1)
                {
                    float d = Mathf.Abs(u) * 1.6f + Mathf.Abs(v);
                    if (d < .92f) c = Color.Lerp(new Color(.55f, .95f, 1f), new Color(.25f, .45f, 1f), Mathf.Clamp01(v * .5f + .5f + u * .3f));
                    if (d < .92f && Mathf.Abs(u) < .05f) c = Color.white;
                }
                else if (kind == 2)
                {
                    float bu = (u - v) * .7071f, bv = (u + v) * .7071f;   // diagonal blade
                    if (Mathf.Abs(bu) < .09f && bv > -.35f && bv < .9f) c = new Color(.85f, .88f, .95f);
                    if (Mathf.Abs(bv + .38f) < .06f && Mathf.Abs(bu) < .32f) c = new Color(1f, .78f, .3f);
                    if (Mathf.Abs(bu) < .06f && bv < -.38f && bv > -.8f) c = new Color(.45f, .3f, .2f);
                }
                else
                {
                    if (r < .95f && r > .78f) c = new Color(1f, .78f, .35f);
                    else if (r <= .78f) c = new Color(.08f, .09f, .12f, .95f);
                }
                t.SetPixel(x, y, c);
            }
        t.Apply();
        return t;
    }

    private void Queue(Action action) { pending = action; }

    private void Fill(Rect r, Color c)
    {
        Color old = GUI.color;
        GUI.color = c;
        GUI.DrawTexture(r, white);
        GUI.color = old;
    }

    private static void Shadowed(Rect r, string text, GUIStyle style)
    {
        Color old = style.normal.textColor;
        style.normal.textColor = new Color(0, 0, 0, .75f);
        GUI.Label(new Rect(r.x + 1.5f, r.y + 1.5f, r.width, r.height), text, style);
        style.normal.textColor = old;
        GUI.Label(r, text, style);
    }

    // ------------------------------------------------------------------ layout
    private void OnGUI()
    {
        if (manager == null) return;
        EnsureStyles();
        if (manager.Screen != GameScreen.Hub && manager.Screen != GameScreen.Expedition) { DrawFade(); return; }   // menus, loading and summary draw themselves
        bool panelOpen = RogueliteMenus.Panel != MenuPanel.None;
        bool ui = RogueliteCursor.UiMode && !panelOpen;
        bool inRun = manager.InRun;
        ThirdPersonExplorer player = ThirdPersonExplorer.Active;

        DrawHurtFlash(player);
        DrawObjective(inRun);
        DrawPlayerFrame(player, inRun);
        DrawWeapon();
        if (inRun) DrawRunPanel();
        DrawBossBar();
        if (!ui && !panelOpen) DrawCrosshairAndPrompt(player);
        if (!ui && !panelOpen) DrawCombatCue(player);
        if (Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.K && !panelOpen) guideOpen = !guideOpen;
        if (guideOpen && !panelOpen) DrawCombatGuide(player);
        DrawRecentNotice();
        if (ui) DrawMenu(inRun);
        DrawFade();
    }

    /// <summary>Top left: realm and current objective.</summary>
    private void DrawObjective(bool inRun)
    {
        string realm, objective;
        if (inRun)
        {
            var r = manager.ActiveRun;
            realm = RogueliteWorldBuilder.BiomeDisplayName(r.biome).ToUpperInvariant();
            if (r.generatorVersion == 2)
                objective = r.extractionUnlocked
                    ? "Extraction is open: return to the portal (E) to bank your loot"
                    : RogueliteLevelGen.ObjectiveName(r.biome) + " " + r.objectivesDone + "/" + r.objectivesRequired + "   ·   Guardian: " + (r.bossDefeated ? "defeated" : "alive") + "   ·   Room " + (r.roomIndex + 1) + "/" + r.roomsTotal;
            else
                objective = r.extractionUnlocked
                    ? "Extract at the portal in the final chamber (E) to bank your gold"
                    : "Reach the final chamber   ·   Room " + (r.roomIndex + 1) + " / " + r.roomsTotal;
        }
        else if (RogueliteProvingGrounds.Active)
        {
            realm = "THE PROVING GROUNDS";
            objective = "Training yard: every technique unlocked, no rewards, no risk   ·   Horn (E): next wave   ·   K: combat guide";
        }
        else
        {
            realm = "THE SANCTUARY";
            int pts = RogueliteItems.AttributePointsAvailable(manager.Profile);
            objective = pts > 0 ? "You have " + pts + " attribute point" + (pts == 1 ? "" : "s") + ": visit the Ancient Crystal (E)" : "Choose a realm: walk to a portal and press E";
        }
        Rect box = new Rect(18, 16, 560, 62);
        GUI.Box(box, GUIContent.none, panelStyle);
        Shadowed(new Rect(box.x + 14, box.y + 6, box.width - 20, 26), realm, titleStyle);
        GUI.Label(new Rect(box.x + 14, box.y + 32, box.width - 20, 24), objective, labelStyle);
    }

    /// <summary>Bottom left: level badge, health and XP bars, gold and shards.</summary>
    private void DrawPlayerFrame(ThirdPersonExplorer player, bool inRun)
    {
        int max = player != null ? player.MaxHealth : 100;
        int hp = player != null ? player.Health : (inRun ? manager.ActiveRun.currentHealth : max);
        if (max <= 0) max = 100;
        float target = Mathf.Clamp01((float)hp / max);
        if (shownHealth < 0f || Event.current.type != EventType.Repaint) { if (shownHealth < 0f) shownHealth = target; }
        else shownHealth = Mathf.MoveTowards(shownHealth, target, Time.unscaledDeltaTime * 0.6f);   // trailing damage bar

        float x = 18, y = Screen.height - 128, w = 420;
        GUI.Box(new Rect(x, y - 30, w, 142), GUIContent.none, panelStyle);
        if (player != null)
        {
            // Stamina bar, dodge charges and healing flasks.
            Rect sb = new Rect(x + 92, y - 18, w - 220, 8);
            Fill(new Rect(sb.x - 1, sb.y - 1, sb.width + 2, sb.height + 2), new Color(0, 0, 0, .85f));
            Fill(new Rect(sb.x, sb.y, sb.width * Mathf.Clamp01(player.Stamina / Mathf.Max(1f, player.MaxStamina)), sb.height), player.Exhausted ? new Color(.7f, .4f, .2f) : new Color(.45f, .9f, .4f));
            GUI.Label(new Rect(x + 12, y - 25, 80, 20), "STAMINA", smallStyle);
            int charges = player.Stats != null ? player.Stats.dashCharges : 1;
            for (int i = 0; i < charges; i++) Fill(new Rect(sb.xMax + 10 + i * 14, sb.y - 2, 10, 12), i < player.DashCharges ? new Color(.7f, .8f, 1f) : new Color(.25f, .25f, .3f));
            int flasks = player.FlasksLeft;
            GUI.Label(new Rect(sb.xMax + 44, y - 25, 90, 20), "Flask x" + flasks + "  [F]", smallStyle);
        }
        // level badge
        Rect badge = new Rect(x + 12, y + 14, 66, 66);
        GUI.DrawTexture(badge, ringTex);
        Shadowed(badge, manager.Profile.level.ToString(), levelStyle);
        GUI.Label(new Rect(x + 12, y + 80, 66, 20), "LEVEL", levelCaption);

        // health bar (segmented every 10 HP, trailing damage)
        Rect hb = new Rect(x + 92, y + 18, w - 108, 24);
        Fill(new Rect(hb.x - 2, hb.y - 2, hb.width + 4, hb.height + 4), new Color(0, 0, 0, .85f));
        Fill(hb, new Color(.16f, .03f, .03f, .95f));
        Fill(new Rect(hb.x, hb.y, hb.width * Mathf.Max(shownHealth, target), hb.height), new Color(.95f, .75f, .45f, .9f));
        Color hc = Color.Lerp(new Color(.75f, .08f, .06f), new Color(.85f, .16f, .12f), target);
        Fill(new Rect(hb.x, hb.y, hb.width * target, hb.height), hc);
        Fill(new Rect(hb.x, hb.y, hb.width * target, hb.height * .35f), new Color(1f, 1f, 1f, .14f));
        for (int i = 1; i < max / 10; i++) Fill(new Rect(hb.x + hb.width * (i * 10f / max), hb.y, 1, hb.height), new Color(0, 0, 0, .35f));
        Shadowed(hb, "HEALTH   " + hp + " / " + max, barTextStyle);

        // XP bar
        int needed = Mathf.Max(1, manager.Profile.level * 100);
        float xpT = Mathf.Clamp01((float)manager.Profile.xp / needed);
        Rect xb = new Rect(x + 92, y + 50, w - 108, 12);
        Fill(new Rect(xb.x - 2, xb.y - 2, xb.width + 4, xb.height + 4), new Color(0, 0, 0, .85f));
        Fill(xb, new Color(.05f, .08f, .14f, .95f));
        Fill(new Rect(xb.x, xb.y, xb.width * xpT, xb.height), new Color(.35f, .7f, 1f));
        GUI.Label(new Rect(xb.x, xb.y + 12, xb.width, 18), "XP " + manager.Profile.xp + " / " + needed, smallStyle);

        // currencies
        GUI.DrawTexture(new Rect(x + 92, y + 80, 22, 22), coinTex);
        Shadowed(new Rect(x + 118, y + 79, 120, 24), manager.Profile.bankedGold.ToString(), numberStyle);
        GUI.Label(new Rect(x + 170, y + 82, 80, 20), "banked", smallStyle);
        GUI.DrawTexture(new Rect(x + 250, y + 80, 22, 22), shardTex);
        Shadowed(new Rect(x + 276, y + 79, 60, 24), manager.Profile.ancientShards.ToString(), numberStyle);
        GUI.Label(new Rect(x + 302, y + 82, 100, 20), "Ancient Shards", smallStyle);
    }

    /// <summary>
    /// Bottom right (P5): equipped weapon and fighting style, light-combo pips, heavy/guard keys, the weapon ability with its
    /// cooldown and unlock level, and the ultimate charge. Only real, working actions are shown.
    /// </summary>
    private void DrawWeapon()
    {
        ThirdPersonExplorer p = ThirdPersonExplorer.Active;
        PlayerStats st = p != null && p.Stats != null ? p.Stats : RogueliteItems.ComputeStats(manager.Profile);
        Moveset mv = RogueliteMovesets.For(st.weaponBaseId);
        Rect box = new Rect(Screen.width - 338, Screen.height - 176, 320, 160);
        GUI.Box(box, GUIContent.none, panelStyle);
        GUI.DrawTexture(new Rect(box.x + 12, box.y + 12, 46, 46), swordTex);
        Shadowed(new Rect(box.x + 66, box.y + 8, 250, 24), st.weaponName, numberStyle);
        GUI.Label(new Rect(box.x + 66, box.y + 32, 250, 20), mv.style + "  ·  " + Mathf.RoundToInt(st.damage) + " dmg", smallStyle);
        // combo pips: lit up to the current step while the chain is alive
        bool chain = p != null && Time.time - p.LastAttackTime < st.swingTime * 1.6f + 0.45f && p.ActionKind == "light";
        for (int i = 0; i < mv.light.Length; i++)
            Fill(new Rect(box.x + 66 + i * 18, box.y + 52, 14, 5), chain && i < p.ComboStep ? Accent : new Color(.3f, .3f, .32f));
        // key row
        float ky = box.y + 62;
        DrawKey(new Rect(box.x + 12, ky, 40, 20), "LMB", 12); GUI.Label(new Rect(box.x + 56, ky, 70, 20), "combo", smallStyle);
        DrawKey(new Rect(box.x + 112, ky, 22, 20), "R", 12); GUI.Label(new Rect(box.x + 138, ky, 80, 20), "heavy/hold", smallStyle);
        DrawKey(new Rect(box.x + 216, ky, 40, 20), RogueliteSettings.RightMouseGuard ? "RMB" : "V", 12); GUI.Label(new Rect(box.x + 260, ky, 60, 20), "guard", smallStyle);
        // ability
        Rect ab = new Rect(box.x + 12, box.y + 94, 52, 52);
        bool unlocked = p != null && p.AbilityUnlocked;
        float cd = p != null ? p.AbilityCooldownLeft : 0f;
        Fill(ab, new Color(0, 0, 0, .7f));
        Fill(new Rect(ab.x + 2, ab.y + 2, ab.width - 4, ab.height - 4), unlocked ? new Color(.18f, .2f, .26f) : new Color(.12f, .12f, .13f));
        if (unlocked && cd > 0f && mv.ability != null) Fill(new Rect(ab.x + 2, ab.y + 2, ab.width - 4, (ab.height - 4) * Mathf.Clamp01(cd / mv.ability.cooldown)), new Color(0, 0, 0, .65f));
        if (unlocked && cd <= 0f) Fill(new Rect(ab.x, ab.yMax - 3, ab.width, 3), Accent);
        Shadowed(new Rect(ab.x, ab.y + 4, ab.width, 22), unlocked ? (cd > 0f ? Mathf.CeilToInt(cd).ToString() : "") : "Lv" + RogueliteMovesets.AbilityUnlockLevel, barTextStyle);
        DrawKey(new Rect(ab.x + 15, ab.yMax - 22, 22, 18), "Q", 12);
        if (mv.ability != null) { GUI.Label(new Rect(ab.xMax + 8, ab.y + 2, 110, 20), mv.ability.name, smallStyle); GUI.Label(new Rect(ab.xMax + 8, ab.y + 22, 110, 20), unlocked ? (cd > 0f ? "recharging" : "ready") : "locked", smallStyle); }
        // ultimate
        Rect ub = new Rect(box.x + 196, box.y + 118, 112, 10);
        bool uUnlocked = p != null && p.UltimateUnlocked;
        float charge = p != null ? p.UltimateCharge / 100f : 0f;
        Fill(new Rect(ub.x - 1, ub.y - 1, ub.width + 2, ub.height + 2), new Color(0, 0, 0, .85f));
        Fill(ub, new Color(.06f, .08f, .12f));
        Color uc = charge >= 1f ? Color.Lerp(new Color(.5f, .8f, 1f), Color.white, .3f + .3f * Mathf.Sin(Time.unscaledTime * 6f)) : new Color(.35f, .6f, .95f);
        if (uUnlocked) Fill(new Rect(ub.x, ub.y, ub.width * charge, ub.height), uc);
        DrawKey(new Rect(ub.x - 28, ub.y - 5, 22, 18), "X", 12);
        GUI.Label(new Rect(ub.x, ub.y + 11, 112, 20), uUnlocked ? (charge >= 1f ? "ULTIMATE" : Mathf.FloorToInt(charge * 100f) + "%") : "Lv" + RogueliteMovesets.UltimateUnlockLevel, smallStyle);
        if (mv.ultimate != null) GUI.Label(new Rect(ub.x - 28, ub.y - 26, 150, 20), mv.ultimate.name, smallStyle);
    }

    private bool guideOpen;

    /// <summary>K: the combat guide for the equipped weapon (every move, its input, and unlock levels).</summary>
    private void DrawCombatGuide(ThirdPersonExplorer p)
    {
        if (p == null) return;
        Moveset mv = p.Moves;
        float w = 560, h = 470, x = Screen.width * .5f - w * .5f, y = Screen.height * .5f - h * .5f;
        GUI.Box(new Rect(x, y, w, h), GUIContent.none, panelStyle);
        Shadowed(new Rect(x + 16, y + 10, w - 32, 26), "COMBAT GUIDE  ·  " + (p.Stats != null ? p.Stats.weaponName : mv.weapon) + "  ·  " + mv.style, titleStyle);
        GUI.Label(new Rect(x + 16, y + 38, w - 32, 40), mv.summary, smallStyle);
        string combo = ""; for (int i = 0; i < mv.light.Length; i++) combo += (i > 0 ? "  >  " : "") + mv.light[i].name;
        string guard = RogueliteSettings.RightMouseGuard ? "RMB / V" : "V";
        string[,] rows = {
            { "LMB", "Light combo: " + combo },
            { "R", "Heavy: " + mv.heavy.name + "   ·   hold R: " + mv.charged.name + " (charged)" },
            { "Shift+LMB", "Dash attack: " + mv.dash.name + " (also right after a dodge)" },
            { "Air+LMB", "Plunge: " + mv.plunge.name },
            { "S+LMB", "Retreating strike: " + mv.retreat.name },
            { guard, "Guard (blocks " + Mathf.RoundToInt(mv.guardReduction * 100f) + "%). Press just before a hit to parry (" + Mathf.RoundToInt(mv.parryWindow * 1000f) + " ms)" },
            { "LMB", "After a parry: " + mv.riposte.name + "   ·   after a perfect dodge: " + mv.counter.name },
            { "Ctrl", "Dodge (invulnerable). Dodge just as a blow lands for a perfect dodge" },
            { "E", "Execution on a staggered enemy (break its poise or parry it)" },
            { "Q", (mv.ability != null ? mv.ability.name + ": " + mv.ability.description + "  (" + mv.ability.cooldown + " s, level " + RogueliteMovesets.AbilityUnlockLevel + ")" : "-") },
            { "X", (mv.ultimate != null ? mv.ultimate.name + ": " + mv.ultimate.description + "  (charged by hits, parries and perfect dodges; level " + RogueliteMovesets.UltimateUnlockLevel + ")" : "-") },
            { "F", "Healing flask" },
        };
        float ry = y + 84;
        for (int i = 0; i < rows.GetLength(0); i++)
        {
            float rh = rows[i, 1].Length > 70 ? 36 : 26;
            float kw = Mathf.Max(30, keySmall.CalcSize(new GUIContent(rows[i, 0])).x + 12);
            DrawKey(new Rect(x + 16, ry + 3, kw, 20), rows[i, 0], 12);
            GUI.Label(new Rect(x + 16 + kw + 10, ry, w - kw - 50, rh), rows[i, 1], smallStyle);
            ry += rh + 2;
        }
        bool locked = !p.AbilityUnlocked || !p.UltimateUnlocked;
        GUI.Label(new Rect(x + 16, y + h - 28, w - 32, 22), (RogueliteProvingGrounds.Active ? "Proving Grounds: everything unlocked for practice.   " : locked ? "Your level: " + p.ProfileLevel + ".   " : "") + "K closes this guide.", smallStyle);
    }

    /// <summary>Top right: what this expedition has earned so far (lost on death, banked on extraction).</summary>
    private void DrawRunPanel()
    {
        var r = manager.ActiveRun;
        bool v2 = r.generatorVersion == 2;
        Rect box = new Rect(Screen.width - 258, 16, 240, v2 ? 160 : 118);
        GUI.Box(box, GUIContent.none, panelStyle);
        Shadowed(new Rect(box.x + 14, box.y + 6, 220, 24), "EXPEDITION", titleStyle);
        GUI.DrawTexture(new Rect(box.x + 14, box.y + 36, 20, 20), coinTex);
        GUI.Label(new Rect(box.x + 40, box.y + 34, 190, 24), r.temporaryGold + " unbanked gold", labelStyle);
        GUI.Label(new Rect(box.x + 14, box.y + 58, 220, 22), "XP earned: " + r.temporaryXP, labelStyle);
        GUI.Label(new Rect(box.x + 14, box.y + 80, 220, 22), "Defeated " + r.enemiesDefeated + "   ·   Chests " + r.chestsOpened, labelStyle);
        if (v2)
        {
            GUI.Label(new Rect(box.x + 14, box.y + 102, 220, 22), "Loot carried: " + r.itemsFound + "   ·   Shards +" + r.shardsEarned, labelStyle);
            GUI.Label(new Rect(box.x + 14, box.y + 124, 220, 22), "Objectives " + r.objectivesDone + "/" + r.objectivesRequired + (r.bossDefeated ? "   ·   Guardian slain" : ""), labelStyle);
        }
    }

    /// <summary>Top centre: the engaged realm guardian's name, health and phase.</summary>
    private void DrawBossBar()
    {
        RogueliteEnemy boss = RogueliteEnemy.ActiveBoss;
        if (boss == null || boss.IsResolved || !boss.isActiveAndEnabled) { bossShown = -1f; return; }
        if (bossShown < 0f) { bossShown = Time.unscaledTime; bossGhost = 1f; }
        float appear = Mathf.Clamp01((Time.unscaledTime - bossShown) / 0.6f);
        float ratio = Mathf.Clamp01((float)boss.Health / Mathf.Max(1, boss.MaxHealth));
        bossGhost = Mathf.Max(ratio, Mathf.MoveTowards(bossGhost, ratio, Time.unscaledDeltaTime * 0.35f));   // trailing damage
        float w = Mathf.Min(720, Screen.width - 560) * Mathf.SmoothStep(.6f, 1f, appear), x = Screen.width * .5f - w * .5f, y = 74;
        Color oldC = GUI.color; GUI.color = new Color(1, 1, 1, appear);
        Shadowed(new Rect(x, y - 34, w, 30), boss.displayName.ToUpperInvariant(), bossTitle);
        if (boss.BossPhase > 1) Shadowed(new Rect(x, y + 16, w, 20), boss.BossPhase == 3 ? "ENRAGED" : "PHASE II", new GUIStyle(barTextStyle) { normal = { textColor = new Color(1f, .45f, .3f) } });
        Color gold = new Color(.85f, .66f, .32f);
        Fill(new Rect(x - 4, y - 4, w + 8, 22), new Color(0, 0, 0, .85f));
        Fill(new Rect(x - 3, y - 3, w + 6, 1), gold); Fill(new Rect(x - 3, y + 16, w + 6, 1), gold);
        Fill(new Rect(x - 4, y - 6, 2, 26), gold); Fill(new Rect(x + w + 2, y - 6, 2, 26), gold);
        Fill(new Rect(x, y, w, 14), new Color(.12f, .02f, .02f));
        Fill(new Rect(x, y, w * bossGhost, 14), new Color(1f, .85f, .7f, .55f));
        float pulse = boss.BossPhase == 3 ? .15f * Mathf.Sin(Time.unscaledTime * 8f) : 0f;
        Fill(new Rect(x, y, w * ratio, 14), new Color(.78f + pulse, .16f, .08f));
        Fill(new Rect(x, y, w * ratio, 4), new Color(1f, .45f, .3f, .55f));
        foreach (float mark in new[] { .6f, .3f }) Fill(new Rect(x + w * mark - 1, y - 2, 2, 18), new Color(gold.r, gold.g, gold.b, .9f));   // phase thresholds
        // P5 poise: when it empties the guardian is staggered and can be executed
        float poise = boss.IsStaggered ? 0f : Mathf.Clamp01(boss.Poise / Mathf.Max(1f, boss.MaxPoise));
        Fill(new Rect(x, y + 20, w, 4), new Color(0, 0, 0, .7f));
        Fill(new Rect(x, y + 20, w * poise, 4), boss.IsStaggered ? new Color(1f, .85f, .3f) : new Color(.95f, .8f, .45f, .8f));
        if (boss.IsStaggered) Shadowed(new Rect(x, y + 26, w, 20), "STAGGERED  ·  [E] EXECUTE", new GUIStyle(barTextStyle) { normal = { textColor = new Color(1f, .85f, .35f) } });
        GUI.color = oldC;
    }

    /// <summary>Centre cues for timed windows: counter after a perfect dodge, riposte after a parry, guard broken.</summary>
    private void DrawCombatCue(ThirdPersonExplorer p)
    {
        if (p == null) return;
        string cue = null; Color c = Accent;
        if (p.RiposteReady) { cue = "RIPOSTE  [LMB]"; c = new Color(1f, .85f, .4f); }
        else if (p.CounterReady) { cue = "COUNTER  [LMB]"; c = new Color(.55f, .9f, 1f); }
        else if (p.IsStunned) { cue = "GUARD BROKEN"; c = new Color(1f, .45f, .3f); }
        else if (p.IsCharging) { cue = "CHARGING " + Mathf.RoundToInt(p.ChargeLevel * 100f) + "%"; c = new Color(1f, .8f, .5f); }
        if (cue == null) return;
        var st = new GUIStyle(promptStyle) { alignment = TextAnchor.MiddleCenter };
        st.normal.textColor = new Color(c.r, c.g, c.b, .75f + .25f * Mathf.Sin(Time.unscaledTime * 10f));
        Shadowed(new Rect(Screen.width * .5f - 200, Screen.height * .5f - 92, 400, 30), cue, st);
    }

    private void DrawKey(Rect r, string key, int size)
    {
        Fill(new Rect(r.x, r.y + 2, r.width, r.height), new Color(0, 0, 0, .6f));
        Fill(r, new Color(.95f, .88f, .72f));
        GUI.Label(r, key, size <= 12 ? keySmall : keyStyle);
    }

    private void DrawCrosshairAndPrompt(ThirdPersonExplorer player)
    {
        float cx = Screen.width * .5f, cy = Screen.height * .5f;
        Fill(new Rect(cx - 1, cy - 8, 2, 5), new Color(1f, 1f, 1f, .75f));
        Fill(new Rect(cx - 1, cy + 3, 2, 5), new Color(1f, 1f, 1f, .75f));
        Fill(new Rect(cx - 8, cy - 1, 5, 2), new Color(1f, 1f, 1f, .75f));
        Fill(new Rect(cx + 3, cy - 1, 5, 2), new Color(1f, 1f, 1f, .75f));
        if (player != null && !string.IsNullOrEmpty(player.InteractPrompt))
        {
            string text = player.InteractPrompt.StartsWith("[E] ") ? player.InteractPrompt.Substring(4) : player.InteractPrompt;
            float tw = promptStyle.CalcSize(new GUIContent(text)).x;
            Rect r = new Rect(cx - (tw + 70) * .5f, cy + 46, tw + 70, 40);
            GUI.Box(r, GUIContent.none, panelStyle);
            DrawKey(new Rect(r.x + 12, r.y + 9, 26, 22), "E", 15);
            Shadowed(new Rect(r.x + 50, r.y, tw + 10, r.height), text, promptStyle);
        }
    }

    /// <summary>A fresh notice is shown at the top centre for a few seconds.</summary>
    private void DrawRecentNotice()
    {
        float age = Time.unscaledTime - noticeTime;
        if (noticeTime <= 0f || age > 4.5f || string.IsNullOrEmpty(notice)) return;
        float alpha = Mathf.Clamp01(4.5f - age);
        Color old = GUI.color;
        GUI.color = new Color(1f, 1f, 1f, alpha);
        float w = Mathf.Min(680, Screen.width - 560);
        GUI.Label(new Rect(Screen.width * .5f - w * .5f, 18, w, 44), notice, noticeStyle);
        GUI.color = old;
    }

    private void DrawHurtFlash(ThirdPersonExplorer player)
    {
        if (player == null) return;
        float age = Time.time - player.LastHurtTime;
        if (age < 0f || age > .35f) return;
        float a = (1f - age / .35f) * .3f;
        Fill(new Rect(0, 0, Screen.width, Screen.height), new Color(.7f, 0f, 0f, a));
    }

    /// <summary>The menu while the cursor is free (Tab): world selection, controls, debug tools, full notice.</summary>
    private void DrawMenu(bool inRun)
    {
        GUILayout.BeginArea(new Rect(18, 92, 470, Screen.height - 240));
        scroll = GUILayout.BeginScrollView(scroll);
        GUILayout.BeginVertical(panelStyle);
        GUILayout.Label("Mouse is free. Press Tab to return to mouse-look.", smallStyle);
        GUILayout.Label("WASD move · Shift sprint · Space jump · LMB combo · R heavy (hold: charge) · " + (RogueliteSettings.RightMouseGuard ? "RMB/V guard & parry · Ctrl dodge" : "V guard & parry · Ctrl/RMB dodge") + " · Q ability · X ultimate · E interact / execute · F flask · K combat guide · I inventory · C character · Esc pause", smallStyle);
        if (!inRun && !RogueliteGameManager.UseDesignedLevels)
        {
            GUILayout.Space(6);
            for (int i = 0; i < RogueliteWorldBuilder.BiomeIds.Length; i++)
            {
                string biome = RogueliteWorldBuilder.BiomeIds[i];
                if (GUILayout.Button("Start: " + RogueliteWorldBuilder.BiomeDisplayName(biome), buttonStyle, GUILayout.Height(i == 0 ? 36 : 30)))
                    Queue(() => manager.StartNewRun(biome));
            }
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // Debug controls: compiled out of release builds. None of these exist for a normal player.
        GUILayout.Space(10);
        GUILayout.Label("DEBUG (editor / development builds only)", smallStyle);
        if (inRun)
        {
            if (GUILayout.Button("Debug: save checkpoint", buttonStyle, GUILayout.Height(26))) Queue(() => manager.Checkpoint());
            if (GUILayout.Button("Debug: advance room", buttonStyle, GUILayout.Height(26))) Queue(() => manager.AdvanceRoom());
            if (GUILayout.Button("Debug: attempt extraction (anywhere)", buttonStyle, GUILayout.Height(26))) Queue(() => manager.Extract());
            if (GUILayout.Button("Debug: simulate death", buttonStyle, GUILayout.Height(26))) Queue(() => manager.Die());
        }
        else if (manager.Profile.lostCache.present)
        {
            // Temporary. The Lost Cache becomes a physical pickup in a later expedition (decision recorded in docs/DECISIONS.md).
            if (GUILayout.Button("Debug: claim Lost Cache (" + manager.Profile.lostCache.gold + " gold)", buttonStyle, GUILayout.Height(26))) Queue(() => manager.RecoverLostCache());
        }
#endif
        GUILayout.Space(8);
        GUILayout.Label(notice, labelStyle);
        GUILayout.EndVertical();
        GUILayout.EndScrollView();
        GUILayout.EndArea();
    }
}
