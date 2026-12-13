using NudgeTune.Core;
using Xunit;

namespace NudgeTune.Tests;

public class PitchMathTests
{
    [Fact] public void Ratio_442_to_440() => Assert.Equal(0.995475, PitchMath.Ratio(442, 440), 6);
    [Fact] public void Cents_442_to_440() => Assert.Equal(-7.85, PitchMath.Cents(442, 440), 2);
    [Fact] public void Tempo_442_to_440() => Assert.Equal(-0.4525, PitchMath.TempoChangePercent(442, 440), 3);
    [Fact] public void Identity_is_zero() => Assert.Equal(0, PitchMath.Cents(440, 440));
    [Fact] public void Snap_rounds_to_tenth() => Assert.Equal(441.9, PitchMath.Snap(441.8999999));
    [Fact] public void Rejects_nonpositive() => Assert.Throws<ArgumentOutOfRangeException>(() => PitchMath.Ratio(0, 440));
    [Fact] public void Cents_ratio_roundtrip() => Assert.Equal(-7.85, 1200 * Math.Log2(PitchMath.RatioFromCents(-7.85)), 9);
    [Fact] public void Source_equivalent_of_442_correction_is_442() => Assert.Equal(442.0, PitchMath.SourceHzFor(PitchMath.Cents(442, 440), 440), 9);
    [Fact] public void Baroque_415_is_about_plus_101_cents() => Assert.Equal(101.3, PitchMath.Cents(415, 440), 1);
    [Fact] public void Positive_cents_means_faster() => Assert.True(PitchMath.RatioFromCents(10) > 1);
    [Fact] public void SnapCents_rounds_to_tenth() => Assert.Equal(-7.8, PitchMath.SnapCents(-7.8499999));
}
