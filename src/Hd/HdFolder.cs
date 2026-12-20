namespace ArcadeAmerica.Hd;

public static class HdFolder
{
    /// <summary>The HD pictures are kept next to the engine's settings unless the player wants them elsewhere.</summary>
    public static string Standard(string settingsFile) => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settingsFile))!, "hd");
}
