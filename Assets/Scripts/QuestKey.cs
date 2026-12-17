using UnityEngine;

public class QuestKey : MonoBehaviour
{
    public ExitDoor exitDoor;
    private bool collected;

    void OnTriggerEnter2D(Collider2D other)
    {
        if (collected || other == null || other.GetComponent<PlayerController>() == null)
        {
            return;
        }

        if (GameManager.Instance == null || GameManager.Instance.CurrentQuestType != QuestType.ESCAPE)
        {
            return;
        }

        collected = true;
        if (exitDoor != null) exitDoor.Unlock();
        GameManager.Instance.SetKeyFound();
        Destroy(gameObject);
    }
}
