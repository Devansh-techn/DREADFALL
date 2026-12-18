using UnityEngine;

[RequireComponent(typeof(CharacterController))]
public partial class ThirdPersonExplorer : MonoBehaviour
{
    public float moveSpeed = 5.5f;
    public float gravity = -22f;
    public float jumpHeight = 1.25f;
    [Tooltip("Pitch is applied to this transform. Assigned by RogueliteWorldBuilder.")]
    public Transform cameraPivot;
    [Tooltip("Fall protection: below this world Y the player is returned to the spawn point.")]
    public float killPlaneY = -15f;
    [Tooltip("E reaches interactables whose collider is within this many metres of the player (measured to the nearest point of the collider bounds).")]
    public float interactRange = 2.6f;
    [Tooltip("Minimum alignment between the player's facing and an interactable (cosine; 0.25 is about 75 degrees either side).")]
    public float interactFacing = 0.25f;
    [Tooltip("The sword model swung on attack (presentation only). Assigned by RogueliteWorldBuilder; may be null.")]
    public Transform weaponPivot;

    /// <summary>The live player (null in the editor before a world is built). Read by the HUD.</summary>
    public static ThirdPersonExplorer Active { get; private set; }
    public int Health { get { return health; } }
    public int MaxHealth { get; private set; }
    /// <summary>Time.time of the last damage taken (HUD hurt flash). Negative when never hurt.</summary>
    public float LastHurtTime { get; private set; } = -10f;
    /// <summary>"[E] ..." prompt for the interactable E would use right now, or null. Refreshed ten times a second.</summary>
    public string InteractPrompt { get; private set; }

    private static readonly Collider[] interactBuffer = new Collider[64];
    private static readonly Collider[] attackBuffer = new Collider[32];
    private float promptTimer;
    private float swingTime = -1f;
    private float swingDuration = 0.22f;
    private CharacterController controller;
    private Vector3 velocity;
    private Vector3 spawnPoint;
    private float yaw;
    private float pitch = 18f;
    private int health = 100;
    private float attackCooldown;

    // ---- complete-game controller state
    public PlayerStats Stats { get; private set; }
    public float Stamina { get; private set; }
    public float MaxStamina { get { return Stats != null ? Stats.maxStamina : 100f; } }
    public int DashCharges { get; private set; }
    public int FlasksLeft { get { var m = RogueliteGameManager.Instance; return Stats == null ? 0 : m != null && m.InRun ? Mathf.Max(0, Stats.flasks - m.ActiveRun.flasksUsed) : Stats.flasks; } }
    public bool IsSprinting { get; private set; }
    public bool IsDodging { get { return Time.time < dodgeEnd; } }
    public float PlanarSpeed { get; private set; }
    public int ComboStep { get; private set; }
    public float LastAttackTime { get; private set; } = -10f;
    public float LastFlaskTime { get; private set; } = -10f;
    public float LastDodgeTime { get; private set; } = -10f;
    public bool Exhausted { get; private set; }

    public const float SprintMultiplier = 1.55f;
    public const float SprintStaminaPerSecond = 20f;
    public const float DodgeStaminaCost = 25f;
    public const float DodgeDuration = 0.3f;
    public const float DodgeSpeed = 13f;
    public const float DodgeRecharge = 1.1f;

    private float dodgeEnd = -1f;
    private Vector3 dodgeDir;
    private float dashRechargeTimer;
    private float staminaDelay;
    private float invulnerableUntil;
    private float slowFactor = 1f;
    private float slowUntil;
    private float slipperyUntil;
    private Vector3 slideVelocity;
    private Vector3 knockback;
    private float regenCarry;
    private float lastComboTime = -10f;

    private void Awake()
    {
        controller = GetComponent<CharacterController>();
        spawnPoint = transform.position;
        RefreshStats();
        health = RogueliteGameManager.Instance != null && RogueliteGameManager.Instance.InRun
            ? RogueliteGameManager.Instance.ActiveRun.currentHealth : MaxHealth;
        if (health > MaxHealth) MaxHealth = health;
        Stamina = MaxStamina;
        DashCharges = Stats.dashCharges;
    }

