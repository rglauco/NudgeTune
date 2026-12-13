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

public class PlaylistSettingsTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("ptpls").FullName;
    public void Dispose() => Directory.Delete(dir, true);

    string File_(string name, int seed) { var f = Path.Combine(dir, name); var b = new byte[3000]; new Random(seed).NextBytes(b); File.WriteAllBytes(f, b); return f; }

    [Fact]
    public void TrackSettings_line_roundtrip()
    {
        var t = new TrackSettings(81.1, "keep", 70);
        Assert.Equal("#NUDGETUNE:correction=81.1;mode=keep;speed=70", t.ToLine());
        Assert.Equal(t, TrackSettings.TryParse(t.ToLine()));
        Assert.Equal(new TrackSettings(-7.85), TrackSettings.TryParse(new TrackSettings(-7.85).ToLine()));
    }

    [Fact]
    public void TrackSettings_parse_is_tolerant()
    {
        Assert.Null(TrackSettings.TryParse("#EXTINF:123,Titolo"));
        Assert.Null(TrackSettings.TryParse("#NUDGETUNE:"));
        Assert.Null(TrackSettings.TryParse("#NUDGETUNE:correction=abc;speed=9999;mode=boh"));
        var t = TrackSettings.TryParse("#NUDGETUNE:future=1;correction=+12.5;mode=vari");   // chiave sconosciuta e "+" iniziale
        Assert.Equal(new TrackSettings(12.5, "vari"), t);
    }

    [Fact]
    public void M3u_roundtrip_keeps_per_track_settings_and_old_files_still_load()
    {
        var a = File_("a.mp3", 1); var b = File_("b.mp3", 2); var c = File_("c.mp3", 3);
        var p = new Playlist(); p.Add([a, b, c]);
        var m3u = Path.Combine(dir, "x.m3u");
        p.SaveM3u(m3u, f => f == a ? new TrackSettings(81.1, "vari", 100) : f == c ? new TrackSettings(-7.9, "keep", 60) : null);
        var e = Playlist.LoadM3uEntries(m3u);
        Assert.Equal([a, b, c], e.Select(x => x.Path));
        Assert.Equal(new TrackSettings(81.1, "vari", 100), e[0].Settings);
        Assert.Null(e[1].Settings);
        Assert.Equal(new TrackSettings(-7.9, "keep", 60), e[2].Settings);
        Assert.Equal([a, b, c], Playlist.LoadM3u(m3u));   // l'API di sempre non cambia
        Assert.Contains("a.mp3", File.ReadAllText(m3u)); Assert.DoesNotContain(dir, File.ReadAllText(m3u));   // percorsi relativi: la cartella si può spostare
    }

    [Fact]
    public void Plain_m3u_without_settings_loads_with_null_settings()
    {
        var a = File_("a.mp3", 1); var m3u = Path.Combine(dir, "old.m3u");
        File.WriteAllText(m3u, "#EXTM3U\n#EXTINF:10,A\na.mp3\n");
        var e = Assert.Single(Playlist.LoadM3uEntries(m3u)); Assert.Equal(a, e.Path); Assert.Null(e.Settings);
    }

    [Fact]
    public void Settings_of_a_missing_track_do_not_slide_onto_the_next()
    {
        var b = File_("b.mp3", 2); var m3u = Path.Combine(dir, "m.m3u");
        File.WriteAllText(m3u, "#NUDGETUNE:correction=50\ngone.mp3\nb.mp3\n");
        var e = Assert.Single(Playlist.LoadM3uEntries(m3u)); Assert.Equal(b, e.Path); Assert.Null(e.Settings);
    }

    [Fact]
    public void Import_makes_settings_stick_to_the_file_content_and_apply_all_keeps_mode()
    {
        var a = File_("a.mp3", 1); var b = File_("b.mp3", 2);
        var store = new FileProfileStore(Path.Combine(dir, "prof.json"));
        Assert.Equal(1, store.Import([new PlaylistEntry(a, new TrackSettings(81.1, "keep", 70)), new PlaylistEntry(b, null)]));
        Assert.Equal(new TrackSettings(81.1, "keep", 70), store.SettingsFor(a));
        Assert.Null(store.SettingsFor(b));
        var moved = Path.Combine(dir, "sub"); Directory.CreateDirectory(moved); var a2 = Path.Combine(moved, "renamed.mp3"); File.Copy(a, a2);
        Assert.Equal(81.1, store.SettingsFor(a2)!.CorrectionCents);   // stesso contenuto, altro nome e cartella
        Assert.Equal(2, store.ApplyCorrection([a, b], 20.0));
        Assert.Equal(new TrackSettings(20.0, "keep", 70), store.SettingsFor(a));   // modalità e velocità di a restano
        Assert.Equal(new TrackSettings(20.0), store.SettingsFor(b));
        Assert.Equal(new TrackSettings(20.0, "keep", 70), new FileProfileStore(Path.Combine(dir, "prof.json")).SettingsFor(a));   // persistito
    }

    [Fact]
    public void Editing_the_correction_keeps_the_stored_mode()
    {
        var store = new FileProfileStore(Path.Combine(dir, "p2.json"));
        store.Put("k", new TrackSettings(10, "keep", 80)); store.Set("k", 12.3);
        var p = store.Get("k")!; Assert.Equal(12.3, p.CorrectionCents); Assert.Equal("keep", p.Mode); Assert.Equal(80, p.SpeedPercent);
    }
}
