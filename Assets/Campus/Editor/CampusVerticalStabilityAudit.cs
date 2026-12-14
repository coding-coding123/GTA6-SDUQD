#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

// Measures the visible whole-body bounce that a sole-contact-only audit can
// miss.  The movement controller remains stationary on a real road while each
// selectable avatar plays idle, walk and run.  We record the visual root and
// hips relative to the physical player root, plus exact deformed shoe contact.
[InitializeOnLoad]
internal static class CampusVerticalStabilityAudit
{
    private const string Marker = "Library/CampusVerticalStabilityAudit.once";
    private static readonly StringBuilder Report = new StringBuilder();
    private static readonly List<string> Failures = new List<string>();
    private static readonly List<string> RuntimeErrors = new List<string>();
    private static FullCampusWalk player;
    private static CampusPlayerAvatar avatar;
    private static CharacterController controller;
    private static CampusVerticalFootGrounding grounding;
    private static Animator animator;
    private static int roleIndex;
    private static int gaitIndex;
    private static int samples;
    private static int sampleAttempts;
    private static int missingGroundingSamples;
    private static int missingAnimatorSamples;
    private static int missingHipsSamples;
    private static int missingGroundSamples;
    private static int missingSoleSamples;
    private static int lastFrame;
    private static double caseStartedAt;
    private static Vector3 roadPoint;
    private static float visualMin, visualMax, visualStepMax, previousVisual;
    private static float hipsMin, hipsMax;
    private static float soleMin, soleMax;
    private static bool initialized;

    static CampusVerticalStabilityAudit()
    {
        EditorApplication.playModeStateChanged -= OnPlayModeChanged;
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
        Application.logMessageReceived -= OnLog;
        Application.logMessageReceived += OnLog;
    }

