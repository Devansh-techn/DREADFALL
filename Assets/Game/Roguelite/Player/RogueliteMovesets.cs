using System.Collections.Generic;
using UnityEngine;

/// <summary>One attack: damage and reach relative to the equipped weapon's stats, poise damage, timing and presentation.</summary>
public class MoveSpec
{
    public string name;            // shown in the combat guide and the HUD
    public string clip;            // P5 animation clip (Universal Animation Library)
    public float contact;          // clip time (s) of the contact frame
    public float mult = 1f;        // damage multiplier on the weapon's damage
    public float rangeMul = 1f;    // reach multiplier on the weapon's range
    public float arc;              // swing arc in degrees (0 = weapon arc)
    public float poise = 12f;      // poise (stagger) damage
    public float recovery = 1f;    // input recovery as a fraction of the weapon's swing time
    public float knock = 1f;       // knock-back multiplier
    public float lunge;            // metres the hero steps forward with the strike (negative = back)
    public float hitStop = 0.04f;
    public float shake = 0.06f;
    public float stamina = 1f;     // stamina cost multiplier
    public float windup;           // seconds before the hit lands (0 = on the press)
    public bool radial;            // hits all around (arc ignored)
    public string fx = "";         // presentation cue: "", "slam", "spin", "thrust", "shock", "bash"
    public MoveSpec Clone() { return (MoveSpec)MemberwiseClone(); }
}

/// <summary>A weapon ability (Q) or ultimate (X).</summary>
public class AbilitySpec
{
    public string id, name, description, clip;
    public float cooldown, stamina, duration, mult, poise, radius, speed;
    public int unlockLevel;
}

/// <summary>Everything that makes a weapon play differently: combo chain, heavy and charged attacks, special strikes, defence, abilities.</summary>
public class Moveset
{
    public string weapon, style, summary;
    public MoveSpec[] light;
    public MoveSpec heavy, charged, dash, plunge, retreat, counter, riposte, execution;
    public float chargeTime = 1.1f, chargeMinMult = 2f, chargeMaxMult = 2.8f;
    public float parryWindow = 0.15f, guardReduction = 0.5f, guardStaminaPerDamage = 1.4f;
    public bool shield, heavyArmour;
    public float poisePower = 1f;
    public AbilitySpec ability, ultimate;
}

/// <summary>
/// P5 movesets for the five weapon archetypes. The weapon's PlayerStats (damage, swing time, range, arc, knock-back) stay the
/// numbers the item system produces; a moveset only scales them per strike, so balance, loot and saves are unchanged.
/// The Runed Longsword's first two light strikes keep multiplier 1.0, so the starter still deals exactly 35 per hit.
/// </summary>
public static class RogueliteMovesets
{
    public const int AbilityUnlockLevel = 1;
    public const int UltimateUnlockLevel = 3;
    private static Dictionary<string, Moveset> table;

    public static Moveset For(string weaponId)
    {
        if (table == null) Build();
        Moveset m;
        return weaponId != null && table.TryGetValue(weaponId, out m) ? m : table["longsword"];
    }

    public static IEnumerable<Moveset> All { get { if (table == null) Build(); return table.Values; } }

    private static MoveSpec S(string name, string clip, float contact, float mult, float poise, float recovery)
    {
        return new MoveSpec { name = name, clip = clip, contact = contact, mult = mult, poise = poise, recovery = recovery };
    }

