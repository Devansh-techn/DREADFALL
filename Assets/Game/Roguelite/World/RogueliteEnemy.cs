using System;
using UnityEngine;

public class RogueliteEnemy : MonoBehaviour
{
    public const int RewardGold = 12;
    public const int RewardXp = 15;
    public const int AttackDamage = 8;

    public int health = 70;

    // ---- complete-game configuration (defaults = the P1 enemy, which the legacy corridor and the tests use)
    public EnemyArchetype archetype = EnemyArchetype.Grunt;
    public bool elite;
    public int attackDamage = AttackDamage;
    public int rewardGold = RewardGold;
    public int rewardXp = RewardXp;
    public int rewardShards;
    public string lootCode = "";
    public string displayName = "";
    /// <summary>The boss the HUD shows a health bar for (null when none is engaged).</summary>
    public static RogueliteEnemy ActiveBoss { get; private set; }
    public int Health { get { return health; } }
    public int MaxHealth { get { return maxHealth; } }
    public int BossPhase { get; private set; } = 1;
    /// <summary>Ground keep-out areas (chasms, lava) enemies never walk into. Filled by the level builder, cleared on rebuild.</summary>
    public static readonly System.Collections.Generic.List<Rect> KeepOut = new System.Collections.Generic.List<Rect>();
    /// <summary>Stable id of this reward source, assigned by RogueliteWorldBuilder (E:{room}:{n}). Same seed => same id after a resume.</summary>
    public string rewardId;
    public float speed = 2.1f;
    [Tooltip("The enemy notices the player within this distance (metres, measured on the ground plane).")]
    public float aggroRange = 11f;
    [Tooltip("The enemy gives up and walks home when the player is this far from its spawn point.")]
    public float leashRange = 20f;
    [Tooltip("The enemy starts an attack within this distance.")]
    public float attackRange = 1.9f;
    [Tooltip("Telegraph before a hit lands: the enemy glows, and the hit only lands if the player is still close.")]
    public float windupTime = 0.45f;

    private Transform target;
    private float attackTimer;
    private float windupTimer;
    private bool aggro;
    private Vector3 home;
    private int maxHealth;
    private float flashUntil;
    private Transform healthFill;
    private static readonly RaycastHit[] moveHits = new RaycastHit[8];

    // A defeated enemy whose reward was NOT granted (failed save, refused reward) is kept so the reward can be retried.
    private bool awaitingReward;
    private bool resolved;
    private Func<string, int, int, RewardOutcome> grantHook;
    private Action<GameObject> despawnHook;

    public bool AwaitingReward { get { return awaitingReward; } }

    // ---- P5 poise and stagger. Every hit wears poise down; at zero the enemy is staggered (cannot move or attack, its
    // wind-up or boss special is cancelled) and can be executed. A parry staggers immediately. Poise refills after 2.5 s.
    public float MaxPoise { get; private set; } = 45f;
    public float Poise { get; private set; } = 45f;
    public float StaggeredUntil { get; private set; } = -10f;
    public float LastStaggerTime { get; private set; } = -10f;
    public int StaggerCount { get; private set; }
    public bool IsStaggered { get { return Time.time < StaggeredUntil; } }
    public bool BeingExecuted { get { return Time.time < executionHoldUntil; } }
    public bool CanBeExecuted { get { return IsStaggered && !BeingExecuted && !resolved && !awaitingReward && health > 0; } }
    private float lastPoiseHit = -10f, executionHoldUntil = -10f, shownPoise = -1f;
    private Transform poiseFill;
    private GameObject specialMarker;

    public static float PoiseFor(EnemyArchetype type, bool isElite)
    {
        float p = type == EnemyArchetype.Brute ? 110f : type == EnemyArchetype.Skirmisher ? 35f : type == EnemyArchetype.Caster ? 30f : type == EnemyArchetype.Boss ? 260f : 45f;
        return isElite ? p * 1.5f : p;
    }

    public void ApplyPoiseDamage(float amount)
    {
        if (resolved || awaitingReward || amount <= 0f) return;
        lastPoiseHit = Time.time;
        if (IsStaggered) return;
        Poise -= amount;
        if (Poise <= 0f) Stagger(archetype == EnemyArchetype.Boss ? 2.2f : archetype == EnemyArchetype.Brute ? 2.4f : 2.6f, false);
    }

