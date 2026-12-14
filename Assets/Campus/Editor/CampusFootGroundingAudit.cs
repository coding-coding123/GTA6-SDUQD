#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

[InitializeOnLoad]
internal static class CampusFootGroundingAudit
{
    private const string Marker = "Library/CampusFootGroundingAudit.once";
    private static readonly StringBuilder Report = new StringBuilder();
    private static readonly List<string> Failures = new List<string>();
    private static readonly List<string> RuntimeErrors = new List<string>();

    private readonly struct Point
    {
        public readonly string name;
        public readonly Vector3 position;
        public Point(string name, float x, float z)
        {
            this.name = name;
            position = new Vector3(x, 0f, z);
        }
    }

    private static readonly Point[] DynamicPoints =
    {
        new Point("West gate south lawn", 180f, 6f),
        new Point("West gate north lawn", 160f, -122f),
        new Point("Huagang north entrance", 28f, 54f),
        new Point("Huagang north interior", 28f, 70f),
        new Point("Huagang east entrance", -36f, 123f),
        new Point("Huagang west entrance", 92f, 123f),
        new Point("Huagang south entrance", 28f, 198f),
        new Point("Huagang central courtyard", 28f, 123f),
        new Point("Central cherry lawn", -150f, 120f),
        new Point("East teaching lawn", -575f, 150f),
        new Point("Southern teaching lawn", -250f, 320f),
        new Point("Blue field lawn", 190f, 520f),
        new Point("Sports parking lawn edge", 300f, 740f),
        new Point("Museum alumni lawn", -100f, 520f)
    };

    private static FullCampusWalk player;
    private static CharacterController controller;
    private static MeshCollider[] safetyColliders;
    private static int pointIndex;
    private static Vector3 expectedPoint;
    private static double nextPhaseAt;

    static CampusFootGroundingAudit()
    {
        EditorApplication.playModeStateChanged -= OnPlayModeChanged;
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
        Application.logMessageReceived -= OnLog;
        Application.logMessageReceived += OnLog;
    }

