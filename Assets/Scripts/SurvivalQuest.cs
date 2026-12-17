using UnityEngine;

public class SurvivalQuest : MonoBehaviour
{
    public float secondsToSurvive = 10f;
    public float currentTime;
    private bool questActive;

    void Start()
    {
        ResetTimer();
    }

    void Update()
    {
        if (GameManager.Instance == null || GameManager.Instance.CurrentQuest == null)
        {
            return;
        }

        if (GameManager.Instance.CurrentQuest.GetQuestType() != QuestType.SURVIVE)
        {
            enabled = false;
            return;
        }

        if (!questActive)
        {
            return;
        }

        currentTime -= Time.deltaTime;
        int remaining = Mathf.CeilToInt(Mathf.Max(0f, currentTime));
        var ui = FindObjectOfType<GameUI>();
        if (ui != null)
        {
            ui.ShowStatus("SURVIVE: " + remaining);
        }

        if (currentTime <= 0f)
        {
            if (ui != null)
            {
                ui.Complete("YOU SURVIVED!");
            }
            questActive = false;
        }
    }

    public void ResetTimer()
    {
        currentTime = secondsToSurvive;
        questActive = true;
        var ui = FindObjectOfType<GameUI>();
        if (ui != null)
        {
            ui.ShowStatus("SURVIVE: " + Mathf.CeilToInt(currentTime));
        }
    }

    void OnTriggerEnter2D(Collider2D other)
    {
        if (!questActive || other == null)
        {
            return;
        }

        bool isPlayer = other.GetComponent<PlayerController>() != null;
        bool isObstacle = other.GetComponent<ObstacleBlock>() != null;

        if (!isPlayer && !isObstacle)
        {
            return;
        }

        currentTime = secondsToSurvive;
        var ui = FindObjectOfType<GameUI>();
        if (ui != null)
        {
            ui.ShowStatus("HIT! Survival reset.");
        }
    }
}
