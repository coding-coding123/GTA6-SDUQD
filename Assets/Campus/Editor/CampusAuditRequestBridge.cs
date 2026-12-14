#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEngine;

// Small file-based bridge used by automated project validation. It avoids
// fragile menu-coordinate automation and is editor-only, so it has no runtime
// cost in the shipped game. Write one command to Library/CampusAudit.request;
// the bridge consumes it when the editor is idle.
[InitializeOnLoad]
internal static class CampusAuditRequestBridge
{
    private const string RequestPath = "Library/CampusAudit.request";
    private const string StatusPath = "Logs/AuditRequestStatus.txt";
    private static double nextPoll;

    static CampusAuditRequestBridge()
    {
        EditorApplication.update -= Poll;
        EditorApplication.update += Poll;
    }

    private static void Poll()
    {
        if (EditorApplication.timeSinceStartup < nextPoll) return;
        nextPoll = EditorApplication.timeSinceStartup + 0.75;
        if (!File.Exists(RequestPath) || EditorApplication.isCompiling
            || EditorApplication.isPlayingOrWillChangePlaymode) return;

        string command = File.ReadAllText(RequestPath).Trim().ToLowerInvariant();
        File.Delete(RequestPath);
        Directory.CreateDirectory("Logs");
        File.WriteAllText(StatusPath, $"START command={command} time={DateTime.Now:O}\n");
        try
        {
            switch (command)
            {
                case "performance": CampusPerformanceAudit.Run(); break;
                case "runtime": CampusRuntimeIntegrationAudit.RunAndExit(); break;
                case "grass": CampusGrassTraversalAudit.Run(); break;
                case "road": CampusRoadLawnAudit.RunAndExit(); break;
                case "combat": CampusCombatCollisionAudit.RunAndExit(); break;
                case "vehicle": CampusVehicleRuntimeAudit.RunAndExit(); break;
                case "footing": CampusFootGroundingAudit.RunAndExit(); break;
                case "walking": CampusWalkingFootContactAudit.RunAndExit(); break;
                case "stability": CampusVerticalStabilityAudit.RunAndExit(); break;
                case "death": CampusDeathRespawnAudit.RunAndExit(); break;
                case "capture": CampusMapReviewCapture.CapturePlayModeReview(); break;
                case "gate": WestGateEvidenceAudit.Run(); break;
                case "gate_runtime": WestGateRuntimeAudit.RunAndExit(); break;
                case "apply": CampusMapRealismSetup.ApplyAndSave(); break;
                case "full": CampusOptimizationValidationQueue.Run(); break;
                case "summary": CampusOptimizationValidationQueue.SummarizeLatestReports(); break;
                case "build": CampusWindowsBuild.BuildWindows64(); break;
                default: throw new ArgumentException("Unknown campus audit command: " + command);
            }
        }
        catch (Exception exception)
        {
            File.AppendAllText(StatusPath, "FAIL " + exception + "\n");
            Debug.LogException(exception);
        }
    }
}
#endif
