namespace PitchTune.Core.Mpv;

/// <summary>Rendering di un file in un WAV tramite libmpv, senza finestra né dispositivo audio (più veloce del tempo reale).</summary>
internal static class OfflineRender
{
    /// <summary>Ritorna la durata originale del file (secondi). L'engine è chiuso, quindi il WAV è completo, prima del ritorno.</summary>
    public static async Task<double> RunAsync(string input, string wavPath, IDictionary<string, string>? extraOptions,
        Action<PlayerEngine>? configure, IProgress<double>? progress, CancellationToken ct)
    {
        var opts = new Dictionary<string, string>
        {
            ["vo"] = "null", ["ao"] = "pcm", ["ao-pcm-file"] = wavPath, ["keep-open"] = "no", ["vid"] = "no", ["audio-format"] = "s16",
        };
        if (extraOptions != null) foreach (var (k, v) in extraOptions) opts[k] = v;

        using var engine = new PlayerEngine(opts) { ExactOffline = true };
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        engine.EndOfFile += ok => done.TrySetResult(ok);
        configure?.Invoke(engine);
        engine.Open(input);

        double dur = 0;
        while (!done.Task.IsCompleted)
        {
            ct.ThrowIfCancellationRequested();
            await Task.Delay(100, ct).ConfigureAwait(false);
            dur = Math.Max(dur, engine.Duration);
            if (dur > 0) progress?.Report(Math.Clamp(engine.Position / dur, 0, 1));
        }
        if (!await done.Task.ConfigureAwait(false)) throw new InvalidOperationException("mpv non è riuscito a leggere il file.");
        return dur;
    }
}