    private static void Build()
    {
        table = new Dictionary<string, Moveset>();

        // ---------------------------------------------------------------- Runed Longsword + shield: disciplined, defensive
        var ls = new Moveset
        {
            weapon = "longsword", style = "Knight's Discipline",
            summary = "Balanced four-strike chain with a shield hook that breaks guards. The shield gives the widest parry window and the strongest block.",
            shield = true, parryWindow = 0.25f, guardReduction = 0.8f, guardStaminaPerDamage = 1.1f, poisePower = 1f,
            light = new[]
            {
                S("Rising Cut", "SwordA", .23f, 1.00f, 14f, 1.00f),
                S("Return Cut", "SwordB", .20f, 1.00f, 14f, 1.00f),
                S("Shield Hook", "Hook", .23f, 1.10f, 30f, 1.05f),
                S("Overhead Cleave", "SwordOverhead", .37f, 1.45f, 32f, 1.55f),
            },
            heavy = S("Crushing Blow", "SwordC", .63f, 1.8f, 42f, 1.7f),
            charged = S("Kingsfall", "SwordOverhead", .37f, 2.0f, 70f, 1.9f),
            dash = S("Lunging Thrust", "SwordDash", .27f, 1.3f, 24f, 1.2f),
            plunge = S("Falling Edge", "SwordOverhead", .37f, 1.6f, 45f, 1.4f),
            retreat = S("Backstep Slash", "SwordB", .20f, 0.9f, 10f, 1.0f),
            counter = S("Counter Slash", "SwordDash", .27f, 2.0f, 40f, 1.1f),
            riposte = S("Riposte", "SwordOverhead", .37f, 2.5f, 999f, 1.3f),
            execution = S("Execution", "SwordCombo", .67f, 4.0f, 0f, 2.2f),
            ability = new AbilitySpec { id = "shield_charge", name = "Shield Charge", clip = "ShieldDash", cooldown = 7f, stamina = 20f, duration = .42f, speed = 15f, mult = 1.4f, poise = 65f, radius = 1.5f,
                description = "Drive forward behind the shield. Every enemy in the path is struck and knocked aside; light enemies are staggered." },
            ultimate = new AbilitySpec { id = "arcane_shockwave", name = "Arcane Shockwave", clip = "SwordOverhead", duration = .55f, mult = 3.5f, poise = 400f, radius = 7f,
                description = "Plant the rune-blade and release a shockwave that staggers everything around you." },
        };
        ls.heavy.windup = .22f; ls.heavy.knock = 1.8f; ls.heavy.hitStop = .08f; ls.heavy.shake = .16f; ls.heavy.stamina = 1.6f; ls.heavy.fx = "slam";
        ls.charged.knock = 2.4f; ls.charged.hitStop = .11f; ls.charged.shake = .25f; ls.charged.stamina = 2.2f; ls.charged.arc = 150f; ls.charged.rangeMul = 1.2f; ls.charged.fx = "slam";
        ls.light[2].knock = 1.2f; ls.light[2].fx = "bash";
        ls.light[3].knock = 1.5f; ls.light[3].lunge = .6f; ls.light[3].hitStop = .07f; ls.light[3].shake = .1f;
        ls.dash.lunge = 2.4f; ls.dash.rangeMul = 1.15f; ls.dash.fx = "thrust";
        ls.plunge.radial = true; ls.plunge.rangeMul = 1.1f; ls.plunge.hitStop = .08f; ls.plunge.shake = .2f; ls.plunge.fx = "slam";
        ls.retreat.lunge = -1.4f;
        ls.counter.lunge = 1.6f; ls.counter.hitStop = .09f; ls.counter.fx = "thrust";
        ls.riposte.hitStop = .12f; ls.riposte.shake = .22f; ls.riposte.knock = 1.6f;
        ls.execution.hitStop = .14f; ls.execution.shake = .3f;
        table[ls.weapon] = ls;

        // ---------------------------------------------------------------- Twin Daggers: fast, evasive, counter-focused
        var dg = new Moveset
        {
            weapon = "daggers", style = "Shadow Dance",
            summary = "Five quick strikes, cheap stamina, the best perfect-dodge counters. Weak guard: dodge instead of blocking.",
            parryWindow = 0.12f, guardReduction = 0.45f, guardStaminaPerDamage = 1.8f, poisePower = 0.7f, chargeTime = .8f, chargeMinMult = 1.8f, chargeMaxMult = 2.4f,
            light = new[]
            {
                S("Quick Slash", "SwordA", .23f, 1.00f, 8f, 0.9f),
                S("Reverse Slash", "SwordB", .20f, 1.00f, 8f, 0.9f),
                S("Low Hook", "Hook", .23f, 1.05f, 10f, 0.9f),
                S("Cross Cut", "Cross", .20f, 1.10f, 10f, 1.0f),
                S("Shadow Flurry", "SwordDash", .27f, 1.5f, 18f, 1.5f),
            },
            heavy = S("Twin Pierce", "SwordDash", .27f, 1.6f, 22f, 1.4f),
            charged = S("Assassin's Mark", "SwordDash", .27f, 1.8f, 30f, 1.5f),
            dash = S("Gutting Rush", "SwordDash", .27f, 1.35f, 14f, 1.0f),
            plunge = S("Falling Fangs", "SwordOverhead", .37f, 1.5f, 25f, 1.2f),
            retreat = S("Fade Cut", "SwordB", .20f, 1.0f, 6f, 0.8f),
            counter = S("Shadow Counter", "SwordDash", .27f, 2.6f, 35f, 1.0f),
            riposte = S("Twist the Knife", "SwordDash", .27f, 2.6f, 999f, 1.2f),
            execution = S("Execution", "SwordCombo", .67f, 4.0f, 0f, 2.0f),
            ability = new AbilitySpec { id = "shadow_dash", name = "Shadow Dash", clip = "Roll", cooldown = 5f, stamina = 15f, duration = .26f, speed = 27f, mult = 1.25f, poise = 25f, radius = 1.4f,
                description = "Vanish into shadow and dash straight through enemies, cutting each one you pass. You cannot be hit during the dash." },
            ultimate = new AbilitySpec { id = "thousand_cuts", name = "Thousand Cuts", clip = "SwordCombo", duration = 1.2f, mult = 0.9f, poise = 60f, radius = 4f,
                description = "A storm of six rapid strikes against every enemy near you." },
        };
        dg.light[4].lunge = .9f; dg.light[4].fx = "thrust";
        dg.heavy.windup = .15f; dg.heavy.lunge = 1.2f; dg.heavy.fx = "thrust";
        dg.charged.lunge = 2.4f; dg.charged.fx = "thrust";
        dg.dash.lunge = 2.6f; dg.dash.fx = "thrust";
        dg.plunge.radial = true;
        dg.retreat.lunge = -1.8f;
        dg.counter.lunge = 1.8f; dg.counter.fx = "thrust";
        table[dg.weapon] = dg;

        // ---------------------------------------------------------------- Hunter's Spear: reach and spacing
        var sp = new Moveset
        {
            weapon = "spear", style = "Hunter's Reach",
            summary = "Three long thrusts that hit before enemies reach you. Narrow: aim it. Keep distance with retreating strikes.",
            parryWindow = 0.16f, guardReduction = 0.55f, guardStaminaPerDamage = 1.5f, poisePower = 0.9f,
            light = new[]
            {
                S("Quick Thrust", "SwordDash", .27f, 1.00f, 12f, 1.0f),
                S("Twin Thrust", "SwordDash", .27f, 1.05f, 12f, 1.0f),
                S("Sweeping Haft", "SwordB", .20f, 1.25f, 24f, 1.4f),
            },
            heavy = S("Impaling Thrust", "SwordDash", .27f, 1.9f, 38f, 1.6f),
            charged = S("Skewer", "SwordDash", .27f, 2.0f, 55f, 1.8f),
            dash = S("Charging Lance", "SwordDash", .27f, 1.5f, 28f, 1.2f),
            plunge = S("Falling Spike", "SwordOverhead", .37f, 1.7f, 40f, 1.3f),
            retreat = S("Withdraw Thrust", "SwordDash", .27f, 1.0f, 10f, 1.0f),
            counter = S("Counter Pierce", "SwordDash", .27f, 2.2f, 40f, 1.1f),
            riposte = S("Pinning Strike", "SwordDash", .27f, 2.5f, 999f, 1.3f),
            execution = S("Execution", "SwordCombo", .67f, 4.0f, 0f, 2.2f),
            ability = new AbilitySpec { id = "piercing_lunge", name = "Piercing Lunge", clip = "SwordDash", cooldown = 7f, stamina = 20f, duration = .32f, speed = 22f, mult = 1.8f, poise = 50f, radius = 1.2f,
                description = "A long lunge that pierces through every enemy in a line." },
            ultimate = new AbilitySpec { id = "heaven_pierce", name = "Heaven Pierce", clip = "Throw", duration = .6f, mult = 4f, poise = 300f, radius = 12f,
                description = "Hurl a spear of light down a 12 m line." },
        };
        foreach (var m in sp.light) { m.arc = 50f; m.rangeMul = 1.1f; m.fx = "thrust"; }
        sp.light[2].arc = 160f; sp.light[2].rangeMul = 0.9f; sp.light[2].fx = "";
        sp.heavy.windup = .25f; sp.heavy.arc = 40f; sp.heavy.rangeMul = 1.35f; sp.heavy.fx = "thrust";
        sp.charged.arc = 40f; sp.charged.rangeMul = 1.6f; sp.charged.fx = "thrust";
        sp.dash.arc = 45f; sp.dash.lunge = 3f; sp.dash.rangeMul = 1.2f; sp.dash.fx = "thrust";
        sp.retreat.arc = 50f; sp.retreat.lunge = -2f; sp.retreat.rangeMul = 1.2f;
        sp.counter.arc = 50f; sp.counter.lunge = 1.4f; sp.counter.rangeMul = 1.2f;
        sp.riposte.arc = 50f; sp.plunge.radial = true;
        table[sp.weapon] = sp;

        // ---------------------------------------------------------------- Greataxe: wide, heavy, armoured swings
        var ax = new Moveset
        {
            weapon = "greataxe", style = "Reaver",
            summary = "Three wide cleaves. Heavy attacks have super armour: you are not interrupted while winding up. Slow to guard.",
            parryWindow = 0.13f, guardReduction = 0.6f, guardStaminaPerDamage = 1.3f, poisePower = 1.5f, heavyArmour = true, chargeTime = 1.3f, chargeMinMult = 2.1f, chargeMaxMult = 3f,
            light = new[]
            {
                S("Wide Cleave", "SwordB", .20f, 1.00f, 22f, 1.0f),
                S("Backhand Cleave", "SwordA", .23f, 1.15f, 24f, 1.05f),
                S("Reaving Spin", "SwordC", .63f, 1.5f, 40f, 1.6f),
            },
            heavy = S("Sundering Chop", "SwordOverhead", .37f, 1.9f, 55f, 1.7f),
            charged = S("Headsman", "SwordOverhead", .37f, 2.1f, 85f, 1.9f),
            dash = S("Rushing Cleave", "SwordDash", .27f, 1.35f, 30f, 1.2f),
            plunge = S("Earth Splitter", "SwordOverhead", .37f, 1.8f, 60f, 1.5f),
            retreat = S("Guarding Sweep", "SwordB", .20f, 1.0f, 18f, 1.1f),
            counter = S("Vengeful Cleave", "SwordC", .63f, 2.2f, 60f, 1.4f),
            riposte = S("Decapitator", "SwordOverhead", .37f, 2.6f, 999f, 1.4f),
            execution = S("Execution", "SwordCombo", .67f, 4.2f, 0f, 2.4f),
            ability = new AbilitySpec { id = "blade_storm", name = "Blade Storm", clip = "SwordC", cooldown = 9f, stamina = 25f, duration = 1.5f, mult = .55f, poise = 16f, radius = 3.1f,
                description = "Spin with the axe for 1.5 s, striking everything around you every quarter-second. You can steer while spinning." },
            ultimate = new AbilitySpec { id = "executioners_wrath", name = "Executioner's Wrath", clip = "SwordOverhead", duration = .7f, mult = 4.2f, poise = 400f, radius = 5f,
                description = "A leaping overhead blow that splits the ground around you." },
        };
        foreach (var m in ax.light) { m.arc = 200f; m.knock = 1.3f; m.hitStop = .06f; m.shake = .1f; }
        ax.light[2].radial = true; ax.light[2].fx = "spin";
        ax.heavy.windup = .3f; ax.heavy.knock = 2f; ax.heavy.hitStop = .1f; ax.heavy.shake = .2f; ax.heavy.stamina = 1.7f; ax.heavy.fx = "slam";
        ax.charged.knock = 2.6f; ax.charged.hitStop = .13f; ax.charged.shake = .3f; ax.charged.stamina = 2.2f; ax.charged.arc = 180f; ax.charged.fx = "slam";
        ax.dash.lunge = 2f; ax.plunge.radial = true; ax.plunge.fx = "slam"; ax.retreat.lunge = -1f; ax.counter.radial = true; ax.counter.fx = "spin";
        table[ax.weapon] = ax;

        // ---------------------------------------------------------------- Warhammer: crushing, stagger-focused
        var wh = new Moveset
        {
            weapon = "warhammer", style = "Crusher",
            summary = "Slow, enormous poise damage: two hammer blows stagger most enemies. Heavy attacks have super armour and shake the ground.",
            parryWindow = 0.13f, guardReduction = 0.6f, guardStaminaPerDamage = 1.2f, poisePower = 2f, heavyArmour = true, chargeTime = 1.4f, chargeMinMult = 2.2f, chargeMaxMult = 3.2f,
            light = new[]
            {
                S("Hammer Swing", "SwordB", .20f, 1.00f, 30f, 1.0f),
                S("Upswing", "SwordA", .23f, 1.2f, 34f, 1.05f),
                S("Skull Crusher", "SwordOverhead", .37f, 1.6f, 55f, 1.6f),
            },
            heavy = S("Ground Breaker", "SwordOverhead", .37f, 1.9f, 70f, 1.8f),
            charged = S("Meteor", "SwordOverhead", .37f, 2.2f, 110f, 2.0f),
            dash = S("Battering Charge", "ShieldDash", .03f, 1.3f, 40f, 1.2f),
            plunge = S("Falling Hammer", "SwordOverhead", .37f, 1.9f, 80f, 1.5f),
            retreat = S("Haft Shove", "Hook", .23f, 0.9f, 25f, 1.0f),
            counter = S("Retribution", "SwordOverhead", .37f, 2.2f, 80f, 1.4f),
            riposte = S("Bone Breaker", "SwordOverhead", .37f, 2.6f, 999f, 1.4f),
            execution = S("Execution", "SwordCombo", .67f, 4.2f, 0f, 2.4f),
            ability = new AbilitySpec { id = "ground_slam", name = "Ground Slam", clip = "SwordOverhead", cooldown = 9f, stamina = 25f, duration = .5f, mult = 1.8f, poise = 95f, radius = 4.5f,
                description = "Leap and slam the hammer down: a shockwave staggers and throws back everything within 4.5 m." },
            ultimate = new AbilitySpec { id = "earthshatter", name = "Earthshatter", clip = "SwordOverhead", duration = .8f, mult = 3.8f, poise = 500f, radius = 8f,
                description = "Shatter the ground in a wide ring: every enemy within 8 m is staggered and thrown back." },
        };
        foreach (var m in wh.light) { m.knock = 1.5f; m.hitStop = .07f; m.shake = .12f; }
        wh.light[2].fx = "slam"; wh.light[2].arc = 120f;
        wh.heavy.windup = .34f; wh.heavy.knock = 2.4f; wh.heavy.hitStop = .12f; wh.heavy.shake = .24f; wh.heavy.stamina = 1.7f; wh.heavy.fx = "slam"; wh.heavy.arc = 140f;
        wh.charged.knock = 3f; wh.charged.hitStop = .14f; wh.charged.shake = .32f; wh.charged.stamina = 2.3f; wh.charged.radial = true; wh.charged.fx = "slam";
        wh.dash.lunge = 2.2f; wh.dash.fx = "bash"; wh.plunge.radial = true; wh.plunge.fx = "slam"; wh.retreat.lunge = -1.2f; wh.retreat.fx = "bash";
        table[wh.weapon] = wh;
    }
}