    /// <summary>Staggers the enemy for 'seconds': no movement or attacks, wind-up and boss special cancelled. Execution opens.</summary>
    public void Stagger(float seconds, bool parried)
    {
        if (resolved || awaitingReward) return;
        StaggeredUntil = Mathf.Max(StaggeredUntil, Time.time + seconds);
        LastStaggerTime = Time.time;
        StaggerCount++;
        Poise = MaxPoise;
        windupTimer = 0f;
        if (special != null) { special = null; SpecialKind = 0; }
        if (specialMarker != null) { Destroy(specialMarker); specialMarker = null; }
        attackTimer = Mathf.Max(attackTimer, 0.6f);
        aggro = true;
        if (!Application.isPlaying) return;
        RogueliteFeedback.Tint(gameObject, null);
        RogueliteFeedback.Popup(transform.position + Vector3.up * 2.9f, parried ? "STAGGERED" : "POISE BROKEN", new Color(1f, .8f, .35f), .055f);
    }

    /// <summary>Test seam: ends any stagger now.</summary>
    public void ClearStagger() { StaggeredUntil = -10f; executionHoldUntil = -10f; }

    /// <summary>Keeps the enemy helpless while the player's execution plays.</summary>
    public void HoldForExecution(float seconds)
    {
        executionHoldUntil = Time.time + seconds;
        StaggeredUntil = Mathf.Max(StaggeredUntil, executionHoldUntil);
    }
    // P3 animation hooks (read-only, presentation).
    public float LastHitTime { get; private set; } = -10f;
    public float LastAttackTime { get; private set; } = -10f;
    /// <summary>0..1 while the attack is being telegraphed, otherwise 0.</summary>
    public float WindupProgress { get { return windupTimer > 0f && windupTime > 0f ? 1f - windupTimer / windupTime : 0f; } }
    public bool IsResolved { get { return resolved; } }

    /// <summary>
    /// Test seam only. Production leaves both hooks unset: rewards go to RogueliteGameManager and the enemy is destroyed.
    /// The editor tests use it to drive the real defeat logic below against a RogueliteSession on an in-memory file system.
    /// </summary>
    public void SetRewardHooks(Func<string, int, int, RewardOutcome> grant, Action<GameObject> despawn)
    {
        grantHook = grant;
        despawnHook = despawn;
    }

    private void Awake()
    {
        maxHealth = Mathf.Max(1, health);
    }

    private void Start()
    {
        var p = GameObject.FindGameObjectWithTag("Player");
        if (p != null) target = p.transform;
        home = transform.position;
        poiseFill = transform.Find("HealthBar/HealthBarPoise");
        Transform fill = transform.Find("HealthBar/HealthBarFill");
        if (fill != null) healthFill = fill;
        UpdateHealthBar();
    }

