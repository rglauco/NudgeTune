using System.Security.Cryptography;
using System.Text.Json;

namespace NudgeTune.Core;

/// <summary>
/// Correzione memorizzata per un file. <see cref="CorrectionCents"/> è il formato attuale; <see cref="SourceHz"/> è quello delle
/// versioni precedenti (diapason della registrazione) e si converte con <see cref="Cents"/>.
/// </summary>
public sealed record FileProfile(double? CorrectionCents = null, double? SourceHz = null, string? LastPath = null, DateTime? LastUsed = null,
    string? Mode = null, double? SpeedPercent = null)
{
    /// <summary>Le impostazioni del brano (correzione già convertita in cent).</summary>
    public TrackSettings ToSettings(double referenceHz) => new(Cents(referenceHz), Mode, SpeedPercent);

    /// <summary>Correzione in cent (positiva = più acuto); un profilo vecchio si converte rispetto al diapason di riferimento dello strumento.</summary>
    public double Cents(double referenceHz) =>
        CorrectionCents ?? (SourceHz is > 0 ? PitchMath.Cents(SourceHz.Value, referenceHz) : 0.0);
}

/// <summary>Correzione di intonazione per file. La chiave è un'impronta del contenuto (non il percorso): sopravvive a spostamenti e rinomine.</summary>
public sealed class FileProfileStore
{
    readonly string path;
    readonly Dictionary<string, FileProfile> map;
    readonly object gate = new();   // la playlist legge/scrive da un thread di lavoro mentre l'interfaccia può modificare un brano
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public FileProfileStore(string path)
    {
        this.path = path;
        try { map = File.Exists(path) ? JsonSerializer.Deserialize<Dictionary<string, FileProfile>>(File.ReadAllText(path)) ?? new() : new(); }
        catch { map = new(); }   // file corrotto: si riparte da vuoto
    }

    public static string DefaultPath(string fileName = "profiles.json")
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var dir = Path.Combine(root, "NudgeTune");
        var old = Path.Combine(root, "PitchTune");   // nome precedente del progetto: si porta dietro i diapason già memorizzati
        try { if (!Directory.Exists(dir) && Directory.Exists(old)) Directory.Move(old, dir); } catch { }
        return Path.Combine(dir, fileName);
    }

    /// <summary>SHA-256 di dimensione + primo e ultimo MiB (veloce anche su file da centinaia di MB).</summary>
    public static string KeyFor(string file)
    {
        const int Chunk = 1 << 20;
        using var fs = File.OpenRead(file);
        using var sha = SHA256.Create();
        sha.TransformBlock(BitConverter.GetBytes(fs.Length), 0, 8, null, 0);
        var buf = new byte[Chunk];
        int n = fs.Read(buf, 0, Chunk); sha.TransformBlock(buf, 0, n, null, 0);
        if (fs.Length > 2L * Chunk) { fs.Seek(-Chunk, SeekOrigin.End); n = fs.Read(buf, 0, Chunk); sha.TransformBlock(buf, 0, n, null, 0); }
        sha.TransformFinalBlock([], 0, 0);
        return Convert.ToHexString(sha.Hash!)[..32];
    }

    public FileProfile? Get(string key) { lock (gate) return map.TryGetValue(key, out var p) ? p : null; }

    public void Set(string key, double correctionCents, string? lastPath = null) => Put(key, new TrackSettings(correctionCents), lastPath);

    /// <summary>Aggiorna i soli campi non nulli di <paramref name="s"/>, lasciando gli altri come erano.</summary>
    public void Put(string key, TrackSettings s, string? lastPath = null) { PutNoSave(key, s, lastPath); Save(); }

    void PutNoSave(string key, TrackSettings s, string? lastPath)
    {
        lock (gate)
        {
        var old = Get(key);
        map[key] = new FileProfile(
            CorrectionCents: s.CorrectionCents ?? old?.CorrectionCents,
            SourceHz: s.CorrectionCents is null ? old?.SourceHz : null,
            LastPath: lastPath ?? old?.LastPath, LastUsed: DateTime.UtcNow,
            Mode: s.Mode ?? old?.Mode, SpeedPercent: s.SpeedPercent ?? old?.SpeedPercent);
        }
    }

    /// <summary>Impostazioni memorizzate per un file (null se mai impostato o file illeggibile).</summary>
    public TrackSettings? SettingsFor(string path, double referenceHz = 440.0)
    {
        try { return Get(KeyFor(path))?.ToSettings(referenceHz); } catch (IOException) { return null; } catch (UnauthorizedAccessException) { return null; }
    }

    /// <summary>Registra le impostazioni lette da una playlist. Ritorna quanti brani sono stati aggiornati.</summary>
    public int Import(IEnumerable<PlaylistEntry> entries)
    {
        int n = 0;
        foreach (var e in entries)
        {
            if (e.Settings is not { IsEmpty: false } s) continue;
            try { PutNoSave(KeyFor(e.Path), s, e.Path); n++; } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        if (n > 0) Save();
        return n;
    }

    /// <summary>Imposta la stessa correzione su tutti i brani indicati (modalità e velocità di ciascuno restano com'erano). Ritorna quanti.</summary>
    public int ApplyCorrection(IEnumerable<string> paths, double correctionCents) =>
        Import(paths.Select(p => new PlaylistEntry(p, new TrackSettings(correctionCents))));

    void Save()
    {
        try
        {
            lock (gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var tmp = path + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(map, Json));
                File.Move(tmp, path, true);   // scrittura atomica
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
