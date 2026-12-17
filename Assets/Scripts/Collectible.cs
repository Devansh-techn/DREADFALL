using UnityEngine;

public class Collectible : MonoBehaviour
{
    private bool collected;

    void OnTriggerEnter2D(Collider2D other)
    {
        if (collected || other == null || other.GetComponent<PlayerController>() == null)
        {
            return;
        }

        if (GameManager.Instance == null || GameManager.Instance.CurrentQuestType != QuestType.COLLECT)
        {
            return;
        }

        collected = true;
        GameManager.Instance.CollectItem();
        Destroy(gameObject);
    }
}
