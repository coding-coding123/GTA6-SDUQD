#if UNITY_EDITOR
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
internal static class CampusGaitAudit
{
    private const string ScenePath = "Assets/Scenes/FullCampus.unity";
    private const string Marker = "Library/CampusGaitAudit.once";
    private static double startAt;
    private static double previousAt;
    private static CampusPedestrian subject;
    private static Transform leftFoot;
    private static Transform rightFoot;
    private static Transform leftHand;
    private static Transform visualRoot;
    private static Vector3 previousLeft;
    private static Vector3 previousRight;
    private static Vector3 initialLeft;
    private static Vector3 initialHand;
    private static float maximumFootTravel;
    private static float maximumHandTravel;
    private static float contactSlipSum;
    private static float contactForwardSpeedSum;
    private static float maximumContactSlip;
    private static int contactSamples;
    private static int severeCrossings;
    private static int samples;

    static CampusGaitAudit()
    {
        EditorApplication.playModeStateChanged -= OnPlayModeChanged;
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
    }

    public static void Run()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || File.Exists(Marker)) return;
        File.WriteAllText(Marker, "audit");
        EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        EditorApplication.delayCall += EditorApplication.EnterPlaymode;
    }

    private static void OnPlayModeChanged(PlayModeStateChange state)
    {
        if (state != PlayModeStateChange.EnteredPlayMode || !File.Exists(Marker)) return;
        startAt = EditorApplication.timeSinceStartup + 2.5;
        previousAt = 0;
        samples = contactSamples = severeCrossings = 0;
        maximumFootTravel = maximumHandTravel = contactSlipSum = maximumContactSlip = 0f;
        contactForwardSpeedSum = 0f;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
    }

    private static void Tick()
    {
        if (!EditorApplication.isPlaying) { EditorApplication.update -= Tick; return; }
        double now = EditorApplication.timeSinceStartup;
        if (now < startAt) return;
        if (subject == null)
        {
            foreach (CampusPedestrian candidate in UnityEngine.Object.FindObjectsByType<CampusPedestrian>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (!candidate.IsInitialized || !candidate.VisualIsVisible || candidate.IsRunning) continue;
                subject = candidate;
                break;
            }
            var animator = subject != null ? subject.GetComponentInChildren<Animator>() : null;
            if (animator == null || !animator.isHuman)
            {
                Finish(false, "standard Humanoid subject missing");
                return;
            }
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            leftFoot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
            rightFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot);
            leftHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
            visualRoot = subject.transform.Find("Visual Forward Axis");
            previousLeft = leftFoot.position;
            previousRight = rightFoot.position;
            initialLeft = subject.transform.InverseTransformPoint(leftFoot.position);
            initialHand = subject.transform.InverseTransformPoint(leftHand.position);
            previousAt = now;
            return;
        }

        float dt = (float)(now - previousAt);
        if (dt < 0.02f) return;
        if (dt > 0.1f) { previousAt = now; return; }
        Vector3 currentLeft = leftFoot.position;
        Vector3 currentRight = rightFoot.position;
        Vector3 leftDelta = Vector3.ProjectOnPlane(currentLeft - previousLeft, Vector3.up);
        Vector3 rightDelta = Vector3.ProjectOnPlane(currentRight - previousRight, Vector3.up);
        // During a walk at least one foot should be planted. Taking the slower
        // foot avoids misclassifying the deliberately moving swing foot.
        float slip = Mathf.Min(leftDelta.magnitude, rightDelta.magnitude) / dt;
        Vector3 plantedDelta = leftDelta.sqrMagnitude <= rightDelta.sqrMagnitude
            ? leftDelta : rightDelta;
        contactForwardSpeedSum += Vector3.Dot(plantedDelta / dt, subject.transform.forward);
        contactSlipSum += slip;
        maximumContactSlip = Mathf.Max(maximumContactSlip, slip);
        contactSamples++;

        float lateralOrder = Vector3.Dot(currentLeft - currentRight, subject.transform.right);
        if (lateralOrder > 0.08f) severeCrossings++;
        maximumFootTravel = Mathf.Max(maximumFootTravel,
            Vector3.Distance(initialLeft, subject.transform.InverseTransformPoint(currentLeft)));
        maximumHandTravel = Mathf.Max(maximumHandTravel,
            Vector3.Distance(initialHand, subject.transform.InverseTransformPoint(leftHand.position)));
        samples++;
        previousLeft = currentLeft;
        previousRight = currentRight;
        previousAt = now;

        if (now - startAt >= 3.5)
        {
            float facingDot = visualRoot != null
                ? Vector3.Dot(subject.transform.forward, visualRoot.forward) : -1f;
            float meanSlip = contactSamples > 0 ? contactSlipSum / contactSamples : float.PositiveInfinity;
            float meanForwardSlip = contactSamples > 0
                ? contactForwardSpeedSum / contactSamples : float.PositiveInfinity;
            float crossingRatio = samples > 0 ? severeCrossings / (float)samples : 1f;
            bool pass = facingDot > 0.98f && maximumFootTravel > 0.32f
                && maximumHandTravel > 0.08f && meanSlip < 0.55f && crossingRatio < 0.08f;
            var details = new StringBuilder();
            details.AppendLine("facingDot=" + F(facingDot));
            details.AppendLine("footTravelMetres=" + F(maximumFootTravel));
            details.AppendLine("handTravelMetres=" + F(maximumHandTravel));
            details.AppendLine("meanLowerFootSpeed=" + F(meanSlip));
            details.AppendLine("meanLowerFootForwardSpeed=" + F(meanForwardSlip));
            details.AppendLine("maximumLowerFootSpeed=" + F(maximumContactSlip));
            details.AppendLine("severeCrossingRatio=" + F(crossingRatio));
            details.AppendLine("samples=" + samples);
            details.AppendLine("subject=" + subject.name);
            Finish(pass, details.ToString());
        }
    }

    private static string F(float value) => value.ToString("F4", CultureInfo.InvariantCulture);

    private static void Finish(bool success, string details)
    {
        var report = new StringBuilder();
        report.AppendLine("SDU Qingdao gait audit");
        report.Append(details);
        if (!details.EndsWith("\n")) report.AppendLine();
        report.AppendLine("result=" + (success ? "PASS" : "FAIL"));
        string output = Path.GetFullPath(Path.Combine(Application.dataPath, "../Logs/GaitAudit.txt"));
        File.WriteAllText(output, report.ToString());
        if (success) Debug.Log(report.ToString()); else Debug.LogError(report.ToString());
        File.Delete(Marker);
        EditorApplication.update -= Tick;
        if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
        if (Application.isBatchMode) EditorApplication.delayCall += () => EditorApplication.Exit(success ? 0 : 2);
    }
}
#endif
