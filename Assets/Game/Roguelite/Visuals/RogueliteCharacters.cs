using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Original procedural character models and procedural animation (the project has no Animation module, so animation is
/// code-driven transforms). Models are baked once per design (RogueliteVisualCache) and shared by every instance.
/// Visual only: colliders, damage, rewards and saves are untouched.
/// </summary>
public static class RogueliteCharacters
{
    private static Material heroSteel, heroDarkSteel, heroCloth, heroLeather, heroSkin, heroGold, heroGlow;

    private static void HeroMaterials()
    {
        if (heroSteel != null) return;
        heroSteel = RogueliteLook.Std("Hero_Steel", new Color(.66f, .68f, .72f), "metal", 1.5f, .78f, .9f);
        heroDarkSteel = RogueliteLook.Std("Hero_DarkSteel", new Color(.18f, .19f, .22f), "metal", 1.5f, .6f, .85f);
        heroCloth = RogueliteLook.Std("Hero_Tabard", new Color(.12f, .22f, .38f), "cloth", 2f, .1f);
        heroLeather = RogueliteLook.Std("Hero_Leather", new Color(.32f, .2f, .13f), "planks", 2f, .25f);
        heroSkin = RogueliteLook.Std("Hero_Skin", new Color(.78f, .58f, .45f), null, 1f, .3f);
        heroGold = RogueliteLook.Std("Hero_Gold", new Color(1f, .76f, .32f), "metal", 1f, .85f, 1f, new Color(.12f, .08f, .01f));
        heroGlow = RogueliteLook.Std("Hero_RuneGlow", new Color(.4f, .85f, 1f), null, 1f, .5f, 0f, new Color(.8f, 1.8f, 2.4f));
    }

    private static Matrix4x4 M(float x, float y, float z) { return Matrix4x4.Translate(new Vector3(x, y, z)); }
    private static Matrix4x4 M(float x, float y, float z, float ex, float ey, float ez) { return Matrix4x4.TRS(new Vector3(x, y, z), Quaternion.Euler(ex, ey, ez), Vector3.one); }
    private static Matrix4x4 M(float x, float y, float z, float ex, float ey, float ez, float sx, float sy, float sz) { return Matrix4x4.TRS(new Vector3(x, y, z), Quaternion.Euler(ex, ey, ez), new Vector3(sx, sy, sz)); }

    private static Transform Pivot(Transform parent, string name, Vector3 local)
    {
        var t = new GameObject(name).transform;
        t.SetParent(parent, false);
        t.localPosition = local;
        return t;
    }

    // =====================================================================================================  HERO
    /// <summary>Builds the armoured knight under playerRoot/PlayerVisual. Returns the right-arm pivot (weapon pivot).</summary>
    /// <summary>P5 hero model on (default). Off: the P4 KayKit knight (kept as the tested fallback).</summary>
    public static bool UseP5Hero = true;
    /// <summary>P5 enemy models (Orc / Elf / Imp). On in the Proving Grounds vertical slice; realms keep P4 until stage 7.</summary>
    public static bool UseP5Enemies;

    public static Transform BuildHero(Transform playerRoot)
    {
        // P5: realistic-proportion warrior (Quaternius CC0) with the Universal Animation Library and the action-combat driver.
        if (UseP5Hero && RogueliteP5Lib.Ensure())
        {
            var pv5 = new GameObject("PlayerVisual").transform;
            pv5.SetParent(playerRoot, false);
            var look5 = new RogueliteP5Lib.Look { tint = new Color(.94f, .92f, .9f), rim = new Color(.28f, .3f, .36f) };
            RogueliteRig rig5 = RogueliteP5Lib.SpawnCharacter("Hero", pv5, 1.95f, look5);
            if (rig5 != null)
            {
                var drv5 = pv5.gameObject.AddComponent<RogueliteP5Hero>();
                drv5.rig = rig5;
                // Soft warm fill that travels with the hero (no shadows): keeps the warrior readable in dark halls.
                var fill = new GameObject("HeroFillLight").AddComponent<Light>();
                fill.transform.SetParent(pv5, false);
                fill.transform.localPosition = new Vector3(0.4f, 2.3f, -1.4f);
                fill.type = LightType.Point; fill.range = 4.5f; fill.intensity = 0.55f; fill.color = new Color(1f, .86f, .72f); fill.shadows = LightShadows.None;
                Transform hand = rig5.Bone("hand_r");
                if (hand != null) return hand;
            }
            Object.Destroy(pv5.gameObject);
        }
        // P4: rigged, skeletally animated KayKit knight (CC0) when the baked assets load; otherwise the P3 procedural knight.
        if (RogueliteAssetLib.Ensure())
        {
            var pv = new GameObject("PlayerVisual").transform;
            pv.SetParent(playerRoot, false);
            var look = new RogueliteAssetLib.Look { tint = new Color(.92f, .9f, .9f), smooth = .32f, metal = .25f };
            RogueliteRig rig = RogueliteAssetLib.SpawnCharacter("Knight", pv, 1.86f, look);
            if (rig != null)
            {
                var drv = pv.gameObject.AddComponent<RogueliteRigHero>();
                drv.rig = rig;
                Transform slot = rig.Bone("handslot.r");
                if (slot != null) return slot;
            }
            Object.Destroy(pv.gameObject);
        }
        return BuildProceduralHero(playerRoot);
    }

    private static Transform BuildProceduralHero(Transform playerRoot)
    {
        HeroMaterials();
        var visual = new GameObject("PlayerVisual").transform;
        visual.SetParent(playerRoot, false);

        Transform hips = Pivot(visual, "Hips", new Vector3(0, 0.98f, 0));
        Transform torso = Pivot(hips, "Torso", Vector3.zero);
        RogueliteVisualCache.Place(RogueliteVisualCache.Model("hero_torso", b =>
        {
            b.uvScale = 2f;
            b.Cylinder(heroSteel, M(0, 0.08f, 0), 0.25f, 0.33f, 0f, 0.5f, 8, true, true);          // cuirass
            b.Box(heroSteel, M(0, 0.32f, 0.17f, -8, 0, 0), new Vector3(0.38f, 0.32f, 0.12f), 0.04f); // breastplate ridge
            b.Box(heroGold, M(0, 0.32f, 0.235f, -8, 0, 0), new Vector3(0.05f, 0.26f, 0.03f), 0.01f); // gold spine
            b.Cylinder(heroLeather, M(0, 0, 0), 0.27f, 0.27f, -0.02f, 0.1f, 8, true, true);          // belt
            b.Box(heroGold, M(0, 0.04f, 0.27f), new Vector3(0.12f, 0.09f, 0.03f), 0.012f);           // buckle
            b.Cylinder(heroDarkSteel, M(0, 0, 0), 0.24f, 0.3f, -0.32f, 0f, 8, false, true);          // faulds (skirt plates)
            b.Card(heroCloth, M(0, -0.5f, 0.27f, -4, 0, 0), 0.3f, 0.5f);                             // tabard front
            b.Card(heroCloth, M(0, -0.5f, -0.27f, 4, 0, 0), 0.3f, 0.5f);                             // tabard back
            b.Cylinder(heroDarkSteel, M(0, 0.55f, 0), 0.2f, 0.14f, 0f, 0.1f, 8, true, false);        // gorget
            b.Sphere(heroSteel, M(-0.36f, 0.5f, 0, 0, 0, 0, 1.05f, 0.8f, 1.05f), 0.17f, 5, 8);        // pauldrons
            b.Sphere(heroSteel, M(0.36f, 0.5f, 0, 0, 0, 0, 1.05f, 0.8f, 1.05f), 0.17f, 5, 8);
            b.Box(heroGold, M(-0.36f, 0.6f, 0, 0, 0, 20), new Vector3(0.22f, 0.03f, 0.2f), 0.01f);
            b.Box(heroGold, M(0.36f, 0.6f, 0, 0, 0, -20), new Vector3(0.22f, 0.03f, 0.2f), 0.01f);
            b.Box(heroGlow, M(0, 0.3f, 0.245f, -8, 0, 0), new Vector3(0.025f, 0.025f, 0.02f), 0f);   // rune gem
        }), torso, "TorsoModel", Vector3.zero, Quaternion.identity);

        Transform head = Pivot(torso, "Head", new Vector3(0, 0.66f, 0));
        RogueliteVisualCache.Place(RogueliteVisualCache.Model("hero_head", b =>
        {
            b.uvScale = 2f;
            b.Sphere(heroSkin, M(0, 0.1f, 0.02f), 0.13f, 5, 8);
            b.Lathe(heroSteel, M(0, 0, 0), new[] { new Vector2(0.16f, 0f), new Vector2(0.17f, 0.12f), new Vector2(0.155f, 0.22f), new Vector2(0.1f, 0.3f), new Vector2(0.0f, 0.33f) }, 10);
            b.Box(heroDarkSteel, M(0, 0.13f, 0.15f), new Vector3(0.2f, 0.035f, 0.04f), 0.01f);       // visor slit
            b.Box(heroSteel, M(0, 0.06f, 0.15f), new Vector3(0.05f, 0.12f, 0.05f), 0.015f);          // nose guard
            b.Box(heroGold, M(0, 0.25f, 0, 0, 0, 0), new Vector3(0.03f, 0.14f, 0.3f), 0.01f);        // crest
            b.Horn(heroGold, M(0.13f, 0.2f, 0, 0, 0, -50), 0.035f, 0.16f, 50f, 4, 5);                // wing-like crest horns
            b.Horn(heroGold, M(-0.13f, 0.2f, 0, 0, 180, -50), 0.035f, 0.16f, 50f, 4, 5);
        }), head, "HeadModel", Vector3.zero, Quaternion.identity);

        Transform cape = Pivot(torso, "Cape", new Vector3(0, 0.56f, -0.24f));
        RogueliteVisualCache.Place(RogueliteVisualCache.Model("hero_cape", b =>
        {
            for (int i = 0; i < 4; i++)
                b.Card(heroCloth, M(0, -0.28f * (i + 1), -0.015f * i, 3 + i * 3, 0, 0, 1f + i * 0.08f, 1f, 1f), 0.56f, 0.29f);
        }), cape, "CapeModel", Vector3.zero, Quaternion.identity, true);

        // Arms: shoulders are pivots; the right one carries the sword (WeaponPivot).
        Transform armL = Pivot(torso, "ArmL", new Vector3(-0.38f, 0.48f, 0));
        Transform weaponPivot = Pivot(torso, "WeaponPivot", new Vector3(0.38f, 0.48f, 0));
        var armModel = RogueliteVisualCache.Model("hero_arm", b =>
        {
            b.uvScale = 2f;
            b.Cylinder(heroDarkSteel, M(0, -0.32f, 0), 0.075f, 0.085f, 0f, 0.32f, 7, true, true);   // upper arm (mail)
            b.Sphere(heroSteel, M(0, -0.33f, 0), 0.075f, 4, 7);                                     // elbow cop
            b.Cylinder(heroSteel, M(0, -0.62f, 0), 0.085f, 0.07f, 0f, 0.29f, 7, true, true);         // vambrace
            b.Box(heroLeather, M(0, -0.68f, 0.02f), new Vector3(0.1f, 0.1f, 0.12f), 0.03f);          // gauntlet
        });
        RogueliteVisualCache.Place(armModel, armL, "ArmLModel", Vector3.zero, Quaternion.identity);
        RogueliteVisualCache.Place(armModel, weaponPivot, "ArmRModel", Vector3.zero, Quaternion.identity);

        Transform hand = Pivot(weaponPivot, "Hand", new Vector3(0, -0.68f, 0.03f));
        Transform sword = Pivot(hand, "Sword", Vector3.zero);
        RogueliteVisualCache.Place(RogueliteVisualCache.Model("hero_sword", b =>
        {
            b.uvScale = 3f;
            b.Cylinder(heroLeather, M(0, -0.1f, 0), 0.022f, 0.022f, 0f, 0.2f, 6, true, true);       // grip
            b.Sphere(heroGold, M(0, -0.12f, 0), 0.035f, 4, 6);                                     // pommel
            b.Box(heroGold, M(0, 0.11f, 0), new Vector3(0.26f, 0.035f, 0.05f), 0.012f);            // crossguard
            b.Box(heroSteel, M(0, 0.5f, 0), new Vector3(0.07f, 0.74f, 0.012f), 0.004f);             // blade
            b.Cylinder(heroSteel, M(0, 0.87f, 0, 0, 45, 0), 0.05f, 0.0f, 0f, 0.14f, 4, false, false); // tip
            b.Box(heroGlow, M(0, 0.42f, 0.008f), new Vector3(0.012f, 0.5f, 0.004f), 0f);            // runed fuller
        }), sword, "SwordModel", Vector3.zero, Quaternion.identity);
        Transform tip = Pivot(sword, "BladeTip", new Vector3(0, 0.95f, 0));

        // Legs
        Transform legL = Pivot(hips, "LegL", new Vector3(-0.14f, -0.08f, 0));
        Transform legR = Pivot(hips, "LegR", new Vector3(0.14f, -0.08f, 0));
        var legModel = RogueliteVisualCache.Model("hero_leg", b =>
        {
            b.uvScale = 2f;
            b.Cylinder(heroDarkSteel, M(0, -0.44f, 0), 0.08f, 0.11f, 0f, 0.44f, 7, true, true);     // thigh
            b.Sphere(heroSteel, M(0, -0.45f, 0.04f), 0.075f, 4, 7);                                // knee cop
            b.Cylinder(heroSteel, M(0, -0.84f, 0), 0.07f, 0.085f, 0f, 0.4f, 7, true, true);         // greave
            b.Box(heroLeather, M(0, -0.88f, 0.05f), new Vector3(0.13f, 0.1f, 0.26f), 0.035f);       // boot
        });
        RogueliteVisualCache.Place(legModel, legL, "LegLModel", Vector3.zero, Quaternion.identity);
        RogueliteVisualCache.Place(legModel, legR, "LegRModel", Vector3.zero, Quaternion.identity);

        // Weapon trail
        var trail = tip.gameObject.AddComponent<TrailRenderer>();
        trail.time = 0.16f;
        trail.minVertexDistance = 0.03f;
        trail.widthCurve = new AnimationCurve(new Keyframe(0, 0.5f), new Keyframe(1, 0f));
        trail.widthMultiplier = 1f;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(new Color(.7f, .95f, 1f), 0), new GradientColorKey(new Color(.3f, .6f, 1f), 1) },
                  new[] { new GradientAlphaKey(0.9f, 0), new GradientAlphaKey(0f, 1) });
        trail.colorGradient = g;
        trail.sharedMaterial = RogueliteLook.ParticleAdditive;
        trail.emitting = false;
        trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        var anim = visual.gameObject.AddComponent<RogueliteHeroAnimator>();
        anim.hips = hips; anim.torso = torso; anim.head = head; anim.cape = cape;
        anim.armL = armL; anim.armR = weaponPivot; anim.legL = legL; anim.legR = legR; anim.sword = sword; anim.trail = trail;
        return weaponPivot;
    }

    // =====================================================================================================  ENEMIES
    /// <summary>Builds the biome's enemy model under the enemy root (which keeps its gameplay collider).</summary>
    public static RogueliteEnemyAnimator BuildEnemy(Transform root, string biome, RogueliteLook look)
    {
        // P5 vertical slice: realistic-proportion enemies (built in Start, once the archetype is configured).
        if (UseP5Enemies && RogueliteP5Lib.Ensure())
        {
            var v5 = new GameObject("EnemyVisual").transform;
            v5.SetParent(root, false);
            v5.gameObject.AddComponent<RogueliteP5EnemyPicker>();
            return null;
        }
        // P4: rigged skeleton per archetype (built in its Start, once the archetype is configured).
        if (RogueliteAssetLib.Ensure())
        {
            var v = new GameObject("EnemyVisual").transform;
            v.SetParent(root, false);
            var drv = v.gameObject.AddComponent<RogueliteRigEnemy>();
            drv.look = look;
            return null;
        }
        return BuildProceduralEnemy(root, biome, look);
    }

    private static RogueliteEnemyAnimator BuildProceduralEnemy(Transform root, string biome, RogueliteLook look)
    {
        var visual = new GameObject("EnemyVisual").transform;
        visual.SetParent(root, false);
        var a = visual.gameObject.AddComponent<RogueliteEnemyAnimator>();
        Transform hips = Pivot(visual, "Hips", new Vector3(0, 1f, 0));
        a.hips = hips;
        string k = "enemy_" + biome + "_";
        Material body = look.enemyBody, skin = look.enemySkin ?? look.enemyBody, armor = look.enemyArmor ?? look.metal, glowM = look.enemyGlow, dark = look.dark;
        switch (biome)
        {
            case "InfernalArena":
            {   // Ember Fiend: lean horned demon with burning cracks and a tail
                a.legged = true; a.hoverHeight = 0f;
                Place(k + "torso", hips, Vector3.zero, b => {
                    b.Cylinder(body, M(0, 0f, 0), 0.22f, 0.4f, 0f, 0.62f, 7, true, true);
                    b.Box(glowM, M(0, 0.34f, 0.27f, -10, 0, 0), new Vector3(0.05f, 0.35f, 0.02f), 0f);
                    b.Box(glowM, M(0.12f, 0.3f, 0.24f, -10, 0, 25), new Vector3(0.03f, 0.2f, 0.02f), 0f);
                    b.Box(glowM, M(-0.12f, 0.3f, 0.24f, -10, 0, -25), new Vector3(0.03f, 0.2f, 0.02f), 0f);
                    b.Horn(skin, M(0, 0.05f, -0.25f, 120, 0, 0), 0.08f, 0.9f, -60f, 6, 5);            // tail
                    b.Sphere(skin, M(-0.42f, 0.56f, 0, 0, 0, 0, 1.1f, 0.8f, 1f), 0.16f, 4, 7);
                    b.Sphere(skin, M(0.42f, 0.56f, 0, 0, 0, 0, 1.1f, 0.8f, 1f), 0.16f, 4, 7);
                }, a, "torso");
                Place(k + "head", a.torso, new Vector3(0, 0.72f, 0.05f), b => {
                    b.Sphere(body, M(0, 0.1f, 0, 0, 0, 0, 1f, 1.05f, 1.15f), 0.19f, 5, 8);
                    b.Box(skin, M(0, 0.02f, 0.18f), new Vector3(0.2f, 0.07f, 0.1f), 0.03f);
                    b.Box(glowM, M(-0.07f, 0.12f, 0.18f), new Vector3(0.06f, 0.025f, 0.02f), 0f);
                    b.Box(glowM, M(0.07f, 0.12f, 0.18f), new Vector3(0.06f, 0.025f, 0.02f), 0f);
                    b.Horn(dark, M(0.13f, 0.2f, 0, -20, 0, -35), 0.06f, 0.45f, 70f, 6, 6);
                    b.Horn(dark, M(-0.13f, 0.2f, 0, -20, 180, -35), 0.06f, 0.45f, 70f, 6, 6);
                }, a, "head");
                Arms(a, k, new Vector3(0.46f, 0.52f, 0), b => {
                    b.Cylinder(body, M(0, -0.38f, 0), 0.07f, 0.1f, 0f, 0.38f, 6, true, true);
                    b.Cylinder(body, M(0, -0.72f, 0), 0.06f, 0.075f, 0f, 0.34f, 6, true, true);
                    for (int i = -1; i <= 1; i++) b.Horn(dark, M(i * 0.035f, -0.74f, 0.03f, 180, 0, 0), 0.02f, 0.18f, 30f, 3, 4);
                });
                Legs(a, k, 0.17f, b => {
                    b.Cylinder(body, M(0, -0.5f, 0), 0.08f, 0.12f, 0f, 0.5f, 6, true, true);
                    b.Cylinder(skin, M(0, -0.92f, 0.04f, 15, 0, 0), 0.05f, 0.08f, 0f, 0.42f, 6, true, true);
                    b.Box(dark, M(0, -0.96f, 0.12f), new Vector3(0.12f, 0.06f, 0.2f), 0.02f);
                });
                break;
            }
            case "EnchantedForest":
            {   // Thornling: walking treant with branch arms and a leafy crown
                a.legged = true;
                Place(k + "torso", hips, Vector3.zero, b => {
                    b.uvScale = 1.5f;
                    b.Cylinder(body, M(0, -0.1f, 0), 0.32f, 0.26f, 0f, 0.8f, 7, false, true, 0.4f);
                    b.Box(glowM, M(0, 0.45f, 0.26f), new Vector3(0.12f, 0.08f, 0.02f), 0f);
                    for (int i = 0; i < 5; i++)
                        b.Sphere(skin, M(Mathf.Cos(i * 1.3f) * 0.22f, 0.85f + (i % 2) * 0.12f, Mathf.Sin(i * 1.3f) * 0.22f, 0, 0, 0, 1.2f, 0.9f, 1.2f), 0.26f, 4, 7);
                    b.Card(look.foliage, M(0.2f, 0.75f, 0.1f, 0, 30, 15), 0.6f, 0.5f);
                    b.Card(look.foliage, M(-0.2f, 0.75f, -0.1f, 0, -50, -15), 0.6f, 0.5f);
                }, a, "torso");
                Place(k + "head", a.torso, new Vector3(0, 0.58f, 0.2f), b => {
                    b.Box(glowM, M(-0.08f, 0f, 0.07f), new Vector3(0.06f, 0.04f, 0.02f), 0f);
                    b.Box(glowM, M(0.08f, 0f, 0.07f), new Vector3(0.06f, 0.04f, 0.02f), 0f);
                }, a, "head");
                Arms(a, k, new Vector3(0.36f, 0.55f, 0), b => {
                    b.Horn(body, M(0, 0f, 0, 180, 0, 0), 0.09f, 0.8f, 25f, 5, 6);
                    b.Horn(body, M(0, -0.4f, 0, 180, 0, 40), 0.04f, 0.35f, -30f, 3, 5);
                    b.Horn(body, M(0, -0.55f, 0, 180, 0, -35), 0.035f, 0.3f, 30f, 3, 5);
                });
                Legs(a, k, 0.16f, b => {
                    b.Cylinder(body, M(0, -0.95f, 0), 0.16f, 0.1f, 0f, 0.95f, 6, true, false, 0.3f);
                    b.Horn(body, M(0.08f, -0.95f, 0.05f, 100, 0, 0), 0.05f, 0.3f, 20f, 3, 5);
                    b.Horn(body, M(-0.08f, -0.95f, 0.05f, 100, 0, 0), 0.05f, 0.3f, -20f, 3, 5);
                });
                break;
            }
            case "ForgottenDungeon":
            {   // Bone Warden: armoured skeleton with a rusted sword
                a.legged = true;
                Place(k + "torso", hips, Vector3.zero, b => {
                    b.Cylinder(body, M(0, 0f, 0), 0.05f, 0.05f, 0f, 0.62f, 6, true, true);         // spine
                    for (int i = 0; i < 4; i++) b.Cylinder(body, M(0, 0.22f + i * 0.09f, 0), 0.2f - i * 0.01f, 0.2f - i * 0.01f, 0f, 0.035f, 9, true, true);   // ribs
                    b.Cylinder(armor, M(0, 0.3f, 0), 0.25f, 0.29f, 0f, 0.36f, 7, true, false);    // rusted breastplate
                    b.Cylinder(skin, M(0, -0.25f, 0), 0.26f, 0.2f, 0f, 0.3f, 7, false, true);     // rags
                    b.Box(armor, M(-0.34f, 0.62f, 0, 0, 0, 25), new Vector3(0.2f, 0.06f, 0.22f), 0.02f);
                    b.Box(armor, M(0.34f, 0.62f, 0, 0, 0, -25), new Vector3(0.2f, 0.06f, 0.22f), 0.02f);
                }, a, "torso");
                Place(k + "head", a.torso, new Vector3(0, 0.75f, 0), b => {
                    b.Sphere(body, M(0, 0.1f, 0, 0, 0, 0, 0.9f, 1f, 1.05f), 0.15f, 5, 8);
                    b.Box(body, M(0, -0.02f, 0.08f), new Vector3(0.14f, 0.06f, 0.1f), 0.02f);      // jaw
                    b.Box(look.enemyGlow, M(-0.055f, 0.11f, 0.13f), new Vector3(0.045f, 0.04f, 0.02f), 0f);
                    b.Box(look.enemyGlow, M(0.055f, 0.11f, 0.13f), new Vector3(0.045f, 0.04f, 0.02f), 0f);
                    b.Lathe(armor, M(0, 0.12f, 0), new[] { new Vector2(0.17f, 0f), new Vector2(0.17f, 0.08f), new Vector2(0.12f, 0.17f), new Vector2(0f, 0.2f) }, 8);
                }, a, "head");
                Arms(a, k, new Vector3(0.36f, 0.56f, 0), b => {
                    b.Cylinder(body, M(0, -0.36f, 0), 0.035f, 0.04f, 0f, 0.36f, 5, true, true);
                    b.Cylinder(body, M(0, -0.7f, 0), 0.03f, 0.035f, 0f, 0.33f, 5, true, true);
                    b.Box(body, M(0, -0.74f, 0.02f), new Vector3(0.07f, 0.08f, 0.07f), 0.02f);
                }, b => {   // right hand: notched sword
                    b.Box(armor, M(0, -0.74f, 0.45f, 90, 0, 0), new Vector3(0.07f, 0.8f, 0.015f), 0.005f);
                    b.Box(dark, M(0, -0.74f, 0.06f), new Vector3(0.22f, 0.04f, 0.05f), 0.01f);
                });
                Legs(a, k, 0.13f, b => {
                    b.Cylinder(body, M(0, -0.48f, 0), 0.04f, 0.05f, 0f, 0.48f, 5, true, true);
                    b.Sphere(body, M(0, -0.5f, 0), 0.055f, 3, 6);
                    b.Cylinder(body, M(0, -0.92f, 0), 0.035f, 0.04f, 0f, 0.42f, 5, true, true);
                    b.Box(armor, M(0, -0.95f, 0.05f), new Vector3(0.1f, 0.07f, 0.22f), 0.02f);
                });
                break;
            }
            case "SkyboundKingdom":
            {   // Sky Sentinel: floating marble construct with a crystal heart, orbiting plates and wings
                a.legged = false; a.hoverHeight = 0.25f;
                Place(k + "torso", hips, Vector3.zero, b => {
                    b.Crystal(look.crystal, M(0, -0.1f, 0), 0.16f, 0.7f, 6);
                    b.Lathe(body, M(0, -0.45f, 0), new[] { new Vector2(0.0f, 0f), new Vector2(0.28f, 0.12f), new Vector2(0.34f, 0.3f), new Vector2(0.2f, 0.42f) }, 8, false);
                    b.Lathe(body, M(0, 0.45f, 0), new[] { new Vector2(0.2f, 0f), new Vector2(0.36f, 0.12f), new Vector2(0.3f, 0.3f), new Vector2(0.0f, 0.4f) }, 8);
                    b.Box(skin, M(0, 0.62f, 0), new Vector3(0.62f, 0.04f, 0.08f), 0.01f);
                    for (int s = -1; s <= 1; s += 2)
                        for (int f = 0; f < 4; f++)
                            b.Box(body, M(s * (0.35f + f * 0.12f), 0.65f - f * 0.05f, -0.12f, 0, s * -20, s * (10 + f * 12)), new Vector3(0.3f, 0.05f, 0.14f), 0.015f);   // wing feathers
                }, a, "torso");
                Place(k + "head", a.torso, new Vector3(0, 0.95f, 0), b => {
                    b.Box(body, M(0, 0.1f, 0), new Vector3(0.24f, 0.26f, 0.24f), 0.05f);
                    b.Box(look.glow, M(0, 0.12f, 0.12f), new Vector3(0.16f, 0.03f, 0.02f), 0f);
                    b.Cylinder(skin, M(0, 0.26f, 0), 0.06f, 0f, 0f, 0.22f, 4, false, false);
                }, a, "head");
                Arms(a, k, new Vector3(0.48f, 0.3f, 0), b => {
                    b.Box(body, M(0, -0.25f, 0), new Vector3(0.16f, 0.4f, 0.16f), 0.04f);
                    b.Box(skin, M(0, -0.5f, 0.02f), new Vector3(0.2f, 0.16f, 0.2f), 0.05f);
                });
                break;
            }
            case "FrozenWasteland":
            {   // Frost Wraith: floating hooded robe with icy claws and a glowing face
                a.legged = false; a.hoverHeight = 0.15f;
                Place(k + "torso", hips, Vector3.zero, b => {
                    b.Lathe(body, M(0, -1f, 0), new[] { new Vector2(0.5f, 0f), new Vector2(0.42f, 0.35f), new Vector2(0.3f, 0.9f), new Vector2(0.26f, 1.5f), new Vector2(0.18f, 1.7f) }, 9, false);
                    for (int i = 0; i < 9; i++) b.Cylinder(body, M(Mathf.Cos(i * 0.7f) * 0.44f, -1f, Mathf.Sin(i * 0.7f) * 0.44f, 180, 0, 0), 0.08f, 0f, 0f, 0.25f, 4, false, false);   // tattered hem
                    b.Crystal(skin, M(-0.3f, 0.5f, -0.05f, 0, 0, 30), 0.07f, 0.45f, 5);
                    b.Crystal(skin, M(0.3f, 0.5f, -0.05f, 0, 0, -30), 0.07f, 0.45f, 5);
                    b.Crystal(skin, M(0.0f, 0.55f, -0.2f, -30, 0, 0), 0.06f, 0.4f, 5);
                }, a, "torso");
                Place(k + "head", a.torso, new Vector3(0, 0.72f, 0.02f), b => {
                    b.Lathe(body, M(0, -0.05f, 0), new[] { new Vector2(0.22f, 0f), new Vector2(0.24f, 0.2f), new Vector2(0.18f, 0.36f), new Vector2(0.0f, 0.46f) }, 9);   // hood
                    b.Box(dark, M(0, 0.12f, 0.17f), new Vector3(0.24f, 0.26f, 0.06f), 0.04f);   // void under the hood
                    b.Box(skin, M(-0.06f, 0.14f, 0.21f), new Vector3(0.05f, 0.03f, 0.02f), 0f);
                    b.Box(skin, M(0.06f, 0.14f, 0.21f), new Vector3(0.05f, 0.03f, 0.02f), 0f);
                }, a, "head");
                Arms(a, k, new Vector3(0.36f, 0.5f, 0), b => {
                    b.Cylinder(body, M(0, -0.55f, 0), 0.06f, 0.12f, 0f, 0.55f, 7, false, true);
                    for (int i = -1; i <= 1; i++) b.Crystal(skin, M(i * 0.04f, -0.6f, 0.03f, 180, 0, i * 10), 0.025f, 0.28f, 4);
                });
                break;
            }
            default:
            {   // Temple Guardian (Lost Kingdom): mossy stone golem with a rune eye and heavy fists
                a.legged = true;
                Place(k + "torso", hips, Vector3.zero, b => {
                    b.uvScale = 1.5f;
                    b.Box(body, M(0, 0.35f, 0, 0, 0, 0), new Vector3(0.85f, 0.7f, 0.55f), 0.09f);
                    b.Box(body, M(0, -0.05f, 0), new Vector3(0.55f, 0.3f, 0.42f), 0.06f);
                    b.Box(skin, M(-0.2f, 0.72f, 0.05f, 0, 0, 8), new Vector3(0.42f, 0.08f, 0.5f), 0.03f);   // moss
                    b.Box(skin, M(0.25f, 0.68f, -0.05f, 0, 0, -6), new Vector3(0.3f, 0.07f, 0.45f), 0.03f);
                    b.Box(look.rune, M(0, 0.38f, 0.28f), new Vector3(0.3f, 0.3f, 0.02f), 0f);              // rune plate
                    b.Box(look.accent, M(0, 0.15f, 0.28f), new Vector3(0.6f, 0.05f, 0.03f), 0.01f);
                }, a, "torso");
                Place(k + "head", a.torso, new Vector3(0, 0.78f, 0.1f), b => {
                    b.Box(body, M(0, 0.1f, 0), new Vector3(0.32f, 0.26f, 0.3f), 0.06f);
                    b.Box(glowM, M(0, 0.12f, 0.155f), new Vector3(0.12f, 0.05f, 0.02f), 0f);
                    b.Box(skin, M(0, 0.24f, 0), new Vector3(0.28f, 0.05f, 0.24f), 0.02f);
                }, a, "head");
                Arms(a, k, new Vector3(0.55f, 0.55f, 0), b => {
                    b.uvScale = 1.5f;
                    b.Box(body, M(0, -0.25f, 0), new Vector3(0.24f, 0.45f, 0.24f), 0.05f);
                    b.Box(body, M(0, -0.62f, 0.03f), new Vector3(0.3f, 0.32f, 0.3f), 0.07f);
                    b.Box(skin, M(0.0f, -0.08f, 0), new Vector3(0.28f, 0.08f, 0.28f), 0.03f);
                });
                Legs(a, k, 0.22f, b => {
                    b.Box(body, M(0, -0.45f, 0), new Vector3(0.24f, 0.6f, 0.26f), 0.05f);
                    b.Box(body, M(0, -0.88f, 0.05f), new Vector3(0.28f, 0.2f, 0.36f), 0.05f);
                });
                break;
            }
        }
        return a;
    }

    private static Transform Place(string key, Transform parent, Vector3 local, System.Action<RogueliteModelBuilder> build, RogueliteEnemyAnimator a = null, string slot = null)
    {
        Transform t = RogueliteVisualCache.Place(RogueliteVisualCache.Model(key, build), parent, key, local, Quaternion.identity);
        if (a != null && slot == "torso") a.torso = t;
        if (a != null && slot == "head") a.head = t;
        return t;
    }

    private static void Arms(RogueliteEnemyAnimator a, string k, Vector3 shoulder, System.Action<RogueliteModelBuilder> arm, System.Action<RogueliteModelBuilder> rightExtra = null)
    {
        var model = RogueliteVisualCache.Model(k + "arm", arm);
        a.armL = Pivot(a.torso, "ArmL", new Vector3(-shoulder.x, shoulder.y, shoulder.z));
        a.armR = Pivot(a.torso, "ArmR", shoulder);
        RogueliteVisualCache.Place(model, a.armL, "ArmLModel", Vector3.zero, Quaternion.identity);
        RogueliteVisualCache.Place(model, a.armR, "ArmRModel", Vector3.zero, Quaternion.identity);
        if (rightExtra != null) RogueliteVisualCache.Place(RogueliteVisualCache.Model(k + "weapon", rightExtra), a.armR, "Weapon", Vector3.zero, Quaternion.identity);
    }

    private static void Legs(RogueliteEnemyAnimator a, string k, float spread, System.Action<RogueliteModelBuilder> leg)
    {
        var model = RogueliteVisualCache.Model(k + "leg", leg);
        a.legL = Pivot(a.hips, "LegL", new Vector3(-spread, 0, 0));
        a.legR = Pivot(a.hips, "LegR", new Vector3(spread, 0, 0));
        RogueliteVisualCache.Place(model, a.legL, "LegLModel", Vector3.zero, Quaternion.identity);
        RogueliteVisualCache.Place(model, a.legR, "LegRModel", Vector3.zero, Quaternion.identity);
    }

    /// <summary>Death: the enemy's model is detached into a corpse that crumbles and fades, with a burst of sparks.</summary>
    public static void PlayDeath(RogueliteEnemy enemy, Color burst)
    {
        Transform visual = enemy.transform.Find("EnemyVisual");
        Transform root = RogueliteFeedback.WorldRoot();
        if (visual == null || root == null) return;
        visual.SetParent(root, true);
        var p5 = visual.GetComponentInChildren<RogueliteP5Enemy>();
        if (p5 != null && p5.rig != null)
        {
            bool boss5 = enemy.archetype == EnemyArchetype.Boss;
            p5.Die();
            visual.gameObject.AddComponent<RogueliteP5Corpse>().rest = boss5 ? 2.6f : 1.6f;
            RogueliteFX.DeathEffect(visual.position, burst, boss5);
            return;
        }
        var rigged = visual.GetComponent<RogueliteRigEnemy>();
        if (rigged != null && rigged.rig != null)
        {
            bool boss = enemy.archetype == EnemyArchetype.Boss;
            rigged.Die();
            visual.gameObject.AddComponent<RogueliteRigCorpse>().rest = boss ? 2.6f : 1.4f;
            RogueliteFX.DeathEffect(visual.position, burst, boss);
            return;
        }
        var anim = visual.GetComponent<RogueliteEnemyAnimator>();
        if (anim != null) Object.Destroy(anim);
        visual.gameObject.AddComponent<RogueliteCorpse>();
        RogueliteParticles.BurstAt(visual.position + Vector3.up * 1.1f, burst, 40, 3.5f, 0.04f, 0.12f, -6f);
    }
}

