using System.Diagnostics;
using NudgeTune.Core;
using NudgeTune.Core.Mpv;
using Xunit;
using Xunit.Abstractions;

namespace NudgeTune.Tests;

/// <summary>Passando da un file all'altro (stesso formato audio) la correzione impostata deve restare attiva senza ritocchi.</summary>
public class TrackChangeTests(ITestOutputHelper log) : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("nudgetune").FullName;
    public void Dispose() => Directory.Delete(dir, true);

    static bool Has(string t) { try { using var p = Process.Start(new ProcessStartInfo(t, t == "pactl" ? "--version" : "-version") { RedirectStandardOutput = true, RedirectStandardError = true })!; p.WaitForExit(); return true; } catch { return false; } }

    string Make(string name, double hz)
    {
        var f = Path.Combine(dir, name);
        var psi = new ProcessStartInfo("ffmpeg") { RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var a in $"-loglevel error -y -f lavfi -i sine=frequency={hz}:sample_rate=44100:duration=6 -c:a libmp3lame {f}".Split(' ')) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!; p.WaitForExit(); Assert.Equal(0, p.ExitCode);
        return f;
    }

    static void WaitLoaded(PlayerEngine e, Action open)
    {
        var loaded = new ManualResetEventSlim(); void h() => loaded.Set();
        e.FileLoaded += h; open(); Assert.True(loaded.Wait(5000), "file non caricato"); e.FileLoaded -= h;
        Thread.Sleep(800);   // tempo per l'eventuale audio-reconfig
    }

    [Theory]
    [InlineData(PitchMode.Varispeed)]
    [InlineData(PitchMode.KeepTempo)]
    public void Correction_survives_track_change(PitchMode mode)
    {
        if (!Has("ffmpeg")) return;
        var a = Make("a.mp3", 442); var b = Make("b.mp3", 442);
        string? module = null; var opts = new Dictionary<string, string> { ["vo"] = "null", ["ao"] = "null", ["keep-open"] = "yes" };
        if (Has("pactl")) { using var pr = Process.Start(new ProcessStartInfo("pactl", "load-module module-null-sink sink_name=nt_trk") { RedirectStandardOutput = true })!; module = pr.StandardOutput.ReadToEnd().Trim(); pr.WaitForExit();
            if (pr.ExitCode == 0) { opts["ao"] = "pulse"; opts["audio-device"] = "pulse/nt_trk"; } }
        try {
        using var e = new PlayerEngine(opts);
        e.SetMode(mode); e.SetPitch(442, 440);   // come fa l'app prima di ogni Open
        double want = PitchMath.Ratio(442, 440);
        WaitLoaded(e, () => e.Open(a));
        log.WriteLine($"brano 1: speed={e.Get("speed")}");
        WaitLoaded(e, () => e.Open(b));
        log.WriteLine($"brano 2: speed={e.Get("speed")}");
        if (mode == PitchMode.Varispeed) Assert.Equal(want, double.Parse(e.Get("speed")!, System.Globalization.CultureInfo.InvariantCulture), 6);
        else
        {
            Assert.Equal(1.0, double.Parse(e.Get("speed")!, System.Globalization.CultureInfo.InvariantCulture), 6);
            log.WriteLine("af=" + e.Get("af")); Assert.Contains("0.99547", e.Get("af") ?? "");   // il filtro Rubber Band è ancora nella catena col rapporto giusto
        }
        } finally { if (!string.IsNullOrEmpty(module)) Process.Start("pactl", $"unload-module {module}")?.WaitForExit(); }
    }

    /// <summary>Passaggio automatico a fine brano (come nell'app: EndOfFile → apre il successivo), ripetuto per scovare le gare tra thread.</summary>
    [Fact]
    public void Correction_survives_auto_advance_at_end_of_file()
    {
        if (!Has("ffmpeg")) return;
        var files = Enumerable.Range(0, 6).Select(i => MakeShort($"t{i}.mp3", 442, 1.0)).ToArray();
        string? module = null; var opts = new Dictionary<string, string> { ["vo"] = "null", ["ao"] = "null", ["keep-open"] = "yes" };
        if (Has("pactl")) { using var pr = Process.Start(new ProcessStartInfo("pactl", "load-module module-null-sink sink_name=nt_trk2") { RedirectStandardOutput = true })!; module = pr.StandardOutput.ReadToEnd().Trim(); pr.WaitForExit();
            if (pr.ExitCode == 0) { opts["ao"] = "pulse"; opts["audio-device"] = "pulse/nt_trk2"; } }
        try
        {
            using var e = new PlayerEngine(opts);
            double want = PitchMath.Ratio(442, 440);
            e.SetMode(PitchMode.Varispeed); e.SetPitch(442, 440);
            var bad = new List<string>();
            e.Open(files[0]);
            for (int k = 1; k < files.Length; k++)
            {
                // come Tick() dell'app: si aspetta eof-reached (keep-open) controllandolo ogni 100 ms, poi si apre il brano successivo
                var sw = Stopwatch.StartNew();
                while (e.Get("eof-reached") != "yes") { Assert.True(sw.Elapsed.TotalSeconds < 15, "fine brano non raggiunta"); Thread.Sleep(100); }
                e.SetPitch(442, 440); e.Open(files[k]);
                Thread.Sleep(700);
                double sp = double.Parse(e.Get("speed")!, System.Globalization.CultureInfo.InvariantCulture);
                log.WriteLine($"brano {k + 1}: speed={sp}");
                if (Math.Abs(sp - want) > 1e-6) bad.Add($"brano {k + 1}: speed={sp}");
            }
            Assert.Empty(bad);
        }
        finally { if (!string.IsNullOrEmpty(module)) Process.Start("pactl", $"unload-module {module}")?.WaitForExit(); }
    }

    string MakeShort(string name, double hz, double seconds)
    {
        var f = Path.Combine(dir, name);
        var psi = new ProcessStartInfo("ffmpeg") { RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var a in $"-loglevel error -y -f lavfi -i sine=frequency={hz}:sample_rate=44100:duration={seconds.ToString(System.Globalization.CultureInfo.InvariantCulture)} -c:a libmp3lame {f}".Split(' ')) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!; p.WaitForExit(); Assert.Equal(0, p.ExitCode);
        return f;
    }
}
