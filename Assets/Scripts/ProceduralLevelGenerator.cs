using System.Collections.Generic;
using UnityEngine;

public class ProceduralLevelGenerator : MonoBehaviour
{
    private const string GeneratedRootName = "GeneratedLevel";

    private GameObject generatedRoot;
    private PlayerController playerController;
    private readonly List<Vector2> occupiedPositions = new List<Vector2>();
    private readonly List<Enemy> enemies = new List<Enemy>();
    private QuestData currentQuest;
    private QuestLevelData level;
    private Vector2 playerSpawn;
    private int effectiveObstacleCount;
    private int effectiveWidth;
    private int effectiveHeight;
    private int layout;
    private float enemySpeedMultiplier;
    private Vector2 escapeKeyPosition;
    private static Sprite squareSprite;
    private static Sprite circleSprite;

    public void GenerateLevel(QuestData quest)
    {
        if (quest == null) return;

        QuestType type = quest.GetQuestType();
        quest.type = type.ToString();
        Debug.Log("GENERATING GAMEPLAY TYPE: " + quest.type);
        currentQuest = quest;
        level = quest.EnsureValid();
        Random.InitState(System.Environment.TickCount ^ (int)System.DateTime.UtcNow.Ticks);
        layout = type == QuestType.ESCAPE ? 1 : Random.Range(0, 5);
        occupiedPositions.Clear();
        enemies.Clear();

        RemovePreviousLevel();
        RemoveLegacyGameplayObjects();
        generatedRoot = new GameObject(GeneratedRootName);

        ApplyDifficulty();
        SetupCamera();
        CreateFloorAndBoundaries();
        playerSpawn = GetSafeRandomPosition(true, Vector2.zero, 0f, 1f);
        CreatePlayer();
        CreateObstacles();
        CreateModeObjects(type);

        var manager = GameManager.Instance;
        if (manager != null)
        {
            int collectGoal = currentQuest.GetQuestType() == QuestType.COLLECT ? level.coinCount : 1;
            int enemyCount = currentQuest.GetQuestType() == QuestType.COMBAT || currentQuest.GetQuestType() == QuestType.SURVIVE
                ? enemies.Count
                : 0;
            manager.InitializeGameplay(enemyCount, collectGoal, EffectivePlayerHealth(), level.timeLimit);
        }

        var ui = FindObjectOfType<GameUI>();
        if (ui != null) ui.SetupQuestDisplay();
    }

    public void StopGameplay()
    {
        if (playerController != null) playerController.enabled = false;

        for (int i = 0; i < enemies.Count; i++)
        {
            if (enemies[i] != null) enemies[i].enabled = false;
        }
    }

    private void ApplyDifficulty()
    {
        effectiveObstacleCount = level.obstacleCount;
        effectiveWidth = level.width;
        effectiveHeight = level.height;
        enemySpeedMultiplier = 1f;

        switch (currentQuest.difficulty)
        {
            case "EASY":
                effectiveObstacleCount = Mathf.Max(4, effectiveObstacleCount - 2);
                effectiveWidth = Mathf.Min(30, effectiveWidth + 2);
                effectiveHeight = Mathf.Min(18, effectiveHeight + 2);
                enemySpeedMultiplier = 0.75f;
                break;
            case "HARD":
                effectiveObstacleCount = Mathf.Min(25, effectiveObstacleCount + 3);
                effectiveWidth = Mathf.Max(16, effectiveWidth - 2);
                effectiveHeight = Mathf.Max(10, effectiveHeight - 2);
                enemySpeedMultiplier = 1.45f;
                break;
            default:
                enemySpeedMultiplier = 1f;
                break;
        }
    }

    private int EffectivePlayerHealth()
    {
        int health = level.playerHealth;
        if (currentQuest.difficulty == "EASY") health = Mathf.Min(200, health + 30);
        if (currentQuest.difficulty == "HARD") health = Mathf.Max(50, health - 25);
        return health;
    }

