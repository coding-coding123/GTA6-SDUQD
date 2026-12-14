using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

public static class CampusWindowsBuild
{
    private const string OutputDirectory = @"D:\CG_HW\GTA6-SDUQD-Build";
    private const string ExecutableName = "GTA6-SDUQD.exe";
    private const string ReportPath = "Logs/WindowsBuildReport.txt";

    [MenuItem("Campus/Build/Windows 64-bit", priority = 500)]
    public static void BuildWindows64()
    {
        Directory.CreateDirectory(OutputDirectory);
        Directory.CreateDirectory(Path.GetDirectoryName(ReportPath) ?? "Logs");

        PlayerSettings.defaultScreenWidth = 1600;
        PlayerSettings.defaultScreenHeight = 900;
        PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
        PlayerSettings.resizableWindow = false;

        string[] scenes = EditorBuildSettings.scenes
            .Where(scene => scene.enabled)
            .Select(scene => scene.path)
            .ToArray();

        if (scenes.Length == 0)
            throw new InvalidOperationException("No enabled scene is present in Build Settings.");

        string executablePath = Path.Combine(OutputDirectory, ExecutableName);
        BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = scenes,
            locationPathName = executablePath,
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.None
        });

        BuildSummary summary = report.summary;
        string text =
            $"result={summary.result}{Environment.NewLine}" +
            $"output={summary.outputPath}{Environment.NewLine}" +
            $"platform={summary.platform}{Environment.NewLine}" +
            $"scenes={string.Join(",", scenes)}{Environment.NewLine}" +
            $"resolution={PlayerSettings.defaultScreenWidth}x{PlayerSettings.defaultScreenHeight}{Environment.NewLine}" +
            $"totalSizeBytes={summary.totalSize}{Environment.NewLine}" +
            $"totalTime={summary.totalTime}{Environment.NewLine}" +
            $"errors={summary.totalErrors}{Environment.NewLine}" +
            $"warnings={summary.totalWarnings}{Environment.NewLine}";

        File.WriteAllText(ReportPath, text);
        AssetDatabase.SaveAssets();

        if (summary.result != BuildResult.Succeeded)
            throw new BuildFailedException($"Windows build failed. See {ReportPath}.");

        Debug.Log($"CAMPUS_WINDOWS_BUILD PASS output={executablePath} size={summary.totalSize}");
    }
}
