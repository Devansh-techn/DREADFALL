using System.Collections.Generic;
using UnityEngine;

/// <summary>Outcome of an enemy melee attack against the player (P5 defence).</summary>
public enum HitResult { Ignored, Hit, Blocked, Parried, Dodged, PerfectDodge }

/// <summary>
/// P5 action combat for the player: buffered light combos per weapon, tap/hold heavy and charged attacks, dash, plunge,
/// retreating, counter and riposte strikes, guard and timed parry, perfect dodge with slow motion, executions on staggered
/// enemies, a weapon ability (Q) and an ultimate (X). All numbers scale the weapon's existing PlayerStats, so items,
/// progression and saves are unchanged; nothing here is persisted (ultimate charge and cooldowns reset with the world).
/// Presentation reads the action stream (ActionSerial / ActionKind / ActionMove); gameplay never waits for an animation.
/// </summary>
public partial class ThirdPersonExplorer
{
    // ------------------------------------------------------------------ tuning
    public const float InputBufferTime = 0.35f;     // a press this long before an action can start is kept and fired as soon as it can
    public const float PerfectDodgeWindow = 0.22f;  // an attack arriving this soon after the dodge starts is a perfect dodge
    public const float CounterWindow = 1.1f;        // seconds (game time) a perfect dodge leaves the counter strike open
    public const float RiposteWindow = 1.1f;        // seconds (game time) a parry leaves the riposte open
    public const float ExecutionRange = 2.9f;
    public const float GuardMoveScale = 0.45f;
    public const float ParryRearmDelay = 0.35f;     // re-pressing guard this soon after releasing it gives no parry window (no spamming)

    /// <summary>Proving Grounds: every technique is available for practice regardless of level.</summary>
    public static bool TrainingUnlockAll;

    // ------------------------------------------------------------------ presentation stream (read by the P5 animation driver and the HUD)
    public int ActionSerial { get; private set; }
    public string ActionKind { get; private set; } = "";
    public MoveSpec ActionMove { get; private set; }
    public float ActionStartTime { get; private set; } = -10f;
    public float ActionWindup { get; private set; }
    public RogueliteEnemy ActionTarget { get; private set; }

    // ------------------------------------------------------------------ public state
    public bool IsGuarding { get; private set; }
    public float GuardStartTime { get; private set; } = -10f;
    public bool ParryActive { get { return IsGuarding && parryArmed && Time.time - GuardStartTime <= Moves.parryWindow; } }
    public bool IsCharging { get; private set; }
    public float ChargeLevel { get; private set; }
    public bool InWindup { get { return pendingMove != null; } }
    public bool IsStunned { get { return Time.time < stunnedUntil; } }
    public bool IsExecuting { get { return Time.time < executeUntil; } }
    public bool InAbility { get { return abilityTick != null; } }
    public bool CounterReady { get { return Time.time < counterUntilReal; } }
    public bool RiposteReady { get { return Time.time < riposteUntilReal; } }
    public float UltimateCharge { get; private set; }
    public float AbilityCooldownLeft { get { return Mathf.Max(0f, abilityReadyAt - Time.time); } }
    public float LastPerfectDodgeTime { get; private set; } = -10f;
    public float LastParryTime { get; private set; } = -10f;
    public float LastBlockTime { get; private set; } = -10f;
    public float LastGuardBreakTime { get; private set; } = -10f;
    public float LastExecutionTime { get; private set; } = -10f;
    public int LastStrikeHits { get; private set; }
    public int LastStrikeDamage { get; private set; }
    public string LastStrikeName { get; private set; } = "";
    public int ComboLength { get { return Moves.light.Length; } }

    public int ProfileLevel { get { var m = RogueliteGameManager.Instance; return m != null && m.Profile != null ? Mathf.Max(1, m.Profile.level) : 1; } }
    public bool AbilityUnlocked { get { return TrainingUnlockAll || ProfileLevel >= RogueliteMovesets.AbilityUnlockLevel; } }
    public bool UltimateUnlocked { get { return TrainingUnlockAll || ProfileLevel >= RogueliteMovesets.UltimateUnlockLevel; } }
    public bool UltimateReady { get { return UltimateUnlocked && UltimateCharge >= 100f; } }

    public Moveset Moves
    {
        get
        {
            string w = Stats != null ? Stats.weaponBaseId : RogueliteItems.StarterWeaponId;
            if (moves == null || movesWeapon != w) { moves = RogueliteMovesets.For(w); movesWeapon = w; }
            return moves;
        }
    }

    // ------------------------------------------------------------------ private state
    private Moveset moves; private string movesWeapon;
    private float lightBufferUntil = -1f, heavyReleaseBufferUntil = -1f;
    private bool heavyHeld, retreatHeld, parryArmed;
    private bool debugGuardHold, debugHeavyHold;   // test seams: keep the guard / heavy key 'held' without real input
    private float lastGuardEnd = -10f;
    private MoveSpec pendingMove; private string pendingKind; private float pendingAt, pendingMult; private RogueliteEnemy pendingTarget;
    private float chargeStart;
    private float actionLockUntil, stunnedUntil, executeUntil;
    private float lastRecovery = 0.45f;
    private Vector3 driveVelocity; private float driveUntil;
    private System.Action abilityTick; private float abilityStart; private bool superArmour;
    private float abilityReadyAt;
    private float counterUntilReal, riposteUntilReal;
    private bool plungePending;
    private readonly HashSet<RogueliteEnemy> abilityStruck = new HashSet<RogueliteEnemy>();
    private static readonly Collider[] combatBuffer = new Collider[48];

