#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

[InitializeOnLoad]
public static class CampusRuntimeIntegrationAudit
{
    private const string Marker = "Library/CampusRuntimeIntegrationAudit.once";
    private static readonly List<string> Failures = new List<string>();
    private static readonly List<string> RuntimeErrors = new List<string>();
    private static readonly Dictionary<Animator, Vector3> JointSamples = new Dictionary<Animator, Vector3>();
    private static readonly Dictionary<Animator, float> JointMaximumMotion = new Dictionary<Animator, float>();
    private static readonly StringBuilder Report = new StringBuilder();
    private static double enteredAt;
    private static int phase;

    static CampusRuntimeIntegrationAudit()
    {
        EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
        EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        Application.logMessageReceived -= OnLog;
        Application.logMessageReceived += OnLog;
    }

    [MenuItem("Campus/Audit/Runtime Integration")]
    public static void RunAndExit()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        try
        {
            Failures.Clear();
            RuntimeErrors.Clear();
            JointSamples.Clear();
            JointMaximumMotion.Clear();
            Report.Clear();
            if (File.Exists(Marker)) File.Delete(Marker);
            CampusGameplayAreaSetup.Apply();
            File.WriteAllText(Marker, "runtime integration audit");
            EditorApplication.delayCall += EditorApplication.EnterPlaymode;
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            if (File.Exists(Marker)) File.Delete(Marker);
            EditorApplication.Exit(2);
        }
    }

    private static void OnPlayModeStateChanged(PlayModeStateChange state)
    {
        if (state != PlayModeStateChange.EnteredPlayMode || !File.Exists(Marker)) return;
        enteredAt = EditorApplication.timeSinceStartup;
        phase = 0;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
    }

    private static void OnLog(string condition, string stackTrace, LogType type)
    {
        if (!File.Exists(Marker)) return;
        if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
        if (condition.StartsWith("SDU Qingdao runtime integration audit")) return;
        RuntimeErrors.Add(condition + "\n" + stackTrace);
    }

    private static void Tick()
    {
        if (!EditorApplication.isPlaying)
        {
            EditorApplication.update -= Tick;
            return;
        }

        double elapsed = EditorApplication.timeSinceStartup - enteredAt;
        if (phase == 0 && elapsed >= 8.0)
        {
            InspectRuntime();
            phase = 1;
        }
        // Sample several deliberately non-integral clip intervals. A single
        // frame pair can catch an NPC slowing for a corner and under-report a
        // perfectly active gait, while a genuinely frozen graph remains zero
        // across every phase.
        else if (phase == 1 && elapsed >= 8.43)
        {
            AccumulateJointMotion();
            phase = 2;
        }
        else if (phase == 2 && elapsed >= 8.86)
        {
            AccumulateJointMotion();
            phase = 3;
        }
        else if (phase == 3 && elapsed >= 9.29)
        {
            AccumulateJointMotion();
            InspectJointMotion();
            Finish();
            phase = 4;
        }
    }

    private static void InspectRuntime()
    {
        FullCampusWalk[] players = UnityEngine.Object.FindObjectsByType<FullCampusWalk>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        Check(players.Length == 1, "exactly one player", "players=" + players.Length);

        CampusPlayableArea area = UnityEngine.Object.FindFirstObjectByType<CampusPlayableArea>();
        Check(area != null, "playable area exists", "CampusPlayableArea missing");
        if (area != null)
        {
            Check(area.BoundaryWallCount == 12, "12 invisible boundary walls",
                "boundaryWalls=" + area.BoundaryWallCount);
            Check(area.SafetyVertexCount >= 5400, "continuous safety mesh vertices",
                "safetyVertices=" + area.SafetyVertexCount);
            Check(area.SafetyTriangleCount >= 10300, "continuous safety mesh triangles",
                "safetyTriangles=" + area.SafetyTriangleCount);
        }

        CampusPedestrianDirector director = UnityEngine.Object.FindFirstObjectByType<CampusPedestrianDirector>();
        Check(director != null, "NPC director exists", "CampusPedestrianDirector missing");
        CampusPedestrian[] pedestrians = UnityEngine.Object.FindObjectsByType<CampusPedestrian>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        Check(pedestrians.Length == 60, "60 runtime NPCs", "pedestrians=" + pedestrians.Length);

        int[] groupCounts = new int[CampusPedestrianDirector.AppearanceCount];
        int[] visibleCounts = new int[CampusPedestrianDirector.AppearanceCount];
        int runners = 0;
        float minimumHeight = float.PositiveInfinity;
        float maximumHeight = float.NegativeInfinity;
        int invalidHumanoids = 0;
        int invalidMaterials = 0;
        int uninitialized = 0;
        for (int i = 0; i < pedestrians.Length; i++)
        {
            CampusPedestrian pedestrian = pedestrians[i];
            groupCounts[pedestrian.AppearanceGroup]++;
            if (pedestrian.VisualIsVisible) visibleCounts[pedestrian.AppearanceGroup]++;
            if (pedestrian.IsRunning) runners++;
            if (!pedestrian.IsInitialized) uninitialized++;
            if (!CampusPlayableArea.IsNpcRouteAllowed(pedestrian.RoutePoints))
                Failures.Add("NPC route outside campus interior: " + pedestrian.name);

            Animator animator = pedestrian.GetComponentInChildren<Animator>(true);
            if (animator == null || animator.avatar == null || !animator.avatar.isHuman
                || !animator.avatar.isValid) invalidHumanoids++;
            Renderer[] renderers = pedestrian.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length > 0)
            {
                Bounds bounds = renderers[0].bounds;
                for (int rendererIndex = 1; rendererIndex < renderers.Length; rendererIndex++)
                    bounds.Encapsulate(renderers[rendererIndex].bounds);
                minimumHeight = Mathf.Min(minimumHeight, bounds.size.y);
                maximumHeight = Mathf.Max(maximumHeight, bounds.size.y);
            }
            for (int rendererIndex = 0; rendererIndex < renderers.Length; rendererIndex++)
            foreach (Material material in renderers[rendererIndex].sharedMaterials)
                if (material == null || material.shader == null
                    || material.shader.name.Contains("InternalError")) invalidMaterials++;

            if (pedestrian.VisualIsVisible && animator != null && animator.isHuman)
            {
                // This audit samples the nearby distance band, including NPCs
                // just behind the Game camera. Gameplay correctly culls those
                // transforms, but the audit must explicitly animate its six
                // selected subjects before judging their articulated gait.
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                Transform hand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
                if (hand != null) JointSamples[animator] = pedestrian.transform.InverseTransformPoint(hand.position);
            }
        }

        bool fivePerGroup = true;
        for (int group = 0; group < groupCounts.Length; group++)
        {
            fivePerGroup &= groupCounts[group] == 5;
        }
        Check(fivePerGroup, "12 appearances with five NPCs each", "groupCounts=" + string.Join(",", groupCounts));
        Check(runners == 20, "twenty runners and forty walkers", "runners=" + runners);
        Check(uninitialized == 0, "all NPCs initialized", "uninitialized=" + uninitialized);
        Check(invalidHumanoids == 0, "all NPCs have valid Humanoid avatars", "invalidHumanoids=" + invalidHumanoids);
        Check(invalidMaterials == 0, "NPC materials use valid shaders", "invalidMaterials=" + invalidMaterials);
        Check(minimumHeight > 1.35f && maximumHeight < 1.95f, "NPC rendered scale remains human-sized",
            "animatedHeightRange=" + F(minimumHeight) + ".." + F(maximumHeight));

        AuditRoutes();
        AuditBoundaries();
        if (area != null) AuditContinuousGround(area);

        int cafeObjects = 0;
        foreach (Transform transform in UnityEngine.Object.FindObjectsByType<Transform>(
                     FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (transform.name.Contains("CafePair", StringComparison.OrdinalIgnoreCase)) cafeObjects++;
        Check(cafeObjects == 0, "cafe table and chairs remain removed", "CafePair objects=" + cafeObjects);

        Report.AppendLine("npcAnimatedHeightRange=" + F(minimumHeight) + ".." + F(maximumHeight));
        Report.AppendLine("sampledVisibleHumanoids=" + JointSamples.Count);
    }

    private static void AuditRoutes()
    {
        CampusPedestrianDirector.RouteSpec[] routes = CampusPedestrianDirector.BuildRouteSpecs();
        int invalid = 0;
        int running = 0;
        for (int i = 0; i < routes.Length; i++)
        {
            if (!CampusPlayableArea.IsNpcRouteAllowed(routes[i].points)) invalid++;
            if (routes[i].running) running++;
        }
        Check(routes.Length == 60 && invalid == 0, "all 60 authored routes stay inside the campus gates",
            "routes=" + routes.Length + " invalid=" + invalid);
        Check(running == 20, "route plan contains twenty running loops", "runningRoutes=" + running);
        AuditRouteBuildingClearance(routes);
    }

    private readonly struct Footprint
    {
        public readonly float minX, maxX, minZ, maxZ;
        public Footprint(float x0, float x1, float z0, float z1)
        {
            minX = x0 - 1.2f; maxX = x1 + 1.2f;
            minZ = z0 - 1.2f; maxZ = z1 + 1.2f;
        }
        public bool Contains(Vector3 point) => point.x > minX && point.x < maxX
            && point.z > minZ && point.z < maxZ;
    }

    private static void AuditRouteBuildingClearance(CampusPedestrianDirector.RouteSpec[] routes)
    {
        // Major occupied footprints exported from campus-map-geometry-audit.tsv.
        // The ceremonial west gate is intentionally excluded because its road
        // passes through the open arch. Sports geometry is also excluded where
        // the gym's broad bounds overlap the authored blue running track.
        Footprint[] buildings =
        {
            new Footprint(-216.8f,-58.0f,-113.2f,-17.2f),
            new Footprint(-536.1f,-331.0f,-152.6f,-107.4f),
            new Footprint(-535.1f,-332.1f,-16.7f,29.1f),
            new Footprint(-447.7f,-323.7f,56.8f,105.7f),
            new Footprint(-309.5f,-184.4f,62.3f,101.7f),
            new Footprint(-167.6f,-115.6f,64.6f,187.4f),
            new Footprint(-533.6f,-482.9f,67.4f,188.1f),
            new Footprint(-446.8f,-322.7f,152.6f,203.4f),
            new Footprint(-306.1f,-182.0f,155.7f,204.6f),
            new Footprint(-33.6f,91.2f,59.2f,187.8f),
            new Footprint(-306.4f,-181.0f,248.1f,304.0f),
            new Footprint(-446.6f,-320.8f,250.5f,305.5f),
            new Footprint(-169.0f,-111.3f,251.8f,394.3f),
            new Footprint(-28.7f,88.0f,252.8f,392.6f),
            new Footprint(-529.6f,-466.4f,254.8f,398.3f),
            new Footprint(-445.9f,-321.5f,343.9f,402.0f),
            new Footprint(-305.3f,-183.6f,352.8f,395.2f),
            new Footprint(-127.6f,-9.6f,471.0f,573.0f)
        };
        var intersectingRoutes = new List<string>();
        for (int routeIndex = 0; routeIndex < routes.Length; routeIndex++)
        {
            Vector3[] points = routes[routeIndex].points;
            bool routeIntersects = false;
            for (int pointIndex = 0; pointIndex < points.Length && !routeIntersects; pointIndex++)
            {
                Vector3 start = points[pointIndex];
                Vector3 end = points[(pointIndex + 1) % points.Length];
                int samples = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(start, end)));
                for (int sample = 0; sample <= samples && !routeIntersects; sample++)
                {
                    Vector3 point = Vector3.Lerp(start, end, sample / (float)samples);
                    for (int building = 0; building < buildings.Length; building++)
                        if (buildings[building].Contains(point)) { routeIntersects = true; break; }
                }
            }
            if (routeIntersects) intersectingRoutes.Add(routes[routeIndex].name);
        }
        Check(intersectingRoutes.Count == 0, "NPC routes clear all major occupied building footprints",
            "routes intersecting buildings=" + intersectingRoutes.Count + " ["
                + string.Join(", ", intersectingRoutes) + "]");
    }

    private static void AuditBoundaries()
    {
        Check(CampusPlayableArea.IsAllowed(new Vector3(0f, 0f, 0f)), "main campus is playable", "main rejected");
        Check(CampusPlayableArea.IsAllowed(new Vector3(200f, 0f, 700f)), "sports addition is playable", "sports rejected");
        Check(CampusPlayableArea.IsAllowed(new Vector3(-100f, 0f, 520f)), "museum addition is playable", "museum rejected");
        Check(!CampusPlayableArea.IsAllowed(new Vector3(-100f, 0f, 600f)), "Minglun/crossed area is blocked", "Minglun accepted");
        Check(!CampusPlayableArea.IsAllowed(new Vector3(-300f, 0f, 500f)), "gap east of museum is blocked", "museum gap accepted");
        Check(!CampusPlayableArea.IsAllowed(new Vector3(20f, 0f, 500f)), "gap between additions is blocked", "central gap accepted");
        Check(!CampusPlayableArea.IsAllowed(new Vector3(400f, 0f, 700f)), "outside sports area is blocked", "sports exterior accepted");
    }

    private static void AuditContinuousGround(CampusPlayableArea area)
    {
        if (area.RuntimeRoot == null)
        {
            Failures.Add("runtime protection root missing");
            return;
        }

        var safetyColliders = new List<MeshCollider>();
        foreach (MeshCollider collider in area.RuntimeRoot.GetComponentsInChildren<MeshCollider>(true))
            if (collider.sharedMesh != null && collider.sharedMesh.name.Contains("Continuous Safety Ground"))
                safetyColliders.Add(collider);
        Check(safetyColliders.Count == 3, "three continuous safety-ground colliders",
            "safetyColliders=" + safetyColliders.Count);

        int samples = 0;
        int misses = 0;
        float minimumNormalY = 1f;
        int conformanceSamples = 0;
        int conformanceOutliers = 0;
        float minimumSurfaceOffset = float.PositiveInfinity;
        float maximumSurfaceOffset = float.NegativeInfinity;
        for (int areaIndex = 0; areaIndex < CampusPlayableArea.Areas.Length; areaIndex++)
        {
            CampusPlayableArea.AreaRect rect = CampusPlayableArea.Areas[areaIndex];
            for (float z = rect.minZ + 1f; z <= rect.maxZ - 1f; z += 8f)
            for (float x = rect.minX + 1f; x <= rect.maxX - 1f; x += 8f)
            {
                samples++;
                var ray = new Ray(new Vector3(x, 75f, z), Vector3.down);
                bool hitSafety = false;
                RaycastHit safetyHit = default;
                for (int colliderIndex = 0; colliderIndex < safetyColliders.Count; colliderIndex++)
                {
                    if (!safetyColliders[colliderIndex].Raycast(ray, out RaycastHit hit, 125f)) continue;
                    hitSafety = true;
                    safetyHit = hit;
                    minimumNormalY = Mathf.Min(minimumNormalY, hit.normal.y);
                    break;
                }
                if (!hitSafety) misses++;
                else
                {
                    if (TryFindRealSurfaceNearSafety(x, z, safetyHit.point.y,
                        out float realHeight, out string realSurfaceName))
                    {
                        float offset = realHeight - safetyHit.point.y;
                        conformanceSamples++;
                        minimumSurfaceOffset = Mathf.Min(minimumSurfaceOffset, offset);
                        maximumSurfaceOffset = Mathf.Max(maximumSurfaceOffset, offset);
                        if (offset < -0.12f || offset > 1.2f)
                        {
                            conformanceOutliers++;
                            if (conformanceOutliers <= 100)
                                Report.AppendLine("SURFACE_OUTLIER x=" + F(x) + " z=" + F(z)
                                    + " safety=" + F(safetyHit.point.y) + " real=" + F(realHeight)
                                    + " offset=" + F(offset) + " name=" + realSurfaceName);
                        }
                    }
                }
            }
        }
        Check(misses == 0, "dense 8 m ground coverage has no holes", "groundSamples=" + samples + " misses=" + misses);
        Check(minimumNormalY > 0.18f, "safety ground has no impassable folds", "minimumNormalY=" + F(minimumNormalY));
        Check(conformanceSamples >= 1000,
            "safety ground compared against broad real-surface sample",
            "surface conformance samples=" + conformanceSamples);
        Check(conformanceOutliers <= Mathf.Max(4, Mathf.CeilToInt(conformanceSamples * 0.005f)),
            "safety ground remains just below real walkable surfaces",
            "surface offset outliers=" + conformanceOutliers + "/" + conformanceSamples
                + " range=" + F(minimumSurfaceOffset) + ".." + F(maximumSurfaceOffset));
        Report.AppendLine("denseGroundSamples=" + samples);
        Report.AppendLine("denseGroundMisses=" + misses);
        Report.AppendLine("minimumSafetyNormalY=" + F(minimumNormalY));
        Report.AppendLine("surfaceConformanceSamples=" + conformanceSamples);
        Report.AppendLine("surfaceOffsetOutliers=" + conformanceOutliers);
        Report.AppendLine("surfaceOffsetRange=" + F(minimumSurfaceOffset) + ".." + F(maximumSurfaceOffset));
    }

    private static bool TryFindRealSurfaceNearSafety(float x, float z, float safetyHeight,
        out float realHeight, out string realSurfaceName)
    {
        realHeight = 0f;
        realSurfaceName = string.Empty;
        // The first low origin deliberately starts below hoops, canopies and
        // other upper parts that share a MeshCollider with a court. The second
        // pass detects a genuinely excessive gap above the safety mesh.
        float[] originOffsets = { 1.25f, 3.25f };
        for (int pass = 0; pass < originOffsets.Length; pass++)
        {
            float nearestDifference = float.PositiveInfinity;
            RaycastHit[] realHits = Physics.RaycastAll(
                new Vector3(x, safetyHeight + originOffsets[pass], z), Vector3.down,
                originOffsets[pass] + 3f, Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore);
            for (int hitIndex = 0; hitIndex < realHits.Length; hitIndex++)
            {
                RaycastHit candidate = realHits[hitIndex];
                if (candidate.normal.y < 0.42f
                    || !CampusWalkableSurface.IsWalkable(candidate.collider)
                    || candidate.collider.name.Contains("Continuous Safety Ground")) continue;
                float difference = Mathf.Abs(candidate.point.y - safetyHeight);
                if (difference >= nearestDifference || difference > 3f) continue;
                nearestDifference = difference;
                realHeight = candidate.point.y;
                realSurfaceName = candidate.collider.name;
            }
            if (nearestDifference < float.PositiveInfinity) return true;
        }
        return false;
    }

    private static void InspectJointMotion()
    {
        int moving = 0;
        float minimumMotion = float.PositiveInfinity;
        foreach (KeyValuePair<Animator, Vector3> sample in JointSamples)
        {
            if (sample.Key == null) continue;
            float motion = JointMaximumMotion.TryGetValue(sample.Key, out float maximum)
                ? maximum : 0f;
            minimumMotion = Mathf.Min(minimumMotion, motion);
            if (motion > 0.02f) moving++;
        }
        Check(JointSamples.Count >= 6, "visible sample covers nearby appearances", "jointSamples=" + JointSamples.Count);
        Check(moving == JointSamples.Count, "all sampled NPCs have articulated gait",
            "movingSamples=" + moving + "/" + JointSamples.Count + " minimumMotion=" + F(minimumMotion));
        Report.AppendLine("minimumSampledJointMotion=" + F(minimumMotion));
    }

    private static void AccumulateJointMotion()
    {
        foreach (KeyValuePair<Animator, Vector3> sample in JointSamples)
        {
            Animator animator = sample.Key;
            if (animator == null || !animator.isActiveAndEnabled) continue;
            CampusPedestrian pedestrian = animator.GetComponentInParent<CampusPedestrian>();
            Transform hand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
            if (pedestrian == null || hand == null) continue;
            float motion = Vector3.Distance(sample.Value,
                pedestrian.transform.InverseTransformPoint(hand.position));
            if (!JointMaximumMotion.TryGetValue(animator, out float previous) || motion > previous)
                JointMaximumMotion[animator] = motion;
        }
    }

    private static void Check(bool condition, string pass, string failure)
    {
        if (condition) Report.AppendLine("PASS " + pass);
        else Failures.Add(failure);
    }

    private static string F(float value) => value.ToString("F4", CultureInfo.InvariantCulture);

    private static void Finish()
    {
        if (RuntimeErrors.Count > 0)
            Failures.Add("runtime errors=" + RuntimeErrors.Count + " first=" + RuntimeErrors[0]);

        Report.Insert(0, "SDU Qingdao runtime integration audit\n");
        Report.AppendLine("runtimeErrors=" + RuntimeErrors.Count);
        Report.AppendLine("failures=" + Failures.Count);
        for (int i = 0; i < Failures.Count; i++) Report.AppendLine("FAIL " + Failures[i]);
        Report.AppendLine("result=" + (Failures.Count == 0 ? "PASS" : "FAIL"));

        string logDirectory = Path.GetFullPath(Path.Combine(Application.dataPath, "../Logs"));
        Directory.CreateDirectory(logDirectory);
        string output = Path.Combine(logDirectory, "RuntimeIntegrationAudit.txt");
        File.WriteAllText(output, Report.ToString());
        if (Failures.Count == 0) Debug.Log(Report.ToString()); else Debug.LogError(Report.ToString());

        File.Delete(Marker);
        EditorApplication.update -= Tick;
        if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
        int exitCode = Failures.Count == 0 ? 0 : 2;
        if (Application.isBatchMode) EditorApplication.delayCall += () => EditorApplication.Exit(exitCode);
    }
}
#endif
