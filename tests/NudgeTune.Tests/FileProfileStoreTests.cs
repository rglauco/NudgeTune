using NudgeTune.Core;
using Xunit;

namespace NudgeTune.Tests;

public class FileProfileStoreTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("ptstore").FullName;
    public void Dispose() => Directory.Delete(dir, true);

    [Fact]
    public void Roundtrip_persists_across_instances()
    {
        var p = Path.Combine(dir, "p.json");
        new FileProfileStore(p).Set("abc", -7.9, "/x/y.mp3");
        Assert.Equal(-7.9, new FileProfileStore(p).Get("abc")!.Cents(440));
        Assert.Null(new FileProfileStore(p).Get("nope"));
    }

    [Fact]
    public void Legacy_source_hz_profile_converts_to_cents()
    {
        var p = Path.Combine(dir, "old.json");
        File.WriteAllText(p, "{\"k\":{\"SourceHz\":442.0,\"LastPath\":\"/a.mp3\",\"LastUsed\":null}}");
        Assert.Equal(-7.85, new FileProfileStore(p).Get("k")!.Cents(440), 2);   // 442 → 440
        Assert.Equal(0.0, new FileProfileStore(p).Get("k")!.Cents(442.0), 9);   // il riferimento attuale conta
    }

    [Fact]
    public void Key_follows_content_not_name()
    {
        var a = Path.Combine(dir, "a.bin"); var b = Path.Combine(dir, "renamed.bin");
        var data = new byte[3_000_000]; new Random(1).NextBytes(data);
        File.WriteAllBytes(a, data); File.Copy(a, b);
        Assert.Equal(FileProfileStore.KeyFor(a), FileProfileStore.KeyFor(b));
        data[2_999_999] ^= 1; File.WriteAllBytes(b, data);
        Assert.NotEqual(FileProfileStore.KeyFor(a), FileProfileStore.KeyFor(b));
    }

    [Fact]
    public void Corrupt_file_is_tolerated()
    {
        var p = Path.Combine(dir, "bad.json"); File.WriteAllText(p, "{not json");
        Assert.Null(new FileProfileStore(p).Get("x"));
    }
}
