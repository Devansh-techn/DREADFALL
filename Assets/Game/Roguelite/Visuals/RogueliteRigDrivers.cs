using UnityEngine;

/// <summary>
/// P4 hero presentation: drives the rigged KayKit knight from the existing ThirdPersonExplorer state (read-only). Movement,
/// combat timing, damage, stamina and dodge rules are untouched; this only chooses and blends animation clips, attaches the
/// equipped weapon model and adds game-feel effects. Derives from RogueliteHeroAnimator so ThirdPersonExplorer keeps treating
/// the swing as "animated by the visual" (it then never rotates the weapon pivot itself).
/// </summary>
public class RogueliteRigHero : RogueliteHeroAnimator
{
    public RogueliteRig rig;
    private ThirdPersonExplorer hero;
    private CharacterController cc;
    private Vector3 lastPos, velLocal, prevVelLocal;
    private float lastYaw, turnRate;
    private float seenAttack = -10f, seenDodge = -10f, seenHurt = -10f, seenFlask = -10f;
    private float airTime, groundTime, contactTime = -1f, recoverSpeed = 1f, trailOff;
    private bool airborne, dead;
    private string weaponId;
    private Transform weaponR, weaponL, tip;
    private TrailRenderer weaponTrail;
    private float landDip, flinch;
    private int hurtAlt;

    // Clip ground speeds (model units per second at playback 1) measured from the foot contacts by tools/p4bake/analyse.py.
    private const float WalkSpeed = 0.77f, RunSpeed = 4.56f, BackSpeed = 0.84f, StrafeSpeed = 4.54f;

    private struct AttackClip { public string clip; public float contact; public AttackClip(string c, float t) { clip = c; contact = t; } }

    protected override void Start()
    {
        hero = GetComponentInParent<ThirdPersonExplorer>();
        cc = GetComponentInParent<CharacterController>();
        lastPos = transform.position;
        lastYaw = transform.eulerAngles.y;
        if (rig != null) rig.autoEvaluate = false;
    }

