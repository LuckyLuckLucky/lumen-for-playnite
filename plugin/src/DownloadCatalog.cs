namespace ConsoleHub
{
    /// <summary>
    /// P2: official download pages + winget ids for the setup (researched 2026-11-29 against microsoft/winget-pkgs).
    /// winget only where the package is current and comes from the project's own releases; stale or wrong-channel packages
    /// (Dolphin 5.0, Xenia master instead of Canary) and unverified ones use the official page. Names = emulation.json names.
    /// Ryujinx = community fork "Ryubing" (original discontinued 2024) – URL to re-check before the public release.
    /// </summary>
    internal static class DownloadCatalog
    {
        static DownloadCatalog() { }
        internal static void Fill()
        {
            if (Setup.Catalog.Count > 0) return;
            void A(string name, string page, string winget, string exe) => Setup.Catalog.Add(new Setup.Download { Name = name, Page = page, Winget = winget, Exe = exe });
            A("RetroArch", "https://www.retroarch.com/?page=platforms", "Libretro.RetroArch", "retroarch.exe");
            A("Dolphin", "https://dolphin-emu.org/download/", null, "Dolphin.exe");
            A("Cemu", "https://github.com/cemu-project/Cemu/releases", "Cemu.Cemu", "Cemu.exe");
            A("Azahar", "https://azahar-emu.org/", "AzaharEmu.Azahar", "azahar.exe");
            A("Ryujinx", "https://ryujinx.app", null, "Ryujinx.exe");
            A("DuckStation", "https://www.duckstation.org", "Stenzek.DuckStation", "duckstation-qt-x64-ReleaseLTCG.exe");
            A("PCSX2", "https://pcsx2.net/downloads", "PCSX2Team.PCSX2", "pcsx2-qt.exe");
            A("RPCS3", "https://rpcs3.net/download", null, "rpcs3.exe");
            A("shadPS4", "https://github.com/shadps4-emu/shadPS4/releases", null, "shadPS4.exe");
            A("PPSSPP", "https://www.ppsspp.org/download", "PPSSPPTeam.PPSSPP", "PPSSPPWindows64.exe");
            A("Vita3K", "https://vita3k.org", null, "Vita3K.exe");
            A("xemu", "https://xemu.app", "xemu-project.xemu", "xemu.exe");
            A("Xenia Canary", "https://github.com/xenia-canary/xenia-canary-releases/releases", null, "xenia_canary.exe");
            A("Flycast", "https://github.com/flyinghead/flycast/releases", null, "flycast.exe");
            A("Ludusavi", "https://github.com/mtkennerly/ludusavi/releases", "mtkennerly.ludusavi", "ludusavi.exe");
            A("ffmpeg", "https://ffmpeg.org/download.html", "Gyan.FFmpeg", "ffmpeg.exe");
        }
    }
}
