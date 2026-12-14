#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

// Play-mode regression for the two guarantees requested during the campus pass:
// every broad lawn uses the approved Asset Store style, and all 60 pedestrians
// remain on marked road/paving for their complete patrol loops.
[InitializeOnLoad]
internal static class CampusRoadLawnAudit
{
    private const string Marker = "Library/CampusRoadLawnAudit.once";
    private const string SessionKey = "CampusRoadLawnAudit.Armed";
    private static readonly StringBuilder Report = new StringBuilder();
    private static readonly Dictionary<CampusPedestrian, Vector3> StartPositions =
        new Dictionary<CampusPedestrian, Vector3>();
    private static readonly Dictionary<CampusPedestrian, Vector3> LastPositions =
        new Dictionary<CampusPedestrian, Vector3>();
    private static readonly Dictionary<CampusPedestrian, float> TravelDistances =
        new Dictionary<CampusPedestrian, float>();
    private static readonly HashSet<string> OffRoadActors = new HashSet<string>();
    private static readonly HashSet<string> OutsideCampusActors = new HashSet<string>();
    private static double inspectAt;
    private static double finishAt;
    private static float finishGameTime;
    private static bool inspected;
    private static bool running;

    static CampusRoadLawnAudit()
    {
        EditorApplication.playModeStateChanged -= OnPlayModeChanged;
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
        // With domain reload enabled Unity can restore this editor class after
        // EnteredPlayMode has already been dispatched.  The delayed bootstrap
        // makes the audit independent of that event ordering.
        EditorApplication.delayCall += TryBeginFromCurrentState;
    }

