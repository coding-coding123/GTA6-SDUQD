#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

// Play-mode acceptance test for the player's first impression at the west
// gate.  It validates the surveyed spawn lane, standing stability, visible
// foot contact and the authored collision corridors without adding runtime
// components to the shipped scene.
[InitializeOnLoad]
internal static class WestGateRuntimeAudit
{
    private const string Marker = "Library/WestGateRuntimeAudit.once";
    private const string DetailRootName = "Map Detail · West Gate–Yuxian–Library";
    private static readonly StringBuilder Report = new StringBuilder();
    private static readonly List<string> Failures = new List<string>();
    private static readonly List<string> RuntimeErrors = new List<string>();
    private static FullCampusWalk player;
    private static CharacterController controller;
    private static CampusVerticalFootGrounding visualGrounding;
    private static Vector3 spawn;
    private static float rootMin;
    private static float rootMax;
    private static float visualMin;
    private static float visualMax;
    private static float soleMin;
    private static float soleMax;
    private static int frames;
    private static int groundedFrames;
    private static int lastFrame;
    private static double startedAt;
    private static bool initialized;

    static WestGateRuntimeAudit()
    {
        EditorApplication.playModeStateChanged -= OnPlayModeChanged;
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
        Application.logMessageReceived -= OnLog;
        Application.logMessageReceived += OnLog;
    }

