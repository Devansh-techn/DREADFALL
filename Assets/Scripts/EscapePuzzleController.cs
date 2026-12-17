using UnityEngine;

public class EscapePuzzleController : MonoBehaviour
{
    private static readonly string[] SwitchNames = { "BLUE", "RED", "GREEN" };
    private Transform player;
    private GameUI gameUI;
    private Vector2 cluePosition;
    private SpriteRenderer[] switches;
    private ProceduralLevelGenerator levelGenerator;
    private ExitDoor exit;
    private Vector2 keyPosition;
    private int nextSwitch;
    private bool puzzleSolved;

    public void Initialize(
        Transform playerTransform,
        GameUI ui,
        Vector2 clue,
        SpriteRenderer[] puzzleSwitches,
        ProceduralLevelGenerator generator,
        ExitDoor exitDoor,
        Vector2 keySpawnPosition)
    {
        player = playerTransform;
        gameUI = ui;
        cluePosition = clue;
        switches = puzzleSwitches;
        levelGenerator = generator;
        exit = exitDoor;
        keyPosition = keySpawnPosition;
    }

    private void Update()
    {
        if (puzzleSolved || player == null || switches == null ||
            GameManager.Instance == null || GameManager.Instance.IsGameFinished ||
            GameManager.Instance.CurrentQuestType != QuestType.ESCAPE ||
            !Input.GetKeyDown(KeyCode.E))
        {
            return;
        }

        if (Vector2.Distance(player.position, cluePosition) <= 1.6f)
        {
            ShowStatus("CLUE: ACTIVATE THE SWITCHES IN ORDER\nBLUE  ->  RED  ->  GREEN");
            return;
        }

        for (int i = 0; i < switches.Length; i++)
        {
            if (switches[i] != null && Vector2.Distance(player.position, switches[i].transform.position) <= 1.5f)
            {
                ActivateSwitch(i);
                return;
            }
        }
    }

    private void ActivateSwitch(int index)
    {
        if (index != nextSwitch)
        {
            nextSwitch = 0;
            for (int i = 0; i < switches.Length; i++)
            {
                if (switches[i] != null)
                {
                    switches[i].color = SwitchColor(i);
                }
            }

            ShowStatus("WRONG ORDER. TRY AGAIN.");
            return;
        }

        switches[index].color = Color.white;
        nextSwitch++;
        if (nextSwitch < switches.Length)
        {
            ShowStatus("SWITCHES: " + nextSwitch + " / " + switches.Length);
            return;
        }

        puzzleSolved = true;
        levelGenerator.CreateEscapeKey(exit, keyPosition);
        ShowStatus("PUZZLE SOLVED: THE KEY IS AVAILABLE");
    }

    private static Color SwitchColor(int index)
    {
        switch (index)
        {
            case 0: return new Color(0.15f, 0.48f, 1f);
            case 1: return new Color(1f, 0.2f, 0.2f);
            default: return new Color(0.2f, 0.9f, 0.28f);
        }
    }

    private void ShowStatus(string message)
    {
        if (gameUI == null) gameUI = FindObjectOfType<GameUI>();
        if (gameUI != null) gameUI.ShowStatus(message);
    }
}