    private bool Grounded { get { return controller != null && controller.isGrounded; } }

    private void Emit(string kind, MoveSpec move, float windup = 0f, RogueliteEnemy target = null)
    {
        ActionSerial++;
        ActionKind = kind; ActionMove = move; ActionStartTime = Time.time; ActionWindup = windup; ActionTarget = target;
    }

    private bool CanAct()
    {
        return health > 0 && !IsStunned && !IsExecuting && abilityTick == null && pendingMove == null && !IsCharging && Time.time >= actionLockUntil && !plungePending;
    }

    // ================================================================== input (called from Update)
    private void CombatInput(bool uiMode, Vector3 move, float forwardAxis)
    {
        if (uiMode)
        {
            if (IsGuarding) EndGuard();
            if (heavyHeld) { heavyHeld = false; if (IsCharging) ReleaseCharge(); }
            return;
        }
        bool rmbGuard = RogueliteSettings.RightMouseGuard;
        bool guardKey = debugGuardHold || Input.GetKey(KeyCode.V) || (rmbGuard && Input.GetMouseButton(1));
        bool dodgeKey = Input.GetKeyDown(KeyCode.LeftControl) || (!rmbGuard && Input.GetMouseButtonDown(1));
        retreatHeld = forwardAxis < -0.5f;

        if (dodgeKey && !IsExecuting && !IsStunned && (abilityTick == null))
        {
            if (IsGuarding) EndGuard();
            CancelWindup();
            TryDodge(move);
        }

        if (guardKey && !IsGuarding && health > 0 && !IsExecuting && !IsStunned && abilityTick == null && !IsCharging) StartGuard();
        else if (!guardKey && IsGuarding) EndGuard();

        if (Input.GetMouseButtonDown(0)) lightBufferUntil = Time.time + InputBufferTime;

        if (Input.GetKeyDown(KeyCode.R)) { heavyHeld = true; if (CanAct() && attackCooldown <= 0f && !IsDodging) BeginHeavy(); else heavyReleaseBufferUntil = Time.time + InputBufferTime; }
        if (heavyHeld && !debugHeavyHold && !Input.GetKey(KeyCode.R)) { heavyHeld = false; if (IsCharging) ReleaseCharge(); }

        if (Input.GetKeyDown(KeyCode.Q)) TryAbility();
        if (Input.GetKeyDown(KeyCode.X)) TryUltimate();
        if (Input.GetKeyDown(KeyCode.F)) DrinkFlask();
        if (Input.GetKeyDown(KeyCode.E)) { if (!TryExecution()) Interact(); }
    }

    /// <summary>Per-frame combat update: buffered inputs, wind-ups, charge, abilities, plunge landing, guard stamina.</summary>
    private void CombatTick(float dt)
    {
        if (health <= 0) { if (IsGuarding) EndGuard(); pendingMove = null; IsCharging = false; abilityTick = null; return; }

        // buffered light press: fires the moment the previous action allows it
        if (lightBufferUntil > Time.time && attackCooldown <= 0f && !IsDodging && CanAct())
        {
            lightBufferUntil = -1f;
            if (IsGuarding) EndGuard();
            LightInput();
        }
        // buffered heavy press
        if (heavyReleaseBufferUntil > Time.time && attackCooldown <= 0f && !IsDodging && CanAct())
        {
            heavyReleaseBufferUntil = -1f;
            if (IsGuarding) EndGuard();
            BeginHeavy();
        }

        // wind-up strikes (heavy, dash, counters, executions)
        if (pendingMove != null && Time.time >= pendingAt)
        {
            MoveSpec m = pendingMove; string kind = pendingKind; float mult = pendingMult; RogueliteEnemy tgt = pendingTarget;
            pendingMove = null; pendingTarget = null;
            if (kind == "heavy" && heavyHeld && Moves.charged != null) { BeginCharge(); }
            else if (kind == "execute") ExecutionStrike(tgt, m, mult);
            else Strike(kind, m, mult);
        }

        // charging: hold R, release (or reach full charge plus a short hold) to strike
        if (IsCharging)
        {
            ChargeLevel = Mathf.Clamp01((Time.time - chargeStart) / Mathf.Max(0.1f, Moves.chargeTime));
            if (Time.time - chargeStart > Moves.chargeTime + 0.45f) ReleaseCharge();
        }

        // plunge: diving strike lands with the ground
        if (plungePending && (Grounded || transform.position.y < killPlaneY + 1f))
        {
            plungePending = false;
            Strike("plunge", Moves.plunge, Moves.plunge.mult);
        }

        if (abilityTick != null) abilityTick();

        if (IsGuarding) staminaDelay = Mathf.Max(staminaDelay, 0.25f);   // no stamina regeneration behind the guard
    }

    /// <summary>Movement multiplier while guarding, winding up, charging or executing.</summary>
    private float CombatMoveScale()
    {
        if (IsExecuting || IsStunned) return 0f;
        if (IsCharging) return 0.3f;
        if (pendingMove != null) return 0.25f;
        if (IsGuarding) return GuardMoveScale;
        if (abilityTick != null && Moves.ability != null && Moves.ability.id == "blade_storm") return 0.6f;
        if (Time.time < actionLockUntil) return 0.35f;
        return 1f;
    }

    private bool CombatDrive(out Vector3 v)
    {
        v = driveVelocity;
        return Time.time < driveUntil;
    }

