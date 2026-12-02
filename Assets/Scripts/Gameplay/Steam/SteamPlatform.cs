// The only file in Boss Room that touches Steamworks.NET. Everything else calls SteamPlatform,
// which degrades to no-ops (and records ok=false) when:
//   - the Steamworks.NET package is not installed (STEAMWORKS_NET undefined),
//   - the platform is not desktop standalone (PS5, Android, ...),
//   - or Steam is not running / SteamAPI.Init fails.
// Dev app id: 480 (Valve's public test app "Spacewar"), from steam_appid.txt next to the
// executable (project root in the Editor). Replace with Boss Room's own app id for release.
//
// UNVERIFIED: written without a Unity install or a Steam client on the authoring machine. API
// signatures were checked against the Steamworks.NET 2024.8.0 sources (Steamworks SDK 1.60). SDK 1.61+ removed
// SteamUserStats.RequestCurrentStats; delete that call if you move to a newer package.
#if STEAMWORKS_NET && !DISABLESTEAMWORKS && (UNITY_STANDALONE_WIN || UNITY_STANDALONE_LINUX || UNITY_STANDALONE_OSX)
#define BR_STEAM
#endif
using System;
using System.IO;
using System.Linq;
using UnityEngine;
#if BR_STEAM
using Steamworks;
#endif

namespace Unity.BossRoom.Gameplay.Steam
{
    public static class SteamPlatform
    {
        public const uint DevAppId = 480;

        /// <summary>True once SteamAPI.Init succeeded. False on every platform without Steam.</summary>
        public static bool IsRunning { get; private set; }

        /// <summary>Why Steam is not running, for logs and the cert probe.</summary>
        public static string Status { get; private set; } = "not initialised";

        public static bool IsOnSteamDeck
        {
            get
            {
#if BR_STEAM
                if (IsRunning) return SteamUtils.IsSteamRunningOnSteamDeck();
#endif
                return false;
            }
        }

        public static uint AppId
        {
            get
            {
#if BR_STEAM
                if (IsRunning) return SteamUtils.GetAppID().m_AppId;
#endif
                return 0;
            }
        }

        /// <summary>Steam's language for this game (e.g. "english", "french"), or "" without Steam.</summary>
        public static string GameLanguage
        {
            get
            {
#if BR_STEAM
                if (IsRunning) return SteamApps.GetCurrentGameLanguage();
#endif
                return "";
            }
        }

        /// <summary>Where Steam installed this app id, or "" (always "" for a dev build run with steam_appid.txt).</summary>
        public static string InstallDir
        {
            get
            {
#if BR_STEAM
                if (IsRunning && SteamApps.GetAppInstallDir(SteamUtils.GetAppID(), out var dir, 1024) > 0) return dir;
#endif
                return "";
            }
        }

        // ---- lifecycle (driven by SteamManager) ----

        internal static void Init()
        {
            if (IsRunning) return;
#if BR_STEAM
            if (Application.isEditor && !File.Exists("steam_appid.txt"))
            {
                Status = "no steam_appid.txt in the project root";
                return;
            }
            try
            {
                if (!Packsize.Test()) { Status = "Steamworks.NET packsize mismatch for this platform"; return; }
                IsRunning = SteamAPI.Init();
                Status = IsRunning ? "running" : "SteamAPI.Init failed (is the Steam client running and logged in?)";
            }
            catch (DllNotFoundException e)
            {
                IsRunning = false;
                Status = "steam_api library missing: " + e.Message;
            }
            if (IsRunning)
            {
                SteamUserStats.RequestCurrentStats(); // SDK 1.60 needs this before achievements/stats work
                InitSteamInput();
            }
#else
            Status = "Steamworks not compiled for this platform";
#endif
            Debug.Log("[Steam] " + Status);
        }

        internal static void RunCallbacks()
        {
#if BR_STEAM
            if (IsRunning) SteamAPI.RunCallbacks();
            // Action set handles read 0 until Steam Input has run a frame after Init: retry the pending set.
            if (s_SteamInputUp && s_PendingActionSet != null)
            {
                SteamInput.RunFrame();
                var pending = s_PendingActionSet;
                s_PendingActionSet = null;
                ActivateActionSet(pending);
            }
#endif
        }

        internal static void Shutdown()
        {
#if BR_STEAM
            if (!IsRunning) return;
            if (s_SteamInputUp) SteamInput.Shutdown();
            SteamAPI.Shutdown();
            IsRunning = false;
            Status = "shut down";
#endif
        }

        // ---- achievements, stats, leaderboards ----

        public static void UnlockAchievement(string apiName)
        {
            bool ok = false;
#if BR_STEAM
            if (IsRunning) ok = SteamUserStats.SetAchievement(apiName);
#endif
            SteamCallRecorder.Record("achievement", apiName, ok);
        }

        public static void AddToStat(string statName, int delta)
        {
            bool ok = false;
            int value = delta;
#if BR_STEAM
            if (IsRunning && SteamUserStats.GetStat(statName, out int current))
            {
                value = current + delta;
                ok = SteamUserStats.SetStat(statName, value);
            }
#endif
            SteamCallRecorder.Record("stat", statName, ok, value.ToString());
        }

        /// <summary>Sends pending achievement and stat changes to Steam.</summary>
        public static void StoreStats()
        {
            if (CertFaultPoint.On("StatsNotStored")) return;
            bool ok = false;
#if BR_STEAM
            if (IsRunning) ok = SteamUserStats.StoreStats();
#endif
            SteamCallRecorder.Record("stats-store", "", ok);
        }