    private void Update()
    {
        if (awaitingReward) return;   // defeated but unrewarded: stays in the world, harmless, until a retry succeeds
        if (target == null) return;

        Vector3 toPlayer = target.position - transform.position;
        toPlayer.y = 0f;
        float distance = toPlayer.magnitude;

        if (archetype == EnemyArchetype.Boss && distance <= aggroRange + 4f) ActiveBoss = this;
        if (Time.time - lastPoiseHit > 2.5f && Poise < MaxPoise) Poise = Mathf.Min(MaxPoise, Poise + MaxPoise * 0.4f * Time.deltaTime);
        if (poiseFill != null)
        {
            float pr = IsStaggered ? 0f : Mathf.Clamp01(Poise / Mathf.Max(1f, MaxPoise));
            if (Mathf.Abs(pr - shownPoise) > 0.005f) { shownPoise = pr; poiseFill.localScale = new Vector3(0.96f * pr, poiseFill.localScale.y, poiseFill.localScale.z); poiseFill.localPosition = new Vector3(-0.48f * (1f - pr), poiseFill.localPosition.y, poiseFill.localPosition.z); }
        }
        if (IsStaggered)
        {
            if (flashUntil > 0f && Time.time >= flashUntil) { flashUntil = 0f; RogueliteFeedback.Tint(gameObject, null); }
            return;
        }
        if (special != null) { special(); if (flashUntil > 0f && Time.time >= flashUntil) { flashUntil = 0f; RogueliteFeedback.Tint(gameObject, null); } return; }

        // Telegraphed attack in progress: hold position, glow, then land the hit only if the player is still in reach.
        if (windupTimer > 0f)
        {
            windupTimer -= Time.deltaTime;
            Face(toPlayer);
            if (windupTimer <= 0f)
            {
                attackTimer = archetype == EnemyArchetype.Skirmisher ? 0.9f : archetype == EnemyArchetype.Brute ? 1.8f : 1.25f;
                LastAttackTime = Time.time;
                RogueliteFeedback.Tint(gameObject, null);
                if (archetype == EnemyArchetype.Caster)
                {
                    FireProjectile(toPlayer, attackDamage);
                }
                else if (distance <= attackRange + 0.4f)
                {
                    var player = target.GetComponent<ThirdPersonExplorer>();
                    if (player != null) player.ReceiveMeleeAttack(this, attackDamage);
                    if (Application.isPlaying) RogueliteAudio.Play("enemy_attack", transform.position, .6f);
                }
                else if (distance <= attackRange + 2.2f)
                {
                    // A dodge that carried the player just out of reach still counts as dodging the blow (perfect-dodge timing).
                    var player = target.GetComponent<ThirdPersonExplorer>();
                    if (player != null && player.IsDodging) player.ReceiveMeleeAttack(this, attackDamage);
                }
                if (archetype == EnemyArchetype.Skirmisher) retreatUntil = Time.time + 0.6f;
            }
            else
            {
                RogueliteFeedback.Tint(gameObject, Color.Lerp(new Color(1f, .35f, .2f), Color.white, Mathf.PingPong(Time.time * 8f, 1f) * .3f));
            }
            return;
        }

        // Aggro and leash: only engage a player who comes near, and give up if dragged far from home.
        Vector3 playerFromHome = target.position - home; playerFromHome.y = 0f;
        if (!aggro && distance <= aggroRange) aggro = true;
        if (aggro && playerFromHome.magnitude > leashRange) aggro = false;

        if (aggro)
        {
            attackTimer -= Time.deltaTime;
            if (archetype == EnemyArchetype.Boss) { BossThink(toPlayer, distance); }
            else if (archetype == EnemyArchetype.Caster)
            {
                // Keep a firing distance: back off when the player closes in, approach when out of range.
                if (distance < 4.5f) Step(-toPlayer / Mathf.Max(distance, 0.001f), speed * Time.deltaTime);
                else if (distance > 9f) Step(toPlayer / Mathf.Max(distance, 0.001f), speed * Time.deltaTime);
                Face(toPlayer);
                if (distance <= 11f && attackTimer <= 0f) StartWindup();
            }
            else if (Time.time < retreatUntil)
            {
                Step(-toPlayer / Mathf.Max(distance, 0.001f), speed * 0.8f * Time.deltaTime);
                Face(toPlayer);
            }
            else
            {
                if (distance > 1.65f) ChaseStep(toPlayer / Mathf.Max(distance, 0.001f), speed * Time.deltaTime);
                Face(toPlayer);
                if (distance <= attackRange && attackTimer <= 0f) StartWindup();
            }
        }
        else
        {
            Vector3 toHome = home - transform.position; toHome.y = 0f;
            if (toHome.magnitude > 0.3f)
            {
                Step(toHome.normalized, speed * 0.7f * Time.deltaTime);
                Face(toHome);
            }
            if (ActiveBoss == this) ActiveBoss = null;
        }

        if (flashUntil > 0f && Time.time >= flashUntil)
        {
            flashUntil = 0f;
            RogueliteFeedback.Tint(gameObject, null);
        }
    }

    private float retreatUntil;
    private System.Action special;   // a running boss special attack (charge, slam, volley) owns the update while set
    /// <summary>Presentation hook (P4 animation): true while a boss special runs; SpecialKind 1 charge, 2 slam, 3 volley.</summary>
    public bool InSpecial { get { return special != null; } }
    public int SpecialKind { get; private set; }

    private void StartWindup()
    {
        windupTimer = windupTime;
        if (Application.isPlaying && archetype != EnemyArchetype.Grunt) RogueliteAudio.Play(archetype == EnemyArchetype.Caster ? "projectile" : "enemy_attack", transform.position, .35f);
    }

    /// <summary>Applies archetype tuning. Called by the level builder before Start.</summary>
    public void Configure(EnemyArchetype type, bool isElite, int hp, int damage, float moveSpeed, int gold, int xp, int shards, string loot, string name)
    {
        archetype = type; elite = isElite; health = hp; maxHealth = Mathf.Max(1, hp); attackDamage = damage; speed = moveSpeed;
        rewardGold = gold; rewardXp = xp; rewardShards = shards; lootCode = loot ?? ""; displayName = name ?? "";
        MaxPoise = Poise = PoiseFor(type, isElite);
        switch (type)
        {
            case EnemyArchetype.Brute: attackRange = 2.3f; windupTime = 0.8f; aggroRange = 10f; break;
            case EnemyArchetype.Skirmisher: attackRange = 1.7f; windupTime = 0.3f; aggroRange = 13f; leashRange = 24f; break;
            case EnemyArchetype.Caster: attackRange = 11f; windupTime = 0.7f; aggroRange = 13f; leashRange = 24f; break;
            case EnemyArchetype.Boss: attackRange = 2.8f; windupTime = 0.6f; aggroRange = 12f; leashRange = 60f; break;
        }
    }