    // ================================================================== light family
    private void LightInput()
    {
        Moveset mv = Moves;
        if (RiposteReady) { riposteUntilReal = 0f; StrikeWithWindup("riposte", mv.riposte, mv.riposte.mult, 0.06f); return; }
        if (CounterReady) { counterUntilReal = 0f; StrikeWithWindup("counter", mv.counter, mv.counter.mult, 0.08f); return; }
        if (!Grounded && velocity.y < -1f && HeightAboveGround() > 1.1f)
        {
            plungePending = true; velocity.y = -16f;
            Emit("plunge_start", mv.plunge);
            return;
        }
        if (IsSprinting || Time.time - dodgeEnd < 0.3f) { StrikeWithWindup("dash", mv.dash, mv.dash.mult, 0.1f); return; }
        if (retreatHeld) { Strike("retreat", mv.retreat, mv.retreat.mult); attackCooldown = (Stats != null ? Stats.swingTime : 0.45f) * mv.retreat.recovery; return; }
        Attack();
    }

    private float HeightAboveGround()
    {
        RaycastHit hit;
        return Physics.Raycast(transform.position + Vector3.up * 0.2f, Vector3.down, out hit, 30f, Physics.AllLayers, QueryTriggerInteraction.Ignore) ? hit.distance - 0.2f : 30f;
    }

    private void StrikeWithWindup(string kind, MoveSpec m, float mult, float windup)
    {
        PlayerStats st = Stats ?? RogueliteItems.ComputeStats(new PlayerProfileData());
        if (Stamina < st.attackStaminaCost * 0.5f) { Exhausted = true; return; }
        AimAssist(40f, st.range + 2f);
        pendingMove = m; pendingKind = kind; pendingMult = mult; pendingAt = Time.time + windup; pendingTarget = null;
        if (m.lunge > 0f) Drive(transform.forward * (m.lunge / Mathf.Max(windup + 0.08f, 0.05f)), windup + 0.08f);
        attackCooldown = st.swingTime * m.recovery;
        Emit(kind, m, windup);
    }

    // ================================================================== heavy and charged
    private void BeginHeavy()
    {
        Moveset mv = Moves;
        if (mv.heavy == null || !CanAct()) return;
        PlayerStats st = Stats ?? RogueliteItems.ComputeStats(new PlayerProfileData());
        if (Stamina < st.attackStaminaCost * mv.heavy.stamina * 0.5f) { Exhausted = true; RogueliteFeedback.Popup(transform.position + Vector3.up * 2.2f, "Too tired", new Color(.8f, .8f, .8f)); return; }
        AimAssist(35f, st.range + 1.5f);
        float windup = Mathf.Max(0.12f, mv.heavy.windup);
        pendingMove = mv.heavy; pendingKind = "heavy"; pendingMult = mv.heavy.mult; pendingAt = Time.time + windup; pendingTarget = null;
        attackCooldown = windup + st.swingTime * mv.heavy.recovery;
        Emit("heavy", mv.heavy, windup);
    }

    private void BeginCharge()
    {
        IsCharging = true; chargeStart = Time.time; ChargeLevel = 0f;
        Emit("charge", Moves.charged, Moves.chargeTime);
    }

    private void ReleaseCharge()
    {
        if (!IsCharging) return;
        IsCharging = false;
        Moveset mv = Moves;
        float c = Mathf.Clamp01((Time.time - chargeStart) / Mathf.Max(0.1f, mv.chargeTime));
        ChargeLevel = c;
        float mult = Mathf.Lerp(mv.chargeMinMult, mv.chargeMaxMult, c);
        MoveSpec m = mv.charged.Clone();
        m.poise *= Mathf.Lerp(0.7f, 1.2f, c);
        if (c >= 0.99f) { m.radial = m.radial || mv.weapon == "warhammer"; m.hitStop *= 1.2f; }
        PlayerStats st = Stats ?? RogueliteItems.ComputeStats(new PlayerProfileData());
        attackCooldown = st.swingTime * m.recovery;
        Strike("charged", m, mult);
    }

    private void CancelWindup()
    {
        if (pendingMove != null && pendingKind != "execute") pendingMove = null;
        if (IsCharging) { IsCharging = false; ChargeLevel = 0f; Emit("cancel", null); }
    }

    // ================================================================== strikes
    /// <summary>
    /// Light combo strike with the equipped weapon (the P1 rule kept: the hit lands on the press). Each weapon has its own
    /// chain (longsword 4, daggers 5, spear/greataxe/warhammer 3); every step scales the weapon damage, reach and poise.
    /// The starter Runed Longsword keeps the P1 numbers on its opening strikes: 35 damage, 0.45 s, 2.4 m reach.
    /// </summary>
    private void Attack()
    {
        PlayerStats st = Stats ?? RogueliteItems.ComputeStats(new PlayerProfileData());
        if (Stamina < st.attackStaminaCost * 0.5f) { Exhausted = true; return; }
        Moveset mv = Moves;
        int len = mv.light.Length;
        ComboStep = Time.time - lastComboTime < lastRecovery + 0.45f ? (ComboStep % len) + 1 : 1;
        lastComboTime = Time.time;
        MoveSpec m = mv.light[ComboStep - 1];
        AimAssist(30f, st.range + 1.2f);
        Strike("light", m, m.mult);
        lastRecovery = st.swingTime * m.recovery;
        attackCooldown = lastRecovery;
    }

