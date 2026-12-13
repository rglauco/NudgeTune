using System.Globalization;
using NudgeTune.Core;

namespace NudgeTune.App;

/// <summary>
/// Interfaccia bilingue (it/en). La lingua segue il sistema; si può forzare con la variabile NUDGETUNE_LANG=it|en
/// oppure con la riga "lang=it" (o "lang=en") in settings.txt. Ogni testo è una coppia italiano/inglese accanto al punto d'uso.
/// </summary>
static class L
{
    public static bool Italian { get; }
    public static CultureInfo Culture { get; }

    static L()
    {
        var code = Environment.GetEnvironmentVariable("NUDGETUNE_LANG");
        if (string.IsNullOrWhiteSpace(code))
        {
            try
            {
                code = File.ReadAllLines(FileProfileStore.DefaultPath("settings.txt"))
                    .Select(l => l.Split('=', 2)).FirstOrDefault(kv => kv.Length == 2 && kv[0].Trim() == "lang")?[1];
            }
            catch { }
        }
        code = string.IsNullOrWhiteSpace(code) ? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName : code.Trim();
        Italian = code.StartsWith("it", StringComparison.OrdinalIgnoreCase);
        Culture = CultureInfo.GetCultureInfo(Italian ? "it-IT" : "en-US");
    }

    public static string T(string it, string en) => Italian ? it : en;
}