    private void SetupCamera()
    {
        Camera camera = Camera.main;
        if (camera == null)
        {
            GameObject cameraObject = GameObject.Find("Main Camera");
            if (cameraObject != null) camera = cameraObject.GetComponent<Camera>();
        }

        if (camera == null)
        {
            camera = new GameObject("Main Camera", typeof(Camera)).GetComponent<Camera>();
        }

        camera.orthographic = true;
        float aspect = Mathf.Max(0.5f, (float)Screen.width / Mathf.Max(1, Screen.height));
        camera.orthographicSize = Mathf.Max(effectiveHeight * 0.5f + 1f, effectiveWidth / (2f * aspect) + 0.75f);
        camera.transform.position = new Vector3(0f, 0f, -10f);
        camera.backgroundColor = new Color(0.035f, 0.075f, 0.09f);
    }

    private void CreateFloorAndBoundaries()
    {
        GameObject floor = CreateObject("GeneratedFloor", new Vector2(0f, 0f), new Color(0.07f, 0.16f, 0.16f), new Vector2(effectiveWidth, effectiveHeight), false);
        floor.GetComponent<SpriteRenderer>().sortingOrder = -10;

        float halfWidth = effectiveWidth * 0.5f;
        float halfHeight = effectiveHeight * 0.5f;
        CreateBoundaryObject("Boundary_Top", new Vector2(0f, halfHeight + 0.45f), new Vector2(effectiveWidth + 1f, 0.8f));
        CreateBoundaryObject("Boundary_Bottom", new Vector2(0f, -halfHeight - 0.45f), new Vector2(effectiveWidth + 1f, 0.8f));
        CreateBoundaryObject("Boundary_Left", new Vector2(-halfWidth - 0.45f, 0f), new Vector2(0.8f, effectiveHeight + 1f));
        CreateBoundaryObject("Boundary_Right", new Vector2(halfWidth + 0.45f, 0f), new Vector2(0.8f, effectiveHeight + 1f));
    }

    private void CreatePlayer()
    {
        GameObject player = CreateObject("GeneratedPlayer", playerSpawn, new Color(0.1f, 0.85f, 1f), Vector2.one * 0.8f, true);
        player.GetComponent<SpriteRenderer>().sortingOrder = 3;
        var body = player.AddComponent<Rigidbody2D>();
        body.gravityScale = 0f;
        body.constraints = RigidbodyConstraints2D.FreezeRotation;
        body.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
        body.interpolation = RigidbodyInterpolation2D.Interpolate;
        player.AddComponent<CircleCollider2D>();

        playerController = player.AddComponent<PlayerController>();
        playerController.speed = currentQuest.difficulty == "HARD" ? 4.6f : currentQuest.difficulty == "EASY" ? 5.6f : 5f;
        player.AddComponent<PlayerHealth>().Initialize(EffectivePlayerHealth());

        if (currentQuest.GetQuestType() == QuestType.COMBAT)
        {
            player.AddComponent<PlayerCombat>();
        }

        occupiedPositions.Add(playerSpawn);
    }

    private void CreateObstacles()
    {
        var clusterCenters = new List<Vector2>();
        for (int i = 0; i < 4; i++)
        {
            clusterCenters.Add(new Vector2(
                Random.Range(-effectiveWidth * 0.3f, effectiveWidth * 0.3f),
                Random.Range(-effectiveHeight * 0.28f, effectiveHeight * 0.28f)));
        }

        int attempts = 0;
        int placed = 0;
        while (placed < effectiveObstacleCount && attempts < effectiveObstacleCount * 30)
        {
            Vector2 position = ObstaclePosition(placed, clusterCenters);
            attempts++;
            if (!IsSafePosition(position, 1.7f, false)) continue;

            float width = Random.Range(0.8f, 1.7f);
            float height = Random.Range(0.8f, 1.7f);
            GameObject obstacle = CreateObject(
                "Obstacle_" + placed,
                position,
                new Color(0.48f, 0.16f, 0.12f),
                new Vector2(width, height),
                false);
            obstacle.AddComponent<BoxCollider2D>();
            var body = obstacle.AddComponent<Rigidbody2D>();
            body.bodyType = RigidbodyType2D.Static;
            obstacle.AddComponent<ObstacleMarker>();
            occupiedPositions.Add(position);
            placed++;
        }
    }

