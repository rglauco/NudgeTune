using System.Numerics;

namespace NudgeTune.Tests;

/// <summary>Stima della frequenza dominante: FFT radix-2 con finestra di Hann e interpolazione parabolica.</summary>
public static class Fft
{
    public static double DominantFrequency(float[] samples, int sampleRate)
    {
        int n = 1; while (n < samples.Length) n <<= 1;
        n = Math.Min(n, 1 << 19);
        var buf = new Complex[n * 4 > 1 << 21 ? n : n * 4];
        int len = Math.Min(samples.Length, n);
        for (int i = 0; i < len; i++)
            buf[i] = samples[i] * (0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (len - 1)));
        Transform(buf);
        int k = 1; double best = 0;
        for (int i = 1; i < buf.Length / 2 - 1; i++)
        { double m = buf[i].Magnitude; if (m > best) { best = m; k = i; } }
        double a = Math.Log(buf[k - 1].Magnitude), b = Math.Log(buf[k].Magnitude), c = Math.Log(buf[k + 1].Magnitude);
        double d = 0.5 * (a - c) / (a - 2 * b + c);
        return (k + d) * sampleRate / buf.Length;
    }

    static void Transform(Complex[] x)
    {
        int n = x.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) (x[i], x[j]) = (x[j], x[i]);
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            var w = Complex.FromPolarCoordinates(1, -2 * Math.PI / len);
            for (int i = 0; i < n; i += len)
            {
                Complex cur = 1;
                for (int j = 0; j < len / 2; j++)
                {
                    var u = x[i + j]; var v = x[i + j + len / 2] * cur;
                    x[i + j] = u + v; x[i + j + len / 2] = u - v; cur *= w;
                }
            }
        }
    }
}