    /// <summary>Applies one strike: damage, poise, knock-back, feedback. Returns the number of enemies hit.</summary>
    private int Strike(string kind, MoveSpec m, float mult)
    {
        PlayerStats st = Stats ?? RogueliteItems.ComputeStats(new PlayerProfileData());
        swingTime = Time.time;
        LastAttackTime = Time.time;
        if (attackCooldown <= 0f) attackCooldown = st.swingTime * m.recovery;
        Stamina = Mathf.Max(0f, Stamina - st.attackStaminaCost * m.stamina);
        staminaDelay = 0.45f;
        int damage = Mathf.Max(1, Mathf.RoundToInt(st.damage * mult));
        float range = st.range * m.rangeMul;
        float arc = m.radial ? 360f : (m.arc > 0f ? m.arc : st.arc);
        float minFacing = Mathf.Cos(arc * 0.5f * Mathf.Deg2Rad);
        RogueliteAudio.Play(st.swingTime > .6f || m.mult >= 1.8f ? "swing_heavy" : "swing", transform.position, .55f);
        if (kind != "dash" && kind != "counter" && kind != "riposte" && m.lunge != 0f) Drive(transform.forward * (m.lunge / 0.14f), 0.14f);
        if (kind != "dash" && kind != "counter" && kind != "riposte" && kind != "heavy") Emit(kind, m);

        Vector3 origin = transform.position + Vector3.up * 1.1f;
        int count = Physics.OverlapSphereNonAlloc(origin, range + 0.4f, attackBuffer, Physics.AllLayers, QueryTriggerInteraction.Ignore);
        var struck = new HashSet<RogueliteEnemy>();
        for (int i = 0; i < count; i++)
        {
            Collider col = attackBuffer[i];
            attackBuffer[i] = null;
            if (col == null) continue;
            RogueliteEnemy enemy = col.GetComponentInParent<RogueliteEnemy>();
            if (enemy == null || struck.Contains(enemy)) continue;
            Vector3 flat = col.bounds.ClosestPoint(origin) - origin;
            flat.y = 0f;
            float distance = flat.magnitude;
            if (distance > range) continue;
            float facing = distance > 0.05f ? Vector3.Dot(transform.forward, flat / distance) : 1f;
            if (!m.radial && facing < minFacing) continue;
            struck.Add(enemy);
            Vector3 push = enemy.transform.position - transform.position; push.y = 0f;
            HitEnemy(enemy, damage, m.poise * Moves.poisePower, m.radial ? push : transform.forward, st.knockback * m.knock - 0.6f);
        }
        LastStrikeHits = struck.Count; LastStrikeDamage = damage; LastStrikeName = m.name;
        if (struck.Count > 0)
        {
            RogueliteAudio.Play("hit", transform.position + transform.forward, .8f);
            RogueliteFollowCamera.Shake(m.shake + Mathf.Min(damage, 90f) * 0.0012f, 0.08f + m.shake * 0.3f);
            RogueliteFeedback.HitStop(m.hitStop);
        }
        if (m.fx == "slam" && Application.isPlaying) RogueliteCombatFX.Slam(transform.position + transform.forward * (m.radial ? 0f : range * 0.55f), m.radial ? range : range * 0.6f, kind == "charged" || kind == "plunge");
        return struck.Count;
    }

    /// <summary>Damage, poise and push on one enemy; charges the ultimate.</summary>
    private void HitEnemy(RogueliteEnemy enemy, int damage, float poise, Vector3 pushDir, float pushExtra)
    {
        if (enemy == null) return;
        enemy.TakeDamage(damage);
        if (enemy != null && !enemy.IsResolved)
        {
            if (poise > 0f) enemy.ApplyPoiseDamage(poise);
            if (pushExtra > 0f) enemy.Knockback(pushDir, pushExtra);
        }
        AddUltimate(Mathf.Min(12f, damage * 0.1f));
        if (Application.isPlaying) RogueliteCombatFX.Impact(enemy.transform.position + Vector3.up * 1.2f, transform.forward, damage);
    }

    private void AddUltimate(float amount)
    {
        if (!UltimateUnlocked) return;
        UltimateCharge = Mathf.Min(100f, UltimateCharge + amount * (TrainingUnlockAll ? 3f : 1f));
    }

    /// <summary>Soft lock-on: turns the hero up to maxAngle degrees toward the nearest enemy in front, so strikes connect.</summary>
    private void AimAssist(float maxAngle, float reach)
    {
        RogueliteEnemy best = null; float bestScore = float.MaxValue;
        int n = Physics.OverlapSphereNonAlloc(transform.position + Vector3.up, reach, combatBuffer, Physics.AllLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            var e = combatBuffer[i] != null ? combatBuffer[i].GetComponentInParent<RogueliteEnemy>() : null;
            combatBuffer[i] = null;
            if (e == null || e.IsResolved) continue;
            Vector3 d = e.transform.position - transform.position; d.y = 0f;
            float ang = Vector3.Angle(transform.forward, d);
            if (ang > maxAngle + 25f) continue;
            float score = d.magnitude + ang * 0.03f;
            if (score < bestScore) { bestScore = score; best = e; }
        }
        if (best == null) return;
        Vector3 to = best.transform.position - transform.position; to.y = 0f;
        if (to.sqrMagnitude < 0.01f) return;
        float target = Quaternion.LookRotation(to).eulerAngles.y;
        float delta = Mathf.Clamp(Mathf.DeltaAngle(yaw, target), -maxAngle, maxAngle);
        yaw += delta;
        transform.rotation = Quaternion.Euler(0, yaw, 0);
    }

