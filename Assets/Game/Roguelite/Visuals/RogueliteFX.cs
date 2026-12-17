using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Lightweight CPU particle emitter (the project does not include Unity's particle module, and adding packages is not allowed).
/// All particles of one emitter are rebuilt into a single camera-facing quad mesh each frame: one draw call per emitter.
/// Used for embers, snow, fireflies, mist, sparks and death bursts. Purely visual.
/// </summary>
public class RogueliteParticles : MonoBehaviour
{
    public enum Shape { Point, Box, Sphere }
    public Shape shape = Shape.Box;
    public Vector3 boxSize = Vector3.one;
    public float rate = 20f;                 // particles per second (0 = bursts only)
    public int maxParticles = 200;
    public Vector2 lifetime = new Vector2(1f, 2f);
    public Vector2 size = new Vector2(0.05f, 0.15f);
    public Vector3 velocity = Vector3.up;
    public Vector3 velocityRandom = new Vector3(0.3f, 0.3f, 0.3f);
    public Vector3 gravity = Vector3.zero;
    public float drag = 0f;
    public Gradient color;
    public bool additive = true;
    public bool worldSpace = true;
    public bool destroyWhenDone = false;
    public float swirl = 0f;                 // sideways wobble amplitude (snow, fireflies)

    private Vector3[] pos, vel; private float[] age, life, siz, seed;
    private int count;
    private float accumulator;
    private Mesh mesh;
    private Vector3[] verts; private Color32[] cols; private Vector2[] uvs; private int[] tris;
    private MeshRenderer mr;
    private int burstPending;

    public static RogueliteParticles Create(Transform parent, string name, Vector3 localPos, bool additive, int max)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        var p = go.AddComponent<RogueliteParticles>();
        p.additive = additive;
        p.maxParticles = max;
        return p;
    }

    public static Gradient Fade(Color c, float startAlpha = 1f)
    {
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(c, 0f), new GradientColorKey(c, 1f) },
                  new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(startAlpha, 0.15f), new GradientAlphaKey(startAlpha * 0.6f, 0.6f), new GradientAlphaKey(0f, 1f) });
        return g;
    }

    public static Gradient Fade(Color a, Color b)
    {
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(a, 0f), new GradientColorKey(b, 1f) },
                  new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.8f, 0.5f), new GradientAlphaKey(0f, 1f) });
        return g;
    }

    public void Burst(int n) { burstPending += n; }

    private void Awake()
    {
        mesh = new Mesh { name = "Particles" };
        mesh.MarkDynamic();
        gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
        mr = gameObject.AddComponent<MeshRenderer>();
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
    }

    private void Start()
    {
        mr.sharedMaterial = additive ? RogueliteLook.ParticleAdditive : RogueliteLook.ParticleAlphaBlend;
        Allocate();
    }

    private void Allocate()
    {
        int n = Mathf.Max(1, maxParticles);
        pos = new Vector3[n]; vel = new Vector3[n]; age = new float[n]; life = new float[n]; siz = new float[n]; seed = new float[n];
        verts = new Vector3[n * 4]; cols = new Color32[n * 4]; uvs = new Vector2[n * 4]; tris = new int[n * 6];
        for (int i = 0; i < n; i++)
        {
            uvs[i * 4] = new Vector2(0, 0); uvs[i * 4 + 1] = new Vector2(1, 0); uvs[i * 4 + 2] = new Vector2(1, 1); uvs[i * 4 + 3] = new Vector2(0, 1);
            tris[i * 6] = i * 4; tris[i * 6 + 1] = i * 4 + 1; tris[i * 6 + 2] = i * 4 + 2;
            tris[i * 6 + 3] = i * 4; tris[i * 6 + 4] = i * 4 + 2; tris[i * 6 + 5] = i * 4 + 3;
        }
        mesh.vertices = verts; mesh.colors32 = cols; mesh.uv = uvs; mesh.triangles = tris;
    }

    private void Spawn()
    {
        if (pos == null || count >= pos.Length) return;
        Vector3 p = Vector3.zero;
        if (shape == Shape.Box) p = new Vector3((Random.value - .5f) * boxSize.x, (Random.value - .5f) * boxSize.y, (Random.value - .5f) * boxSize.z);
        else if (shape == Shape.Sphere) p = Random.insideUnitSphere * boxSize.x;
        pos[count] = worldSpace ? transform.TransformPoint(p) : p;
        Vector3 v = velocity + Vector3.Scale(Random.insideUnitSphere, velocityRandom);
        vel[count] = worldSpace ? transform.TransformDirection(v) : v;
        age[count] = 0; life[count] = Random.Range(lifetime.x, lifetime.y); siz[count] = Random.Range(size.x, size.y); seed[count] = Random.value * 100f;
        count++;
    }

    private void LateUpdate()
    {
        if (pos == null) return;
        float dt = Time.deltaTime;
        if (rate > 0f) { accumulator += rate * dt; while (accumulator >= 1f) { accumulator -= 1f; Spawn(); } }
        while (burstPending > 0) { burstPending--; Spawn(); }
        for (int i = 0; i < count; i++)
        {
            age[i] += dt;
            if (age[i] >= life[i])
            {
                count--;
                pos[i] = pos[count]; vel[i] = vel[count]; age[i] = age[count]; life[i] = life[count]; siz[i] = siz[count]; seed[i] = seed[count];
                i--;
                continue;
            }
            vel[i] += gravity * dt;
            if (drag > 0f) vel[i] *= Mathf.Max(0f, 1f - drag * dt);
            pos[i] += vel[i] * dt;
            if (swirl > 0f) pos[i] += new Vector3(Mathf.Sin(Time.time * 1.3f + seed[i]), 0, Mathf.Cos(Time.time * 1.1f + seed[i] * 1.7f)) * swirl * dt;
        }
        Camera cam = Camera.main;
        if (cam == null) return;
        Vector3 right = cam.transform.right, up = cam.transform.up;
        Matrix4x4 toLocal = transform.worldToLocalMatrix;
        for (int i = 0; i < pos.Length; i++)
        {
            int k = i * 4;
            if (i >= count) { verts[k] = verts[k + 1] = verts[k + 2] = verts[k + 3] = Vector3.zero; continue; }
            float t = age[i] / life[i];
            Color c = color != null ? color.Evaluate(t) : Color.white;
            Vector3 centre = worldSpace ? pos[i] : transform.TransformPoint(pos[i]);
            float s = siz[i];
            Vector3 r = right * s, u = up * s;
            verts[k] = toLocal.MultiplyPoint3x4(centre - r - u); verts[k + 1] = toLocal.MultiplyPoint3x4(centre + r - u);
            verts[k + 2] = toLocal.MultiplyPoint3x4(centre + r + u); verts[k + 3] = toLocal.MultiplyPoint3x4(centre - r + u);
            Color32 c32 = c;
            cols[k] = cols[k + 1] = cols[k + 2] = cols[k + 3] = c32;
        }
        mesh.vertices = verts;
        mesh.colors32 = cols;
        mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 500f);
        if (destroyWhenDone && rate <= 0f && count == 0 && burstPending == 0 && Time.timeSinceLevelLoad > 0.1f) Destroy(gameObject);
    }

    private void OnDestroy() { if (mesh != null) Destroy(mesh); }

    /// <summary>One-shot burst at a world position (impacts, deaths, chest opening). Self-destroys.</summary>
    public static void BurstAt(Vector3 worldPos, Color c, int n, float speed, float sizeMin, float sizeMax, float gravityY, bool additive = true)
    {
        Transform root = RogueliteFeedback.WorldRoot();
        var p = Create(root, "FX_Burst", Vector3.zero, additive, n);
        p.transform.position = worldPos;
        p.shape = Shape.Sphere; p.boxSize = Vector3.one * 0.15f;
        p.rate = 0f; p.lifetime = new Vector2(0.35f, 0.8f); p.size = new Vector2(sizeMin, sizeMax);
        p.velocity = Vector3.up * speed * 0.3f; p.velocityRandom = Vector3.one * speed; p.gravity = new Vector3(0, gravityY, 0); p.drag = 2f;
        p.color = Fade(c, Color.Lerp(c, Color.black, 0.6f));
        p.destroyWhenDone = true;
        p.Burst(n);
    }
}