    public void Knockback(Vector3 direction, float amount)
    {
        if (resolved) return;
        float resist = archetype == EnemyArchetype.Boss ? 0.2f : archetype == EnemyArchetype.Brute ? 0.5f : 1f;
        direction.y = 0f;
        if (direction.sqrMagnitude > 0.001f) Step(direction.normalized, amount * resist, false);
    }

    private void FireProjectile(Vector3 toPlayer, int damage)
    {
        if (!Application.isPlaying) return;
        RogueliteLook look = RogueliteWorldBuilder.CurrentLook;
        Vector3 from = transform.position + Vector3.up * 1.4f + transform.forward * 0.6f;
        Vector3 aim = (target.position + Vector3.up * 1f) - from;
        RogueliteProjectile.Spawn(from, aim.normalized, 9f, damage, look != null ? look.glowColor : new Color(1f, .5f, .2f));
    }

    // ------------------------------------------------------------------ boss: three phases, telegraphed specials
    private float nextSpecial = 3f;
    private void BossThink(Vector3 toPlayer, float distance)
    {
        float ratio = (float)health / maxHealth;
        int phase = ratio > .6f ? 1 : ratio > .3f ? 2 : 3;
        if (phase != BossPhase)
        {
            BossPhase = phase;
            if (Application.isPlaying)
            {
                RogueliteAudio.Play("boss_roar", transform.position, 1f);
                RogueliteFollowCamera.Shake(0.5f, 0.25f);
                RogueliteFeedback.Popup(transform.position + Vector3.up * 3.5f, phase == 2 ? "The guardian grows furious!" : "ENRAGED!", new Color(1f, .4f, .2f), .07f);
            }
        }
        float enrage = phase == 3 ? 1.35f : 1f;
        nextSpecial -= Time.deltaTime;
        if (nextSpecial <= 0f && Application.isPlaying)
        {
            nextSpecial = (phase == 1 ? 6.5f : phase == 2 ? 5f : 3.8f);
            int pick = phase == 1 ? 0 : (int)(Time.time * 7f) % (phase == 2 ? 2 : 3);
            if (pick == 0) BeginCharge(toPlayer);
            else if (pick == 1) BeginSlam();
            else BeginVolley();
            return;
        }
        if (distance > 2.2f) Step(toPlayer / Mathf.Max(distance, 0.001f), speed * enrage * Time.deltaTime);
        Face(toPlayer);
        if (distance <= attackRange && attackTimer <= 0f) StartWindup();
    }

    private void BeginCharge(Vector3 toPlayer)
    {
        SpecialKind = 1;
        Vector3 dir = toPlayer.sqrMagnitude > 0.01f ? toPlayer.normalized : transform.forward;
        float start = Time.time; bool hit = false;
        RogueliteFeedback.Tint(gameObject, new Color(1f, .3f, .2f));
        special = () =>
        {
            float t = Time.time - start;
            if (t < 0.7f) { Face(target.position - transform.position); dir = (target.position - transform.position); dir.y = 0; dir = dir.sqrMagnitude > .01f ? dir.normalized : transform.forward; return; }   // telegraph
            if (t < 1.35f)
            {
                Step(dir, speed * 4.2f * Time.deltaTime, false);
                Vector3 d = target.position - transform.position; d.y = 0f;
                if (!hit && d.magnitude < 2.2f)
                {
                    hit = true;
                    var p = target.GetComponent<ThirdPersonExplorer>();
                    if (p != null && p.ReceiveMeleeAttack(this, Mathf.RoundToInt(attackDamage * 1.3f)) == HitResult.Parried) return;   // parried: the boss is staggered
                }
                return;
            }
            RogueliteFeedback.Tint(gameObject, null);
            special = null;
        };
    }

    private void BeginSlam()
    {
        SpecialKind = 2;
        float start = Time.time; bool done = false;
        GameObject marker = RogueliteHazardFX.Telegraph(transform.position, 5.5f, new Color(1f, .3f, .15f, .5f));
        specialMarker = marker;
        RogueliteAudio.Play("enemy_attack", transform.position, .8f);
        special = () =>
        {
            float t = Time.time - start;
            if (marker != null) marker.transform.localScale = Vector3.one * Mathf.Lerp(.2f, 1f, Mathf.Clamp01(t / 1.1f));
            if (t >= 1.1f && !done)
            {
                done = true;
                if (marker != null) Destroy(marker);
                RogueliteAudio.Play("slam", transform.position, 1f);
                RogueliteFollowCamera.Shake(0.35f, 0.3f);
                RogueliteParticles.BurstAt(transform.position + Vector3.up * .2f, new Color(.9f, .7f, .5f), 40, 7f, .08f, .2f, -4f);
                Vector3 d = target.position - transform.position; d.y = 0f;
                var p = target.GetComponent<ThirdPersonExplorer>();
                // Unblockable: only a dodge avoids it (a well-timed one is a perfect dodge even at the edge of the ring).
                if (p != null && (d.magnitude <= 5.5f || (d.magnitude <= 7.5f && p.IsDodging))) p.ReceiveMeleeAttack(this, Mathf.RoundToInt(attackDamage * 1.5f), true, false);
            }
            if (t >= 1.6f) special = null;
        };
    }

