using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// Copies steam_appid.txt (dev app id 480) next to the player for Development desktop builds, so
/// SteamAPI.Init works when the build is started directly instead of from the Steam client.
/// Release builds are left alone: they must be launched by Steam with the game's own app id.
/// </summary>
internal sealed class SteamAppIdPostBuild : IPostprocessBuildWithReport
{
    public int callbackOrder => 0;

    public void OnPostprocessBuild(BuildReport report)
    {
        var target = report.summary.platform;
        bool desktop = target == BuildTarget.StandaloneWindows64 || target == BuildTarget.StandaloneWindows ||
                       target == BuildTarget.StandaloneLinux64 || target == BuildTarget.StandaloneOSX;
        if (!desktop || (report.summary.options & BuildOptions.Development) == 0) return;

        var source = Path.Combine(Path.GetDirectoryName(Application.dataPath), "steam_appid.txt");
        if (!File.Exists(source)) return;
        var dir = Path.GetDirectoryName(report.summary.outputPath);
        File.Copy(source, Path.Combine(dir, "steam_appid.txt"), true);
        Debug.Log("[Steam] copied steam_appid.txt to " + dir);
    }
}
