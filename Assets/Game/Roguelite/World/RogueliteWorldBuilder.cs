using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

public static class RogueliteWorldBuilder
{
    /// <summary>Edge length of one corridor chamber (prototype layout).</summary>
    public const float RoomSize = 15f;

    /// <summary>The six expedition worlds, in HUD order. The ids are the persisted biome names (unchanged since M1).</summary>
    public static readonly string[] BiomeIds = { "LostKingdom", "InfernalArena", "EnchantedForest", "ForgottenDungeon", "SkyboundKingdom", "FrozenWasteland" };

    private const string RootName = "__RogueliteRuntimeWorld";
    internal static GameObject root;
    // Materials the generation block uses for its collision cubes (their renderers are hidden by the biome kit).
    internal static Material floorMat, wallMat, accentMat;
    private static readonly List<Material> ownedMaterials = new List<Material>();
    /// <summary>The look of the world currently built (biome art direction, P3).</summary>
    public static RogueliteLook CurrentLook { get; internal set; }
    /// <summary>Statistics of the last build (P3 performance report).</summary>
    public static string LastBuildStats { get; internal set; }

    public static string BiomeDisplayName(string biome)
    {
        switch (biome)
        {
            case "LostKingdom": return "The Lost Kingdom";
            case "InfernalArena": return "The Infernal Arena";
            case "EnchantedForest": return "The Enchanted Forest";
            case "ForgottenDungeon": return "The Forgotten Dungeon";
            case "SkyboundKingdom": return "The Skybound Kingdom";
            case "FrozenWasteland": return "The Frozen Wasteland";
            default: return biome;
        }
    }

    /// <summary>The biome palettes used since M1 (values unchanged).</summary>
    public static void BiomePalette(string biome, out Color ground, out Color stone, out Color glow)
    {
        ground = new Color(.22f, .25f, .16f); stone = new Color(.34f, .32f, .25f); glow = new Color(.9f, .58f, .17f);
        if (biome == "InfernalArena") { ground = new Color(.12f, .075f, .07f); stone = new Color(.19f, .14f, .14f); glow = new Color(1f, .22f, .035f); }
        if (biome == "EnchantedForest") { ground = new Color(.08f, .19f, .15f); stone = new Color(.16f, .27f, .24f); glow = new Color(.3f, .8f, .75f); }
        if (biome == "ForgottenDungeon") { ground = new Color(.12f, .13f, .16f); stone = new Color(.23f, .24f, .28f); glow = new Color(1f, .48f, .16f); }
        if (biome == "SkyboundKingdom") { ground = new Color(.34f, .47f, .58f); stone = new Color(.55f, .58f, .62f); glow = new Color(.9f, .83f, .53f); }
        if (biome == "FrozenWasteland") { ground = new Color(.55f, .68f, .75f); stone = new Color(.32f, .46f, .55f); glow = new Color(.4f, .8f, 1f); }
    }

    // ---------------------------------------------------------------- hub
    public static void BuildHub()
    {
        float t0 = Time.realtimeSinceStartup;
        BeginWorld();
        RogueliteLook look = RogueliteLook.For("Hub");
        CurrentLook = look;
        SetupMaterials(look);
        ApplyLighting(look);

        // Collision (renderers hidden: the sanctuary geometry below is the visual).
        Hidden(Cube("Hub_Plaza", new Vector3(0, -.5f, 0), new Vector3(28, 1, 28), floorMat));
        Hidden(Cube("Hub_Dais", new Vector3(0, .5f, 0), new Vector3(4.2f, 1f, 4.2f), floorMat));
        Hidden(Cube("Hub_Wall_N", new Vector3(0, 2.2f, 14.25f), new Vector3(28.5f, 4.4f, .6f), wallMat));
        Hidden(Cube("Hub_Wall_S", new Vector3(0, 2.2f, -14.25f), new Vector3(28.5f, 4.4f, .6f), wallMat));
        Hidden(Cube("Hub_Wall_E", new Vector3(14.25f, 2.2f, 0), new Vector3(.6f, 4.4f, 28.5f), wallMat));
        Hidden(Cube("Hub_Wall_W", new Vector3(-14.25f, 2.2f, 0), new Vector3(.6f, 4.4f, 28.5f), wallMat));
        HubColliders();

        RogueliteHubKit.Build(root.transform, look);

        // Six realm gates on the north arc, each facing the centre. Walking up and pressing E starts that world.
        for (int i = 0; i < BiomeIds.Length; i++)
        {
            float a = Mathf.Deg2Rad * (145f - i * 22f);
            Vector3 p = new Vector3(Mathf.Cos(a) * 11f, 0, Mathf.Sin(a) * 11f);
            CreateWorldGate(BiomeIds[i], p, look);
        }
        PointLight("Hub_Crystal_Light", new Vector3(0, 3.2f, 0), look.glowColor, 12f, 2.2f).gameObject.AddComponent<RogueliteFlicker>().amount = 0.12f;
        RogueliteHubStation.Build(root.transform, look);
        BuildGroundsEntrance(look);

        CreatePlayer(new Vector3(0, .1f, -5), uiMode: true, tracksRooms: false);
        CreateHud();
        LastBuildStats = "Hub built in " + ((Time.realtimeSinceStartup - t0) * 1000f).ToString("F0") + " ms";
    }