    private void BeginVolley()
    {
        SpecialKind = 3;
        float start = Time.time; int fired = 0;
        special = () =>
        {
            float t = Time.time - start;
            Vector3 to = target.position - transform.position; to.y = 0f;
            Face(to);
            if (fired < 5 && t >= 0.5f + fired * 0.25f)
            {
                Vector3 dir = Quaternion.Euler(0, (fired - 2) * 14f, 0) * to;
                FireProjectile(dir, Mathf.RoundToInt(attackDamage * .7f));
                fired++;
            }
            if (t >= 2f) special = null;
        };
    }

    private void Face(Vector3 flatDirection)
    {
        if (flatDirection.sqrMagnitude > 0.0001f) transform.rotation = Quaternion.LookRotation(flatDirection, Vector3.up);
    }

    /// <summary>
    /// Moves on the ground plane (never sinks toward the player's feet) and never through walls, props or chests.
    /// Steering (not pathfinding; full navigation is M4): it probes 1 m ahead; if the way is blocked it tries directions
    /// 15..120 degrees to either side, preferring the side it chose last time, and takes the first clear one with the smallest turn.
    /// With steer = false (knock-back) it only moves straight as far as it is free.
    /// </summary>
    private void Step(Vector3 direction, float distance, bool steer = true)
    {
        if (distance <= 0f) return;
        Vector3 n;
        const float lookAhead = 1.0f;
        if (!steer)
        {
            transform.position += direction * FreeDistance(direction, distance, out n);
            return;
        }
        if (FreeDistance(direction, lookAhead, out n) >= lookAhead - 0.01f && !InKeepOut(transform.position + direction * lookAhead))
        {
            transform.position += direction * distance;
            return;
        }
        for (int step = 1; step <= 8; step++)
        {
            for (int side = 0; side < 2; side++)
            {
                float sign = side == 0 ? sideSign : -sideSign;
                Vector3 d = Quaternion.Euler(0f, 15f * step * sign, 0f) * direction;
                if (FreeDistance(d, lookAhead, out n) >= lookAhead - 0.01f && !InKeepOut(transform.position + d * lookAhead))
                {
                    transform.position += d * distance;
                    sideSign = sign;
                    return;
                }
            }
        }
        // Boxed in: creep straight as far as it is free (never into a chasm or lava).
        if (!InKeepOut(transform.position + direction * Mathf.Max(distance, .5f))) transform.position += direction * FreeDistance(direction, distance, out n);
    }

    // ---- Detour when stuck (an obstacle close to a wall or another prop can defeat the 1 m look-ahead steering).
    private int detourMode;          // 0 none, 1 backing out of a dead end, 2 going round on one side
    private float detourUntil;
    private Vector3 detourDir;
    private Vector3 progressAnchor;
    private float progressSince = -1f;

    private bool OpenAlong(Vector3 d, float len)
    {
        Vector3 n;
        return FreeDistance(d, len, out n) >= len - 0.05f && !InKeepOut(transform.position + d * len);
    }

