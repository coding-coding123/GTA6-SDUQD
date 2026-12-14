#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;

[InitializeOnLoad]
internal static class CampusOptimizationApply
{
    // Rebuilds the authored detail layer after performance settings change.
    private const string Marker = "Library/CampusOptimizationApply.once";

    static CampusOptimizationApply()
    {
        if (!File.Exists(Marker)) return;
        EditorApplication.delayCall += ApplyOnce;
    }

    [MenuItem("Campus/Map/Apply Performance-First Campus Optimization")]
    public static void ApplyFromMenu()
    {
        Directory.CreateDirectory("Library");
        File.WriteAllText(Marker, "apply campus optimization");
        ApplyOnce();
    }

    private static void ApplyOnce()
    {
        if (!File.Exists(Marker) || EditorApplication.isCompiling
            || EditorApplication.isPlayingOrWillChangePlaymode)
        {
            if (File.Exists(Marker)) EditorApplication.delayCall += ApplyOnce;
            return;
        }

        try
        {
            CampusMapRealismSetup.ApplyAndSave();
            CampusGameplayAreaSetup.Apply();
            CampusLandmarkDetailAudit.Run();
            Directory.CreateDirectory("Logs");
            File.WriteAllText("Logs/OptimizationApply.txt",
                "PASS: rebuilt performance-first west gate, Yuxian Square and library detail layer.\n"
                + "Removed artificial shrub/flower spheres and duplicate procedural library stairs.\n"
                + "Applied Balanced 55 m single-cascade shadows, 1100 m camera range and distance culling.\n");
        }
        catch (Exception exception)
        {
            Directory.CreateDirectory("Logs");
            File.WriteAllText("Logs/OptimizationApply.txt", "FAIL: " + exception);
            UnityEngine.Debug.LogException(exception);
        }
        finally
        {
            if (File.Exists(Marker)) File.Delete(Marker);
        }
    }
}
#endif