    private void Drive(Vector3 velocityWorld, float seconds)
    {
        driveVelocity = velocityWorld; driveVelocity.y = 0f;
        driveUntil = Time.time + seconds;
    }

    // ================================================================== guard, parry, block
    private void StartGuard()
    {
        IsGuarding = true;
        GuardStartTime = Time.time;
        parryArmed = Time.time - lastGuardEnd > ParryRearmDelay;
        CancelWindup();
        Emit("guard", null);
    }

    private void EndGuard()
    {
        if (!IsGuarding) return;
        IsGuarding = false;
        lastGuardEnd = Time.time;
        Emit("guard_end", null);
    }

    /// <summary>
    /// Enemy melee hits go through here (P5). Without guard or dodge it is exactly TakeDamage. Dodging through the hit is
    /// invulnerable as before; a dodge started within PerfectDodgeWindow of the hit is a perfect dodge (slow motion, counter).
    /// Guarding in front blocks most of the damage at a stamina cost; guarding within the weapon's parry window parries:
    /// no damage, the attacker is staggered and a riposte opens. Unblockable attacks (boss slams) can only be dodged.
    /// </summary>
    public HitResult ReceiveMeleeAttack(RogueliteEnemy source, int amount, bool unblockable = false, bool parryable = true)
    {
        if (health <= 0) return HitResult.Ignored;
        Vector3 from = source != null ? source.transform.position : transform.position - transform.forward;
        float sinceDodge = Time.time - LastDodgeTime;
        if (sinceDodge <= DodgeDuration + 0.06f && sinceDodge >= 0f)
        {
            if (sinceDodge <= PerfectDodgeWindow) { PerfectDodge(source); return HitResult.PerfectDodge; }
            if (IsInvulnerable) return HitResult.Dodged;
        }
        if (IsInvulnerable) return HitResult.Ignored;
        Vector3 to = from - transform.position; to.y = 0f;
        bool front = to.sqrMagnitude < 0.01f || Vector3.Dot(transform.forward, to.normalized) > 0.05f;
        if (IsGuarding && front && !unblockable)
        {
            if (parryable && ParryActive) { Parry(source); return HitResult.Parried; }
            Block(source, amount, from);
            return HitResult.Blocked;
        }
        TakeDamage(amount, from);
        return HitResult.Hit;
    }

    /// <summary>Projectiles: blocked by a guard in front (no parry), dodged through, otherwise TakeDamage.</summary>
    public HitResult ReceiveRangedAttack(Vector3 from, int amount)
    {
        if (health <= 0) return HitResult.Ignored;
        if (IsInvulnerable) return IsDodging ? HitResult.Dodged : HitResult.Ignored;
        Vector3 to = from - transform.position; to.y = 0f;
        if (IsGuarding && (to.sqrMagnitude < 0.01f || Vector3.Dot(transform.forward, to.normalized) > 0.05f)) { Block(null, amount, from); return HitResult.Blocked; }
        TakeDamage(amount, from);
        return HitResult.Hit;
    }

    private void PerfectDodge(RogueliteEnemy source)
    {
        LastPerfectDodgeTime = Time.time;
        counterUntilReal = Time.time + CounterWindow;
        invulnerableUntil = Mathf.Max(invulnerableUntil, Time.time + 0.35f);
        Stamina = Mathf.Min(MaxStamina, Stamina + 20f);
        if (Stats != null && DashCharges < Stats.dashCharges) DashCharges++;
        AddUltimate(15f);
        Emit("perfect_dodge", null, 0f, source);
        if (!Application.isPlaying) return;
        RogueliteHitStop.SlowMotion(0.3f, 0.45f);
        RogueliteAudio.Play("perfect", transform.position, 1f);
        RogueliteFeedback.Popup(transform.position + Vector3.up * 2.3f, "PERFECT DODGE", new Color(.55f, .9f, 1f), .06f);
        RogueliteCombatFX.Flash(transform.position + Vector3.up * 1f, new Color(.5f, .85f, 1f), 2.4f);
    }

    private void Parry(RogueliteEnemy source)
    {
        LastParryTime = Time.time;
        riposteUntilReal = Time.time + RiposteWindow;
        invulnerableUntil = Mathf.Max(invulnerableUntil, Time.time + 0.2f);
        AddUltimate(18f);
        if (source != null) source.Stagger(source.archetype == EnemyArchetype.Boss ? 1.5f : 2.1f, true);
        Emit("parry", null, 0f, source);
        if (!Application.isPlaying) return;
        RogueliteFeedback.HitStop(0.1f);
        RogueliteFollowCamera.Shake(0.14f, 0.1f);
        RogueliteAudio.Play("parry", transform.position + transform.forward, 1f);
        RogueliteFeedback.Popup(transform.position + Vector3.up * 2.3f, "PARRY", new Color(1f, .85f, .4f), .06f);
        RogueliteCombatFX.Sparks(transform.position + Vector3.up * 1.25f + transform.forward * 0.6f, transform.forward, 26);
    }