    /// <summary>
    /// Chase movement with stuck recovery. Normal look-ahead steering first. If the enemy makes less than 0.35 m of progress in
    /// 0.6 s it detours:
    ///  * dead end (both sides closed, the way back open): back out until one side opens (max 3 s), then
    ///  * go round on the more open side until the straight line to the player is clear for 2 m (max 1.5 s).
    /// A fixed-time detour is not enough: it can stop inside a pocket and normal steering walks straight back in.
    /// </summary>
    private void ChaseStep(Vector3 direction, float distance)
    {
        Vector3 n;
        if (FollowPath(distance)) return;
        Vector3 left = Vector3.Cross(Vector3.up, direction).normalized;
        if (detourMode == 1)
        {
            // Back out until one side has a fully clear lane (the body is then past the ends of the pocket walls).
            if (OpenAlong(left, 2.5f) || OpenAlong(-left, 2.5f))
            {
                detourMode = 2;
                detourDir = FreeDistance(left, 3f, out n) >= FreeDistance(-left, 3f, out n) ? left : -left;
                detourUntil = Time.time + 2.5f;
            }
            else if (Time.time < detourUntil && OpenAlong(detourDir, 0.6f)) { transform.position += detourDir * distance; return; }
            else detourMode = 0;
        }
        if (detourMode == 2)
        {
            // Go round until the straight line to the player is open for 2 m.
            if (OpenAlong(direction, 2.0f) || Time.time >= detourUntil) detourMode = 0;
            else
            {
                if (!OpenAlong(detourDir, 0.6f) && OpenAlong(-detourDir, 0.6f)) detourDir = -detourDir;   // that side closed: other side
                if (OpenAlong(detourDir, 0.6f)) { transform.position += detourDir * distance; return; }
                detourMode = 0;
            }
        }

        Step(direction, distance);

        if (progressSince < 0f || (transform.position - progressAnchor).sqrMagnitude > 0.35f * 0.35f)
        {
            progressAnchor = transform.position;
            progressSince = Time.time;
            return;
        }
        if (Time.time - progressSince < 0.6f) return;

        progressAnchor = transform.position;
        progressSince = Time.time;
        if (target != null && PlanPath(target.position)) { detourMode = 0; return; }

        float freeLeft = FreeDistance(left, 3f, out n) - (InKeepOut(transform.position + left * 1.5f) ? 3f : 0f);
        float freeRight = FreeDistance(-left, 3f, out n) - (InKeepOut(transform.position - left * 1.5f) ? 3f : 0f);
        float freeBack = FreeDistance(-direction, 3f, out n) - (InKeepOut(transform.position - direction * 1.5f) ? 3f : 0f);
        if (freeLeft < 1.2f && freeRight < 1.2f && freeBack > Mathf.Max(freeLeft, freeRight))
        {
            detourMode = 1; detourDir = -direction; detourUntil = Time.time + 3f;
        }
        else
        {
            detourMode = 2; detourDir = freeLeft >= freeRight ? left : -left; detourUntil = Time.time + 1.5f;
        }
        progressAnchor = transform.position;
        progressSince = Time.time;
    }

    // ---- Grid pathfinding (A*), used only when the enemy is stuck. Local 20 m x 20 m grid, 0.5 m cells, occupancy from physics
    // with the same filtering as FreeDistance (the player and other enemies are not obstacles) plus the hazard keep-out areas.
    private const float PathCell = 0.5f;
    private const int PathHalf = 20;
    private readonly System.Collections.Generic.List<Vector3> path = new System.Collections.Generic.List<Vector3>();
    private int pathIndex;
    private float pathUntil;
    private static readonly Collider[] overlapHits = new Collider[16];
    public int PathsPlanned { get; private set; }

    private bool CellBlocked(Vector3 ground)
    {
        if (InKeepOut(ground)) return true;
        int count = Physics.OverlapSphereNonAlloc(ground + Vector3.up * 1.0f, 0.45f, overlapHits, Physics.AllLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            Collider c = overlapHits[i];
            if (c == null || c.transform == transform || c.transform.IsChildOf(transform)) continue;
            if (c.GetComponentInParent<ThirdPersonExplorer>() != null || c.GetComponentInParent<RogueliteEnemy>() != null) continue;
            return true;
        }
        return false;
    }