    [MenuItem("Campus/Audit/11 - West Gate Runtime Acceptance")]
    public static void RunAndExit()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || File.Exists(Marker)) return;
        File.WriteAllText(Marker, "west gate runtime acceptance");
        CampusGameplayAreaSetup.Apply();
        EditorApplication.delayCall += EditorApplication.EnterPlaymode;
    }

    private static void OnLog(string message, string stackTrace, LogType type)
    {
        if (!File.Exists(Marker)) return;
        if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
        if (message.StartsWith("SDU Qingdao west-gate runtime audit")) return;
        RuntimeErrors.Add(message + "\n" + stackTrace);
    }

    private static void OnPlayModeChanged(PlayModeStateChange state)
    {
        if (state != PlayModeStateChange.EnteredPlayMode || !File.Exists(Marker)) return;
        Report.Clear();
        Failures.Clear();
        RuntimeErrors.Clear();
        initialized = false;
        frames = groundedFrames = 0;
        lastFrame = -1;
        startedAt = EditorApplication.timeSinceStartup + 5.0;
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
        try
        {
            double now = EditorApplication.timeSinceStartup;
            if (!initialized)
            {
                if (now < startedAt) return;
                Initialize();
                if (!initialized) { Finish(); return; }
                startedAt = now;
                return;
            }

            if (Time.frameCount != lastFrame)
            {
                lastFrame = Time.frameCount;
                controller.Move(Vector3.down * 0.01f);
                Sample();
            }
            if (frames < 90 && now < startedAt + 15.0) return;
            EvaluateStability();
            Finish();
        }
        catch (Exception exception)
        {
            Failures.Add("audit exception=" + exception);
            Finish();
        }
    }

    private static void Initialize()
    {
        player = UnityEngine.Object.FindAnyObjectByType<FullCampusWalk>();
        controller = player != null ? player.GetComponent<CharacterController>() : null;
        GameObject campus = GameObject.Find("FullCampus");
        GameObject detail = GameObject.Find(DetailRootName);
        if (player == null || controller == null || campus == null || detail == null)
        {
            Failures.Add("player, controller, campus or west-gate detail root missing");
            return;
        }

        Renderer gate = campus.GetComponentsInChildren<Renderer>(true)
            .FirstOrDefault(value => value.name == "西门（礼仪正门）");
        if (gate == null)
        {
            Failures.Add("imported west-gate renderer missing");
            return;
        }

        spawn = player.transform.position;
        Check(Mathf.Abs(spawn.z - (-46.8f)) <= 0.45f,
            "spawn is centred in the surveyed south-middle lane",
            "spawn z=" + F(spawn.z) + " expected=-46.8000");
        Check(spawn.x >= gate.bounds.max.x + 6f,
            "spawn is outside the gate rather than on the planted median",
            "spawn/gateMaxX=" + F(spawn.x) + "/" + F(gate.bounds.max.x));

        Vector3 towardCampus = new Vector3(-1f, 0f, 0f);
        Vector3 forward = Vector3.ProjectOnPlane(player.transform.forward, Vector3.up).normalized;
        Check(Vector3.Dot(forward, towardCampus) > 0.96f,
            "spawn faces into campus", "forward=" + forward.ToString("F3"));

        if (CampusWalkableSurface.TryFindGround(spawn, 2f, 5f, 3f, out RaycastHit ground))
        {
            float gap = spawn.y - ground.point.y;
            Report.AppendLine("spawnGround=" + ground.collider.name + " rootGap=" + F(gap));
            // CharacterController root includes its skin/contact offset; the
            // separately measured rendered sole below remains the visual
            // acceptance criterion.  25 cm is still far below a stair step.
            Check(gap >= -0.01f && gap <= 0.25f,
                "spawn root is seated on the road", "spawn root gap=" + F(gap));
        }
        else Failures.Add("spawn has no walkable road beneath it");

        Collider[] authored = detail.GetComponentsInChildren<Collider>(true)
            .Where(value => value.enabled && !value.isTrigger).ToArray();
        Check(CorridorObstacleCount(authored, -46.8f) == 0,
            "south-middle raised-barrier lane is clear",
            "south-middle authored blockers=" + CorridorObstacleCount(authored, -46.8f));
        Check(CorridorObstacleCount(authored, -88.0f) == 0,
            "north-middle raised-barrier lane is clear",
            "north-middle authored blockers=" + CorridorObstacleCount(authored, -88.0f));
        Check(CorridorObstacleCount(authored, -55.8f) > 0
                && CorridorObstacleCount(authored, -37.8f) > 0,
            "closed south barriers retain collision",
            "closed south blockers=" + CorridorObstacleCount(authored, -55.8f)
                + "/" + CorridorObstacleCount(authored, -37.8f));
        Check(CorridorObstacleCount(authored, -97.0f) > 0
                && CorridorObstacleCount(authored, -79.1f) > 0,
            "closed north barriers retain collision",
            "closed north blockers=" + CorridorObstacleCount(authored, -97.0f)
                + "/" + CorridorObstacleCount(authored, -79.1f));

        CheckNamedSolids(detail.transform, "West gate central access kiosk", 2);
        CheckNamedSolids(detail.transform, "West gate staffed shelter", 2);

        var avatar = player.GetComponent<CampusPlayerAvatar>();
        Animator animator = avatar != null ? avatar.Animator : null;
        visualGrounding = animator != null
            ? animator.GetComponentInParent<CampusVerticalFootGrounding>(true) : null;
        rootMin = visualMin = soleMin = float.PositiveInfinity;
        rootMax = visualMax = soleMax = float.NegativeInfinity;
        initialized = true;
    }

    private static int CorridorObstacleCount(Collider[] colliders, float laneZ)
    {
        // The arm crosses x=194.3 at roughly one metre above the asphalt.
        // Restricting the box to that crossing excludes road/grass colliders
        // and the controller cabinet beside an intentionally raised arm.
        var corridor = new Bounds(new Vector3(194.3f, -0.35f, laneZ),
            new Vector3(3.0f, 0.70f, 2.8f));
        return colliders.Count(value => value.bounds.Intersects(corridor));
    }

    private static void CheckNamedSolids(Transform root, string name, int expected)
    {
        Transform[] matches = root.GetComponentsInChildren<Transform>(true)
            .Where(value => value.name == name).ToArray();
        int solid = matches.Count(value => value.GetComponentsInChildren<Collider>(true)
            .Any(collider => collider.enabled && !collider.isTrigger));
        Check(matches.Length == expected && solid == expected,
            name + " count and collision match the evidence inventory",
            "objects/solid=" + matches.Length + "/" + solid + " expected=" + expected);
    }

    private static void Sample()
    {
        frames++;
        if (controller.isGrounded) groundedFrames++;
        float rootY = player.transform.position.y;
        rootMin = Mathf.Min(rootMin, rootY);
        rootMax = Mathf.Max(rootMax, rootY);
        if (visualGrounding != null)
        {
            float visualY = visualGrounding.transform.position.y - rootY;
            visualMin = Mathf.Min(visualMin, visualY);
            visualMax = Mathf.Max(visualMax, visualY);
            if (CampusWalkableSurface.TryFindGround(player.transform.position, 1.5f, 3f,
                1.5f, out RaycastHit ground)
                && CampusVerticalFootGrounding.TryGetDeformedSoleY(
                    visualGrounding.gameObject, out float soleY))
            {
                float gap = soleY - ground.point.y;
                soleMin = Mathf.Min(soleMin, gap);
                soleMax = Mathf.Max(soleMax, gap);
            }
        }
    }

    private static void EvaluateStability()
    {
        float rootRange = rootMax - rootMin;
        float visualRange = visualMax - visualMin;
        Report.AppendLine("standingFrames=" + frames + " groundedFrames=" + groundedFrames
            + " rootY=" + F(rootMin) + ".." + F(rootMax)
            + " visualOffset=" + F(visualMin) + ".." + F(visualMax)
            + " soleGap=" + F(soleMin) + ".." + F(soleMax));
        Check(frames >= 90, "standing audit collected 90 rendered frames",
            "standing frames=" + frames);
        Check(groundedFrames >= frames - 1, "player remains grounded while idle",
            "grounded frames=" + groundedFrames + "/" + frames);
        Check(rootRange <= 0.004f, "physical player root does not bob while idle",
            "root vertical range=" + F(rootRange));
        Check(visualGrounding != null && visualRange <= 0.004f,
            "visible avatar root does not bob while idle",
            visualGrounding == null ? "visual grounding missing"
                : "visual vertical range=" + F(visualRange));
        Check(float.IsFinite(soleMin) && soleMin >= -0.018f && soleMax <= 0.055f,
            "visible shoes remain on the west-gate road",
            "sole gap=" + F(soleMin) + ".." + F(soleMax));
    }

    private static void Check(bool condition, string success, string failure)
    {
        if (condition) Report.AppendLine("PASS " + success);
        else Failures.Add(failure);
    }

    private static void Finish()
    {
        if (RuntimeErrors.Count > 0)
            Failures.Add("runtime errors=" + RuntimeErrors.Count + " first=" + RuntimeErrors[0]);
        Report.Insert(0, "SDU Qingdao west-gate runtime audit\n");
        Report.AppendLine("runtimeErrors=" + RuntimeErrors.Count);
        Report.AppendLine("failures=" + Failures.Count);
        foreach (string failure in Failures) Report.AppendLine("FAIL " + failure);
        Report.AppendLine("result=" + (Failures.Count == 0 ? "PASS" : "FAIL"));
        string path = Path.GetFullPath(Path.Combine(Application.dataPath,
            "../Logs/WestGateRuntimeAudit.txt"));
        File.WriteAllText(path, Report.ToString());
        if (Failures.Count == 0) Debug.Log(Report.ToString());
        else Debug.LogError(Report.ToString());
        if (File.Exists(Marker)) File.Delete(Marker);
        EditorApplication.update -= Tick;
        if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
    }

    private static string F(float value) => value.ToString("F4",
        CultureInfo.InvariantCulture);
}
#endif
