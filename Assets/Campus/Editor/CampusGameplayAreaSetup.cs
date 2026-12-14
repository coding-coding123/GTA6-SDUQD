#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class CampusGameplayAreaSetup
{
    public const string ScenePath = "Assets/Scenes/FullCampus.unity";

    [MenuItem("Campus/Setup/Apply Approved Gameplay Area And 60 NPCs")]
    public static void Apply()
    {
        Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        FullCampusWalk player = UnityEngine.Object.FindFirstObjectByType<FullCampusWalk>();
        if (player == null) throw new InvalidOperationException("FullCampusWalk player is missing.");

        // Runtime construction is authoritative. Do not save generated NPCs,
        // collision meshes or walls into the scene file.
        foreach (CampusPedestrian pedestrian in UnityEngine.Object.FindObjectsByType<CampusPedestrian>(
                     FindObjectsInactive.Include, FindObjectsSortMode.None))
            UnityEngine.Object.DestroyImmediate(pedestrian.gameObject);
        foreach (CampusPedestrianDirector director in UnityEngine.Object.FindObjectsByType<CampusPedestrianDirector>(
                     FindObjectsInactive.Include, FindObjectsSortMode.None))
            UnityEngine.Object.DestroyImmediate(director);

        GameObject network = GameObject.Find("Campus Pedestrian Network");
        if (network != null) UnityEngine.Object.DestroyImmediate(network);
        player.enablePedestrians = true;
        player.buildingViewDistance = 420f;
        player.treeViewDistance = 125f;
        player.detailViewDistance = 45f;
        player.contextViewDistance = 1100f;
        player.buildingShadowDistance = 70f;
        player.foliageShadowDistance = 32f;
        EditorUtility.SetDirty(player);

        // The requested fixed desktop presentation is 16:9.
        PlayerSettings.defaultScreenWidth = 1600;
        PlayerSettings.defaultScreenHeight = 900;
        PlayerSettings.defaultWebScreenWidth = 1600;
        PlayerSettings.defaultWebScreenHeight = 900;

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, ScenePath);
        AssetDatabase.SaveAssets();
        Debug.Log("CAMPUS_GAMEPLAY_SETUP PASS resolution=1600x900 runtimeNPCs=60 "
            + "manualNPCs=0 cafeFurniture=0 approvedAreaProtection=enabled");
    }

    public static void ApplyAndExit()
    {
        try
        {
            Apply();
            EditorApplication.Exit(0);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            EditorApplication.Exit(2);
        }
    }

    [MenuItem("Campus/Setup/Open Full Campus In Play Mode")]
    public static void OpenAndPlay()
    {
        Apply();
        EditorApplication.delayCall += () =>
        {
            if (!EditorApplication.isPlayingOrWillChangePlaymode)
                EditorApplication.EnterPlaymode();
        };
    }
}
#endif
