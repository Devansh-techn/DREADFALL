using UnityEngine;

/// <summary>
/// P5 vertical slice: the Proving Grounds, a walled training yard reached from the Sanctuary. It exists to try the new hero
/// and the action combat against the new enemies before either is rolled out to the six realms. Nothing here touches the
/// profile: enemies grant no rewards (a local reward hook), no expedition is started, and the player cannot die (the hub
/// rule: health refills at zero). Every combat technique is unlocked here for practice.
/// </summary>
public static class RogueliteProvingGrounds
{
    public static bool Active { get; private set; }
    public const int Rooms = 2;
    /// <summary>Centre of the fighting floor (between the two chambers).</summary>
    public static readonly Vector3 Centre = new Vector3(0f, 0f, 7.5f);

    /// <summary>Called by RogueliteWorldBuilder.BeginWorld: any other world turns the training rules off.</summary>
    public static void ResetFlags()
    {
        Active = false;
        RogueliteCharacters.UseP5Enemies = false;
        ThirdPersonExplorer.TrainingUnlockAll = false;
    }

    public static void Build()
    {
        float t0 = Time.realtimeSinceStartup;
        RogueliteWorldBuilder.BeginWorld();
        Active = true;
        RogueliteCharacters.UseP5Enemies = true;
        ThirdPersonExplorer.TrainingUnlockAll = true;

        // A two-chamber training hall in the Forgotten Dungeon style: the standard room geometry (15 m wide, 30 m long) so the
        // existing biome kit and P4 dressing build the architecture, lighting and atmosphere; P5 props furnish it.
        RogueliteLook look = RogueliteLook.For("ForgottenDungeon");
        RogueliteWorldBuilder.CurrentLook = look;
        RogueliteWorldBuilder.SetupMaterials(look);
        RogueliteWorldBuilder.ApplyLighting(look);
        Transform root = RogueliteWorldBuilder.root.transform;
        for (int i = 0; i < Rooms; i++)
        {
            float z = i * RogueliteWorldBuilder.RoomSize;
            RogueliteWorldBuilder.Cube("RoomFloor_" + i, new Vector3(0, -.5f, z), new Vector3(15, 1, 15), look.floor);
            RogueliteWorldBuilder.Cube("RoomLeftWall_" + i, new Vector3(-7.7f, 1.4f, z), new Vector3(.8f, 3.8f, 15), look.wall);
            RogueliteWorldBuilder.Cube("RoomRightWall_" + i, new Vector3(7.7f, 1.4f, z), new Vector3(.8f, 3.8f, 15), look.wall);
            if (i > 0) RogueliteWorldBuilder.Cube("RoomGate_" + i, new Vector3(0, 3.3f, z - 7.4f), new Vector3(4.5f, .6f, .7f), look.accent);
        }
        float endZ = (Rooms - 1) * RogueliteWorldBuilder.RoomSize;
        RogueliteWorldBuilder.Cube("RoomBackWall", new Vector3(0, 1.9f, -7.9f), new Vector3(16f, 3.8f, .8f), look.wall);
        RogueliteWorldBuilder.Cube("RoomFrontWall", new Vector3(0, 1.9f, endZ + 7.9f), new Vector3(16f, 3.8f, .8f), look.wall);
        RogueliteBiomeKit.Dress(root, look, Rooms);

        // Warm braziers in the training hall.
        for (int i = 0; i < 4; i++)
        {
            Vector3 p = new Vector3((i % 2 == 0 ? -1 : 1) * 5.6f, 0, i < 2 ? 2.5f : 14f);
            var l = RogueliteWorldBuilder.PointLight("PG_BrazierLight", p + Vector3.up * 1.6f, new Color(1f, .62f, .32f), 8f, 1.6f);
            l.gameObject.AddComponent<RogueliteFlicker>().amount = 0.15f;
            var fire = RogueliteParticles.Create(root, "PG_BrazierFire", p + Vector3.up * .95f, true, 60);
            fire.shape = RogueliteParticles.Shape.Box; fire.boxSize = new Vector3(.3f, .05f, .3f); fire.rate = 22; fire.lifetime = new Vector2(.5f, 1f);
            fire.size = new Vector2(.08f, .2f); fire.velocity = Vector3.up * 1.3f; fire.velocityRandom = new Vector3(.15f, .3f, .15f);
            fire.color = RogueliteParticles.Fade(new Color(1f, .7f, .3f), new Color(1f, .25f, .05f));
            RogueliteWorldBuilder.Cube("PG_BrazierBase", p + Vector3.up * .45f, new Vector3(.6f, .9f, .6f), look.wallDark ?? look.wall);
        }

        // P5 CC0 props (Quaternius Fantasy Props MegaKit): training dummies, weapon racks, banners, stores.
        for (int i = 0; i < 3; i++) RogueliteP5Lib.PlaceProp("pr_dummy", root, new Vector3(-6.2f, 0, -3.5f + i * 2.4f), 90f, 1f, true);
        RogueliteP5Lib.PlaceProp("pr_weaponstand", root, new Vector3(6.4f, 0, -2.5f), -90f, 1f, true);
        RogueliteP5Lib.PlaceProp("pr_rack", root, new Vector3(7.25f, 1.7f, 1.2f), -90f, 1f);
        RogueliteP5Lib.PlaceProp("pr_anvil", root, new Vector3(6.2f, 0, 4.2f), -80f, 1f, true);
        RogueliteP5Lib.PlaceProp("pr_banner", root, new Vector3(-2.6f, 0, endZ + 7.3f), 180f, 1.1f);
        RogueliteP5Lib.PlaceProp("pr_banner_cloth", root, new Vector3(-2.6f, 0, endZ + 7.25f), 180f, 1.1f);
        RogueliteP5Lib.PlaceProp("pr_banner", root, new Vector3(2.6f, 0, endZ + 7.3f), 180f, 1.1f);
        RogueliteP5Lib.PlaceProp("pr_banner_cloth", root, new Vector3(2.6f, 0, endZ + 7.25f), 180f, 1.1f);
        Vector3[] stores = { new Vector3(-6.4f, 0, 19.8f), new Vector3(-5.6f, 0, 20.9f), new Vector3(6.3f, 0, -6.6f), new Vector3(6.4f, 0, 20.6f), new Vector3(-6.4f, 0, -6.6f) };
        for (int i = 0; i < stores.Length; i++) RogueliteP5Lib.PlaceProp(i % 2 == 0 ? "pr_barrel" : "pr_crate", root, stores[i], i * 37f, 1f, true);
        RogueliteP5Lib.PlaceProp("pr_chest", root, new Vector3(5.9f, 0, 19.4f), -110f, 1f, true);

        // War horn (far end): calls the next wave. Exit gate (near end): back to the Sanctuary.
        var horn = new GameObject("PG_WarHorn");
        horn.transform.SetParent(root, false);
        horn.transform.position = new Vector3(0, 0, endZ + 6.2f);
        RogueliteWorldBuilder.Cube("PG_HornPedestal", new Vector3(0, .55f, endZ + 6.2f), new Vector3(1.2f, 1.1f, 1.2f), look.accent).transform.SetParent(horn.transform, true);
        var hbox = horn.AddComponent<BoxCollider>(); hbox.isTrigger = true; hbox.size = new Vector3(2.6f, 2.4f, 2.6f); hbox.center = new Vector3(0, 1.2f, 0);
        horn.AddComponent<RogueliteWaveHorn>();
        RogueliteWorldBuilder.PointLight("PG_HornLight", new Vector3(0, 2.4f, endZ + 5.6f), new Color(1f, .55f, .3f), 6f, 1.4f);

        var exit = new GameObject("PG_Exit");
        exit.transform.SetParent(root, false);
        exit.transform.position = new Vector3(0, 0, -6.9f);
        var ebox = exit.AddComponent<BoxCollider>(); ebox.isTrigger = true; ebox.size = new Vector3(3f, 3f, 1.4f); ebox.center = new Vector3(0, 1.5f, 0);
        exit.AddComponent<RogueliteGroundsExit>();
        RogueliteWorldBuilder.PointLight("PG_ExitLight", new Vector3(0, 2.6f, -6.4f), look.glowColor, 6f, 1.6f);
        var glow = RogueliteParticles.Create(root, "PG_ExitGlow", new Vector3(0, 1.2f, -7.2f), true, 40);
        glow.shape = RogueliteParticles.Shape.Box; glow.boxSize = new Vector3(2.4f, 2f, .1f); glow.rate = 12; glow.lifetime = new Vector2(1f, 2f);
        glow.size = new Vector2(.04f, .09f); glow.velocity = Vector3.up * .3f; glow.velocityRandom = new Vector3(.1f, .1f, .1f);
        glow.color = RogueliteParticles.Fade(look.glowColor);

        RogueliteWorldBuilder.CreatePlayer(new Vector3(0, .1f, -4.5f), uiMode: false, tracksRooms: false);
        RogueliteWorldBuilder.CreateHud();
        RogueliteWaveHorn.Wave = 0;
        RogueliteWorldBuilder.LastBuildStats = "Proving Grounds built in " + ((Time.realtimeSinceStartup - t0) * 1000f).ToString("F0") + " ms";
        Debug.Log("[Roguelite] " + RogueliteWorldBuilder.LastBuildStats + " (P5 hero " + (RogueliteP5Lib.Available ? "loaded" : "UNAVAILABLE: " + RogueliteP5Lib.LoadError) + ").");
    }

