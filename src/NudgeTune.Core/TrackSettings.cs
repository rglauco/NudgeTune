using System.Globalization;

namespace NudgeTune.Core;

/// <summary>
/// Impostazioni di un singolo brano: correzione in cent (positiva = più acuto), modalità ("vari" = varispeed, "keep" = Rubber Band)
/// e velocità in percentuale (significativa solo in "keep"). Un campo nullo = "non specificato": per quel campo si eredita dal brano precedente.
/// </summary>
public sealed record TrackSettings(double? CorrectionCents = null, string? Mode = null, double? SpeedPercent = null)
{
    public const string Tag = "#NUDGETUNE:";
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public bool IsEmpty => CorrectionCents is null && Mode is null && SpeedPercent is null;

    /// <summary>Riga per il file .m3u, es. "#NUDGETUNE:correction=81.1;mode=keep;speed=70". Gli altri lettori la ignorano (è un commento).</summary>
    public string ToLine()
    {
        var parts = new List<string>();
        if (CorrectionCents is { } c) parts.Add("correction=" + Math.Round(c, 2).ToString("0.##", Inv));
        if (Mode is "vari" or "keep") parts.Add("mode=" + Mode);
        if (SpeedPercent is { } s) parts.Add("speed=" + Math.Round(s, 1).ToString("0.#", Inv));
        return Tag + string.Join(';', parts);
    }

    /// <summary>Legge una riga "#NUDGETUNE:…". Chiavi sconosciute e valori illeggibili sono ignorati (compatibilità con versioni future).</summary>
    public static TrackSettings? TryParse(string line)
    {
        line = line.Trim();
        if (!line.StartsWith(Tag, StringComparison.OrdinalIgnoreCase)) return null;
        double? cents = null, speed = null; string? mode = null;
        foreach (var part in line[Tag.Length..].Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = part.Split('=', 2); if (kv.Length != 2) continue;
            var v = kv[1].Trim();
            switch (kv[0].Trim().ToLowerInvariant())
            {
                case "correction" when double.TryParse(v, NumberStyles.Float, Inv, out var c) && Math.Abs(c) <= 1200: cents = c; break;
                case "mode" when v is "vari" or "keep": mode = v; break;
                case "speed" when double.TryParse(v, NumberStyles.Float, Inv, out var s) && s is >= 25 and <= 200: speed = s; break;
            }
        }
        var t = new TrackSettings(cents, mode, speed);
        return t.IsEmpty ? null : t;
    }
}

/// <summary>Un brano della playlist con le sue impostazioni (se il file .m3u le conteneva).</summary>
public sealed record PlaylistEntry(string Path, TrackSettings? Settings);
