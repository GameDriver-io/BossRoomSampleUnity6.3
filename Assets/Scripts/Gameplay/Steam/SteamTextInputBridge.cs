// Opens Steam's on-screen keyboard whenever a text field gains focus while the player is on a
// controller (or on a Steam Deck). Works for every uGUI InputField and TMP_InputField in the game
// (session name, join code, IP, port, profile name) without touching their prefabs.
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Unity.BossRoom.Gameplay.Steam
{
    public sealed class SteamTextInputBridge : MonoBehaviour
    {
        GameObject m_FocusedField;

        void Update()
        {
            var selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            bool focused = IsFocusedTextField(selected, out var rect);
            if (!focused) { m_FocusedField = null; return; }
            if (selected == m_FocusedField) return; // already handled this focus

            m_FocusedField = selected;
            if (!(InputDevices.LastUsedIsGamepad || SteamPlatform.IsOnSteamDeck)) return;
            if (CertFaultPoint.On("TextFieldSkipsKeyboard")) return;
            SteamPlatform.ShowFloatingKeyboard(selected.name, rect);
        }

        static bool IsFocusedTextField(GameObject go, out Rect screenRect)
        {
            screenRect = default;
            if (go == null) return false;
            bool focused = false;
            if (go.TryGetComponent(out InputField legacy)) focused = legacy.isFocused;
            else if (go.TryGetComponent(out TMP_InputField tmp)) focused = tmp.isFocused;
            if (!focused) return false;
            screenRect = ScreenRectOf((RectTransform)go.transform);
            return true;
        }

        static Rect ScreenRectOf(RectTransform rt)
        {
            var corners = new Vector3[4];
            rt.GetWorldCorners(corners);
            var canvas = rt.GetComponentInParent<Canvas>();
            Camera cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            Vector2 min = RectTransformUtility.WorldToScreenPoint(cam, corners[0]);
            Vector2 max = RectTransformUtility.WorldToScreenPoint(cam, corners[2]);
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }
    }

    /// <summary>Which kind of device the player touched last.</summary>
    public static class InputDevices
    {
        public static string LastUsed
        {
            get
            {
                double pad = Gamepad.current?.lastUpdateTime ?? -1;
                double kb = Keyboard.current?.lastUpdateTime ?? -1;
                double mouse = Mouse.current?.lastUpdateTime ?? -1;
                if (pad < 0 && kb < 0 && mouse < 0) return "None";
                if (pad >= kb && pad >= mouse) return "Gamepad";
                return kb >= mouse ? "Keyboard" : "Mouse";
            }
        }

        public static bool LastUsedIsGamepad => LastUsed == "Gamepad";
    }

    /// <summary>
    /// Boss Room's menus were built for the mouse and leave nothing selected, so a controller has
    /// nowhere to start navigating. When the pad is used and nothing is selected, select the first
    /// interactable button of the front-most canvas.
    /// </summary>
    public sealed class GamepadMenuFocus : MonoBehaviour
    {
        void Update()
        {
            var es = EventSystem.current;
            if (es == null || !InputDevices.LastUsedIsGamepad) return;
            var current = es.currentSelectedGameObject;
            if (current != null && current.activeInHierarchy) return;

            Selectable best = null;
            int bestOrder = int.MinValue;
            foreach (var s in Selectable.allSelectablesArray)
            {
                if (!s.IsInteractable() || s.navigation.mode == UnityEngine.UI.Navigation.Mode.None) continue;
                if (s is InputField || s is TMP_InputField) continue; // don't pop the keyboard unasked
                var canvas = s.GetComponentInParent<Canvas>();
                int order = canvas != null ? canvas.rootCanvas.sortingOrder : 0;
                if (best == null || order > bestOrder) { best = s; bestOrder = order; }
            }
            if (best != null) es.SetSelectedGameObject(best.gameObject);
        }
    }
}
