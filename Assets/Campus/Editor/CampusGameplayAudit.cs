#if UNITY_EDITOR
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
internal static class CampusGameplayAudit
{
    private const string ScenePath = "Assets/Scenes/FullCampus.unity";
    private const string Marker = "Library/CampusGameplayAudit.once";
    private static double enteredAt;
    private static int phase;
    private static FullCampusWalk walker;
    private static FullCampusWeather weather;
    private static Vector3 animationSample;
    private static Transform sampledHand;
    private static readonly StringBuilder report = new StringBuilder();

    static CampusGameplayAudit()
    {
        EditorApplication.playModeStateChanged -= OnPlayModeChanged;
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
    }

    public static void RunPlayModeAudit()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || File.Exists(Marker)) return;
        File.WriteAllText(Marker, "audit");
        EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        EditorApplication.delayCall += EditorApplication.EnterPlaymode;
    }

    private static void OnPlayModeChanged(PlayModeStateChange state)
    {
        if (state != PlayModeStateChange.EnteredPlayMode || !File.Exists(Marker)) return;
        enteredAt = EditorApplication.timeSinceStartup;
        phase = 0;
        report.Clear();
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
    }

    private static void Tick()
    {
        if (!EditorApplication.isPlaying) { EditorApplication.update -= Tick; return; }
        double elapsed = EditorApplication.timeSinceStartup - enteredAt;
        if (phase == 0 && elapsed >= 3.0)
        {
            walker = Object.FindAnyObjectByType<FullCampusWalk>();
            var pedestrians = Object.FindObjectsByType<CampusPedestrian>(FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);
            var animators = Object.FindObjectsByType<Animator>(FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);
            int humanAnimators = 0;
            Animator sampleAnimator = null;
            for (int i = 0; i < animators.Length; i++)
            {
                if (!animators[i].isHuman) continue;
                humanAnimators++;
                if (animators[i].transform.root.GetComponentInChildren<CampusPedestrian>() != null)
                    sampleAnimator = animators[i];
            }
            sampledHand = sampleAnimator ? sampleAnimator.GetBoneTransform(HumanBodyBones.LeftHand) : null;
            animationSample = sampledHand ? sampledHand.position : Vector3.zero;

            var colliders = Object.FindObjectsByType<MeshCollider>(FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);
            int enabledColliders = 0;
            for (int i = 0; i < colliders.Length; i++) if (colliders[i].enabled) enabledColliders++;
            weather = Object.FindAnyObjectByType<FullCampusWeather>();
            var lights = Object.FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            int campusLamps = 0;
            for (int i = 0; i < lights.Length; i++)
                if (lights[i].name.StartsWith("Campus Street Light")) campusLamps++;

            report.AppendLine("SDU Qingdao gameplay audit");
            report.AppendLine("pedestrians=" + pedestrians.Length);
            report.AppendLine("humanoidAnimators=" + humanAnimators);
            report.AppendLine("enabledMeshColliders=" + enabledColliders);
            report.AppendLine("thirdPerson=" + (walker != null && walker.IsThirdPerson));
            report.AppendLine("weatherCycle=" + (weather != null && weather.automaticCycle));
            report.AppendLine("dynamicSky=" + (RenderSettings.skybox != null
                && RenderSettings.skybox.HasProperty("_Cloudiness")));
            report.AppendLine("streetLights=" + campusLamps);
            report.AppendLine("moonLight=" + (GameObject.Find("Moon Directional Light") != null));

            if (walker != null)
            {
                var controller = walker.GetComponent<CharacterController>();
                controller.enabled = false;
                walker.transform.position = new Vector3(walker.transform.position.x, -100f,
                    walker.transform.position.z);
                controller.enabled = true;
            }
            if (weather != null) weather.timeOfDay = 23f;
            phase = 1;
        }
        else if (phase == 1 && elapsed >= 4.0)
        {
            report.AppendLine("fallRecovery=" + (walker != null && walker.transform.position.y > -15f));
            float handMotion = sampledHand ? Vector3.Distance(animationSample, sampledHand.position) : 0f;
            report.AppendLine("sampledJointMotionMetres=" + handMotion.ToString("F4"));
            report.AppendLine("jointAnimationActive=" + (handMotion > 0.005f));
            var nightLights = Object.FindObjectsByType<Light>(FindObjectsInactive.Include,
                FindObjectsSortMode.None);
            int enabledNightLamps = 0;
            for (int i = 0; i < nightLights.Length; i++)
                if (nightLights[i].enabled && nightLights[i].name.StartsWith("Campus Street Light"))
                    enabledNightLamps++;
            report.AppendLine("enabledNightStreetLights=" + enabledNightLamps);
            string output = Path.GetFullPath(Path.Combine(Application.dataPath, "../Logs/GameplayAudit.txt"));
            File.WriteAllText(output, report.ToString());
            Debug.Log(report.ToString());
            File.Delete(Marker);
            EditorApplication.update -= Tick;
            EditorApplication.ExitPlaymode();
            if (Application.isBatchMode) EditorApplication.delayCall += () => EditorApplication.Exit(0);
            phase = 2;
        }
    }
}
#endif
