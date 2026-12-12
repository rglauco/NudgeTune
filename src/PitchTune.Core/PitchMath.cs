namespace PitchTune.Core;

/// <summary>Formule del diapason (vedi CLAUDE.md).</summary>
public static class PitchMath
{
    /// <summary>rapporto = Hz_target / Hz_sorgente (= velocità in varispeed).</summary>
    public static double Ratio(double sourceHz, double targetHz)
    {
        if (sourceHz <= 0 || targetHz <= 0) throw new ArgumentOutOfRangeException(nameof(sourceHz), "Le frequenze devono essere > 0.");
        return targetHz / sourceHz;
    }

    /// <summary>cent = 1200 × log2(target / sorgente).</summary>
    public static double Cents(double sourceHz, double targetHz) => 1200.0 * Math.Log2(Ratio(sourceHz, targetHz));

    /// <summary>Variazione percentuale di durata in varispeed (negativa = più lento).</summary>
    public static double TempoChangePercent(double sourceHz, double targetHz) => (Ratio(sourceHz, targetHz) - 1.0) * 100.0;

    /// <summary>Arrotonda a un passo di 0,1 Hz evitando errori di virgola mobile.</summary>
    public static double Snap(double hz) => Math.Round(hz, 1, MidpointRounding.AwayFromZero);
}