    [MenuItem("Campus/Audit/8 - Player Vertical Stability")]
    public static void RunAndExit()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || File.Exists(Marker)) return;
        File.WriteAllText(Marker, "player vertical stability audit");
        CampusGameplayAreaSetup.Apply();
        EditorApplication.delayCall += EditorApplication.EnterPlaymode;
    }

    private static void OnLog(string message, string stackTrace, LogType type)
    {
        if (!File.Exists(Marker)) return;
        if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
        if (message.StartsWith("SDU Qingdao player vertical stability audit")) return;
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

            float speed = gaitIndex == 0 ? 0f : gaitIndex == 1 ? 1.85f : 5.2f;
            if (Time.frameCount != lastFrame)
            {
                lastFrame = Time.frameCount;
                avatar.SetMotion(speed, true, -2f);
                controller.Move(Vector3.down * 0.02f);
                if (now >= caseStartedAt + 0.8) Sample();
            }
            // Thirty real rendered samples are the evidence this test needs.
            // Wall time alone is unreliable when the editor is importing or
            // the Hub owns the foreground; allow a bounded extension.
            if (now < caseStartedAt + 2.8
                || (samples < 30 && now < caseStartedAt + 18.0)) return;

            EndCase();
            gaitIndex++;
            if (gaitIndex > 2) { gaitIndex = 0; roleIndex++; }
            if (roleIndex >= 3) Finish(); else BeginCase();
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
            Failures.Add("player, avatar or controller missing");
            return;
        }
        Vector3 requested = new Vector3(140f, -2f, -170f);
        if (!CampusRoadSurface.TryFindRoad(requested, 8f, 18f, 12f, out RaycastHit road))
        {
            Failures.Add("test road missing");
            return;
        }
        roadPoint = road.point;
        player.enabled = false;
        avatar.SetThirdPersonVisible(true);
        initialized = true;
        Report.AppendLine("roadSurface=" + road.collider.name);
    }

    private static void BeginCase()
    {
        controller.enabled = false;
        player.transform.position = roadPoint + Vector3.up * 0.04f;
        controller.enabled = true;
        controller.Move(Vector3.down * 0.08f);
        avatar.SelectRole(roleIndex);
        avatar.SetThirdPersonVisible(true);
        // ClearCurrentRole uses Unity's end-of-frame destruction. Looking up
        // an arbitrary child here can therefore bind the audit to the old
        // role, which becomes null before the first idle sample. The public
        // Animator property always points at the newly created role.
        animator = avatar.Animator;
        grounding = animator != null
            ? animator.GetComponentInParent<CampusVerticalFootGrounding>(true) : null;
        samples = 0;
        sampleAttempts = 0;
        missingGroundingSamples = 0;
        missingAnimatorSamples = 0;
        missingHipsSamples = 0;
        missingGroundSamples = 0;
        missingSoleSamples = 0;
        lastFrame = -1;
        visualMin = hipsMin = soleMin = float.PositiveInfinity;
        visualMax = hipsMax = soleMax = float.NegativeInfinity;
        visualStepMax = 0f;
        previousVisual = float.NaN;
        caseStartedAt = EditorApplication.timeSinceStartup;
    }

    private static void Sample()
    {
        sampleAttempts++;
        if (grounding == null)
        {
            missingGroundingSamples++;
            return;
        }
        if (animator == null || !animator.isHuman)
        {
            missingAnimatorSamples++;
            return;
        }
        Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
        if (hips == null)
        {
            missingHipsSamples++;
            return;
        }
        if (!CampusWalkableSurface.TryFindGround(player.transform.position, 1.5f, 3f,
            1.5f, out RaycastHit ground))
        {
            missingGroundSamples++;
            return;
        }
        if (!CampusVerticalFootGrounding.TryGetDeformedSoleY(grounding.gameObject,
            out float soleY))
        {
            missingSoleSamples++;
            return;
        }

        float visual = grounding.transform.position.y - player.transform.position.y;
        float hipsHeight = hips.position.y - player.transform.position.y;
        float soleGap = soleY - ground.point.y;
        visualMin = Mathf.Min(visualMin, visual);
        visualMax = Mathf.Max(visualMax, visual);
        hipsMin = Mathf.Min(hipsMin, hipsHeight);
        hipsMax = Mathf.Max(hipsMax, hipsHeight);
        soleMin = Mathf.Min(soleMin, soleGap);
        soleMax = Mathf.Max(soleMax, soleGap);
        if (float.IsFinite(previousVisual))
            visualStepMax = Mathf.Max(visualStepMax, Mathf.Abs(visual - previousVisual));
        previousVisual = visual;
        samples++;
    }

    private static void EndCase()
    {
        string gait = gaitIndex == 0 ? "IDLE" : gaitIndex == 1 ? "WALK" : "RUN";
        string label = avatar.CurrentRoleName + " " + gait;
        float visualRange = visualMax - visualMin;
        float hipsRange = hipsMax - hipsMin;
        Report.AppendLine(label + " samples=" + samples
            + "/" + sampleAttempts
            + " visualOffset=" + F(visualMin) + ".." + F(visualMax)
            + " visualRange=" + F(visualRange)
            + " visualStepMax=" + F(visualStepMax)
            + " hipsRange=" + F(hipsRange)
            + " soleGap=" + F(soleMin) + ".." + F(soleMax)
            + " rejected=[grounding:" + missingGroundingSamples
            + ",animator:" + missingAnimatorSamples
            + ",hips:" + missingHipsSamples
            + ",ground:" + missingGroundSamples
            + ",sole:" + missingSoleSamples + "]");
        if (samples < 30) Failures.Add(label + " insufficient samples=" + samples);
        if (samples >= 30)
        {
            float rangeLimit = gaitIndex == 0 ? 0.003f : gaitIndex == 1 ? 0.015f : 0.020f;
            // A one-time 2-3 mm avatar calibration step is sub-pixel at the
            // normal third-person camera distance and is not the visible
            // 3-5 cm periodic bob this regression protects against.
            float stepLimit = gaitIndex == 0 ? 0.003f : 0.005f;
            if (visualRange > rangeLimit)
                Failures.Add(label + " visual root bounce=" + F(visualRange)
                    + " limit=" + F(rangeLimit));
            if (visualStepMax > stepLimit)
                Failures.Add(label + " visual root step=" + F(visualStepMax)
                    + " limit=" + F(stepLimit));
            if (soleMin < -0.015f)
                Failures.Add(label + " shoe penetration=" + F(soleMin));
            // A correctly retargeted run contains a brief flight phase. The
            // approved Vanguard clip peaks at 16.96 cm while its visual root
            // remains perfectly fixed, so 18 cm separates that anatomical
            // motion from the multi-metre detached-feet defect this audit was
            // created to catch.
            float maximumNaturalClearance = gaitIndex == 2 ? 0.18f : 0.08f;
            if (soleMax > maximumNaturalClearance)
                Failures.Add(label + " implausible shoe clearance=" + F(soleMax)
                    + " limit=" + F(maximumNaturalClearance));
        }
    }

    private static void Finish()
    {
        if (RuntimeErrors.Count > 0)
            Failures.Add("runtime errors=" + RuntimeErrors.Count + " first=" + RuntimeErrors[0]);
        Report.Insert(0, "SDU Qingdao player vertical stability audit\n");
        Report.AppendLine("runtimeErrors=" + RuntimeErrors.Count);
        Report.AppendLine("failures=" + Failures.Count);
        for (int i = 0; i < Failures.Count; i++) Report.AppendLine("FAIL " + Failures[i]);
        Report.AppendLine("result=" + (Failures.Count == 0 ? "PASS" : "FAIL"));
        string path = Path.GetFullPath(Path.Combine(Application.dataPath,
            "../Logs/PlayerVerticalStabilityAudit.txt"));
        File.WriteAllText(path, Report.ToString());
        if (Failures.Count == 0) Debug.Log(Report.ToString()); else Debug.LogError(Report.ToString());
        if (File.Exists(Marker)) File.Delete(Marker);
        EditorApplication.update -= Tick;
        if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
    }

    private static string F(float value) => value.ToString("F4",
        CultureInfo.InvariantCulture);
}
#endif
