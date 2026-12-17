using UnityEngine;

public class PlayerHealth : MonoBehaviour
{
    public int CurrentHealth { get; private set; }
    public int MaximumHealth { get; private set; }

    public void Initialize(int health)
    {
        MaximumHealth = Mathf.Clamp(health, 50, 200);
        CurrentHealth = MaximumHealth;
        NotifyChanged();
    }

    public void Damage(int amount)
    {
        if (GameManager.Instance == null || GameManager.Instance.IsGameFinished || amount <= 0)
        {
            return;
        }

        CurrentHealth = Mathf.Max(0, CurrentHealth - amount);
        NotifyChanged();

        if (CurrentHealth == 0)
        {
            GameManager.Instance.GameOver();
        }
    }

    private void NotifyChanged()
    {
        if (GameManager.Instance != null)
        {
            GameManager.Instance.UpdatePlayerHealth(CurrentHealth);
        }

        var ui = FindObjectOfType<GameUI>();
        if (ui != null) ui.RefreshGameplayStatus();
    }
}
