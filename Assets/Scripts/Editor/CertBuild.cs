using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// Cert-verification builds: a Development player with the CERT_HARNESS define added for this build only
/// (ProjectSettings are left as they were). Batch mode:
///   Unity -batchmode -quit -projectPath . -buildTarget OSXUniversal -executeMethod CertBuild.Mac   -logFile -
///   Unity -batchmode -quit -projectPath . -buildTarget Win64         -executeMethod CertBuild.Windows
///   Unity -batchmode -quit -projectPath . -buildTarget Linux64       -executeMethod CertBuild.Linux
///   Unity -batchmode -quit -projectPath . -buildTarget PS5           -executeMethod CertBuild.PS5
/// Output: Builds/Cert/&lt;platform&gt;/. Optional: -certOut &lt;dir&gt; overrides the folder;
/// -certBackend Mono builds desktop targets with Mono for this build only (an editor without the IL2CPP module).
/// </summary>
internal static class CertBuild
{
    const string k_Define = "CERT_HARNESS";

    [MenuItem("Boss Room/Cert Builds/macOS (Development + CERT_HARNESS)")]
    public static void Mac() => Build(BuildTarget.StandaloneOSX, "macOS", "BossRoomCert.app");

    [MenuItem("Boss Room/Cert Builds/Windows (Development + CERT_HARNESS)")]
    public static void Windows() => Build(BuildTarget.StandaloneWindows64, "Windows", "BossRoomCert.exe");

    [MenuItem("Boss Room/Cert Builds/Linux (Development + CERT_HARNESS)")]
    public static void Linux() => Build(BuildTarget.StandaloneLinux64, "Linux", "BossRoom.x86_64");

    [MenuItem("Boss Room/Cert Builds/PS5 (Development + CERT_HARNESS)")]
    public static void PS5() => Build(BuildTarget.PS5, "PS5", "BossRoomCert");

    /// <summary>Compile-only check for the current target with CERT_HARNESS on (no player output).</summary>
    public static void CompileCheck()
    {
        var target = EditorUserBuildSettings.activeBuildTarget;
        var dir = Path.Combine(Path.GetTempPath(), "bossroom-cert-compile");
        var result = UnityEditor.Build.Player.PlayerBuildInterface.CompilePlayerScripts(
            new UnityEditor.Build.Player.ScriptCompilationSettings
            {
                target = target,
                group = BuildPipeline.GetBuildTargetGroup(target),
                options = UnityEditor.Build.Player.ScriptCompilationOptions.DevelopmentBuild,
                extraScriptingDefines = new[] { k_Define },
            }, dir);
        bool ok = result.assemblies != null && result.assemblies.Count > 0;
        Debug.Log($"[CertBuild] compile check {target}: {(ok ? "OK" : "FAILED")} ({result.assemblies?.Count ?? 0} assemblies)");
        if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
    }

    static void Build(BuildTarget target, string platform, string file)
    {
        var outDir = ArgValue("-certOut") ?? Path.Combine(Path.GetDirectoryName(Application.dataPath), "Builds", "Cert", platform);
        Directory.CreateDirectory(outDir);

        var scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
        var options = new BuildPlayerOptions
        {
            scenes = scenes,
            target = target,
            targetGroup = BuildPipeline.GetBuildTargetGroup(target),
            locationPathName = Path.Combine(outDir, file),
            options = BuildOptions.Development,
            extraScriptingDefines = new[] { k_Define },
        };

        var named = UnityEditor.Build.NamedBuildTarget.FromBuildTargetGroup(options.targetGroup);
        var oldBackend = PlayerSettings.GetScriptingBackend(named);
        bool mono = string.Equals(ArgValue("-certBackend"), "Mono", StringComparison.OrdinalIgnoreCase) && target != BuildTarget.PS5;
        if (mono) PlayerSettings.SetScriptingBackend(named, ScriptingImplementation.Mono2x);

        Debug.Log($"[CertBuild] {platform}: {scenes.Length} scenes -> {options.locationPathName}{(mono ? " (Mono)" : "")}");
        BuildReport report;
        try { report = BuildPipeline.BuildPlayer(options); }
        finally { if (mono) PlayerSettings.SetScriptingBackend(named, oldBackend); }
        var s = report.summary;
        Debug.Log($"[CertBuild] {platform}: {s.result}, {s.totalErrors} errors, {s.totalWarnings} warnings, {s.totalSize} bytes, {s.totalTime}");
        if (Application.isBatchMode) EditorApplication.Exit(s.result == BuildResult.Succeeded ? 0 : 1);
    }

    static string ArgValue(string name)
    {
        var args = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
