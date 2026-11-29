using System;
using System.IO;
using System.Web.Script.Serialization;

namespace ConsoleHub
{
    /// <summary>
    /// Own access keys for official interfaces (C:\Emulation\Konten.json). All fields are optional –
    /// if a key is missing, the related feature simply stays off. Never sent anywhere except to the respective service.
    /// </summary>
    public class Accounts
    {
        public string SteamApiKey { get; set; } = "";
        public string SteamId64 { get; set; } = "";
        public string RetroAchievementsUser { get; set; } = "";
        public string RetroAchievementsApiKey { get; set; } = "";
        public string IgdbClientId { get; set; } = "";
        public string IgdbClientSecret { get; set; } = "";
        public string SteamGridDbKey { get; set; } = "";
        public string ScreenScraperUser { get; set; } = "";
        public string ScreenScraperPassword { get; set; } = "";
        public string ScreenScraperDevId { get; set; } = "";
        public string ScreenScraperDevPassword { get; set; } = "";
        public string DiscordAppId { get; set; } = "";

        public bool HasSteamGridDb => !string.IsNullOrWhiteSpace(SteamGridDbKey);
        public bool HasScreenScraper => !string.IsNullOrWhiteSpace(ScreenScraperUser) && !string.IsNullOrWhiteSpace(ScreenScraperPassword);
        public bool HasDiscord => !string.IsNullOrWhiteSpace(DiscordAppId);

        public static string File => LumenPaths.AccountsFile;
        public bool HasSteam => !string.IsNullOrWhiteSpace(SteamApiKey) && !string.IsNullOrWhiteSpace(SteamId64);
        public bool HasRa => !string.IsNullOrWhiteSpace(RetroAchievementsUser) && !string.IsNullOrWhiteSpace(RetroAchievementsApiKey);
        public bool HasIgdb => !string.IsNullOrWhiteSpace(IgdbClientId) && !string.IsNullOrWhiteSpace(IgdbClientSecret);

        /// <summary>P2: write the keys file (setup step "Keys"). Values are never logged or shown.</summary>
        public void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(File));
            Store.WriteAtomic(File, new JavaScriptSerializer().Serialize(this).Replace(",\"", ",\r\n  \"").Replace("{\"", "{\r\n  \"").Replace("\"}", "\"\r\n}"));
        }

        public static Accounts Load()
        {
            try
            {
                if (!System.IO.File.Exists(File))
                {
                    if (!LumenPaths.BaseExists) return new Accounts();   // P1: fresh install - nothing is created before the setup picked the folder
                    Directory.CreateDirectory(Path.GetDirectoryName(File));
                    System.IO.File.WriteAllText(File, new JavaScriptSerializer().Serialize(new Accounts()).Replace(",\"", ",\r\n  \"").Replace("{\"", "{\r\n  \"").Replace("\"}", "\"\r\n}"));
                    System.IO.File.WriteAllText(Path.Combine(Path.GetDirectoryName(File), HubSettings.Current.LegacyFolderNames ? "_LIES MICH - Konten.txt" : "README - accounts.txt"),
                        Path.GetFileName(File) + ": your own keys for achievements and play time (all optional, none of these is a password).\r\n\r\n" +
                        "Steam achievements (exact, for your Steam games):\r\n" +
                        "  SteamApiKey  -> https://steamcommunity.com/dev/apikey (any domain, e.g. localhost)\r\n" +
                        "  SteamId64    -> your 17-digit Steam ID (found in the profile URL, e.g. 7656119...)\r\n\r\n" +
                        "RetroAchievements (achievements for the emulator games you unlock in RetroArch/Dolphin/PCSX2/DuckStation/PPSSPP):\r\n" +
                        "  RetroAchievementsUser   -> your username\r\n" +
                        "  RetroAchievementsApiKey -> retroachievements.org -> Settings -> Web API Key\r\n\r\n" +
                        "Time to beat (IGDB 'Time to Beat', replaces HowLongToBeat):\r\n" +
                        "  IgdbClientId / IgdbClientSecret -> https://dev.twitch.tv/console/apps (create an application, category 'Application Integration')\r\n\r\n" +
                        "After saving, restart Playnite.\r\n", System.Text.Encoding.UTF8);
                    return new Accounts();
                }
                return new JavaScriptSerializer().Deserialize<Accounts>(System.IO.File.ReadAllText(File)) ?? new Accounts();
            }
            catch
            {
                // N12: keep an unreadable keys file - a following Save() would otherwise replace every key with blanks
                try { System.IO.File.Copy(File, File + ".bad-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"), true); } catch { }
                return new Accounts();
            }
        }
    }
}
