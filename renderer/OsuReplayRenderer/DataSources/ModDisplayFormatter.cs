using System.Globalization;
using System.Text.Json;
using osu.Game.Rulesets.Mods;

namespace OsuReplayRenderer.DataSources;

/// <summary>
/// Formats osu!lazer and osu!stable mods with their custom parameters
/// (e.g., DT(1.2x), NC(1.35x), HT(0.85x), DA(AR9.5/OD9), WU(1.0->1.5x), RD(#1234)).
/// </summary>
public static class ModDisplayFormatter
{
    public static string[] FormatLazerModsJson(string? modsJson)
    {
        if (string.IsNullOrWhiteSpace(modsJson))
            return Array.Empty<string>();

        try
        {
            using var doc = JsonDocument.Parse(modsJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                return Array.Empty<string>();

            var list = new List<string>();
            foreach (var elem in doc.RootElement.EnumerateArray())
            {
                if (elem.ValueKind != JsonValueKind.Object)
                    continue;
                if (!elem.TryGetProperty("acronym", out var acrProp) || acrProp.ValueKind != JsonValueKind.String)
                    continue;

                string acr = (acrProp.GetString() ?? string.Empty).Trim().ToUpperInvariant();
                if (string.IsNullOrEmpty(acr))
                    continue;

                JsonElement settings = default;
                bool hasSettings = elem.TryGetProperty("settings", out settings) && settings.ValueKind == JsonValueKind.Object;
                list.Add(hasSettings ? FormatFromSettings(acr, settings) : acr);
            }
            return list.ToArray();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    private static string FormatFromSettings(string acr, JsonElement settings)
    {
        switch (acr)
        {
            case "DT":
            case "NC":
                if (TryGetDouble(settings, "speed_change", out double dtRate) && Math.Abs(dtRate - 1.5) > 0.005)
                    return $"{acr}({FormatRate(dtRate)}x)";
                return acr;

            case "HT":
            case "DC":
                if (TryGetDouble(settings, "speed_change", out double htRate) && Math.Abs(htRate - 0.75) > 0.005)
                    return $"{acr}({FormatRate(htRate)}x)";
                return acr;

            case "WU":
            case "WD":
                {
                    bool hasInit = TryGetDouble(settings, "initial_rate", out double initRate);
                    bool hasFinal = TryGetDouble(settings, "final_rate", out double finalRate);
                    if (hasInit && hasFinal)
                        return $"{acr}({FormatRate(initRate)}->{FormatRate(finalRate)}x)";
                    return acr;
                }

            case "DA":
                {
                    var parts = new List<string>();
                    if (TryGetDouble(settings, "circle_size", out double cs)) parts.Add($"CS{FormatNum(cs)}");
                    if (TryGetDouble(settings, "approach_rate", out double ar)) parts.Add($"AR{FormatNum(ar)}");
                    if (TryGetDouble(settings, "overall_difficulty", out double od)) parts.Add($"OD{FormatNum(od)}");
                    if (TryGetDouble(settings, "drain_rate", out double hp)) parts.Add($"HP{FormatNum(hp)}");
                    return parts.Count > 0 ? $"DA({string.Join("/", parts)})" : acr;
                }

            case "AS":
                if (TryGetDouble(settings, "initial_rate", out double asRate) && Math.Abs(asRate - 1.0) > 0.005)
                    return $"{acr}({FormatRate(asRate)}x)";
                return acr;

            case "RD":
                if (TryGetInt(settings, "seed", out int seed))
                    return $"RD(#{seed})";
                return acr;

            case "CL":
                return "CL";

            default:
                if (TryGetDouble(settings, "speed_change", out double rate) && Math.Abs(rate - 1.0) > 0.005)
                    return $"{acr}({FormatRate(rate)}x)";
                return acr;
        }
    }

    public static string[] FormatOsuMods(IEnumerable<Mod>? mods)
    {
        if (mods == null)
            return Array.Empty<string>();

        var list = new List<string>();
        foreach (var mod in mods)
        {
            if (mod == null) continue;
            string acr = (mod.Acronym ?? string.Empty).Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(acr)) continue;

            try
            {
                if (mod is ModRateAdjust ra)
                {
                    double val = ra.SpeedChange.Value;
                    double def = ra.SpeedChange.Default;
                    if (Math.Abs(val - def) > 0.005)
                    {
                        list.Add($"{acr}({FormatRate(val)}x)");
                        continue;
                    }
                    list.Add(acr);
                    continue;
                }

                if (mod is ModTimeRamp tr)
                {
                    double init = tr.InitialRate.Value;
                    double fin = tr.FinalRate.Value;
                    list.Add($"{acr}({FormatRate(init)}->{FormatRate(fin)}x)");
                    continue;
                }

                if (mod is ModDifficultyAdjust da)
                {
                    var parts = new List<string>();
                    TryAppendDifficultyProp(da, "CircleSize", "CS", parts);
                    TryAppendDifficultyProp(da, "ApproachRate", "AR", parts);
                    TryAppendDifficultyProp(da, "OverallDifficulty", "OD", parts);
                    TryAppendDifficultyProp(da, "DrainRate", "HP", parts);
                    list.Add(parts.Count > 0 ? $"DA({string.Join("/", parts)})" : acr);
                    continue;
                }
            }
            catch { }

            list.Add(acr);
        }
        return list.ToArray();
    }

    private static void TryAppendDifficultyProp(ModDifficultyAdjust da, string propName, string label, List<string> parts)
    {
        try
        {
            var prop = da.GetType().GetProperty(propName);
            var bindable = prop?.GetValue(da);
            var valObj = bindable?.GetType().GetProperty("Value")?.GetValue(bindable);
            if (valObj is float fv && float.IsFinite(fv))
                parts.Add($"{label}{FormatNum(fv)}");
            else if (valObj is double dv && double.IsFinite(dv))
                parts.Add($"{label}{FormatNum(dv)}");
        }
        catch { }
    }

    private static bool TryGetDouble(JsonElement obj, string prop, out double val)
    {
        val = 0;
        if (obj.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out val))
            return double.IsFinite(val);
        return false;
    }

    private static bool TryGetInt(JsonElement obj, string prop, out int val)
    {
        val = 0;
        if (obj.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out val))
            return true;
        return false;
    }

    public static string FormatRate(double r) => r.ToString("0.##", CultureInfo.InvariantCulture);

    private static string FormatNum(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);
}
