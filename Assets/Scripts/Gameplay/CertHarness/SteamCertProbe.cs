// Read-side companion to CertHarness for Steam certification checks. GameDriver calls these
// methods with CallMethod; every argument and return value is a string (JSON for structured data).
//
//   SteamInfo()            environment: Steam state, device, runtime, resolution, language, input device, recorder
//   SteamCalls(afterSeq)   Steamworks calls the game made since afterSeq (see SteamCallRecorder)
//   UiSnapshot()           every visible text (with rendered size in screen pixels) and sprite
//   FrameTimes(afterSeq)   frame times in ms since afterSeq: "<lastSeq>;<ms>,<ms>,..."
//   SetKeyboardMouse(on)   "false" disables keyboard and mouse devices (controller-only checks)
//   SetLanguage(code)      switches the interface language, like relaunching with -language
//   ResetSteamStats()      app 480 test accounts only: clears achievements and stats
//
// Compiled only with CERT_HARNESS; added to the CertHarness object in Development builds.
#if CERT_HARNESS
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using TMPro;
using Unity.BossRoom.Gameplay.Steam;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Unity.BossRoom.CertHarness
{
    public sealed class SteamCertProbe : MonoBehaviour
    {
        const int k_FrameCapacity = 36000; // 10 minutes at 60 fps
        readonly float[] m_FrameMs = new float[k_FrameCapacity];
        long m_FrameSeq;

        [Serializable] public class Info
        {
            public bool recorderEnabled;
            public long recorderSeq;
            public bool steamRunning;
            public string steamStatus;
            public uint appId;
            public bool isSteamDeck;
            /// <summary>windows | proton | linux-native | macos | other</summary>
            public string runtime;
            public string os;
            public bool is64Bit;
            public int screenWidth;
            public int screenHeight;
            public bool fullScreen;
            public string qualityLevel;
            public string language;
            public string lastInputDevice;
            public string selected;
            public bool debugBuild;
            public bool launchedBySteam;
            public string installDir;
            public string exeDir;
            public bool xrEnabled;
            public int xrEyeWidth;
            public int xrEyeHeight;
            public long frameSeq;
        }

        [Serializable] class CallList { public List<SteamCall> calls; }
        [Serializable] public class TextItem { public string path; public string text; public float px; }
        [Serializable] public class SpriteItem { public string path; public string sprite; }
        [Serializable] class Snapshot { public int width; public int height; public List<TextItem> texts = new(); public List<SpriteItem> sprites = new(); }

        void Update()
        {
            m_FrameMs[m_FrameSeq % k_FrameCapacity] = Time.unscaledDeltaTime * 1000f;
            m_FrameSeq++;
        }

        public string SteamInfo()
        {
            var exeDir = System.IO.Path.GetDirectoryName(Application.dataPath)?.Replace('\\', '/') ?? "";
            var installDir = SteamPlatform.InstallDir.Replace('\\', '/');
            var info = new Info
            {
                recorderEnabled = SteamCallRecorder.Enabled,
                recorderSeq = SteamCallRecorder.LastSeq,
                steamRunning = SteamPlatform.IsRunning,
                steamStatus = SteamPlatform.Status,
                appId = SteamPlatform.AppId,
                isSteamDeck = SteamPlatform.IsOnSteamDeck,
                runtime = Runtime(),
                os = SystemInfo.operatingSystem,
                is64Bit = Environment.Is64BitProcess,
                screenWidth = Screen.width,
                screenHeight = Screen.height,
                fullScreen = Screen.fullScreen,
                qualityLevel = QualitySettings.names[QualitySettings.GetQualityLevel()],
                language = UiLocalizer.Language,
                lastInputDevice = InputDevices.LastUsed,
                selected = EventSystem.current != null && EventSystem.current.currentSelectedGameObject != null
                    ? EventSystem.current.currentSelectedGameObject.name : "",
                debugBuild = Debug.isDebugBuild,
                // UNVERIFIED: the Steam client sets SteamGameId for anything it launches, including non-Steam shortcuts.
                launchedBySteam = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SteamGameId")),
                installDir = installDir,
                exeDir = exeDir,
                xrEnabled = UnityEngine.XR.XRSettings.enabled,
                xrEyeWidth = UnityEngine.XR.XRSettings.enabled ? UnityEngine.XR.XRSettings.eyeTextureWidth : 0,
                xrEyeHeight = UnityEngine.XR.XRSettings.enabled ? UnityEngine.XR.XRSettings.eyeTextureHeight : 0,
                frameSeq = m_FrameSeq,
            };
            return JsonUtility.ToJson(info);
        }

        public string SteamCalls(string afterSeq) =>
            JsonUtility.ToJson(new CallList { calls = SteamCallRecorder.Since(ParseLong(afterSeq)) });

        public string FrameTimes(string afterSeq)
        {
            long from = Math.Max(ParseLong(afterSeq), m_FrameSeq - k_FrameCapacity);
            var sb = new StringBuilder();
            sb.Append(m_FrameSeq.ToString(CultureInfo.InvariantCulture)).Append(';');
            for (long i = from; i < m_FrameSeq; i++)
            {
                if (i > from) sb.Append(',');
                sb.Append(m_FrameMs[i % k_FrameCapacity].ToString("0.###", CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        public string UiSnapshot()
        {
            var snap = new Snapshot { width = Screen.width, height = Screen.height };
            foreach (var t in FindObjectsByType<TMP_Text>(FindObjectsSortMode.None))
            {
                if (!Visible(t, t.color.a)) continue;
                var text = t.GetParsedText();
                if (string.IsNullOrWhiteSpace(text)) continue;
                snap.texts.Add(new TextItem { path = PathOf(t.transform), text = text, px = RenderedPx(t.rectTransform, t.canvas, t.fontSize) });
            }
            foreach (var t in FindObjectsByType<Text>(FindObjectsSortMode.None))
            {
                if (!Visible(t, t.color.a) || string.IsNullOrWhiteSpace(t.text)) continue;
                float size = t.resizeTextForBestFit ? t.cachedTextGenerator.fontSizeUsedForBestFit : t.fontSize;
                snap.texts.Add(new TextItem { path = PathOf(t.transform), text = t.text, px = RenderedPx(t.rectTransform, t.canvas, size) });
            }
            foreach (var img in FindObjectsByType<Image>(FindObjectsSortMode.None))
            {
                if (img.sprite == null || !Visible(img, img.color.a)) continue;
                snap.sprites.Add(new SpriteItem { path = PathOf(img.transform), sprite = img.sprite.name });
            }
            return JsonUtility.ToJson(snap);
        }

        public string SetKeyboardMouse(string enabled)
        {
            bool on = enabled == "true";
            foreach (var device in new InputDevice[] { Keyboard.current, Mouse.current })
            {
                if (device == null) continue;
                if (on) InputSystem.EnableDevice(device); else InputSystem.DisableDevice(device);
            }
            return on ? "enabled" : "disabled";
        }

        public string SetLanguage(string code) => UiLocalizer.SetLanguage(code);

        public string ResetSteamStats() => SteamPlatform.ResetStatsAndAchievements() ? "reset" : "not reset (Steam not running)";

        // ---- helpers ----

        static bool Visible(Graphic g, float alpha)
        {
            if (!g.isActiveAndEnabled || alpha < 0.05f) return false;
            var canvas = g.canvas;
            if (canvas == null || !canvas.isActiveAndEnabled) return false;
            for (var t = g.transform; t != null; t = t.parent)
                if (t.TryGetComponent(out CanvasGroup cg) && cg.alpha < 0.05f) return false;
            var corners = new Vector3[4];
            g.rectTransform.GetWorldCorners(corners);
            Camera cam = canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            Vector2 a = RectTransformUtility.WorldToScreenPoint(cam, corners[0]);
            Vector2 b = RectTransformUtility.WorldToScreenPoint(cam, corners[2]);
            return b.x > 0 && b.y > 0 && a.x < Screen.width && a.y < Screen.height;
        }

        /// <summary>Font size (em height) in screen pixels: the local font size projected to the screen.</summary>
        static float RenderedPx(RectTransform rt, Canvas canvas, float fontSize)
        {
            Camera cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            Vector2 a = RectTransformUtility.WorldToScreenPoint(cam, rt.TransformPoint(Vector3.zero));
            Vector2 b = RectTransformUtility.WorldToScreenPoint(cam, rt.TransformPoint(new Vector3(0, fontSize, 0)));
            return Mathf.Round(Vector2.Distance(a, b) * 10f) / 10f;
        }

        static string PathOf(Transform t)
        {
            var names = new List<string>();
            for (; t != null; t = t.parent) names.Add(t.name);
            names.Reverse();
            return "/" + string.Join("/", names);
        }

        static long ParseLong(string s) => long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;

        static string Runtime()
        {
#if UNITY_STANDALONE_LINUX
            return "linux-native";
#elif UNITY_STANDALONE_OSX
            return "macos";
#elif UNITY_STANDALONE_WIN
            return IsWine() ? "proton" : "windows";
#else
            return "other";
#endif
        }

#if UNITY_STANDALONE_WIN
        [DllImport("kernel32", CharSet = CharSet.Ansi)] static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32", CharSet = CharSet.Ansi)] static extern IntPtr GetProcAddress(IntPtr module, string proc);

        /// <summary>Proton is Wine: Wine's ntdll exports wine_get_version, Windows' does not.</summary>
        static bool IsWine()
        {
            try
            {
                var ntdll = GetModuleHandle("ntdll.dll");
                return ntdll != IntPtr.Zero && GetProcAddress(ntdll, "wine_get_version") != IntPtr.Zero;
            }
            catch { return false; }
        }
#endif
    }
}
#endif
