#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

public static class BuildDemoScenes
{
    [MenuItem("AI Quest Generator/Build Demo Scenes")]
    public static void Build()
    {
        if (!AssetDatabase.IsValidFolder("Assets/Scenes"))
        {
            AssetDatabase.CreateFolder("Assets", "Scenes");
        }

        BuildMainScene();
        BuildGameScene();
        EditorUtility.DisplayDialog("AI Quest Generator", "Scenes created. Open Main.unity and press Play.", "OK");
    }

    private static Canvas CreateCanvas()
    {
        var canvasObject = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        var canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        var scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        return canvas;
    }

    private static Image CreatePanel(Transform parent, string name, Vector2 anchoredPosition, Vector2 size, Color color)
    {
        var panelObject = new GameObject(name, typeof(RectTransform), typeof(Image));
        panelObject.transform.SetParent(parent, false);
        var rect = panelObject.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = anchoredPosition;
        rect.sizeDelta = size;
        var image = panelObject.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = true;
        return image;
    }

    private static TMP_Text CreateText(Transform parent, string name, string content, float size, Vector2 position, Vector2 dimensions)
    {
        var textObject = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
        textObject.transform.SetParent(parent, false);
        var text = textObject.GetComponent<TextMeshProUGUI>();
        text.text = content;
        text.fontSize = size;
        text.alignment = TextAlignmentOptions.Center;
        text.color = new Color(0.92f, 0.96f, 1f, 1f);
        text.enableAutoSizing = false;
        var rect = text.rectTransform;
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = dimensions;
        return text;
    }

    private static Button CreateButton(Transform parent, string name, string label, Vector2 position, Vector2 dimensions, Color fillColor, float fontSize = 22f)
    {
        var buttonObject = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
        buttonObject.transform.SetParent(parent, false);
        var rect = buttonObject.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = dimensions;

        var image = buttonObject.GetComponent<Image>();
        image.color = fillColor;
        image.raycastTarget = true;

        var labelText = CreateText(buttonObject.transform, "Label", label, fontSize, Vector2.zero, dimensions);
        labelText.alignment = TextAlignmentOptions.Center;
        labelText.fontStyle = FontStyles.Bold;
        labelText.color = new Color(1f, 1f, 1f, 1f);

        var button = buttonObject.GetComponent<Button>();
        button.targetGraphic = image;
        Debug.Log(name + " created: " + rect.rect.size);
        return button;
    }

    private static TMP_InputField CreateInput(Transform parent, Vector2 position)
    {
        var inputObject = new GameObject("IdeaInput", typeof(RectTransform), typeof(Image), typeof(TMP_InputField));
        inputObject.transform.SetParent(parent, false);
        var rect = inputObject.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = new Vector2(750f, 60f);

        var image = inputObject.GetComponent<Image>();
        image.color = new Color(0.094f, 0.125f, 0.188f, 1f);
        image.raycastTarget = true;

        var input = inputObject.GetComponent<TMP_InputField>();
        input.targetGraphic = image;

        var text = CreateText(inputObject.transform, "Text", string.Empty, 20f, Vector2.zero, new Vector2(rect.sizeDelta.x - 30f, rect.sizeDelta.y));
        text.alignment = TextAlignmentOptions.Left;
        text.color = Color.white;
        text.enableWordWrapping = false;

        var placeholder = CreateText(inputObject.transform, "Placeholder", "Enter your quest idea...", 20f, Vector2.zero, new Vector2(rect.sizeDelta.x - 30f, rect.sizeDelta.y));
        placeholder.alignment = TextAlignmentOptions.Left;
        placeholder.color = new Color(0.78f, 0.80f, 0.86f, 1f);
        placeholder.alpha = 0.82f;

        input.textComponent = text;
        input.placeholder = placeholder;
        input.text = string.Empty;
        input.characterLimit = 250;
        Debug.Log("PromptInput created: " + rect.rect.size);
        return input;
    }

