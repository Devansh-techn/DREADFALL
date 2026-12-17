using UnityEngine;

/// <summary>
/// Biome hazards. Each is a trigger volume with its own visual and behaviour; damage goes through the player's
/// TakeDamage (armour, dodge invulnerability and death settlement all apply).
/// </summary>
public class RogueliteHazard : MonoBehaviour
{
    public HazardKind kind;
    public int damage = 6;
    public Vector2 size = new Vector2(2, 2);
    private float tick;
    private float cycle;
    private Transform spikes;
    private Transform dartBolt;
    private bool armed;

    public static float CyclePeriod(HazardKind k) { return k == HazardKind.SpikeTrap ? 2.4f : k == HazardKind.DartTrap ? 2.8f : 0f; }

    /// <summary>Spike traps: 1.2 s retracted (safe), 0.5 s warning, 0.7 s extended (damaging).</summary>
    public bool Dangerous
    {
        get
        {
            if (kind == HazardKind.SpikeTrap) return cycle >= 1.7f;
            if (kind == HazardKind.DartTrap) return cycle >= 2.0f && cycle < 2.45f;
            return true;
        }
    }

    public void Init(HazardKind k, Vector2 area, int dmg, float phase, Transform spikeVisual, Transform bolt)
    {
        kind = k; size = area; damage = dmg; cycle = phase % Mathf.Max(0.01f, CyclePeriod(k) > 0 ? CyclePeriod(k) : 1f); spikes = spikeVisual; dartBolt = bolt;
    }

    private void Update()
    {
        float period = CyclePeriod(kind);
        if (period > 0f)
        {
            cycle = (cycle + Time.deltaTime) % period;
            if (spikes != null)
            {
                float h = kind == HazardKind.SpikeTrap ? (cycle < 1.2f ? -0.35f : cycle < 1.7f ? -0.22f + 0.04f * Mathf.Sin(cycle * 60f) : 0.05f) : 0f;
                Vector3 lp = spikes.localPosition; lp.y = Mathf.Lerp(lp.y, h, 1f - Mathf.Exp(-25f * Time.deltaTime)); spikes.localPosition = lp;
            }
            if (dartBolt != null)
            {
                bool flying = cycle >= 2.0f && cycle < 2.45f;
                dartBolt.gameObject.SetActive(flying);
                if (flying) dartBolt.localPosition = new Vector3(Mathf.Lerp(-size.x * .5f, size.x * .5f, (cycle - 2.0f) / 0.45f), 1.1f, 0);
            }
            bool nowArmed = Dangerous;
            if (nowArmed && !armed && Application.isPlaying && PlayerNear(10f)) RogueliteAudio.Play("trap", transform.position, .5f);
            armed = nowArmed;
        }
    }

    private bool PlayerNear(float d)
    {
        var p = ThirdPersonExplorer.Active;
        return p != null && (p.transform.position - transform.position).sqrMagnitude < d * d;
    }

    private void OnTriggerStay(Collider other)
    {
        var player = other.GetComponentInParent<ThirdPersonExplorer>();
        if (player == null) return;
        switch (kind)
        {
            case HazardKind.IcePatch:
                player.ApplySlippery(0.25f);
                return;
            case HazardKind.Blizzard:
                player.ApplySlow(0.75f, 0.25f);
                player.DrainStamina(10f * Time.deltaTime);
                return;
            case HazardKind.Thorns:
                player.ApplySlow(0.55f, 0.3f);
                break;
            case HazardKind.LavaPool:
                player.ApplySlow(0.7f, 0.3f);
                break;
        }
        if (!Dangerous) return;
        tick -= Time.deltaTime;
        if (tick > 0f) return;
        tick = kind == HazardKind.SpikeTrap || kind == HazardKind.DartTrap ? 0.8f : 0.5f;
        player.TakeDamage(damage, transform.position);
    }
}

/// <summary>Enemy projectile (casters, boss volleys). Damages the player on contact; stops at walls.</summary>
public class RogueliteProjectile : MonoBehaviour
{
    private Vector3 velocity;
    private int damage;
    private float life = 4f;

    public static RogueliteProjectile Spawn(Vector3 from, Vector3 dir, float speed, int damage, Color color)
    {
        var go = new GameObject("EnemyProjectile");
        go.transform.position = from;
        Transform parent = RogueliteFeedback.WorldRoot();
        if (parent != null) go.transform.SetParent(parent, true);
        var orb = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Object.Destroy(orb.GetComponent<Collider>());
        orb.transform.SetParent(go.transform, false);
        orb.transform.localScale = Vector3.one * 0.35f;
        var mr = orb.GetComponent<MeshRenderer>();
        mr.sharedMaterial = RogueliteHazardFX.GlowMaterial(color);
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        var trail = RogueliteParticles.Create(go.transform, "Trail", from, false, 40);
        trail.rate = 40; trail.lifetime = new Vector2(.2f, .35f); trail.size = new Vector2(.08f, .16f); trail.velocity = Vector3.zero; trail.velocityRandom = new Vector3(.2f, .2f, .2f);
        trail.color = RogueliteParticles.Fade(color);
        var light = go.AddComponent<Light>(); light.type = LightType.Point; light.color = color; light.range = 3.5f; light.intensity = 1.5f;
        var p = go.AddComponent<RogueliteProjectile>();
        p.velocity = dir * speed; p.damage = damage;
        return p;
    }