/// <summary>Scrolls a material's texture (lava, water, waterfalls, mist). Uses the shared material: one script per material is enough.</summary>
public class RogueliteScroll : MonoBehaviour
{
    public Material target;
    public Vector2 speed = new Vector2(0f, -0.3f);
    private void Update()
    {
        if (target == null) return;
        target.mainTextureOffset += speed * Time.deltaTime;
        if (target.HasProperty("_BumpMap")) target.SetTextureOffset("_BumpMap", target.mainTextureOffset);
    }
}

/// <summary>Flickering light for torches and braziers.</summary>
public class RogueliteFlicker : MonoBehaviour
{
    public float baseIntensity = 1.5f, amount = 0.35f, speed = 9f;
    private Light l; private float seed;
    private void Start() { l = GetComponent<Light>(); seed = Random.value * 10f; }
    private void Update()
    {
        if (l == null) return;
        float n = Mathf.PerlinNoise(Time.time * speed, seed);
        l.intensity = baseIntensity * (1f - amount + amount * 2f * n);
    }
}

/// <summary>Sky dome around the camera (unlit gradient). Follows the camera position so it is always at infinity.</summary>
public class RogueliteSkyDome : MonoBehaviour
{
    private static Mesh sphere;
    private Material mat;

    public static RogueliteSkyDome Create(Transform parent, RogueliteLook look)
    {
        Shader s = Shader.Find("Roguelite/Sky");
        if (s == null) return null;
        var go = new GameObject("SkyDome");
        go.transform.SetParent(parent, false);
        if (sphere == null) sphere = BuildSphere();
        go.AddComponent<MeshFilter>().sharedMesh = sphere;
        var r = go.AddComponent<MeshRenderer>();
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        var dome = go.AddComponent<RogueliteSkyDome>();
        dome.mat = new Material(s) { name = "Sky_" + look.biome };
        dome.mat.SetColor("_Zenith", look.skyZenith);
        dome.mat.SetColor("_Horizon", look.skyHorizon);
        dome.mat.SetColor("_Ground", look.skyGround);
        dome.mat.SetColor("_SunColor", look.sunColor * 0.6f);
        Vector3 sunDir = Quaternion.Euler(look.sunEuler) * Vector3.back;
        dome.mat.SetVector("_SunDir", new Vector4(sunDir.x, sunDir.y, sunDir.z, 0));
        r.sharedMaterial = dome.mat;
        go.transform.localScale = Vector3.one * 400f;
        return dome;
    }