    private Vector2 ObstaclePosition(int index, List<Vector2> clusterCenters)
    {
        float x = Random.Range(-effectiveWidth * 0.43f, effectiveWidth * 0.43f);
        float y = Random.Range(-effectiveHeight * 0.4f, effectiveHeight * 0.4f);

        switch (layout)
        {
            case 1:
                x = Mathf.Round(x / 2f) * 2f;
                y = Mathf.Round(y / 2f) * 2f;
                if (Mathf.Abs(y) < 1.3f && Random.value < 0.7f) y += y < 0f ? -2f : 2f;
                break;
            case 2:
                y = Random.value < 0.5f ? Random.Range(-effectiveHeight * 0.42f, -1.8f) : Random.Range(1.8f, effectiveHeight * 0.42f);
                break;
            case 3:
                Vector2 center = clusterCenters[index % clusterCenters.Count];
                x = center.x + Random.Range(-1.5f, 1.5f);
                y = center.y + Random.Range(-1.5f, 1.5f);
                break;
            case 4:
                x = Mathf.Round(x / 3f) * 3f + Random.Range(-0.45f, 0.45f);
                y = Mathf.Round(y / 2.5f) * 2.5f + Random.Range(-0.45f, 0.45f);
                break;
        }

        return new Vector2(x, y);
    }

    private void CreateModeObjects(QuestType type)
    {
        switch (type)
        {
            case QuestType.TREASURE:
                SetupTreasure();
                break;
            case QuestType.COMBAT:
                SetupCombat();
                break;
            case QuestType.COLLECT:
                SetupCollect();
                break;
            case QuestType.ESCAPE:
                SetupEscape();
                break;
            case QuestType.REACH:
                SetupReach();
                break;
            case QuestType.SURVIVE:
                SetupSurvive();
                break;
            default:
                SetupTreasure();
                break;
        }
    }

    private void SetupTreasure()
    {
        Debug.Log("Setting up TREASURE gameplay.");
        Vector2 position = GetSafeRandomPosition(false, playerSpawn, 0f, 1.8f);
        GameObject treasure = CreateObject("Treasure", position, new Color(1f, 0.73f, 0.05f), Vector2.one * 1.1f, false);
        treasure.GetComponent<SpriteRenderer>().sortingOrder = 2;
        AddTriggerBody(treasure, true);
        treasure.AddComponent<TreasureGoal>();
        occupiedPositions.Add(position);
        CreateEnemies(level.enemyCount, true, 1);
        CreateCoins(level.coinCount > 0 ? level.coinCount : level.collectCount);
    }

    private void SetupCombat()
    {
        CreateEnemies(level.enemyCount, false, currentQuest.difficulty == "HARD" ? 3 : 2);
    }

    private void SetupCollect()
    {
        CreateCoins(level.coinCount > 0 ? level.coinCount : level.collectCount);
    }

    private void SetupReach()
    {
        Vector2 position = GetSafeRandomPosition(false, playerSpawn, 0f, 1.7f);
        GameObject destination = CreateObject("ReachDestination", position, new Color(0.25f, 0.48f, 1f), Vector2.one * 1.2f, true);
        destination.GetComponent<SpriteRenderer>().sortingOrder = 2;
        AddTriggerBody(destination, true);
        destination.AddComponent<ReachDestination>();
        occupiedPositions.Add(position);
    }

    private void SetupSurvive()
    {
        CreateEnemies(level.enemyCount, true, 1);
    }

