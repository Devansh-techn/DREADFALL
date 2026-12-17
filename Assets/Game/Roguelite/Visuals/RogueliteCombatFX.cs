using UnityEngine;

/// <summary>
/// P5 combat effects. Deliberately restrained: one bright flash per impact sized by the damage, sparks only for metal on
/// metal (parry, block), ground rings and dust for slams, a single light pulse for big moments. No extra bloom or tinting.
/// </summary>
public static class RogueliteCombatFX
{
    private static Material ringMat;

    public static void Impact(Vector3 pos, Vector3 dir, int damage)
    {
        if (!Application.isPlaying) return;
        // No billboard flash card (it read as a white rectangle): a few hot sparks, plus a brief light for heavy blows.
        RogueliteParticles.BurstAt(pos + dir * 0.15f, new Color(1f, .78f, .5f), damage >= 60 ? 10 : 5, 5f, .012f, .03f, -14f);
        if (damage >= 80) RogueliteFX.LightPulse(pos, new Color(1f, .7f, .45f), 2.2f, 5f, 0.18f);
    }

    public static void Sparks(Vector3 pos, Vector3 dir, int count)
    {
        if (!Application.isPlaying) return;
        RogueliteParticles.BurstAt(pos + dir * 0.1f, new Color(1f, .85f, .5f), count, 7f, .015f, .035f, -14f);
        RogueliteFX.LightPulse(pos, new Color(1f, .8f, .5f), 2.5f, 4f, 0.12f);
    }

    public static void Flash(Vector3 pos, Color color, float intensity)
    {
        if (!Application.isPlaying) return;
        RogueliteFX.LightPulse(pos, color, intensity, 6f, 0.3f);
    }

    /// <summary>Weapon or hero hitting the ground: expanding dust ring, debris, and (big) a low light pulse.</summary>
    public static void Slam(Vector3 pos, float radius, bool big)
    {
        if (!Application.isPlaying) return;
        pos.y = Mathf.Max(0f, pos.y);
        Ring(pos, radius, new Color(.9f, .78f, .6f, .55f), 0.38f);
        RogueliteParticles.BurstAt(pos + Vector3.up * 0.15f, new Color(.55f, .5f, .45f, .55f), big ? 34 : 18, big ? 5.5f : 3.5f, .08f, .22f, -3f, false);
        RogueliteParticles.BurstAt(pos + Vector3.up * 0.2f, new Color(.35f, .3f, .27f), big ? 16 : 8, 6f, .03f, .07f, -16f, false);
        if (big) RogueliteFX.LightPulse(pos + Vector3.up * 0.5f, new Color(1f, .75f, .5f), 3f, radius * 2f, 0.25f);
    }

    /// <summary>Ultimate: a bright arcane ring that races outward with a light pulse.</summary>
    public static void Shockwave(Vector3 pos, float radius, Color color)
    {
        if (!Application.isPlaying) return;
        Ring(pos, radius, new Color(color.r, color.g, color.b, .85f), 0.45f);
        Ring(pos, radius * 0.6f, new Color(1f, 1f, 1f, .6f), 0.3f);
        RogueliteParticles.BurstAt(pos + Vector3.up * 0.4f, color, 40, radius * 1.6f, .04f, .1f, -1f);
        RogueliteFX.LightPulse(pos + Vector3.up * 1f, color, 6f, radius * 2.5f, 0.5f);
    }

    private static void Ring(Vector3 pos, float radius, Color color, float life)
    {
        if (ringMat == null)
        {
            Shader s = Shader.Find("Roguelite/Particle");
            ringMat = s != null ? new Material(s) : new Material(Shader.Find("Sprites/Default"));
            ringMat.mainTexture = RogueliteProcTextures.Ring();
            if (s != null) { ringMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha); ringMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.One); }
        }
        var go = new GameObject("FX_Ring");
        go.transform.SetParent(RogueliteFeedback.WorldRoot(), false);
        go.transform.position = new Vector3(pos.x, pos.y + 0.05f, pos.z);
        var b = new RogueliteModelBuilder();
        var mat = new Material(ringMat) { color = color };
        b.Quad(mat, new Vector3(-1, 0, -1), new Vector3(-1, 0, 1), new Vector3(1, 0, 1), new Vector3(1, 0, -1));
        b.Build(go.transform, "Ring", false);
        var r = go.AddComponent<RogueliteRingFX>();
        r.radius = radius; r.life = life; r.mat = mat; r.color = color;
    }
}

public class RogueliteRingFX : MonoBehaviour
{
    public float radius = 3f, life = 0.4f;
    public Material mat;
    public Color color;
    private float age;
    private void Update()
    {
        age += Time.unscaledDeltaTime;
        float t = age / life;
        if (t >= 1f) { if (mat != null) Destroy(mat); Destroy(gameObject); return; }
        float e = 1f - (1f - t) * (1f - t);
        transform.localScale = Vector3.one * Mathf.Lerp(0.15f, 1f, e) * radius;
        if (mat != null) mat.color = new Color(color.r, color.g, color.b, color.a * (1f - t));
    }
}
