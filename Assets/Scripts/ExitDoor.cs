using UnityEngine;

public class ExitDoor : MonoBehaviour
{
    public bool IsUnlocked { get; private set; }
    private SpriteRenderer spriteRenderer;

    public void Initialize(bool locked)
    {
        IsUnlocked = !locked;
        spriteRenderer = GetComponent<SpriteRenderer>();
        UpdateAppearance();
    }

    public void Unlock()
    {
        IsUnlocked = true;
        UpdateAppearance();
        var ui = FindObjectOfType<GameUI>();
        if (ui != null) ui.RefreshGameplayStatus();
    }

    void OnTriggerEnter2D(Collider2D other)
    {
        if (!IsUnlocked || other == null || other.GetComponent<PlayerController>() == null)
        {
            return;
        }

        if (GameManager.Instance != null && GameManager.Instance.CurrentQuestType == QuestType.ESCAPE)
        {
            GameManager.Instance.CompleteQuest("DUNGEON ESCAPED!");
        }
    }

    private void UpdateAppearance()
    {
        if (spriteRenderer == null) spriteRenderer = GetComponent<SpriteRenderer>();
        if (spriteRenderer != null) spriteRenderer.color = IsUnlocked ? new Color(0.2f, 1f, 0.35f) : new Color(0.55f, 0.2f, 0.85f);
    }
}
