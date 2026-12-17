using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using TMPro;

public class GameUI : MonoBehaviour
{
    public TMP_Text quest;
    public TMP_Text complete;
    public TMP_Text status;
    public Button restartButton;
    public Button menuButton;

    private Canvas canvas;
    private Coroutine returnRoutine;

    void Awake()
    {
        EnsureUI();
    }

    void Start()
    {
        SetupQuestDisplay();
        ResetPanel();
    }

    public void SetupQuestDisplay()
    {
        EnsureUI();
        QuestData data = GameManager.Instance != null ? GameManager.Instance.CurrentQuest : null;
        if (data == null || quest == null) return;

        quest.text = "<b>" + data.title + "</b>  •  " + data.type + "  •  " + data.difficulty +
                     "  •  " + data.reward + " GOLD\n" + data.objective;
        RefreshGameplayStatus();
    }

    public void RefreshGameplayStatus()
    {
        if (status == null || GameManager.Instance == null || GameManager.Instance.CurrentQuest == null)
        {
            return;
        }

        var manager = GameManager.Instance;
        switch (manager.CurrentQuestType)
        {
            case QuestType.TREASURE:
                status.text = "FIND THE TREASURE" +
                              (manager.CurrentQuest.level.enemyCount > 0 ? "\nHP: " + manager.PlayerHealthValue : string.Empty);
                break;
            case QuestType.COMBAT:
                status.text = "ENEMIES REMAINING: " + manager.EnemiesRemaining +
                              "\nHP: " + manager.PlayerHealthValue + "     WASD / ARROWS: MOVE     SPACE: ATTACK";
                break;
            case QuestType.COLLECT:
                status.text = "COLLECTED: " + manager.CollectedCount + " / " + manager.CollectGoal;
                break;
            case QuestType.ESCAPE:
                status.text = "PRISON ESCAPE\nFIND THE CLUE" +
                              (manager.HasQuestKey ? "\nKEY: FOUND" : "\nKEY: NOT FOUND") +
                              "\nEXIT: " + (manager.HasQuestKey ? "UNLOCKED" : "LOCKED");
                break;
            case QuestType.REACH:
                status.text = "DESTINATION: REACH THE TARGET";
                break;
            case QuestType.SURVIVE:
                status.text = "SURVIVE: " + Mathf.CeilToInt(manager.SurvivalTimeRemaining) +
                              "\nHP: " + manager.PlayerHealthValue;
                break;
        }
    }

    public void ShowStatus(string message)
    {
        if (status != null) status.text = message;
    }

    public void ShowCompletion(string message, int reward)
    {
        EnsureUI();
        if (complete != null)
        {
            complete.text = "QUEST COMPLETE!\n\n" + message + "\n\n+" + reward + " GOLD";
            complete.gameObject.SetActive(true);
        }

        SetButtonsVisible(true);
        if (returnRoutine != null) StopCoroutine(returnRoutine);
        returnRoutine = StartCoroutine(ReturnToMainMenu());
    }

    public void ShowGameOver()
    {
        EnsureUI();
        if (complete != null)
        {
            complete.text = "GAME OVER\n\nYour health reached zero.";
            complete.gameObject.SetActive(true);
        }
        SetButtonsVisible(true);
        if (returnRoutine != null) StopCoroutine(returnRoutine);
        returnRoutine = null;
    }

    public void ResetPanel()
    {
        EnsureUI();
        if (returnRoutine != null)
        {
            StopCoroutine(returnRoutine);
            returnRoutine = null;
        }

        if (complete != null) complete.gameObject.SetActive(false);
        SetButtonsVisible(false);
    }

    public void Complete(string message)
    {
        if (GameManager.Instance != null) GameManager.Instance.CompleteQuest(message);
    }

    public void RestartQuest()
    {
        if (GameManager.Instance != null) GameManager.Instance.RestartQuest();
    }

    public void Back()
    {
        if (returnRoutine != null) StopCoroutine(returnRoutine);
        SceneManager.LoadScene("Main");
    }

