using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;
using TMPro;

public class MainMenuUI : MonoBehaviour
{
    public TMP_InputField input;
    public TMP_Text preview;
    public TMP_Text status;
    public Button generate;
    public Button play;

    public void Generate()
    {
        EnsureServices();
        string idea = input != null ? input.text : string.Empty;

        if (generate != null) generate.interactable = false;
        if (status != null) status.text = "Generating quest and level...";

        StartCoroutine(QuestApi.Instance.Generate(
            idea,
            questData =>
            {
                GameManager.Instance.SetQuest(questData);
                Show(questData);
                if (generate != null) generate.interactable = true;
            },
            error =>
            {
                QuestData fallback = GameManager.Instance.Fallback(idea);
                GameManager.Instance.SetQuest(fallback);
                Show(fallback);
                if (status != null) status.text = error;
                if (generate != null) generate.interactable = true;
            }));
    }

    public void Play()
    {
        EnsureServices();
        if (GameManager.Instance.CurrentQuest == null)
        {
            GameManager.Instance.SetQuest(GameManager.Instance.Fallback(input != null ? input.text : string.Empty));
        }

        SceneManager.LoadScene("Game");
    }

    private void EnsureServices()
    {
        if (GameManager.Instance == null)
        {
            var managerObject = new GameObject("GameManager");
            managerObject.AddComponent<GameManager>();
        }

        if (QuestApi.Instance == null)
        {
            GameManager.Instance.gameObject.AddComponent<QuestApi>();
        }
    }

    private void Show(QuestData questData)
    {
        if (questData == null) return;

        if (preview != null)
        {
            var level = questData.level ?? QuestLevelData.DefaultsFor(questData.GetQuestType());
            preview.text = "<b>" + questData.title + "</b>\n\n" +
                           questData.story + "\n\n" +
                           "<b>OBJECTIVE</b>\n" + questData.objective + "\n\n" +
                           "<b>TYPE</b> " + questData.type + "   " +
                           "<b>DIFFICULTY</b> " + questData.difficulty + "   " +
                           "<b>REWARD</b> " + questData.reward + " Gold\n" +
                           "<b>LEVEL</b> " + level.width + " x " + level.height + "   " +
                           "<b>OBSTACLES</b> " + level.obstacleCount + "   " +
                           "<b>ENEMIES</b> " + level.enemyCount + "   " +
                           "<b>ITEMS</b> " + level.coinCount;
            preview.alignment = TextAlignmentOptions.TopLeft;
            preview.fontSizeMin = 16f;
            preview.fontSizeMax = 21f;
            preview.enableAutoSizing = true;
            preview.enableWordWrapping = true;
        }

        if (status != null) status.text = "Quest generated • " + (questData.source ?? "offline-demo");
    }
}
