using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
internal static class ProloguePlayEntry
{
    private const string ArtScene = "Assets/BronzeGate/Detailed/BronzeGate_UnityFinal_Art.unity";
    private const string PlayableScene = "Assets/_Project/Scenes/Prologue_Cave.unity";
    private const string OverrideKey = "Sanxingdui.ArtPreviewPlayOverride";

    static ProloguePlayEntry()
    {
        EditorSceneManager.activeSceneChangedInEditMode += (_, scene) => SetPlayEntry(scene);
        EditorApplication.playModeStateChanged += state =>
        {
            if (state == PlayModeStateChange.EnteredEditMode)
                SetPlayEntry(SceneManager.GetActiveScene());
        };
        EditorApplication.delayCall += RestorePlayableScene;
    }

    [MenuItem("Tools/Sanxingdui/Open Playable Prologue")]
    private static void OpenPlayablePrologue()
    {
        if (!EditorApplication.isPlayingOrWillChangePlaymode &&
            EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            EditorSceneManager.OpenScene(PlayableScene);
    }

    private static void RestorePlayableScene()
    {
        var scene = SceneManager.GetActiveScene();
        SetPlayEntry(scene);
        const string checkedKey = "Sanxingdui.CheckedInitialScene";
        if (EditorApplication.isPlayingOrWillChangePlaymode || SessionState.GetBool(checkedKey, false))
            return;

        SessionState.SetBool(checkedKey, true);
        if (scene.path == ArtScene && !scene.isDirty && SceneManager.sceneCount == 1)
            EditorSceneManager.OpenScene(PlayableScene);
    }

    private static void SetPlayEntry(Scene scene)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            return;

        if (scene.path == ArtScene && !EditorSceneManager.playModeStartScene)
        {
            var playable = AssetDatabase.LoadAssetAtPath<SceneAsset>(PlayableScene);
            EditorSceneManager.playModeStartScene = playable;
            SessionState.SetBool(OverrideKey, playable != null);
        }
        else if (scene.path != ArtScene && SessionState.GetBool(OverrideKey, false) &&
                 AssetDatabase.GetAssetPath(EditorSceneManager.playModeStartScene) == PlayableScene)
        {
            EditorSceneManager.playModeStartScene = null;
            SessionState.EraseBool(OverrideKey);
        }
    }
}


