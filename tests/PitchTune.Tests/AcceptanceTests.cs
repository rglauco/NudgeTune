using System.Diagnostics;
using PitchTune.Core;
using Xunit;

namespace PitchTune.Tests;

/// <summary>Criterio di accettazione: 442 Hz sorgente → 440 Hz target, verificato via FFT sull'audio renderizzato da mpv.</summary>
public class AcceptanceTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("pitchtune").FullName;
    public void Dispose() => Directory.Delete(dir, true);

    static bool Has(string tool)
    {
        try { using var p = Process.Start(new ProcessStartInfo(tool, "-version") { RedirectStandardOutput = true, RedirectStandardError = true })!; p.WaitForExit(); return true; }
        catch { return false; }
    }

    static void Run(string tool, params string[] args)
    {
        var psi = new ProcessStartInfo(tool) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        p.StandardOutput.ReadToEnd(); p.StandardError.ReadToEnd(); p.WaitForExit();
        Assert.Equal(0, p.ExitCode);
    }

    float[] Render(double sourceHz, double targetHz, bool keepTempo, out double seconds)
    {
        var src = Path.Combine(dir, "src.wav"); var raw = Path.Combine(dir, "out.wav"); var pcm = Path.Combine(dir, "out16.wav");
        Run("ffmpeg", "-loglevel", "error", "-y", "-f", "lavfi", "-i", $"sine=frequency={sourceHz.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}:sample_rate=48000:duration=20", "-c:a", "pcm_s16le", src);
        double r = PitchMath.Ratio(sourceHz, targetHz);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        string[] mode = keepTempo
            ? new[] { $"--af=rubberband=pitch-scale={r.ToString("R", inv)}" }
            : new[] { "--audio-pitch-correction=no", $"--speed={r.ToString("R", inv)}" };
        Run("mpv", new[] { "--no-config", "--no-video", "--ao=pcm", $"--ao-pcm-file={raw}" }.Concat(mode).Append(src).ToArray());
        Run("ffmpeg", "-loglevel", "error", "-y", "-i", raw, "-ac", "1", "-ar", "48000", "-c:a", "pcm_s16le", pcm);
        var bytes = File.ReadAllBytes(pcm)[44..];   // header WAV canonico di ffmpeg
        var s = new float[bytes.Length / 2];
        for (int i = 0; i < s.Length; i++) s[i] = BitConverter.ToInt16(bytes, i * 2) / 32768f;
        seconds = s.Length / 48000.0;
        return s[(2 * 48000)..(2 * 48000 + 131072 * 2)];   // salta il transitorio iniziale, ~5,4 s di segnale
    }

    [SkippableFact]
    public void Varispeed_442_to_440()
    {
        Skip.IfNot(Has("mpv") && Has("ffmpeg"), "mpv/ffmpeg non disponibili");
        var f = Fft.DominantFrequency(Render(442, 440, false, out var dur), 48000);
        Assert.InRange(f, 439.95, 440.05);
        Assert.InRange(dur, 20.0 / PitchMath.Ratio(442, 440) - 0.05, 20.0 / PitchMath.Ratio(442, 440) + 0.05); // durata cambiata di +0,45%
    }

    [SkippableFact]
    public void KeepTempo_442_to_440_preserves_duration()
    {
        Skip.IfNot(Has("mpv") && Has("ffmpeg"), "mpv/ffmpeg non disponibili");
        var f = Fft.DominantFrequency(Render(442, 440, true, out var dur), 48000);
        Assert.InRange(f, 439.95, 440.05);
        Assert.InRange(dur, 19.95, 20.2);   // tempo invariato (+ latenza del filtro)
    }

    [SkippableTheory]
    [InlineData(438, 440)] [InlineData(442, 440)] [InlineData(445.5, 440)] [InlineData(440, 442.3)]
    public void Varispeed_granularity(double src, double dst)
    {
        Skip.IfNot(Has("mpv") && Has("ffmpeg"), "mpv/ffmpeg non disponibili");
        Assert.InRange(Fft.DominantFrequency(Render(src, dst, false, out _), 48000), dst - 0.05, dst + 0.05);
    }

    [SkippableTheory]
    [InlineData(0.5)] [InlineData(0.75)] [InlineData(1.25)] [InlineData(1.5)]
    public void Tempo_change_keeps_pitch_corrected(double tempo)
    {
        Skip.IfNot(Has("mpv") && Has("ffmpeg"), "mpv/ffmpeg non disponibili");
        var src = Path.Combine(dir, "src.wav"); var raw = Path.Combine(dir, "out.wav"); var pcm = Path.Combine(dir, "out16.wav");
        Run("ffmpeg", "-loglevel", "error", "-y", "-f", "lavfi", "-i", "sine=frequency=442:sample_rate=48000:duration=40", "-c:a", "pcm_s16le", src);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        // stessa configurazione che usa PlayerEngine quando Tempo != 1
        Run("mpv", "--no-config", "--no-video", "--ao=pcm", $"--ao-pcm-file={raw}", "--audio-pitch-correction=yes",
            $"--speed={tempo.ToString("R", inv)}", $"--af=rubberband=engine=finer:pitch-scale={PitchMath.Ratio(442, 440).ToString("R", inv)}", src);
        Run("ffmpeg", "-loglevel", "error", "-y", "-i", raw, "-ac", "1", "-ar", "48000", "-c:a", "pcm_s16le", pcm);
        var bytes = File.ReadAllBytes(pcm)[44..];
        var s = new float[bytes.Length / 2];
        for (int i = 0; i < s.Length; i++) s[i] = BitConverter.ToInt16(bytes, i * 2) / 32768f;
        double dur = s.Length / 48000.0;
        double f = Fft.DominantFrequency(s[(2 * 48000)..(2 * 48000 + 131072 * 2)], 48000);
        Assert.InRange(f, 439.95, 440.05);                 // l'intonazione resta corretta
        Assert.InRange(dur, 40 / tempo - 0.3, 40 / tempo + 0.3);   // la durata cambia come richiesto
    }
}
