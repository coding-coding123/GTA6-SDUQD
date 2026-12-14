using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class CampusPopulationCleanup
{
    private const string ScenePath = "Assets/Scenes/FullCampus.unity";
    private const string CafeAssetPath = "Assets/Campus/Models/CafePair.fbx";

    [MenuItem("Campus/Cleanup/Remove All NPCs And Cafe Furniture")]
    public static void RemoveAllNpcsAndCafeFurniture()
    {
        Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        int pedestrianCount = RemovePedestrians(scene);
        int directorCount = RemoveDirectorsAndNetworks(scene);
        int furnitureCount = RemoveCafeFurniture(scene);

        FullCampusWalk player = UnityEngine.Object.FindFirstObjectByType<FullCampusWalk>();
        if (player == null)
            throw new InvalidOperationException("FullCampusPlayer is missing from the campus scene.");
        player.enablePedestrians = false;
        EditorUtility.SetDirty(player);

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, ScenePath);
        AssetDatabase.SaveAssets();

        ValidatePlayerOnlyScene(scene);
        Debug.Log($"CAMPUS_POPULATION_CLEANUP PASS pedestrians={pedestrianCount} " +
                  $"directorsOrNetworks={directorCount} cafeFurniture={furnitureCount} " +
                  "remainingPlayers=1 remainingNpcBehaviours=0 remainingCafePairs=0");
    }

    private static int RemovePedestrians(Scene scene)
    {
        var roots = new HashSet<GameObject>();
        foreach (CampusPedestrian pedestrian in UnityEngine.Object.FindObjectsByType<CampusPedestrian>(
                     FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (pedestrian.gameObject.scene == scene)
                roots.Add(pedestrian.gameObject);
        }
        foreach (GameObject root in roots) UnityEngine.Object.DestroyImmediate(root);
        return roots.Count;
    }

    private static int RemoveDirectorsAndNetworks(Scene scene)
    {
        int count = 0;
        foreach (CampusPedestrianDirector director in
                 UnityEngine.Object.FindObjectsByType<CampusPedestrianDirector>(
                     FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (director.gameObject.scene != scene) continue;
            UnityEngine.Object.DestroyImmediate(director);
            count++;
        }
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (Transform transform in root.GetComponentsInChildren<Transform>(true))
            {
                if (transform.name != "Campus Pedestrian Network") continue;
                UnityEngine.Object.DestroyImmediate(transform.gameObject);
                count++;
                break;
            }
        }
        return count;
    }

    private static int RemoveCafeFurniture(Scene scene)
    {
        var roots = new HashSet<GameObject>();
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (Transform transform in root.GetComponentsInChildren<Transform>(true))
            {
                GameObject instanceRoot = PrefabUtility.GetOutermostPrefabInstanceRoot(transform.gameObject);
                if (instanceRoot == null) continue;
                UnityEngine.Object source = PrefabUtility.GetCorrespondingObjectFromSource(instanceRoot);
                string path = AssetDatabase.GetAssetPath(source);
                if (path.Equals(CafeAssetPath, StringComparison.OrdinalIgnoreCase))
                    roots.Add(instanceRoot);
            }
        }
        foreach (GameObject root in roots) UnityEngine.Object.DestroyImmediate(root);
        return roots.Count;
    }

    private static void ValidatePlayerOnlyScene(Scene scene)
    {
        int players = 0;
        int pedestrians = 0;
        int cafePairs = 0;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            players += root.GetComponentsInChildren<FullCampusWalk>(true).Length;
            pedestrians += root.GetComponentsInChildren<CampusPedestrian>(true).Length;
            foreach (Transform transform in root.GetComponentsInChildren<Transform>(true))
            {
                GameObject instanceRoot = PrefabUtility.GetOutermostPrefabInstanceRoot(transform.gameObject);
                if (instanceRoot == null) continue;
                UnityEngine.Object source = PrefabUtility.GetCorrespondingObjectFromSource(instanceRoot);
                if (AssetDatabase.GetAssetPath(source).Equals(CafeAssetPath,
                        StringComparison.OrdinalIgnoreCase))
                    cafePairs++;
            }
        }
        if (players != 1 || pedestrians != 0 || cafePairs != 0)
            throw new InvalidOperationException(
                $"Population cleanup failed: players={players}, pedestrians={pedestrians}, cafePairs={cafePairs}");
    }
}