    private static Mesh BuildSphere()
    {
        var m = new Mesh { name = "SkySphere" };
        int rings = 16, sides = 32;
        var v = new List<Vector3>(); var t = new List<int>();
        for (int i = 0; i <= rings; i++)
        {
            float a = -Mathf.PI * 0.5f + Mathf.PI * i / rings;
            for (int j = 0; j <= sides; j++)
            {
                float b = 2 * Mathf.PI * j / sides;
                v.Add(new Vector3(Mathf.Cos(a) * Mathf.Cos(b), Mathf.Sin(a), Mathf.Cos(a) * Mathf.Sin(b)));
            }
        }
        for (int i = 0; i < rings; i++)
            for (int j = 0; j < sides; j++)
            {
                int a = i * (sides + 1) + j, b = a + sides + 1;
                t.Add(a); t.Add(b); t.Add(a + 1); t.Add(a + 1); t.Add(b); t.Add(b + 1);
            }
        m.SetVertices(v); m.SetTriangles(t, 0); m.RecalculateBounds();
        m.bounds = new Bounds(Vector3.zero, Vector3.one * 2f);
        return m;
    }

    private void LateUpdate()
    {
        Camera cam = Camera.main;
        if (cam != null) transform.position = cam.transform.position;
    }

    private void OnDestroy() { if (mat != null) Destroy(mat); }
}

