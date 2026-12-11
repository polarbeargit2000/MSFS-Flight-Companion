namespace FlightCompanion.Core;

public static class WavFile
{
    public static byte[] FromPcm16(byte[] pcm, int sampleRate, int channels = 1)
    {
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, System.Text.Encoding.ASCII, leaveOpen: true))
        {
            w.Write("RIFF"u8);
            w.Write(36 + pcm.Length);
            w.Write("WAVE"u8);
            w.Write("fmt "u8);
            w.Write(16);
            w.Write((short)1);
            w.Write((short)channels);
            w.Write(sampleRate);
            w.Write(sampleRate * channels * 2);
            w.Write((short)(channels * 2));
            w.Write((short)16);
            w.Write("data"u8);
            w.Write(pcm.Length);
            w.Write(pcm);
        }
        return ms.ToArray();
    }

    /// <summary>A short sine beep with fades, used by the fake text-to-speech backend.</summary>
    public static byte[] Beep(double seconds, int sampleRate = 16000, double frequencyHz = 440)
    {
        var samples = (int)(seconds * sampleRate);
        var pcm = new byte[samples * 2];
        var fade = Math.Max(1, sampleRate / 50);
        for (var i = 0; i < samples; i++)
        {
            var envelope = Math.Min(1.0, Math.Min(i, samples - 1 - i) / (double)fade);
            var v = (short)(Math.Sin(2 * Math.PI * frequencyHz * i / sampleRate) * 0.25 * short.MaxValue * envelope);
            pcm[i * 2] = (byte)(v & 0xFF);
            pcm[i * 2 + 1] = (byte)((v >> 8) & 0xFF);
        }
        return FromPcm16(pcm, sampleRate);
    }
}
