using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// P5 hero presentation: animates the realistic-proportion warrior (Universal Animation Library clips) from the combat
/// action stream of ThirdPersonExplorer. Gameplay never waits for it: strikes land on their gameplay frame and the clip is
/// time-warped so its contact frame meets that moment (fast anticipation, weapon-paced recovery). Read-only on gameplay.
/// </summary>
public class RogueliteP5Hero : RogueliteHeroAnimator
{
    public RogueliteRig rig;
    private ThirdPersonExplorer hero;
    private CharacterController cc;
    private Vector3 lastPos, velLocal, prevVelLocal;
    private float lastYaw, turnRate, airTime;
    private int seenSerial;
    private float seenDodge = -10f, seenHurt = -10f, seenFlask = -10f, seenAttack = -10f;
    private bool dead, airborne, guardPose;
    private string weaponId;
    private Transform weaponR, weaponL, tip;
    private TrailRenderer trail;
    private float trailOff, landDip, flinch, twist, chargeFx;
    private int hurtAlt;

    // strike time-warp
    private float contactAt = -1f, recoverSpeed = 1f, holdAt = -1f;
    private bool awaitStrike;
    private float eventTime;
    private string recClip;
    private float spinSpeed, spinUntil, modelYaw, modelYawTarget, modelYawUntil;
    private float ghostUntil, nextGhost;

    // Ground speed of the in-place locomotion clips (model units per second at playback 1; measured from foot contacts).
    private const float WalkSpeed = 1.05f, JogSpeed = 4.6f, SprintSpeed = 7.4f;
    private static readonly Dictionary<string, string> Recovery = new Dictionary<string, string> { { "SwordA", "SwordARec" }, { "SwordB", "SwordBRec" }, { "Hook", "HookRec" } };

    protected override void Start()
    {
        hero = GetComponentInParent<ThirdPersonExplorer>();
        cc = GetComponentInParent<CharacterController>();
        lastPos = transform.position;
        if (rig != null) rig.autoEvaluate = false;
        if (hero != null) { seenSerial = hero.ActionSerial; seenDodge = hero.LastDodgeTime; seenHurt = hero.LastHurtTime; seenFlask = hero.LastFlaskTime; seenAttack = hero.LastAttackTime; }
    }

