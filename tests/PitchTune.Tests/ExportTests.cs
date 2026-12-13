using System.Diagnostics;
using System.Globalization;
using PitchTune.Core;
using PitchTune.Core.Analysis;
using PitchTune.Core.Mpv;
using Xunit;

namespace PitchTune.Tests;

public class ExportTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("ptexp").FullName;
    public void Dispose() => Directory.Delete(dir, true);

    static string Run(string tool, params string[] args)
    {
        var psi = new ProcessStartInfo(tool) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var o = p.StandardOutput.ReadToEnd(); p.StandardError.ReadToEnd(); p.WaitForExit();
        Assert.Equal(0, p.ExitCode);
        return o;
    }

    static bool Tools() { try { Run("ffmpeg", "-version"); Run("ffprobe", "-version"); Run("mpv", "--version"); return true; } catch { return false; } }

    float[] Decode(string file, out double seconds)
    {
        var wav = Path.Combine(dir, "dec.wav");
        Run("ffmpeg", "-loglevel", "error", "-y", "-i", file, "-ac", "1", "-ar", "48000", "-c:a", "pcm_s16le", wav);
        var x = AudioDecoder.ReadWavS16(wav);
        seconds = x.Length / 48000.0;
        return x;
    }

    static double Freq(float[] x) => Fft.DominantFrequency(x[(2 * 48000)..(2 * 48000 + 131072 * 2)], 48000);

    double StreamDuration(string file, string type) =>
        double.Parse(Run("ffprobe", "-v", "error", "-select_streams", type, "-show_entries", "stream=duration", "-of", "csv=p=0", file).Trim().Split('\n')[0], CultureInfo.InvariantCulture);

    string MakeSine(double hz, int seconds, string name = "src.wav")
    {
        var f = Path.Combine(dir, name);
        Run("ffmpeg", "-loglevel", "error", "-y", "-f", "lavfi", "-i", $"sine=frequency={hz.ToString(CultureInfo.InvariantCulture)}:sample_rate=48000:duration={seconds}", "-af", "volume=4", "-c:a", "pcm_s16le", f);
        return f;
    }

    [SkippableFact]
    public async Task Export_varispeed_flac_has_target_pitch_and_scaled_duration()
    {
        Skip.IfNot(Tools(), "mpv/ffmpeg/ffprobe non disponibili");
        var src = MakeSine(442, 20); var outp = Path.Combine(dir, "out.flac");
        await Exporter.ExportAsync(src, outp, new ExportOptions(442, 440));
        var x = Decode(outp, out var dur);
        Assert.InRange(Freq(x), 439.95, 440.05);
        Assert.InRange(dur, 20 / PitchMath.Ratio(442, 440) - 0.05, 20 / PitchMath.Ratio(442, 440) + 0.05);
    }

    [SkippableFact]
    public async Task Export_keeptempo_with_slower_tempo_keeps_pitch_and_starts_without_delay()
    {
        Skip.IfNot(Tools(), "mpv/ffmpeg/ffprobe non disponibili");
        var src = MakeSine(442, 20); var outp = Path.Combine(dir, "out.flac");
        await Exporter.ExportAsync(src, outp, new ExportOptions(442, 440, PitchMode.KeepTempo, 0.8));
        var x = Decode(outp, out var dur);
        Assert.InRange(Freq(x), 439.95, 440.05);
        Assert.InRange(dur, 25 - 0.3, 25 + 0.3);                       // 20 s a 80 % = 25 s
        int first = Array.FindIndex(x, v => Math.Abs(v) > 0.1);
        Assert.InRange(first / 48000.0, 0, 0.05);                       // nessun ritardo di Rubber Band all'inizio (audio e video restano allineati)
    }

    [SkippableFact]
    public async Task Export_video_keeps_audio_and_video_in_sync()
    {
        Skip.IfNot(Tools(), "mpv/ffmpeg/ffprobe non disponibili");
        var src = Path.Combine(dir, "v.mp4");
        Run("ffmpeg", "-loglevel", "error", "-y", "-f", "lavfi", "-i", "testsrc2=size=320x180:rate=25", "-f", "lavfi", "-i", "sine=frequency=442:sample_rate=48000",
            "-t", "20", "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p", "-c:a", "aac", src);
        var outp = Path.Combine(dir, "o.mp4");
        await Exporter.ExportAsync(src, outp, new ExportOptions(442, 440));
        double expected = 20 / PitchMath.Ratio(442, 440), v = StreamDuration(outp, "v:0"), a = StreamDuration(outp, "a:0");
        Assert.InRange(v, expected - 0.1, expected + 0.1);
        Assert.InRange(a, expected - 0.1, expected + 0.1);
        Assert.InRange(Math.Abs(v - a), 0, 0.1);
        Assert.InRange(Freq(Decode(outp, out _)), 439.9, 440.1);
    }

    [SkippableFact]
    public async Task Export_failure_leaves_no_partial_file()
    {
        Skip.IfNot(Tools(), "mpv/ffmpeg/ffprobe non disponibili");
        var bad = Path.Combine(dir, "not-audio.mp3"); File.WriteAllText(bad, "questo non è audio");
        var outp = Path.Combine(dir, "x.flac");
        await Assert.ThrowsAnyAsync<Exception>(() => Exporter.ExportAsync(bad, outp, new ExportOptions(442, 440)));
        Assert.False(File.Exists(outp));
    }

    [SkippableFact]
    public async Task Decoder_returns_mono_22k_samples()
    {
        Skip.IfNot(Tools(), "mpv/ffmpeg/ffprobe non disponibili");
        var x = await AudioDecoder.DecodeMonoAsync(MakeSine(442, 10), 22050);
        Assert.InRange(x.Length / 22050.0, 9.9, 10.1);
        Assert.InRange(x.Max(), 0.3, 0.6);
    }
}
