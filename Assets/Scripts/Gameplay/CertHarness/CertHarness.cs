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
#if CERT_HARNESS
using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using Unity.BossRoom.ConnectionManagement;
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
            "HudOffCentre",     // in-game action bar pushed against the screen edge
            "ResetOnResume",    // after resuming from suspend/rest, the main menu is gone
            "ShakePrompt",      // an on-screen prompt tells the player to shake the controller
            "StallOnSuspend",   // main thread blocks when the app is suspended (unverified on kit; see PS5_CERT_BUILD.md)
        };

        const string ActionBarName = "Hero Action Bar";
        const string MainMenuMarkerName = "Session Start Button"; // proven by the GameDriver suite
        const int StallSeconds = 8;

        static CertHarness s_Instance;
        readonly HashSet<string> m_Active = new HashSet<string>(StringComparer.Ordinal);
        readonly Dictionary<RectTransform, Vector2> m_MovedBars = new Dictionary<RectTransform, Vector2>();
        GameObject m_PromptCanvas;
        GameObject m_HiddenMenuRoot;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap()
        {
            if (!Debug.isDebugBuild && !Application.isEditor) return;
            if (s_Instance != null) return;
            var go = new GameObject("CertHarness");
            DontDestroyOnLoad(go);
            s_Instance = go.AddComponent<CertHarness>();
            Debug.Log("[CertHarness] ready; faults: " + string.Join(",", Faults));
        }

        // ---- GameDriver entry points (string args and returns only: the agent serializes primitives) ----

        public string Enable(string fault)
        {
            if (Array.IndexOf(Faults, fault) < 0) return "unknown fault: " + fault;
            m_Active.Add(fault);
            if (fault == "ShakePrompt") ShowShakePrompt(true);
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
            cm.StartHostIp("CertRunner", "127.0.0.1", 9998);
            return "starting";
        }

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
            if (m_Active.Contains("HudOffCentre")) PushActionBarToEdge();
        }

        void CancelActsAsConfirm()
        {
            var pad = Gamepad.current;
            if (pad == null || !pad.buttonEast.wasPressedThisFrame) return;
            var selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            if (selected == null) return;
            ExecuteEvents.Execute(selected, new BaseEventData(EventSystem.current), ExecuteEvents.submitHandler);
        }

        void PushActionBarToEdge()
        {
            var bar = GameObject.Find(ActionBarName);
            if (bar == null) return;
            var rt = bar.GetComponent<RectTransform>();
            if (rt == null || m_MovedBars.ContainsKey(rt)) return;
            m_MovedBars[rt] = rt.anchoredPosition;
            // Far enough to leave any centre-safe area on every resolution, still on screen.
            rt.anchoredPosition += new Vector2(-Screen.width * 0.45f, 0f);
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
                case "HudOffCentre":
                    foreach (var kv in m_MovedBars) if (kv.Key) kv.Key.anchoredPosition = kv.Value;
                    m_MovedBars.Clear();
                    break;
                case "ResetOnResume":
                    if (m_HiddenMenuRoot) m_HiddenMenuRoot.SetActive(true);
                    m_HiddenMenuRoot = null;
                    break;
            }
        }
    }
}
#endif