    /// <summary>Re-derives combat stats from the profile (attributes, upgrades, equipment). Called on spawn and after equipment changes.</summary>
    public void RefreshStats()
    {
        var m = RogueliteGameManager.Instance;
        Stats = RogueliteItems.ComputeStats(m != null && m.Profile != null ? m.Profile : new PlayerProfileData());
        bool hubFull = m == null || !m.InRun;
        int oldMax = MaxHealth;
        MaxHealth = Stats.maxHealth;
        if (hubFull && (health >= oldMax || oldMax == 0)) health = MaxHealth;
        if (health > MaxHealth) health = MaxHealth;
        swingDuration = Mathf.Clamp(Stats.swingTime * 0.5f, 0.14f, 0.42f);
        DashCharges = Mathf.Min(Mathf.Max(DashCharges, 0), Stats.dashCharges);
    }

    private void OnEnable() { Active = this; }
    private void OnDisable() { if (Active == this) Active = null; }

    public void SetSpawnPoint(Vector3 point)
    {
        spawnPoint = point;
    }

    private void Update()
    {
        if (Input.GetKeyDown(KeyCode.Tab)) RogueliteCursor.Toggle();
        bool uiMode = RogueliteCursor.UiMode || Time.timeScale == 0f || RogueliteMenus.Blocking;

        if (!uiMode)
        {
            float sens = RogueliteSettings.MouseSensitivity;
            yaw += Input.GetAxis("Mouse X") * 2.2f * sens;
            pitch = Mathf.Clamp(pitch - Input.GetAxis("Mouse Y") * 1.7f * sens * (RogueliteSettings.InvertY ? -1f : 1f), -5f, 55f);
        }
        transform.rotation = Quaternion.Euler(0, yaw, 0);
        if (cameraPivot != null) cameraPivot.localRotation = Quaternion.Euler(pitch, 0, 0);

        float dt = Time.deltaTime;
        float x = uiMode ? 0f : Input.GetAxisRaw("Horizontal"), z = uiMode ? 0f : Input.GetAxisRaw("Vertical");
        Vector3 move = transform.right * x + transform.forward * z;
        if (move.sqrMagnitude > 1) move.Normalize();

        // Sprint (stamina) and dodge (charges + stamina, brief invulnerability).
        bool wantsSprint = !uiMode && Input.GetKey(KeyCode.LeftShift) && move.sqrMagnitude > 0.01f && !IsGuarding && !IsCharging && pendingMove == null;
        IsSprinting = wantsSprint && !Exhausted && Stamina > 0f && !IsDodging;
        if (IsSprinting) { Stamina = Mathf.Max(0f, Stamina - SprintStaminaPerSecond * dt); staminaDelay = 0.6f; if (Stamina <= 0f) Exhausted = true; }
        // P5 combat input: dodge (Ctrl; right mouse when 'Right mouse guards' is off), guard/parry (right mouse or V), light (LMB),
        // heavy/charged (R), ability (Q), ultimate (X), flask (F), execute or interact (E).
        CombatInput(uiMode, move, z);

        float speed = moveSpeed * (Stats != null ? Stats.moveSpeedMultiplier : 1f) * (IsSprinting ? SprintMultiplier : 1f);
        if (Time.time < slowUntil) speed *= slowFactor;
        Vector3 planar = move * speed * CombatMoveScale();
        Vector3 drive;
        if (CombatDrive(out drive)) planar = drive;
        if (IsDodging) planar = dodgeDir * DodgeSpeed;
        if (Time.time < slipperyUntil)
        {
            slideVelocity = Vector3.Lerp(slideVelocity, planar, 1f - Mathf.Exp(-2.2f * dt));   // ice: momentum carries
            planar = slideVelocity;
        }
        else slideVelocity = planar;
        planar += knockback;
        knockback = Vector3.Lerp(knockback, Vector3.zero, 1f - Mathf.Exp(-9f * dt));
        controller.Move(planar * dt);
        PlanarSpeed = new Vector3(planar.x, 0, planar.z).magnitude;

        if (controller.isGrounded && velocity.y < 0) velocity.y = -2f;
        if (!uiMode && controller.isGrounded && Input.GetButtonDown("Jump")) { velocity.y = Mathf.Sqrt(jumpHeight * -2f * gravity); RogueliteAudio.Play("jump", transform.position, .5f); }
        velocity.y += gravity * dt;
        controller.Move(velocity * dt);

        if (transform.position.y < killPlaneY) { ReturnToSpawn(); return; }

        // Stamina and dodge recovery, health regeneration.
        if (staminaDelay > 0f) staminaDelay -= dt;
        else Stamina = Mathf.Min(MaxStamina, Stamina + (Stats != null ? Stats.staminaRegen : 32f) * dt);
        if (Exhausted && Stamina >= MaxStamina * 0.35f) Exhausted = false;
        if (Stats != null && DashCharges < Stats.dashCharges)
        {
            dashRechargeTimer -= dt;
            if (dashRechargeTimer <= 0f) { DashCharges++; dashRechargeTimer = DodgeRecharge; }
        }
        if (Stats != null && Stats.healthRegen > 0f && health > 0 && health < MaxHealth)
        {
            regenCarry += Stats.healthRegen * dt;
            if (regenCarry >= 1f) { int add = Mathf.FloorToInt(regenCarry); regenCarry -= add; health = Mathf.Min(MaxHealth, health + add); SyncRunHealth(false); }
        }

        if (attackCooldown > 0) attackCooldown -= dt;
        CombatTick(dt);

        AnimateSwing();
        promptTimer -= dt;
        if (promptTimer <= 0f)
        {
            promptTimer = 0.1f;
            RogueliteInteractable best, rejected;
            float bestDistance, rejectedFacing;
            FindInteractable(out best, out bestDistance, out rejected, out rejectedFacing);
            string action = best != null ? best.Prompt : null;
            InteractPrompt = CombatPrompt() ?? (action != null ? "[E] " + action : null);
        }
    }

