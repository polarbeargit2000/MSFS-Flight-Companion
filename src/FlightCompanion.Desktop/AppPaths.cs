using System.IO;

namespace FlightCompanion.Desktop;

public static class AppPaths
{
    public static readonly string DataDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MSFSFlightCompanion");

    public static readonly string LogDir = Path.Combine(DataDir, "logs");

    public static readonly string ChecklistDir = Path.Combine(DataDir, "checklists");
    
    public static readonly string PttBindingsPath = Path.Combine(DataDir, "ptt-bindings.json");

    /// <summary>The saved SimBrief username or pilot ID.</summary>
    public static readonly string SimBriefSettingsPath = Path.Combine(DataDir, "simbrief.json");

    /// <summary>Where the model service is: profiles for this PC and for the model PC.</summary>
    public static readonly string ModelClientConfigPath = Path.Combine(DataDir, "model-client.json");
}