/// <summary>Code-driven animation for the hero: walk cycle, idle breathing, lean, cape sway and the sword slash with trail.</summary>
public class RogueliteHeroAnimator : MonoBehaviour
{
    public Transform hips, torso, head, cape, armL, armR, legL, legR, sword;
    public TrailRenderer trail;
    private ThirdPersonExplorer owner;
    private Vector3 lastPos;
    private float phase, speedSmooth;

    protected virtual void Start() { owner = GetComponentInParent<ThirdPersonExplorer>(); lastPos = transform.position; }

    protected virtual void LateUpdate()
    {
        float dt = Mathf.Max(Time.deltaTime, 1e-4f);
        Vector3 d = transform.position - lastPos; lastPos = transform.position;
        d.y = 0;
        float speed = d.magnitude / dt;
        speedSmooth = Mathf.Lerp(speedSmooth, Mathf.Clamp01(speed / 6.5f), 1f - Mathf.Exp(-10f * dt));
        phase += dt * (2.2f + speed * 1.35f);
        float s = Mathf.Sin(phase), c = Mathf.Cos(phase);
        float walk = speedSmooth;
        float breathe = Mathf.Sin(Time.time * 2.1f) * 0.012f * (1 - walk);

        hips.localPosition = new Vector3(0, 0.98f + Mathf.Abs(c) * 0.06f * walk + breathe, 0);
        torso.localRotation = Quaternion.Euler(6f * walk, s * 4f * walk, 0);
        head.localRotation = Quaternion.Euler(-4f * walk, -s * 3f * walk, 0);
        legL.localRotation = Quaternion.Euler(s * 34f * walk, 0, 0);
        legR.localRotation = Quaternion.Euler(-s * 34f * walk, 0, 0);
        armL.localRotation = Quaternion.Euler(-s * 26f * walk - 6f, 0, 8f);
        cape.localRotation = Quaternion.Euler(8f + 22f * walk + Mathf.Sin(Time.time * 3.1f) * 3f, 0, Mathf.Sin(Time.time * 1.7f) * 2f);

        // Sprint: deeper lean and longer stride. Dodge: a forward roll of the whole body (hips pivot).
        if (owner != null && owner.IsSprinting)
        {
            torso.localRotation = Quaternion.Euler(16f * walk, s * 6f * walk, 0);
            legL.localRotation = Quaternion.Euler(s * 48f * walk, 0, 0);
            legR.localRotation = Quaternion.Euler(-s * 48f * walk, 0, 0);
        }
        if (owner != null && owner.IsDodging)
        {
            float roll = Mathf.Clamp01((Time.time - owner.LastDodgeTime) / ThirdPersonExplorer.DodgeDuration);
            hips.localPosition = new Vector3(0, 0.6f + 0.25f * Mathf.Cos(roll * Mathf.PI * 2f), 0);
            hips.localRotation = Quaternion.Euler(roll * 360f, 0, 0);
            legL.localRotation = Quaternion.Euler(-70f, 0, 0);
            legR.localRotation = Quaternion.Euler(-80f, 0, 0);
            if (trail != null) trail.emitting = false;
            return;
        }
        hips.localRotation = Quaternion.identity;
        // Drinking a flask: left arm raised to the mouth for half a second.
        if (owner != null && Time.time - owner.LastFlaskTime < 0.6f) armL.localRotation = Quaternion.Euler(-120f, 20f, 25f);

        float swing = owner != null ? owner.SwingProgress : -1f;
        if (swing >= 0f && owner != null && owner.ComboStep == 3)
        {
            // Finisher: overhead downward cleave.
            float t = swing;
            float pitch = t < 0.25f ? Mathf.Lerp(-40f, -175f, t / 0.25f) : Mathf.Lerp(-175f, -20f, Mathf.SmoothStep(0f, 1f, (t - 0.25f) / 0.75f));
            armR.localRotation = Quaternion.Euler(pitch, 10f, 0);
            sword.localRotation = Quaternion.Euler(180f, 0, 0);
            torso.localRotation = Quaternion.Euler(Mathf.Lerp(-10f, 18f, t), 0, 0);
            if (trail != null) trail.emitting = t > 0.2f;
        }
        else if (swing >= 0f && owner != null && owner.ComboStep == 2)
        {
            // Backhand: left-to-right slash (mirror of the first strike).
            float t = swing;
            float yaw = t < 0.2f ? Mathf.Lerp(-20f, -80f, t / 0.2f) : Mathf.Lerp(-80f, 80f, Mathf.SmoothStep(0f, 1f, (t - 0.2f) / 0.8f));
            armR.localRotation = Quaternion.Euler(0, yaw, 0) * Quaternion.Euler(-85f, 0, 0);
            sword.localRotation = Quaternion.Euler(180f, 0, 0);
            torso.localRotation = Quaternion.Euler(4f, Mathf.Lerp(-25f, 30f, t), 0);
            if (trail != null) trail.emitting = t > 0.15f;
        }
        else if (swing >= 0f)
        {
            // wind-up (0-0.2) then a horizontal slash right-to-left with the blade aligned to the arm
            float t = swing;
            float yaw = t < 0.2f ? Mathf.Lerp(20f, 75f, t / 0.2f) : Mathf.Lerp(75f, -85f, Mathf.SmoothStep(0f, 1f, (t - 0.2f) / 0.8f));
            float pitch = t < 0.2f ? Mathf.Lerp(-30f, -95f, t / 0.2f) : -88f;
            armR.localRotation = Quaternion.Euler(0, yaw, 0) * Quaternion.Euler(pitch, 0, 0);
            sword.localRotation = Quaternion.Euler(180f, 0, 0);
            torso.localRotation = Quaternion.Euler(4f, Mathf.Lerp(25f, -30f, t), 0);
            if (trail != null) trail.emitting = t > 0.15f;
        }
        else
        {
            armR.localRotation = Quaternion.Euler(s * 22f * walk - 12f, 0, -6f);
            sword.localRotation = Quaternion.Euler(75f, 0, 0);
            if (trail != null) trail.emitting = false;
        }
    }
}

