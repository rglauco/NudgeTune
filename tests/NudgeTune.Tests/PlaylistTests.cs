using NudgeTune.Core;
using Xunit;

namespace NudgeTune.Tests;

public class PlaylistTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("ptpl").FullName;
    public void Dispose() => Directory.Delete(dir, true);

    static Playlist Make(int n, int seed = 1) { var p = new Playlist(seed); p.Add(Enumerable.Range(1, n).Select(i => $"/m/{i}.mp3")); return p; }

    [Fact]
    public void Sequential_stops_at_end_when_repeat_off()
    {
        var p = Make(3); p.SetCurrent(0);
        Assert.Equal(1, p.MoveNext()); Assert.Equal(2, p.MoveNext());
        Assert.Equal(-1, p.MoveNext());
        Assert.Equal(2, p.Current);   // resta sull'ultimo
    }

    [Fact]
    public void Repeat_all_wraps_and_repeat_one_loops_only_automatically()
    {
        var p = Make(3); p.Repeat = RepeatMode.All; p.SetCurrent(2);
        Assert.Equal(0, p.MoveNext());
        p.Repeat = RepeatMode.One; p.SetCurrent(1);
        Assert.Equal(1, p.MoveNext(auto: true));    // fine naturale: stesso brano
        Assert.Equal(2, p.MoveNext(auto: false));   // tasto "successivo": si va avanti comunque
    }

    [Fact]
    public void Shuffle_plays_every_track_once_per_round()
    {
        var p = Make(8); p.Shuffle = true; p.SetCurrent(3);
        var seen = new HashSet<int> { 3 };
        for (int k = 0; k < 7; k++) Assert.True(seen.Add(p.MoveNext()));
        Assert.Equal(-1, p.MoveNext());             // giro finito, repeat off
        p.Repeat = RepeatMode.All;
        int last = p.Current;
        int again = p.MoveNext();
        Assert.NotEqual(last, again);      // il nuovo giro non riparte dallo stesso brano
        Assert.InRange(again, 0, 7);
    }

    [Fact]
    public void Shuffle_previous_follows_history()
    {
        var p = Make(6); p.Shuffle = true; p.SetCurrent(0);
        int a = p.MoveNext(), b = p.MoveNext();
        Assert.Equal(a, p.MovePrevious());
        Assert.Equal(0, p.MovePrevious());
    }

    [Fact]
    public void Remove_and_move_keep_current_consistent()
    {
        var p = Make(5); p.SetCurrent(2);
        p.Remove(0); Assert.Equal(1, p.Current); Assert.Equal("/m/3.mp3", p.Items[p.Current]);
        p.Move(0, 3);                                  // un brano prima del corrente passa dopo
        Assert.Equal("/m/3.mp3", p.Items[p.Current]);
        int idx = p.Move(p.Current, -1);
        Assert.Equal(idx, p.Current); Assert.Equal("/m/3.mp3", p.Items[p.Current]);
        p.Remove(p.Current); Assert.Equal(-1, p.Current);
    }

    [Fact]
    public void Natural_sort_and_folder_expansion()
    {
        Directory.CreateDirectory(Path.Combine(dir, "sub"));
        foreach (var f in new[] { "10 b.mp3", "2 a.mp3", "1 z.flac", "note.txt", "sub/3 c.ogg" }) File.WriteAllText(Path.Combine(dir, f), "x");
        var names = Playlist.ExpandPaths([dir]).Select(Path.GetFileName).ToList();
        // ordine naturale sul percorso completo: 1, 2, 10 (non 1, 10, 2); i file della sottocartella vengono dopo
        Assert.Equal(["1 z.flac", "2 a.mp3", "10 b.mp3", "3 c.ogg"], names);
    }

    [Fact]
    public void M3u_roundtrip_uses_relative_paths_and_skips_missing()
    {
        var a = Path.Combine(dir, "a.mp3"); var b = Path.Combine(dir, "alb", "b.mp3");
        Directory.CreateDirectory(Path.GetDirectoryName(b)!); File.WriteAllText(a, "x"); File.WriteAllText(b, "x");
        var p = new Playlist(); p.Add([a, b, Path.Combine(dir, "gone.mp3")]);
        var m3u = Path.Combine(dir, "list.m3u"); p.SaveM3u(m3u);
        Assert.Contains("alb/b.mp3".Replace('/', Path.DirectorySeparatorChar), File.ReadAllText(m3u));
        Assert.Equal([a, b], Playlist.LoadM3u(m3u));   // "gone.mp3" non esiste: scartato
    }
}
