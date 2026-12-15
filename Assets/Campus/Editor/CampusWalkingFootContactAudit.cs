#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

// Dynamic regression for the visible problem reported by the user: a third-
// person character can pass a static bounds test yet visibly float while its
// walk/run clip is playing.  This audit evaluates baked, deformed vertices for
// every selectable role during both gaits on a real campus road.
[InitializeOnLoad]
internal static class CampusWalkingFootContactAudit
{
    private const string Marker = "Library/CampusWalkingFootContactAudit.once";
    private static readonly StringBuilder Report = new StringBuilder();
    private static readonly List<string> Failures = new List<string>();
    private static readonly List<string> RuntimeErrors = new List<string>();
    private static FullCampusWalk player;
    private static CampusPlayerAvatar avatar;
    private static CharacterController controller;
    private static CampusVerticalFootGrounding grounding;
    private static int roleIndex;
    private static int gaitIndex;
    private static int samples;
    private static float minimumGap;
    private static float maximumGap;
    private static float maximumProbeError;
    private static double caseStartedAt;
    private static double nextSampleAt;
    private static int lastFrame = -1;
    private static Vector3 roadPoint;
    private static bool initialized;

    static CampusWalkingFootContactAudit()
    {
        EditorApplication.playModeStateChanged -= OnPlayModeChanged;
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
        Application.logMessageReceived -= OnLog;
        Application.logMessageReceived += OnLog;
    }

