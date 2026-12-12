using System.Text.Json;

namespace FlightCompanion.Core;

/// <summary>Raw 16-bit PCM audio held in memory (what the gateway will receive after encoding).</summary>
public sealed record AudioClip(byte[] Pcm16, int SampleRate, int Channels)
{
    public double Seconds => Pcm16.Length / (double)(SampleRate * Channels * 2);
}

/// <summary>User audio choices. SaveAudio is the debug switch; audio is never written to disk by default.</summary>
public sealed record AudioSettings(string? InputDevice = null, string? VoiceOutput = null, bool SaveAudio = false)
{
    public static AudioSettings Load(string path)
    {
        try
        {
            if (File.Exists(path))
                return JsonSerializer.Deserialize<AudioSettings>(File.ReadAllText(path)) ?? new AudioSettings();
        }
        catch (Exception ex) when (ex is IOException or JsonException) { }
        return new AudioSettings();
    }

    public void Save(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            File.WriteAllText(path, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (IOException) { }
    }
}
