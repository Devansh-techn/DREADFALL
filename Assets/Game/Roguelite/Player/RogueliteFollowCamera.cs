using UnityEngine;

/// <summary>
/// Orbit camera. The target is the player's camera pivot, whose rotation carries both yaw
/// (from the player) and pitch (set by ThirdPersonExplorer), so mouse-Y tilts the view.
/// The camera is pulled in when a wall or prop is between it and the player, so it never looks through geometry,
/// and eases back out afterwards. Enemies and the player's own collider never pull it in.
/// </summary>
public class RogueliteFollowCamera : MonoBehaviour
{
    public Transform target;
    public float distance = 3.3f;
    public float minDistance = 0.75f;
    public float collisionRadius = 0.26f;
    // Over-the-shoulder (God of War-style) framing: camera sits off-center to one side and a touch high,
    // instead of dead-center behind the pivot, and looks a little ahead of the player instead of straight at them.
    public float shoulderOffset = 0.62f;   // + = right shoulder
    public float heightOffset = 0.22f;
    public float lookAhead = 0.9f;

    private static readonly RaycastHit[] hits = new RaycastHit[16];
    private static float trauma;                 // 0..1, decays; shake strength is trauma^2 (smooth, not white noise)
    private static Vector3 kick;                 // short directional push (heavy attacks)
    private float current = -1f;
    private Vector3 followPoint, followVel;
    private bool hasFollow;
    private float bossBlend, fovBase = -1f, fovCurrent;
    private Renderer[] heroRenderers;
    private bool heroHidden;

    /// <summary>Short camera shake (presentation only), e.g. when the player is hit. Same signature as before (P1-P3 callers).</summary>
    public static void Shake(float duration, float amount)
    {
        if (!RogueliteSettings.ScreenShake) return;
        trauma = Mathf.Clamp01(Mathf.Max(trauma, Mathf.Sqrt(Mathf.Clamp01(amount / 0.5f)) * Mathf.Clamp01(0.35f + duration * 2f)));
    }

    /// <summary>Directional impulse for impactful attacks (finishers, slams).</summary>
    public static void Kick(Vector3 direction, float amount)
    {
        if (!RogueliteSettings.ScreenShake) return;
        kick += direction.normalized * amount;
    }

    /// <summary>Jump straight to the target's framing on the next update (after a world rebuild).</summary>
    public void SnapNextFrame() { current = -1f; hasFollow = false; }

