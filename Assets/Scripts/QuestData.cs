using System;

public enum QuestType
{
    TREASURE,
    COMBAT,
    COLLECT,
    ESCAPE,
    REACH,
    SURVIVE
}

[Serializable]
public class QuestLevelData
{
    public int width = 22;
    public int height = 12;
    public int obstacleCount = 10;
    public int enemyCount;
    public int coinCount;
    public int collectCount;
    public int timeLimit;
    public int playerHealth = 100;
    public bool keyRequired;

    public void ApplySafeDefaults(QuestType type)
    {
        if (width <= 0) width = 22;
        if (height <= 0) height = 12;
        if (obstacleCount <= 0) obstacleCount = type == QuestType.REACH ? 12 : type == QuestType.COLLECT ? 6 : 10;
        if (playerHealth <= 0) playerHealth = 100;

        switch (type)
        {
            case QuestType.TREASURE:
                if (enemyCount < 0) enemyCount = 0;
                if (coinCount < 0) coinCount = 0;
                break;
            case QuestType.COMBAT:
                if (enemyCount <= 0) enemyCount = 3;
                break;
            case QuestType.COLLECT:
                if (coinCount <= 0) coinCount = collectCount > 0 ? collectCount : 5;
                break;
            case QuestType.ESCAPE:
                keyRequired = true;
                break;
            case QuestType.REACH:
                break;
            case QuestType.SURVIVE:
                if (enemyCount <= 0) enemyCount = 4;
                if (timeLimit <= 0) timeLimit = 30;
                break;
        }

        width = Clamp(width, 16, 30);
        height = Clamp(height, 10, 18);
        obstacleCount = Clamp(obstacleCount, 4, 25);
        enemyCount = Clamp(enemyCount, 0, 8);
        coinCount = Clamp(coinCount, 0, 12);
        collectCount = Clamp(collectCount, 0, 12);
        timeLimit = type == QuestType.SURVIVE ? Clamp(timeLimit, 10, 120) : Clamp(timeLimit, 0, 120);
        playerHealth = Clamp(playerHealth, 50, 200);

        if (type == QuestType.COLLECT && coinCount == 0)
        {
            coinCount = 5;
        }

        if ((type == QuestType.COMBAT || type == QuestType.SURVIVE) && enemyCount == 0)
        {
            enemyCount = type == QuestType.COMBAT ? 3 : 4;
        }
    }

    private static int Clamp(int value, int min, int max)
    {
        return Math.Max(min, Math.Min(max, value));
    }

    public static QuestLevelData DefaultsFor(QuestType type)
    {
        var level = new QuestLevelData();
        switch (type)
        {
            case QuestType.TREASURE:
                level.obstacleCount = 10;
                level.enemyCount = 0;
                break;
            case QuestType.COMBAT:
                level.obstacleCount = 8;
                level.enemyCount = 3;
                break;
            case QuestType.COLLECT:
                level.obstacleCount = 6;
                level.coinCount = 5;
                break;
            case QuestType.ESCAPE:
                level.obstacleCount = 10;
                level.keyRequired = true;
                break;
            case QuestType.REACH:
                level.obstacleCount = 12;
                break;
            case QuestType.SURVIVE:
                level.obstacleCount = 10;
                level.enemyCount = 4;
                level.timeLimit = 30;
                break;
        }

        level.ApplySafeDefaults(type);
        return level;
    }
}

[Serializable]
public class QuestData
{
    public string title = "The Hidden Cache";
    public string story = "Explore the generated map and complete the objective.";
    public string objective = "Find the treasure";
    public string type = "TREASURE";
    public string difficulty = "MEDIUM";
    public int reward = 250;
    public string source = "offline-demo";
    public QuestLevelData level;

    public QuestType GetQuestType()
    {
        string normalizedType = string.IsNullOrWhiteSpace(type) ? string.Empty : type.Trim().ToUpperInvariant();
        if (Enum.TryParse(normalizedType, out QuestType parsed) && Enum.IsDefined(typeof(QuestType), parsed))
        {
            return parsed;
        }

        return QuestType.TREASURE;
    }

    public QuestLevelData EnsureValid()
    {
        if (string.IsNullOrWhiteSpace(title)) title = "The Hidden Cache";
        if (string.IsNullOrWhiteSpace(story)) story = "Explore the generated map and complete the objective.";
        if (string.IsNullOrWhiteSpace(objective)) objective = "Complete the quest.";
        type = GetQuestType().ToString();
        if (reward < 0) reward = 250;
        reward = Math.Max(100, Math.Min(1000, reward));
        if (string.IsNullOrWhiteSpace(difficulty)) difficulty = "MEDIUM";
        difficulty = difficulty.Trim().ToUpperInvariant();
        if (difficulty != "EASY" && difficulty != "MEDIUM" && difficulty != "HARD") difficulty = "MEDIUM";

        if (level == null) level = QuestLevelData.DefaultsFor(GetQuestType());
        level.ApplySafeDefaults(GetQuestType());
        return level;
    }
}