    private void Block(RogueliteEnemy source, int amount, Vector3 from)
    {
        Moveset mv = Moves;
        LastBlockTime = Time.time;
        Stamina = Mathf.Max(0f, Stamina - amount * mv.guardStaminaPerDamage * 2.2f);
        staminaDelay = 0.7f;
        int dealt = Mathf.Max(1, Mathf.RoundToInt(amount * (1f - mv.guardReduction)));
        if (Stamina <= 0f)
        {
            // Guard broken: stunned and open.
            LastGuardBreakTime = Time.time;
            IsGuarding = false; lastGuardEnd = Time.time;
            stunnedUntil = Time.time + 0.85f;
            Exhausted = true;
            dealt = Mathf.Max(1, Mathf.RoundToInt(amount * (1f - mv.guardReduction * 0.5f)));
            Emit("guardbreak", null, 0f, source);
            if (Application.isPlaying) RogueliteFeedback.Popup(transform.position + Vector3.up * 2.3f, "GUARD BROKEN", new Color(1f, .45f, .3f), .06f);
        }
        else Emit("block", null, 0f, source);
        blockingHit = true;
        TakeDamage(dealt, from);
        blockingHit = false;
        if (Application.isPlaying)
        {
            RogueliteAudio.Play(Time.time - LastGuardBreakTime < 0.05f ? "guardbreak" : "block", transform.position + transform.forward, .7f);
            RogueliteCombatFX.Sparks(transform.position + Vector3.up * 1.2f + transform.forward * 0.55f, transform.forward, 10);
        }
    }

    private bool blockingHit;

    /// <summary>Called by TakeDamage: a real hit interrupts wind-ups, charging and guard (not super-armoured actions).</summary>
    private void OnHurtInterrupt()
    {
        if (blockingHit) return;
        if (superArmour || IsExecuting) return;
        if ((pendingMove != null || IsCharging) && Moves.heavyArmour) return;
        if (pendingMove != null && pendingKind != "execute") pendingMove = null;
        if (IsCharging) { IsCharging = false; ChargeLevel = 0f; }
        plungePending = false;
    }

    // ================================================================== executions
    /// <summary>The staggered enemy E would execute right now, or null.</summary>
    public RogueliteEnemy ExecutionCandidate()
    {
        RogueliteEnemy best = null; float bestD = float.MaxValue;
        int n = Physics.OverlapSphereNonAlloc(transform.position + Vector3.up, ExecutionRange + 0.6f, combatBuffer, Physics.AllLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            var e = combatBuffer[i] != null ? combatBuffer[i].GetComponentInParent<RogueliteEnemy>() : null;
            combatBuffer[i] = null;
            if (e == null || !e.CanBeExecuted) continue;
            Vector3 d = e.transform.position - transform.position; d.y = 0f;
            if (d.magnitude > ExecutionRange) continue;
            float score = d.magnitude - Vector3.Dot(transform.forward, d.normalized);
            if (score < bestD) { bestD = score; best = e; }
        }
        return best;
    }

    public bool TryExecution()
    {
        if (health <= 0 || IsExecuting || abilityTick != null || IsStunned) return false;
        RogueliteEnemy e = ExecutionCandidate();
        if (e == null) return false;
        if (IsGuarding) EndGuard();
        CancelWindup();
        Vector3 to = e.transform.position - transform.position; to.y = 0f;
        if (to.sqrMagnitude > 0.01f) { yaw = Quaternion.LookRotation(to).eulerAngles.y; transform.rotation = Quaternion.Euler(0, yaw, 0); }
        MoveSpec m = Moves.execution;
        float windup = 0.5f;
        executeUntil = Time.time + windup + 0.55f;
        invulnerableUntil = Mathf.Max(invulnerableUntil, executeUntil + 0.1f);
        e.HoldForExecution(windup + 0.7f);
        pendingMove = m; pendingKind = "execute"; pendingMult = e.archetype == EnemyArchetype.Boss ? m.mult * 0.6f : m.mult; pendingAt = Time.time + windup; pendingTarget = e;
        attackCooldown = windup + 0.55f;
        Emit("execute", m, windup, e);
        if (Application.isPlaying) RogueliteFollowCamera.Kick(transform.forward, 0.1f);
        return true;
    }

    private void ExecutionStrike(RogueliteEnemy e, MoveSpec m, float mult)
    {
        LastExecutionTime = Time.time;
        LastAttackTime = Time.time; swingTime = Time.time;
        if (e == null || e.IsResolved) return;
        PlayerStats st = Stats ?? RogueliteItems.ComputeStats(new PlayerProfileData());
        int damage = Mathf.Max(1, Mathf.RoundToInt(st.damage * mult));
        LastStrikeHits = 1; LastStrikeDamage = damage; LastStrikeName = m.name;
        AddUltimate(20f);
        HitEnemy(e, damage, 0f, transform.forward, st.knockback * 1.5f);
        if (!Application.isPlaying) return;
        RogueliteFeedback.HitStop(m.hitStop);
        RogueliteHitStop.SlowMotion(0.45f, 0.3f);
        RogueliteFollowCamera.Shake(m.shake, 0.18f);
        RogueliteAudio.Play("execute", transform.position, 1f);
        RogueliteFeedback.Popup(transform.position + Vector3.up * 2.4f, "EXECUTION", new Color(1f, .5f, .35f), .065f);
    }