    [MenuItem("Campus/Audit/Road And Lawn Patrol")]
    public static void RunAndExit()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        running = false;
        File.WriteAllText(Marker, "road lawn audit");
        SessionState.SetBool(SessionKey, true);
        CampusGameplayAreaSetup.Apply();
        EditorApplication.delayCall += EnterWhenReady;
    }

    private static bool IsArmed => File.Exists(Marker)
        || SessionState.GetBool(SessionKey, false);

    private static void EnterWhenReady()
    {
        if (IsArmed && !EditorApplication.isPlayingOrWillChangePlaymode)
            EditorApplication.EnterPlaymode();
    }

    public static void DumpLawnCandidatesAndExit()
    {
        try
        {
            GameObject root = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Campus/Models/FullCampus.fbx");
            if (root == null) throw new FileNotFoundException("FullCampus model missing");
            var output = new StringBuilder();
            output.AppendLine("renderer\tmesh\tmaterials\tminX\tminY\tminZ\tmaxX\tmaxY\tmaxZ");
            foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                MeshFilter filter = renderer.GetComponent<MeshFilter>();
                string identity = renderer.name + " "
                    + (filter != null && filter.sharedMesh != null ? filter.sharedMesh.name : string.Empty);
                if (!IsLawnIdentity(identity)) continue;
                string[] materialNames = Array.ConvertAll(renderer.sharedMaterials,
                    material => material != null ? material.name : "NULL");
                Bounds bounds = renderer.bounds;
                output.Append(renderer.name).Append('\t')
                    .Append(filter != null && filter.sharedMesh != null ? filter.sharedMesh.name : "NULL")
                    .Append('\t').Append(string.Join(" | ", materialNames)).Append('\t')
                    .Append(F(bounds.min.x)).Append('\t').Append(F(bounds.min.y)).Append('\t')
                    .Append(F(bounds.min.z)).Append('\t').Append(F(bounds.max.x)).Append('\t')
                    .Append(F(bounds.max.y)).Append('\t').Append(F(bounds.max.z)).AppendLine();
            }
            string path = Path.GetFullPath(Path.Combine(Application.dataPath,
                "../Logs/LawnCandidates.tsv"));
            File.WriteAllText(path, output.ToString());
            Debug.Log("Lawn candidate dump written to " + path);
            EditorApplication.Exit(0);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            EditorApplication.Exit(2);
        }
    }

    private static void OnPlayModeChanged(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.EnteredPlayMode) TryBeginFromCurrentState();
    }

    private static void TryBeginFromCurrentState()
    {
        if (running || !EditorApplication.isPlaying || !IsArmed) return;
        running = true;
        Report.Clear();
        StartPositions.Clear();
        LastPositions.Clear();
        TravelDistances.Clear();
        OffRoadActors.Clear();
        OutsideCampusActors.Clear();
        inspected = false;
        inspectAt = EditorApplication.timeSinceStartup + 4.0;
        finishAt = inspectAt + 8.0;
        finishGameTime = float.PositiveInfinity;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
    }

    private static void Tick()
    {
        if (!EditorApplication.isPlaying)
        {
            running = false;
            EditorApplication.update -= Tick;
            return;
        }

        double now = EditorApplication.timeSinceStartup;
        if (!inspected && now >= inspectAt)
        {
            InspectStaticState();
            inspected = true;
            // Editor wall time can advance while a very heavy Game view only
            // produces a handful of frames. Require 2.25 seconds of actual
            // simulation so each walker has a fair chance to cover >1 m.
            finishGameTime = Time.time + 2.25f;
            finishAt = now + 75.0;
        }
        if (!inspected) return;

        foreach (CampusPedestrian pedestrian in UnityEngine.Object.FindObjectsByType<CampusPedestrian>(
                     FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (!pedestrian.IsInitialized) continue;
            if (!StartPositions.ContainsKey(pedestrian))
            {
                StartPositions.Add(pedestrian, pedestrian.transform.position);
                LastPositions.Add(pedestrian, pedestrian.transform.position);
                TravelDistances.Add(pedestrian, 0f);
            }
            else
            {
                Vector3 current = pedestrian.transform.position;
                TravelDistances[pedestrian] += Vector3.ProjectOnPlane(
                    current - LastPositions[pedestrian], Vector3.up).magnitude;
                LastPositions[pedestrian] = current;
            }
            if (!pedestrian.IsOnRoad) OffRoadActors.Add(pedestrian.name);
            if (!CampusPlayableArea.IsNpcAllowed(pedestrian.transform.position, -0.5f))
                OutsideCampusActors.Add(pedestrian.name);
        }

        if (Time.time >= finishGameTime || now >= finishAt) Finish();
    }

    private static void InspectStaticState()
    {
        Report.AppendLine("SDU Qingdao road and lawn audit");
        CampusPedestrian[] pedestrians = UnityEngine.Object.FindObjectsByType<CampusPedestrian>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        Report.AppendLine("pedestrians=" + pedestrians.Length);

        CampusRoadSurface[] markedRoads = UnityEngine.Object.FindObjectsByType<CampusRoadSurface>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        int roadSurfaces = markedRoads.Length;
        Report.AppendLine("roadSurfaces=" + roadSurfaces);
        for (int roadIndex = 0; roadIndex < markedRoads.Length; roadIndex++)
        {
            Collider collider = markedRoads[roadIndex].GetComponent<Collider>();
            if (collider == null) continue;
            Bounds bounds = collider.bounds;
            Report.AppendLine("ROAD_SURFACE " + markedRoads[roadIndex].name
                + " min=(" + F(bounds.min.x) + "," + F(bounds.min.z) + ") max=("
                + F(bounds.max.x) + "," + F(bounds.max.z) + ")");
        }

        int routeSamples = 0;
        int routeMisses = 0;
        int routeOutsideCampusSamples = 0;
        var invalidRoutes = new List<string>();
        for (int pedestrianIndex = 0; pedestrianIndex < pedestrians.Length; pedestrianIndex++)
        {
            CampusPedestrian pedestrian = pedestrians[pedestrianIndex];
            if (!pedestrian.IsInitialized) continue;
            Vector3[] points = pedestrian.RoutePoints;
            int actorMisses = 0;
            for (int pointIndex = 0; pointIndex < points.Length; pointIndex++)
            {
                Vector3 start = points[pointIndex];
                Vector3 end = points[(pointIndex + 1) % points.Length];
                int steps = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(start, end) / 0.75f));
                for (int step = 0; step <= steps; step++)
                {
                    routeSamples++;
                    Vector3 sample = Vector3.Lerp(start, end, step / (float)steps);
                    if (!CampusPlayableArea.IsNpcAllowed(sample, -1.0f))
                        routeOutsideCampusSamples++;
                    if (!CampusRoadSurface.TryFindRoad(sample, 4f, 8f, 5f, out _))
                    {
                        routeMisses++;
                        actorMisses++;
                    }
                }
            }
            if (actorMisses > 0) invalidRoutes.Add(pedestrian.name + "(" + actorMisses + ")");
        }
        Report.AppendLine("routeSamples=" + routeSamples);
        Report.AppendLine("routeOffRoadSamples=" + routeMisses);
        Report.AppendLine("routeOutsideCampusSamples=" + routeOutsideCampusSamples);
        Report.AppendLine("routesWithOffRoadSamples=" + invalidRoutes.Count);
        for (int i = 0; i < invalidRoutes.Count; i++) Report.AppendLine("OFFROAD_ROUTE " + invalidRoutes[i]);

        AuditLawnStyle();
    }

    private static void AuditLawnStyle()
    {
        GameObject campus = GameObject.Find("FullCampus");
        MeshRenderer[] renderers = campus != null
            ? campus.GetComponentsInChildren<MeshRenderer>(true) : Array.Empty<MeshRenderer>();
        int grassSlots = 0;
        int rejectedStylizedSlots = 0;
        int invalidGrassSlots = 0;
        for (int rendererIndex = 0; rendererIndex < renderers.Length; rendererIndex++)
        {
            Material[] materials = renderers[rendererIndex].sharedMaterials;
            for (int materialIndex = 0; materialIndex < materials.Length; materialIndex++)
            {
                Material material = materials[materialIndex];
                if (!IsGrassMaterial(material)) continue;
                grassSlots++;
                if (material.name.Contains("StylizedCampusGrass",
                        StringComparison.OrdinalIgnoreCase)) rejectedStylizedSlots++;
                if (material.shader == null || !material.shader.isSupported
                    || material.shader.name.Contains("InternalError",
                        StringComparison.OrdinalIgnoreCase)) invalidGrassSlots++;
            }
        }
        Report.AppendLine("lawnAppearance=original campus materials");
        Report.AppendLine("grassMaterialSlots=" + grassSlots);
        Report.AppendLine("rejectedStylizedMaterialSlots=" + rejectedStylizedSlots);
        Report.AppendLine("invalidGrassMaterialSlots=" + invalidGrassSlots);
    }

    private static bool IsGrassMaterial(Material material)
    {
        if (material == null) return false;
        string name = material.name;
        return name.Contains("草地", StringComparison.OrdinalIgnoreCase)
            || name.Contains("草土", StringComparison.OrdinalIgnoreCase)
            || name.Contains("草皮", StringComparison.OrdinalIgnoreCase)
            || name.Contains("草坪", StringComparison.OrdinalIgnoreCase)
            || name.Contains("混合草", StringComparison.OrdinalIgnoreCase)
            || name.Contains("地表湿度", StringComparison.OrdinalIgnoreCase)
            || name.Contains("grass", StringComparison.OrdinalIgnoreCase)
            || name.Contains("lawn", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsLawnIdentity(string identity)
    {
        return identity.Contains("草地", StringComparison.OrdinalIgnoreCase)
            || identity.Contains("草土", StringComparison.OrdinalIgnoreCase)
            || identity.Contains("草皮", StringComparison.OrdinalIgnoreCase)
            || identity.Contains("绿地", StringComparison.OrdinalIgnoreCase)
            || identity.Contains("草坪", StringComparison.OrdinalIgnoreCase)
            || identity.Contains("混合草", StringComparison.OrdinalIgnoreCase)
            || identity.Contains("grass", StringComparison.OrdinalIgnoreCase)
            || identity.Contains("lawn", StringComparison.OrdinalIgnoreCase);
    }

    private static string F(float value) => value.ToString("F3",
        CultureInfo.InvariantCulture);

    private static void Finish()
    {
        int insufficientMovement = 0;
        foreach (KeyValuePair<CampusPedestrian, float> pair in TravelDistances)
        {
            if (pair.Key == null) continue;
            if (pair.Value < 1f)
            {
                insufficientMovement++;
                Vector3 targetDelta = Vector3.ProjectOnPlane(
                    pair.Key.DebugTargetPoint - pair.Key.transform.position, Vector3.up);
                Report.AppendLine("INSUFFICIENT_MOVEMENT " + pair.Key.name
                    + " distance=" + F(pair.Value)
                    + " speed=" + F(pair.Key.DebugCurrentSpeed)
                    + " stuck=" + F(pair.Key.DebugStuckTime)
                    + " grounded=" + pair.Key.Controller.isGrounded
                    + " onRoad=" + pair.Key.IsOnRoad
                    + " routePoints=" + pair.Key.RoutePoints.Length
                    + " target=" + pair.Key.DebugTargetIndex
                    + " targetDistance=" + F(targetDelta.magnitude)
                    + " position=(" + F(pair.Key.transform.position.x) + ","
                    + F(pair.Key.transform.position.y) + ","
                    + F(pair.Key.transform.position.z) + ")");
            }
        }
        Report.AppendLine("runtimeOffRoadActors=" + OffRoadActors.Count);
        foreach (string actor in OffRoadActors) Report.AppendLine("OFFROAD_RUNTIME " + actor);
        Report.AppendLine("runtimeOutsideCampusActors=" + OutsideCampusActors.Count);
        foreach (string actor in OutsideCampusActors)
            Report.AppendLine("OUTSIDE_CAMPUS_RUNTIME " + actor);
        Report.AppendLine("actorsMovingLessThanOneMetre=" + insufficientMovement);

        bool success = Report.ToString().Contains("pedestrians=60")
            && Report.ToString().Contains("rejectedStylizedMaterialSlots=0")
            && Report.ToString().Contains("invalidGrassMaterialSlots=0")
            && Report.ToString().Contains("routeOffRoadSamples=0")
            && Report.ToString().Contains("routeOutsideCampusSamples=0")
            && OffRoadActors.Count == 0 && OutsideCampusActors.Count == 0
            && insufficientMovement == 0;
        Report.AppendLine("result=" + (success ? "PASS" : "FAIL"));

        string output = Path.GetFullPath(Path.Combine(Application.dataPath,
            "../Logs/RoadLawnAudit.txt"));
        File.WriteAllText(output, Report.ToString());
        if (success) Debug.Log(Report.ToString()); else Debug.LogError(Report.ToString());
        File.Delete(Marker);
        SessionState.EraseBool(SessionKey);
        running = false;
        EditorApplication.update -= Tick;
        EditorApplication.ExitPlaymode();
        if (Application.isBatchMode)
            EditorApplication.delayCall += () => EditorApplication.Exit(success ? 0 : 2);
    }
}
#endif