    protected override void LateUpdate()
    {
        if (rig == null || hero == null) return;
        float dt = Mathf.Max(Time.deltaTime, 1e-4f);

        // ---------------- motion state (read from the transform; the controller owns movement)
        Vector3 d = (transform.position - lastPos) / dt; lastPos = transform.position;
        Vector3 planar = new Vector3(d.x, 0f, d.z);
        Vector3 local = hero.transform.InverseTransformDirection(planar);
        prevVelLocal = velLocal;
        velLocal = Vector3.Lerp(velLocal, local, 1f - Mathf.Exp(-14f * dt));
        float yaw = hero.transform.eulerAngles.y;
        turnRate = Mathf.Lerp(turnRate, Mathf.DeltaAngle(lastYaw, yaw) / dt, 1f - Mathf.Exp(-8f * dt)); lastYaw = yaw;
        float speed = velLocal.magnitude;

        bool grounded = cc == null || cc.isGrounded;
        if (grounded) { groundTime += dt; } else groundTime = 0f;
        airTime = grounded ? 0f : airTime + dt;

        // ---------------- equipped weapon model
        string wid = hero.Stats != null ? hero.Stats.weaponBaseId : "longsword";
        if (wid != weaponId) EquipWeapon(wid);

        // ---------------- death
        bool isDead = hero.Health <= 0;
        if (isDead && !dead) { dead = true; rig.Play("DeathA", 0.08f, 1f, 0f, false, true); }
        else if (!isDead && dead) { dead = false; rig.Stop(0.3f); }

        if (!dead)
        {
            // ---------------- one-shot events
            if (hero.LastDodgeTime > seenDodge + 0.01f) { seenDodge = hero.LastDodgeTime; OnDodge(local); }
            if (hero.LastAttackTime > seenAttack + 0.01f) { seenAttack = hero.LastAttackTime; OnAttack(speed); }
            if (hero.LastHurtTime > seenHurt + 0.01f) { seenHurt = hero.LastHurtTime; OnHurt(); }
            if (hero.LastFlaskTime > seenFlask + 0.01f) { seenFlask = hero.LastFlaskTime; rig.Play("UseItem", 0.12f, 1.5f, 0.15f, true, false, 1f, 0.25f); }

            // ---------------- jump / fall / land
            if (!grounded && airTime > 0.12f && !airborne && !hero.IsDodging)
            {
                airborne = true;
                bool rising = d.y > 1.5f;
                rig.Play(rising ? "JumpStart" : "JumpIdle", 0.1f, rising ? 1.5f : 1f, rising ? 0.15f : 0f, false, !rising, 1f, 0.15f);
            }
            if (airborne && !grounded && rig.ActionName == "JumpStart" && rig.ActionTime > RogueliteRig.ClipDuration("JumpStart") - 0.05f)
                rig.Play("JumpIdle", 0.12f, 1f, 0f, false, true);
            if (airborne && grounded)
            {
                airborne = false;
                landDip = 1f;
                bool moving = speed > 1.2f;
                if (rig.ActionName == "JumpIdle" || rig.ActionName == "JumpStart" || !rig.ActionActive)
                    rig.Play("JumpLand", 0.06f, 1.6f, 0.12f, moving, false, moving ? 0.6f : 1f, 0.15f);
                RogueliteParticles.BurstAt(transform.position + Vector3.up * 0.1f, new Color(.6f, .55f, .5f, .5f), 8, 1.6f, .06f, .14f, -2f);
            }

            // attack timing: fast anticipation into the contact frame, then recovery paced to the weapon's swing time
            if (contactTime >= 0f && rig.ActionTime >= contactTime) { rig.SetActionSpeed(recoverSpeed); contactTime = -1f; }
            if (weaponTrail != null) weaponTrail.emitting = Time.time < trailOff;
            if (rig.ActionActive && IsAttack(rig.ActionName)) rig.SetActionUpper(speed > 1.6f);
        }

        // ---------------- locomotion blend (directional, phase-synced)
        rig.ClearLocomotion();
        float move = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.15f, 1.1f, speed));
        bool combatIdle = Time.time - hero.LastAttackTime < 4f || Time.time - hero.LastHurtTime < 4f;
        rig.AddLocomotion(combatIdle ? "IdleCombat" : "Idle", 1f - move);
        float cycle = RogueliteRig.ClipDuration(combatIdle ? "IdleCombat" : "Idle");
        if (move > 0.001f)
        {
            Vector3 dir = velLocal / Mathf.Max(speed, 1e-3f);
            float fwd = Mathf.Max(0f, dir.z), back = Mathf.Max(0f, -dir.z), left = Mathf.Max(0f, -dir.x), right = Mathf.Max(0f, dir.x);
            float sum = fwd + back + left + right; fwd /= sum; back /= sum; left /= sum; right /= sum;
            float run = Mathf.InverseLerp(1.6f, 3.6f, speed);
            bool sprint = hero.IsSprinting && speed > 6f;
            string runClip = sprint ? "RunC" : "Run";
            rig.AddLocomotion("Walk", move * fwd * (1f - run));
            rig.AddLocomotion(runClip, move * fwd * run);
            rig.AddLocomotion("WalkBack", move * back);
            rig.AddLocomotion("StrafeL", move * left);
            rig.AddLocomotion("StrafeR", move * right);
            // one stride per clip cycle: playback rate = actual speed / clip ground speed (clamped to keep motion believable)
            float s = rig.Scale;
            float natural = fwd * Mathf.Lerp(WalkSpeed, RunSpeed, run) + back * BackSpeed + (left + right) * StrafeSpeed;
            float rate = Mathf.Clamp(speed / Mathf.Max(natural * s, 0.1f), 0.55f, 1.7f);
            float clipDur = fwd * Mathf.Lerp(RogueliteRig.ClipDuration("Walk"), RogueliteRig.ClipDuration(runClip), run) + back * RogueliteRig.ClipDuration("WalkBack")
                          + left * RogueliteRig.ClipDuration("StrafeL") + right * RogueliteRig.ClipDuration("StrafeR");
            cycle = Mathf.Lerp(cycle, clipDur / rate, move);
        }
        rig.LocomotionCycle = cycle;

        // ---------------- procedural polish: lean into turns/acceleration, flinch, landing dip
        float accel = (velLocal.z - prevVelLocal.z) / dt;
        rig.lean = Mathf.Lerp(rig.lean, Mathf.Clamp(turnRate * 0.035f, -9f, 9f) * Mathf.Clamp01(speed / 4f), 1f - Mathf.Exp(-6f * dt));
        flinch = Mathf.MoveTowards(flinch, 0f, dt * 4f);
        rig.flinch = flinch;
        landDip = Mathf.MoveTowards(landDip, 0f, dt * 5f);
        rig.hipOffset = new Vector3(0f, -0.09f * Mathf.Sin(landDip * Mathf.PI), Mathf.Clamp(accel * -0.002f, -0.04f, 0.04f));
        rig.Evaluate();
    }

    private static bool IsAttack(string clip)
    {
        return clip != null && (clip.StartsWith("Slash") || clip.StartsWith("Heavy") || clip.StartsWith("Dual") || clip == "Stab" || clip == "JumpChop");
    }

    private AttackClip ChooseAttack(string weapon, int step)
    {
        switch (weapon)
        {
            case "daggers": return step == 3 ? new AttackClip("Dual3", .38f) : step == 2 ? new AttackClip("Dual2", .55f) : new AttackClip("Dual1", .55f);
            case "spear": return step == 3 ? new AttackClip("HeavyStab", .38f) : new AttackClip("Stab", .38f);
            case "greataxe": return step == 3 ? new AttackClip("Heavy3", .72f) : step == 2 ? new AttackClip("Heavy2", 1.15f) : new AttackClip("Heavy1", .38f);
            case "warhammer": return step == 3 ? new AttackClip("JumpChop", .72f) : step == 2 ? new AttackClip("Heavy1", .38f) : new AttackClip("Heavy3", .72f);
            default: return step == 3 ? new AttackClip("Slash3", .58f) : step == 2 ? new AttackClip("Slash2", .38f) : new AttackClip("Slash1", .25f);
        }
    }

    private void OnAttack(float speed)
    {
        float swing = hero.Stats != null ? hero.Stats.swingTime : 0.45f;
        AttackClip a = ChooseAttack(weaponId, Mathf.Clamp(hero.ComboStep, 1, 3));
        // The gameplay hit lands on the press, so the visual compresses the wind-up: start shortly before the contact frame
        // and reach it within ~70 ms (readable anticipation without input lag), then recover over the weapon's swing time.
        float lead = Mathf.Min(0.2f, a.contact);
        float start = a.contact - lead;
        float antic = Mathf.Max(0.02f, lead / 0.07f);
        float dur = RogueliteRig.ClipDuration(a.clip);
        recoverSpeed = Mathf.Clamp((dur - a.contact) / Mathf.Max(0.15f, swing + 0.3f - 0.07f), 0.8f, 3.2f);
        contactTime = a.contact;
        rig.Play(a.clip, 0.05f, antic, start, speed > 1.6f, false, 1f, 0.22f);
        trailOff = Time.time + 0.07f + Mathf.Min(0.25f, swing * 0.5f);
        if (hero.ComboStep == 3) RogueliteFollowCamera.Kick(transform.forward, 0.12f);
    }

    private void OnDodge(Vector3 localMove)
    {
        Vector3 dir = localMove.sqrMagnitude > 0.5f ? localMove.normalized : Vector3.back;
        string clip = Mathf.Abs(dir.z) >= Mathf.Abs(dir.x) ? (dir.z >= 0f ? "DodgeF" : "DodgeB") : (dir.x > 0f ? "DodgeR" : "DodgeL");
        rig.Play(clip, 0.04f, RogueliteRig.ClipDuration(clip) / (ThirdPersonExplorer.DodgeDuration + 0.06f), 0f, false, false, 1f, 0.12f);
        contactTime = -1f;
        RogueliteFX.DodgeGhost(rig.body, transform.position);
    }

    private void OnHurt()
    {
        flinch = 1f;
        if (hero.IsDodging) return;
        string clip = (hurtAlt++ & 1) == 0 ? "HitA" : "HitB";
        if (!rig.ActionActive || !IsAttack(rig.ActionName)) rig.Play(clip, 0.04f, 1.6f, 0.05f, true, false, 0.85f, 0.2f);
    }

    // ------------------------------------------------------------------ weapons
    private void EquipWeapon(string id)
    {
        weaponId = id;
        if (weaponR != null) Destroy(weaponR.gameObject);
        if (weaponL != null) Destroy(weaponL.gameObject);
        weaponR = weaponL = tip = null;
        Transform r = rig.Bone("handslot.r"), l = rig.Bone("handslot.l");
        Color steel = new Color(.86f, .88f, .92f);
        switch (id)
        {
            case "daggers": weaponR = RogueliteAssetLib.AttachWeapon("knife", r, steel); weaponL = RogueliteAssetLib.AttachWeapon("knife_off", l, steel); break;
            case "spear":
                weaponR = RogueliteAssetLib.AttachWeapon("staff", r, new Color(.75f, .7f, .65f));
                if (weaponR != null) { var head = RogueliteAssetLib.AttachWeapon("knife", weaponR, steel); if (head != null) { head.localPosition = Vector3.up * TopOf(weaponR); head.localRotation = Quaternion.identity; } }
                break;
            case "greataxe": weaponR = RogueliteAssetLib.AttachWeapon("axe2h", r, new Color(.85f, .82f, .8f)); break;
            case "warhammer":
                weaponR = RogueliteAssetLib.AttachWeapon("staff", r, new Color(.55f, .5f, .45f));
                if (weaponR != null) HammerHead(weaponR, TopOf(weaponR));
                break;
            default: weaponR = RogueliteAssetLib.AttachWeapon("sword", r, steel); weaponL = RogueliteAssetLib.AttachWeapon("shield_round", l, new Color(.8f, .78f, .76f)); break;
        }
        if (weaponR == null) return;
        tip = new GameObject("BladeTip").transform;
        tip.SetParent(weaponR, false);
        tip.localPosition = Vector3.up * TopOf(weaponR) * 0.92f;
        weaponTrail = RogueliteFX.WeaponTrail(tip.gameObject, id == "greataxe" || id == "warhammer" ? new Color(1f, .75f, .45f) : new Color(.7f, .9f, 1f), weaponR.lossyScale.x);
    }

    private static float TopOf(Transform weapon)
    {
        float top = 0.5f;
        foreach (var mf in weapon.GetComponentsInChildren<MeshFilter>()) if (mf.transform.parent == weapon) top = Mathf.Max(top, mf.sharedMesh.bounds.max.y);
        return top;
    }

    private static void HammerHead(Transform shaft, float top)
    {
        // The packs have no warhammer: a forged head built from two blocks on the staff (disclosed as procedural in the asset register).
        Material iron = RogueliteAssetLib.Mat("knight", new Color(.42f, .43f, .47f), 0.45f, 0.6f);
        for (int i = 0; i < 2; i++)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.Destroy(g.GetComponent<Collider>());
            g.name = "HammerHead";
            g.transform.SetParent(shaft, false);
            g.transform.localPosition = Vector3.up * (top - 0.05f);
            g.transform.localScale = i == 0 ? new Vector3(0.36f, 0.16f, 0.18f) : new Vector3(0.2f, 0.2f, 0.22f);
            g.GetComponent<MeshRenderer>().sharedMaterial = iron;
        }
    }
}

