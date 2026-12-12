namespace FlightCompanion.Mic;

/// <summary>Raw 16-bit PCM audio held in memory.</summary>
public sealed record AudioClip(byte[] Pcm16, int SampleRate, int Channels)
{
    public double Seconds => Pcm16.Length / (double)(SampleRate * Channels * 2);
}
