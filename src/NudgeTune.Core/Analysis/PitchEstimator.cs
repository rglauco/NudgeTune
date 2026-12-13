namespace NudgeTune.Core.Analysis;

/// <param name="A4Hz">Diapason stimato (frequenza del La4).</param>
/// <param name="DeviationCents">Scarto in cent rispetto a La4 = 440 Hz.</param>
/// <param name="Confidence">0..1: quota della massa spettrale che cade entro ±5 cent dal picco (0,10 = puro caso).</param>
public sealed record PitchEstimate(double A4Hz, double DeviationCents, double Confidence, int PeakCount)
{
    public bool IsReliable => PeakCount >= 200 && Confidence >= 0.25;
}

/// <summary>
/// Stima del diapason di una registrazione: picchi spettrali nel registro centrale, scarto in cent dalla scala temperata (La4=440),
/// istogramma circolare pesato e picco dell'istogramma. Tutte le note si spostano insieme con l'accordatura, quindi il picco
/// segue il diapason; l'accordatura "stirata" del pianoforte è attenuata pesando il registro attorno al La4.
/// </summary>
public static class PitchEstimator
{
    const int FftSize = 16384, Bins = 200;   // istogramma circolare: 200 bin da 0,5 cent su 100 cent

    public static PitchEstimate Estimate(float[] mono, int sampleRate, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var fft = new Fft(FftSize);
        var window = new double[FftSize];
        for (int i = 0; i < FftSize; i++) window[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (FftSize - 1));

        double binHz = (double)sampleRate / FftSize;
        int kMin = (int)Math.Ceiling(100 / binHz), kMax = Math.Min(FftSize / 2 - 2, (int)(2000 / binHz));
        var hist = new double[Bins];
        var re = new double[FftSize]; var im = new double[FftSize]; var mag = new double[kMax + 2];
        int hop = FftSize / 2, frames = Math.Max(0, (mono.Length - FftSize) / hop + 1), peaks = 0;

        // soglia di silenzio relativa al fotogramma più forte
        double maxRms = 0;
        for (int f = 0; f < frames; f++) maxRms = Math.Max(maxRms, Rms(mono, f * hop));

        for (int f = 0; f < frames; f++)
        {
            ct.ThrowIfCancellationRequested();
            if (f % 32 == 0) progress?.Report((double)f / frames);
            int off = f * hop;
            if (Rms(mono, off) < 0.03 * maxRms) continue;
            for (int i = 0; i < FftSize; i++) { re[i] = mono[off + i] * window[i]; im[i] = 0; }
            fft.Transform(re, im);
            double frameMax = 0;
            for (int k = kMin - 1; k <= kMax + 1; k++) { mag[k] = Math.Sqrt(re[k] * re[k] + im[k] * im[k]); if (k >= kMin && k <= kMax) frameMax = Math.Max(frameMax, mag[k]); }
            if (frameMax <= 0) continue;

            for (int k = kMin; k <= kMax; k++)
            {
                double m = mag[k];
                if (m < 0.04 * frameMax || m <= mag[k - 1] || m < mag[k + 1]) continue;
                // deve emergere dal rumore locale (media ±24 bin)
                double floor = 0; int cnt = 0;
                for (int j = Math.Max(1, k - 24); j <= Math.Min(kMax, k + 24); j++) { if (Math.Abs(j - k) > 2) { floor += mag[j]; cnt++; } }
                if (cnt > 0 && m < 4 * floor / cnt) continue;

                double a = Math.Log(mag[k - 1] + 1e-12), b = Math.Log(m + 1e-12), c = Math.Log(mag[k + 1] + 1e-12);
                double denom = a - 2 * b + c;
                double delta = denom == 0 ? 0 : 0.5 * (a - c) / denom;
                double hz = (k + Math.Clamp(delta, -0.5, 0.5)) * binHz;

                double cents = 1200 * Math.Log2(hz / 440.0);
                double dev = cents - 100 * Math.Round(cents / 100);            // (−50, +50]
                double octaves = Math.Log2(hz / 440.0);
                double weight = (m / frameMax) * Math.Exp(-0.5 * octaves * octaves);   // registro centrale intorno al La4
                Add(hist, dev, weight); peaks++;
            }
        }
        progress?.Report(1);
        if (peaks == 0) return new PitchEstimate(440, 0, 0, 0);

        // lisciatura gaussiana circolare (σ = 2 cent) e picco
        var smooth = new double[Bins]; const double sigmaBins = 4;
        for (int i = 0; i < Bins; i++)
            for (int d = -12; d <= 12; d++)
                smooth[i] += hist[(i + d + Bins) % Bins] * Math.Exp(-0.5 * d * d / (sigmaBins * sigmaBins));
        int best = 0; for (int i = 1; i < Bins; i++) if (smooth[i] > smooth[best]) best = i;

        // baricentro circolare attorno al picco per la precisione sotto il bin
        double num = 0, den = 0;
        for (int d = -16; d <= 16; d++) { double w = hist[(best + d + Bins) % Bins]; num += w * d; den += w; }
        double centsPeak = (best + (den > 0 ? num / den : 0)) / Bins * 100.0 - 50.0;   // il bin i è centrato su i/Bins·100 − 50 cent
        centsPeak = ((centsPeak + 50) % 100 + 100) % 100 - 50;

        double total = hist.Sum(), near = 0;
        for (int i = 0; i < Bins; i++) { double ci = (double)i / Bins * 100.0 - 50.0; double diff = Math.Abs(((ci - centsPeak) % 100 + 150) % 100 - 50); if (diff <= 5) near += hist[i]; }
        return new PitchEstimate(440.0 * Math.Pow(2, centsPeak / 1200.0), centsPeak, total > 0 ? near / total : 0, peaks);
    }

    static void Add(double[] hist, double devCents, double w)
    {
        double pos = (devCents + 50) / 100.0 * Bins;             // 0..Bins
        int i0 = (int)Math.Floor(pos); double fr = pos - i0;
        hist[((i0 % Bins) + Bins) % Bins] += w * (1 - fr);
        hist[(((i0 + 1) % Bins) + Bins) % Bins] += w * fr;
    }

    static double Rms(float[] x, int off)
    {
        double s = 0; int step = 16;
        for (int i = off; i < off + FftSize; i += step) s += x[i] * (double)x[i];
        return Math.Sqrt(s / (FftSize / step));
    }
}
