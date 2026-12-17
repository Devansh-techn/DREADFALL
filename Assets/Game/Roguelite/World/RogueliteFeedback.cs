using UnityEngine;

/// <summary>
/// Presentation-only helpers for the 3D roguelite: floating text, tinting through MaterialPropertyBlocks (no material leaks),
/// billboards, spinning props and the extraction beacon. Nothing here reads or writes save data or grants rewards.
/// Every object it creates is parented under the current RogueliteWorldRoot, so a world rebuild removes it.
/// </summary>
public static class RogueliteFeedback
{
    private static Font font;
    private static bool fontLookedUp;
    private static MaterialPropertyBlock block;

    /// <summary>Unity's built-in runtime font. Unity 2022.2+ names it LegacyRuntime.ttf; older versions used Arial.ttf.</summary>
    public static Font BuiltinFont
    {
        get
        {
            if (fontLookedUp) return font;
            fontLookedUp = true;
            string[] names = { "LegacyRuntime.ttf", "Arial.ttf" };
            for (int i = 0; i < names.Length && font == null; i++)
            {
                try { font = Resources.GetBuiltinResource<Font>(names[i]); }
                catch (System.Exception) { font = null; }
            }
            if (font == null) Debug.LogWarning("[Roguelite] No built-in font found; world-space labels are hidden.");
            return font;
        }
    }

    public static Transform WorldRoot()
    {
        RogueliteWorldRoot r = Object.FindObjectOfType<RogueliteWorldRoot>();
        return r != null ? r.transform : null;
    }

    /// <summary>A world-space text label. Returns null when no font is available.</summary>
    public static TextMesh CreateLabel(string text, Vector3 position, Color color, float characterSize, Transform parent, bool billboard)
    {
        Font f = BuiltinFont;
        if (f == null) return null;
        GameObject go = new GameObject("Label");
        if (parent != null) go.transform.SetParent(parent, false);
        go.transform.position = position;
        TextMesh tm = go.AddComponent<TextMesh>();
        tm.font = f;
        tm.text = text;
        tm.fontSize = 64;
        tm.characterSize = characterSize;
        tm.anchor = TextAnchor.MiddleCenter;
        tm.alignment = TextAlignment.Center;
        tm.color = color;
        go.GetComponent<MeshRenderer>().sharedMaterial = f.material;
        if (billboard) go.AddComponent<RogueliteBillboard>();
        return tm;
    }

    /// <summary>Rising, fading text (damage numbers, reward notices). Self-destroys.</summary>
    /// <summary>Hit-stop: freezes game time for a few milliseconds on a solid hit (skipped while paused or in tests).</summary>
    public static void HitStop(float seconds)
    {
        if (!Application.isPlaying || Time.timeScale == 0f || seconds <= 0f) return;
        RogueliteHitStop.Request(seconds);
    }

    public static void Popup(Vector3 position, string text, Color color, float characterSize = 0.05f)
    {
        if (Application.isPlaying && !RogueliteSettings.ShowDamageNumbers && text.Length > 0 && char.IsDigit(text[0])) return;
        TextMesh tm = CreateLabel(text, position, color, characterSize, WorldRoot(), true);
        if (tm != null) tm.gameObject.AddComponent<RogueliteFloatingText>();
    }

    /// <summary>Tints every renderer under go (null restores the materials' own colours).</summary>
    public static void Tint(GameObject go, Color? color)
    {
        if (go == null) return;
        if (block == null) block = new MaterialPropertyBlock();
        Renderer[] renderers = go.GetComponentsInChildren<Renderer>();
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer r = renderers[i];
            if (r is MeshRenderer && r.GetComponent<TextMesh>() != null) continue;   // never tint labels
            if (r.gameObject.name.StartsWith("HealthBar")) continue;                  // the bar keeps its own colours
            if (color.HasValue)
            {
                block.Clear();
                block.SetColor("_Color", color.Value);
                r.SetPropertyBlock(block);
            }
            else
            {
                r.SetPropertyBlock(null);
            }
        }
    }
}

/// <summary>Rises and fades, then destroys itself.</summary>
public class RogueliteFloatingText : MonoBehaviour
{
    public float lifetime = 0.9f;
    public float riseSpeed = 1.4f;
    private float age;
    private TextMesh text;
    private Color start;

    private void Awake()
    {
        text = GetComponent<TextMesh>();
        if (text != null) start = text.color;
    }

    private void Update()
    {
        age += Time.deltaTime;
        transform.position += Vector3.up * riseSpeed * Time.deltaTime;
        if (text != null)
        {
            Color c = start;
            c.a = Mathf.Clamp01(1f - age / lifetime);
            text.color = c;
        }
        if (age >= lifetime) Destroy(gameObject);
    }
}