/// <summary>
/// Camera image effect for the Built-in Render Pipeline: bloom + tone curve + grading + vignette (shader: Hidden/Roguelite/PostFX).
/// If the shader is missing or unsupported it disables itself and the frame renders unchanged.
/// Settings are pushed by RogueliteWorldBuilder from the current biome look.
/// </summary>
[RequireComponent(typeof(Camera))]
public class RoguelitePostFX : MonoBehaviour
{
    public float threshold = 0.75f, knee = 0.4f, intensity = 0.8f, exposure = 1f, contrast = 1.08f, saturation = 1.1f, vignette = 0.45f;
    public Color tint = Color.white, lift = Color.black;
    private Material mat;
    private const int Iterations = 5;
    private readonly RenderTexture[] chain = new RenderTexture[Iterations];

    public void Apply(RogueliteLook look)
    {
        // Gamma colour space: keep the threshold near 1 so only emissive / HDR highlights bloom, not lit surfaces.
        threshold = Mathf.Max(0.98f, look.bloomThreshold + 0.3f); intensity = look.bloom; exposure = look.exposure; contrast = look.contrast;
        saturation = look.saturation; vignette = look.vignette; tint = look.gradeTint; lift = look.gradeLift;
    }

    private void OnEnable()
    {
        Shader s = Shader.Find("Hidden/Roguelite/PostFX");
        if (s == null || !s.isSupported) { Debug.LogWarning("[Roguelite] PostFX shader unavailable; image effects disabled."); enabled = false; return; }
        mat = new Material(s) { hideFlags = HideFlags.HideAndDontSave };
    }

    private void OnDisable() { if (mat != null) DestroyImmediate(mat); mat = null; }

    private void OnRenderImage(RenderTexture src, RenderTexture dst)
    {
        if (mat == null) { Graphics.Blit(src, dst); return; }
        mat.SetFloat("_Threshold", threshold); mat.SetFloat("_Knee", knee); mat.SetFloat("_BloomIntensity", intensity);
        mat.SetFloat("_Exposure", exposure); mat.SetFloat("_Contrast", contrast); mat.SetFloat("_Saturation", saturation);
        mat.SetFloat("_Vignette", vignette); mat.SetColor("_Tint", tint); mat.SetColor("_Lift", lift);

        int w = src.width / 2, h = src.height / 2;
        RenderTextureFormat fmt = src.format;
        RenderTexture current = RenderTexture.GetTemporary(w, h, 0, fmt);
        Graphics.Blit(src, current, mat, 0);
        int steps = 0;
        for (int i = 0; i < Iterations; i++)
        {
            w /= 2; h /= 2;
            if (w < 2 || h < 2) break;
            chain[i] = current;
            current = RenderTexture.GetTemporary(w, h, 0, fmt);
            Graphics.Blit(chain[i], current, mat, 1);
            steps++;
        }
        for (int i = steps - 1; i >= 0; i--)
        {
            Graphics.Blit(current, chain[i], mat, 2);   // additive upsample
            RenderTexture.ReleaseTemporary(current);
            current = chain[i];
            chain[i] = null;
        }
        // The additive upsample sums every level; normalise so intensity means "average bloom".
        mat.SetFloat("_BloomIntensity", intensity / (steps + 1));
        mat.SetTexture("_BloomTex", current);
        Graphics.Blit(src, dst, mat, 3);
        RenderTexture.ReleaseTemporary(current);
    }
}