    protected override void LateUpdate()
    {
        if (rig == null || hero == null) return;
        float dt = Mathf.Max(Time.deltaTime, 1e-4f);
        Vector3 d = (transform.position - lastPos) / dt; lastPos = transform.position;
        Vector3 local = hero.transform.InverseTransformDirection(new Vector3(d.x, 0f, d.z));
        prevVelLocal = velLocal;
        velLocal = Vector3.Lerp(velLocal, local, 1f - Mathf.Exp(-12f * dt));
        float yaw = hero.transform.eulerAngles.y;
        turnRate = Mathf.Lerp(turnRate, Mathf.DeltaAngle(lastYaw, yaw) / dt, 1f - Mathf.Exp(-8f * dt)); lastYaw = yaw;
        float speed = velLocal.magnitude;
        bool grounded = cc == null || cc.isGrounded;
        airTime = grounded ? 0f : airTime + dt;

        string wid = hero.Stats != null ? hero.Stats.weaponBaseId : "longsword";
        if (wid != weaponId) EquipWeapon(wid);

        bool isDead = hero.Health <= 0;
        if (isDead && !dead) { dead = true; rig.Play("Death", 0.08f, 1f, 0f, false, true); guardPose = false; }
        else if (!isDead && dead) { dead = false; rig.Stop(0.3f); }

        if (!dead)
        {
            if (hero.ActionSerial != seenSerial) { seenSerial = hero.ActionSerial; OnAction(speed); }
            if (hero.LastAttackTime > seenAttack + 0.001f) { seenAttack = hero.LastAttackTime; OnStrikeLanded(); }
            if (hero.LastDodgeTime > seenDodge + 0.01f) { seenDodge = hero.LastDodgeTime; OnDodge(local); }
            if (hero.LastHurtTime > seenHurt + 0.01f) { seenHurt = hero.LastHurtTime; OnHurt(); }
            if (hero.LastFlaskTime > seenFlask + 0.01f) { seenFlask = hero.LastFlaskTime; rig.Play("Consume", 0.12f, 1.4f, 0.1f, true, false, 1f, 0.25f); }
            UpdateJump(grounded, d.y, speed);
            UpdateStrikeWarp();
            UpdateGuardPose();
            if (trail != null) trail.emitting = Time.time < trailOff;
            if (hero.IsCharging)
            {
                chargeFx -= dt;
                if (chargeFx <= 0f && tip != null) { chargeFx = Mathf.Lerp(0.14f, 0.04f, hero.ChargeLevel); RogueliteParticles.BurstAt(tip.position, Color.Lerp(new Color(1f, .7f, .4f), new Color(1f, .95f, .8f), hero.ChargeLevel), 2, 1.2f, .02f, .05f, 2f); }
            }
            if (Time.time < ghostUntil && Time.time >= nextGhost) { nextGhost = Time.time + 0.06f; RogueliteFX.DodgeGhost(rig.body, transform.position); }
        }

        // ---- locomotion: real directional clips (StrafeL/StrafeR/WalkBack + jog variants), 4-way blended by heading so
        // diagonals cross-fade cleanly; no hip-twist/reversed-playback fakery left (see anims_ual.bytes StrafeL etc.).
        rig.ClearLocomotion();
        float move = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.15f, 1.0f, speed));
        bool combatIdle = hero.IsGuarding || Time.time - hero.LastAttackTime < 5f || Time.time - hero.LastHurtTime < 5f;
        string idle = combatIdle ? "IdleSword" : "Idle";
        rig.AddLocomotion(idle, 1f - move);
        float cycle = rig.Duration(idle);
        twist = 0f; rig.twist = 0f;
        if (move > 0.001f)
        {
            float rad = Mathf.Atan2(velLocal.x, velLocal.z);
            float wF = Mathf.Max(0f, Mathf.Cos(rad)), wB = Mathf.Max(0f, -Mathf.Cos(rad));
            float wR = Mathf.Max(0f, Mathf.Sin(rad)), wL = Mathf.Max(0f, -Mathf.Sin(rad));
            float norm = Mathf.Max(wF + wB + wR + wL, 1e-4f); wF /= norm; wB /= norm; wR /= norm; wL /= norm;
            float run = Mathf.InverseLerp(1.8f, 4.2f, speed);
            float sprint = hero.IsSprinting ? Mathf.InverseLerp(6f, 7.5f, speed) : 0f;
            float wWalk = move * (1f - run), wJog = move * run * (1f - sprint), wSprint = move * run * sprint;
            // sprint has no dedicated strafe/back clip (rare, brief use) - fold that weight into the jog-speed variant
            float wJogL = wJog + wSprint * wL / Mathf.Max(wF + wB + wR + wL, 1e-4f);
            rig.AddLocomotion("Walk", wWalk * wF);
            rig.AddLocomotion("Jog", wJog * wF);
            rig.AddLocomotion("Sprint", wSprint * wF);
            rig.AddLocomotion("WalkBack", wWalk * wB);
            rig.AddLocomotion("JogBack", (wJog + wSprint) * wB);
            rig.AddLocomotion("StrafeR", wWalk * wR);
            rig.AddLocomotion("StrafeRJog", (wJog + wSprint) * wR);
            rig.AddLocomotion("StrafeL", wWalk * wL);
            rig.AddLocomotion("StrafeLJog", (wJog + wSprint) * wL);
            float s = rig.Scale;
            float natural = Mathf.Lerp(WalkSpeed, Mathf.Lerp(JogSpeed, SprintSpeed, sprint), run);
            float rate = Mathf.Clamp(speed / Mathf.Max(natural * s, 0.1f), 0.7f, 1.45f);
            float clipDur = Mathf.Lerp(rig.Duration("Walk"), Mathf.Lerp(rig.Duration("Jog"), rig.Duration("Sprint"), sprint), run);
            cycle = Mathf.Lerp(cycle, clipDur / rate, move);
        }
        rig.LocomotionCycle = cycle;

        // ---- model yaw: rolls face their direction; spinning abilities turn the body
        if (Time.time < spinUntil) modelYaw += spinSpeed * dt;
        else
        {
            float tgt = Time.time < modelYawUntil ? modelYawTarget : 0f;
            modelYaw = Mathf.LerpAngle(modelYaw, tgt, 1f - Mathf.Exp(-(Time.time < modelYawUntil ? 30f : 9f) * dt));
        }
        rig.transform.localRotation = Quaternion.Euler(0f, modelYaw, 0f);

        // ---- procedural polish
        float accel = (velLocal.z - prevVelLocal.z) / dt;
        rig.lean = Mathf.Lerp(rig.lean, Mathf.Clamp(turnRate * 0.03f, -8f, 8f) * Mathf.Clamp01(speed / 4f), 1f - Mathf.Exp(-6f * dt));
        flinch = Mathf.MoveTowards(flinch, 0f, dt * 4f);
        rig.flinch = flinch;
        landDip = Mathf.MoveTowards(landDip, 0f, dt * 5f);
        float tremble = hero.IsCharging ? Mathf.Sin(Time.time * 70f) * 0.006f * hero.ChargeLevel : 0f;
        rig.hipOffset = new Vector3(tremble, -0.08f * Mathf.Sin(landDip * Mathf.PI), Mathf.Clamp(accel * -0.002f, -0.04f, 0.04f));
        rig.Evaluate();
    }

    // ------------------------------------------------------------------ actions
    private void OnAction(float speed)
    {
        string k = hero.ActionKind;
        MoveSpec m = hero.ActionMove;
        eventTime = Time.time;
        switch (k)
        {
            case "light": case "retreat": case "charged": case "plunge":
                PlayStrike(m, 0f, k == "light" && speed > 1.8f && m.lunge <= 0f && m.fx != "slam");
                if (k == "plunge") landDip = 1f;
                break;
            case "heavy": case "dash": case "counter": case "riposte": case "execute":
                PlayStrike(m, hero.ActionWindup, false);
                if (k == "counter" || k == "riposte") { ghostUntil = Time.time + 0.18f; }
                break;
            case "charge":
                awaitStrike = true;   // stays frozen just before contact until released
                break;
            case "plunge_start":
                rig.Play("AirStart", 0.06f, 1.4f, 0.1f, false, true);
                break;
            case "cancel":
                rig.Stop(0.15f); awaitStrike = false; holdAt = -1f;
                break;
            case "guard":
                guardPose = false;   // UpdateGuardPose raises the guard next
                break;
            case "guard_end":
                if (rig.Playing("IdleGuard") || rig.Playing("Block")) rig.Stop(0.15f);
                guardPose = false;
                break;
            case "parry":
                rig.Play(hero.Moves.shield ? "ShieldBash" : "Block", 0.03f, 1.7f, 0f, true, false, 1f, 0.15f);
                guardPose = false;
                flinch = 0.25f;
                break;
            case "block":
                flinch = 0.6f; landDip = 0.35f;
                break;
            case "guardbreak":
                rig.Play("GuardBreak", 0.04f, 1.25f, 0f, false, false, 1f, 0.2f);
                guardPose = false;
                break;
            case "perfect_dodge":
                ghostUntil = Time.time + 0.25f;
                break;
            case "ability": OnAbility(); break;
            case "ultimate": OnUltimate(); break;
        }
    }

    /// <summary>Plays a strike so its contact frame meets the gameplay hit (now, or after the wind-up).</summary>
    private void PlayStrike(MoveSpec m, float windup, bool upper)
    {
        if (m == null || !rig.HasClip(m.clip)) return;
        float c = m.contact;
        float dur = rig.Duration(m.clip);
        float swing = hero.Stats != null ? hero.Stats.swingTime : 0.45f;
        float rec = Mathf.Max(0.2f, swing * m.recovery);
        recoverSpeed = Mathf.Clamp((dur - c) / (rec + 0.3f), 0.75f, 2.6f);
        recClip = Recovery.ContainsKey(m.clip) ? Recovery[m.clip] : null;
        if (windup > 0.01f)
        {
            // Anticipation spread over the wind-up, held a few frames before contact until the gameplay hit lands.
            float lead = Mathf.Min(c, Mathf.Max(0.18f, windup * 1.2f));
            float start = c - lead;
            holdAt = Mathf.Max(start, c - 0.05f);
            rig.Play(m.clip, 0.06f, Mathf.Clamp((holdAt - start) / windup, 0.2f, 4f), start, upper, false, 1f, 0.22f);
            awaitStrike = true; contactAt = -1f;
        }
        else
        {
            // Hit already landed: snap through a short anticipation into the contact frame (~60 ms), then recover.
            float lead = Mathf.Min(0.16f, c);
            rig.Play(m.clip, 0.04f, Mathf.Max(0.5f, lead / 0.06f), c - lead, upper, false, 1f, 0.22f);
            contactAt = c; awaitStrike = false; holdAt = -1f;
            trailOff = Time.time + 0.06f + Mathf.Min(0.22f, swing * 0.45f);
        }
        if (m.mult >= 1.4f) RogueliteFollowCamera.Kick(transform.forward, 0.08f + (m.mult - 1.4f) * 0.05f);
    }

    private void OnStrikeLanded()
    {
        // Wind-up strikes: release the held pose through contact.
        if (awaitStrike)
        {
            awaitStrike = false; holdAt = -1f;
            MoveSpec m = hero.ActionMove;
            if (m != null && rig.ActionActive)
            {
                contactAt = m.contact;
                rig.SetActionSpeed(Mathf.Max(1f, (m.contact - rig.ActionTime) / 0.05f));
                trailOff = Time.time + 0.25f;
            }
        }
    }

    private void UpdateStrikeWarp()
    {
        if (holdAt >= 0f && awaitStrike && rig.ActionActive && rig.ActionTime >= holdAt) rig.SetActionSpeed(0f);
        if (contactAt >= 0f && rig.ActionActive && rig.ActionTime >= contactAt) { rig.SetActionSpeed(recoverSpeed); contactAt = -1f; }
        // Short combo strikes end soon after contact: blend into their recovery clip instead of snapping to idle.
        if (recClip != null && rig.ActionActive && rig.ActionTime >= rig.Duration(rig.ActionName) - 0.02f && contactAt < 0f && !awaitStrike)
        {
            string r = recClip; recClip = null;
            if (Time.time - hero.LastAttackTime < 1.5f) rig.Play(r, 0.08f, 1.5f, 0f, Mathf.Abs(velLocal.magnitude) > 1.8f, false, 1f, 0.25f);
        }
    }

    private void UpdateGuardPose()
    {
        if (hero.IsGuarding && !guardPose && (!rig.ActionActive || rig.Playing("IdleGuard") || rig.ActionName == "Block" && rig.ActionTime > 0.3f))
        {
            guardPose = true;
            if (hero.Moves.shield) rig.Play("IdleGuard", 0.08f, 1f, 0f, true, false, 1f, 0.15f);
            else rig.Play("Block", 0.06f, 1f, 0.25f, true, true, 1f, 0.15f);
        }
        if (guardPose && hero.IsGuarding && !rig.ActionActive) guardPose = false;   // re-raise after an interruption
    }

    private void OnAbility()
    {
        AbilitySpec a = hero.Moves.ability;
        if (a == null) return;
        switch (a.id)
        {
            case "shadow_dash": rig.Play("Roll", 0.03f, 3.6f, 0.05f, false, false, 1f, 0.15f); ghostUntil = Time.time + a.duration + 0.1f; break;
            case "blade_storm": rig.Play("SwordC", 0.05f, 1.3f, 0.45f, true, false, 1f, 0.2f); spinSpeed = 900f; spinUntil = Time.time + a.duration; trailOff = Time.time + a.duration; break;
            case "ground_slam": rig.Play("SwordOverhead", 0.05f, 0.37f / (a.duration * 0.8f), 0f, false, false, 1f, 0.25f); trailOff = Time.time + a.duration; break;
            case "piercing_lunge": rig.Play("SwordDash", 0.05f, 1f, 0f, false, false, 1f, 0.2f); trailOff = Time.time + a.duration + 0.2f; break;
            default: rig.Play(a.clip, 0.04f, 1.6f, 0f, false, false, 1f, 0.2f); break;
        }
    }

    private void OnUltimate()
    {
        AbilitySpec u = hero.Moves.ultimate;
        if (u == null || !rig.HasClip(u.clip)) return;
        float c = u.clip == "SwordOverhead" ? 0.37f : u.clip == "Throw" ? 0.27f : u.clip == "SwordCombo" ? 0.67f : 0.1f;
        float hit = u.duration * 0.75f;
        if (u.id == "thousand_cuts") rig.Play("SwordCombo", 0.05f, 2.6f, 0f, false, false, 1f, 0.2f);
        else rig.Play(u.clip, 0.06f, Mathf.Clamp(c / hit, 0.3f, 3f), 0f, false, false, 1f, 0.25f);
        trailOff = Time.time + u.duration;
        RogueliteCombatFX.Flash(transform.position + Vector3.up * 1.2f, new Color(.55f, .8f, 1f), 3f);
    }

    private void OnDodge(Vector3 localMove)
    {
        // Real directional dodge: a dedicated reoriented clip per heading bucket (RollL/RollR/RollBack), not the
        // forward Roll spun to face an arbitrary angle via modelYaw.
        Vector3 dir = localMove.sqrMagnitude > 0.5f ? localMove.normalized : Vector3.back;
        float ang = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
        string rollClip = Mathf.Abs(ang) <= 45f ? "Roll" : ang >= 45f && ang <= 135f ? "RollR" : ang <= -45f && ang >= -135f ? "RollL" : "RollBack";
        if (!rig.HasClip(rollClip)) rollClip = "Roll";
        modelYawTarget = 0f; modelYawUntil = 0f;
        rig.Play(rollClip, 0.04f, 2.6f, 0.02f, false, false, 1f, 0.18f);
        contactAt = -1f; awaitStrike = false; holdAt = -1f; guardPose = false;
        RogueliteFX.DodgeGhost(rig.body, transform.position);
    }

    private void OnHurt()
    {
        if (Mathf.Abs(hero.LastBlockTime - hero.LastHurtTime) < 0.001f) return;   // blocked: the guard reaction already played
        flinch = 1f;
        if (hero.IsDodging || hero.InAbility || hero.IsExecuting) return;
        awaitStrike = false; holdAt = -1f; contactAt = -1f;
        string clip = (hurtAlt++ & 1) == 0 ? "HitChest" : "HitHead";
        bool moving = velLocal.magnitude > 1.8f;
        rig.Play(clip, 0.04f, 1.3f, 0f, moving, false, 0.9f, 0.2f);
    }

    private void UpdateJump(bool grounded, float vy, float speed)
    {
        if (hero.IsDodging || hero.InAbility) return;
        if (!grounded && airTime > 0.15f && !airborne)
        {
            airborne = true;
            if (hero.ActionKind != "plunge_start" || Time.time - eventTime > 0.5f)
                rig.Play(vy > 1.5f ? "JumpStart" : "JumpLoop", 0.1f, 1.3f, 0f, false, vy <= 1.5f, 1f, 0.15f);
        }
        if (airborne && !grounded && rig.ActionName == "JumpStart" && rig.ActionTime > rig.Duration("JumpStart") - 0.05f)
            rig.Play("JumpLoop", 0.12f, 1f, 0f, false, false);
        if (airborne && grounded)
        {
            airborne = false;
            landDip = 1f;
            if (rig.ActionName == "JumpLoop" || rig.ActionName == "JumpStart" || rig.ActionName == "AirStart" || !rig.ActionActive)
                rig.Play("JumpLand", 0.06f, 1.8f, 0.05f, speed > 1.2f, false, speed > 1.2f ? 0.5f : 1f, 0.15f);
            RogueliteParticles.BurstAt(transform.position + Vector3.up * 0.1f, new Color(.6f, .55f, .5f, .5f), 8, 1.6f, .06f, .14f, -2f, false);
        }
    }

    // ------------------------------------------------------------------ weapons (Quaternius CC0 sword and shield; other weapons until stage 6)
    private void EquipWeapon(string id)
    {
        weaponId = id;
        if (weaponR != null) Destroy(weaponR.gameObject);
        if (weaponL != null) Destroy(weaponL.gameObject);
        weaponR = weaponL = tip = null;
        Transform root = rig.transform;
        float len = 1f;
        switch (id)
        {
            case "daggers":
                weaponR = RogueliteP5Lib.AttachWeapon("p5_sword", root); weaponL = RogueliteP5Lib.AttachWeapon("p5_sword", root, null, "hand_l");
                if (weaponR != null) weaponR.localScale = Vector3.one * 0.52f;
                if (weaponL != null) { weaponL.localScale = Vector3.one * 0.52f; weaponL.localRotation = weaponL.localRotation * Quaternion.Euler(180f, 0f, 0f); }
                len = 0.48f; break;
            case "greataxe":
                weaponR = RogueliteP5Lib.AttachWeapon("p5_axe", root); if (weaponR != null) weaponR.localScale = Vector3.one * 1.55f; len = 1.28f; break;
            case "warhammer":
                weaponR = RogueliteP5Lib.AttachWeapon("p5_axe", root);
                if (weaponR != null) { weaponR.localScale = new Vector3(1.4f, 1.45f, 1.4f); HammerHead(weaponR); }
                len = 1.2f; break;
            case "spear":
                weaponR = RogueliteP5Lib.AttachWeapon("p5_sword", root);
                if (weaponR != null) { weaponR.localScale = new Vector3(0.6f, 2.1f, 0.6f); weaponR.localPosition += weaponR.localRotation * new Vector3(0f, -0.35f, 0f); }
                len = 2.0f; break;
            default:
                weaponR = RogueliteP5Lib.AttachWeapon("p5_sword", root);
                weaponL = RogueliteP5Lib.AttachWeapon("p5_shield", root);
                len = 0.92f; break;
        }
        if (weaponR == null) return;
        tip = new GameObject("BladeTip").transform;
        tip.SetParent(weaponR, false);
        tip.localPosition = Vector3.up * (len / Mathf.Max(weaponR.localScale.y, 0.01f)) * 0.95f;
        // Thin, dim arc (additive): reads as a glint on the swing, not a white ribbon.
        trail = RogueliteFX.WeaponTrail(tip.gameObject, id == "greataxe" || id == "warhammer" ? new Color(.55f, .38f, .22f) : new Color(.36f, .42f, .52f), rig.Scale);
        trail.widthMultiplier = 0.12f;
        trail.time = 0.1f;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(new Color(.7f, .72f, .75f), 0f), new GradientColorKey(new Color(.25f, .28f, .34f), 1f) },
                  new[] { new GradientAlphaKey(.5f, 0f), new GradientAlphaKey(0f, 1f) });
        trail.colorGradient = g;
    }

    private static void HammerHead(Transform shaft)
    {
        // The CC0 packs have no warhammer: an iron head on the axe haft (disclosed as procedural in the asset register).
        Material iron = new Material(Shader.Find("Standard")) { color = new Color(.32f, .33f, .36f) };
        iron.SetFloat("_Glossiness", .45f); iron.SetFloat("_Metallic", .8f);
        var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Object.Destroy(g.GetComponent<Collider>());
        g.name = "HammerHead";
        g.transform.SetParent(shaft, false);
        g.transform.localPosition = Vector3.up * 0.72f;
        g.transform.localScale = new Vector3(0.24f, 0.12f, 0.12f);
        g.GetComponent<MeshRenderer>().sharedMaterial = iron;
    }
}

