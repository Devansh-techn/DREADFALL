using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Original procedural textures (albedo + normal), generated once per session at 256 px (about 0.35 MB each with mips),
/// then cached. Patterns: cut stone blocks, cobbles, planks, brushed metal, bark, moss/ground, lava, ice, snow, runes.
/// </summary>
public static class RogueliteProcTextures
{
    public const int Size = 256;
    private static readonly Dictionary<string, Texture2D> cache = new Dictionary<string, Texture2D>();

    // ------------------------------------------------------------------ noise
    private static float Hash(int x, int y, int seed)
    {
        unchecked
        {
            uint h = (uint)(x * 374761393 + y * 668265263 + seed * 982451653);
            h = (h ^ (h >> 13)) * 1274126177u;
            return ((h ^ (h >> 16)) & 0xFFFF) / 65535f;
        }
    }

    /// <summary>Tileable value noise (period p cells across the texture).</summary>
    private static float Noise(float u, float v, int period, int seed)
    {
        float x = u * period, y = v * period;
        int x0 = Mathf.FloorToInt(x), y0 = Mathf.FloorToInt(y);
        float fx = x - x0, fy = y - y0;
        fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy);
        int x1 = x0 + 1, y1 = y0 + 1;
        x0 = ((x0 % period) + period) % period; x1 = ((x1 % period) + period) % period;
        y0 = ((y0 % period) + period) % period; y1 = ((y1 % period) + period) % period;
        float a = Hash(x0, y0, seed), b = Hash(x1, y0, seed), c = Hash(x0, y1, seed), d = Hash(x1, y1, seed);
        return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
    }

    private static float Fbm(float u, float v, int basePeriod, int octaves, int seed)
    {
        float sum = 0, amp = 0.5f, norm = 0;
        int p = basePeriod;
        for (int i = 0; i < octaves; i++) { sum += Noise(u, v, p, seed + i * 31) * amp; norm += amp; amp *= 0.5f; p *= 2; }
        return sum / norm;
    }

    // ------------------------------------------------------------------ patterns (height in 0..1, plus colour)
    private delegate void Pattern(float u, float v, out float height, out Color albedo);

    private static void Bricks(float u, float v, int rows, int cols, float mortar, out float h, out float cellRand, out float edge)
    {
        float y = v * rows;
        int row = Mathf.FloorToInt(y);
        float x = u * cols + ((row & 1) == 0 ? 0f : 0.5f);
        int col = Mathf.FloorToInt(x);
        float fx = x - col, fy = y - row;
        float dx = Mathf.Min(fx, 1 - fx), dy = Mathf.Min(fy, 1 - fy) * cols / (float)rows;
        edge = Mathf.Min(dx, dy);
        cellRand = Hash(((col % cols) + cols) % cols, ((row % rows) + rows) % rows, 7);
        h = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((edge - mortar) / (mortar * 2.5f)));
    }

    private static Texture2D Make(string key, Pattern pattern, bool normal, float normalStrength)
    {
        string id = key + (normal ? "_N" : "_A");
        Texture2D cached;
        if (cache.TryGetValue(id, out cached) && cached != null) return cached;

        var heights = new float[Size * Size];
        var cols = new Color32[Size * Size];
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                float h; Color c;
                pattern((x + 0.5f) / Size, (y + 0.5f) / Size, out h, out c);
                heights[y * Size + x] = h;
                cols[y * Size + x] = c;
            }
        var alb = new Texture2D(Size, Size, TextureFormat.RGBA32, true) { name = key + "_Albedo", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
        alb.SetPixels32(cols);
        alb.Apply(true, true);
        cache[key + "_A"] = alb;

        // Normal map from the height field (tileable central differences). Packed the way Unity's Standard shader
        // reads an uncompressed RGBA normal map (UnpackNormal on non-DXT5nm platforms uses RGB).
        var nrm = new Color32[Size * Size];
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                float l = heights[y * Size + (x + Size - 1) % Size], r = heights[y * Size + (x + 1) % Size];
                float d = heights[((y + Size - 1) % Size) * Size + x], u = heights[((y + 1) % Size) * Size + x];
                Vector3 n = new Vector3((l - r) * normalStrength, (d - u) * normalStrength, 1f).normalized;
                nrm[y * Size + x] = new Color32((byte)((n.x * 0.5f + 0.5f) * 255), (byte)((n.y * 0.5f + 0.5f) * 255), (byte)((n.z * 0.5f + 0.5f) * 255), 255);
            }
        var nt = new Texture2D(Size, Size, TextureFormat.RGBA32, true, true) { name = key + "_Normal", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
        nt.SetPixels32(nrm);
        nt.Apply(true, true);
        cache[key + "_N"] = nt;
        return normal ? nt : alb;
    }

    public static Texture2D Albedo(string kind) { Pattern p; float s; Lookup(kind, out p, out s); return Make(kind, p, false, s); }
    public static Texture2D Normal(string kind) { Pattern p; float s; Lookup(kind, out p, out s); return Make(kind, p, true, s); }

    private static void Lookup(string kind, out Pattern p, out float strength)
    {
        strength = 6f;
        switch (kind)
        {
            case "stoneblocks": p = StoneBlocks; strength = 7f; break;
            case "darkbricks": p = DarkBricks; strength = 8f; break;
            case "cobbles": p = Cobbles; strength = 8f; break;
            case "flagstone": p = Flagstone; strength = 6f; break;
            case "planks": p = Planks; strength = 5f; break;
            case "metal": p = Metal; strength = 2f; break;
            case "bark": p = Bark; strength = 9f; break;
            case "moss": p = Moss; strength = 4f; break;
            case "basalt": p = Basalt; strength = 9f; break;
            case "lava": p = Lava; strength = 3f; break;
            case "ice": p = Ice; strength = 3f; break;
            case "snow": p = Snow; strength = 2f; break;
            case "marble": p = Marble; strength = 2f; break;
            case "leaves": p = Leaves; strength = 3f; break;
            case "runes": p = Runes; strength = 3f; break;
            case "cloth": p = Cloth; strength = 2f; break;
            default: p = Moss; break;
        }
    }

    // Albedo is mostly greyscale detail; tint comes from the material colour so one texture serves several biomes.
    private static void StoneBlocks(float u, float v, out float h, out Color c)
    {
        float hb, r, e; Bricks(u, v, 4, 2, 0.035f, out hb, out r, out e);
        float n = Fbm(u, v, 8, 4, 11);
        h = hb * (0.75f + 0.25f * n) - (1 - hb) * 0.1f;
        float g = Mathf.Lerp(0.42f, 0.78f, hb) * (0.78f + 0.3f * r) * (0.82f + 0.3f * n);
        c = new Color(g, g * 0.98f, g * 0.94f, 1);
    }
    private static void DarkBricks(float u, float v, out float h, out Color c)
    {
        float hb, r, e; Bricks(u, v, 8, 4, 0.05f, out hb, out r, out e);
        float n = Fbm(u, v, 16, 3, 21);
        h = hb * (0.8f + 0.2f * n);
        float g = Mathf.Lerp(0.18f, 0.62f, hb) * (0.75f + 0.35f * r) * (0.85f + 0.25f * n);
        c = new Color(g * 1.02f, g, g * 0.96f, 1);
    }
    private static void Cobbles(float u, float v, out float h, out Color c)
    {
        // Voronoi cobbles
        int cells = 6; float best = 9, second = 9; int bi = 0;
        float x = u * cells, y = v * cells;
        int cx = Mathf.FloorToInt(x), cy = Mathf.FloorToInt(y);
        for (int j = -1; j <= 1; j++)
            for (int i = -1; i <= 1; i++)
            {
                int gx = cx + i, gy = cy + j;
                int wx = ((gx % cells) + cells) % cells, wy = ((gy % cells) + cells) % cells;
                float px = gx + 0.2f + 0.6f * Hash(wx, wy, 3), py = gy + 0.2f + 0.6f * Hash(wx, wy, 5);
                float d = (px - x) * (px - x) + (py - y) * (py - y);
                if (d < best) { second = best; best = d; bi = wx * 31 + wy; } else if (d < second) second = d;
            }
        float edge = Mathf.Sqrt(second) - Mathf.Sqrt(best);
        float hb = Mathf.SmoothStep(0, 1, Mathf.Clamp01(edge / 0.18f));
        float n = Fbm(u, v, 12, 3, 41);
        h = hb * (0.7f + 0.3f * (1 - Mathf.Sqrt(best)));
        float r = Hash(bi, 1, 9);
        float g = Mathf.Lerp(0.3f, 0.75f, hb) * (0.8f + 0.25f * r) * (0.85f + 0.25f * n);
        c = new Color(g, g, g * 0.97f, 1);
    }
    private static void Flagstone(float u, float v, out float h, out Color c)
    {
        float hb, r, e; Bricks(u, v, 3, 3, 0.02f, out hb, out r, out e);
        float n = Fbm(u, v, 6, 5, 51);
        h = hb * (0.85f + 0.15f * n);
        float g = Mathf.Lerp(0.35f, 0.8f, hb) * (0.8f + 0.25f * r) * (0.85f + 0.25f * n);
        c = new Color(g, g * 0.97f, g * 0.92f, 1);
    }
    private static void Planks(float u, float v, out float h, out Color c)
    {
        int boards = 5; float y = v * boards; int b = Mathf.FloorToInt(y); float f = y - b;
        float seam = Mathf.SmoothStep(0, 1, Mathf.Clamp01(Mathf.Min(f, 1 - f) / 0.06f));
        float grain = Noise(u * 0.5f, v * 8 + Hash(b, 0, 2), 16, 61);
        float n = Fbm(u, v, 4, 3, 63);
        h = seam * (0.85f + 0.15f * grain);
        float g = (0.45f + 0.25f * grain + 0.15f * Hash(b, 1, 3)) * seam * (0.85f + 0.2f * n);
        c = new Color(g * 1.1f, g * 0.82f, g * 0.6f, 1);
    }
    private static void Metal(float u, float v, out float h, out Color c)
    {
        float brushed = Noise(u * 2, v * 0.25f, 64, 71) * 0.6f + Fbm(u, v, 8, 3, 73) * 0.4f;
        h = brushed;
        float g = 0.62f + 0.25f * brushed;
        c = new Color(g, g, g * 1.02f, 1);
    }
    private static void Bark(float u, float v, out float h, out Color c)
    {
        float ridges = Mathf.Abs(Mathf.Sin((u * 10 + Fbm(u, v, 4, 3, 81) * 2.5f) * Mathf.PI));
        float n = Fbm(u, v, 8, 4, 83);
        h = ridges * 0.7f + n * 0.3f;
        float g = 0.25f + 0.45f * h;
        c = new Color(g * 1.05f, g * 0.82f, g * 0.62f, 1);
    }
    private static void Moss(float u, float v, out float h, out Color c)
    {
        float n = Fbm(u, v, 6, 5, 91), m = Fbm(u, v, 3, 3, 93);
        h = n;
        float g = 0.55f + 0.4f * n;
        c = Color.Lerp(new Color(g * 0.8f, g, g * 0.75f), new Color(g, g * 0.95f, g * 0.85f), m);
        c.a = 1;
    }
    private static void Basalt(float u, float v, out float h, out Color c)
    {
        float hb, r, e; Bricks(u, v, 3, 2, 0.05f, out hb, out r, out e);
        float n = Fbm(u, v, 10, 5, 101);
        h = hb * (0.6f + 0.4f * n);
        float g = (0.15f + 0.35f * h) * (0.8f + 0.3f * r);
        c = new Color(g * 1.08f, g * 0.95f, g * 0.9f, 1);
    }
    private static void Lava(float u, float v, out float h, out Color c)
    {
        float n = Fbm(u, v, 4, 5, 111);
        float crust = Mathf.SmoothStep(0.42f, 0.6f, n);
        h = crust;
        Color hot = Color.Lerp(new Color(1f, 0.85f, 0.35f), new Color(1f, 0.3f, 0.05f), Mathf.Clamp01(n * 1.8f));
        c = Color.Lerp(hot, new Color(0.08f, 0.05f, 0.05f), crust);
        c.a = 1;
    }
    private static void Ice(float u, float v, out float h, out Color c)
    {
        float n = Fbm(u, v, 5, 5, 121);
        float cracks = 1 - Mathf.SmoothStep(0, 0.04f, Mathf.Abs(Noise(u, v, 6, 123) - 0.5f));
        h = n - cracks * 0.3f;
        float g = 0.75f + 0.25f * n;
        c = new Color(g * 0.85f, g * 0.95f, g, 1);
        c = Color.Lerp(c, Color.white, cracks * 0.6f);
    }
    private static void Snow(float u, float v, out float h, out Color c)
    {
        float n = Fbm(u, v, 8, 4, 131);
        h = n;
        float g = 0.88f + 0.12f * n;
        c = new Color(g * 0.96f, g * 0.98f, g, 1);
    }
    private static void Marble(float u, float v, out float h, out Color c)
    {
        float veins = Mathf.Abs(Mathf.Sin((u * 3 + v * 2 + Fbm(u, v, 4, 5, 141) * 4f) * Mathf.PI));
        h = 0.5f + 0.1f * veins;
        float g = 0.78f + 0.2f * veins;
        c = new Color(g, g * 0.97f, g * 0.93f, 1);
    }
    private static void Leaves(float u, float v, out float h, out Color c)
    {
        float n = Fbm(u, v, 10, 4, 151);
        float clumps = Mathf.SmoothStep(0.35f, 0.65f, Fbm(u, v, 5, 3, 153));
        h = clumps * n;
        float g = 0.3f + 0.6f * h;
        c = new Color(g * 0.75f, g, g * 0.6f, 1);
    }
    private static void Runes(float u, float v, out float h, out Color c)
    {
        // Engraved angular glyph strokes on a stone band.
        int gx = Mathf.FloorToInt(u * 8), gy = Mathf.FloorToInt(v * 2);
        float fx = u * 8 - gx, fy = v * 2 - gy;
        float glyph = 0;
        for (int s = 0; s < 3; s++)
        {
            float a = Hash(gx, gy, 160 + s), b = Hash(gx, gy, 170 + s);
            float d = Mathf.Abs((fx - 0.5f) * Mathf.Cos(a * 6.28f) + (fy - 0.5f) * Mathf.Sin(a * 6.28f) - (b - 0.5f) * 0.5f);
            if (Mathf.Abs(fx - 0.5f) < 0.32f && Mathf.Abs(fy - 0.5f) < 0.36f) glyph = Mathf.Max(glyph, 1 - Mathf.SmoothStep(0.02f, 0.05f, d));
        }
        h = 1 - glyph * 0.6f;
        c = Color.Lerp(new Color(0.12f, 0.12f, 0.12f), Color.white, glyph);
        c.a = 1;
    }
    private static void Cloth(float u, float v, out float h, out Color c)
    {
        float weave = (Mathf.Sin(u * Size * 0.8f) * Mathf.Sin(v * Size * 0.8f)) * 0.5f + 0.5f;
        float n = Fbm(u, v, 6, 3, 181);
        h = weave * 0.3f + n * 0.2f;
        float g = 0.7f + 0.2f * weave * n + 0.1f * n;
        c = new Color(g, g, g, 1);
    }

    /// <summary>Soft round sprite for particles (white, alpha falloff).</summary>
    public static Texture2D SoftDot()
    {
        Texture2D t;
        if (cache.TryGetValue("softdot", out t) && t != null) return t;
        const int s = 64;
        t = new Texture2D(s, s, TextureFormat.RGBA32, true) { name = "SoftDot", wrapMode = TextureWrapMode.Clamp };
        var px = new Color32[s * s];
        for (int y = 0; y < s; y++)
            for (int x = 0; x < s; x++)
            {
                float dx = (x + 0.5f) / s * 2 - 1, dy = (y + 0.5f) / s * 2 - 1;
                float a = Mathf.Clamp01(1 - Mathf.Sqrt(dx * dx + dy * dy));
                a = a * a * (3 - 2 * a);
                px[y * s + x] = new Color32(255, 255, 255, (byte)(a * 255));
            }
        t.SetPixels32(px); t.Apply(true, true);
        cache["softdot"] = t;
        return t;
    }

    /// <summary>P5: thin soft ring (shockwaves, slam dust rings), white with alpha.</summary>
    public static Texture2D Ring()
    {
        Texture2D t;
        if (cache.TryGetValue("ring", out t) && t != null) return t;
        const int s = 128;
        t = new Texture2D(s, s, TextureFormat.RGBA32, true) { name = "Ring", wrapMode = TextureWrapMode.Clamp };
        var px = new Color32[s * s];
        for (int y = 0; y < s; y++)
            for (int x = 0; x < s; x++)
            {
                float dx = (x + 0.5f) / s * 2 - 1, dy = (y + 0.5f) / s * 2 - 1;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01(1f - Mathf.Abs(r - 0.86f) / 0.12f);
                a = a * a * (3 - 2 * a) + Mathf.Clamp01(1f - r) * 0.12f;
                px[y * s + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(a) * 255));
            }
        t.SetPixels32(px); t.Apply(true, true);
        cache["ring"] = t;
        return t;
    }

    /// <summary>Foliage card: leaf/grass silhouette with alpha (alpha-tested).</summary>
    public static Texture2D FoliageCard(bool grass)
    {
        string key = grass ? "grasscard" : "leafcard";
        Texture2D t;
        if (cache.TryGetValue(key, out t) && t != null) return t;
        const int s = 128;
        t = new Texture2D(s, s, TextureFormat.RGBA32, true) { name = key, wrapMode = TextureWrapMode.Clamp };
        var px = new Color32[s * s];
        for (int y = 0; y < s; y++)
            for (int x = 0; x < s; x++)
            {
                float u = (x + 0.5f) / s, v = (y + 0.5f) / s;
                float a = 0;
                int blades = grass ? 9 : 6;
                for (int b = 0; b < blades; b++)
                {
                    float bx = 0.1f + 0.8f * Hash(b, 1, grass ? 201 : 211);
                    float lean = (Hash(b, 2, 203) - 0.5f) * 0.5f;
                    float height = grass ? 0.55f + 0.45f * Hash(b, 3, 205) : 0.6f + 0.4f * Hash(b, 3, 207);
                    float cx = bx + lean * v;
                    float width = grass ? 0.045f * (1 - v / height) : 0.16f * Mathf.Sin(Mathf.Clamp01(v / height) * Mathf.PI);
                    if (v < height && Mathf.Abs(u - cx) < width) a = 1;
                }
                float shade = 0.55f + 0.45f * v;
                px[y * s + x] = new Color32((byte)(shade * 200), (byte)(shade * 255), (byte)(shade * 150), (byte)(a * 255));
            }
        t.SetPixels32(px); t.Apply(true, true);
        cache[key] = t;
        return t;
    }
}
