// Minimal interface localization so the build can offer more than one language (Steam store
// languages). Boss Room has no localization system, so this translates the main-menu labels by
// their English source text. Languages: English (source) and French.
//
// Language comes from, in order: the "-language <code>" launch argument, Steam's game language,
// English. SetLanguage switches at runtime (same effect as relaunching with -language).
// A key with no entry in the active language shows as [[key]], which tests look for.
using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;

namespace Unity.BossRoom.Gameplay.Steam
{
    public sealed class UiLocalizer : MonoBehaviour
    {
        public static readonly string[] Languages = { "en", "fr" };

        // key -> English source text as it appears in the prefabs.
        static readonly Dictionary<string, string> k_English = new Dictionary<string, string>
        {
            { "menu.start_lobby", "Start with Lobby" },
            { "menu.start_ip", "Start with Direct IP" },
            { "menu.change_profile", "Change Profile" },
        };

        static readonly Dictionary<string, Dictionary<string, string>> k_Tables = new Dictionary<string, Dictionary<string, string>>
        {
            { "fr", new Dictionary<string, string>
                {
                    { "menu.start_lobby", "Jouer en salon" },
                    { "menu.start_ip", "Jouer par adresse IP" },
                    { "menu.change_profile", "Changer de profil" },
                }
            },
        };

        static UiLocalizer s_Instance;
        static string s_Language = "en";
        readonly Dictionary<TMP_Text, string> m_SourceText = new Dictionary<TMP_Text, string>();
        float m_NextScan;

        public static string Language => s_Language;

        void Awake()
        {
            s_Instance = this;
            s_Language = FromLaunchArgument() ?? FromSteam() ?? "en";
        }

        /// <summary>Switches the interface language. Returns the active code.</summary>
        public static string SetLanguage(string code)
        {
            if (Languages.Contains(code)) s_Language = code;
            if (s_Instance != null) s_Instance.m_NextScan = 0;
            return s_Language;
        }

        void Update()
        {
            if (Time.unscaledTime < m_NextScan) return;
            m_NextScan = Time.unscaledTime + 0.25f;
            foreach (var t in FindObjectsByType<TMP_Text>(FindObjectsSortMode.None))
            {
                if (!m_SourceText.TryGetValue(t, out var source))
                {
                    source = t.text;
                    if (KeyOf(source) == null) continue;
                    m_SourceText[t] = source;
                }
                var shown = Translate(KeyOf(source), source);
                if (t.text != shown) t.text = shown;
            }
            foreach (var dead in m_SourceText.Keys.Where(k => k == null).ToList()) m_SourceText.Remove(dead);
        }

        static string KeyOf(string englishText)
        {
            var trimmed = englishText?.Trim();
            foreach (var kv in k_English) if (kv.Value == trimmed) return kv.Key;
            return null;
        }

        static string Translate(string key, string source)
        {
            if (s_Language == "en") return source;
            if (!k_Tables.TryGetValue(s_Language, out var table)) return source;
            if (key == "menu.change_profile" && CertFaultPoint.On("MissingTranslation")) return "[[" + key + "]]";
            return table.TryGetValue(key, out var text) ? text : "[[" + key + "]]";
        }

        static string FromLaunchArgument()
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "-language");
            return i >= 0 && i + 1 < args.Length && Languages.Contains(args[i + 1]) ? args[i + 1] : null;
        }

        static string FromSteam()
        {
            switch (SteamPlatform.GameLanguage)
            {
                case "french": return "fr";
                case "english": return "en";
                default: return null;
            }
        }
    }
}