    // ================================================================== ability (Q) and ultimate (X)
    public bool TryAbility()
    {
        AbilitySpec a = Moves.ability;
        if (a == null || health <= 0) return false;
        if (!AbilityUnlocked) { if (Application.isPlaying) RogueliteFeedback.Popup(transform.position + Vector3.up * 2.2f, a.name + " unlocks at level " + RogueliteMovesets.AbilityUnlockLevel, Color.gray); return false; }
        if (AbilityCooldownLeft > 0f || !CanAct() || IsDodging) return false;
        if (Stamina < a.stamina) { Exhausted = true; if (Application.isPlaying) RogueliteFeedback.Popup(transform.position + Vector3.up * 2.2f, "Too tired", new Color(.8f, .8f, .8f)); return false; }
        if (IsGuarding) EndGuard();
        Stamina -= a.stamina; staminaDelay = 0.6f;
        abilityReadyAt = Time.time + a.cooldown;
        abilityStart = Time.time;
        abilityStruck.Clear();
        AimAssist(30f, 6f);
        LastAttackTime = Time.time;
        PlayerStats st = Stats ?? RogueliteItems.ComputeStats(new PlayerProfileData());
        int damage = Mathf.Max(1, Mathf.RoundToInt(st.damage * a.mult));
        float poise = a.poise * Moves.poisePower;
        superArmour = true;
        Vector3 dir = transform.forward;
        switch (a.id)
        {
            case "shadow_dash":
                invulnerableUntil = Mathf.Max(invulnerableUntil, Time.time + a.duration + 0.12f);
                Drive(dir * a.speed, a.duration);
                abilityTick = () => { PathHits(a.radius, damage, poise, dir, 1f); EndAbilityAfter(a.duration); };
                break;
            case "piercing_lunge":
                abilityTick = () =>
                {
                    float t = Time.time - abilityStart;
                    if (t >= 0.16f && t < 0.16f + Time.deltaTime + 0.001f) Drive(dir * a.speed, a.duration);
                    if (t >= 0.16f) PathHits(a.radius, damage, poise, dir, 2f);
                    EndAbilityAfter(a.duration + 0.16f);
                };
                break;
            case "blade_storm":
                float nextTick = 0f;
                abilityTick = () =>
                {
                    float t = Time.time - abilityStart;
                    if (t >= nextTick) { nextTick += 0.25f; abilityStruck.Clear(); AreaHits(transform.position, a.radius, damage, poise, 1.2f); if (Application.isPlaying) RogueliteAudio.Play("swing", transform.position, .45f); }
                    EndAbilityAfter(a.duration);
                };
                break;
            case "ground_slam":
                velocity.y = 5.5f;
                abilityTick = () =>
                {
                    float t = Time.time - abilityStart;
                    if (t >= a.duration * 0.8f && abilityStruck.Count == 0 && abilityTick != null)
                    {
                        abilityStruck.Add(null);
                        velocity.y = -12f;
                        AreaHits(transform.position, a.radius, damage, poise, 4f);
                        if (Application.isPlaying) { RogueliteCombatFX.Slam(transform.position, a.radius, true); RogueliteFollowCamera.Shake(0.35f, 0.3f); RogueliteFeedback.HitStop(0.09f); RogueliteAudio.Play("slam", transform.position, 1f); }
                    }
                    EndAbilityAfter(a.duration);
                };
                break;
            default: // shield_charge
                Drive(dir * a.speed, a.duration);
                abilityTick = () => { PathHits(a.radius, damage, poise, dir, 3.5f); EndAbilityAfter(a.duration); };
                break;
        }
        Emit("ability", null, a.duration);
        if (Application.isPlaying) RogueliteAudio.Play("ability", transform.position, .9f);
        return true;
    }

    private void EndAbilityAfter(float duration)
    {
        if (Time.time - abilityStart < duration) return;
        abilityTick = null; superArmour = false;
        actionLockUntil = Time.time + 0.12f;
        attackCooldown = Mathf.Max(attackCooldown, 0.12f);
    }

    /// <summary>Hits enemies touching the hero's path (dashes, charges, lunges), each once per use.</summary>
    private void PathHits(float radius, int damage, float poise, Vector3 dir, float push)
    {
        int n = Physics.OverlapSphereNonAlloc(transform.position + Vector3.up + dir * 0.6f, radius + 0.4f, combatBuffer, Physics.AllLayers, QueryTriggerInteraction.Ignore);
        int hits = 0;
        for (int i = 0; i < n; i++)
        {
            var e = combatBuffer[i] != null ? combatBuffer[i].GetComponentInParent<RogueliteEnemy>() : null;
            combatBuffer[i] = null;
            if (e == null || e.IsResolved || abilityStruck.Contains(e)) continue;
            abilityStruck.Add(e); hits++;
            Vector3 side = e.transform.position - transform.position; side.y = 0f;
            HitEnemy(e, damage, poise, (dir + side.normalized * 0.6f).normalized, push);
        }
        if (hits > 0) { LastStrikeHits = abilityStruck.Count; LastStrikeDamage = damage; LastStrikeName = Moves.ability.name; if (Application.isPlaying) { RogueliteFeedback.HitStop(0.05f); RogueliteFollowCamera.Shake(0.12f, 0.1f); RogueliteAudio.Play("hit", transform.position, .8f); } }
    }

    private int AreaHits(Vector3 centre, float radius, int damage, float poise, float push)
    {
        int n = Physics.OverlapSphereNonAlloc(centre + Vector3.up, radius + 0.6f, combatBuffer, Physics.AllLayers, QueryTriggerInteraction.Ignore);
        var hit = new HashSet<RogueliteEnemy>();
        for (int i = 0; i < n; i++)
        {
            var e = combatBuffer[i] != null ? combatBuffer[i].GetComponentInParent<RogueliteEnemy>() : null;
            combatBuffer[i] = null;
            if (e == null || e.IsResolved || hit.Contains(e)) continue;
            Vector3 d = e.transform.position - centre; d.y = 0f;
            if (d.magnitude > radius + 0.5f) continue;
            hit.Add(e);
            HitEnemy(e, damage, poise, d.sqrMagnitude > 0.01f ? d.normalized : transform.forward, push);
        }
        if (hit.Count > 0) { LastStrikeHits = hit.Count; LastStrikeDamage = damage; }
        return hit.Count;
    }

