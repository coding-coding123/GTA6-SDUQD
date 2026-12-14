#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

internal static class CampusEditorLauncher
{
    private const string ScenePath = "Assets/Scenes/FullCampus.unity";
    private const string AutoStartMarker = "Library/StartFullCampus.once";

    [InitializeOnLoadMethod]
    private static void Initialize()
    {
        EditorApplication.delayCall += TryAutoStart;
    }

    [MenuItem("Campus/Open Full Campus and Play")]
    public static void OpenAndPlay()
    {
        // Entering play mode reloads the editor domain. A queued startup callback
        // can therefore run again after play mode has already begun.
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            return;
        }

        if (!File.Exists(ScenePath))
        {
            Debug.LogError($"Campus scene not found: {ScenePath}");
            return;
        }

        EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        EditorApplication.EnterPlaymode();
    }

    private static void TryAutoStart()
    {
        var markerPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", AutoStartMarker));
        if (!File.Exists(markerPath)) return;
        File.Delete(markerPath);
        OpenAndPlay();
    }
}
#endif