    /// <summary>Spawns one training enemy: P5 model, no rewards, removed with a death animation when defeated.</summary>
    public static RogueliteEnemy Spawn(EnemyArchetype type, Vector3 pos, bool elite, string name)
    {
        RogueliteEnemy e = RogueliteWorldBuilder.CreateEnemy(pos, "TRAINING:" + name + ":" + Time.frameCount);
        int hp, dmg; float speed;
        switch (type)
        {
            case EnemyArchetype.Brute: hp = 280; dmg = 16; speed = 1.9f; break;
            case EnemyArchetype.Skirmisher: hp = 85; dmg = 7; speed = 3.4f; break;
            case EnemyArchetype.Caster: hp = 75; dmg = 8; speed = 2f; break;
            case EnemyArchetype.Boss: hp = 950; dmg = 18; speed = 2.3f; break;
            default: hp = 130; dmg = 9; speed = 2.4f; break;
        }
        if (elite) { hp = Mathf.RoundToInt(hp * 1.6f); dmg = Mathf.RoundToInt(dmg * 1.25f); }
        e.Configure(type, elite, hp, dmg, speed, 0, 0, 0, "", name);
        e.SetRewardHooks((id, g, x) => RewardOutcome.Granted, go =>
        {
            var en = go != null ? go.GetComponent<RogueliteEnemy>() : null;
            if (en != null) RogueliteCharacters.PlayDeath(en, new Color(1f, .55f, .3f));
            if (go != null) Object.Destroy(go);
        });
        return e;
    }
}

