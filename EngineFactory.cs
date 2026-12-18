namespace FlightCompanion.ModelHost.Engines;

/// <summary>
/// Chooses the engines named in the config. Real adapters plug in here, one case each, without touching Program.cs:
/// "whispercpp" (stt), "ollama" (llm), "piper" (tts).
/// </summary>
public static class EngineFactory
{
    public static EngineSet Create(HostConfig config)
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };

        ISpeechToText stt = config.Stt.Engine switch
        {
            "stub" => new StubSpeechToText(config.Stt),
            "whispercpp" => new WhisperCppSpeechToText(config.Stt, http),
            var other => throw new NotSupportedException($"stt.engine '{other}' is unknown. Available: stub, whispercpp.")
        };

        // One LLM engine serves all the language jobs.
        IClearanceParser parser;
        INarrator narrator;
        IDialogueModel dialogue;
        switch (config.Llm.Engine)
        {
            case "stub":
                parser = new StubClearanceParser();
                narrator = new StubNarrator();
                dialogue = new StubDialogueModel(parser);
                break;
            case "ollama":
                var ollama = new OllamaModel(config, http);
                (parser, narrator, dialogue) = (ollama, ollama, ollama);
                break;
            default:
                throw new NotSupportedException($"llm.engine '{config.Llm.Engine}' is unknown. Available: stub, ollama.");
        }

        ITextToSpeech tts = config.Tts.Engine switch
        {
            "stub" => new StubTextToSpeech(config.Tts),
            var other => throw new NotSupportedException($"tts.engine '{other}' is not built yet. Available: stub. Planned: piper.")
        };

        return new EngineSet(stt, parser, narrator, dialogue, tts);
    }
}