    public bool TryUltimate()
    {
        AbilitySpec u = Moves.ultimate;
        if (u == null || health <= 0) return false;
        if (!UltimateUnlocked) { if (Application.isPlaying) RogueliteFeedback.Popup(transform.position + Vector3.up * 2.2f, u.name + " unlocks at level " + RogueliteMovesets.UltimateUnlockLevel, Color.gray); return false; }
        if (UltimateCharge < 100f) { if (Application.isPlaying) RogueliteFeedback.Popup(transform.position + Vector3.up * 2.2f, "Ultimate " + Mathf.FloorToInt(UltimateCharge) + "%", new Color(.75f, .8f, .9f)); return false; }
        if (!CanAct() || IsDodging) return false;
        if (IsGuarding) EndGuard();
        UltimateCharge = 0f;
        abilityStart = Time.time; abilityStruck.Clear();
        superArmour = true;
        invulnerableUntil = Mathf.Max(invulnerableUntil, Time.time + u.duration + 0.25f);
        PlayerStats st = Stats ?? RogueliteItems.ComputeStats(new PlayerProfileData());
        int damage = Mathf.Max(1, Mathf.RoundToInt(st.damage * u.mult));
        float poise = u.poise;
        Vector3 dir = transform.forward;
        LastAttackTime = Time.time;
        if (u.id == "thousand_cuts")
        {
            float next = 0.1f; int cuts = 0;
            abilityTick = () =>
            {
                float t = Time.time - abilityStart;
                if (t >= next && cuts < 6) { next += 0.17f; cuts++; AreaHits(transform.position, u.radius, damage, poise / 6f, 0.6f); if (Application.isPlaying) RogueliteAudio.Play("swing", transform.position, .6f); }
                EndAbilityAfter(u.duration);
            };
        }
        else
        {
            bool fired = false;
            abilityTick = () =>
            {
                float t = Time.time - abilityStart;
                if (!fired && t >= u.duration * 0.75f)
                {
                    fired = true;
                    if (u.id == "heaven_pierce") LineHits(transform.position, dir, u.radius, 1.4f, damage, poise);
                    else AreaHits(transform.position, u.radius, damage, poise, 6f);
                    if (Application.isPlaying)
                    {
                        RogueliteCombatFX.Shockwave(transform.position, u.id == "heaven_pierce" ? 3f : u.radius, new Color(.55f, .8f, 1f));
                        RogueliteFollowCamera.Shake(0.45f, 0.35f); RogueliteFeedback.HitStop(0.12f); RogueliteAudio.Play("slam", transform.position, 1f);
                    }
                }
                EndAbilityAfter(u.duration);
            };
        }
        Emit("ultimate", null, u.duration);
        if (Application.isPlaying)
        {
            RogueliteFeedback.Popup(transform.position + Vector3.up * 2.5f, u.name.ToUpperInvariant(), new Color(.6f, .85f, 1f), .07f);
            RogueliteFollowCamera.Kick(-transform.forward, 0.15f);
        }
        return true;
    }

    private void LineHits(Vector3 from, Vector3 dir, float length, float halfWidth, int damage, float poise)
    {
        foreach (var e in FindObjectsOfType<RogueliteEnemy>())
        {
            if (e == null || e.IsResolved) continue;
            Vector3 d = e.transform.position - from; d.y = 0f;
            float along = Vector3.Dot(d, dir);
            if (along < 0f || along > length) continue;
            if ((d - dir * along).magnitude > halfWidth + 0.55f) continue;
            HitEnemy(e, damage, poise, dir, 4f);
        }
    }

    /// <summary>Execution prompt for the HUD ("[E] Execute"), or null.</summary>
    private string CombatPrompt()
    {
        if (health <= 0) return null;
        return ExecutionCandidate() != null ? "[E] Execute" : null;
    }

    /// <summary>Test seam (Proving Grounds and the P5 tests): fill the ultimate.</summary>
    public void DebugFillUltimate() { UltimateCharge = 100f; }
    /// <summary>Test seam: reset ability cooldown and combat windows.</summary>
    public void DebugResetCombat() { debugGuardHold = debugHeavyHold = false; abilityReadyAt = 0f; counterUntilReal = riposteUntilReal = 0f; stunnedUntil = executeUntil = actionLockUntil = 0f; pendingMove = null; IsCharging = false; abilityTick = null; superArmour = false; plungePending = false; if (IsGuarding) EndGuard(); }
    /// <summary>Test seam: hold or release the guard as the input would.</summary>
    public void DebugGuard(bool on) { debugGuardHold = on; if (on && !IsGuarding) StartGuard(); else if (!on && IsGuarding) EndGuard(); }
    /// <summary>Test seam: press (hold=true keeps R down) and release heavy as the input would.</summary>
    public void DebugHeavy(bool hold) { heavyHeld = hold; debugHeavyHold = hold; BeginHeavy(); }
    public void DebugReleaseHeavy() { debugHeavyHold = false; heavyHeld = false; if (IsCharging) ReleaseCharge(); }
    /// <summary>Test seam: a light press through the input buffer (LightInput chooses the strike).</summary>
    public void DebugPressLight(bool back = false) { retreatHeld = back; lightBufferUntil = Time.time + InputBufferTime; }
}