/// <summary>
/// P5 enemy presentation for the realistic-proportion enemies (Orc, Elf, Imp on the Universal Animation Library): telegraph
/// wind-ups time-warped to the gameplay hit, hit reactions, stagger, execution and death. Read-only on gameplay.
/// </summary>
public class RogueliteP5Enemy : MonoBehaviour
{
    public string model = "Orc";
    public RogueliteP5Lib.Look look;
    public RogueliteRig rig;
    private RogueliteEnemy enemy;
    private Vector3 lastPos;
    private float speedSmooth, seenHit = -10f, seenAttack = -10f, seenStagger = -10f, contact = -1f;
    private bool winding, executed, staggerPose;
    private int alt;
    private string attackClip = "SwordA";
    private float attackContact = .23f;

    private void Start()
    {
        enemy = GetComponentInParent<RogueliteEnemy>();
        lastPos = transform.position;
        float h = model == "Imp" ? 1.45f : model == "Orc" ? 2.0f : 1.9f;
        if (enemy != null && enemy.archetype == EnemyArchetype.Boss) h *= 1.32f;   // the Warlord towers over the warband
        if (enemy != null && enemy.archetype == EnemyArchetype.Brute) h *= 1.12f;
        if (enemy != null && enemy.elite) h *= 1.06f;
        rig = RogueliteP5Lib.SpawnCharacter(model, transform, h, look);
        if (rig == null) return;
        rig.autoEvaluate = false;
        string w = "p5_sword";
        if (enemy != null)
            switch (enemy.archetype)
            {
                case EnemyArchetype.Brute: w = "p5_axe"; attackClip = "SwordOverhead"; attackContact = .37f; break;
                case EnemyArchetype.Skirmisher: attackClip = "Hook"; attackContact = .23f; break;
                case EnemyArchetype.Caster: w = "p5_torch"; attackClip = "CastShoot"; attackContact = .07f; break;
            }
        Transform weapon = RogueliteP5Lib.AttachWeapon(w, rig.transform);
        if (weapon != null && w == "p5_axe") weapon.localScale = Vector3.one * 1.5f;
        if (enemy != null && enemy.archetype == EnemyArchetype.Grunt) RogueliteP5Lib.AttachWeapon("p5_shield", rig.transform);
    }

