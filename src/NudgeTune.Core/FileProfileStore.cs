using System.Security.Cryptography;
using System.Text.Json;

namespace NudgeTune.Core;

public sealed record FileProfile(double SourceHz, string? LastPath = null, DateTime? LastUsed = null);

/// <summary>Diapason sorgente per file. La chiave è un'impronta del contenuto (non il percorso): sopravvive a spostamenti e rinomine.</summary>
public sealed class FileProfileStore
{
    readonly string path;
    readonly Dictionary<string, FileProfile> map;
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

    public FileProfile? Get(string key) => map.TryGetValue(key, out var p) ? p : null;

    public void Set(string key, double sourceHz, string? lastPath = null)
    {
        map[key] = new FileProfile(sourceHz, lastPath, DateTime.UtcNow);
        Save();
    }

    void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(map, Json));
            File.Move(tmp, path, true);   // scrittura atomica
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