/// <summary>Keeps a world-space label or bar facing the camera.</summary>
public class RogueliteBillboard : MonoBehaviour
{
    private void LateUpdate()
    {
        Camera cam = Camera.main;
        if (cam == null) return;
        Vector3 away = transform.position - cam.transform.position;
        if (away.sqrMagnitude > 0.0001f) transform.rotation = Quaternion.LookRotation(away, Vector3.up);
    }
}

/// <summary>Slow spin and bob for decorative crystals.</summary>
public class RogueliteSpin : MonoBehaviour
{
    public float degreesPerSecond = 40f;
    public float bobHeight = 0.15f;
    public float bobSpeed = 1.6f;
    private Vector3 basePosition;

    private void Start() { basePosition = transform.localPosition; }

    private void Update()
    {
        transform.Rotate(0f, degreesPerSecond * Time.deltaTime, 0f, Space.World);
        transform.localPosition = basePosition + Vector3.up * Mathf.Sin(Time.time * bobSpeed) * bobHeight;
    }
}

/// <summary>Shows whether extraction is open: dim red while locked, the biome glow when open. Display only.</summary>
public class RogueliteBeacon : MonoBehaviour
{
    public Renderer[] glowRenderers;
    public Light beaconLight;
    public Color openColor = Color.white;
    public Color lockedColor = new Color(0.45f, 0.08f, 0.06f);
    private MaterialPropertyBlock block;
    private int lastState = -1;

    private void Update()
    {
        RogueliteGameManager manager = RogueliteGameManager.Instance;
        bool open = manager != null && manager.InRun && manager.ActiveRun.extractionUnlocked;
        int state = open ? 1 : 0;
        if (state == lastState) return;
        lastState = state;
        Color c = open ? openColor : lockedColor;
        if (block == null) block = new MaterialPropertyBlock();
        if (glowRenderers != null)
        {
            for (int i = 0; i < glowRenderers.Length; i++)
            {
                if (glowRenderers[i] == null) continue;
                block.Clear();
                block.SetColor("_Color", c);
                block.SetColor("_EmissionColor", c * (open ? 1.6f : 0.5f));
                glowRenderers[i].SetPropertyBlock(block);
            }
        }
        if (beaconLight != null)
        {
            beaconLight.color = c;
            beaconLight.intensity = open ? 2.2f : 0.6f;
        }
    }
}

/// <summary>
/// Restores Time.timeScale after a hit-stop, in unscaled time. P5: also owns short slow-motion moments (perfect dodge,
/// execution) so the two never fight: hit-stop wins while it lasts, then slow motion resumes, then the base scale returns.
/// A paused game (timeScale 0, set by the menus) is never touched.
/// </summary>
public class RogueliteHitStop : MonoBehaviour
{
    private static RogueliteHitStop instance;
    private float until;
    private float savedScale = 1f;
    private bool active;
    private float slowUntil, slowScale = 1f;
    private bool slowActive;

    private static void EnsureInstance()
    {
        if (instance != null) return;
        var go = new GameObject("__HitStop");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<RogueliteHitStop>();
    }

    public static void Request(float seconds)
    {
        EnsureInstance();
        if (!instance.active && !instance.slowActive) instance.savedScale = Time.timeScale;
        instance.active = true;
        instance.until = Mathf.Max(instance.until, Time.unscaledTime + seconds);
        Time.timeScale = Mathf.Min(Time.timeScale, 0.05f);
    }

    /// <summary>Slow motion at 'scale' for 'realSeconds' of real time (perfect dodge, execution).</summary>
    public static void SlowMotion(float scale, float realSeconds)
    {
        if (!Application.isPlaying || Time.timeScale == 0f) return;
        EnsureInstance();
        if (!instance.active && !instance.slowActive) instance.savedScale = Time.timeScale;
        instance.slowActive = true;
        instance.slowScale = Mathf.Clamp(scale, 0.05f, 1f);
        instance.slowUntil = Mathf.Max(instance.slowUntil, Time.unscaledTime + realSeconds);
        if (!instance.active) Time.timeScale = instance.slowScale;
    }

    public static bool SlowMotionActive { get { return instance != null && instance.slowActive; } }

    private void Update()
    {
        if (Time.timeScale == 0f) return;   // paused by a menu: leave it alone
        float now = Time.unscaledTime;
        if (active && now >= until)
        {
            active = false;
            Time.timeScale = slowActive && now < slowUntil ? slowScale : (savedScale <= 0f ? 1f : savedScale);
        }
        if (slowActive && now >= slowUntil)
        {
            slowActive = false;
            if (!active) Time.timeScale = savedScale <= 0f ? 1f : savedScale;
        }
    }
}