    private void SetupEscape()
    {
        Debug.Log("Setting up ESCAPE gameplay.");
        Vector2 exitPosition = GetSafeRandomPosition(false, playerSpawn, 0f, 1.8f);
        occupiedPositions.Add(exitPosition);
        Vector2 cluePosition = GetSafeRandomPosition(false, playerSpawn, 0f, 1.6f);
        occupiedPositions.Add(cluePosition);

        Vector2[] switchPositions = new Vector2[3];
        for (int i = 0; i < switchPositions.Length; i++)
        {
            switchPositions[i] = GetSafeRandomPosition(false, playerSpawn, 0f, 1.4f);
            occupiedPositions.Add(switchPositions[i]);
        }

        escapeKeyPosition = GetSafeRandomPosition(false, playerSpawn, 0f, 1.4f);
        occupiedPositions.Add(escapeKeyPosition);
        GameObject door = CreateObject("ExitDoor", exitPosition, new Color(0.55f, 0.2f, 0.85f), Vector2.one * 1.25f, false);
        door.GetComponent<SpriteRenderer>().sortingOrder = 2;
        AddTriggerBody(door, true);
        ExitDoor exit = door.AddComponent<ExitDoor>();
        exit.Initialize(true);
        AddWorldLabel(door, "LOCKED EXIT", Color.white, new Vector3(0f, 0f, -0.1f), 0.12f);

        GameObject clue = CreateObject("EscapeClue", cluePosition, new Color(1f, 0.94f, 0.72f), new Vector2(1.3f, 0.85f), false);
        clue.GetComponent<SpriteRenderer>().sortingOrder = 3;
        AddTriggerBody(clue, true);
        AddWorldLabel(clue, "CLUE\nPRESS E", new Color(0.15f, 0.12f, 0.08f), new Vector3(0f, 0f, -0.1f), 0.15f);

        Color[] switchColors = { new Color(0.15f, 0.48f, 1f), new Color(1f, 0.2f, 0.2f), new Color(0.2f, 0.9f, 0.28f) };
        var switchRenderers = new SpriteRenderer[switchPositions.Length];
        for (int i = 0; i < switchPositions.Length; i++)
        {
            GameObject puzzleSwitch = CreateObject("EscapeSwitch_" + (i + 1), switchPositions[i], switchColors[i], Vector2.one * 0.9f, true);
            puzzleSwitch.GetComponent<SpriteRenderer>().sortingOrder = 4;
            AddTriggerBody(puzzleSwitch, true);
            AddWorldLabel(puzzleSwitch, "S" + (i + 1), Color.white, new Vector3(0f, 0f, -0.1f), 0.18f);
            switchRenderers[i] = puzzleSwitch.GetComponent<SpriteRenderer>();
        }

        var puzzle = generatedRoot.AddComponent<EscapePuzzleController>();
        puzzle.Initialize(playerController.transform, FindObjectOfType<GameUI>(), cluePosition, switchRenderers, this, exit, escapeKeyPosition);
    }

    public void CreateEscapeKey(ExitDoor exit, Vector2 position)
    {
        GameObject key = CreateObject("QuestKey", position, new Color(1f, 0.78f, 0.05f), Vector2.one * 0.7f, true);
        key.GetComponent<SpriteRenderer>().sortingOrder = 10;
        AddTriggerBody(key, true);
        var keyComponent = key.AddComponent<QuestKey>();
        keyComponent.exitDoor = exit;
        Debug.Log("ESCAPE KEY CREATED AT: " + position);
    }

    private void AddWorldLabel(GameObject target, string label, Color color, Vector3 localPosition, float characterSize)
    {
        var textObject = new GameObject(target.name + "_Label");
        textObject.transform.SetParent(target.transform, false);
        textObject.transform.localPosition = localPosition;
        var text = textObject.AddComponent<TextMesh>();
        text.text = label;
        text.anchor = TextAnchor.MiddleCenter;
        text.alignment = TextAlignment.Center;
        text.characterSize = characterSize;
        text.fontSize = 64;
        text.color = color;
        text.GetComponent<MeshRenderer>().sortingOrder = 20;
    }

