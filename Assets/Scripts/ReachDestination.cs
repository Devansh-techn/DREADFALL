using UnityEngine;

public class ReachDestination : MonoBehaviour
{
    void OnTriggerEnter2D(Collider2D other)
    {
        if (other == null || other.GetComponent<PlayerController>() == null)
        {
            return;
        }

        if (GameManager.Instance != null && GameManager.Instance.CurrentQuestType == QuestType.REACH)
        {
            GameManager.Instance.CompleteQuest("DESTINATION REACHED!");
        }
    }
}
