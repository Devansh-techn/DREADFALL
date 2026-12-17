using UnityEngine;

public abstract class RogueliteInteractable : MonoBehaviour
{
    public abstract void Interact();

    /// <summary>Short action text for the HUD interaction prompt ("[E] ..."). Null hides the prompt. Presentation only.</summary>
    public virtual string Prompt { get { return "Interact"; } }

    /// <summary>
    /// Selection bonus in metres: when several interactables are in reach and in front of the player, the one with the smallest
    /// (distance - Priority) is used. Lets the extraction portal win over a chest that happens to stand beside it.
    /// </summary>
    public virtual float Priority { get { return 0f; } }
}

public class RogueliteChest : RogueliteInteractable
{
    public const int RewardXp = 20;

    private bool opened;
    /// <summary>Stable id of this reward source, assigned by RogueliteWorldBuilder (C:{room}:{n}).</summary>
    public string rewardId;
    private int rolledGold = -1;   // rolled once per chest, so a retry can never re-roll the amount
    private System.Func<string, int, int, RewardOutcome> grantHook;
    private System.Action<GameObject> openHook;

    public bool IsOpen { get { return opened; } }

    public override string Prompt { get { return opened ? null : "Open chest"; } }

    /// <summary>
    /// Test seam only. Production leaves both hooks unset: rewards go to RogueliteGameManager and opening changes the chest's look.
    /// The editor tests use it to drive the real Interact() logic against a RogueliteSession on an in-memory file system.
    /// </summary>
    public void SetRewardHooks(System.Func<string, int, int, RewardOutcome> grant, System.Action<GameObject> open)
    {
        grantHook = grant;
        openHook = open;
    }

    // Designed levels set these from the seed (deterministic per reward id); the legacy corridor keeps the P1 random roll.
    public int fixedGold = -1;
    public int fixedXp = -1;
    public string lootCode = "";

    private int RollGold()
    {
        if (rolledGold < 0) rolledGold = fixedGold >= 0 ? fixedGold : Random.Range(35, 81);
        return rolledGold;
    }

    private int Xp { get { return fixedXp >= 0 ? fixedXp : RewardXp; } }

    public override void Interact()
    {
        if (opened) return;

        RewardOutcome outcome;
        if (grantHook != null)
        {
            outcome = grantHook(rewardId, RollGold(), Xp);
        }
        else
        {
            RogueliteGameManager manager = RogueliteGameManager.Instance;
            if (manager == null)
            {
                Debug.LogWarning("[Roguelite] Chest '" + rewardId + "' stays closed: there is no game manager to grant its reward.");
                return;
            }
            outcome = manager.GrantReward(rewardId, RollGold(), Xp, 0, lootCode);
        }

        switch (outcome)
        {
            case RewardOutcome.Granted:
            case RewardOutcome.Duplicate:
                // Granted: paid and recorded. Duplicate: the logical reward was already handled (e.g. a regenerated chest after a resume).
                Open(outcome);
                break;
            case RewardOutcome.Failed:
                Debug.LogWarning("[Roguelite] Chest '" + rewardId + "' stays closed: its reward could not be saved. Interact with it again once saving works.");
                break;
            default:
                Debug.LogWarning("[Roguelite] Chest '" + rewardId + "' stays closed: its reward was not granted (invalid reward id, or the expedition cannot accept rewards right now).");
                break;
        }
    }

    private void Open(RewardOutcome outcome)
    {
        opened = true;
        if (openHook != null) { openHook(gameObject); return; }
        Transform lid = transform.Find("LidPivot");
        if (lid != null)
        {
            // Playable-build chest model: swing the lid open and show what was paid (presentation only).
            lid.localRotation = Quaternion.Euler(-105f, 0f, 0f);
            if (Application.isPlaying)
            {
                string text = outcome == RewardOutcome.Granted ? "+" + rolledGold + " gold   +" + Xp + " XP" : "Already claimed";
                RogueliteFeedback.Popup(transform.position + Vector3.up * 1.4f, text, outcome == RewardOutcome.Granted ? new Color(1f, .85f, .3f) : Color.gray);
            }
            return;
        }
        // Legacy single-cube chest (M1.1 look).
        Renderer body = GetComponent<Renderer>();
        transform.localScale = new Vector3(1.15f, 0.55f, 0.85f);
        transform.position += Vector3.down * 0.225f; // keep the shrunken lid-open chest resting on the floor (height 1.0 -> 0.55)
        if (body != null) body.material.color = new Color(0.25f, 0.85f, 0.5f);
    }
}

public class RogueliteExtraction : RogueliteInteractable
{
    /// <summary>Extraction is the most important action: it wins over a chest within 1.5 m of the same reach.</summary>
    public override float Priority { get { return 1.5f; } }

    public override string Prompt
    {
        get
        {
            RogueliteGameManager m = RogueliteGameManager.Instance;
            if (m == null || !m.InRun) return "Extraction locked";
            if (m.ActiveRun.extractionUnlocked) return "Extract and bank your gold";
            if (m.ActiveRun.generatorVersion == 2) return "Extraction sealed: " + RogueliteGameManager.UnlockRequirementText(m.ActiveRun);
            return "Extraction locked: reach the final chamber";
        }
    }

    public override void Interact()
    {
        if (RogueliteGameManager.Instance != null) RogueliteGameManager.Instance.Extract();
    }
}