    private void LateUpdate()
    {
        if (rig == null || enemy == null || executed) { if (rig != null && executed) rig.Evaluate(); return; }
        float dt = Mathf.Max(Time.deltaTime, 1e-4f);
        Vector3 d = transform.position - lastPos; lastPos = transform.position; d.y = 0f;
        speedSmooth = Mathf.Lerp(speedSmooth, d.magnitude / dt, 1f - Mathf.Exp(-10f * dt));

        float wind = enemy.WindupProgress;
        if (wind > 0f && !winding)
        {
            winding = true;
            string clip = attackClip; float c = attackContact;
            if (enemy.archetype == EnemyArchetype.Grunt && (alt++ & 1) == 1) { clip = "SwordB"; c = .20f; }
            float wt = enemy.windupTime > 0f ? enemy.windupTime : 0.45f;
            float start = Mathf.Max(0f, c - Mathf.Max(0.2f, wt));
            rig.Play(clip, 0.08f, Mathf.Max(0.05f, (c - start) / wt), start, false, false, 1f, 0.25f);
            contact = c;
        }
        if (wind <= 0f && winding) { winding = false; if (contact >= 0f && rig.ActionActive) rig.SetActionSpeed(1.2f); contact = -1f; }

        if (enemy.LastStaggerTime > seenStagger + 0.01f) { seenStagger = enemy.LastStaggerTime; rig.Play("HitKnock", 0.04f, 0.9f, 0f, false, false, 1f, 0.3f); staggerPose = true; winding = false; }
        if (staggerPose && enemy.IsStaggered && !rig.ActionActive) rig.Play("GuardBreak", 0.1f, 0.6f, 0.2f, false, true, 1f, 0.3f);
        if (staggerPose && !enemy.IsStaggered) { staggerPose = false; rig.Stop(0.25f); }

        if (enemy.LastHitTime > seenHit + 0.01f)
        {
            seenHit = enemy.LastHitTime;
            rig.flinch = 1f;
            if (!winding && !enemy.IsStaggered && enemy.archetype != EnemyArchetype.Brute) rig.Play((alt & 1) == 0 ? "HitChest" : "HitHead", 0.03f, 1.4f, 0f, speedSmooth > 1f, false, 0.9f, 0.2f);
        }
        rig.flinch = Mathf.MoveTowards(rig.flinch, 0f, dt * 4f);

        rig.ClearLocomotion();
        float move = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.1f, 0.9f, speedSmooth));
        rig.AddLocomotion(enemy.archetype == EnemyArchetype.Caster ? "Idle" : "IdleSword", 1f - move);
        bool fast = enemy.archetype == EnemyArchetype.Skirmisher;
        rig.AddLocomotion(fast ? "Jog" : "Walk", move);
        float natural = (fast ? 4.6f : 1.05f) * rig.Scale;
        float rate = Mathf.Clamp(speedSmooth / Mathf.Max(natural, 0.1f), 0.7f, 2.2f);
        rig.LocomotionCycle = Mathf.Lerp(rig.Duration("IdleSword"), rig.Duration(fast ? "Jog" : "Walk") / rate, move);
        rig.Evaluate();
    }

    /// <summary>Death: the detached visual plays the death clip and sinks (called by RogueliteCharacters.PlayDeath).</summary>
    public void Die()
    {
        executed = true;
        if (rig != null) rig.Play("Death", 0.06f, 1.1f, 0f, false, true);
    }
}

