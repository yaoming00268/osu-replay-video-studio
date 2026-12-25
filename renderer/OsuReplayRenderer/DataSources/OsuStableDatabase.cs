using System.Text;
using OsuReplayRenderer.Models;

namespace OsuReplayRenderer.DataSources;

public sealed class StableBeatmapEntry
{
    public string Artist { get; init; } = string.Empty;
    public string ArtistUnicode { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string TitleUnicode { get; init; } = string.Empty;
    public string Creator { get; init; } = string.Empty;
    public string Difficulty { get; init; } = string.Empty;
    public string AudioFile { get; init; } = string.Empty;
    public string Md5Hash { get; init; } = string.Empty;
    public string OsuFileName { get; init; } = string.Empty;
    public string FolderName { get; init; } = string.Empty;
    public float Ar { get; init; }
    public float Cs { get; init; }
    public float Hp { get; init; }
    public float Od { get; init; }
    public double StarRating { get; init; }
    public int TotalTimeMs { get; init; }
    public byte Mode { get; init; }
    public int BeatmapId { get; init; }
    public int BeatmapSetId { get; init; }
    public double Bpm { get; init; }
}

public static class OsuStableDatabase
{
    public static StableBeatmapEntry? FindByMd5(string stableDir, string md5Hash)
    {
        string dbPath = Path.Combine(stableDir, "osu!.db");
        if (!File.Exists(dbPath))
            return null;

        string target = md5Hash.Trim().ToLowerInvariant();
        foreach (var entry in EnumerateBeatmaps(dbPath))
        {
            if (entry.Md5Hash.Equals(target, StringComparison.OrdinalIgnoreCase))
                return entry;
        }

        return null;
    }

    public static List<StableBeatmapEntry> Search(string stableDir, string? query, int limit = 50)
    {
        string dbPath = Path.Combine(stableDir, "osu!.db");
        var results = new List<StableBeatmapEntry>();
        if (!File.Exists(dbPath))
            return results;

        string q = (query ?? string.Empty).Trim();
        foreach (var entry in EnumerateBeatmaps(dbPath))
        {
            if (string.IsNullOrEmpty(q) ||
                entry.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                entry.TitleUnicode.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                entry.Artist.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                entry.Creator.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                entry.Difficulty.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                entry.Md5Hash.Equals(q, StringComparison.OrdinalIgnoreCase))
            {
                results.Add(entry);
                if (results.Count >= limit)
                    break;
            }
        }

        return results;
    }

    public static List<SkinSummary> ListSkins(string stableDir)
    {
        var list = new List<SkinSummary>();
        string skinsDir = Path.Combine(stableDir, "Skins");
        if (!Directory.Exists(skinsDir))
            return list;

        foreach (string dir in Directory.GetDirectories(skinsDir))
        {
            string name = Path.GetFileName(dir);
            list.Add(new SkinSummary
            {
                Name = name,
                Source = "stable",
                PathOrId = dir
            });
        }

        return list;
    }

