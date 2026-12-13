namespace PitchTune.Core.Analysis;

/// <summary>FFT complessa radix-2 in-place su array di double (dimensione fissa, tabelle precalcolate).</summary>
public sealed class Fft
{
    readonly int n;
    readonly double[] cos, sin;
    readonly int[] rev;

    public Fft(int size)
    {
        if (size < 2 || (size & (size - 1)) != 0) throw new ArgumentException("La dimensione deve essere una potenza di 2.", nameof(size));
        n = size;
        cos = new double[n / 2]; sin = new double[n / 2];
        for (int i = 0; i < n / 2; i++) { cos[i] = Math.Cos(2 * Math.PI * i / n); sin[i] = -Math.Sin(2 * Math.PI * i / n); }
        rev = new int[n];
        int bits = (int)Math.Log2(n);
        for (int i = 0; i < n; i++) { int r = 0; for (int b = 0; b < bits; b++) if ((i >> b & 1) != 0) r |= 1 << (bits - 1 - b); rev[i] = r; }
    }

    public int Size => n;

    public void Transform(double[] re, double[] im)
    {
        for (int i = 0; i < n; i++) { int j = rev[i]; if (j > i) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); } }
        for (int len = 2; len <= n; len <<= 1)
        {
            int half = len / 2, step = n / len;
            for (int i = 0; i < n; i += len)
                for (int j = 0, k = 0; j < half; j++, k += step)
                {
                    double wr = cos[k], wi = sin[k];
                    int a = i + j, b = a + half;
                    double tr = re[b] * wr - im[b] * wi, ti = re[b] * wi + im[b] * wr;
                    re[b] = re[a] - tr; im[b] = im[a] - ti;
                    re[a] += tr; im[a] += ti;
                }
        }
    }
}