    private void TryDodge(Vector3 move)
    {
        if (IsDodging || DashCharges <= 0 || Stamina < DodgeStaminaCost * 0.5f) return;
        DashCharges--;
        if (dashRechargeTimer <= 0f) dashRechargeTimer = DodgeRecharge;
        Stamina = Mathf.Max(0f, Stamina - DodgeStaminaCost);
        staminaDelay = 0.5f;
        dodgeDir = move.sqrMagnitude > 0.01f ? move.normalized : -transform.forward;
        dodgeEnd = Time.time + DodgeDuration;
        invulnerableUntil = Mathf.Max(invulnerableUntil, Time.time + DodgeDuration + 0.05f);
        LastDodgeTime = Time.time;
        RogueliteAudio.Play("dodge", transform.position, .6f);
        RogueliteParticles.BurstAt(transform.position + Vector3.up * .3f, new Color(.8f, .85f, 1f, .6f), 10, 2f, .05f, .12f, -1f);
    }

    /// <summary>Healing flask: restores 40% of maximum health. Flasks per expedition come from Crystal upgrades.</summary>
    public bool DrinkFlask()
    {
        var m = RogueliteGameManager.Instance;
        if (health <= 0 || health >= MaxHealth || Stats == null) return false;
        if (m != null && m.InRun)
        {
            if (!m.UseFlask(Stats.flasks)) { RogueliteFeedback.Popup(transform.position + Vector3.up * 2.2f, "No flasks left", new Color(.8f, .8f, .8f)); return false; }
        }
        int heal = Mathf.RoundToInt(MaxHealth * 0.4f);
        health = Mathf.Min(MaxHealth, health + heal);
        LastFlaskTime = Time.time;
        SyncRunHealth(true);
        RogueliteAudio.Play("flask", transform.position, .7f);
        RogueliteFeedback.Popup(transform.position + Vector3.up * 2.2f, "+" + heal, new Color(.45f, 1f, .5f));
        RogueliteParticles.BurstAt(transform.position + Vector3.up * 1f, new Color(.4f, 1f, .5f), 18, 1.6f, .04f, .09f, 1.5f);
        return true;
    }

