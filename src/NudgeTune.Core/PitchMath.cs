namespace NudgeTune.Core;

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

    /// <summary>rapporto di velocità per una correzione in cent (positiva = intonazione più alta).</summary>
    public static double RatioFromCents(double cents) => Math.Pow(2.0, cents / 1200.0);

    /// <summary>Diapason della registrazione equivalente a una correzione: quello che, portato a <paramref name="referenceHz"/>, dà esattamente quei cent.</summary>
    public static double SourceHzFor(double cents, double referenceHz) => referenceHz / RatioFromCents(cents);

    /// <summary>Quanti cent valgono <paramref name="hz"/> Hz sul La di riferimento (1 Hz su 440 ≈ 3,93 cent): il passo "grosso" in Hz.</summary>
    public static double CentsForHz(double referenceHz, double hz = 1.0) => 1200.0 * Math.Log2((referenceHz + hz) / referenceHz);

    /// <summary>Arrotonda a un passo di 0,1 cent.</summary>
    public static double SnapCents(double cents) => Math.Round(cents, 1, MidpointRounding.AwayFromZero);

    /// <summary>Arrotonda a un passo di 0,1 Hz evitando errori di virgola mobile.</summary>
    public static double Snap(double hz) => Math.Round(hz, 1, MidpointRounding.AwayFromZero);
}
