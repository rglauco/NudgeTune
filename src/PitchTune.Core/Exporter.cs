using System.Diagnostics;
using System.Globalization;
using PitchTune.Core.Mpv;

namespace PitchTune.Core;

/// <param name="SourceHz">Diapason della registrazione.</param>
/// <param name="TargetHz">Diapason dello strumento.</param>
/// <param name="Mode">Varispeed (solo ricampionamento) o KeepTempo (Rubber Band).</param>
/// <param name="Tempo">Velocità (1,0 = originale); ha effetto solo in KeepTempo, come nel lettore.</param>
public sealed record ExportOptions(double SourceHz, double TargetHz, PitchMode Mode = PitchMode.Varispeed, double Tempo = 1.0);

/// <summary>
/// Esporta il file con la correzione applicata. L'audio è renderizzato da libmpv con la stessa elaborazione del lettore
/// (quindi il risultato è quello che si ascolta), poi ffmpeg codifica e, per i video, riallinea le immagini alla nuova velocità.
/// </summary>
public static class Exporter
{
    static readonly string[] VideoInputs = ["mp4", "m4v", "mkv", "mov", "webm", "avi"];
    public static readonly string[] OutputExtensions = ["mp3", "m4a", "flac", "wav", "ogg", "opus", "mp4", "mkv"];

    public static string? FindFfmpeg()
    {
        var exe = OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";
        var local = Path.Combine(AppContext.BaseDirectory, exe);
        if (File.Exists(local)) return local;
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try { var p = Path.Combine(dir.Trim('"'), exe); if (File.Exists(p)) return p; } catch { }
        }
        return null;
    }

    /// <summary>Nome suggerito: "brano (440.0 Hz).mp3".</summary>
    public static string SuggestedName(string input, ExportOptions o)
    {
        var ext = Path.GetExtension(input).TrimStart('.').ToLowerInvariant();
        if (!OutputExtensions.Contains(ext)) ext = "mp3";
        return $"{Path.GetFileNameWithoutExtension(input)} ({o.TargetHz.ToString("0.0", CultureInfo.InvariantCulture)} Hz).{ext}";
    }

    public static async Task ExportAsync(string input, string output, ExportOptions o, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var ffmpeg = FindFfmpeg() ?? throw new InvalidOperationException(
            "ffmpeg non trovato. Copia ffmpeg" + (OperatingSystem.IsWindows() ? ".exe" : "") + " nella cartella del programma o installalo nel PATH.");

        var outExt = Path.GetExtension(output).TrimStart('.').ToLowerInvariant();
        var codec = AudioArgs(outExt) ?? throw new InvalidOperationException($"Formato di uscita non supportato: .{outExt}");
        bool hasVideo = VideoInputs.Contains(Path.GetExtension(input).TrimStart('.').ToLowerInvariant());
        bool videoOut = hasVideo && outExt is "mp4" or "mkv";
        double ratio = PitchMath.Ratio(o.SourceHz, o.TargetHz);
        double speed = o.Mode == PitchMode.KeepTempo ? Math.Clamp(o.Tempo, PlayerEngine.MinTempo, PlayerEngine.MaxTempo) : ratio;

        var tmp = Path.Combine(Path.GetTempPath(), $"pitchtune-{Guid.NewGuid():N}.wav");
        try
        {
            // 1) audio elaborato come nel lettore (0..60 %)
            var phase1 = progress == null ? null : new Progress<double>(p => progress.Report(p * 0.6));
            double dur = await OfflineRender.RunAsync(input, tmp, null, e =>
            {
                e.SetMode(o.Mode); e.SetPitch(o.SourceHz, o.TargetHz);
                if (o.Mode == PitchMode.KeepTempo) e.SetTempo(o.Tempo);
            }, phase1, ct).ConfigureAwait(false);

            // 2) codifica con ffmpeg (60..100 %)
            var psi = new ProcessStartInfo(ffmpeg) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            void A(params string[] a) { foreach (var x in a) psi.ArgumentList.Add(x); }
            A("-hide_banner", "-loglevel", "error", "-y", "-nostdin", "-progress", "pipe:1", "-nostats");
            if (videoOut)
            {
                A("-i", input, "-i", tmp, "-map", "0:v:0", "-map", "1:a:0", "-map_metadata", "0");
                A("-vf", $"setpts=PTS/{speed.ToString("R", CultureInfo.InvariantCulture)}", "-fps_mode", "passthrough",
                  "-c:v", "libx264", "-preset", "medium", "-crf", "18", "-pix_fmt", "yuv420p");
            }
            else A("-i", tmp, "-i", input, "-map", "0:a:0", "-map_metadata", "1", "-vn");   // tag (titolo, artista…) dal file originale
            A(codec);
            A(output);

            double expected = dur / speed;
            using var p = Process.Start(psi) ?? throw new InvalidOperationException("Impossibile avviare ffmpeg.");
            using var reg = ct.Register(() => { try { p.Kill(true); } catch { } });
            var err = p.StandardError.ReadToEndAsync();
            string? line;
            while ((line = await p.StandardOutput.ReadLineAsync().ConfigureAwait(false)) != null)
                if (line.StartsWith("out_time_us=") && long.TryParse(line.AsSpan(12), out var us) && expected > 0)
                    progress?.Report(0.6 + 0.4 * Math.Clamp(us / 1e6 / expected, 0, 1));
            await p.WaitForExitAsync(ct).ConfigureAwait(false);
            if (p.ExitCode != 0) throw new InvalidOperationException("ffmpeg ha fallito: " + (await err.ConfigureAwait(false)).Trim());
            progress?.Report(1);
        }
        catch { try { if (File.Exists(output)) File.Delete(output); } catch { } throw; }
        finally { try { File.Delete(tmp); } catch { } }
    }

    static string[]? AudioArgs(string ext) => ext switch
    {
        "mp3" => ["-c:a", "libmp3lame", "-q:a", "2"],
        "m4a" or "mp4" or "mkv" => ["-c:a", "aac", "-b:a", "256k"],
        "flac" => ["-c:a", "flac"],
        "wav" => ["-c:a", "pcm_s16le"],
        "ogg" => ["-c:a", "libvorbis", "-q:a", "6"],
        "opus" => ["-c:a", "libopus", "-b:a", "192k"],
        _ => null,
    };
}