    private IEnumerator ReturnToMainMenu()
    {
        yield return new WaitForSeconds(3f);
        SceneManager.LoadScene("Main");
    }

    private void EnsureUI()
    {
        if (canvas == null) canvas = GetComponentInChildren<Canvas>(true);
        if (canvas == null) canvas = FindObjectOfType<Canvas>();
        if (canvas == null)
        {
            var canvasObject = new GameObject("GameCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvasObject.GetComponent<CanvasScaler>().uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            canvasObject.GetComponent<CanvasScaler>().referenceResolution = new Vector2(1280f, 720f);
        }

        if (quest == null) quest = FindText("Quest");
        if (complete == null) complete = FindText("Complete");
        if (status == null) status = FindText("GameplayStatus");

        if (quest == null)
        {
            quest = CreateText("Quest", new Vector2(0f, -40f), new Vector2(1100f, 110f), 24f);
        }
        if (status == null)
        {
            status = CreateText("GameplayStatus", new Vector2(0f, -135f), new Vector2(900f, 75f), 22f);
        }
        if (complete == null)
        {
            complete = CreateText("Complete", Vector2.zero, new Vector2(800f, 260f), 36f);
            complete.gameObject.SetActive(false);
        }

        if (restartButton == null) restartButton = FindButton("RestartQuest");
        if (menuButton == null) menuButton = FindButton("ReturnToMenu");
        if (restartButton == null)
        {
            restartButton = CreateButton("RestartQuest", "RESTART QUEST", new Vector2(0f, -135f));
            restartButton.onClick.AddListener(RestartQuest);
        }
        if (menuButton == null)
        {
            menuButton = CreateButton("ReturnToMenu", "MAIN MENU", new Vector2(0f, -205f));
            menuButton.onClick.AddListener(Back);
        }
    }

    private TMP_Text FindText(string objectName)
    {
        Transform found = canvas != null ? canvas.transform.Find(objectName) : null;
        return found != null ? found.GetComponent<TMP_Text>() : null;
    }

    private Button FindButton(string objectName)
    {
        Transform found = canvas != null ? canvas.transform.Find(objectName) : null;
        return found != null ? found.GetComponent<Button>() : null;
    }

    private TMP_Text CreateText(string objectName, Vector2 position, Vector2 size, float fontSize)
    {
        var textObject = new GameObject(objectName, typeof(RectTransform), typeof(TextMeshProUGUI));
        textObject.transform.SetParent(canvas.transform, false);
        var text = textObject.GetComponent<TextMeshProUGUI>();
        text.fontSize = fontSize;
        text.alignment = TextAlignmentOptions.Center;
        text.color = Color.white;
        var rect = text.rectTransform;
        Vector2 anchor = objectName == "Complete" ? new Vector2(0.5f, 0.5f) : new Vector2(0.5f, 1f);
        rect.anchorMin = anchor;
        rect.anchorMax = anchor;
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
        return text;
    }

    private Button CreateButton(string objectName, string label, Vector2 position)
    {
        var buttonObject = new GameObject(objectName, typeof(RectTransform), typeof(Image), typeof(Button));
        buttonObject.transform.SetParent(canvas.transform, false);
        var rect = buttonObject.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = new Vector2(260f, 56f);

        var image = buttonObject.GetComponent<Image>();
        image.color = new Color(0.12f, 0.5f, 0.6f, 0.96f);
        var button = buttonObject.GetComponent<Button>();
        var labelText = CreateText(label + "Label", Vector2.zero, rect.sizeDelta, 20f);
        labelText.transform.SetParent(buttonObject.transform, false);
        labelText.rectTransform.anchorMin = Vector2.zero;
        labelText.rectTransform.anchorMax = Vector2.one;
        labelText.rectTransform.offsetMin = Vector2.zero;
        labelText.rectTransform.offsetMax = Vector2.zero;
        labelText.text = label;
        labelText.raycastTarget = false;
        return button;
    }

    private void SetButtonsVisible(bool visible)
    {
        if (restartButton != null) restartButton.gameObject.SetActive(visible);
        if (menuButton != null) menuButton.gameObject.SetActive(visible);
    }
}
