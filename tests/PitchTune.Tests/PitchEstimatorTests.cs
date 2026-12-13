using PitchTune.Core.Analysis;
using Xunit;

namespace PitchTune.Tests;

public class PitchEstimatorTests
{
    const int Sr = 22050;

    /// <summary>Pianoforte sintetico: note del registro centrale con armoniche, leggera inarmonicità e decadimento, più rumore.</summary>
    static float[] FakePiano(double a4, double seconds, int seed = 3, double noise = 0.01, double inharmonicity = 1.0)
    {
        var rng = new Random(seed);
        var x = new float[(int)(seconds * Sr)];
        for (double t0 = 0; t0 < seconds - 1.2; t0 += 0.35)
        {
            int midi = rng.Next(45, 85);                                   // da La2 a Do#6
            double f0 = a4 * Math.Pow(2, (midi - 69) / 12.0);
            double amp = 0.15 + 0.15 * rng.NextDouble(), b = inharmonicity * (0.0002 + 0.0002 * (midi - 45) / 40.0);
            int start = (int)(t0 * Sr), len = (int)(1.1 * Sr);
            for (int k = 1; k <= 6; k++)
            {
                double fk = k * f0 * Math.Sqrt(1 + b * k * k);              // inarmonicità del pianoforte
                if (fk > Sr / 2 - 500) break;
                double ph = rng.NextDouble() * 6.28;
                for (int i = 0; i < len && start + i < x.Length; i++)
                    x[start + i] += (float)(amp / Math.Pow(k, 1.2) * Math.Exp(-i / (double)Sr * (2.0 + k)) * Math.Sin(2 * Math.PI * fk * i / Sr + ph));
            }
        }
        for (int i = 0; i < x.Length; i++) x[i] += (float)((rng.NextDouble() - 0.5) * 2 * noise);
        return x;
    }

    [Theory]
    [InlineData(440.0)] [InlineData(442.0)] [InlineData(438.3)] [InlineData(445.0)] [InlineData(435.0)]
    public void Estimates_a4_within_a_few_tenths_of_hertz(double a4)
    {
        var est = PitchEstimator.Estimate(FakePiano(a4, 40), Sr);
        Assert.True(est.IsReliable, $"stima non affidabile: conf {est.Confidence:F2}, picchi {est.PeakCount}");
        Assert.InRange(est.A4Hz, a4 - 0.4, a4 + 0.4);   // ≈ ±1,5 cent
    }

    [Fact]
    public void Pure_noise_is_not_reliable()
    {
        var rng = new Random(9);
        var x = new float[Sr * 30];
        for (int i = 0; i < x.Length; i++) x[i] = (float)((rng.NextDouble() - 0.5) * 0.2);
        Assert.False(PitchEstimator.Estimate(x, Sr).IsReliable);
    }

    [Fact]
    public void Silence_returns_unreliable_default()
    {
        var est = PitchEstimator.Estimate(new float[Sr * 10], Sr);
        Assert.False(est.IsReliable);
    }
}