        /// <summary>Finds the leaderboard, then uploads the score (keep best). Asynchronous on Steam.</summary>
        public static void UploadLeaderboardScore(string leaderboard, int score)
        {
#if BR_STEAM
            if (IsRunning)
            {
                var call = SteamUserStats.FindLeaderboard(leaderboard);
                SteamCallRecorder.Record("leaderboard-find", leaderboard, true);
                s_FindResult ??= CallResult<LeaderboardFindResult_t>.Create();
                s_FindResult.Set(call, (result, ioFailure) =>
                {
                    bool found = !ioFailure && result.m_bLeaderboardFound != 0;
                    bool ok = found && SteamUserStats.UploadLeaderboardScore(result.m_hSteamLeaderboard,
                        ELeaderboardUploadScoreMethod.k_ELeaderboardUploadScoreMethodKeepBest, score, null, 0)
                        .m_SteamAPICall != 0;
                    SteamCallRecorder.Record("leaderboard-upload", leaderboard, ok, score.ToString());
                });
                return;
            }
#endif
            SteamCallRecorder.Record("leaderboard-find", leaderboard, false);
        }

        /// <summary>Test setup only (app 480 test accounts): clears stats and achievements so unlocks can be seen again.</summary>
        public static bool ResetStatsAndAchievements()
        {
#if BR_STEAM
            if (IsRunning) return SteamUserStats.ResetAllStats(true);
#endif
            return false;
        }

        // ---- Steam Cloud ----

        /// <summary>
        /// Writes a save file. Steam Auto-Cloud syncs the files under <see cref="CloudRoot"/>
        /// (persistentDataPath/SteamCloud), which is the path registered in Steamworks; the same bytes
        /// also go to ISteamRemoteStorage when Steam is running.
        /// </summary>
        public static void WriteCloudFile(string fileName, byte[] bytes)
        {
            bool outside = CertFaultPoint.On("CloudSaveOutsidePath");
            string dir = outside ? Application.persistentDataPath : CloudRoot;
            string path = Path.Combine(dir, fileName);
            bool ok;
            try
            {
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(path, bytes);
                ok = true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Steam] cloud save failed: " + e.Message);
                ok = false;
            }
            SteamCallRecorder.Record("cloud-write", RelativeToPersistent(path), ok, bytes.Length.ToString());
            if (outside) return;
#if BR_STEAM
            if (IsRunning)
            {
                bool remoteOk = SteamRemoteStorage.FileWrite(fileName, bytes, bytes.Length);
                SteamCallRecorder.Record("cloud-write", "remote:" + fileName, remoteOk, bytes.Length.ToString());
            }
#endif
        }

        public const string CloudFolder = "SteamCloud";
        public static string CloudRoot => Path.Combine(Application.persistentDataPath, CloudFolder);

        static string RelativeToPersistent(string path)
        {
            var root = Application.persistentDataPath.Replace('\\', '/').TrimEnd('/') + "/";
            var p = path.Replace('\\', '/');
            return p.StartsWith(root, StringComparison.Ordinal) ? p.Substring(root.Length) : p;
        }

        // ---- on-screen keyboard ----

        /// <summary>
        /// Opens Steam's floating on-screen keyboard over a text field (Steam Deck, Big Picture).
        /// The keyboard types straight into the focused field, so no callback is needed.
        /// </summary>
        public static void ShowFloatingKeyboard(string fieldName, Rect screenRect)
        {
            bool ok = false;
#if BR_STEAM
            if (IsRunning)
            {
                // Steam wants top-left origin; Unity screen space is bottom-left.
                int x = Mathf.RoundToInt(screenRect.x);
                int y = Mathf.RoundToInt(Screen.height - screenRect.yMax);
                ok = SteamUtils.ShowFloatingGamepadTextInput(
                    EFloatingGamepadTextInputMode.k_EFloatingGamepadTextInputModeModeSingleLine,
                    x, y, Mathf.RoundToInt(screenRect.width), Mathf.RoundToInt(screenRect.height));
            }
#endif
            SteamCallRecorder.Record("osk", fieldName, ok);
        }

        // ---- Steam Input ----

        static bool s_SteamInputUp;
        static string s_PendingActionSet;
        static int s_ActionSetRetries;
        public const string MenuActionSet = "menu_controls"; // Spacewar (app 480) action set names
        public const string GameActionSet = "ship_controls";

        static void InitSteamInput()
        {
            if (CertFaultPoint.On("SteamInputSkipped")) return;
            // Escape hatch if Steam Input hides the pad from Unity's Input System on some setup.
            if (Environment.GetCommandLineArgs().Contains("-noSteamInput")) return;
            bool ok = false;
#if BR_STEAM
            ok = SteamInput.Init(false);
            s_SteamInputUp = ok;
#endif
            SteamCallRecorder.Record("steam-input-init", "", ok);
        }

        /// <summary>Tells Steam Input which action set is live (menus or gameplay), for every controller.</summary>
        public static void ActivateActionSet(string actionSet)
        {
            if (!s_SteamInputUp) return;
            bool ok = false;
#if BR_STEAM
            var handle = SteamInput.GetActionSetHandle(actionSet);
            if (handle.m_InputActionSetHandle != 0)
            {
                SteamInput.ActivateActionSet(new InputHandle_t(Constants.STEAM_INPUT_HANDLE_ALL_CONTROLLERS), handle);
                ok = true;
            }
            else if (s_ActionSetRetries++ < 120)
            {
                s_PendingActionSet = actionSet; // not ready yet: RunCallbacks retries next frame
                return;
            }
#endif
            SteamCallRecorder.Record("action-set", actionSet, ok);
        }

#if BR_STEAM
        static CallResult<LeaderboardFindResult_t> s_FindResult;
#endif
    }
}
