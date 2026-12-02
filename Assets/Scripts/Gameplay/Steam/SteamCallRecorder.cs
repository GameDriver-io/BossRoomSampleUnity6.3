// Records every Steamworks call the game makes through SteamPlatform, so an automated test can
// check what the game asked Steam to do (achievements, stats, cloud writes, on-screen keyboard,
// Steam Input). Off by default: nothing is kept unless a test build switches it on
// (CertHarness does this when the CERT_HARNESS define is set).
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Unity.BossRoom.Gameplay.Steam
{
    [Serializable]
    public struct SteamCall
    {
        public long seq;
        /// <summary>achievement | stat | stats-store | leaderboard-find | leaderboard-upload | cloud-write | osk | steam-input-init | action-set</summary>
        public string kind;
        /// <summary>API name, stat name, file path, field name or action set, depending on kind.</summary>
        public string target;
        public string value;
        /// <summary>What Steam returned. False also when Steam is not running.</summary>
        public bool ok;
        public float time;
    }

    public static class SteamCallRecorder
    {
        const int k_Capacity = 4096;
        static readonly List<SteamCall> s_Calls = new List<SteamCall>(256);
        static long s_Seq;

        /// <summary>On only in cert-verification builds (CERT_HARNESS, Development). While false, Record does nothing.</summary>
        public static bool Enabled { get; set; } = DefaultEnabled();

        static bool DefaultEnabled()
        {
#if CERT_HARNESS
            return Debug.isDebugBuild || Application.isEditor;
#else
            return false;
#endif
        }

        /// <summary>Sequence number of the newest call (0 = none yet).</summary>
        public static long LastSeq => s_Seq;

        public static void Record(string kind, string target, bool ok, string value = "")
        {
            if (!Enabled) return;
            if (s_Calls.Count >= k_Capacity) s_Calls.RemoveAt(0);
            s_Calls.Add(new SteamCall
            {
                seq = ++s_Seq, kind = kind, target = target ?? "", value = value ?? "", ok = ok,
                time = Time.realtimeSinceStartup,
            });
        }

        /// <summary>Every kept call with seq greater than <paramref name="afterSeq"/>, oldest first.</summary>
        public static List<SteamCall> Since(long afterSeq)
        {
            var result = new List<SteamCall>();
            foreach (var c in s_Calls) if (c.seq > afterSeq) result.Add(c);
            return result;
        }
    }

    /// <summary>
    /// Points where a cert-verification build can deliberately break Steam behaviour.
    /// Always false unless CERT_HARNESS is defined and CertHarness has the named switch on.
    /// </summary>
    public static class CertFaultPoint
    {
        /// <summary>Replaced by CertHarness once it starts. Until then, faults named on the command line
        /// ("-certFault A,B") are on, so faults that act during boot can be tested.</summary>
        public static Func<string, bool> Active = f => Array.IndexOf(LaunchFaults(), f) >= 0;

        /// <summary>Fault names from "-certFault A,B" on the command line or the CERT_FAULT environment variable.</summary>
        public static string[] LaunchFaults()
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "-certFault");
            string raw = i >= 0 && i + 1 < args.Length ? args[i + 1] : Environment.GetEnvironmentVariable("CERT_FAULT");
            return string.IsNullOrEmpty(raw) ? Array.Empty<string>() : raw.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
        }

        public static bool On(string fault)
        {
#if CERT_HARNESS
            return Active(fault);
#else
            return false;
#endif
        }
    }
}
