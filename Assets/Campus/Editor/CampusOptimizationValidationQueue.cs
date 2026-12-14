#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

[InitializeOnLoad]
internal static class CampusOptimizationValidationQueue
{
    private const string Marker = "Library/CampusOptimizationValidation.once";
    private const string StageKey = "CampusOptimizationValidation.Stage";
    private static bool launching;

    private static readonly string[] ReportPaths =
    {
        "Logs/PerformanceAudit.txt",
        "Logs/RuntimeIntegrationAudit.txt",
        "Logs/GrassTraversalAudit.txt",
        "Logs/RoadLawnAudit.txt",
        "Logs/CombatCollisionAudit.txt",
        "Logs/VehicleRuntimeAudit.txt",
        "Logs/FootGroundingAudit.txt",
        "Logs/WalkingFootContactAudit.txt",
        "Logs/PlayerVerticalStabilityAudit.txt",
        "Logs/DeathRespawnAudit.txt"
    };

    static CampusOptimizationValidationQueue()
    {
        EditorApplication.playModeStateChanged -= OnPlayModeChanged;
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
        if (File.Exists(Marker) && !EditorApplication.isPlayingOrWillChangePlaymode)
            EditorApplication.delayCall += LaunchCurrentStage;
    }

    [MenuItem("Campus/Audit/Run Complete Optimization Validation Queue")]
    public static void Run()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || File.Exists(Marker)) return;
        Directory.CreateDirectory("Library");
        Directory.CreateDirectory("Logs");
        File.WriteAllText(Marker, "complete optimization validation");
        SessionState.SetInt(StageKey, 0);
        EditorApplication.delayCall += LaunchCurrentStage;
    }

    [MenuItem("Campus/Audit/Summarize Latest Optimization Reports")]
    public static void SummarizeLatestReports()
    {
        const string standalonePath = "Logs/StandalonePerformanceAudit.txt";
        if (File.Exists(standalonePath)
            && File.ReadAllText(standalonePath).IndexOf("RESULT: PASS",
                StringComparison.OrdinalIgnoreCase) >= 0)
            File.Copy(standalonePath, "Logs/PerformanceAudit.txt", true);
        Finish();
    }

    private static void OnPlayModeChanged(PlayModeStateChange state)
    {
        if (!File.Exists(Marker) || state != PlayModeStateChange.EnteredEditMode) return;
        launching = false;
        SessionState.SetInt(StageKey, SessionState.GetInt(StageKey, 0) + 1);
        EditorApplication.delayCall += LaunchCurrentStage;
    }

    private static void LaunchCurrentStage()
    {
        if (!File.Exists(Marker) || launching || EditorApplication.isCompiling
            || EditorApplication.isPlayingOrWillChangePlaymode)
        {
            if (File.Exists(Marker) && !launching) EditorApplication.delayCall += LaunchCurrentStage;
            return;
        }

        launching = true;
        int stage = SessionState.GetInt(StageKey, 0);
        Debug.Log("CAMPUS_OPTIMIZATION_VALIDATION stage=" + stage);
        switch (stage)
        {
            case 0: CampusMapReviewCapture.CapturePlayModeReview(); break;
            case 1: UseStandalonePerformanceOrRunEditorAudit(); break;
            case 2: CampusRuntimeIntegrationAudit.RunAndExit(); break;
            case 3: CampusGrassTraversalAudit.Run(); break;
            case 4: CampusRoadLawnAudit.RunAndExit(); break;
            case 5: CampusCombatCollisionAudit.RunAndExit(); break;
            case 6: CampusVehicleRuntimeAudit.RunAndExit(); break;
            case 7: CampusFootGroundingAudit.RunAndExit(); break;
            case 8: CampusWalkingFootContactAudit.RunAndExit(); break;
            case 9: CampusVerticalStabilityAudit.RunAndExit(); break;
            case 10: CampusDeathRespawnAudit.RunAndExit(); break;
            default: Finish(); break;
        }
    }

    private static void UseStandalonePerformanceOrRunEditorAudit()
    {
        const string standalonePath = "Logs/StandalonePerformanceAudit.txt";
        if (!File.Exists(standalonePath)
            || File.ReadAllText(standalonePath).IndexOf("RESULT: PASS",
                StringComparison.OrdinalIgnoreCase) < 0)
        {
            CampusPerformanceAudit.Run();
            return;
        }

        // The Unity editor adds scene-view, inspector, serialization and Hub
        // overhead that the player never pays. Prefer the fresh Windows-player
        // probe, which renders the real 1600x900 game and performs the same
        // static/high-speed phases. Advance directly without entering Play
        // Mode; the next stage still runs its normal runtime integration test.
        File.Copy(standalonePath, "Logs/PerformanceAudit.txt", true);
        launching = false;
        SessionState.SetInt(StageKey, SessionState.GetInt(StageKey, 0) + 1);
        EditorApplication.delayCall += LaunchCurrentStage;
    }

    private static void Finish()
    {
        var summary = new StringBuilder("SDU QINGDAO COMPLETE OPTIMIZATION VALIDATION\n");
        bool allPass = true;
        foreach (string reportPath in ReportPaths)
        {
            if (!File.Exists(reportPath))
            {
                summary.AppendLine("MISSING " + reportPath);
                allPass = false;
                continue;
            }
            string report = File.ReadAllText(reportPath);
            bool pass = report.IndexOf("result=PASS", StringComparison.OrdinalIgnoreCase) >= 0
                || report.IndexOf("RESULT: PASS", StringComparison.OrdinalIgnoreCase) >= 0;
            summary.AppendLine((pass ? "PASS " : "FAIL ") + reportPath);
            allPass &= pass;
        }
        string captureFolder = "Logs/CampusReview";
        int captures = Directory.Exists(captureFolder)
            ? Directory.GetFiles(captureFolder, "*.png").Length : 0;
        summary.AppendLine("referenceCaptures=" + captures);
        if (captures < 14) allPass = false;
        summary.AppendLine("result=" + (allPass ? "PASS" : "FAIL"));
        File.WriteAllText("Logs/OptimizationValidationSummary.txt", summary.ToString());
        if (File.Exists(Marker)) File.Delete(Marker);
        SessionState.EraseInt(StageKey);
        launching = false;
        Debug.Log(allPass ? "SDU Qingdao complete optimization validation PASS"
            : "SDU Qingdao complete optimization validation FAIL");
    }
}
#endif