    // ---- hazard hooks (called by RogueliteHazard components)
    public void ApplySlow(float factor, float duration) { slowFactor = Mathf.Min(Time.time < slowUntil ? slowFactor : 1f, factor); slowUntil = Mathf.Max(slowUntil, Time.time + duration); }
    public void ApplySlippery(float duration) { slipperyUntil = Mathf.Max(slipperyUntil, Time.time + duration); }
    public void DrainStamina(float amount) { Stamina = Mathf.Max(0f, Stamina - amount); staminaDelay = Mathf.Max(staminaDelay, 0.3f); }
    public void ApplyKnockback(Vector3 push) { push.y = 0f; knockback += push; }
    public bool IsInvulnerable { get { return Time.time < invulnerableUntil; } }

    /// <summary>0..1 through the current sword swing, or -1 when not swinging (read by the P3 hero animator).</summary>
    public float SwingProgress { get { return swingTime < 0f ? -1f : Mathf.Clamp01((Time.time - swingTime) / swingDuration); } }
    private int animatorState = -1;   // -1 unknown, 0 none, 1 present

    private void AnimateSwing()
    {
        if (weaponPivot == null) return;
        if (animatorState < 0) animatorState = GetComponentInChildren<RogueliteHeroAnimator>() != null ? 1 : 0;
        if (animatorState == 1)
        {
            // The hero animator poses the arm; only end the swing here.
            if (swingTime >= 0f && Time.time - swingTime >= swingDuration) swingTime = -1f;
            return;
        }
        if (swingTime < 0f) { weaponPivot.localRotation = Quaternion.Euler(20f, 0f, 0f); return; }
        float t = (Time.time - swingTime) / swingDuration;
        if (t >= 1f) { swingTime = -1f; weaponPivot.localRotation = Quaternion.Euler(20f, 0f, 0f); return; }
        float sweep = Mathf.Lerp(70f, -80f, Mathf.SmoothStep(0f, 1f, t));
        weaponPivot.localRotation = Quaternion.Euler(10f, sweep, 0f);
    }

    /// <summary>
    /// Fall protection. In the hub (or a legacy run) the player is simply returned to the spawn point. In an expedition a fall
    /// is a real hazard (Skybound chasms): it costs 20% of maximum health and returns the player to the last room entrance.
    /// </summary>
    private void ReturnToSpawn()
    {
        var m = RogueliteGameManager.Instance;
        bool penalise = m != null && m.InRun && m.ActiveRun.generatorVersion == 2;
        Debug.Log("[Roguelite] Player fell below the kill plane (y < " + killPlaneY + "); returning to the last safe point" + (penalise ? " (fall damage)." : "."));
        controller.enabled = false;
        transform.position = spawnPoint;
        controller.enabled = true;
        velocity = Vector3.zero;
        knockback = Vector3.zero;
        slideVelocity = Vector3.zero;
        if (penalise) TakeDamage(Mathf.Max(1, Mathf.RoundToInt(MaxHealth * 0.2f)));
    }

    // Attack() (light combo strike) and the rest of the P5 combat live in ThirdPersonExplorer.Combat.cs.