/// <summary>P4 combat and game-feel effects (presentation only).</summary>
public static class RogueliteFX
{
    private static Mesh quad;
    private static Mesh Quad()
    {
        if (quad != null) return quad;
        quad = new Mesh { name = "FX_Quad" };
        quad.vertices = new[] { new Vector3(-.5f, -.5f, 0), new Vector3(.5f, -.5f, 0), new Vector3(.5f, .5f, 0), new Vector3(-.5f, .5f, 0) };
        quad.uv = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up };
        quad.triangles = new[] { 0, 2, 1, 0, 3, 2 };
        quad.colors = new[] { Color.white, Color.white, Color.white, Color.white };
        quad.RecalculateBounds();
        return quad;
    }

    private static Material ghost;
    private static Material GhostMaterial { get { if (ghost == null) { ghost = RogueliteLook.Particle(true, Color.white); ghost.mainTexture = Texture2D.whiteTexture; ghost.name = "FX_Ghost"; } return ghost; } }

    /// <summary>Weapon trail on a blade tip: tapered, additive, short-lived (emitting is switched by the hero driver).</summary>
    public static TrailRenderer WeaponTrail(GameObject tip, Color color, float worldScale)
    {
        var trail = tip.AddComponent<TrailRenderer>();
        trail.time = 0.14f;
        trail.minVertexDistance = 0.02f;
        trail.widthCurve = new AnimationCurve(new Keyframe(0, 1f), new Keyframe(0.6f, 0.35f), new Keyframe(1, 0f));
        trail.widthMultiplier = 0.45f;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(color, 0.25f), new GradientColorKey(color * .6f, 1) },
                  new[] { new GradientAlphaKey(0.85f, 0), new GradientAlphaKey(0.45f, 0.4f), new GradientAlphaKey(0f, 1) });
        trail.colorGradient = g;
        trail.sharedMaterial = RogueliteLook.ParticleAdditive;
        trail.emitting = false;
        trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        trail.receiveShadows = false;
        return trail;
    }

    /// <summary>Impact flash: a bright billboard star that pops and fades in ~0.12 s, plus sparks.</summary>
    public static void HitSpark(Vector3 pos, Color color, float size)
    {
        if (!Application.isPlaying) return;
        Transform root = RogueliteFeedback.WorldRoot();
        var go = new GameObject("FX_HitFlash");
        go.transform.SetParent(root, false);
        go.transform.position = pos;
        go.AddComponent<MeshFilter>().sharedMesh = Quad();
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = RogueliteLook.ParticleAdditive;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        var f = go.AddComponent<RogueliteFlash>();
        f.color = color; f.size = size;
        RogueliteParticles.BurstAt(pos, Color.Lerp(color, Color.white, .4f), 12, 6f, .02f, .05f, -12f);
    }

    /// <summary>Dodge: a fading after-image of the hero's current pose and a dust puff.</summary>
    public static void DodgeGhost(SkinnedMeshRenderer body, Vector3 feet)
    {
        RogueliteParticles.BurstAt(feet + Vector3.up * 0.15f, new Color(.75f, .72f, .7f, .45f), 14, 2.2f, .07f, .18f, -1f, false);
        if (body == null || !Application.isPlaying) return;
        var baked = new Mesh { name = "FX_Ghost" };
        body.BakeMesh(baked);
        var white = new Color[baked.vertexCount];
        for (int i = 0; i < white.Length; i++) white[i] = Color.white;
        baked.colors = white;
        var go = new GameObject("FX_DodgeGhost");
        go.transform.SetParent(RogueliteFeedback.WorldRoot(), false);
        go.transform.SetPositionAndRotation(body.transform.position, body.transform.rotation);
        go.transform.localScale = Vector3.one;   // BakeMesh already includes the renderer's scale
        go.AddComponent<MeshFilter>().sharedMesh = baked;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = GhostMaterial;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        var f = go.AddComponent<RogueliteFlash>();
        f.color = new Color(.45f, .65f, 1f, .35f); f.size = -1f; f.life = 0.28f; f.ownedMesh = baked;
    }

    /// <summary>Boss phase change: shockwave ring of particles and a light pulse.</summary>
    public static void BossPhaseBurst(Vector3 pos, RogueliteLook look)
    {
        Color c = look != null ? look.glowColor : new Color(1f, .5f, .2f);
        for (int i = 0; i < 3; i++) RogueliteParticles.BurstAt(pos + Vector3.up * (0.4f + i), c, 30, 7f + i * 2f, .06f, .18f, -2f);
        LightPulse(pos + Vector3.up * 2.5f, c, 6f, 14f, 0.6f);
        RogueliteFollowCamera.Shake(0.6f, 0.4f);
    }

    /// <summary>Enemy death: soul wisp burst and a short light; bosses get a much larger, slower release.</summary>
    public static void DeathEffect(Vector3 pos, Color c, bool boss)
    {
        RogueliteParticles.BurstAt(pos + Vector3.up * (boss ? 2.5f : 1.1f), c, boss ? 120 : 34, boss ? 9f : 3.8f, .04f, boss ? .22f : .12f, boss ? -1f : -5f);
        if (boss)
        {
            RogueliteParticles.BurstAt(pos + Vector3.up * .3f, new Color(.8f, .75f, .7f, .7f), 60, 8f, .1f, .3f, -3f, false);
            LightPulse(pos + Vector3.up * 3f, c, 9f, 22f, 1.4f);
            RogueliteFollowCamera.Shake(0.9f, 0.5f);
        }
        else LightPulse(pos + Vector3.up * 1.2f, c, 2.5f, 6f, 0.35f);
    }

    public static void LightPulse(Vector3 pos, Color c, float intensity, float range, float life)
    {
        if (!Application.isPlaying) return;
        var go = new GameObject("FX_LightPulse");
        go.transform.SetParent(RogueliteFeedback.WorldRoot(), false);
        go.transform.position = pos;
        var l = go.AddComponent<Light>();
        l.type = LightType.Point; l.color = c; l.range = range; l.intensity = intensity; l.shadows = LightShadows.None;
        go.AddComponent<RogueliteLightPulse>().life = life;
    }
}

