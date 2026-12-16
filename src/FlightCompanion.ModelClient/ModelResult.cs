namespace FlightCompanion.ModelClient;

/// <summary>Outcome of one call to the model service. Never throws: failures arrive as Ok = false with a readable Error.</summary>
public sealed record ModelResult<T>(bool Ok, T? Value, string? Error, TimeSpan Elapsed)
{
    public static ModelResult<T> Success(T value, TimeSpan elapsed) => new(true, value, null, elapsed);
    public static ModelResult<T> Fail(string error, TimeSpan elapsed) => new(false, default, error, elapsed);
}

/// <summary>Raw 16-bit PCM audio received from the service (same shape as the Mic module's clip, without depending on it).</summary>
public sealed record ModelAudio(byte[] Pcm16, int SampleRate, int Channels);

/// <summary>A callout phrased by the model: the words and their voice.</summary>
public sealed record NarrationResult(string Text, ModelAudio Audio);