    private void CreateCoins(int requestedCount)
    {
        if (requestedCount <= 0) return;

        int count = Mathf.Clamp(requestedCount, 1, 12);
        for (int i = 0; i < count; i++)
        {
            Vector2 position = GetSafeRandomPosition(false, playerSpawn, 0f, 1.3f);
            GameObject coin = CreateObject("Collectible_" + i, position, new Color(1f, 0.82f, 0.15f), Vector2.one * 0.55f, true);
            coin.GetComponent<SpriteRenderer>().sortingOrder = 2;
            AddTriggerBody(coin, true);
            coin.AddComponent<Collectible>();
            occupiedPositions.Add(position);
        }
    }

    private void CreateEnemies(int requestedCount, bool chase, int enemyHealth)
    {
        int count = Mathf.Clamp(requestedCount, 0, 8);
        if (currentQuest.GetQuestType() == QuestType.COMBAT && count == 0) count = 3;
        if (currentQuest.GetQuestType() == QuestType.SURVIVE && count == 0) count = 4;

        float baseSpeed = currentQuest.difficulty == "HARD" ? 2.25f : currentQuest.difficulty == "EASY" ? 1.1f : 1.55f;
        for (int i = 0; i < count; i++)
        {
            Vector2 position = GetSafeRandomPosition(false, playerSpawn, 0f, 2.2f);
            GameObject enemyObject = CreateObject("Enemy_" + i, position, new Color(0.95f, 0.16f, 0.18f), Vector2.one * 0.9f, true);
            enemyObject.GetComponent<SpriteRenderer>().sortingOrder = 2;
            AddTriggerBody(enemyObject, true);
            Enemy enemy = enemyObject.AddComponent<Enemy>();
            enemy.Initialize(enemyHealth, baseSpeed * enemySpeedMultiplier, chase);
            enemies.Add(enemy);
            occupiedPositions.Add(position);
        }
    }

    private void CreateBoundaryObject(string name, Vector2 position, Vector2 size)
    {
        GameObject boundary = CreateObject(name, position, new Color(0.16f, 0.2f, 0.22f), size, false);
        boundary.AddComponent<BoxCollider2D>();
        var body = boundary.AddComponent<Rigidbody2D>();
        body.bodyType = RigidbodyType2D.Static;
        boundary.AddComponent<ObstacleMarker>();
    }

    private GameObject CreateObject(string name, Vector2 position, Color color, Vector2 scale, bool circle)
    {
        var gameObject = new GameObject(name);
        gameObject.transform.SetParent(generatedRoot.transform);
        gameObject.transform.position = position;
        gameObject.transform.localScale = new Vector3(scale.x, scale.y, 1f);
        var renderer = gameObject.AddComponent<SpriteRenderer>();
        renderer.sprite = GetSprite(circle);
        renderer.color = color;
        return gameObject;
    }

    private void AddTriggerBody(GameObject target, bool isTrigger)
    {
        Collider2D collider = target.GetComponent<Collider2D>();
        if (collider == null)
        {
            collider = target.AddComponent<CircleCollider2D>();
        }
        collider.isTrigger = isTrigger;

        var body = target.GetComponent<Rigidbody2D>();
        if (body == null) body = target.AddComponent<Rigidbody2D>();
        body.bodyType = RigidbodyType2D.Kinematic;
        body.gravityScale = 0f;
    }

