namespace FlightCompanion.ModelHost.Engines;

/// <summary>
/// Chooses the engines named in the config. Real adapters plug in here, one case each, without touching Program.cs:
/// "whispercpp" (stt), "ollama" (llm), "piper" (tts).
/// </summary>
public static class EngineFactory
{
    public static EngineSet Create(HostConfig config)
    {
        ISpeechToText stt = config.Stt.Engine switch
        {
            "stub" => new StubSpeechToText(config.Stt),
            var other => throw new NotSupportedException($"stt.engine '{other}' is not built yet. Available: stub. Planned: whispercpp.")
        };

        // One LLM engine serves both jobs: parsing radio calls and phrasing callouts.
        (IClearanceParser parser, INarrator narrator) = config.Llm.Engine switch
        {
            "stub" => ((IClearanceParser)new StubClearanceParser(), (INarrator)new StubNarrator()),
            var other => throw new NotSupportedException($"llm.engine '{other}' is not built yet. Available: stub. Planned: ollama.")
        };

        ITextToSpeech tts = config.Tts.Engine switch
        {
            "stub" => new StubTextToSpeech(config.Tts),
            var other => throw new NotSupportedException($"tts.engine '{other}' is not built yet. Available: stub. Planned: piper.")
        };

        return new EngineSet(stt, parser, narrator, tts);
    }
}
