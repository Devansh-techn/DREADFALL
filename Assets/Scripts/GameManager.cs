using UnityEngine;
using UnityEngine.SceneManagement;

public class GameManager : MonoBehaviour
{
    public static GameManager Instance { get; private set; }

    public QuestData CurrentQuest { get; private set; }
    public QuestType CurrentQuestType => CurrentQuest != null ? CurrentQuest.GetQuestType() : QuestType.TREASURE;
    public bool IsGameFinished { get; private set; }
    public bool IsGameOver { get; private set; }
    public int CollectedCount { get; private set; }
    public int CollectGoal { get; private set; }
    public int EnemiesRemaining { get; private set; }
    public int PlayerHealthValue { get; private set; }
    public bool HasQuestKey { get; private set; }
    public float SurvivalTimeRemaining { get; private set; }

    private ProceduralLevelGenerator levelGenerator;
    private GameUI gameUI;
    private bool gameplayActive;

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject);
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    void OnDestroy()
    {
        if (Instance == this)
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            Instance = null;
        }
    }

    void Update()
    {
        if (!gameplayActive || IsGameFinished || CurrentQuest == null || CurrentQuestType != QuestType.SURVIVE)
        {
            return;
        }

        SurvivalTimeRemaining = Mathf.Max(0f, SurvivalTimeRemaining - Time.deltaTime);
        RefreshGameplayStatus();
        if (SurvivalTimeRemaining <= 0f)
        {
            CompleteQuest("YOU SURVIVED!");
        }
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name != "Game")
        {
            gameplayActive = false;
            gameUI = null;
            return;
        }

        gameUI = FindObjectOfType<GameUI>();
        if (CurrentQuest == null)
        {
            SetQuest(Fallback("Find the treasure"));
        }

        if (levelGenerator == null)
        {
            levelGenerator = GetComponent<ProceduralLevelGenerator>();
            if (levelGenerator == null) levelGenerator = gameObject.AddComponent<ProceduralLevelGenerator>();
        }

        Debug.Log("GENERATING GAMEPLAY TYPE: " + CurrentQuest.type);
        levelGenerator.GenerateLevel(CurrentQuest);
    }

    public void SetQuest(QuestData quest)
    {
        CurrentQuest = quest ?? Fallback("Complete the quest");
        CurrentQuest.EnsureValid();
        Debug.Log("QUEST TYPE RECEIVED: " + CurrentQuest.type);
        ResetQuestState();
    }

    public QuestData Fallback(string idea)
    {
        QuestType type = InferQuestType(idea);
        return new QuestData
        {
            title = type == QuestType.ESCAPE ? "The Prison Break" : "The Hidden Cache",
            story = "A changing map awaits. Explore it and complete the generated objective.",
            objective = string.IsNullOrWhiteSpace(idea) ? "Find the treasure" : idea.Trim(),
            type = type.ToString(),
            difficulty = "MEDIUM",
            reward = type == QuestType.ESCAPE ? 350 : 250,
            level = QuestLevelData.DefaultsFor(type),
            source = "offline-demo"
        };
    }

    private static QuestType InferQuestType(string idea)
    {
        string text = string.IsNullOrWhiteSpace(idea) ? string.Empty : idea.Trim().ToLowerInvariant();
        if (text.Contains("survive") || text.Contains("stay alive")) return QuestType.SURVIVE;
        if (text.Contains("escape") || text.Contains("prison") || text.Contains("key") || text.Contains("break out") ||
            text.Contains("locked door") || text.Contains("get out"))
        {
            return QuestType.ESCAPE;
        }
        if (text.Contains("defeat") || text.Contains("enemy") || text.Contains("enemies") ||
            text.Contains("monster") || text.Contains("guard") || text.Contains("fight"))
        {
            return QuestType.COMBAT;
        }
        if (text.Contains("collect") || text.Contains("coin") || text.Contains("gather") ||
            text.Contains("pick up") || text.Contains("item"))
        {
            return QuestType.COLLECT;
        }
        if (text.Contains("reach") || text.Contains("castle") || text.Contains("destination") ||
            text.Contains("arrive"))
        {
            return QuestType.REACH;
        }

        return QuestType.TREASURE;
    }

    public void RestartQuest()
    {
        if (CurrentQuest == null || levelGenerator == null)
        {
            return;
        }

        ResetQuestState();
        levelGenerator.GenerateLevel(CurrentQuest);
    }

    private void ResetQuestState()
    {
        IsGameFinished = false;
        IsGameOver = false;
        gameplayActive = false;
        CollectedCount = 0;
        CollectGoal = CurrentQuest != null && CurrentQuest.level != null
            ? Mathf.Clamp(CurrentQuest.level.coinCount, 1, 12)
            : 5;
        EnemiesRemaining = 0;
        HasQuestKey = false;
        SurvivalTimeRemaining = CurrentQuest != null && CurrentQuest.level != null
            ? CurrentQuest.level.timeLimit
            : 30f;

        if (gameUI == null) gameUI = FindObjectOfType<GameUI>();
        if (gameUI != null) gameUI.ResetPanel();
    }

    public void InitializeGameplay(int enemies, int collectGoal, int playerHealth, int timeLimit)
    {
        IsGameFinished = false;
        IsGameOver = false;
        gameplayActive = true;
        EnemiesRemaining = Mathf.Max(0, enemies);
        CollectGoal = Mathf.Clamp(collectGoal, 1, 12);
        PlayerHealthValue = Mathf.Clamp(playerHealth, 50, 200);
        CollectedCount = 0;
        HasQuestKey = false;
        SurvivalTimeRemaining = Mathf.Max(0, timeLimit);

        if (gameUI == null) gameUI = FindObjectOfType<GameUI>();
        if (gameUI != null)
        {
            gameUI.ResetPanel();
            gameUI.RefreshGameplayStatus();
        }
    }

    public void EnemyDefeated()
    {
        if (IsGameFinished || CurrentQuestType != QuestType.COMBAT)
        {
            return;
        }

        EnemiesRemaining = Mathf.Max(0, EnemiesRemaining - 1);
        RefreshGameplayStatus();
        if (EnemiesRemaining == 0)
        {
            CompleteQuest("ALL ENEMIES DEFEATED!");
        }
    }

    public void CollectItem()
    {
        if (IsGameFinished || CurrentQuestType != QuestType.COLLECT)
        {
            return;
        }

        CollectedCount = Mathf.Min(CollectGoal, CollectedCount + 1);
        RefreshGameplayStatus();
        if (CollectedCount >= CollectGoal)
        {
            CompleteQuest("ALL ITEMS COLLECTED!");
        }
    }

    public void SetKeyFound()
    {
        if (IsGameFinished || CurrentQuestType != QuestType.ESCAPE)
        {
            return;
        }

        HasQuestKey = true;
        RefreshGameplayStatus();
    }

    public void UpdatePlayerHealth(int currentHealth)
    {
        PlayerHealthValue = Mathf.Max(0, currentHealth);
        RefreshGameplayStatus();
    }

    public void CompleteQuest(string message)
    {
        if (IsGameFinished) return;

        IsGameFinished = true;
        gameplayActive = false;
        if (levelGenerator != null) levelGenerator.StopGameplay();
        if (gameUI == null) gameUI = FindObjectOfType<GameUI>();
        if (gameUI != null) gameUI.ShowCompletion(message, CurrentQuest != null ? CurrentQuest.reward : 250);
    }

    public void GameOver()
    {
        if (IsGameFinished) return;

        IsGameFinished = true;
        IsGameOver = true;
        gameplayActive = false;
        if (levelGenerator != null) levelGenerator.StopGameplay();
        if (gameUI == null) gameUI = FindObjectOfType<GameUI>();
        if (gameUI != null) gameUI.ShowGameOver();
    }

    public void RefreshGameplayStatus()
    {
        if (gameUI == null) gameUI = FindObjectOfType<GameUI>();
        if (gameUI != null) gameUI.RefreshGameplayStatus();
    }
}