    private void Update()
    {
        life -= Time.deltaTime;
        if (life <= 0f) { Destroy(gameObject); return; }
        Vector3 step = velocity * Time.deltaTime;
        RaycastHit hit;
        if (Physics.SphereCast(transform.position, 0.2f, velocity.normalized, out hit, step.magnitude, Physics.AllLayers, QueryTriggerInteraction.Ignore))
        {
            if (hit.collider.GetComponentInParent<RogueliteEnemy>() == null)
            {
                var player = hit.collider.GetComponentInParent<ThirdPersonExplorer>();
                if (player != null) player.ReceiveRangedAttack(transform.position - velocity.normalized, damage);
                RogueliteParticles.BurstAt(hit.point, new Color(1f, .7f, .4f), 12, 3f, .04f, .1f, -5f);
                Destroy(gameObject);
                return;
            }
        }
        transform.position += step;
        var p = ThirdPersonExplorer.Active;
        if (p != null)
        {
            Vector3 d = p.transform.position + Vector3.up - transform.position;
            if (d.sqrMagnitude < 0.55f * 0.55f) { p.ReceiveRangedAttack(transform.position - velocity.normalized, damage); Destroy(gameObject); }
        }
    }
}

/// <summary>Biome objective (idol, altar, shrine, prisoner, beacon, hearth): interact to complete it once; grants an O: reward.</summary>
public class RogueliteObjective : RogueliteInteractable
{
    public string rewardId;
    public string biome;
    public int gold, xp, shards;
    private bool done;
    private Light glow;
    private System.Func<string, int, int, int, RewardOutcome> testHook;

    public bool Completed { get { return done; } }
    public void SetTestHook(System.Func<string, int, int, int, RewardOutcome> hook) { testHook = hook; }

    public override string Prompt
    {
        get
        {
            if (done) return null;
            switch (biome)
            {
                case "InfernalArena": return "Quench the Fire Altar";
                case "EnchantedForest": return "Awaken the Moonstone Shrine";
                case "ForgottenDungeon": return "Break the prisoner's chains";
                case "SkyboundKingdom": return "Light the Sky Beacon";
                case "FrozenWasteland": return "Rekindle the Hearth";
                default: return "Take the Golden Idol";
            }
        }
    }

    private void Start() { glow = GetComponentInChildren<Light>(); }

    public override void Interact()
    {
        if (done) return;
        RewardOutcome outcome;
        if (testHook != null) outcome = testHook(rewardId, gold, xp, shards);
        else
        {
            var m = RogueliteGameManager.Instance;
            if (m == null) return;
            outcome = m.GrantReward(rewardId, gold, xp, shards, "");
        }
        if (outcome != RewardOutcome.Granted && outcome != RewardOutcome.Duplicate) return;   // not recorded: can be retried
        done = true;
        if (!Application.isPlaying) return;
        RogueliteAudio.Play("objective", transform.position, .9f);
        RogueliteParticles.BurstAt(transform.position + Vector3.up * 1.2f, new Color(1f, .9f, .5f), 40, 4f, .05f, .14f, 1f);
        RogueliteFeedback.Popup(transform.position + Vector3.up * 2.4f, outcome == RewardOutcome.Granted ? "Objective complete" : "Already completed", new Color(1f, .9f, .5f), .06f);
        if (glow != null) glow.color = new Color(.5f, 1f, .6f);
        Transform marker = transform.Find("ObjectiveMarker");
        if (marker != null) marker.gameObject.SetActive(false);
        Transform idol = transform.Find("ObjectivePrize");
        if (idol != null) idol.gameObject.SetActive(false);
    }

    /// <summary>Marks an objective completed earlier in this expedition (after a resume) without granting anything.</summary>
    public void MarkDone()
    {
        done = true;
        Transform marker = transform.Find("ObjectiveMarker");
        if (marker != null) marker.gameObject.SetActive(false);
        Transform idol = transform.Find("ObjectivePrize");
        if (idol != null) idol.gameObject.SetActive(false);
    }
}

/// <summary>Visual helpers for hazards and telegraphs.</summary>
public static class RogueliteHazardFX
{
    private static readonly System.Collections.Generic.Dictionary<Color, Material> glowMats = new System.Collections.Generic.Dictionary<Color, Material>();
    private static Material telegraphMat;

    public static Material GlowMaterial(Color c)
    {
        Material m;
        if (glowMats.TryGetValue(c, out m) && m != null) return m;
        m = new Material(Shader.Find("Standard"));
        m.color = c * .6f;
        m.EnableKeyword("_EMISSION");
        m.SetColor("_EmissionColor", c * 2.2f);
        glowMats[c] = m;
        return m;
    }

    /// <summary>Flat ground ring that grows while an attack is telegraphed (boss slam).</summary>
    public static GameObject Telegraph(Vector3 center, float radius, Color color)
    {
        var go = new GameObject("Telegraph");
        go.transform.position = new Vector3(center.x, 0.03f, center.z);
        Transform parent = RogueliteFeedback.WorldRoot();
        if (parent != null) go.transform.SetParent(parent, true);
        var b = new RogueliteModelBuilder();
        if (telegraphMat == null)
        {
            Shader s = Shader.Find("Roguelite/Particle");
            telegraphMat = s != null ? new Material(s) : new Material(Shader.Find("Sprites/Default"));
            telegraphMat.mainTexture = RogueliteProcTextures.SoftDot();
            if (s != null) { telegraphMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha); telegraphMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.One); }
        }
        Material mat = new Material(telegraphMat) { color = color };
        b.Quad(mat, new Vector3(-radius, 0, -radius), new Vector3(-radius, 0, radius), new Vector3(radius, 0, radius), new Vector3(radius, 0, -radius));
        b.Build(go.transform, "Ring", false);
        go.transform.localScale = Vector3.one * .2f;
        return go;
    }
}
