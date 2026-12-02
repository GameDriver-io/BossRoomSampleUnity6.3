// Certification test harness: deliberate, switchable faults for verifying an automated
// platform-certification test suite against this game.
//
// Why: a cert test is only trustworthy if it is seen to PASS on a clean build and FAIL when
// the behaviour it checks is broken. Each switch below breaks exactly one behaviour and
// nothing else. The mapping from switch to certification test lives outside this repo.
//
// Compiled only when the CERT_HARNESS scripting define is set, and active only in
// Development builds (or the Editor). A release build never contains it.
//
// Driven by GameDriver at runtime, no rebuild per fault:
//   CallMethod("//*[@name='CertHarness']/fn:component('Unity.BossRoom.CertHarness.CertHarness')",
//              "Enable", new object[] { "CancelConfirms" })
//   ... "ResetAll", null      ... "Active", null      ... "StartOfflineHost", null
//
// Faults that act during boot (SteamInputSkipped, BootErrorDialog, ...) can also be switched on
// from the command line: -certFault A,B (or the CERT_FAULT environment variable).
// Steam read-side methods (Steamworks call recorder, UI snapshot, frame times) are on the
// SteamCertProbe component of the same object.
#if CERT_HARNESS
using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using Unity.BossRoom.ConnectionManagement;
using Unity.BossRoom.Gameplay.Steam;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Unity.BossRoom.CertHarness
{
    public sealed class CertHarness : MonoBehaviour
    {
        /// <summary>Every switch the harness knows. Names describe the fault, never a test id.</summary>
        public static readonly string[] Faults =
        {
            "CancelConfirms",   // UI cancel (Circle / buttonEast) activates the selected item, like confirm
            "HudOffCentre",     // no HUD safe-area inset: the stock layout, action bar against the screen edge
            "ResetOnResume",    // after resuming from suspend/rest, the main menu is gone
            "ShakePrompt",      // an on-screen prompt tells the player to shake the controller
            "StallOnSuspend",   // main thread blocks when the app is suspended (unverified on kit; see PS5_CERT_BUILD.md)

            // Steam (see STEAM_CERT_BUILD.md)
            "KeyboardGlyphOnGamepad", // a keyboard key prompt and key sprite stay on screen while the player uses a controller
            "TextFieldSkipsKeyboard", // focusing a text field no longer opens Steam's on-screen keyboard
            "TinyText",               // a 7 px label is shown on screen
            "UnsupportedOsDialog",    // a "this operating system is not supported" warning is shown
            "FrameRateDrop",          // the main thread sleeps 60 ms every frame (about 14 fps)
            "AchievementNeverFires",  // defeating the boss no longer unlocks its achievement
            "CloudSaveOutsidePath",   // the profile save is written outside the Steam Cloud folder
            "MissingTranslation",     // one French menu label shows its missing-key marker
            "CrashOnQuit",            // the process crashes while quitting
            "CrashDuringPlay",        // the process crashes after 90 s in the dungeon
            "UnsupportedResolution",  // the game switches to a 1024x768 window
            "MenuUnreachableByPad",   // the Change Profile button can't be reached with controller navigation
            "StatsNotStored",         // stat and achievement changes are never sent to Steam (StoreStats skipped)
            "SteamInputSkipped",      // Steam Input is never initialised (boot-time: use -certFault)
            "BlockedOnSteamOs",       // under Proton or native Linux, starting a game fails as if anti-cheat refused
            "BootErrorDialog",        // the main menu is replaced by a missing-runtime error, as on a machine without a redistributable
            "JoinAlwaysFails",        // every attempt to join someone else's game is dropped while connecting
        };

        const string ActionBarName = "Hero Action Bar";
        const string MainMenuMarkerName = "Session Start Button"; // proven by the GameDriver suite
        const int StallSeconds = 8;
        const string ProfileButtonName = "Profile Button";
        const float CrashAfterSecondsInGame = 90f;

        static CertHarness s_Instance;
        readonly HashSet<string> m_Active = new HashSet<string>(StringComparer.Ordinal);
        // Safe-area inset of the in-game HUD canvas (see UpdateHudSafeArea).
        const float HudSafeFraction = 0.88f;
        Canvas m_InsetCanvas;
        readonly Dictionary<RectTransform, (Vector3 position, Vector3 scale)> m_Inset = new Dictionary<RectTransform, (Vector3, Vector3)>();
        GameObject m_PromptCanvas;
        GameObject m_HiddenMenuRoot;
        readonly Dictionary<string, GameObject> m_Overlays = new Dictionary<string, GameObject>(StringComparer.Ordinal);
        readonly Dictionary<Selectable, UnityEngine.UI.Navigation> m_BlockedNav = new Dictionary<Selectable, UnityEngine.UI.Navigation>();
        GameObject m_BootHiddenMenuRoot;
        Vector2Int? m_ResolutionBefore;
        FullScreenMode m_ModeBefore;
        float m_InGameSince = -1f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap()
        {
            if (!Debug.isDebugBuild && !Application.isEditor) return;
            if (s_Instance != null) return;
            var go = new GameObject("CertHarness");
            DontDestroyOnLoad(go);
            s_Instance = go.AddComponent<CertHarness>();
            go.AddComponent<SteamCertProbe>();
            foreach (var f in CertFaultPoint.LaunchFaults()) s_Instance.Enable(f);
            CertFaultPoint.Active = f => s_Instance != null && s_Instance.m_Active.Contains(f);
            Application.quitting += OnQuitting;
            // Automation drives input while the window may not be focused (lab runs, desktop rehearsal); the Input
            // System default disables devices on focus loss, which silently drops every injected press.
            if (!Application.isEditor) InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            // Expected negative checks (a wait that must expire) are logged as errors by the agent; the on-screen
            // Development Console would cover the game and the evidence screenshots. Errors still reach the player log.
            Debug.developerConsoleEnabled = false;
            Debug.developerConsoleVisible = false;
            Debug.Log("[CertHarness] ready; faults: " + string.Join(",", Faults));
        }

        static void OnQuitting()
        {
            if (s_Instance == null || !s_Instance.m_Active.Contains("CrashOnQuit")) return;
            Debug.Log("[CertHarness] crashing on quit");
            UnityEngine.Diagnostics.Utils.ForceCrash(UnityEngine.Diagnostics.ForcedCrashCategory.AccessViolation);
        }

        // ---- GameDriver entry points (string args and returns only: the agent serializes primitives) ----

        public string Enable(string fault)
        {
            if (Array.IndexOf(Faults, fault) < 0) return "unknown fault: " + fault;
            m_Active.Add(fault);
            if (fault == "ShakePrompt") ShowShakePrompt(true);
            ApplySteamFault(fault);
            Debug.Log("[CertHarness] enabled " + fault);
            return Active();
        }

        public string Disable(string fault)
        {
            m_Active.Remove(fault);
            Undo(fault);
            return Active();
        }

        /// <summary>Turns every fault off and undoes its visible effects.</summary>
        public string ResetAll()
        {
            foreach (var f in m_Active.ToArray()) Undo(f);
            m_Active.Clear();
            Debug.Log("[CertHarness] reset");
            return Active();
        }

        public string Active() => string.Join(",", m_Active.OrderBy(f => f));

        /// <summary>
        /// Hosts a solo game over direct IP, with no Unity Gaming Services sign-in or session.
        /// A devkit run should not depend on cloud services being reachable from the lab network.
        /// </summary>
        public string StartOfflineHost()
        {
            var cm = FindFirstObjectByType<ConnectionManager>();
            if (cm == null) return "no ConnectionManager";
            if (BlockedHere()) { ShowAntiCheatError(); return "blocked"; }
            cm.StartHostIp("CertRunner", "127.0.0.1", 9998);
            return "starting";
        }

        /// <summary>
        /// Returns the game to the main menu with no popup open, from any screen. Test setup between fixtures
        /// (one game process serves a whole run), not a fault. From a game: shuts the session down, which loads
        /// the main menu; call again once it's there to clear popups. Returns "main menu" when done.
        /// </summary>
        public string ReturnToMainMenu()
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            if (scene != "MainMenu")
            {
                var cm = FindFirstObjectByType<ConnectionManager>();
                if (cm == null) return "no ConnectionManager";
                cm.RequestShutdown();
                return "leaving " + scene;
            }
            foreach (var m in FindObjectsByType<Unity.BossRoom.Gameplay.UI.SessionUIMediator>(FindObjectsSortMode.None)) m.Hide();
            foreach (var m in FindObjectsByType<Unity.BossRoom.Gameplay.UI.IPUIMediator>(FindObjectsSortMode.None)) m.Hide();
            foreach (var m in FindObjectsByType<Unity.BossRoom.Gameplay.UI.UIProfileSelector>(FindObjectsSortMode.None)) m.Hide();
            foreach (var m in FindObjectsByType<Unity.BossRoom.Gameplay.UI.PopupPanel>(FindObjectsSortMode.None))
                if (m.gameObject.activeInHierarchy) m.Hide();
            foreach (var c in FindObjectsByType<Unity.BossRoom.Gameplay.UI.UISettingsCanvas>(FindObjectsSortMode.None))
                c.SendMessage("DisablePanels", SendMessageOptions.DontRequireReceiver);
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
            return "main menu";
        }

        /// <summary>Faults switched on from the command line (-certFault / CERT_FAULT) at boot, comma separated.</summary>
        public string LaunchFaults() => string.Join(",", CertFaultPoint.LaunchFaults());

        /// <summary>Gives UI focus to the named object, so a gamepad confirm/cancel acts on it. Test setup, not a fault.</summary>
        public string Select(string objectName)
        {
            var go = GameObject.Find(objectName);
            if (go == null || EventSystem.current == null) return "not found: " + objectName;
            EventSystem.current.SetSelectedGameObject(go);
            return "selected";
        }

        // ---- fault behaviour ----

        void Update()
        {
            if (m_Active.Contains("CancelConfirms")) CancelActsAsConfirm();
            UpdateHudSafeArea(!m_Active.Contains("HudOffCentre"));
            UpdateSteamFaults();
        }

        void CancelActsAsConfirm()
        {
            var pad = Gamepad.current;
            if (pad == null || !pad.buttonEast.wasPressedThisFrame) return;
            var selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            if (selected == null) return;
            ExecuteEvents.Execute(selected, new BaseEventData(EventSystem.current), ExecuteEvents.submitHandler);
        }

        /// <summary>
        /// Stock Boss Room hugs the screen edges with its HUD (the action bar reaches the bottom-right corner), so a
        /// cert build stands in for a compliant console layout: every top-level element of the in-game HUD canvas is
        /// pulled towards the centre into the middle <see cref="HudSafeFraction"/> of the screen, as a console
        /// safe-zone setting would. The HudOffCentre fault turns the inset off, leaving the stock layout.
        /// </summary>
        void UpdateHudSafeArea(bool want)
        {
            if (m_InsetCanvas == null && m_Inset.Count > 0) m_Inset.Clear(); // HUD scene unloaded
            var bar = GameObject.Find(ActionBarName);
            var canvas = bar != null ? bar.GetComponentInParent<Canvas>()?.rootCanvas : null;
            if (canvas == null) return;
            if (want && m_InsetCanvas != canvas)
            {
                var centre = canvas.transform.position; // overlay canvas: the screen centre in pixels
                foreach (Transform child in canvas.transform)
                {
                    if (!(child is RectTransform rt)) continue;
                    m_Inset[rt] = (rt.position, rt.localScale);
                    rt.position = centre + (rt.position - centre) * HudSafeFraction;
                    rt.localScale *= HudSafeFraction;
                }
                m_InsetCanvas = canvas;
            }
            else if (!want && m_InsetCanvas == canvas)
            {
                foreach (var kv in m_Inset) if (kv.Key) { kv.Key.position = kv.Value.position; kv.Key.localScale = kv.Value.scale; }
                m_Inset.Clear();
                m_InsetCanvas = null;
            }
        }

        void OnApplicationPause(bool paused) => OnSuspendChanged(paused);
        void OnApplicationFocus(bool focused) => OnSuspendChanged(!focused);

        void OnSuspendChanged(bool suspended)
        {
            if (suspended && m_Active.Contains("StallOnSuspend"))
            {
                Debug.Log("[CertHarness] stalling main thread on suspend");
                System.Threading.Thread.Sleep(StallSeconds * 1000);
            }
            if (!suspended && m_Active.Contains("ResetOnResume"))
            {
                var marker = GameObject.Find(MainMenuMarkerName);
                if (marker != null)
                {
                    m_HiddenMenuRoot = marker.transform.root.gameObject;
                    m_HiddenMenuRoot.SetActive(false);
                    Debug.Log("[CertHarness] hid main menu after resume");
                }
            }
        }

        void ShowShakePrompt(bool show)
        {
            if (!show) { if (m_PromptCanvas) Destroy(m_PromptCanvas); m_PromptCanvas = null; return; }
            if (m_PromptCanvas) return;
            m_PromptCanvas = new GameObject("CertHarnessPromptCanvas", typeof(Canvas), typeof(CanvasScaler));
            DontDestroyOnLoad(m_PromptCanvas);
            var canvas = m_PromptCanvas.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 1000;
            var text = new GameObject("CertHarnessPromptText", typeof(RectTransform), typeof(TextMeshProUGUI));
            text.transform.SetParent(m_PromptCanvas.transform, false);
            var tmp = text.GetComponent<TextMeshProUGUI>();
            tmp.text = "Shake the controller to continue";
            tmp.fontSize = 36;
            tmp.alignment = TextAlignmentOptions.Center;
            var rt = (RectTransform)text.transform;
            rt.anchorMin = new Vector2(0.2f, 0.4f);
            rt.anchorMax = new Vector2(0.8f, 0.6f);
            rt.offsetMin = rt.offsetMax = Vector2.zero;
        }

        void Undo(string fault)
        {
            switch (fault)
            {
                case "ShakePrompt": ShowShakePrompt(false); break;
                case "HudOffCentre": break; // UpdateHudSafeArea puts the inset back on the next frame
                case "ResetOnResume":
                    if (m_HiddenMenuRoot) m_HiddenMenuRoot.SetActive(true);
                    m_HiddenMenuRoot = null;
                    break;
                default:
                    UndoSteamFault(fault);
                    break;
            }
        }

        // ---- Steam faults. Most act at a fault point in the Steam code (CertFaultPoint.On);
        //      the ones below need something shown, moved or broken from here. ----

        void ApplySteamFault(string fault)
        {
            switch (fault)
            {
                case "KeyboardGlyphOnGamepad":
                    ShowOverlay(fault, "CertHarnessGlyphHint", "Press [Esc] to open the menu", 28, new Vector2(0.3f, 0.05f), new Vector2(0.7f, 0.12f), "kb_key_esc");
                    break;
                case "TinyText":
                    ShowOverlay(fault, "CertHarnessTinyText", "build 0.0.0 - diagnostic", 7, new Vector2(0.4f, 0.15f), new Vector2(0.6f, 0.2f));
                    break;
                case "UnsupportedOsDialog":
                    ShowOverlay(fault, "CertHarnessCompatWarning", "Your operating system is not supported. Some features may not work.", 30, new Vector2(0.2f, 0.42f), new Vector2(0.8f, 0.58f));
                    break;
                case "UnsupportedResolution":
                    m_ResolutionBefore = new Vector2Int(Screen.width, Screen.height);
                    m_ModeBefore = Screen.fullScreenMode;
                    Screen.SetResolution(1024, 768, FullScreenMode.Windowed);
                    break;
            }
        }

        void UndoSteamFault(string fault)
        {
            if (m_Overlays.TryGetValue(fault, out var overlay))
            {
                if (overlay) Destroy(overlay);
                m_Overlays.Remove(fault);
            }
            switch (fault)
            {
                case "UnsupportedResolution" when m_ResolutionBefore.HasValue:
                    Screen.SetResolution(m_ResolutionBefore.Value.x, m_ResolutionBefore.Value.y, m_ModeBefore);
                    m_ResolutionBefore = null;
                    break;
                case "MenuUnreachableByPad":
                    foreach (var kv in m_BlockedNav) if (kv.Key) kv.Key.navigation = kv.Value;
                    m_BlockedNav.Clear();
                    break;
                case "BootErrorDialog":
                    if (m_BootHiddenMenuRoot) m_BootHiddenMenuRoot.SetActive(true);
                    m_BootHiddenMenuRoot = null;
                    break;
            }
        }

        void UpdateSteamFaults()
        {
            if (m_Active.Contains("FrameRateDrop")) System.Threading.Thread.Sleep(60);

            if (m_Active.Contains("MenuUnreachableByPad"))
            {
                var go = GameObject.Find(ProfileButtonName);
                if (go != null && go.TryGetComponent(out Selectable sel) && !m_BlockedNav.ContainsKey(sel))
                {
                    m_BlockedNav[sel] = sel.navigation;
                    sel.navigation = new UnityEngine.UI.Navigation { mode = UnityEngine.UI.Navigation.Mode.None };
                    if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject == go)
                        EventSystem.current.SetSelectedGameObject(null);
                }
            }

            if (m_Active.Contains("BootErrorDialog"))
            {
                var marker = GameObject.Find(MainMenuMarkerName);
                if (marker != null)
                {
                    m_BootHiddenMenuRoot = marker.transform.root.gameObject;
                    m_BootHiddenMenuRoot.SetActive(false);
                }
                ShowOverlay("BootErrorDialog", "CertHarnessBootError",
                    "Startup error: a required runtime library (MSVCP140.dll) was not found. Reinstall the game.", 30,
                    new Vector2(0.15f, 0.4f), new Vector2(0.85f, 0.6f));
            }

            if (m_Active.Contains("BlockedOnSteamOs") && BlockedHere())
            {
                var nm = NetworkManager.Singleton;
                if (nm != null && (nm.IsServer || nm.IsClient))
                {
                    var cm = FindFirstObjectByType<ConnectionManager>();
                    if (cm != null) cm.RequestShutdown();
                    ShowAntiCheatError();
                }
            }

            if (m_Active.Contains("JoinAlwaysFails"))
            {
                var nm = NetworkManager.Singleton;
                if (nm != null && nm.IsClient && !nm.IsHost && !nm.IsConnectedClient)
                {
                    var cm = FindFirstObjectByType<ConnectionManager>();
                    if (cm != null) { cm.RequestShutdown(); Debug.Log("[CertHarness] dropped a join attempt"); }
                }
            }

            bool inGame = GameObject.Find(ActionBarName) != null;
            if (!inGame) m_InGameSince = -1f;
            else if (m_InGameSince < 0f) m_InGameSince = Time.realtimeSinceStartup;
            if (m_Active.Contains("CrashDuringPlay") && m_InGameSince >= 0f &&
                Time.realtimeSinceStartup - m_InGameSince > CrashAfterSecondsInGame)
            {
                Debug.Log("[CertHarness] crashing during play");
                UnityEngine.Diagnostics.Utils.ForceCrash(UnityEngine.Diagnostics.ForcedCrashCategory.AccessViolation);
            }
        }

        bool BlockedHere()
        {
            if (!m_Active.Contains("BlockedOnSteamOs")) return false;
#if UNITY_STANDALONE_LINUX
            return true;
#else
            return JsonUtility.FromJson<SteamCertProbe.Info>(GetComponent<SteamCertProbe>().SteamInfo()).runtime == "proton";
#endif
        }

        void ShowAntiCheatError() =>
            ShowOverlay("BlockedOnSteamOs", "CertHarnessAntiCheatError",
                "Could not start the game: the anti-cheat service is not supported on this system.", 30,
                new Vector2(0.15f, 0.4f), new Vector2(0.85f, 0.6f));

        void ShowOverlay(string fault, string name, string message, float fontSize, Vector2 anchorMin, Vector2 anchorMax, string spriteName = null)
        {
            if (m_Overlays.TryGetValue(fault, out var existing) && existing) return;
            var root = new GameObject(name + "Canvas", typeof(Canvas));
            DontDestroyOnLoad(root);
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay; // no scaler: font size == screen pixels
            canvas.sortingOrder = 1001;
            var text = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            text.transform.SetParent(root.transform, false);
            var tmp = text.GetComponent<TextMeshProUGUI>();
            tmp.text = message;
            tmp.fontSize = fontSize;
            tmp.enableAutoSizing = false;
            tmp.alignment = TextAlignmentOptions.Center;
            var rt = (RectTransform)text.transform;
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            if (spriteName != null)
            {
                var icon = new GameObject(name + "Icon", typeof(RectTransform), typeof(Image));
                icon.transform.SetParent(root.transform, false);
                var tex = new Texture2D(32, 32) { name = spriteName };
                var sprite = Sprite.Create(tex, new Rect(0, 0, 32, 32), new Vector2(0.5f, 0.5f));
                sprite.name = spriteName;
                icon.GetComponent<Image>().sprite = sprite;
                var irt = (RectTransform)icon.transform;
                irt.anchorMin = irt.anchorMax = new Vector2(anchorMin.x - 0.03f, (anchorMin.y + anchorMax.y) / 2);
                irt.sizeDelta = new Vector2(48, 48);
            }
            m_Overlays[fault] = root;
        }
    }
}
#endif
