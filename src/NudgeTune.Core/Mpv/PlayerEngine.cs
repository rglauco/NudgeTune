using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using static NudgeTune.Core.Mpv.MpvNative;

namespace NudgeTune.Core.Mpv;

public enum PitchMode { Varispeed, KeepTempo }

public sealed class MpvException(string message, int code) : Exception($"{message}: {Marshal.PtrToStringUTF8(mpv_error_string(code))} ({code})");

public sealed record AudioDevice(string Name, string Description);

/// <summary>
/// Motore di riproduzione su libmpv. Varispeed = proprietà <c>speed</c> con <c>audio-pitch-correction=no</c>;
/// KeepTempo = <c>speed=1</c> + filtro nativo <c>rubberband</c> (motore finer / R3) con pitch-scale cambiato via af-command.
/// </summary>
public sealed class PlayerEngine : IDisposable
{
    const string RbLabel = "pt";
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    IntPtr ctx;
    internal IntPtr Handle => ctx;
    bool rubberbandLoaded;
    Thread? eventThread;
    volatile bool stopping;

    public PitchMode Mode { get; private set; } = PitchMode.Varispeed;
    public double SourceHz { get; private set; } = 440.0;
    public double TargetHz { get; private set; } = 440.0;

    public event Action? FileLoaded;
    volatile bool primed;   // true finché la catena audio non è stata (ri)configurata col resampler attivo
    public event Action<bool>? EndOfFile;   // true = fine naturale, false = errore/stop

    /// <param name="options">Opzioni mpv iniziali (es. wid, vo, ao per i test headless).</param>
    public PlayerEngine(IDictionary<string, string>? options = null)
    {
        EnsureCLocale();
        ctx = mpv_create();
        if (ctx == IntPtr.Zero) throw new InvalidOperationException("mpv_create failed (libmpv not found?).");
        if (Environment.GetEnvironmentVariable("NUDGETUNE_MPVLOG") == "1") { Opt("terminal", "yes"); Opt("msg-level", "all=v"); } else Opt("terminal", "no"); Opt("input-default-bindings", "no"); Opt("input-vo-keyboard", "no");
        Opt("osc", "no"); Opt("config", "no"); Opt("idle", "yes"); Opt("audio-pitch-correction", "no");
        Opt("keep-open", "yes"); Opt("video-sync", "audio");
        if (options != null) foreach (var (k, v) in options) Opt(k, v);
        Check(mpv_initialize(ctx), "mpv_initialize");
        eventThread = new Thread(EventLoop) { IsBackground = true, Name = "mpv-events" };
        eventThread.Start();
    }

    void Opt(string k, string v) => Check(mpv_set_option_string(ctx, k, v), $"opzione {k}");
    static void Check(int rc, string what) { if (rc < 0) throw new MpvException(what, rc); }
    void Set(string name, string value) => Check(mpv_set_property_string(ctx, name, value), $"set {name}");
    void Cmd(params string?[] args) => Check(mpv_command(ctx, [.. args, null]), args[0] ?? "command");

    public string? Get(string name)
    {
        var p = mpv_get_property_string(ctx, name);
        if (p == IntPtr.Zero) return null;
        try { return Marshal.PtrToStringUTF8(p); } finally { mpv_free(p); }
    }
    double? GetD(string name) => double.TryParse(Get(name), NumberStyles.Float, Inv, out var d) ? d : null;

    void EventLoop()
    {
        while (!stopping)
        {
            var ev = Marshal.PtrToStructure<Event>(mpv_wait_event(ctx, 0.25));
            switch ((EventId)ev.EventId)
            {
                case EventId.Shutdown: return;
                case EventId.FileLoaded:
                    // Rete di sicurezza: l'intonazione non deve dipendere solo da audio-reconfig (che con certe uscite audio o a certi
                    // cambi brano può non arrivare dopo l'ultima impostazione: resterebbe la velocità di "priming", cioè nessuna correzione).
                    // `primed` resta com'è: un audio-reconfig successivo riapplica comunque lo stesso valore.
                    try { ApplyPitch(); } catch (MpvException) { }
                    FileLoaded?.Invoke(); break;
                case EventId.AudioReconfig:
                    if (primed) { primed = false; try { ApplyPitch(); } catch (MpvException) { } }
                    break;
                case EventId.EndFile:
                    var ef = Marshal.PtrToStructure<EndFile>(ev.Data);
                    EndOfFile?.Invoke(ef.Reason == 0); break;
            }
        }
    }

    // ---- trasporto ----
    /// <summary>
    /// Scarto minimo di velocità con cui si configura la catena audio (≈0,09 cent): serve ad avere il resampler di mpv
    /// già attivo e con riferimento ≈1,0, così i cambi live di <c>speed</c> entro ±1% usano swr_set_compensation
    /// (continuo, nessun click) invece di reinizializzare il ricampionatore. Il valore esatto è applicato subito dopo (audio-reconfig).
    /// </summary>
    const double PrimingOffset = 1.00005;

