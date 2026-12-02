// Real game moments mapped to Steam achievements, stats, a leaderboard and the cloud save.
// Called on the server (the host in a solo game). In a multiplayer game only the host's Steam
// account is credited: fine for this demo, not for a shipping game.
//
// App 480 (Spacewar) only knows Spacewar's achievements and stats, so Boss Room's moments are
// mapped onto existing Spacewar API names; the Steam calls then succeed. Swap in Boss Room's own
// names when it has its own app id. The cert tests register these same API names.
using System;
using UnityEngine;

namespace Unity.BossRoom.Gameplay.Steam
{
    public static class SteamGameEvents
    {
        /// <summary>Achievement API names, by game moment.</summary>
        // Spacewar (480) has no ACH_HEAVY_FIRE any more; its fifth slot is NEW_ACHIEVEMENT_0_4 (checked live 2026-12-02).
        public const string AchFirstEnemyKill = "NEW_ACHIEVEMENT_0_4";
        public const string AchBossDefeated = "ACH_TRAVEL_FAR_ACCUM";
        public const string AchGameWon = "ACH_WIN_ONE_GAME";
        public static readonly string[] Achievements = { AchFirstEnemyKill, AchBossDefeated, AchGameWon };

        public const string StatGames = "NumGames";
        public const string StatWins = "NumWins";
        public const string StatLosses = "NumLosses";
        public const string Leaderboard = "Feet Traveled"; // Spacewar's leaderboard; Boss Room uploads enemies killed

        static int s_KillsThisGame;
        static bool s_FirstKillDone;

        public static void EnemyKilled(bool isBoss)
        {
            s_KillsThisGame++;
            if (!s_FirstKillDone)
            {
                s_FirstKillDone = true;
                SteamPlatform.UnlockAchievement(AchFirstEnemyKill);
                SteamPlatform.StoreStats();
            }
            if (isBoss && !CertFaultPoint.On("AchievementNeverFires"))
            {
                SteamPlatform.UnlockAchievement(AchBossDefeated);
                SteamPlatform.StoreStats();
            }
        }

        public static void GameEnded(bool won)
        {
            if (won) SteamPlatform.UnlockAchievement(AchGameWon);
            SteamPlatform.AddToStat(StatGames, 1);
            SteamPlatform.AddToStat(won ? StatWins : StatLosses, 1);
            SteamPlatform.StoreStats();
            SteamPlatform.UploadLeaderboardScore(Leaderboard, s_KillsThisGame);
            SteamCloudProfile.RecordGame(won, s_KillsThisGame);
            s_KillsThisGame = 0;
            s_FirstKillDone = false; // per game, so a second game in the same process still unlocks it
        }
    }

    /// <summary>A tiny player profile saved to Steam Cloud after each game.</summary>
    public static class SteamCloudProfile
    {
        public const string FileName = "profile.json";

        [Serializable]
        class Profile { public int games; public int wins; public int bestKills; public string savedAt; }

        static Profile s_Profile;

        public static void RecordGame(bool won, int kills)
        {
            s_Profile ??= Load();
            s_Profile.games++;
            if (won) s_Profile.wins++;
            s_Profile.bestKills = Mathf.Max(s_Profile.bestKills, kills);
            Save();
        }

        public static void Save()
        {
            s_Profile ??= Load();
            s_Profile.savedAt = DateTime.UtcNow.ToString("o");
            SteamPlatform.WriteCloudFile(FileName, System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(s_Profile)));
        }

        static Profile Load()
        {
            try
            {
                var path = System.IO.Path.Combine(SteamPlatform.CloudRoot, FileName);
                if (System.IO.File.Exists(path)) return JsonUtility.FromJson<Profile>(System.IO.File.ReadAllText(path)) ?? new Profile();
            }
            catch (Exception e) { Debug.LogWarning("[Steam] could not read profile: " + e.Message); }
            return new Profile();
        }
    }
}