    public static IEnumerable<StableBeatmapEntry> EnumerateBeatmaps(string dbPath)
    {
        using var fs = new FileStream(dbPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var br = new BinaryReader(fs, Encoding.UTF8);

        int version = br.ReadInt32();
        _ = br.ReadInt32(); // folder count
        _ = br.ReadBoolean(); // account unlocked
        _ = br.ReadInt64(); // unlock date
        _ = ReadOsuString(br); // player name
        int count = br.ReadInt32();

        for (int i = 0; i < count; i++)
        {
            if (version < 20191106)
                _ = br.ReadInt32(); // entry size

            string artist = ReadOsuString(br);
            string artistU = ReadOsuString(br);
            string title = ReadOsuString(br);
            string titleU = ReadOsuString(br);
            string creator = ReadOsuString(br);
            string difficulty = ReadOsuString(br);
            string audio = ReadOsuString(br);
            string md5 = ReadOsuString(br);
            string osuFile = ReadOsuString(br);
            _ = br.ReadByte(); // ranked status
            _ = br.ReadUInt16(); // hitcircles
            _ = br.ReadUInt16(); // sliders
            _ = br.ReadUInt16(); // spinners
            _ = br.ReadInt64(); // last modification time

            float ar = version < 20140609 ? br.ReadByte() : br.ReadSingle();
            float cs = version < 20140609 ? br.ReadByte() : br.ReadSingle();
            float hp = version < 20140609 ? br.ReadByte() : br.ReadSingle();
            float od = version < 20140609 ? br.ReadByte() : br.ReadSingle();
            _ = br.ReadDouble(); // slider velocity

            double nomodStar = 0;
            double[] modeStars = new double[4];
            if (version >= 20140609)
            {
                for (int m = 0; m < 4; m++)
                {
                    int pairCount = br.ReadInt32();
                    for (int j = 0; j < pairCount; j++)
                    {
                        byte keyType = br.ReadByte(); // 0x08
                        int modBits = br.ReadInt32();
                        byte valType = br.ReadByte(); // 0x0c (float, >=20250107) or 0x0d (double)
                        double val = valType == 0x0c ? br.ReadSingle() : br.ReadDouble();
                        if (modBits == 0)
                            modeStars[m] = val;
                    }
                }
            }

            _ = br.ReadInt32(); // drain time
            int totalTime = br.ReadInt32();
            _ = br.ReadInt32(); // preview point

            int tpCount = br.ReadInt32();
            double firstBpm = 0;
            for (int t = 0; t < tpCount; t++)
            {
                double beatLen = br.ReadDouble();
                _ = br.ReadDouble(); // offset
                bool inherited = br.ReadBoolean();
                if (inherited && beatLen > 0 && firstBpm == 0)
                    firstBpm = Math.Round(60000.0 / beatLen, 2);
            }

            int beatmapId = br.ReadInt32();
            int beatmapSetId = br.ReadInt32();
            _ = br.ReadInt32(); // thread id
            _ = br.ReadBytes(4); // 4 grades
            _ = br.ReadInt16(); // local offset
            _ = br.ReadSingle(); // stack leniency
            byte mode = br.ReadByte();
            _ = ReadOsuString(br); // source
            _ = ReadOsuString(br); // tags
            _ = br.ReadInt16(); // online offset
            _ = ReadOsuString(br); // title font
            _ = br.ReadBoolean(); // unplayed
            _ = br.ReadInt64(); // last played
            _ = br.ReadBoolean(); // isOsz2
            string folderName = ReadOsuString(br);
            _ = br.ReadInt64(); // last checked
            _ = br.ReadBytes(5); // ignore sound/skin/storyboard/video/visual override
            if (version < 20140609)
                _ = br.ReadInt16();
            _ = br.ReadInt32(); // last mod time
            _ = br.ReadByte(); // mania scroll speed

            if (mode < 4)
                nomodStar = modeStars[mode];

            yield return new StableBeatmapEntry
            {
                Artist = artist,
                ArtistUnicode = string.IsNullOrEmpty(artistU) ? artist : artistU,
                Title = title,
                TitleUnicode = string.IsNullOrEmpty(titleU) ? title : titleU,
                Creator = creator,
                Difficulty = difficulty,
                AudioFile = audio,
                Md5Hash = md5,
                OsuFileName = osuFile,
                FolderName = folderName,
                Ar = ar,
                Cs = cs,
                Hp = hp,
                Od = od,
                StarRating = Math.Round(nomodStar, 2),
                TotalTimeMs = totalTime,
                Mode = mode,
                BeatmapId = beatmapId,
                BeatmapSetId = beatmapSetId,
                Bpm = firstBpm
            };
        }
    }

    private static string ReadOsuString(BinaryReader br)
    {
        byte indicator = br.ReadByte();
        if (indicator == 0x00)
            return string.Empty;
        if (indicator != 0x0b)
            throw new InvalidDataException($"Invalid osu! string prefix byte: 0x{indicator:X2}");

        int length = ReadUleb128(br);
        byte[] bytes = br.ReadBytes(length);
        return Encoding.UTF8.GetString(bytes);
    }

    private static int ReadUleb128(BinaryReader br)
    {
        int result = 0;
        int shift = 0;
        while (true)
        {
            byte b = br.ReadByte();
            result |= (b & 0x7f) << shift;
            if ((b & 0x80) == 0)
                break;
            shift += 7;
        }
        return result;
    }
}