/// <summary>Code-driven animation for enemies: walk/hover, telegraph wind-up, lunge on the hit, flinch when struck.</summary>
public class RogueliteEnemyAnimator : MonoBehaviour
{
    public Transform hips, torso, head, armL, armR, legL, legR;
    public bool legged = true;
    public float hoverHeight;
    private RogueliteEnemy enemy;
    private Vector3 lastPos;
    private float phase, speedSmooth, seed;

    private void Start() { enemy = GetComponentInParent<RogueliteEnemy>(); lastPos = transform.position; seed = Random.value * 10f; }

    private void LateUpdate()
    {
        if (enemy == null || hips == null) return;
        float dt = Mathf.Max(Time.deltaTime, 1e-4f);
        Vector3 d = transform.position - lastPos; lastPos = transform.position; d.y = 0;
        speedSmooth = Mathf.Lerp(speedSmooth, Mathf.Clamp01(d.magnitude / dt / 2.1f), 1f - Mathf.Exp(-8f * dt));
        phase += dt * (2f + speedSmooth * 6f);
        float s = Mathf.Sin(phase), c = Mathf.Cos(phase), w = speedSmooth;
        float t = Time.time + seed;

        float hitAge = Time.time - enemy.LastHitTime;
        float flinch = hitAge >= 0f && hitAge < 0.3f ? Mathf.Sin(hitAge / 0.3f * Mathf.PI) : 0f;
        float atkAge = Time.time - enemy.LastAttackTime;
        float lunge = atkAge >= 0f && atkAge < 0.35f ? Mathf.Sin(atkAge / 0.35f * Mathf.PI) : 0f;
        float windup = enemy.WindupProgress;   // 0..1 while telegraphing

        float hover = hoverHeight > 0f ? hoverHeight + Mathf.Sin(t * 2f) * 0.08f : 0f;
        hips.localPosition = new Vector3(0, 1f + hover + (legged ? Mathf.Abs(c) * 0.05f * w : 0f), -0.15f * flinch + 0.25f * lunge);
        if (torso != null) torso.localRotation = Quaternion.Euler(-18f * windup + 28f * lunge - 20f * flinch + (legged ? 4f * w : 10f * w), s * 5f * w, Mathf.Sin(t * 1.3f) * 2f);
        if (head != null) head.localRotation = Quaternion.Euler(-10f * windup + 8f * flinch, Mathf.Sin(t * 0.8f) * 10f * (1 - w), 0);
        float armRaise = -150f * windup + 110f * lunge;   // raise for the telegraph, smash down on the hit
        if (armL != null) armL.localRotation = Quaternion.Euler(armRaise + s * 25f * w, 0, -10f - 15f * windup);
        if (armR != null) armR.localRotation = Quaternion.Euler(armRaise - s * 25f * w, 0, 10f + 15f * windup);
        if (legged)
        {
            if (legL != null) legL.localRotation = Quaternion.Euler(s * 30f * w, 0, 0);
            if (legR != null) legR.localRotation = Quaternion.Euler(-s * 30f * w, 0, 0);
        }
    }
}

/// <summary>An enemy's detached model after death: lurches, sinks and shrinks, then removes itself (about 1.2 s).</summary>
public class RogueliteCorpse : MonoBehaviour
{
    private float age;
    private Vector3 startScale;
    private Quaternion startRot;
    private void Start() { startScale = transform.localScale; startRot = transform.rotation; }
    private void Update()
    {
        age += Time.deltaTime;
        float t = age / 1.2f;
        transform.rotation = startRot * Quaternion.Euler(Mathf.SmoothStep(0, 75f, Mathf.Clamp01(t * 1.6f)), 0, 0);
        transform.position += Vector3.down * Time.deltaTime * (t > 0.5f ? 1.4f : 0.1f);
        transform.localScale = startScale * Mathf.Lerp(1f, 0.6f, Mathf.Clamp01((t - 0.4f) / 0.6f));
        if (t >= 1f) Destroy(gameObject);
    }
}
