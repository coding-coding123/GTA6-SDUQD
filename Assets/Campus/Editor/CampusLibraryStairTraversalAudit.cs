#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

// Runtime CharacterController regression for the photographed west library
// stair. It walks the real player collider up and down the centre line and
// rejects gaps, excessive vertical impulses, penetration and failure to reach
// either landing.
[InitializeOnLoad]
internal static class CampusLibraryStairTraversalAudit
{
    private const string Marker = "Library/CampusLibraryStairTraversalAudit.once";
    private const string ReportPath = "Logs/LibraryStairTraversalAudit.txt";
    private static readonly List<string> Failures = new List<string>();
    private static readonly List<string> RuntimeErrors = new List<string>();
    private static readonly StringBuilder Report = new StringBuilder();
    private static FullCampusWalk player;
    private static CharacterController controller;
    private static double enteredAt;
    private static double phaseStartedAt;
    private static int phase;
    private static int lastFrame = -1;
    private static int samples;
    private static float minGap;
    private static float maxGap;
    private static float maxRisePerFrame;
    private static float maxDropPerFrame;
    private static float previousY;

    static CampusLibraryStairTraversalAudit()
    {
        EditorApplication.playModeStateChanged -= OnPlayModeChanged;
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
        Application.logMessageReceived -= OnLog;
        Application.logMessageReceived += OnLog;
    }

    [MenuItem("Campus/Audit/10 - Library Stair Traversal")]
    public static void Run()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || File.Exists(Marker)) return;
        File.WriteAllText(Marker, "library stair traversal audit");
        EditorApplication.delayCall += EditorApplication.EnterPlaymode;
    }

    private static void OnLog(string message, string stackTrace, LogType type)
    {
        if (!File.Exists(Marker)) return;
        if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
        if (message.StartsWith("SDU Qingdao library stair traversal audit")) return;
        RuntimeErrors.Add(message + "\n" + stackTrace);
    }

    private static void OnPlayModeChanged(PlayModeStateChange state)
    {
        if (state != PlayModeStateChange.EnteredPlayMode || !File.Exists(Marker)) return;
        Failures.Clear();
        RuntimeErrors.Clear();
        Report.Clear();
        phase = 0;
        enteredAt = EditorApplication.timeSinceStartup;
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
            if (phase == 0)
            {
                if (now - enteredAt < 4.0) return;
                Initialize();
                return;
            }
            if (Time.frameCount == lastFrame) return;
            lastFrame = Time.frameCount;
            if (phase == 1) MoveAndSample(Vector3.left, -60.15f, now);
            else if (phase == 2) MoveAndSample(Vector3.right, -48.70f, now);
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
        if (player == null || controller == null)
        {
            Failures.Add("player or CharacterController missing");
            Finish();
            return;
        }
        player.enabled = false;
        Report.AppendLine("controller stepOffset=" + F(controller.stepOffset)
            + " skinWidth=" + F(controller.skinWidth));
        if (controller.stepOffset + 0.001f < 0.19f)
            Failures.Add("player stepOffset is lower than the 0.19 m stair rise");
        BeginPhase(1, new Vector3(-48.70f, -1.71f, -67.47f));
    }

    private static void BeginPhase(int nextPhase, Vector3 position)
    {
        controller.enabled = false;
        player.transform.position = position;
        controller.enabled = true;
        controller.Move(Vector3.down * 0.20f);
        phase = nextPhase;
        phaseStartedAt = EditorApplication.timeSinceStartup;
        samples = 0;
        minGap = float.PositiveInfinity;
        maxGap = float.NegativeInfinity;
        maxRisePerFrame = 0f;
        maxDropPerFrame = 0f;
        previousY = player.transform.position.y;
        lastFrame = -1;
    }

    private static void MoveAndSample(Vector3 direction, float destinationX, double now)
    {
        float delta = Mathf.Clamp(Time.deltaTime, 1f / 240f, 1f / 20f);
        controller.Move(direction * (1.45f * delta) + Vector3.down * (5.0f * delta));

        float verticalDelta = player.transform.position.y - previousY;
        maxRisePerFrame = Mathf.Max(maxRisePerFrame, verticalDelta);
        maxDropPerFrame = Mathf.Max(maxDropPerFrame, -verticalDelta);
        previousY = player.transform.position.y;

        if (Physics.Raycast(player.transform.position + Vector3.up * 1.0f, Vector3.down,
                out RaycastHit ground, 2.2f, Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore) && !(ground.collider is CharacterController))
        {
            float gap = player.transform.position.y - ground.point.y;
            minGap = Mathf.Min(minGap, gap);
            maxGap = Mathf.Max(maxGap, gap);
            samples++;
        }
        else Failures.Add("ground probe missed at x=" + F(player.transform.position.x));

        bool arrived = direction.x < 0f
            ? player.transform.position.x <= destinationX
            : player.transform.position.x >= destinationX;
        if (!arrived && now - phaseStartedAt <= 14.0) return;

        bool ascending = phase == 1;
        float expectedY = ascending ? 5.08f : -1.76f;
        bool heightGood = Mathf.Abs(player.transform.position.y - expectedY) <= 0.16f;
        bool contactGood = samples >= 150 && minGap >= -0.055f && maxGap <= 0.12f;
        bool impulseGood = maxRisePerFrame <= 0.24f && maxDropPerFrame <= 0.24f;
        bool good = arrived && heightGood && contactGood && impulseGood;
        string label = ascending ? "ASCEND" : "DESCEND";
        Report.AppendLine((good ? "PASS " : "FAIL ") + label
            + " samples=" + samples + " final=(" + F(player.transform.position.x)
            + "," + F(player.transform.position.y) + ") gap=" + F(minGap)
            + ".." + F(maxGap) + " maxRiseFrame=" + F(maxRisePerFrame)
            + " maxDropFrame=" + F(maxDropPerFrame));
        if (!good) Failures.Add(label + " arrived=" + arrived + " heightGood=" + heightGood
            + " contactGood=" + contactGood + " impulseGood=" + impulseGood);

        if (ascending) BeginPhase(2, new Vector3(-60.15f, 5.13f, -67.47f));
        else Finish();
    }

    private static void Finish()
    {
        if (RuntimeErrors.Count > 0)
            Failures.Add("runtime errors=" + RuntimeErrors.Count + " first=" + RuntimeErrors[0]);
        Report.Insert(0, "SDU Qingdao library stair traversal audit\n");
        Report.AppendLine("runtimeErrors=" + RuntimeErrors.Count);
        Report.AppendLine("failures=" + Failures.Count);
        foreach (string failure in Failures) Report.AppendLine("FAIL " + failure);
        Report.AppendLine("result=" + (Failures.Count == 0 ? "PASS" : "FAIL"));
        Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
        File.WriteAllText(ReportPath, Report.ToString());
        if (Failures.Count == 0) Debug.Log(Report.ToString()); else Debug.LogError(Report.ToString());
        if (File.Exists(Marker)) File.Delete(Marker);
        EditorApplication.update -= Tick;
        if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
        if (Application.isBatchMode)
            EditorApplication.delayCall += () => EditorApplication.Exit(Failures.Count == 0 ? 0 : 2);
    }

    private static string F(float value) => value.ToString("F4", CultureInfo.InvariantCulture);
}
#endif
