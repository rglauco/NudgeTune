using System.Text;

namespace NudgeTune.Core;

public enum RepeatMode { Off, All, One }

/// <summary>Lista di brani con brano corrente, ordine casuale, ripetizione e import/export .m3u.</summary>
public sealed class Playlist
{
    public static readonly string[] MediaExtensions =
        ["mp3", "mp4", "m4a", "wav", "flac", "ogg", "opus", "aac", "wma", "mkv", "webm", "mov"];

    readonly List<string> items = [];
    readonly HashSet<int> played = [];     // modalità casuale: brani già suonati in questo giro
    readonly List<int> history = [];       // modalità casuale: per "precedente"
    readonly Random rng;

    public Playlist(int? seed = null) => rng = seed is { } s ? new Random(s) : new Random();

    public IReadOnlyList<string> Items => items;
    public int Count => items.Count;
    /// <summary>Indice del brano corrente, -1 se nessuno.</summary>
    public int Current { get; private set; } = -1;
    public bool Shuffle { get; set; }
    public RepeatMode Repeat { get; set; }

    public void Add(IEnumerable<string> paths) => items.AddRange(paths);

    public void Clear() { items.Clear(); Current = -1; ResetOrder(); }

    public void Remove(int index)
    {
        if (index < 0 || index >= items.Count) return;
        items.RemoveAt(index);
        if (index < Current) Current--;
        else if (index == Current) Current = -1;   // il brano in riproduzione non è più in lista: finisce e poi ci si ferma
        ResetOrder();
    }

    /// <summary>Sposta un brano su/giù di <paramref name="delta"/> posizioni; ritorna il nuovo indice.</summary>
    public int Move(int index, int delta)
    {
        int to = Math.Clamp(index + delta, 0, items.Count - 1);
        if (index < 0 || index >= items.Count || to == index) return index;
        var it = items[index]; items.RemoveAt(index); items.Insert(to, it);
        if (Current == index) Current = to;
        else if (index < Current && to >= Current) Current--;
        else if (index > Current && to <= Current) Current++;
        ResetOrder();
        return to;
    }

    /// <summary>Scelta esplicita di un brano (doppio clic).</summary>
    public void SetCurrent(int index)
    {
        if (index < 0 || index >= items.Count) throw new ArgumentOutOfRangeException(nameof(index));
        if (Current >= 0 && Current != index) history.Add(Current);
        Current = index; played.Add(index);
    }

    /// <summary>Avanza al brano seguente. <paramref name="auto"/> = fine naturale del brano (rispetta "ripeti uno"). Ritorna il nuovo indice o -1 se la lista è finita.</summary>
    public int MoveNext(bool auto = false)
    {
        if (items.Count == 0) return -1;
        if (auto && Repeat == RepeatMode.One && Current >= 0) return Current;
        int next = PickNext();
        if (next < 0) return -1;
        SetCurrent(next);
        return next;
    }

    /// <summary>Torna al brano precedente (in casuale: segue la cronologia). Ritorna l'indice o -1.</summary>
    public int MovePrevious()
    {
        if (items.Count == 0) return -1;
        if (Shuffle)
        {
            if (history.Count == 0) return Current;
            int p = history[^1]; history.RemoveAt(history.Count - 1);
            Current = p; return p;
        }
        int prev = Current - 1;
        if (prev < 0) prev = Repeat == RepeatMode.All ? items.Count - 1 : 0;
        SetCurrent(prev);
        return prev;
    }

    int PickNext()
    {
        if (!Shuffle)
        {
            int n = Current + 1;
            return n < items.Count ? n : Repeat == RepeatMode.Off ? -1 : 0;
        }
        var candidates = Enumerable.Range(0, items.Count).Where(i => !played.Contains(i)).ToList();
        if (candidates.Count == 0)
        {
            if (Repeat == RepeatMode.Off) return -1;
            played.Clear(); if (Current >= 0) played.Add(Current);   // nuovo giro, senza ripetere subito lo stesso brano
            candidates = Enumerable.Range(0, items.Count).Where(i => !played.Contains(i)).ToList();
            if (candidates.Count == 0) return Current;                // un solo brano
        }
        return candidates[rng.Next(candidates.Count)];
    }