    private Vector2 GetSafeRandomPosition(bool playerPosition, Vector2 reference, float minimumFromReference, float minimumFromOccupied)
    {
        float halfWidth = effectiveWidth * 0.5f - 1.1f;
        float halfHeight = effectiveHeight * 0.5f - 1.1f;

        for (int attempt = 0; attempt < 160; attempt++)
        {
            float xMin = playerPosition ? -halfWidth : -halfWidth;
            float xMax = playerPosition ? -effectiveWidth * 0.18f : halfWidth;
            float x = Random.Range(xMin, xMax);
            float y = Random.Range(-halfHeight, halfHeight);
            Vector2 candidate = new Vector2(x, y);

            if (!playerPosition && reference == playerSpawn && candidate.x < effectiveWidth * 0.12f)
            {
                continue;
            }

            if (minimumFromReference > 0f && Vector2.Distance(candidate, reference) < minimumFromReference)
            {
                continue;
            }

            if (IsSafePosition(candidate, minimumFromOccupied, playerPosition))
            {
                return candidate;
            }
        }

        for (float x = -halfWidth; x <= halfWidth; x += 1.25f)
        {
            if (playerPosition && x > -effectiveWidth * 0.18f) continue;
            if (!playerPosition && reference == playerSpawn && x < effectiveWidth * 0.12f) continue;
            for (float y = -halfHeight; y <= halfHeight; y += 1.25f)
            {
                Vector2 candidate = new Vector2(x, y);
                if (minimumFromReference > 0f && Vector2.Distance(candidate, reference) < minimumFromReference) continue;
                if (IsSafePosition(candidate, minimumFromOccupied, playerPosition)) return candidate;
            }
        }

        return playerPosition ? new Vector2(-halfWidth, 0f) : new Vector2(halfWidth, halfHeight);
    }

    private bool IsSafePosition(Vector2 candidate, float minimumFromOccupied, bool allowNearSpawn)
    {
        float halfWidth = effectiveWidth * 0.5f - 0.7f;
        float halfHeight = effectiveHeight * 0.5f - 0.7f;
        if (Mathf.Abs(candidate.x) > halfWidth || Mathf.Abs(candidate.y) > halfHeight) return false;

        if (!allowNearSpawn && Vector2.Distance(candidate, playerSpawn) < 2f) return false;

        for (int i = 0; i < occupiedPositions.Count; i++)
        {
            if (Vector2.Distance(candidate, occupiedPositions[i]) < minimumFromOccupied)
            {
                return false;
            }
        }

        return true;
    }

    private Sprite GetSprite(bool circle)
    {
        if (circle)
        {
            if (circleSprite == null) circleSprite = CreateShapeSprite(true);
            return circleSprite;
        }

        if (squareSprite == null) squareSprite = CreateShapeSprite(false);
        return squareSprite;
    }

    private Sprite CreateShapeSprite(bool circle)
    {
        const int size = 48;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        texture.filterMode = FilterMode.Point;
        var pixels = new Color[size * size];
        Vector2 center = new Vector2((size - 1) * 0.5f, (size - 1) * 0.5f);
        float radius = size * 0.46f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                bool inside = !circle || Vector2.Distance(new Vector2(x, y), center) <= radius;
                pixels[y * size + x] = inside ? Color.white : Color.clear;
            }
        }

        texture.SetPixels(pixels);
        texture.Apply();
        return Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), size);
    }

    private void RemovePreviousLevel()
    {
        if (generatedRoot == null) generatedRoot = GameObject.Find(GeneratedRootName);
        if (generatedRoot != null)
        {
            generatedRoot.SetActive(false);
            Destroy(generatedRoot);
            generatedRoot = null;
        }
    }

    private void RemoveLegacyGameplayObjects()
    {
        GameObject[] allObjects = FindObjectsOfType<GameObject>();
        for (int i = 0; i < allObjects.Length; i++)
        {
            GameObject item = allObjects[i];
            if (item == null || item == gameObject || item.GetComponent<GameUI>() != null ||
                item.GetComponent<Camera>() != null || item.GetComponent<Canvas>() != null)
            {
                continue;
            }

            string objectName = item.name;
            bool isTreasureObjectForAnotherMode =
                currentQuest != null && currentQuest.GetQuestType() != QuestType.TREASURE &&
                item.GetComponent<TreasureGoal>() != null;
            if (objectName == "Player" || objectName == "Treasure" || objectName == "Enemy" ||
                objectName == "Destination" || objectName == "Exit" || objectName == "Coins" ||
                objectName.StartsWith("Obstacle_") || objectName.StartsWith("Coin_") || isTreasureObjectForAnotherMode)
            {
                item.SetActive(false);
                Destroy(item);
            }
        }
    }
}