/// <summary>
/// P4 enemy presentation: picks a skeleton model per archetype (tinted per biome), and animates it from the existing
/// RogueliteEnemy state (movement, telegraph wind-up, strike, hits, boss specials and phase changes). The model is created
/// in Start because RogueliteEnemy.Configure (which sets the archetype) runs after the visual root is built.
/// </summary>
public class RogueliteRigEnemy : MonoBehaviour
{
    public RogueliteLook look;
    public RogueliteRig rig;
    private RogueliteEnemy enemy;
    private Vector3 lastPos;
    private float speedSmooth, seenHit = -10f, seenAttack = -10f, contact = -1f, stagger;
    private bool winding;
    private int seenPhase = 1, seenSpecial, altAttack;
    private string attackClip = "Slash1";
    private float attackContact = .25f;
    private string walkClip = "WalkSkel", runClip = "Run";
    private float walkSpeed = 0.756f;

    private void Start()
    {
        enemy = GetComponentInParent<RogueliteEnemy>();
        lastPos = transform.position;
        if (enemy == null) return;
        Build();
    }

    private void Build()
    {
        var L = new RogueliteAssetLib.Look();
        Color eye = look != null ? look.glowColor : new Color(1f, .8f, .2f);
        string biome = look != null ? look.biome : "LostKingdom";
        switch (biome)
        {
            case "InfernalArena": L.tint = new Color(.62f, .42f, .36f); L.emission = new Color(.22f, .05f, 0f); eye = new Color(1f, .45f, .1f); break;
            case "EnchantedForest": L.tint = new Color(.72f, .92f, .74f); eye = new Color(.4f, 1f, .7f); break;
            case "ForgottenDungeon": L.tint = new Color(.82f, .8f, .86f); eye = new Color(.75f, .5f, 1f); break;
            case "SkyboundKingdom": L.tint = new Color(1f, .98f, .92f); eye = new Color(.5f, .9f, 1f); break;
            case "FrozenWasteland": L.tint = new Color(.74f, .88f, 1.05f); L.emission = new Color(.02f, .06f, .1f); eye = new Color(.5f, .85f, 1f); break;
            default: L.tint = new Color(.96f, .9f, .78f); eye = new Color(1f, .82f, .3f); break;
        }
        if (enemy.elite) eye = new Color(1f, .85f, .2f);
        L.eyeGlow = eye; L.eyeIntensity = enemy.archetype == EnemyArchetype.Boss ? 4f : 2.4f;

        string model = "Skeleton_Minion", wr = "sk_blade", wl = null;
        switch (enemy.archetype)
        {
            case EnemyArchetype.Brute: model = "Skeleton_Warrior"; wr = "sk_axe"; wl = "sk_shield_large"; attackClip = "Slash3"; attackContact = .58f; walkClip = "Walk"; walkSpeed = .77f; break;
            case EnemyArchetype.Skirmisher: model = "Skeleton_Rogue"; wr = "sk_blade"; wl = "sk_blade"; attackClip = "Dual1"; attackContact = .55f; walkClip = "Run"; walkSpeed = 4.56f; break;
            case EnemyArchetype.Caster: model = "Skeleton_Mage"; wr = "sk_staff"; attackClip = "Cast"; attackContact = .45f; walkClip = "Walk"; walkSpeed = .77f; break;
            case EnemyArchetype.Boss:
                model = biome == "EnchantedForest" ? "Skeleton_Mage" : "Skeleton_Warrior";
                wr = biome == "InfernalArena" || biome == "FrozenWasteland" ? "axe2h" : biome == "EnchantedForest" ? "sk_staff" : biome == "ForgottenDungeon" ? "sk_axe" : "greatsword";
                wl = biome == "ForgottenDungeon" ? "sk_shield_large" : null;
                attackClip = wr == "sk_axe" ? "Slash3" : "Heavy3"; attackContact = attackClip == "Slash3" ? .58f : .72f; walkClip = "Walk"; walkSpeed = .77f;
                break;
            default: attackClip = "Slash1"; attackContact = .25f; break;
        }
        rig = RogueliteAssetLib.SpawnCharacter(model, transform, 1.95f, L);
        if (rig == null) return;
        rig.autoEvaluate = false;
        Color wtint = L.tint * new Color(1f, 1f, 1f, 1f);
        Color? wem = enemy.archetype == EnemyArchetype.Boss ? (Color?)(eye * 0.6f) : null;
        RogueliteAssetLib.AttachWeapon(wr, rig.Bone("handslot.r"), wtint, wem);
        if (wl != null) RogueliteAssetLib.AttachWeapon(wl, rig.Bone("handslot.l"), wtint);
        if (enemy.archetype == EnemyArchetype.Boss) rig.Play("Taunt", 0.1f, 0.8f);
    }