    void ResetOrder() { played.Clear(); history.Clear(); if (Current >= 0) played.Add(Current); }

    // ---------- file e cartelle ----------

    public static bool IsMedia(string path) =>
        MediaExtensions.Contains(Path.GetExtension(path).TrimStart('.'), StringComparer.OrdinalIgnoreCase);

    /// <summary>Espande file e cartelle (ricorsivo, ordine naturale: "2" prima di "10") in un elenco di brani.</summary>
    public static List<string> ExpandPaths(IEnumerable<string> paths)
    {
        var result = new List<string>();
        foreach (var p in paths)
        {
            if (Directory.Exists(p))
            {
                var files = Directory.EnumerateFiles(p, "*", SearchOption.AllDirectories).Where(IsMedia).ToList();
                files.Sort(NaturalComparer.Instance);
                result.AddRange(files);
            }
            else if (File.Exists(p)) result.Add(p);   // un file scelto esplicitamente si accetta sempre
        }
        return result;
    }

    // ---------- m3u ----------

    /// <param name="settingsFor">Se dato, per ogni brano scrive (prima del percorso) una riga "#NUDGETUNE:…" con le sue impostazioni.</param>
    public void SaveM3u(string path, Func<string, TrackSettings?>? settingsFor = null)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var sb = new StringBuilder("#EXTM3U\n");
        foreach (var it in items)
        {
            if (settingsFor?.Invoke(it) is { IsEmpty: false } st) sb.Append(st.ToLine()).Append('\n');
            var rel = Path.GetRelativePath(dir, it);
            sb.Append(rel.StartsWith("..") || Path.IsPathRooted(rel) ? it : rel).Append('\n');
        }
        Directory.CreateDirectory(dir);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
        File.Move(tmp, path, true);
    }

    /// <summary>Legge un .m3u/.m3u8: percorsi relativi risolti rispetto alla cartella del file; i brani mancanti sono scartati.</summary>
    public static List<string> LoadM3u(string path) => LoadM3uEntries(path).Select(e => e.Path).ToList();

    /// <summary>Come <see cref="LoadM3u"/>, ma con le impostazioni per brano ("#NUDGETUNE:…") se presenti. I vecchi .m3u senza quelle righe si leggono come sempre.</summary>
    public static List<PlaylistEntry> LoadM3uEntries(string path)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var list = new List<PlaylistEntry>();
        TrackSettings? pending = null;
        foreach (var raw in File.ReadAllLines(path, Encoding.UTF8))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith('#')) { if (TrackSettings.TryParse(line) is { } t) pending = t; continue; }
            var settings = pending; pending = null;   // vale solo per il brano che segue subito (anche se poi manca su disco)
            if (!OperatingSystem.IsWindows()) line = line.Replace('\\', '/');
            var full = Path.IsPathRooted(line) ? line : Path.GetFullPath(Path.Combine(dir, line));
            if (File.Exists(full)) list.Add(new PlaylistEntry(full, settings));
        }
        return list;
    }
}

/// <summary>Ordinamento "naturale" dei nomi file: 2 &lt; 10, senza distinguere maiuscole.</summary>
public sealed class NaturalComparer : IComparer<string>
{
    public static readonly NaturalComparer Instance = new();

    public int Compare(string? a, string? b)
    {
        if (a is null || b is null) return Comparer<string>.Default.Compare(a, b);
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
            {
                int si = i, sj = j;
                while (i < a.Length && char.IsDigit(a[i])) i++;
                while (j < b.Length && char.IsDigit(b[j])) j++;
                var na = a[si..i].TrimStart('0'); var nb = b[sj..j].TrimStart('0');
                int c = na.Length != nb.Length ? na.Length.CompareTo(nb.Length) : string.CompareOrdinal(na, nb);
                if (c != 0) return c;
            }
            else
            {
                int c = char.ToUpperInvariant(a[i]).CompareTo(char.ToUpperInvariant(b[j]));
                if (c != 0) return c;
                i++; j++;
            }
        }
        return (a.Length - i).CompareTo(b.Length - j);
    }
}