    /// <summary>P5: the Proving Grounds entrance on the south side of the Sanctuary (two war banners and a weapon stand).</summary>
    private static void BuildGroundsEntrance(RogueliteLook look)
    {
        var go = new GameObject("ProvingGroundsEntrance");
        go.transform.SetParent(root.transform, false);
        go.transform.position = new Vector3(0f, 0f, -12.3f);
        if (RogueliteP5Lib.Ensure())
        {
            RogueliteP5Lib.PlaceProp("pr_banner", go.transform, new Vector3(-1.5f, 0f, -12.9f), 0f, 1f);
            RogueliteP5Lib.PlaceProp("pr_banner_cloth", go.transform, new Vector3(-1.5f, 0f, -12.95f), 0f, 1f);
            RogueliteP5Lib.PlaceProp("pr_banner", go.transform, new Vector3(1.5f, 0f, -12.9f), 0f, 1f);
            RogueliteP5Lib.PlaceProp("pr_banner_cloth", go.transform, new Vector3(1.5f, 0f, -12.95f), 0f, 1f);
            RogueliteP5Lib.PlaceProp("pr_weaponstand", go.transform, new Vector3(0f, 0f, -12.6f), 0f, .9f, true);
        }
        else Cube("ProvingGroundsMarker", new Vector3(0f, .6f, -12.6f), new Vector3(1.2f, 1.2f, .5f), accentMat).transform.SetParent(go.transform, true);
        var box = go.AddComponent<BoxCollider>();
        box.isTrigger = true; box.size = new Vector3(3.6f, 2.4f, 2f); box.center = new Vector3(0f, 1.2f, 0f);
        go.AddComponent<RogueliteGroundsEntrance>();
        PointLight("ProvingGroundsLight", new Vector3(0f, 2.8f, -11.6f), new Color(1f, .6f, .35f), 5f, 1.2f);
    }

    /// <summary>Main-menu backdrop: the sanctuary without a controllable player, seen by a slow orbiting camera.</summary>
    public static void BuildMenuBackdrop()
    {
        BuildHub();
        var player = Object.FindObjectOfType<ThirdPersonExplorer>();
        if (player != null) player.gameObject.SetActive(false);
        Camera cam = EnsureCamera();
        var follow = cam.GetComponent<RogueliteFollowCamera>();
        if (follow != null) follow.enabled = false;
        var orbit = cam.GetComponent<RogueliteMenuOrbit>();
        if (orbit == null) orbit = cam.gameObject.AddComponent<RogueliteMenuOrbit>();
        orbit.enabled = true;
        RogueliteCursor.SetUiMode(true);
    }

    private static void HubColliders()
    {
        // Columns and braziers of the sanctuary are solid.
        for (int k = 0; k < 20; k++)
        {
            float a = k * Mathf.PI * 2 / 20, deg = a * Mathf.Rad2Deg;
            if (deg > 25 && deg < 155) continue;
            var c = new GameObject("Hub_ColumnCollider").AddComponent<CapsuleCollider>();
            c.transform.SetParent(root.transform, false);
            c.transform.position = new Vector3(Mathf.Cos(a) * 12.4f, 2.5f, Mathf.Sin(a) * 12.4f);
            c.radius = 0.5f; c.height = 5f;
        }
        for (int k = 0; k < 4; k++)
        {
            float a = Mathf.Deg2Rad * (200f + k * 46.67f);
            var c = new GameObject("Hub_BrazierCollider").AddComponent<CapsuleCollider>();
            c.transform.SetParent(root.transform, false);
            c.transform.position = new Vector3(Mathf.Cos(a) * 9.6f, 0.8f, Mathf.Sin(a) * 9.6f);
            c.radius = 0.5f; c.height = 1.6f;
        }
        Hidden(Cube("Hub_FallenStatue", new Vector3(-5.2f, .5f, -9.0f), new Vector3(3.6f, 1f, 1.6f), wallMat)).transform.rotation = Quaternion.Euler(0, -20, 0);
    }

