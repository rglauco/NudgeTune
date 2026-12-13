using System.Diagnostics;
using NudgeTune.Core;
using NudgeTune.Core.Mpv;
using Xunit;
using Xunit.Abstractions;

namespace NudgeTune.Tests;

/// <summary>Cambio di diapason durante la riproduzione reale: sink virtuale PulseAudio/PipeWire + cattura dal monitor.</summary>
public class LiveChangeTests(ITestOutputHelper log) : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("nudgetune").FullName;
    string? moduleId;
    const string Sink = "nudgetune_test";
    public void Dispose()
    {
        if (moduleId != null) Sh("pactl", $"unload-module {moduleId}");
        Directory.Delete(dir, true);
    }

    static string Sh(string exe, string args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(exe, args) { RedirectStandardOutput = true, RedirectStandardError = true })!;
            var o = p.StandardOutput.ReadToEnd(); p.WaitForExit(); return p.ExitCode == 0 ? o.Trim() : "";
        }
        catch { return ""; }
    }
    static bool Has(string t) => Sh("which", t) != "";

    /// <summary>Riproduce a 48 kHz, cambia diapason alle posizioni date, ritorna l'audio catturato (mono, float).</summary>
    float[] PlayWithChanges(PitchMode mode, double seconds, (double at, double target)[] changes, double startSource = 442, (double at, double tempo)[]? tempos = null)
    {
        var src = Path.Combine(dir, "s.wav"); var raw = Path.Combine(dir, "cap.raw");
        Sh("ffmpeg", $"-loglevel error -y -f lavfi -i sine=frequency=442:sample_rate=48000:duration={seconds.ToString(System.Globalization.CultureInfo.InvariantCulture)} -af volume=4 -c:a pcm_s16le {src}");
        moduleId = Sh("pactl", $"load-module module-null-sink sink_name={Sink} rate=48000 channels=1 channel_map=mono");
        Assert.NotEqual("", moduleId);
        var rec = Process.Start(new ProcessStartInfo("sh", $"-c \"exec parec -d {Sink}.monitor --format=s16le --rate=48000 --channels=1 --raw > {raw}\""))!;
        Thread.Sleep(400);
        using (var e = new PlayerEngine(new Dictionary<string, string> { ["vo"] = "null", ["ao"] = "pulse", ["audio-device"] = $"pulse/{Sink}", ["keep-open"] = "no" }))
        {
            var done = new ManualResetEventSlim();
            e.EndOfFile += _ => done.Set();
            e.SetMode(mode); e.SetPitch(442, startSource);
            e.Open(src);
            var sw = Stopwatch.StartNew(); int i = 0, ti = 0;
            while (!done.IsSet && sw.Elapsed.TotalSeconds < seconds + 10)
            {
                if (tempos != null && ti < tempos.Length && e.Position >= tempos[ti].at) { e.SetTempo(tempos[ti].tempo); ti++; }
                if (i < changes.Length && e.Position >= changes[i].at) { e.SetPitch(442, changes[i].target); log.WriteLine($"pos={e.Position:F3} -> {changes[i].target}"); i++; }
                Thread.Sleep(2);
            }
            Thread.Sleep(300);
            log.WriteLine($"wall={sw.Elapsed.TotalSeconds:F2}s cambi={i}/{changes.Length}");
        }
        Thread.Sleep(300); Sh("kill", $"-INT {rec.Id}"); rec.WaitForExit();
        var b = File.ReadAllBytes(raw);
        log.WriteLine($"catturati {b.Length} byte; sink={Sh("pactl", "list short sinks").Replace('\n', '|')}");
        var s = new float[b.Length / 2];
        for (int k = 0; k < s.Length; k++) s[k] = BitConverter.ToInt16(b, k * 2) / 32768f;
        return s;
    }

    /// <summary>Metà-ampiezza stimata dalla derivata seconda: per una sinusoide d2 ≤ A·ω². Un click la supera di molto.</summary>
    (double maxRatio, int at) ClickScore(float[] s, double hz = 442)
    {
        // regione attiva: dove il segnale supera 0.2
        Assert.True(s.Any(v => Math.Abs(v) > 0.2), "cattura vuota/silenziosa: l'audio non è arrivato al sink di test");
        int a = Array.FindIndex(s, v => Math.Abs(v) > 0.2) + 4800, z = Array.FindLastIndex(s, v => Math.Abs(v) > 0.2) - 4800;
        double w = 2 * Math.PI * hz / 48000, expected = 0.5 * w * w * 1.02, max = 0; int at = 0;
        for (int n = a + 2; n < z; n++)
        {
            double d2 = Math.Abs(s[n] - 2 * s[n - 1] + s[n - 2]);
            if (d2 > max) { max = d2; at = n; }
        }
        for (int n = a + 2; n < z; n++)
            if (Math.Abs(s[n] - 2 * s[n - 1] + s[n - 2]) > 3 * expected) { log.WriteLine($"  picco @cattura {n / 48000.0:F3}s (riprod. ≈{(n - a) / 48000.0 + 0.1:F3}s)"); n += 2400; }
        log.WriteLine($"regione {a / 48000.0:F2}s..{z / 48000.0:F2}s, max|d2|={max:E3} atteso≤{expected:E3}, rapporto={max / expected:F2} @ {at / 48000.0:F3}s");
        return (max / expected, at);
    }

    [SkippableFact]
    public void Control_no_changes_baseline()
    {
        Skip.IfNot(Has("mpv") && Has("ffmpeg") && Has("pactl") && Has("parec"), "serve mpv/ffmpeg/PulseAudio-PipeWire");
        var (ratio, _) = ClickScore(PlayWithChanges(PitchMode.Varispeed, 12, []));
        log.WriteLine($"baseline senza cambi: rapporto {ratio:F2}");
    }

    [SkippableTheory]
    [InlineData(PitchMode.Varispeed)]
    [InlineData(PitchMode.KeepTempo)]
    public void No_clicks_stepping_down_from_unity(PitchMode mode)
    {
        Skip.IfNot(Has("mpv") && Has("ffmpeg") && Has("pactl") && Has("parec"), "serve mpv/ffmpeg/PulseAudio-PipeWire");
        var ch = new List<(double, double)>(); double t = 2.0, hz = 442.0;
        for (int k = 0; k < 20; k++) { hz = Math.Round(hz - 0.1, 1); ch.Add((t, hz)); t += 0.12; }
        for (int k = 0; k < 2; k++) { hz -= 1.0; ch.Add((t, hz)); t += 0.5; }
        var s = PlayWithChanges(mode, t + 2.5, ch.ToArray(), startSource: 442);
        var (r, _) = ClickScore(s);
        Assert.True(r < 3, $"possibile click: rapporto {r:F1}");
    }

    /// <summary>Uso reale: tasto Shift+↑/↓ premuto ripetutamente (0,1 Hz ogni 120 ms), poi passi da 1 Hz.</summary>
    [SkippableTheory]
    [InlineData(PitchMode.Varispeed, 440.0)]   // sorgente 442 → il rapporto attraversa 1,0 quando target = 442
    [InlineData(PitchMode.Varispeed, 438.0)]
    [InlineData(PitchMode.KeepTempo, 440.0)]
    public void No_clicks_with_key_repeat_steps(PitchMode mode, double startTarget)
    {
        Skip.IfNot(Has("mpv") && Has("ffmpeg") && Has("pactl") && Has("parec"), "serve mpv/ffmpeg/PulseAudio-PipeWire");
        var ch = new List<(double, double)>(); double t = 2.0, hz = startTarget;
        while (hz < 442.0 - 1e-9) { hz = Math.Round(hz + 0.1, 1); ch.Add((t, hz)); t += 0.12; }     // salita a passi da 0,1 Hz
        for (int k = 0; k < 3; k++) { hz -= 1.0; ch.Add((t, hz)); t += 0.5; }                      // tre passi da 1 Hz verso il basso
        var s = PlayWithChanges(mode, t + 2.5, ch.ToArray(), startSource: startTarget);
        log.WriteLine($"{ch.Count} cambi, fino a {t:F1}s");
        var (r, _) = ClickScore(s);
        Assert.True(r < 3, $"possibile click: rapporto {r:F1}");
    }

    [SkippableTheory]
    [InlineData(PitchMode.Varispeed)]
    [InlineData(PitchMode.KeepTempo)]
    public void No_clicks_when_changing_pitch_live(PitchMode mode)
    {
        Skip.IfNot(Has("mpv") && Has("ffmpeg") && Has("pactl") && Has("parec"), "serve mpv/ffmpeg/PulseAudio-PipeWire");
        var s = PlayWithChanges(mode, 12, [(3, 441.9), (4, 441.8), (5, 440), (6, 438.5), (7, 438), (8, 442), (9, 444.5)]);
        var (ratio, _) = ClickScore(s);
        Assert.True(ratio < 3, $"possibile click: rapporto {ratio:F1}");
    }

    [SkippableFact]
    public void No_clicks_when_changing_tempo_live()
    {
        Skip.IfNot(Has("mpv") && Has("ffmpeg") && Has("pactl") && Has("parec"), "serve mpv/ffmpeg/PulseAudio-PipeWire");
        // passi da 5% come un controllo a pulsanti: giù fino a 70%, poi su fino a 120%, poi ritorno a 100%
        var t = new List<(double, double)>(); double at = 2.5, v = 1.0;
        while (v > 0.70 + 1e-9) { v = Math.Round(v - 0.05, 2); t.Add((at, v)); at += 0.4; }
        while (v < 1.20 - 1e-9) { v = Math.Round(v + 0.05, 2); t.Add((at, v)); at += 0.4; }
        while (v > 1.0 + 1e-9) { v = Math.Round(v - 0.05, 2); t.Add((at, v)); at += 0.4; }
        var s = PlayWithChanges(PitchMode.KeepTempo, at + 3, [], 440, t.ToArray());
        var (r, _) = ClickScore(s, 442);
        Assert.True(r < 3, $"possibile click: rapporto {r:F1}");
    }
}
