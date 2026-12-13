using System.Diagnostics;
using NudgeTune.Core.Mpv;
using Xunit;

namespace NudgeTune.Tests;

public class LoopTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("ptloop").FullName;
    public void Dispose() => Directory.Delete(dir, true);

    [SkippableFact]
    public void Loop_ab_keeps_position_inside_the_loop_and_can_be_cleared()
    {
        try { using var p = Process.Start(new ProcessStartInfo("ffmpeg", "-version") { RedirectStandardOutput = true })!; p.WaitForExit(); }
        catch { Skip.If(true, "ffmpeg non disponibile"); }
        var src = Path.Combine(dir, "s.wav");
        using (var p = Process.Start(new ProcessStartInfo("ffmpeg", $"-loglevel error -y -f lavfi -i sine=frequency=442:duration=30 {src}"))!) p.WaitForExit();

        using var e = new PlayerEngine(new Dictionary<string, string> { ["vo"] = "null", ["ao"] = "null" });
        e.Open(src);
        var sw = Stopwatch.StartNew();
        while (e.Duration <= 0 && sw.Elapsed.TotalSeconds < 5) Thread.Sleep(20);
        e.SetLoopA(1.0); e.SetLoopB(2.0);
        Assert.Equal(1.0, e.LoopA); Assert.Equal(2.0, e.LoopB);

        double max = 0; int wraps = 0; double last = e.Position;
        sw.Restart();
        while (sw.Elapsed.TotalSeconds < 6)
        {
            double pos = e.Position;
            if (pos < last - 0.3) wraps++;          // salto indietro = giro di loop
            if (sw.Elapsed.TotalSeconds > 1.5) max = Math.Max(max, pos);   // dopo il primo giro si resta dentro [A, B]
            last = pos; Thread.Sleep(20);
        }
        Assert.True(wraps >= 3, $"il loop non è ripartito (giri: {wraps})");
        Assert.InRange(max, 0.9, 2.15);

        e.ClearLoop();
        Assert.Null(e.LoopA); Assert.Null(e.LoopB);
        Thread.Sleep(1800);
        Assert.True(e.Position > 2.2 || wraps >= 3);   // senza loop la riproduzione prosegue oltre B
        Assert.True(e.Position > 2.2, $"dopo ClearLoop la riproduzione deve proseguire (pos {e.Position:F2})");
    }
}
