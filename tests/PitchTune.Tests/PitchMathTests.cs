using PitchTune.Core;
using Xunit;

namespace PitchTune.Tests;

public class PitchMathTests
{
    [Fact] public void Ratio_442_to_440() => Assert.Equal(0.995475, PitchMath.Ratio(442, 440), 6);
    [Fact] public void Cents_442_to_440() => Assert.Equal(-7.85, PitchMath.Cents(442, 440), 2);
    [Fact] public void Tempo_442_to_440() => Assert.Equal(-0.4525, PitchMath.TempoChangePercent(442, 440), 3);
    [Fact] public void Identity_is_zero() => Assert.Equal(0, PitchMath.Cents(440, 440));
    [Fact] public void Snap_rounds_to_tenth() => Assert.Equal(441.9, PitchMath.Snap(441.8999999));
    [Fact] public void Rejects_nonpositive() => Assert.Throws<ArgumentOutOfRangeException>(() => PitchMath.Ratio(0, 440));
}