/// <summary>Billboard flash (size > 0) or fading ghost mesh (size < 0).</summary>
public class RogueliteFlash : MonoBehaviour
{
    public Color color = Color.white;
    public float size = 1f, life = 0.12f;
    public Mesh ownedMesh;
    private float age;
    private MaterialPropertyBlock block;
    private MeshRenderer mr;
    private void Start() { mr = GetComponent<MeshRenderer>(); block = new MaterialPropertyBlock(); Apply(0f); }
    private void LateUpdate()
    {
        age += Time.unscaledDeltaTime;
        float t = age / life;
        if (t >= 1f) { Destroy(gameObject); return; }
        Apply(t);
    }
    private void Apply(float t)
    {
        if (size > 0f)
        {
            var cam = Camera.main;
            if (cam != null) transform.rotation = Quaternion.LookRotation(transform.position - cam.transform.position) * Quaternion.Euler(0, 0, age * 900f);
            transform.localScale = Vector3.one * size * Mathf.Lerp(0.6f, 1.4f, Mathf.Sqrt(t));
        }
        float k = (1f - t) * (1f - t) * color.a;
        Color c = new Color(color.r * k, color.g * k, color.b * k, k);   // additive: fade the colour itself
        block.SetColor("_Tint", c);
        mr.SetPropertyBlock(block);
    }
    private void OnDestroy() { if (ownedMesh != null) Destroy(ownedMesh); }
}

public class RogueliteLightPulse : MonoBehaviour
{
    public float life = 0.5f;
    private float age, start;
    private Light l;
    private void Start() { l = GetComponent<Light>(); start = l.intensity; }
    private void Update() { age += Time.deltaTime; if (age >= life) { Destroy(gameObject); return; } l.intensity = start * (1f - age / life); }
}