    private static void BuildMainScene()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var camera = new GameObject("Main Camera", typeof(Camera)).GetComponent<Camera>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.035f, 0.05f, 0.09f);

        var systems = new GameObject("Systems");
        systems.AddComponent<GameManager>();
        systems.AddComponent<QuestApi>();

        var canvas = CreateCanvas();
        CreateText(canvas.transform, "Title", "AI QUEST GENERATOR", 42f, new Vector2(0f, 260f), new Vector2(1000f, 70f));
        CreateText(canvas.transform, "Sub", "Generative AI + Unity Mini Game", 22f, new Vector2(0f, 210f), new Vector2(900f, 50f));

        var input = CreateInput(canvas.transform, new Vector2(0f, 125f));
        var generate = CreateButton(canvas.transform, "Generate", "GENERATE QUEST", new Vector2(0f, 40f), new Vector2(240f, 58f), new Color(0.10f, 0.45f, 0.85f, 1f), 20f);
        Debug.Log("GenerateButton created: " + generate.GetComponent<RectTransform>().rect.size);

        var previewPanel = CreatePanel(canvas.transform, "PreviewPanel", new Vector2(0f, -210f), new Vector2(900f, 450f), new Color(0.07f, 0.10f, 0.16f, 0.95f));
        var preview = CreateText(previewPanel.transform, "Preview", "Your generated quest and level data will appear here.", 21f, new Vector2(0f, 55f), new Vector2(820f, 310f));
        preview.alignment = TextAlignmentOptions.TopLeft;
        preview.fontSizeMin = 16f;
        preview.fontSizeMax = 21f;
        preview.enableAutoSizing = true;
        preview.enableWordWrapping = true;
        preview.color = new Color(0.95f, 0.97f, 1f, 1f);

        var play = CreateButton(previewPanel.transform, "Play", "PLAY QUEST", new Vector2(0f, -175f), new Vector2(220f, 55f), new Color(0.10f, 0.65f, 0.50f, 1f), 20f);
        Debug.Log("PlayButton created: " + play.GetComponent<RectTransform>().rect.size);

        var menu = new GameObject("MainMenuUI").AddComponent<MainMenuUI>();
        menu.input = input;
        menu.preview = preview;
        menu.status = CreateText(canvas.transform, "Status", "Ready", 17f, new Vector2(0f, -490f), new Vector2(900f, 40f));
        menu.generate = generate;
        menu.play = play;
        generate.onClick.AddListener(menu.Generate);
        play.onClick.AddListener(menu.Play);

        new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
        EditorSceneManager.SaveScene(scene, "Assets/Scenes/Main.unity");
    }

    private static void BuildGameScene()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var camera = new GameObject("Main Camera", typeof(Camera)).GetComponent<Camera>();
        camera.orthographic = true;
        camera.orthographicSize = 7f;
        camera.transform.position = new Vector3(0f, 0f, -10f);
        camera.backgroundColor = new Color(0.04f, 0.12f, 0.08f);

        var canvas = CreateCanvas();
        var ui = new GameObject("GameUI").AddComponent<GameUI>();
        ui.quest = CreateText(canvas.transform, "Quest", "Loading quest...", 22f, new Vector2(0f, 290f), new Vector2(1100f, 100f));
        ui.status = CreateText(canvas.transform, "GameplayStatus", "Preparing level...", 22f, new Vector2(0f, 205f), new Vector2(1000f, 75f));
        ui.complete = CreateText(canvas.transform, "Complete", string.Empty, 38f, Vector2.zero, new Vector2(800f, 260f));
        ui.complete.gameObject.SetActive(false);
        var back = CreateButton(canvas.transform, "Back", "BACK TO MENU", new Vector2(0f, -310f), new Vector2(260f, 60f), new Color(0.10f, 0.45f, 0.85f, 1f));
        back.onClick.AddListener(ui.Back);

        new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
        EditorSceneManager.SaveScene(scene, "Assets/Scenes/Game.unity");
    }
}
#endif