    [MenuItem("Campus/Audit/6 - Footing And Huagang")]
    public static void RunAndExit()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || File.Exists(Marker)) return;
        Report.Clear();
        Failures.Clear();
        RuntimeErrors.Clear();
        File.WriteAllText(Marker, "foot grounding audit");
        CampusGameplayAreaSetup.Apply();
        EditorApplication.delayCall += EditorApplication.EnterPlaymode;
    }

    private static void OnLog(string message, string stackTrace, LogType type)
    {
        if (!File.Exists(Marker)) return;
        if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
        if (message.StartsWith("SDU Qingdao footing and Huagang audit")) return;
        RuntimeErrors.Add(message + "\n" + stackTrace);
    }

    private static void OnPlayModeChanged(PlayModeStateChange state)
    {
        if (state != PlayModeStateChange.EnteredPlayMode || !File.Exists(Marker)) return;
        nextPhaseAt = EditorApplication.timeSinceStartup + 5.0;
        pointIndex = -1;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
    }

    private static void Tick()
    {
        if (!EditorApplication.isPlaying)
        {
            EditorApplication.update -= Tick;
            return;
        }
        if (EditorApplication.timeSinceStartup < nextPhaseAt) return;
        try
        {
            if (pointIndex < 0)
            {
                InspectStaticCoverage();
                if (Failures.Count > 0 && player == null) { Finish(); return; }
                pointIndex = 0;
                BeginPoint();
                return;
            }
            InspectPoint();
            pointIndex++;
            if (pointIndex < DynamicPoints.Length) BeginPoint();
            else
            {
                InspectAllNpcFooting();
                Finish();
            }
        }
        catch (Exception exception)
        {
            Failures.Add("audit exception=" + exception);
            Finish();
        }
    }

    private static void InspectStaticCoverage()
    {
        player = UnityEngine.Object.FindAnyObjectByType<FullCampusWalk>();
        controller = player != null ? player.GetComponent<CharacterController>() : null;
        CampusPlayableArea area = UnityEngine.Object.FindAnyObjectByType<CampusPlayableArea>();
        safetyColliders = area != null && area.RuntimeRoot != null
            ? area.RuntimeRoot.GetComponentsInChildren<MeshCollider>(true)
                .Where(value => value.sharedMesh != null
                    && value.sharedMesh.name.Contains("Continuous Safety Ground")).ToArray()
            : Array.Empty<MeshCollider>();
        Check(player != null && controller != null, "player and CharacterController exist",
            "player or CharacterController missing");
        Check(safetyColliders.Length == 3, "three continuous approved-area safety grounds exist",
            "safety ground colliders=" + safetyColliders.Length);
        if (player == null || controller == null || safetyColliders.Length != 3) return;

        int denseSamples = 0;
        int denseMisses = 0;
        float minimumNormal = 1f;
        for (int areaIndex = 0; areaIndex < CampusPlayableArea.Areas.Length; areaIndex++)
        {
            CampusPlayableArea.AreaRect rect = CampusPlayableArea.Areas[areaIndex];
            for (float z = rect.minZ + 1f; z <= rect.maxZ - 1f; z += 4f)
            for (float x = rect.minX + 1f; x <= rect.maxX - 1f; x += 4f)
            {
                denseSamples++;
                if (!TrySafetyGround(new Vector3(x, 0f, z), out RaycastHit hit))
                    denseMisses++;
                else minimumNormal = Mathf.Min(minimumNormal, hit.normal.y);
            }
        }
        Check(denseMisses == 0, "dense 4 m playable-area support grid has no holes",
            "dense ground misses=" + denseMisses + "/" + denseSamples);
        Check(minimumNormal > 0.18f, "dense support grid has no impassable vertical folds",
            "minimum safety normal y=" + F(minimumNormal));
        Report.AppendLine("denseSupportSamples=" + denseSamples);
        Report.AppendLine("denseSupportMisses=" + denseMisses);

        MeshRenderer[] renderers = GameObject.Find("FullCampus")
            ?.GetComponentsInChildren<MeshRenderer>(true) ?? Array.Empty<MeshRenderer>();
        MeshRenderer[] lawns = renderers.Where(IsBroadOriginalLawn).ToArray();
        int stylizedSlots = renderers.Sum(value => value.sharedMaterials.Count(material =>
            material != null && material.name.Contains("StylizedCampusGrass",
                StringComparison.OrdinalIgnoreCase)));
        Check(lawns.Length >= 6 && stylizedSlots == 0,
            "broad lawns retain original campus materials",
            "original lawn renderers/stylized slots=" + lawns.Length + "/" + stylizedSlots);

        var grassGrid = new HashSet<(int x, int z)>();
        int grassMisses = 0;
        for (int lawnIndex = 0; lawnIndex < lawns.Length; lawnIndex++)
        {
            Bounds bounds = lawns[lawnIndex].bounds;
            int minX = Mathf.FloorToInt(bounds.min.x / 5f);
            int maxX = Mathf.CeilToInt(bounds.max.x / 5f);
            int minZ = Mathf.FloorToInt(bounds.min.z / 5f);
            int maxZ = Mathf.CeilToInt(bounds.max.z / 5f);
            for (int z = minZ; z <= maxZ; z++)
            for (int x = minX; x <= maxX; x++)
            {
                if (!grassGrid.Add((x, z))) continue;
                Vector3 sample = new Vector3(x * 5f, 0f, z * 5f);
                if (!CampusPlayableArea.IsAllowed(sample, -0.25f)) continue;
                if (!TrySafetyGround(sample, out _)) grassMisses++;
            }
        }
        Check(grassMisses == 0, "every 5 m sample under approved lawns has solid fallback support",
            "unsupported approved-lawn samples=" + grassMisses);
        Report.AppendLine("approvedLawnSupportSamples=" + grassGrid.Count);
    }

    private static void BeginPoint()
    {
        Point point = DynamicPoints[pointIndex];
        if (!TryReferenceGround(point.position, out RaycastHit ground))
        {
            Failures.Add(point.name + " has no safety ground");
            pointIndex++;
            if (pointIndex < DynamicPoints.Length) BeginPoint();
            else { InspectAllNpcFooting(); Finish(); }
            return;
        }
        expectedPoint = new Vector3(point.position.x, ground.point.y, point.position.z);
        controller.enabled = false;
        player.transform.position = expectedPoint + Vector3.up * 0.08f;
        controller.enabled = true;
        Physics.SyncTransforms();
        nextPhaseAt = EditorApplication.timeSinceStartup + 0.55;
    }

    private static void InspectPoint()
    {
        Point point = DynamicPoints[pointIndex];
        if (!TryReferenceGround(point.position, out RaycastHit ground))
        {
            Failures.Add(point.name + " lost safety ground during dynamic test");
            return;
        }
        float rootGap = player.transform.position.y - ground.point.y;
        float planarDrift = Vector3.Distance(Vector3.ProjectOnPlane(player.transform.position,
            Vector3.up), Vector3.ProjectOnPlane(expectedPoint, Vector3.up));
        float soleGap = RenderedSoleY(player.gameObject) - ground.point.y;
        // The old -10 cm..+18 cm allowance could label half a shin below a
        // lawn or a clearly floating character inside Huagang as PASS. These
        // are stationary support checks, so the visible sole must remain
        // within a tight two-centimetre band around its 12 mm clearance.
        bool good = controller.isGrounded && rootGap > -0.08f && rootGap < 0.42f
            && soleGap >= -0.005f && soleGap <= 0.035f && planarDrift < 0.65f;
        Check(good, point.name + " keeps the player's feet on solid ground",
            point.name + " grounded/rootGap/soleGap/drift=" + controller.isGrounded + "/"
                + F(rootGap) + "/" + F(soleGap) + "/" + F(planarDrift));
        Report.AppendLine("POINT " + point.name + " rootGap=" + F(rootGap)
            + " soleGap=" + F(soleGap) + " drift=" + F(planarDrift));
    }

    private static void InspectAllNpcFooting()
    {
        CampusPedestrian[] pedestrians = UnityEngine.Object.FindObjectsByType<CampusPedestrian>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        int invalid = 0;
        int visibleSolesChecked = 0;
        float minimumSole = float.PositiveInfinity;
        float maximumSole = float.NegativeInfinity;
        for (int i = 0; i < pedestrians.Length; i++)
        {
            CampusPedestrian pedestrian = pedestrians[i];
            if (pedestrian == null || !pedestrian.IsInitialized
                || !CampusRoadSurface.TryFindRoad(pedestrian.transform.position,
                    2.5f, 4.5f, 3f, out RaycastHit ground))
            {
                invalid++;
                continue;
            }
            float rootGap = pedestrian.transform.position.y - ground.point.y;
            bool rootGood = rootGap >= -0.10f && rootGap <= 0.48f;

            // Distance-culling deactivates a remote visual root while the
            // physical pedestrian keeps following its route.  Baking that
            // inactive renderer measures a deliberately frozen animation pose,
            // not a frame that can ever be shown.  Check every physical root,
            // and check exact deformed shoes for every currently rendered NPC;
            // CampusVerticalFootGrounding corrects a culled visual in its first
            // LateUpdate before it is rendered again.
            bool inspectSole = pedestrian.VisualIsVisible;
            float soleGap = float.NaN;
            bool soleGood = true;
            if (inspectSole)
            {
                visibleSolesChecked++;
                CampusVerticalFootGrounding visualGrounding = pedestrian
                    .GetComponentInChildren<CampusVerticalFootGrounding>(true);
                // The grounding component samples the exact deformed shoe
                // mesh in LateUpdate, applies its correction, and stores the
                // final render-authoritative gap. Baking again from an editor
                // update can race the PlayableGraph by one pose and previously
                // reported a shoe 0.49 m underground even though the frame
                // that was actually rendered had a measured 12 mm clearance.
                soleGap = visualGrounding != null && visualGrounding.HasSoleMeasurement
                    ? visualGrounding.DebugSoleGap
                    : RenderedSoleY(pedestrian.gameObject) - ground.point.y;
                minimumSole = Mathf.Min(minimumSole, soleGap);
                maximumSole = Mathf.Max(maximumSole, soleGap);
                soleGood = soleGap >= -0.14f && soleGap <= 0.22f;
            }
            if (!rootGood || !soleGood)
            {
                invalid++;
                CampusVerticalFootGrounding visualGrounding = pedestrian
                    .GetComponentInChildren<CampusVerticalFootGrounding>(true);
                Report.AppendLine("INVALID_NPC_FOOTING " + pedestrian.name
                    + " rootGap=" + F(rootGap) + " soleGap=" + F(soleGap)
                    + " visualActive=" + pedestrian.VisualIsVisible
                    + " groundingEnabled=" + (visualGrounding != null
                        && visualGrounding.enabled)
                    + " groundingMeasured=" + (visualGrounding != null
                        && visualGrounding.HasSoleMeasurement)
                    + " groundingGap=" + (visualGrounding != null
                        ? F(visualGrounding.DebugSoleGap) : "missing")
                    + " position=(" + F(pedestrian.transform.position.x) + ","
                    + F(pedestrian.transform.position.y) + ","
                    + F(pedestrian.transform.position.z) + ")");
            }
        }
        Check(pedestrians.Length == CampusPedestrianDirector.PedestrianCount && invalid == 0,
            "all 60 NPC roots and every visible NPC sole stay on the supported road surface",
            "NPC count/invalid footing=" + pedestrians.Length + "/" + invalid);
        Report.AppendLine("visibleNpcSolesChecked=" + visibleSolesChecked);
        Report.AppendLine("visibleNpcSoleGapRange=" + (visibleSolesChecked > 0
            ? F(minimumSole) + ".." + F(maximumSole) : "none"));
    }

    private static bool TrySafetyGround(Vector3 point, out RaycastHit best)
    {
        var ray = new Ray(new Vector3(point.x, 80f, point.z), Vector3.down);
        best = default;
        float highest = float.NegativeInfinity;
        for (int i = 0; i < safetyColliders.Length; i++)
        {
            if (!safetyColliders[i].Raycast(ray, out RaycastHit hit, 160f)) continue;
            if (hit.point.y <= highest) continue;
            highest = hit.point.y;
            best = hit;
        }
        return highest > float.NegativeInfinity;
    }

    private static bool TryReferenceGround(Vector3 point, out RaycastHit best)
    {
        if (!TrySafetyGround(point, out RaycastHit safety))
        {
            best = default;
            return false;
        }
        Vector3 nearSurface = new Vector3(point.x, safety.point.y + 0.5f, point.z);
        if (CampusWalkableSurface.TryFindGround(nearSurface, 3.5f, 6f, 3.2f, out best))
            return true;
        best = safety;
        return true;
    }

    private static float RenderedSoleY(GameObject character)
    {
        return CampusVerticalFootGrounding.TryGetDeformedSoleY(character,
            out float minimum) ? minimum : float.PositiveInfinity;
    }

    private static bool IsBroadOriginalLawn(MeshRenderer renderer)
    {
        string name = renderer.name;
        Bounds bounds = renderer.bounds;
        float horizontal = Mathf.Max(bounds.size.x, bounds.size.z);
        bool namedBase = !name.Contains("叶簇") && !name.Contains("草叶")
            && !name.Contains("春草") && (name.Contains("草坪") || name.Contains("草土")
                || name.Contains("草地") || name.Contains("草皮"))
            && horizontal > 18f && bounds.size.y < Mathf.Max(1.2f, horizontal * 0.16f);
        if (!namedBase) return false;
        return renderer.sharedMaterials.All(material => material != null
            && !material.name.Contains("StylizedCampusGrass",
                StringComparison.OrdinalIgnoreCase));
    }

    private static string F(float value) => value.ToString("F4", CultureInfo.InvariantCulture);

    private static void Check(bool condition, string pass, string fail)
    {
        if (condition) Report.AppendLine("PASS " + pass);
        else Failures.Add(fail);
    }

    private static void Finish()
    {
        if (RuntimeErrors.Count > 0)
            Failures.Add("runtime errors=" + RuntimeErrors.Count + " first=" + RuntimeErrors[0]);
        Report.Insert(0, "SDU Qingdao footing and Huagang audit\n");
        Report.AppendLine("runtimeErrors=" + RuntimeErrors.Count);
        Report.AppendLine("failures=" + Failures.Count);
        for (int i = 0; i < Failures.Count; i++) Report.AppendLine("FAIL " + Failures[i]);
        Report.AppendLine("result=" + (Failures.Count == 0 ? "PASS" : "FAIL"));
        string output = Path.GetFullPath(Path.Combine(Application.dataPath,
            "../Logs/FootGroundingAudit.txt"));
        File.WriteAllText(output, Report.ToString());
        if (Failures.Count == 0) Debug.Log(Report.ToString()); else Debug.LogError(Report.ToString());
        if (File.Exists(Marker)) File.Delete(Marker);
        EditorApplication.update -= Tick;
        if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
        int exitCode = Failures.Count == 0 ? 0 : 2;
        if (Application.isBatchMode) EditorApplication.delayCall += () => EditorApplication.Exit(exitCode);
    }
}
#endif
