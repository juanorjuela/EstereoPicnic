using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

public static class WebGLBuildScript
{
    private const string OutputDir = "Builds/WebGL";

    [MenuItem("Tools/WebGL/Build WebGL")]
    public static void Build()
    {
        try
        {
            WebGLSetupScript.ApplyPlayerAndGraphicsSettings();

            string[] scenes = EditorBuildSettings.scenes
                .Where(s => s.enabled)
                .Select(s => s.path)
                .ToArray();

            if (scenes.Length == 0)
            {
                Debug.LogError("[WebGLBuildScript] No enabled scenes in EditorBuildSettings.");
                if (Application.isBatchMode) EditorApplication.Exit(1);
                return;
            }

            Debug.Log("[WebGLBuildScript] Building scenes: " + string.Join(", ", scenes));

            if (!Directory.Exists(OutputDir))
                Directory.CreateDirectory(OutputDir);

            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = OutputDir,
                target = BuildTarget.WebGL,
                options = BuildOptions.None
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary summary = report.summary;

            Debug.Log($"[WebGLBuildScript] Build result: {summary.result}, totalSize: {summary.totalSize} bytes, totalTime: {summary.totalTime}, errors: {summary.totalErrors}, warnings: {summary.totalWarnings}");

            if (summary.result != BuildResult.Succeeded)
            {
                if (Application.isBatchMode) EditorApplication.Exit(1);
                return;
            }

            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
        catch (Exception ex)
        {
            Debug.LogError("[WebGLBuildScript] Exception: " + ex);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            throw;
        }
    }
}
