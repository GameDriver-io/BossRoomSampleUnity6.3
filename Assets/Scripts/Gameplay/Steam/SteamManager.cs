// Starts Steam before the first scene loads, pumps its callbacks, and shuts it down on quit.
// Also owns the small Steam-facing helpers that need a frame loop: the on-screen keyboard bridge,
// gamepad menu focus and the interface language. Safe everywhere: without Steam it only logs once.
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Unity.BossRoom.Gameplay.Steam
{
    public sealed class SteamManager : MonoBehaviour
    {
        static SteamManager s_Instance;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Bootstrap()
        {
            if (s_Instance != null) return;
            var go = new GameObject("SteamManager");
            DontDestroyOnLoad(go);
            SteamPlatform.Init(); // first: UiLocalizer reads Steam's language in Awake
            s_Instance = go.AddComponent<SteamManager>();
            go.AddComponent<SteamTextInputBridge>();
            go.AddComponent<GamepadMenuFocus>();
            go.AddComponent<UiLocalizer>();
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            SteamPlatform.ActivateActionSet(scene.name == "BossRoom" ? SteamPlatform.GameActionSet : SteamPlatform.MenuActionSet);
        }

        void Update() => SteamPlatform.RunCallbacks();

        void OnApplicationQuit()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SteamPlatform.Shutdown();
        }
    }
}
