using PitchTune.Core;
using Xunit;

namespace PitchTune.Tests;

public class FileProfileStoreTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("ptstore").FullName;
    public void Dispose() => Directory.Delete(dir, true);

    [Fact]
    public void Roundtrip_persists_across_instances()
    {
        var p = Path.Combine(dir, "p.json");
        new FileProfileStore(p).Set("abc", 442.3, "/x/y.mp3");
        Assert.Equal(442.3, new FileProfileStore(p).Get("abc")!.SourceHz);
        Assert.Null(new FileProfileStore(p).Get("nope"));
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