    [MenuItem("Campus/Audit/7 - Walking Foot Contact")]
    public static void RunAndExit()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || File.Exists(Marker)) return;
        File.WriteAllText(Marker, "walking foot contact audit");
        UnityEditor.SceneManagement.EditorSceneManager.OpenScene(CampusGameplayAreaSetup.ScenePath);
        EditorApplication.delayCall += EditorApplication.EnterPlaymode;
    }

    private static void OnLog(string message, string stackTrace, LogType type)
    {
        if (!File.Exists(Marker)) return;
        if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
        if (message.StartsWith("SDU Qingdao walking foot contact audit")) return;
        RuntimeErrors.Add(message + "\n" + stackTrace);
    }

    private static void OnPlayModeChanged(PlayModeStateChange state)
    {
        if (state != PlayModeStateChange.EnteredPlayMode || !File.Exists(Marker)) return;
        Report.Clear();
        Failures.Clear();
        RuntimeErrors.Clear();
        roleIndex = 0;
        gaitIndex = 0;
        initialized = false;
        caseStartedAt = EditorApplication.timeSinceStartup + 5.0;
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
                if (now < caseStartedAt) return;
                Initialize();
                if (!initialized) { Finish(); return; }
                BeginCase();
                return;
            }

            bool running = gaitIndex == 1;
            if (Time.frameCount != lastFrame)
            {
                lastFrame = Time.frameCount;
                avatar.SetMotion(running ? 5.2f : 1.85f, true, -2f);
                // Keep the controller settled on the actual road while the
                // gait plays; horizontal translation is irrelevant to the
                // visual foot-contact defect and could hit unrelated traffic.
                controller.Move(Vector3.down * 0.02f);
            }

            // Give a newly selected role and speed blend 0.8 s to settle.
            if (now < caseStartedAt + 0.8) return;
            if (now >= nextSampleAt && (now < caseStartedAt + 2.8 || samples < 12))
            {
                nextSampleAt = now + 0.08;
                SampleCase();
            }
            // Do not fail a valid gait merely because the editor rendered
            // fewer than twelve frames in the original two-second window.
            if (now < caseStartedAt + 2.8
                || (samples < 12 && now < caseStartedAt + 8.0)) return;

            EndCase();
            gaitIndex++;
            if (gaitIndex > 1) { gaitIndex = 0; roleIndex++; }
            if (roleIndex >= 4) Finish(); else BeginCase();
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
        avatar = player != null ? player.GetComponent<CampusPlayerAvatar>() : null;
        controller = player != null ? player.GetComponent<CharacterController>() : null;
        if (player == null || avatar == null || controller == null)
        {
            Failures.Add("player, avatar or CharacterController missing");
            return;
        }

        Vector3 requested = new Vector3(140f, -2f, -170f);
        if (!CampusRoadSurface.TryFindRoad(requested, 8f, 18f, 12f,
                out RaycastHit road))
        {
            Failures.Add("test road missing at Chongshi Avenue");
            return;
        }
        roadPoint = road.point;
        player.enabled = false;
        controller.enabled = false;
        player.transform.position = roadPoint + Vector3.up * 0.04f;
        controller.enabled = true;
        controller.Move(Vector3.down * 0.08f);
        avatar.SetThirdPersonVisible(true);
        initialized = true;
        Report.AppendLine("roadSurface=" + road.collider.name);
        Report.AppendLine("roadPoint=(" + F(roadPoint.x) + "," + F(roadPoint.y)
            + "," + F(roadPoint.z) + ")");
    }

    private static void BeginCase()
    {
        controller.enabled = false;
        player.transform.position = roadPoint + Vector3.up * 0.04f;
        controller.enabled = true;
        controller.Move(Vector3.down * 0.08f);
        avatar.SelectRole(roleIndex);
        avatar.SetThirdPersonVisible(true);
        grounding = avatar.GetComponentInChildren<CampusVerticalFootGrounding>(true);
        samples = 0;
        minimumGap = float.PositiveInfinity;
        maximumGap = float.NegativeInfinity;
        maximumProbeError = 0f;
        caseStartedAt = EditorApplication.timeSinceStartup;
        nextSampleAt = caseStartedAt + 0.8;
        lastFrame = -1;
    }

    private static void SampleCase()
    {
        grounding = avatar.GetComponentInChildren<CampusVerticalFootGrounding>(true);
        if (grounding == null)
        {
            Failures.Add("grounding component missing for role " + roleIndex);
            return;
        }
        if (!CampusWalkableSurface.TryFindGround(player.transform.position,
                1.5f, 3f, 1.5f, out RaycastHit ground))
        {
            Failures.Add("road ground query failed for role " + roleIndex);
            return;
        }
        if (!CampusVerticalFootGrounding.TryGetDeformedSoleY(grounding.gameObject,
                out float visibleSoleY))
        {
            Failures.Add("deformed shoe vertices unavailable for role " + roleIndex);
            return;
        }

        if (roleIndex == 3)
        {
            var frog = avatar.GetComponentInChildren<CampusMilkFrog>();
            if (!frog) { Failures.Add("Missing Naiwa"); return; }
            visibleSoleY = float.PositiveInfinity;
            foreach (var part in frog.GetComponentsInChildren<MeshRenderer>())
            {
                if (!part.sharedMaterial || !part.GetComponent<MeshFilter>().sharedMesh)
                    Failures.Add("Missing frog geometry or material");
                if (part.name == "Webbed foot") visibleSoleY = Mathf.Min(visibleSoleY, part.bounds.min.y);
            }
        }
        float gap = visibleSoleY - ground.point.y;
        minimumGap = Mathf.Min(minimumGap, gap);
        maximumGap = Mathf.Max(maximumGap, gap);
        if (grounding.TryMeasureSoleY(out float probeSoleY))
            maximumProbeError = Mathf.Max(maximumProbeError, Mathf.Abs(probeSoleY - visibleSoleY));
        samples++;
    }

    private static void EndCase()
    {
        bool running = gaitIndex == 1;
        string label = avatar.CurrentRoleName + (running ? " RUN" : " WALK");
        // A run has a real flight phase in which neither shoe touches the
        // ground. Reject penetration in both gaits, but do not misclassify
        // natural airborne frames as hovering. Whole-body stability is
        // independently enforced by CampusVerticalStabilityAudit.
        float maximumNaturalGap = running ? 0.18f : 0.075f;
        bool good = samples >= 12 && minimumGap >= (roleIndex == 3 ? -0.005f : -0.060f)
            && maximumGap <= maximumNaturalGap;
        Report.AppendLine((good ? "PASS " : "FAIL ") + label
            + " samples=" + samples + " visibleSoleGap=" + F(minimumGap)
            + ".." + F(maximumGap) + " probeErrorMax=" + F(maximumProbeError));
        if (!good) Failures.Add(label + " visible sole gap=" + F(minimumGap)
            + ".." + F(maximumGap) + " samples=" + samples);
    }

    private static void Finish()
    {
        if (RuntimeErrors.Count > 0)
            Failures.Add("runtime errors=" + RuntimeErrors.Count + " first=" + RuntimeErrors[0]);
        Report.Insert(0, "SDU Qingdao walking foot contact audit\n");
        Report.AppendLine("runtimeErrors=" + RuntimeErrors.Count);
        Report.AppendLine("failures=" + Failures.Count);
        for (int i = 0; i < Failures.Count; i++) Report.AppendLine("FAIL " + Failures[i]);
        Report.AppendLine("result=" + (Failures.Count == 0 ? "PASS" : "FAIL"));
        string path = Path.GetFullPath(Path.Combine(Application.dataPath,
            "../Logs/WalkingFootContactAudit.txt"));
        File.WriteAllText(path, Report.ToString());
        if (Failures.Count == 0) Debug.Log(Report.ToString()); else Debug.LogError(Report.ToString());
        if (File.Exists(Marker)) File.Delete(Marker);
        EditorApplication.update -= Tick;
        if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
        int exitCode = Failures.Count == 0 ? 0 : 2;
        if (Application.isBatchMode)
            EditorApplication.delayCall += () => EditorApplication.Exit(exitCode);
    }

    private static string F(float value) => value.ToString("F4",
        CultureInfo.InvariantCulture);
}
#endif
