using PitchTune.Core.Mpv;

namespace PitchTune.Core.Analysis;

public static class AudioDecoder
{
    /// <summary>Decodifica un file audio/video in mono a <paramref name="sampleRate"/> Hz (float -1..1), al massimo <paramref name="maxSeconds"/> secondi.</summary>
    public static async Task<float[]> DecodeMonoAsync(string path, int sampleRate = 22050, double maxSeconds = 600,
        IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var tmp = Path.Combine(Path.GetTempPath(), $"pitchtune-{Guid.NewGuid():N}.wav");
        try
        {
            await OfflineRender.RunAsync(path, tmp, new Dictionary<string, string>
            {
                ["audio-channels"] = "mono", ["audio-samplerate"] = sampleRate.ToString(),
                ["length"] = maxSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture),
            }, null, progress, ct).ConfigureAwait(false);
            return ReadWavS16(tmp);
        }
        finally { try { File.Delete(tmp); } catch { } }
    }

    /// <summary>Legge un WAV PCM 16 bit (cerca il chunk "data"); se più canali usa il primo.</summary>
    internal static float[] ReadWavS16(string file)
    {
        var b = File.ReadAllBytes(file);
        if (b.Length < 44 || b[0] != 'R' || b[1] != 'I') throw new InvalidDataException("WAV non valido.");
        int channels = BitConverter.ToInt16(b, 22), pos = 12, dataStart = -1, dataLen = 0;
        while (pos + 8 <= b.Length)
        {
            int size = BitConverter.ToInt32(b, pos + 4);
            if (b[pos] == 'd' && b[pos + 1] == 'a' && b[pos + 2] == 't' && b[pos + 3] == 'a')
            { dataStart = pos + 8; dataLen = size < 0 || dataStart + (long)size > b.Length ? b.Length - dataStart : size; break; }
            pos += 8 + size + (size & 1);
        }
        if (dataStart < 0) throw new InvalidDataException("WAV senza dati.");
        int frames = dataLen / (2 * channels);
        var x = new float[frames];
        for (int i = 0; i < frames; i++) x[i] = BitConverter.ToInt16(b, dataStart + i * 2 * channels) / 32768f;
        return x;
    }
}