/// <summary>Detached P5 corpse: lies still after the death clip, then sinks and is removed.</summary>
public class RogueliteP5Corpse : MonoBehaviour
{
    public float rest = 1.6f;
    private float t;
    private void Update()
    {
        t += Time.deltaTime;
        if (t > rest + 2.6f) transform.position += Vector3.down * Time.deltaTime * 0.6f;
        if (t > rest + 4.4f) Destroy(gameObject);
    }
}

/// <summary>Chooses the P5 enemy model once RogueliteEnemy.Configure has set the archetype (it runs after the visual root exists).</summary>
public class RogueliteP5EnemyPicker : MonoBehaviour
{
    private void Start()
    {
        var enemy = GetComponentInParent<RogueliteEnemy>();
        var drv = gameObject.AddComponent<RogueliteP5Enemy>();
        drv.look = new RogueliteP5Lib.Look { rim = new Color(.25f, .22f, .2f) };
        drv.model = "Orc";
        if (enemy != null)
        {
            if (enemy.archetype == EnemyArchetype.Skirmisher) drv.model = "Imp";
            else if (enemy.archetype == EnemyArchetype.Caster) drv.model = "Elf";
            if (enemy.elite) drv.look.tint = new Color(1f, .88f, .8f);
            if (enemy.archetype == EnemyArchetype.Boss) { drv.look.tint = new Color(.78f, .72f, .7f); drv.look.eyeGlow = new Color(1f, .35f, .1f) * 2.5f; }
            if (enemy.archetype == EnemyArchetype.Caster) drv.look.eyeGlow = new Color(.5f, .7f, 1f) * 2f;
        }
        Destroy(this);
    }
}