    private static void CreateWorldGate(string biome, Vector3 groundPos, RogueliteLook hubLook)
    {
        GameObject gate = new GameObject("WorldGate_" + biome);
        gate.transform.SetParent(root.transform, false);
        gate.transform.position = groundPos;
        Vector3 toCentre = -groundPos; toCentre.y = 0;
        gate.transform.rotation = Quaternion.LookRotation(toCentre.normalized, Vector3.up);

        RogueliteHubKit.Portal(gate.transform, biome, hubLook);

        // Solid posts (gameplay collision as in P2).
        AddBox(gate.transform, "Post_L", new Vector3(-1.5f, 1.6f, 0), new Vector3(.5f, 3.2f, .6f));
        AddBox(gate.transform, "Post_R", new Vector3(1.5f, 1.6f, 0), new Vector3(.5f, 3.2f, .6f));
        // The veil is the interactable (its collider is what E finds).
        GameObject veil = AddBox(gate.transform, "Portal: " + BiomeDisplayName(biome), new Vector3(0, 1.55f, 0), new Vector3(2.45f, 3.0f, .15f));
        HubPortal portal = veil.AddComponent<HubPortal>();
        portal.biome = biome;

        Color ground, stone, glow;
        BiomePalette(biome, out ground, out stone, out glow);
        RogueliteFeedback.CreateLabel(BiomeDisplayName(biome).Replace("The ", "").ToUpperInvariant(),
            gate.transform.position + Vector3.up * 4.6f, Color.Lerp(glow, Color.white, 0.35f), .045f, gate.transform, true);
    }

