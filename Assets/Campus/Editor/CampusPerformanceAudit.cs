#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

[InitializeOnLoad]
internal static class CampusPerformanceAudit
{
    private const string Marker = "Library/CampusPerformanceAudit.once";
    private const string ReportPath = "Logs/PerformanceAudit.txt";
    private static readonly List<float> Samples = new List<float>(1200);
    private static readonly List<string> Failures = new List<string>();
    private static readonly List<string> RuntimeErrors = new List<string>();
    private static readonly StringBuilder Report = new StringBuilder();

    private static int phase;
    private static int lastFrame;
    private static double phaseEndsAt;
    private static CampusVehicleController roadVehicle;
    private static CampusVehicleInteraction interaction;

    static CampusPerformanceAudit()
    {
        EditorApplication.playModeStateChanged -= OnPlayModeChanged;
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
        Application.logMessageReceived -= OnLog;
        Application.logMessageReceived += OnLog;
    }

    [MenuItem("Campus/Audit/11 - Performance Static And High-Speed Drive")]
    public static void Run()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || File.Exists(Marker)) return;
        Directory.CreateDirectory("Logs");
        File.WriteAllText(Marker, "performance audit");
        Samples.Clear();
        Failures.Clear();
        RuntimeErrors.Clear();
        Report.Clear();
        CampusGameplayAreaSetup.Apply();
        EditorApplication.delayCall += EditorApplication.EnterPlaymode;
    }

    private static void OnPlayModeChanged(PlayModeStateChange state)
    {
        if (!File.Exists(Marker)) return;
        if (state == PlayModeStateChange.EnteredPlayMode)
        {
            phase = 0;
            lastFrame = -1;
            phaseEndsAt = EditorApplication.timeSinceStartup + 5.0;
            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
        }
        else if (state == PlayModeStateChange.EnteredEditMode)
        {
            EditorApplication.update -= Tick;
            if (File.Exists(Marker)) File.Delete(Marker);
        }
    }

    private static void OnLog(string message, string stackTrace, LogType type)
    {
        if (!File.Exists(Marker)) return;
        if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
        if (message.StartsWith("SDU Qingdao performance audit")) return;
        RuntimeErrors.Add(message + "\n" + stackTrace);
    }

    private static void Tick()
    {
        if (!EditorApplication.isPlaying)
        {
            EditorApplication.update -= Tick;
            return;
        }

        try
        {
            if (phase == 0 && EditorApplication.timeSinceStartup >= phaseEndsAt)
            {
                Samples.Clear();
                Report.AppendLine("STATIC PLAYER SCENE");
                AppendRuntimeCounts();
                phase = 1;
                phaseEndsAt = EditorApplication.timeSinceStartup + 8.0;
                return;
            }

            if (phase == 1)
            {
                CaptureFrame();
                if (EditorApplication.timeSinceStartup >= phaseEndsAt)
                {
                    AppendFrameResult("static", 33.4f, 50f);
                    BeginHighSpeedDrive();
                }
                return;
            }

            if (phase == 2 && EditorApplication.timeSinceStartup >= phaseEndsAt)
            {
                Samples.Clear();
                Report.AppendLine();
                Report.AppendLine("HIGH-SPEED VEHICLE SCENE");
                AppendRuntimeCounts();
                phase = 3;
                phaseEndsAt = EditorApplication.timeSinceStartup + 8.0;
                return;
            }

            if (phase == 3)
            {
                CaptureFrame();
                if (EditorApplication.timeSinceStartup >= phaseEndsAt)
                {
                    AppendFrameResult("high-speed drive", 40f, 55f);
                    Finish();
                }
            }
        }
        catch (Exception exception)
        {
            Failures.Add("audit exception=" + exception);
            Finish();
        }
    }

    private static void CaptureFrame()
    {
        if (Time.frameCount == lastFrame) return;
        lastFrame = Time.frameCount;
        float milliseconds = Time.unscaledDeltaTime * 1000f;
        if (milliseconds > 0.01f && milliseconds < 1000f) Samples.Add(milliseconds);
    }

    private static void BeginHighSpeedDrive()
    {
        CampusVehicleDirector director = UnityEngine.Object.FindAnyObjectByType<CampusVehicleDirector>();
        FullCampusWalk player = UnityEngine.Object.FindAnyObjectByType<FullCampusWalk>();
        interaction = player != null ? player.GetComponent<CampusVehicleInteraction>() : null;
        roadVehicle = director?.Vehicles.FirstOrDefault(value => value != null
            && value.DisplayName == "Free Pickup") ?? director?.Vehicles.FirstOrDefault();
        if (roadVehicle == null || interaction == null)
        {
            Failures.Add("vehicle or player interaction missing for high-speed test");
            Finish();
            return;
        }

        if (!CampusRoadSurface.TryFindNearestRoad(new Vector3(175f, 0f, -170f),
                45f, out RaycastHit road))
        {
            Failures.Add("no open west-gate road found for high-speed test");
            Finish();
            return;
        }

        Rigidbody body = roadVehicle.Body;
        body.isKinematic = true;
        body.position = road.point + Vector3.up * 0.62f;
        body.rotation = Quaternion.Euler(0f, -90f, 0f);
        body.linearVelocity = Vector3.zero;
        body.angularVelocity = Vector3.zero;
        Physics.SyncTransforms();
        if (!interaction.TryEnterVehicle(roadVehicle))
        {
            Failures.Add("player could not enter the high-speed test vehicle");
            Finish();
            return;
        }
        roadVehicle.BeginSimulatedInput(1f, 0.035f, false);
        body.linearVelocity = roadVehicle.transform.forward * 18f;
        phase = 2;
        phaseEndsAt = EditorApplication.timeSinceStartup + 2.0;
    }

    private static void AppendFrameResult(string label, float averageLimit, float p95Limit)
    {
        if (Samples.Count == 0)
        {
            Failures.Add(label + " captured no frames");
            return;
        }
        float[] sorted = Samples.OrderBy(value => value).ToArray();
        float average = Samples.Average();
        float p95 = sorted[Mathf.Clamp(Mathf.CeilToInt(sorted.Length * 0.95f) - 1, 0, sorted.Length - 1)];
        float maximum = sorted[sorted.Length - 1];
        Report.AppendLine($"frames={Samples.Count} avgMs={average:F2} p95Ms={p95:F2} maxMs={maximum:F2} "
            + $"avgFps={(1000f / average):F1}");
        if (Samples.Count < 60) Failures.Add(label + " captured too few frames: " + Samples.Count);
        if (average > averageLimit) Failures.Add($"{label} average frame time {average:F2} ms > {averageLimit:F1} ms");
        if (p95 > p95Limit) Failures.Add($"{label} p95 frame time {p95:F2} ms > {p95Limit:F1} ms");
        if (maximum > 150f) Failures.Add($"{label} maximum frame time {maximum:F2} ms > 150 ms");
    }

    private static void AppendRuntimeCounts()
    {
        Renderer[] renderers = UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Include,
            FindObjectsSortMode.None);
        int activeRenderers = renderers.Count(value => IsSceneObject(value)
            && value.enabled && value.gameObject.activeInHierarchy);
        int activeSkinned = renderers.Count(value => value is SkinnedMeshRenderer
            && IsSceneObject(value) && value.enabled && value.gameObject.activeInHierarchy);
        Animator[] animators = UnityEngine.Object.FindObjectsByType<Animator>(FindObjectsInactive.Include,
            FindObjectsSortMode.None);
        int activeAnimators = animators.Count(value => IsSceneObject(value)
            && value.enabled && value.gameObject.activeInHierarchy);
        Collider[] colliders = UnityEngine.Object.FindObjectsByType<Collider>(FindObjectsInactive.Include,
            FindObjectsSortMode.None);
        int activeColliders = colliders.Count(value => IsSceneObject(value)
            && value.enabled && value.gameObject.activeInHierarchy);
        int dynamicBodies = UnityEngine.Object.FindObjectsByType<Rigidbody>(FindObjectsInactive.Include,
            FindObjectsSortMode.None).Count(value => IsSceneObject(value)
                && !value.isKinematic && value.gameObject.activeInHierarchy);
        Camera camera = Camera.main;
        Report.AppendLine($"quality={QualitySettings.names[QualitySettings.GetQualityLevel()]} "
            + $"shadowDistance={QualitySettings.shadowDistance:F0} cascades={QualitySettings.shadowCascades} "
            + $"farClip={(camera != null ? camera.farClipPlane : 0f):F0} mipStreaming={QualitySettings.streamingMipmapsActive}");
        Report.AppendLine($"renderers={renderers.Length} activeRenderers={activeRenderers} "
            + $"activeSkinned={activeSkinned} activeAnimators={activeAnimators} "
            + $"activeColliders={activeColliders} dynamicBodies={dynamicBodies}");
        Transform fleet = GameObject.Find("Campus Approved Vehicles")?.transform;
        Transform population = GameObject.Find("Campus Pedestrian Network")?.transform;
        Transform campus = GameObject.Find("FullCampus")?.transform;
        Report.AppendLine($"activeColliderBreakdown fleet={CountActiveChildren(colliders, fleet)} "
            + $"population={CountActiveChildren(colliders, population)} "
            + $"campus={CountActiveChildren(colliders, campus)}");
    }

    private static int CountActiveChildren(Collider[] colliders, Transform root)
    {
        if (root == null) return 0;
        return colliders.Count(value => value.enabled && value.gameObject.activeInHierarchy
            && value.transform.IsChildOf(root));
    }

    private static bool IsSceneObject(Component component)
    {
        return component != null && component.gameObject.scene.IsValid()
            && component.gameObject.scene.isLoaded;
    }

    private static void Finish()
    {
        EditorApplication.update -= Tick;
        if (roadVehicle != null) roadVehicle.EndSimulatedInput(true);
        if (interaction != null && interaction.IsDriving) interaction.ExitCurrentVehicle();
        if (RuntimeErrors.Count > 0) Failures.Add("runtime errors=" + RuntimeErrors.Count);
        Report.Insert(0, "SDU QINGDAO PERFORMANCE AUDIT\n");
        Report.AppendLine();
        Report.AppendLine(Failures.Count == 0 ? "RESULT: PASS" : "RESULT: FAIL");
        foreach (string failure in Failures) Report.AppendLine("FAIL: " + failure);
        foreach (string error in RuntimeErrors) Report.AppendLine("RUNTIME ERROR: " + error);
        Directory.CreateDirectory("Logs");
        File.WriteAllText(ReportPath, Report.ToString());
        Debug.Log(Failures.Count == 0
            ? "SDU Qingdao performance audit PASS"
            : "SDU Qingdao performance audit FAIL: " + string.Join(" | ", Failures));
        if (File.Exists(Marker)) File.Delete(Marker);
        EditorApplication.ExitPlaymode();
    }
}
#endif