    private void LateUpdate()
    {
        if (target == null) return;
        float dt = Time.deltaTime;
        var cam = GetComponent<Camera>();
        if (cam != null && fovBase < 0f) { fovBase = cam.fieldOfView; fovCurrent = fovBase; }

        // Follow point: a very short lag on position (smooths steps, landings and knock-back) while rotation stays 1:1 with
        // the mouse, so aiming keeps its responsiveness.
        if (!hasFollow) { followPoint = target.position; followVel = Vector3.zero; hasFollow = true; }
        followPoint = Vector3.SmoothDamp(followPoint, target.position, ref followVel, 0.06f, Mathf.Infinity, Mathf.Max(dt, 1e-4f));
        if ((followPoint - target.position).sqrMagnitude > 4f) followPoint = target.position;   // teleports (respawn, room change)

        // Boss framing: pull back a little and look slightly higher so the guardian's full height stays on screen.
        RogueliteEnemy boss = RogueliteEnemy.ActiveBoss;
        bool bossNear = boss != null && (boss.transform.position - target.position).sqrMagnitude < 22f * 22f;
        bossBlend = Mathf.MoveTowards(bossBlend, bossNear ? 1f : 0f, dt * 0.8f);
        float dist = distance + 1.6f * bossBlend;
        // Shoulder rig: shift the whole camera sideways and up off the pivot (not a pure head-turn), and bias the
        // look target a touch ahead of the player's facing so the frame leads into open space, not dead center.
        Vector3 right = target.rotation * Vector3.right;
        Vector3 forward = target.rotation * Vector3.forward;
        Vector3 shoulderPivot = followPoint + right * shoulderOffset + Vector3.up * (heightOffset + 0.35f * bossBlend);
        Vector3 look = shoulderPivot + forward * lookAhead * (1f - 0.6f * bossBlend);

        Vector3 back = target.rotation * Vector3.back;
        float wanted = dist;
        int count = Physics.SphereCastNonAlloc(shoulderPivot, collisionRadius, back, hits, dist, Physics.AllLayers, QueryTriggerInteraction.Ignore);
        Transform player = target.parent != null ? target.parent : target;   // the Player object (its root is the world root)
        for (int i = 0; i < count; i++)
        {
            Collider c = hits[i].collider;
            if (c == null || hits[i].distance <= 0f) continue;   // overlapping at the pivot (the player's own controller)
            if (c.transform.IsChildOf(player)) continue;
            if (c.GetComponentInParent<RogueliteEnemy>() != null) continue;
            wanted = Mathf.Min(wanted, Mathf.Max(minDistance, hits[i].distance - 0.05f));
        }

        if (current < 0f || wanted < current - 0.6f) current = wanted;                                 // big obstruction: cut in now
        else if (wanted < current) current = Mathf.Lerp(current, wanted, 1f - Mathf.Exp(-25f * dt));  // small one: fast glide
        else current = Mathf.Lerp(current, wanted, 1f - Mathf.Exp(-4f * dt));                         // ease back out

        Vector3 position = shoulderPivot + back * current;
        transform.position = position;
        transform.LookAt(look);

        // Trauma shake: smooth Perlin rotation + a little translation; kick decays quickly.
        trauma = Mathf.MoveTowards(trauma, 0f, dt * 1.6f);
        kick = Vector3.Lerp(kick, Vector3.zero, 1f - Mathf.Exp(-14f * dt));
        if (trauma > 0.001f && RogueliteSettings.ScreenShake)
        {
            float k = trauma * trauma, t = Time.unscaledTime * 22f;
            float yaw = (Mathf.PerlinNoise(t, 1.7f) - .5f) * 4f * k, pitch = (Mathf.PerlinNoise(3.1f, t) - .5f) * 4f * k, roll = (Mathf.PerlinNoise(t, 7.3f) - .5f) * 3f * k;
            transform.rotation = transform.rotation * Quaternion.Euler(pitch, yaw, roll);
            transform.position += transform.right * (Mathf.PerlinNoise(t, 11f) - .5f) * .25f * k + transform.up * (Mathf.PerlinNoise(13f, t) - .5f) * .25f * k;
        }
        transform.position += kick * 0.6f;

        // FOV: a touch wider while sprinting, dodging or facing a guardian.
        var hero = player.GetComponent<ThirdPersonExplorer>();
        if (cam != null && fovBase > 0f)
        {
            float add = (hero != null && hero.IsSprinting ? 5f : 0f) + (hero != null && hero.IsDodging ? 3f : 0f) + 4f * bossBlend;
            fovCurrent = Mathf.Lerp(fovCurrent, fovBase + add, 1f - Mathf.Exp(-5f * dt));
            cam.fieldOfView = fovCurrent;
        }

        // Never look through the hero: when a wall forces the camera right behind the head, hide the model for those frames.
        bool hide = current < 1.0f;
        if (hide != heroHidden || (hide && heroRenderers == null))
        {
            Transform pv = player.Find("PlayerVisual");
            heroRenderers = pv != null ? pv.GetComponentsInChildren<Renderer>() : new Renderer[0];
            foreach (var r in heroRenderers) if (r != null && !(r is TrailRenderer)) r.shadowCastingMode = hide ? UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly : UnityEngine.Rendering.ShadowCastingMode.On;
            heroHidden = hide;
        }
    }
}

/// <summary>Slow cinematic orbit around the Ancient Crystal while the main menu is open; hands back to the follow camera after.</summary>
public class RogueliteMenuOrbit : MonoBehaviour
{
    private float angle = 200f;

    private void LateUpdate()
    {
        var m = RogueliteGameManager.Instance;
        bool menu = m != null && (m.Screen == GameScreen.MainMenu || (m.Screen == GameScreen.Loading && ThirdPersonExplorer.Active == null));
        if (!menu)
        {
            var follow = GetComponent<RogueliteFollowCamera>();
            if (follow != null && ThirdPersonExplorer.Active != null) { follow.enabled = true; follow.SnapNextFrame(); enabled = false; }
            return;
        }
        angle += Time.unscaledDeltaTime * 4f;
        float a = angle * Mathf.Deg2Rad;
        // Inside the ring of hub stations (radius ~9.3 m) and columns (12.4 m), so no sign or column ever passes in front of
        // the camera; the crystal stays framed.
        transform.position = new Vector3(Mathf.Cos(a) * 6.8f, 4.6f + Mathf.Sin(Time.unscaledTime * .2f) * .3f, Mathf.Sin(a) * 6.8f);
        transform.LookAt(new Vector3(0, 2.4f, 0));
    }
}
