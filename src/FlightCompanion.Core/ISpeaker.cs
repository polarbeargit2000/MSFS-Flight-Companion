namespace FlightCompanion.Core;

public interface ISpeaker
{
    void Speak(string text);
    void Stop();
}
