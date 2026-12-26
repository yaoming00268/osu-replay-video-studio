namespace OsuReplayRenderer.DataSources;

public static class OsuPathDetector
{
    public static string? DetectOsuLazerBinDir(string? configured = null)
    {
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(Path.Combine(configured, "osu.Game.dll")))
            return configured;

        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string[] candidates =
        {
            Path.Combine(localAppData, "osulazer", "current"),
            Path.Combine(localAppData, "osu!", "current"),
        };

        foreach (string c in candidates)
        {
            if (File.Exists(Path.Combine(c, "osu.Game.dll")))
                return c;
        }

        return null;
    }

    public static string? DetectOsuLazerDataDir(string? configured = null)
    {
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(Path.Combine(configured, "client.realm")))
            return configured;

        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string roamingOsu = Path.Combine(appData, "osu");
        string storageIni = Path.Combine(roamingOsu, "storage.ini");

        if (File.Exists(storageIni))
        {
            foreach (string line in File.ReadAllLines(storageIni))
            {
                string trimmed = line.Trim();
                if (trimmed.StartsWith("FullPath", StringComparison.OrdinalIgnoreCase))
                {
                    int eq = trimmed.IndexOf('=');
                    if (eq > 0)
                    {
                        string path = trimmed[(eq + 1)..].Trim();
                        if (File.Exists(Path.Combine(path, "client.realm")))
                            return path;
                    }
                }
            }
        }

        if (File.Exists(Path.Combine(roamingOsu, "client.realm")))
            return roamingOsu;

        return null;
    }

    public static string? DetectOsuStableDir(string? configured = null, string? lazerDataDir = null)
    {
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(Path.Combine(configured, "osu!.db")))
            return configured;

        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(lazerDataDir))
            candidates.Add(Path.Combine(lazerDataDir, "osu!"));

        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        candidates.Add(Path.Combine(localAppData, "osu!"));

        foreach (string drive in new[] { "C:", "D:", "E:", "F:", "G:" })
        {
            candidates.Add(Path.Combine(drive + "\\", "osu!"));
            candidates.Add(Path.Combine(drive + "\\", "Games", "osu!"));
            candidates.Add(Path.Combine(drive + "\\", "osu-lazer", "osu!"));
        }

        foreach (string c in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (File.Exists(Path.Combine(c, "osu!.db")))
                return c;
        }

        return null;
    }

    public static string GetStableSongsDir(string stableDir)
    {
        string defaultSongs = Path.Combine(stableDir, "Songs");
        try
        {
            string userCfg = Path.Combine(stableDir, $"osu!.{Environment.UserName}.cfg");
            string? cfg = File.Exists(userCfg)
                ? userCfg
                : Directory.GetFiles(stableDir, "osu!.*.cfg").FirstOrDefault();
            if (cfg != null)
            {
                foreach (string line in File.ReadAllLines(cfg))
                {
                    if (line.TrimStart().StartsWith("BeatmapDirectory", StringComparison.OrdinalIgnoreCase))
                    {
                        int eq = line.IndexOf('=');
                        if (eq > 0)
                        {
                            string val = line[(eq + 1)..].Trim();
                            if (!string.IsNullOrEmpty(val))
                            {
                                return Path.IsPathRooted(val) ? val : Path.Combine(stableDir, val);
                            }
                        }
                    }
                }
            }
        }
        catch
        {
            // Fallback to default Songs directory
        }

        return defaultSongs;
    }

    public static string ModeName(int mode) => mode switch
    {
        0 => "osu!",
        1 => "osu!taiko",
        2 => "osu!catch",
        3 => "osu!mania",
        _ => $"mode-{mode}"
    };
}
