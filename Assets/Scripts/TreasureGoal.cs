using UnityEngine;

public class TreasureGoal : MonoBehaviour
{
    public QuestType requiredType = QuestType.TREASURE;

    void OnTriggerEnter2D(Collider2D other)
    {
        if (other == null || other.GetComponent<PlayerController>() == null)
        {
            return;
        }

        if (GameManager.Instance == null || GameManager.Instance.CurrentQuest == null)
        {
            return;
        }

        if (GameManager.Instance.CurrentQuest.GetQuestType() != requiredType)
        {
            return;
        }

        var ui = FindObjectOfType<GameUI>();
        if (ui != null)
        {
            ui.Complete("TREASURE FOUND!");
        }

        gameObject.SetActive(false);
    }
}

