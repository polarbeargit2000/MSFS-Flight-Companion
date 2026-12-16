using System.Buffers.Binary;

namespace FlightCompanion.Model;

/// <summary>Minimal WAV reader and writer for 16-bit PCM, the only audio format used between the two sides.</summary>
public static class WavAudio
{
    public static byte[] FromPcm16(ReadOnlySpan<byte> pcm, int sampleRate, int channels = 1)
    {
        var bytes = new byte[44 + pcm.Length];
        var s = bytes.AsSpan();
        "RIFF"u8.CopyTo(s);
        BinaryPrimitives.WriteInt32LittleEndian(s[4..], 36 + pcm.Length);
        "WAVE"u8.CopyTo(s[8..]);
        "fmt "u8.CopyTo(s[12..]);
        BinaryPrimitives.WriteInt32LittleEndian(s[16..], 16);
        BinaryPrimitives.WriteInt16LittleEndian(s[20..], 1);
        BinaryPrimitives.WriteInt16LittleEndian(s[22..], (short)channels);
        BinaryPrimitives.WriteInt32LittleEndian(s[24..], sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(s[28..], sampleRate * channels * 2);
        BinaryPrimitives.WriteInt16LittleEndian(s[32..], (short)(channels * 2));
        BinaryPrimitives.WriteInt16LittleEndian(s[34..], 16);
        "data"u8.CopyTo(s[36..]);
        BinaryPrimitives.WriteInt32LittleEndian(s[40..], pcm.Length);
        pcm.CopyTo(s[44..]);
        return bytes;
    }

    /// <summary>Reads a 16-bit PCM WAV. On failure, error says why.</summary>
    public static bool TryReadPcm16(ReadOnlySpan<byte> wav, out byte[] pcm, out int sampleRate, out int channels, out string? error)
    {
        pcm = Array.Empty<byte>();
        sampleRate = 0;
        channels = 0;
        error = null;

        if (wav.Length < 12 || !wav[..4].SequenceEqual("RIFF"u8) || !wav.Slice(8, 4).SequenceEqual("WAVE"u8))
        {
            error = "Not a WAV file.";
            return false;
        }

        var haveFormat = false;
        var pos = 12;
        while (pos + 8 <= wav.Length)
        {
            var id = wav.Slice(pos, 4);
            var size = BinaryPrimitives.ReadInt32LittleEndian(wav.Slice(pos + 4, 4));
            var body = pos + 8;
            var remaining = wav.Length - body;

            if (id.SequenceEqual("fmt "u8))
            {
                if (size < 16 || remaining < 16) { error = "Damaged WAV format chunk."; return false; }
                var format = BinaryPrimitives.ReadInt16LittleEndian(wav.Slice(body, 2));
                channels = BinaryPrimitives.ReadInt16LittleEndian(wav.Slice(body + 2, 2));
                sampleRate = BinaryPrimitives.ReadInt32LittleEndian(wav.Slice(body + 4, 4));
                var bits = BinaryPrimitives.ReadInt16LittleEndian(wav.Slice(body + 14, 2));
                if (format != 1 || bits != 16) { error = $"Only 16-bit PCM WAV is supported (format {format}, {bits} bit)."; return false; }
                if (channels < 1 || sampleRate < 8000) { error = "Invalid WAV channel count or sample rate."; return false; }
                haveFormat = true;
            }
            else if (id.SequenceEqual("data"u8))
            {
                if (!haveFormat) { error = "WAV data chunk comes before its format chunk."; return false; }
                // Streamed WAV files may state a size of 0 or -1: then the data runs to the end of the file.
                var length = size <= 0 || size > remaining ? remaining : size;
                pcm = wav.Slice(body, length).ToArray();
                return true;
            }

            if (size < 0 || size > remaining) break;
            pos = body + size + (size & 1);
        }

        error = "WAV file has no audio data.";
        return false;
    }
}