    private bool PlanPath(Vector3 goalWorld)
    {
        int size = PathHalf * 2 + 1;
        Vector3 origin = new Vector3(transform.position.x, transform.position.y, transform.position.z);
        var blocked = new bool[size, size];
        for (int i = 0; i < size; i++)
            for (int j = 0; j < size; j++)
                blocked[i, j] = CellBlocked(origin + new Vector3((i - PathHalf) * PathCell, 0f, (j - PathHalf) * PathCell));
        blocked[PathHalf, PathHalf] = false;
        int gi = Mathf.Clamp(Mathf.RoundToInt((goalWorld.x - origin.x) / PathCell) + PathHalf, 0, size - 1);
        int gj = Mathf.Clamp(Mathf.RoundToInt((goalWorld.z - origin.z) / PathCell) + PathHalf, 0, size - 1);
        if (blocked[gi, gj])
        {
            int best = int.MaxValue;
            for (int i = 0; i < size; i++)
                for (int j = 0; j < size; j++)
                    if (!blocked[i, j]) { int d = (i - gi) * (i - gi) + (j - gj) * (j - gj); if (d < best) { best = d; gi = i; gj = j; } }
            if (best == int.MaxValue) return false;
        }
        var gScore = new float[size, size];
        var from = new int[size, size];
        var closed = new bool[size, size];
        for (int i = 0; i < size; i++) for (int j = 0; j < size; j++) { gScore[i, j] = float.MaxValue; from[i, j] = -1; }
        var open = new System.Collections.Generic.List<int>();
        gScore[PathHalf, PathHalf] = 0f;
        open.Add(PathHalf * size + PathHalf);
        int goal = gi * size + gj;
        bool found = false;
        while (open.Count > 0)
        {
            int bestIdx = 0; float bestF = float.MaxValue;
            for (int k = 0; k < open.Count; k++)
            {
                int ci = open[k] / size, cj = open[k] % size;
                float f = gScore[ci, cj] + Mathf.Sqrt((ci - gi) * (ci - gi) + (cj - gj) * (cj - gj));
                if (f < bestF) { bestF = f; bestIdx = k; }
            }
            int cur = open[bestIdx];
            open.RemoveAt(bestIdx);
            int x = cur / size, z = cur % size;
            if (closed[x, z]) continue;
            closed[x, z] = true;
            if (cur == goal) { found = true; break; }
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    if (dx == 0 && dz == 0) continue;
                    int nx = x + dx, nz = z + dz;
                    if (nx < 0 || nz < 0 || nx >= size || nz >= size || blocked[nx, nz] || closed[nx, nz]) continue;
                    if (dx != 0 && dz != 0 && (blocked[x + dx, z] || blocked[x, z + dz])) continue;   // no corner cutting
                    float ng = gScore[x, z] + (dx != 0 && dz != 0 ? 1.4142f : 1f);
                    if (ng < gScore[nx, nz]) { gScore[nx, nz] = ng; from[nx, nz] = cur; open.Add(nx * size + nz); }
                }
        }
        if (!found) return false;
        path.Clear();
        for (int c = goal; c != PathHalf * size + PathHalf && c >= 0; c = from[c / size, c % size])
            path.Add(origin + new Vector3((c / size - PathHalf) * PathCell, 0f, (c % size - PathHalf) * PathCell));
        path.Reverse();
        pathIndex = 0;
        pathUntil = Time.time + 4f;
        PathsPlanned++;
        return path.Count > 0;
    }

    /// <summary>Moves along the planned path. Returns false when there is no active path (or it ended, expired or is blocked).</summary>
    private bool FollowPath(float distance)
    {
        if (path.Count == 0) return false;
        if (Time.time > pathUntil || pathIndex >= path.Count) { path.Clear(); return false; }
        Vector3 to = path[pathIndex] - transform.position; to.y = 0f;
        if (to.magnitude < 0.2f) { pathIndex++; return FollowPath(distance); }
        Vector3 dir = to.normalized;
        Vector3 n;
        float free = FreeDistance(dir, Mathf.Min(distance, to.magnitude), out n);
        if (free < distance * 0.5f && free < to.magnitude * 0.5f) { path.Clear(); return false; }   // something moved into the way
        transform.position += dir * Mathf.Min(distance, to.magnitude);
        Face(dir);
        return true;
    }

    private static bool InKeepOut(Vector3 p)
    {
        for (int i = 0; i < KeepOut.Count; i++) if (KeepOut[i].Contains(new Vector2(p.x, p.z))) return true;
        return false;
    }

    private float sideSign = 1f;

    /// <summary>How far the enemy can move along a ground-plane direction before touching a wall, prop or chest.</summary>
    private float FreeDistance(Vector3 direction, float distance, out Vector3 blockNormal)
    {
        blockNormal = Vector3.zero;
        Vector3 origin = transform.position + Vector3.up * 1.0f;
        int count = Physics.SphereCastNonAlloc(origin, 0.45f, direction, moveHits, distance + 0.05f, Physics.AllLayers, QueryTriggerInteraction.Ignore);
        float allowed = distance;
        for (int i = 0; i < count; i++)
        {
            Collider c = moveHits[i].collider;
            if (c == null || moveHits[i].distance <= 0f) continue;                       // started inside it (own collider etc.)
            if (c.transform == transform || c.transform.IsChildOf(transform)) continue;
            if (c.GetComponentInParent<ThirdPersonExplorer>() != null) continue;          // the player is handled by the stop distance
            if (c.GetComponentInParent<RogueliteEnemy>() != null) continue;               // enemies may overlap slightly
            if (moveHits[i].distance - 0.05f < allowed)
            {
                allowed = Mathf.Max(0f, moveHits[i].distance - 0.05f);
                blockNormal = moveHits[i].normal;
            }
        }
        return allowed;
    }

    public void TakeDamage(int amount)
    {
        if (resolved) return;
        health -= amount;
        if (Application.isPlaying) ShowHit(amount);
        if (health > 0) return;
        ResolveDefeat();
    }

    /// <summary>Presentation only (play mode): flash, knock-back, damage number, health bar.</summary>
    private void ShowHit(int amount)
    {
        aggro = true;
        if (archetype != EnemyArchetype.Boss && archetype != EnemyArchetype.Brute) windupTimer = 0f;   // light enemies are interrupted; brutes and bosses have super armour
        attackTimer = Mathf.Max(attackTimer, 0.4f);
        flashUntil = Time.time + 0.12f;
        LastHitTime = Time.time;
        RogueliteAudio.Play("enemy_hurt", transform.position, .5f);
        RogueliteFeedback.Tint(gameObject, Color.white);
        RogueliteParticles.BurstAt(transform.position + Vector3.up * 1.3f, new Color(1f, .85f, .55f), 14, 4f, .03f, .07f, -9f);
        RogueliteFeedback.Popup(transform.position + Vector3.up * 2.5f, amount.ToString(), new Color(1f, .95f, .8f));
        if (target != null && health > 0)
        {
            Vector3 away = transform.position - target.position; away.y = 0f;
            if (away.sqrMagnitude > 0.001f) Step(away.normalized, 0.6f, false);
        }
        UpdateHealthBar();
    }

    private void UpdateHealthBar()
    {
        if (healthFill == null) return;
        float ratio = Mathf.Clamp01((float)health / maxHealth);
        healthFill.localScale = new Vector3(0.96f * ratio, healthFill.localScale.y, healthFill.localScale.z);
        healthFill.localPosition = new Vector3(-0.48f * (1f - ratio), healthFill.localPosition.y, healthFill.localPosition.z);
    }

    private RewardOutcome RequestReward()
    {
        if (grantHook != null) return grantHook(rewardId, rewardGold, rewardXp);
        RogueliteGameManager manager = RogueliteGameManager.Instance;
        if (manager == null) return RewardOutcome.Ignored;
        return manager.GrantReward(rewardId, rewardGold, rewardXp, rewardShards, lootCode);
    }

    private void Despawn()
    {
        if (despawnHook != null) despawnHook(gameObject);
        else Destroy(gameObject);
    }

    private void ResolveDefeat()
    {
        RewardOutcome outcome = RequestReward();
        switch (outcome)
        {
            case RewardOutcome.Granted:
            case RewardOutcome.Duplicate:
                // Granted: paid and recorded. Duplicate: the logical reward was already handled earlier. Either way the source is finished.
                resolved = true;
                awaitingReward = false;
                if (Application.isPlaying && despawnHook == null)
                {
                    string text = outcome == RewardOutcome.Granted ? "+" + rewardGold + " gold   +" + rewardXp + " XP" + (rewardShards > 0 ? "   +" + rewardShards + " shard" : "") : "Already claimed";
                    RogueliteFeedback.Popup(transform.position + Vector3.up * 1.6f, text, outcome == RewardOutcome.Granted ? new Color(1f, .85f, .3f) : Color.gray);
                    RogueliteLook look = RogueliteWorldBuilder.CurrentLook;
                    RogueliteCharacters.PlayDeath(this, look != null ? look.glowColor : new Color(1f, .6f, .2f));
                    RogueliteAudio.Play(archetype == EnemyArchetype.Boss ? "boss_roar" : "enemy_die", transform.position, .7f);
                    if (ActiveBoss == this) ActiveBoss = null;
                }
                Despawn();
                break;
            case RewardOutcome.Failed:
                // The profile write failed: nothing was recorded. Keep the enemy; the next hit retries the same reward safely
                // (the stable reward id guarantees it can only ever be paid once).
                awaitingReward = true;
                if (Application.isPlaying) RogueliteFeedback.Tint(gameObject, new Color(.4f, .4f, .4f));
                Debug.LogWarning("[Roguelite] Enemy '" + rewardId + "' was defeated but its reward could not be saved. It was kept so the reward can be retried: hit it again once saving works.");
                break;
            default:
                // Ignored: the grant was refused (missing/invalid reward id, no live expedition, settled run, paused rewards...).
                // Never silently destroy a reward source that has not been paid.
                awaitingReward = true;
                if (Application.isPlaying) RogueliteFeedback.Tint(gameObject, new Color(.4f, .4f, .4f));
                Debug.LogWarning("[Roguelite] Enemy '" + rewardId + "' was defeated but its reward was not granted (invalid reward id, or the expedition cannot accept rewards right now). It was NOT removed; hit it again to retry.");
                break;
        }
    }
}