    /// <summary>
    /// Proximity interaction. The previous forward SphereCast ignored any collider already overlapping its
    /// start sphere, and the CharacterController stops the player inside that overlap when they walk up to an
    /// object, so objects could only be used from 1.5+ m away. An overlap query has no such dead zone, and it
    /// is not blocked by an unrelated collider (prop, enemy) standing in front of the interactable.
    /// </summary>
    private void Interact()
    {
        RogueliteInteractable best, rejected;
        float bestDistance, rejectedFacing;
        FindInteractable(out best, out bestDistance, out rejected, out rejectedFacing);

        if (best != null)
        {
            Debug.Log("[Roguelite] Interacting with '" + best.name + "' (" + bestDistance.ToString("F1") + " m away).");
            best.Interact();
        }
        else if (rejected != null)
        {
            Debug.Log("[Roguelite] '" + rejected.name + "' is in range but not in front of you (facing " + rejectedFacing.ToString("F2") + "). Turn toward it and press E.");
        }
        else
        {
            Debug.Log("[Roguelite] Nothing to interact with within " + interactRange.ToString("F1") + " m.");
        }
    }

    /// <summary>The M1.1 selection rule (unchanged), shared by E and the HUD prompt.</summary>
    private void FindInteractable(out RogueliteInteractable best, out float bestDistance, out RogueliteInteractable rejected, out float rejectedFacing)
    {
        Vector3 origin = transform.position + Vector3.up * 0.9f;
        int count = Physics.OverlapSphereNonAlloc(origin, interactRange, interactBuffer, Physics.AllLayers, QueryTriggerInteraction.Collide);

        best = null;
        bestDistance = float.MaxValue;
        rejected = null;
        rejectedFacing = 0f;

        for (int i = 0; i < count; i++)
        {
            Collider col = interactBuffer[i];
            interactBuffer[i] = null; // do not keep references to destroyed objects between calls
            if (col == null) continue;
            var candidate = col.GetComponentInParent<RogueliteInteractable>();
            if (candidate == null) continue;

            Vector3 flat = col.bounds.ClosestPoint(origin) - origin;
            flat.y = 0f;
            float distance = flat.magnitude;
            // Touching (distance ~ 0) has no meaningful direction, so it always counts as facing.
            float facing = distance > 0.05f ? Vector3.Dot(transform.forward, flat / distance) : 1f;
            if (facing < interactFacing)
            {
                rejected = candidate;
                rejectedFacing = facing;
                continue;
            }
            float score = distance - candidate.Priority;
            if (best == null || score < bestDistance - best.Priority)
            {
                best = candidate;
                bestDistance = distance;
            }
        }
    }

    public void TakeDamage(int amount)
    {
        TakeDamage(amount, transform.position - transform.forward);
    }

    /// <summary>Armour reduces damage; dodging grants brief invulnerability; a short grace period follows every hit.</summary>
    public void TakeDamage(int amount, Vector3 source)
    {
        if (health <= 0 || IsInvulnerable) return;
        float reduction = Stats != null ? Stats.damageReduction : 0f;
        int dealt = Mathf.Max(1, Mathf.RoundToInt(amount * (1f - reduction)));
        health = Mathf.Max(0, health - dealt);
        invulnerableUntil = Time.time + 0.25f;
        LastHurtTime = Time.time;
        OnHurtInterrupt();
        RogueliteFollowCamera.Shake(0.18f, 0.12f);
        RogueliteAudio.Play("hurt", transform.position, .7f);
        Vector3 away = transform.position - source; away.y = 0f;
        if (away.sqrMagnitude > 0.001f) ApplyKnockback(away.normalized * Mathf.Min(6f, 1.5f + amount * 0.12f));
        if (RogueliteGameManager.Instance != null && RogueliteGameManager.Instance.InRun)
        {
            RogueliteGameManager.Instance.ActiveRun.currentHealth = health;
            RogueliteGameManager.Instance.ActiveRun.damageTaken += dealt;   // adaptive-difficulty input (next expedition's request)
            RogueliteGameManager.Instance.Checkpoint();
            if (health <= 0) RogueliteGameManager.Instance.Die();
        }
        else if (health <= 0) health = MaxHealth;
    }

    private float lastSync;
    private void SyncRunHealth(bool force)
    {
        var m = RogueliteGameManager.Instance;
        if (m == null || !m.InRun) return;
        m.ActiveRun.currentHealth = health;
        if (force || Time.time - lastSync > 3f) { lastSync = Time.time; m.Checkpoint(); }
    }
}