    private void LateUpdate()
    {
        if (rig == null || enemy == null) return;
        float dt = Mathf.Max(Time.deltaTime, 1e-4f);
        Vector3 d = transform.position - lastPos; lastPos = transform.position; d.y = 0f;
        speedSmooth = Mathf.Lerp(speedSmooth, d.magnitude / dt, 1f - Mathf.Exp(-10f * dt));

        // ---- telegraph: the attack clip runs slowly up to its contact frame for exactly the wind-up time
        float wind = enemy.WindupProgress;
        if (wind > 0f && !winding)
        {
            winding = true;
            string clip = attackClip;
            if (enemy.archetype == EnemyArchetype.Grunt) clip = (altAttack++ & 1) == 0 ? "Slash1" : "Slash2";
            float c = clip == "Slash2" ? .38f : attackContact;
            float wt = enemy.windupTime > 0f ? enemy.windupTime : 0.45f;
            rig.Play(clip, 0.08f, Mathf.Max(0.05f, c / wt), 0f, false, false, 1f, 0.25f);
            contact = c;
        }
        if (wind <= 0f) winding = false;
        if (enemy.LastAttackTime > seenAttack + 0.01f)
        {
            seenAttack = enemy.LastAttackTime;
            if (contact >= 0f) { rig.SetActionSpeed(1.2f); contact = -1f; }
            if (enemy.archetype == EnemyArchetype.Boss || enemy.archetype == EnemyArchetype.Brute)
                RogueliteParticles.BurstAt(transform.position + transform.forward * 1.6f + Vector3.up * .1f, new Color(.8f, .7f, .6f, .6f), 12, 3f, .06f, .16f, -5f);
        }

        // ---- hit reactions: flinch + stagger shove (brutes/bosses have super armour: smaller reaction, no clip override)
        if (enemy.LastHitTime > seenHit + 0.01f)
        {
            seenHit = enemy.LastHitTime;
            bool armour = enemy.archetype == EnemyArchetype.Boss || enemy.archetype == EnemyArchetype.Brute;
            stagger = armour ? 0.45f : 1f;
            float h = rig.transform.lossyScale.y * 0.75f;
            Vector3 toward = ThirdPersonExplorer.Active != null ? (ThirdPersonExplorer.Active.transform.position - transform.position) : transform.forward;
            toward.y = 0f;
            RogueliteFX.HitSpark(transform.position + Vector3.up * h + toward.normalized * 0.45f, look != null ? Color.Lerp(look.glowColor, Color.white, .5f) : new Color(1f, .9f, .6f), armour ? 1.6f : 1.1f);
            if (!armour && !rig.ActionActive) rig.Play((seenAttack + seenHit) % 2f < 1f ? "HitA" : "HitB", 0.03f, 1.5f, 0.04f, false, false, 1f, 0.2f);
            else if (!armour) rig.Play("HitA", 0.03f, 1.6f, 0.04f, true, false, 0.8f, 0.2f);
        }
        stagger = Mathf.MoveTowards(stagger, 0f, dt * 3.5f);
        rig.flinch = stagger * 0.9f;
        rig.hipOffset = new Vector3(0f, 0f, -0.12f * stagger);

        // ---- boss: specials and phase roars
        if (enemy.archetype == EnemyArchetype.Boss)
        {
            if (enemy.BossPhase != seenPhase) { seenPhase = enemy.BossPhase; rig.Play("Taunt", 0.1f, 1.1f, 0f, false, false, 1f, 0.3f); RogueliteFX.BossPhaseBurst(transform.position, look); }
            int sp = enemy.InSpecial ? enemy.SpecialKind : 0;
            if (sp != seenSpecial)
            {
                seenSpecial = sp;
                if (sp == 1) rig.Play("Taunt", 0.1f, 1.4f, 0f, false, false, 1f, 0.2f);                                  // charge: roar, then run
                else if (sp == 2) rig.Play("JumpChop", 0.1f, RogueliteRig.ClipDuration("JumpChop") * .54f / 1.1f, 0f, false, false, 1f, 0.3f); // slam lands at 1.1 s
                else if (sp == 3) rig.Play("CastLong", 0.1f, RogueliteRig.ClipDuration("CastLong") / 2f, 0f, false, false, 1f, 0.3f);   // volley lasts 2 s
            }
        }

        // ---- locomotion
        float scaleM = rig.transform.lossyScale.y;   // model units -> metres (includes the archetype scale)
        float move = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.1f, 0.9f, speedSmooth));
        bool fast = enemy.archetype == EnemyArchetype.Boss && enemy.InSpecial && enemy.SpecialKind == 1;
        string mv = fast ? "Run" : walkClip;
        float natural = (fast ? 4.56f : walkSpeed) * scaleM;
        float rate = Mathf.Clamp(speedSmooth / Mathf.Max(natural, 0.05f), 0.5f, 2.2f);
        rig.ClearLocomotion();
        rig.AddLocomotion(enemy.archetype == EnemyArchetype.Boss || enemy.archetype == EnemyArchetype.Brute ? "Idle2H" : "IdleCombat", 1f - move);
        rig.AddLocomotion(mv, move);
        rig.LocomotionCycle = Mathf.Lerp(RogueliteRig.ClipDuration("IdleCombat"), RogueliteRig.ClipDuration(mv) / rate, move);
        rig.Evaluate();
    }

    /// <summary>Death: plays the collapse on the detached model (called by RogueliteCharacters.PlayDeath).</summary>
    public void Die()
    {
        if (rig == null) return;
        enabled = false;
        rig.autoEvaluate = true;
        rig.flinch = 0f; rig.hipOffset = Vector3.zero;
        rig.Play(enemy != null && enemy.archetype == EnemyArchetype.Boss ? "DeathB" : "DeathSkel", 0.06f, 1.2f, 0f, false, true);
    }
}

/// <summary>Detached rigged corpse: plays the death clip, rests, then sinks and removes itself.</summary>
public class RogueliteRigCorpse : MonoBehaviour
{
    public float rest = 1.6f;
    private float age;
    private void Update()
    {
        age += Time.deltaTime;
        if (age > rest) transform.position += Vector3.down * Time.deltaTime * 0.9f;
        if (age > rest + 1.4f) Destroy(gameObject);
    }
}