    public void Open(string path)
    {
        if (!Stretching && !ExactOffline) { Set("speed", PrimingOffset.ToString("R", Inv)); currentRatio = PrimingOffset; primed = true; }   // prima la velocità, poi il flag: un evento in ritardo non può consumare il flag e lasciare il priming
        else { primed = false; ApplyPitch(); }
        Cmd("loadfile", path, "replace");
        Paused = false;
    }
    public bool Paused { get => Get("pause") == "yes"; set => Set("pause", value ? "yes" : "no"); }
    public void TogglePause() => Paused = !Paused;
    public void SeekRelative(double seconds) => Cmd("seek", seconds.ToString(Inv), "relative+exact");
    public void SeekAbsolute(double seconds) => Cmd("seek", seconds.ToString(Inv), "absolute+exact");
    public double Position => GetD("time-pos") ?? 0;
    public double Duration => GetD("duration") ?? 0;
    public double Volume { get => GetD("volume") ?? 100; set => Set("volume", Math.Clamp(value, 0, 130).ToString(Inv)); }
    public void Stop() => Cmd("stop");

    // ---- loop A–B ----
    public double? LoopA => Num("ab-loop-a");
    public double? LoopB => Num("ab-loop-b");
    double? Num(string prop) => double.TryParse(Get(prop), NumberStyles.Float, Inv, out var d) ? d : null;
    public void SetLoopA(double? seconds) => Set("ab-loop-a", seconds?.ToString("R", Inv) ?? "no");
    public void SetLoopB(double? seconds) => Set("ab-loop-b", seconds?.ToString("R", Inv) ?? "no");
    public void ClearLoop() { SetLoopA(null); SetLoopB(null); }

    // ---- dispositivi audio ----
    public IReadOnlyList<AudioDevice> AudioDevices()
    {
        var json = Get("audio-device-list"); if (json == null) return [];
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.EnumerateArray()
            .Select(e => new AudioDevice(e.GetProperty("name").GetString()!, e.GetProperty("description").GetString()!)).ToList();
    }
    public string AudioDevice { get => Get("audio-device") ?? "auto"; set => Set("audio-device", value); }

    // ---- diapason ----
    double currentRatio = 1.0;

    public void SetPitch(double sourceHz, double targetHz) { SourceHz = sourceHz; TargetHz = targetHz; ApplyPitch(); }
    public void SetMode(PitchMode mode) { Mode = mode; ApplyPitch(); }

    /// <summary>
    /// In varispeed mpv non deve mai ricevere speed == 1.0 esatto: il primo cambio successivo reinizializzerebbe il
    /// ricampionatore (click). Vicino all'unità si usa 1,00002 (+0,035 cent ≈ 0,009 Hz su 440: inudibile e sotto tolleranza).
    /// </summary>
    const double UnityGuard = 1.00002;

    /// <summary>Rendering fuori linea (esportazione/analisi): rapporto esatto, senza gli accorgimenti anti-click della riproduzione dal vivo.</summary>
    public bool ExactOffline { get; init; }

    double VarispeedRatio()
    {
        double r = PitchMath.Ratio(SourceHz, TargetHz);
        if (ExactOffline) return r;
        return Math.Abs(r - 1.0) < 0.00002 ? UnityGuard : r;
    }

    // ---- tempo (indipendente dall'intonazione) ----
    public const double MinTempo = 0.25, MaxTempo = 2.0;
    public double Tempo { get; private set; } = 1.0;

    /// <summary>
    /// Velocità di esecuzione senza cambiare l'intonazione (1,0 = originale). Ha effetto solo in modalità KeepTempo (Rubber Band):
    /// passare da/verso il varispeed puro ricostruisce la catena audio e produce un click, quindi non avviene mai di nascosto.
    /// </summary>
    public void SetTempo(double tempo) { Tempo = Math.Clamp(tempo, MinTempo, MaxTempo); ApplyPitch(); }

    bool Stretching => Mode == PitchMode.KeepTempo;

    void ApplyPitch()
    {
        double r = PitchMath.Ratio(SourceHz, TargetHz);
        if (!Stretching)
        {
            // varispeed puro: solo ricampionamento, nessun filtro
            if (rubberbandLoaded) { Cmd("af", "remove", $"@{RbLabel}"); rubberbandLoaded = false; }
            Set("audio-pitch-correction", "no");
            r = VarispeedRatio();
            Set("speed", r.ToString("R", Inv)); currentRatio = r;
        }
        else
        {
            // Rubber Band: `speed` = tempo (time-stretch), pitch-scale = rapporto dei diapason. Con audio-pitch-correction=yes mpv
            // affida il time-stretch al filtro rubberband presente nella catena (verificato via FFT: 440,000 Hz a qualsiasi tempo).
            Set("audio-pitch-correction", "yes");
            Set("speed", Tempo.ToString("R", Inv));
            string v = r.ToString("R", Inv);
            if (rubberbandLoaded && mpv_command(ctx, ["af-command", RbLabel, "set-pitch", v, null]) >= 0) return;   // cambio live, senza ricreare il filtro
            Cmd("af", "set", $"@{RbLabel}:rubberband=engine=finer:pitch-scale={v}");   // primo caricamento (o catena non ancora attiva)
            rubberbandLoaded = true;
        }
    }

    public void Dispose()
    {
        if (ctx == IntPtr.Zero) return;
        stopping = true;
        var c = ctx; ctx = IntPtr.Zero;
        eventThread?.Join(1000);
        mpv_terminate_destroy(c);
    }
}