    private static GameObject AddBox(Transform parent, string name, Vector3 local, Vector3 size)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = local;
        go.AddComponent<BoxCollider>().size = size;
        return go;
    }

    // ---------------------------------------------------------------- expedition
    public static void BuildExpedition(RunStateData run)
    {
        if (run.generatorVersion == 2) { RogueliteLevelBuilder.Build(run); return; }
        float t0 = Time.realtimeSinceStartup;
        BeginWorld();
        RogueliteLook look = RogueliteLook.For(run.biome);
        CurrentLook = look;
        SetupMaterials(look);
        ApplyLighting(look);

        int rooms = Mathf.Clamp(run.roomsTotal, 5, 12);
        List<string> rewardIds = new List<string>();
        GenerateRooms(run.seed, rooms, true, rewardIds);
        VerifyRewardIds(run.seed, rooms, rewardIds);
        // End caps: nothing to walk off at either end of the corridor.
        float endZ = (rooms - 1) * RoomSize;
        Cube("RoomBackWall", new Vector3(0, 1.4f, -RoomSize * .5f - .4f), new Vector3(16.6f, 3.8f, .8f), wallMat);
        Cube("RoomFrontWall", new Vector3(0, 1.4f, endZ + RoomSize * .5f + .4f), new Vector3(16.6f, 3.8f, .8f), wallMat);
        // P3: biome environment art (deterministic, after generation: reward ids and collision unchanged).
        RogueliteBiomeKit.Dress(root.transform, look, rooms);
        CameraCeiling(look, rooms);

        CreatePlayer(new Vector3(0, .1f, 0), uiMode: false, tracksRooms: true);
        CreateExtraction(new Vector3(0, 1.5f, endZ), look);
        CreateHud();
        LastBuildStats = BiomeDisplayName(run.biome) + ": " + rooms + " rooms, " + RogueliteBiomeKit.LastVertexCount + " environment vertices, built in "
                         + ((Time.realtimeSinceStartup - t0) * 1000f).ToString("F0") + " ms";
        Debug.Log("[Roguelite] " + LastBuildStats);
    }

    /// <summary>
    /// Invisible ceiling colliders where the art has a ceiling (dungeon vault, ice-cave ledges), so the follow camera is pulled in
    /// below them instead of looking through stone. Far above jump height: the player and enemies never touch them.
    /// </summary>
    internal static void CameraCeiling(RogueliteLook look, int rooms)
    {
        float length = rooms * RoomSize, mid = (rooms - 1) * RoomSize * 0.5f;
        if (look.biome == "ForgottenDungeon")
            Hidden(Cube("CameraCeiling", new Vector3(0, 4.7f, mid), new Vector3(16f, .4f, length), wallMat));
        if (look.biome == "FrozenWasteland")
        {
            Hidden(Cube("CameraLedge_L", new Vector3(-5.8f, 5.4f, mid), new Vector3(4.5f, .8f, length), wallMat));
            Hidden(Cube("CameraLedge_R", new Vector3(5.8f, 5.4f, mid), new Vector3(4.5f, .8f, length), wallMat));
        }
    }

    // ---------------------------------------------------------------- room generation (shared by the real build and the dry-run planner)
    /// <summary>
    /// The prototype corridor. With instantiate = false nothing is created, but every Random call is made in exactly the same
    /// order, so the set of enemies and chests (and therefore their reward ids) is identical. Reward ids depend only on
    /// (room index, ordinal within the room), so the same seed always yields the same ids after a resume.
    /// </summary>
    private static void GenerateRooms(int seed, int rooms, bool instantiate, List<string> rewardIds)
    {
        Random.InitState(seed);
        for (int i = 0; i < rooms; i++)
        {
            float z = i * RoomSize;
            int enemyOrdinal = 0;
            int chestOrdinal = 0;
            if (instantiate)
            {
                // Floor top surface is exactly y = 0.
                Cube("RoomFloor_" + i, new Vector3(0, -.5f, z), new Vector3(15, 1, 15), floorMat);
                Cube("RoomLeftWall_" + i, new Vector3(-7.7f, 1.4f, z), new Vector3(.8f, 3.8f, 15), wallMat);
                Cube("RoomRightWall_" + i, new Vector3(7.7f, 1.4f, z), new Vector3(.8f, 3.8f, 15), wallMat);
                // Lintel above head height so it never blocks the player.
                if (i > 0) Cube("RoomGate_" + i, new Vector3(0, 3.3f, z - 7.4f), new Vector3(4.5f, .6f, .7f), accentMat);
            }
            for (int p = 0; p < 3; p++)
            {
                Vector3 pos = new Vector3(Random.Range(-5f, 5f), 0f, z + Random.Range(-5f, 5f));
                if (Random.value < .45f)
                {
                    Vector3 size = new Vector3(Random.Range(.8f, 1.8f), Random.Range(1.2f, 3f), Random.Range(.8f, 1.8f));
                    // Keep the player's spawn point clear of props.
                    bool blocksSpawn = i == 0 && (pos.x * pos.x + (pos.z - z) * (pos.z - z)) < 9f;
                    if (instantiate && !blocksSpawn) Cube("Ruin_Prop", new Vector3(pos.x, size.y * .5f, pos.z), size, wallMat);
                }
            }
            if (i > 0 && i < rooms - 1 && Random.value < .75f)
            {
                Vector3 enemyPos = new Vector3(Random.Range(-4f, 4f), 0f, z + Random.Range(-3f, 3f));
                string enemyId = "E:" + i + ":" + enemyOrdinal;
                enemyOrdinal++;
                rewardIds.Add(enemyId);
                if (instantiate) CreateEnemy(enemyPos, enemyId);
            }
            if (i > 0 && Random.value < .7f)
            {
                Vector3 chestPos = new Vector3(Random.Range(-4f, 4f), 0f, z + Random.Range(-3f, 3f));
                string chestId = "C:" + i + ":" + chestOrdinal;
                chestOrdinal++;
                rewardIds.Add(chestId);
                if (instantiate) CreateChest(chestPos, chestId);
            }
        }
    }

    /// <summary>The reward ids an expedition with this seed spawns. Creates nothing and leaves the global random state untouched.</summary>
    public static List<string> PlanRewardSourceIds(int seed, int roomsTotal)
    {
        int rooms = Mathf.Clamp(roomsTotal, 5, 12);
        Random.State saved = Random.state;
        List<string> ids = new List<string>();
        try { GenerateRooms(seed, rooms, false, ids); }
        finally { Random.state = saved; }
        return ids;
    }

    /// <summary>Safeguard: every real build re-derives the ids from the seed and logs an error if they ever disagree.</summary>
    private static void VerifyRewardIds(int seed, int rooms, List<string> spawned)
    {
        List<string> again = PlanRewardSourceIds(seed, rooms);
        bool same = again.Count == spawned.Count;
        for (int i = 0; same && i < spawned.Count; i++) same = again[i] == spawned[i];
        if (!same) Debug.LogError("[Roguelite] Reward ids are NOT stable for seed " + seed + ": a rebuild would give different ids. Duplicate-reward protection is unreliable.");
        Debug.Log("[Roguelite] Reward sources (" + spawned.Count + ", seed " + seed + "): " + string.Join(", ", spawned.ToArray()));
    }

    // ---------------------------------------------------------------- entities
    internal static void CreatePlayer(Vector3 pos, bool uiMode, bool tracksRooms)
    {
        GameObject player = new GameObject("Player");
        player.tag = "Player";
        player.transform.position = pos;
        player.transform.SetParent(root.transform, true);

        // P3: procedural armoured knight with code-driven animation. The CharacterController is the only collider on the player.
        Transform weaponPivot = RogueliteCharacters.BuildHero(player.transform);

        GameObject pivot = new GameObject("CameraPivot");
        pivot.transform.SetParent(player.transform);
        pivot.transform.localPosition = new Vector3(0, 1.5f, 0);

        var cc = player.AddComponent<CharacterController>();
        cc.height = 2; cc.radius = .42f; cc.center = new Vector3(0, 1, 0);
        var explorer = player.AddComponent<ThirdPersonExplorer>();
        explorer.cameraPivot = pivot.transform; // previously never assigned, which left pitch dead
        explorer.weaponPivot = weaponPivot;
        explorer.SetSpawnPoint(pos);
        if (tracksRooms) player.AddComponent<RogueliteRoomTracker>();

        // The scene camera is reused and never destroyed by a world rebuild.
        Camera cam = EnsureCamera();
        var follow = cam.GetComponent<RogueliteFollowCamera>();
        if (follow == null) follow = cam.gameObject.AddComponent<RogueliteFollowCamera>();
        follow.target = pivot.transform;
        follow.SnapNextFrame();

        RogueliteCursor.SetUiMode(uiMode);
    }

    private static Camera EnsureCamera()
    {
        Camera cam = Camera.main;
        if (cam == null) cam = Object.FindObjectOfType<Camera>();
        if (cam == null)
        {
            var go = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener));
            cam = go.GetComponent<Camera>();
            Debug.Log("[Roguelite] No camera found in the scene; created one.");
        }
        cam.tag = "MainCamera";
        cam.fieldOfView = 62;
        cam.nearClipPlane = .1f;
        cam.farClipPlane = 600f;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = RenderSettings.fogColor;
        cam.allowHDR = true;
        if (cam.GetComponent<AudioListener>() == null && Object.FindObjectOfType<AudioListener>() == null)
            cam.gameObject.AddComponent<AudioListener>();
        var post = cam.GetComponent<RoguelitePostFX>();
        if (post == null) post = cam.gameObject.AddComponent<RoguelitePostFX>();
        if (CurrentLook != null) post.Apply(CurrentLook);
        return cam;
    }

    internal static RogueliteEnemy CreateEnemy(Vector3 groundPos, string rewardId)
    {
        // Root at ground level with one capsule collider (what the player's attack hits); the model is collider-free children.
        GameObject e = new GameObject("RogueliteEnemy");
        e.transform.position = groundPos;
        e.transform.SetParent(root.transform, true);
        CapsuleCollider col = e.AddComponent<CapsuleCollider>();
        col.height = 2.2f; col.radius = .55f; col.center = new Vector3(0, 1.1f, 0);

        RogueliteLook look = CurrentLook ?? RogueliteLook.For("LostKingdom");
        RogueliteCharacters.BuildEnemy(e.transform, look.biome, look);

        // Health bar (billboarded). RogueliteEnemy scales "HealthBarFill".
        GameObject bar = new GameObject("HealthBar");
        bar.transform.SetParent(e.transform, false);
        bar.transform.localPosition = new Vector3(0, 2.75f, 0);
        bar.AddComponent<RogueliteBillboard>();
        Part(bar.transform, PrimitiveType.Cube, "HealthBarBack", Vector3.zero, new Vector3(1.0f, .12f, .02f), look.dark, false);
        Part(bar.transform, PrimitiveType.Cube, "HealthBarFill", new Vector3(0, 0, -.015f), new Vector3(.96f, .08f, .02f), look.enemyGlow, false);
        // P5: poise (stagger) bar under the health bar.
        Part(bar.transform, PrimitiveType.Cube, "HealthBarPoise", new Vector3(0, -.085f, -.015f), new Vector3(.96f, .03f, .02f), look.gold, false);

        var enemy = e.AddComponent<RogueliteEnemy>();
        enemy.rewardId = rewardId;
        return enemy;
    }

    internal static GameObject CreateChest(Vector3 groundPos, string rewardId)
    {
        GameObject c = new GameObject("Treasure Chest");
        c.transform.position = groundPos;
        c.transform.rotation = Quaternion.Euler(0, 180f, 0);   // faces the corridor entrance
        c.transform.SetParent(root.transform, true);
        BoxCollider box = c.AddComponent<BoxCollider>();
        box.size = new Vector3(1.1f, .85f, .8f); box.center = new Vector3(0, .425f, 0);

        RogueliteLook look = CurrentLook ?? RogueliteLook.For("LostKingdom");
        string key = "chest_" + look.biome;
        RogueliteVisualCache.Place(RogueliteVisualCache.Model(key + "_body", b =>
        {
            b.uvScale = 1.5f;
            b.Box(look.wood, Matrix4x4.Translate(new Vector3(0, .3f, 0)), new Vector3(1.1f, .6f, .78f), .03f);
            for (int s = -1; s <= 1; s += 2) b.Box(look.metal, Matrix4x4.Translate(new Vector3(s * .38f, .3f, 0)), new Vector3(.08f, .63f, .82f), .01f);
            b.Box(look.metal, Matrix4x4.Translate(new Vector3(0, .05f, 0)), new Vector3(1.14f, .08f, .82f), .01f);
            for (int s = -1; s <= 1; s += 2) b.Box(look.gold, Matrix4x4.Translate(new Vector3(s * .53f, .55f, s * .37f)), new Vector3(.08f, .1f, .08f), .015f);
            b.Box(look.gold, Matrix4x4.Translate(new Vector3(0, .5f, 0)), new Vector3(.9f, .04f, .62f), .01f);    // treasure glint inside
        }), c.transform, "ChestBody", Vector3.zero, Quaternion.identity);
        // Lid hinged at the back edge; RogueliteChest rotates "LidPivot" when it opens.
        GameObject lidPivot = new GameObject("LidPivot");
        lidPivot.transform.SetParent(c.transform, false);
        lidPivot.transform.localPosition = new Vector3(0, .6f, -.4f);
        RogueliteVisualCache.Place(RogueliteVisualCache.Model(key + "_lid", b =>
        {
            b.uvScale = 1.5f;
            b.Cylinder(look.wood, Matrix4x4.TRS(new Vector3(-.55f, 0, .4f), Quaternion.Euler(0, 0, -90), Vector3.one), .39f, .39f, 0f, 1.1f, 8, true, true);
            for (int s = -1; s <= 1; s += 2) b.Cylinder(look.metal, Matrix4x4.TRS(new Vector3(s * .38f - .04f, 0, .4f), Quaternion.Euler(0, 0, -90), Vector3.one), .41f, .41f, 0f, .08f, 8, true, true);
            b.Box(look.gold, Matrix4x4.Translate(new Vector3(0, .02f, .8f)), new Vector3(.18f, .2f, .06f), .02f);
        }), lidPivot.transform, "Lid", Vector3.zero, Quaternion.identity);
        // Half-cylinder lid: hide the lower half inside the body by squashing below the hinge line.
        lidPivot.transform.Find("Lid").localScale = new Vector3(1f, .55f, 1f);

        c.AddComponent<RogueliteChest>().rewardId = rewardId;
        return c;
    }

    internal static void CreateExtraction(Vector3 pos, RogueliteLook look)
    {
        // The interactable column is unchanged from M1.1 (size, position, collider); its renderer is replaced by the shrine below.
        GameObject x = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        x.name = "Extraction Portal";
        x.transform.position = pos;
        x.transform.localScale = new Vector3(1.8f, 1.5f, 1.8f);
        x.transform.SetParent(root.transform, true);
        x.GetComponent<Renderer>().enabled = false;
        x.AddComponent<RogueliteExtraction>();

        Vector3 ground = new Vector3(pos.x, 0, pos.z);
        var b = new RogueliteModelBuilder { uvScale = 0.8f };
        b.Cylinder(look.trim, Matrix4x4.Translate(ground), 2.6f, 2.4f, 0f, .25f, 16, true, false);
        b.Cylinder(look.wall, Matrix4x4.Translate(ground + Vector3.up * .25f), 1.6f, 1.5f, 0f, .2f, 16, true, false);
        for (int k = 0; k < 8; k++)
        {
            float a = k * Mathf.PI / 4;
            Vector3 p = ground + new Vector3(Mathf.Cos(a) * 2.2f, 0, Mathf.Sin(a) * 2.2f);
            b.Box(look.rune, Matrix4x4.TRS(p + Vector3.up * .26f, Quaternion.Euler(0, -k * 45, 0), Vector3.one), new Vector3(.5f, .02f, .25f), 0f);
            b.Cylinder(look.wall, Matrix4x4.Translate(p), .16f, .1f, 0f, 1.2f + (k % 2) * .6f, 6, true, false);
        }
        b.Arch(look.trim, Matrix4x4.TRS(ground + Vector3.up * 1.4f, Quaternion.identity, Vector3.one), 1.7f, 2.0f, .35f, 11);
        b.Box(look.trim, Matrix4x4.Translate(ground + new Vector3(-1.85f, .75f, 0)), new Vector3(.3f, 1.5f, .35f), .04f);
        b.Box(look.trim, Matrix4x4.Translate(ground + new Vector3(1.85f, .75f, 0)), new Vector3(.3f, 1.5f, .35f), .04f);
        b.Build(root.transform, "ExtractionShrine");

        var cb = new RogueliteModelBuilder();
        cb.Crystal(look.crystal, Matrix4x4.identity, .35f, 1.6f, 6);
        var crystalRoot = new GameObject("Extraction_Crystal").transform;
        crystalRoot.SetParent(root.transform, false);
        crystalRoot.position = ground + Vector3.up * 1.0f;
        var renderers = cb.Build(crystalRoot, "Crystal");
        crystalRoot.gameObject.AddComponent<RogueliteSpin>().degreesPerSecond = 45f;
        Light l = PointLight("Extraction_Light", ground + Vector3.up * 2.6f, look.glowColor, 10f, 2f);

        var swirl = RogueliteParticles.Create(root.transform, "ExtractionMotes", ground + Vector3.up * 1.5f, true, 60);
        swirl.shape = RogueliteParticles.Shape.Sphere; swirl.boxSize = Vector3.one * 1.4f; swirl.rate = 14; swirl.lifetime = new Vector2(1f, 2f);
        swirl.size = new Vector2(.03f, .07f); swirl.velocity = Vector3.up * .8f; swirl.velocityRandom = Vector3.one * .3f; swirl.swirl = .8f;
        swirl.color = RogueliteParticles.Fade(look.glowColor);

        RogueliteBeacon beacon = x.AddComponent<RogueliteBeacon>();
        beacon.glowRenderers = renderers.ToArray();
        beacon.beaconLight = l;
        beacon.openColor = look.glowColor;

        RogueliteFeedback.CreateLabel("EXTRACTION", ground + Vector3.up * 4.3f, look.glowColor, .05f, root.transform, true);
    }

    internal static void CreateHud()
    {
        if (Object.FindObjectOfType<RogueliteHUD>() == null) new GameObject("RogueliteHUD").AddComponent<RogueliteHUD>();
    }

    internal static void ApplyLighting(RogueliteLook look)
    {
        var go = new GameObject("Roguelite_Sun", typeof(Light));
        go.transform.SetParent(root.transform, false);
        var light = go.GetComponent<Light>();
        light.type = LightType.Directional;
        light.color = look.sunColor;
        light.intensity = look.sunIntensity;
        light.shadows = LightShadows.Soft;
        light.shadowStrength = .8f;
        light.shadowBias = .04f; light.shadowNormalBias = .3f;
        light.shadowResolution = UnityEngine.Rendering.LightShadowResolution.VeryHigh;
        // P4: the rooms are ~15 m deep; a 150 m shadow range (Ultra default) spread the cascades thin and blurred them.
        QualitySettings.shadowDistance = Mathf.Min(QualitySettings.shadowDistance, 60f);
        go.transform.rotation = Quaternion.Euler(look.sunEuler);
        RenderSettings.sun = light;
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = look.ambientSky;
        RenderSettings.ambientEquatorColor = look.ambientEquator;
        RenderSettings.ambientGroundColor = look.ambientGround;
        RenderSettings.ambientLight = look.ambientEquator;
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.ExponentialSquared;
        Color fog = look.fogColor;
        fog.a = 1f;   // the fog colour is also the camera background; keep it opaque
        RenderSettings.fogColor = fog;
        RenderSettings.fogDensity = look.fogDensity;
        RogueliteSkyDome.Create(root.transform, look);
    }

    internal static Light PointLight(string name, Vector3 position, Color color, float range, float intensity)
    {
        GameObject go = new GameObject(name, typeof(Light));
        go.transform.SetParent(root.transform, false);
        go.transform.position = position;
        Light l = go.GetComponent<Light>();
        l.type = LightType.Point;
        l.color = color;
        l.range = range;
        l.intensity = intensity;
        l.shadows = LightShadows.None;   // point-light shadows are expensive; the sun casts the shadows
        return l;
    }

    // ---------------------------------------------------------------- materials & primitives
    internal static void SetupMaterials(RogueliteLook look)
    {
        // The generation block's collision cubes still need materials; they are hidden by the biome kit.
        floorMat = look.floor; wallMat = look.wall; accentMat = look.accent;
    }

    internal static GameObject Hidden(GameObject o) { o.GetComponent<Renderer>().enabled = false; return o; }

    internal static GameObject Cube(string name, Vector3 pos, Vector3 scale, Material mat)
    {
        GameObject o = GameObject.CreatePrimitive(PrimitiveType.Cube);
        o.name = name;
        o.transform.position = pos;
        o.transform.localScale = scale;
        o.transform.SetParent(root.transform, true);
        o.GetComponent<Renderer>().sharedMaterial = mat;
        return o;
    }

    /// <summary>A model part in the parent's local space. keepCollider is used only for solid parts.</summary>
    internal static GameObject Part(Transform parent, PrimitiveType type, string name, Vector3 localPos, Vector3 localScale, Material mat, bool keepCollider)
    {
        GameObject o = GameObject.CreatePrimitive(type);
        o.name = name;
        if (!keepCollider) Object.DestroyImmediate(o.GetComponent<Collider>());
        o.transform.SetParent(parent, false);
        o.transform.localPosition = localPos;
        o.transform.localScale = localScale;
        o.GetComponent<Renderer>().sharedMaterial = mat;
        return o;
    }

    // ---------------------------------------------------------------- lifecycle
    internal static void BeginWorld()
    {
        Clear();
        RogueliteProvingGrounds.ResetFlags();
        root = new GameObject(RootName);
        root.AddComponent<RogueliteWorldRoot>();
    }

    private static void Clear()
    {
        // Every generated object lives under a RogueliteWorldRoot, so one destroy removes the whole world.
        // The root is deactivated first because Destroy is deferred to end-of-frame: this stops old enemies
        // from running (or finding the old player) in the remainder of the current frame.
        foreach (var oldRoot in Object.FindObjectsOfType<RogueliteWorldRoot>(true))
        {
            oldRoot.gameObject.SetActive(false);
            Object.Destroy(oldRoot.gameObject);
        }
        root = null;
        foreach (var m in ownedMaterials) if (m != null) Object.Destroy(m);
        ownedMaterials.Clear();
        RogueliteVisualCache.ReleaseWorld();   // per-world meshes (cached character/prop models are kept)
        // P4: frees the static-batch meshes of earlier worlds (runtime-created, not tracked anywhere else).
        if (Application.isPlaying) Resources.UnloadUnusedAssets();
    }
}

public class HubPortal : RogueliteInteractable
{
    /// <summary>The world this gate opens (one of RogueliteWorldBuilder.BiomeIds). Defaults to the M1 behaviour.</summary>
    public string biome = "LostKingdom";

    public override string Prompt
    {
        get
        {
            var m = RogueliteGameManager.Instance;
            if (m != null && !m.IsRealmUnlocked(biome))
            {
                int i = System.Array.IndexOf(RogueliteSettlement.RealmOrder, biome);
                string prev = i > 0 ? RogueliteWorldBuilder.BiomeDisplayName(RogueliteSettlement.RealmOrder[i - 1]) : "the previous realm";
                return "Sealed: extract from " + prev + " to unlock";
            }
            bool boss = m != null && m.Profile != null && m.Profile.bossesDefeated.Contains(biome);
            return "Enter " + RogueliteWorldBuilder.BiomeDisplayName(biome) + (boss ? "  (guardian defeated)" : "");
        }
    }

    public override void Interact() { if (RogueliteGameManager.Instance != null) RogueliteGameManager.Instance.StartNewRun(biome); }
}
