#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class CreateRoguelitePrototype
{
    private const string ScenePath = "Assets/Scenes/RoguelitePrototype.unity";

    [MenuItem("AI Quest Generator/Create Roguelite Prototype Scene")]
    public static void CreateScene()
    {
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) != null &&
            !EditorUtility.DisplayDialog("Roguelite Prototype", ScenePath + " already exists. Overwrite it?", "Overwrite", "Cancel"))
        {
            return;
        }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var root = new GameObject("RoguelitePrototype");
        root.AddComponent<RogueliteBootstrap>();
        var camera = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener));
        camera.tag = "MainCamera";
        camera.transform.position = new Vector3(0, 4, -7);
        EditorSceneManager.SaveScene(scene, ScenePath);
        AssetDatabase.SaveAssets();
        EditorUtility.DisplayDialog("Roguelite Prototype", "Created " + ScenePath + ". Open it and press Play.", "OK");
    }
}
#endif