/// <summary>Proving Grounds war horn: E calls the next training wave (only when the yard is clear).</summary>
public class RogueliteWaveHorn : RogueliteInteractable
{
    public static int Wave;
    private static readonly string[] Names = { "Orc pair", "Imp raiders", "Brute and shaman", "Orc warband", "Orc Warlord" };

    private static int Alive() { int n = 0; foreach (var e in FindObjectsOfType<RogueliteEnemy>()) if (!e.IsResolved && !e.AwaitingReward) n++; return n; }

    public override string Prompt
    {
        get
        {
            int alive = Alive();
            if (alive > 0) return null;
            return "Sound the horn: wave " + (Wave % Names.Length + 1) + " (" + Names[Wave % Names.Length] + ")";
        }
    }

    public override void Interact()
    {
        if (Alive() > 0) return;
        int w = Wave % Names.Length;
        Wave++;
        RogueliteAudio.Play("boss_roar", transform.position, .6f);
        RogueliteFeedback.Popup(transform.position + Vector3.up * 3f, "Wave " + Wave + ": " + Names[w], new Color(1f, .7f, .4f), .06f);
        Vector3 c = new Vector3(0, 0, 8f);
        switch (w)
        {
            case 0:
                RogueliteProvingGrounds.Spawn(EnemyArchetype.Grunt, c + new Vector3(-2.5f, 0, 2f), false, "Orc Warrior");
                RogueliteProvingGrounds.Spawn(EnemyArchetype.Grunt, c + new Vector3(2.5f, 0, 2f), false, "Orc Warrior");
                break;
            case 1:
                RogueliteProvingGrounds.Spawn(EnemyArchetype.Skirmisher, c + new Vector3(-4f, 0, 3f), false, "Imp Raider");
                RogueliteProvingGrounds.Spawn(EnemyArchetype.Skirmisher, c + new Vector3(4f, 0, 3f), false, "Imp Raider");
                RogueliteProvingGrounds.Spawn(EnemyArchetype.Grunt, c + new Vector3(0, 0, 4f), false, "Orc Warrior");
                break;
            case 2:
                RogueliteProvingGrounds.Spawn(EnemyArchetype.Brute, c + new Vector3(0, 0, 2f), false, "Orc Brute");
                RogueliteProvingGrounds.Spawn(EnemyArchetype.Caster, c + new Vector3(-4f, 0, 6f), false, "Elf Shaman");
                break;
            case 3:
                RogueliteProvingGrounds.Spawn(EnemyArchetype.Brute, c + new Vector3(-3f, 0, 3f), true, "Orc Champion");
                RogueliteProvingGrounds.Spawn(EnemyArchetype.Grunt, c + new Vector3(3f, 0, 2f), false, "Orc Warrior");
                RogueliteProvingGrounds.Spawn(EnemyArchetype.Skirmisher, c + new Vector3(4.5f, 0, 5f), false, "Imp Raider");
                RogueliteProvingGrounds.Spawn(EnemyArchetype.Caster, c + new Vector3(-4.5f, 0, 7f), false, "Elf Shaman");
                break;
            default:
                RogueliteProvingGrounds.Spawn(EnemyArchetype.Boss, c + new Vector3(0, 0, 4f), false, "Orc Warlord");
                break;
        }
    }
}

/// <summary>Proving Grounds exit gate.</summary>
public class RogueliteGroundsExit : RogueliteInteractable
{
    public override string Prompt { get { return "Return to the Sanctuary"; } }
    public override float Priority { get { return 0.5f; } }
    public override void Interact() { if (RogueliteGameManager.Instance != null) RogueliteGameManager.Instance.EnterHub(); }
}

/// <summary>Sanctuary entrance to the Proving Grounds (training yard, no rewards, no risk).</summary>
public class RogueliteGroundsEntrance : RogueliteInteractable
{
    public override string Prompt { get { return "Enter the Proving Grounds (combat training)"; } }
    public override void Interact() { if (RogueliteGameManager.Instance != null) RogueliteGameManager.Instance.EnterProvingGrounds(); }
}
