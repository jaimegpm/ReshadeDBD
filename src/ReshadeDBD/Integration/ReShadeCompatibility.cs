namespace ReshadeDBD.Integration;

public enum ReShadeState { Missing, UnknownVersion, Outdated, MissingConfiguration, Ready }

public static class ReShadeCompatibility
{
    public static Version Minimum { get; } = new(6, 0, 0);
    public const string SetupPage = "https://reshade.me/#download";

    public static ReShadeState Evaluate(bool found, string? version, bool configured)
    {
        if (!found) return ReShadeState.Missing;
        if (!Version.TryParse(version, out var number)) return ReShadeState.UnknownVersion;
        if (new Version(number.Major, number.Minor, Math.Max(0, number.Build)) < Minimum)
            return ReShadeState.Outdated;
        return configured ? ReShadeState.Ready : ReShadeState.MissingConfiguration;
    }

    public static string Describe(ReShadeState state) => state switch
    {
        ReShadeState.Missing => "Install ReShade for this game executable.",
        ReShadeState.UnknownVersion => "The ReShade version could not be verified. Select the correct installation or update with the official setup.",
        ReShadeState.Outdated => $"Update to ReShade {Minimum} or later for the full preset and preview workflow.",
        ReShadeState.MissingConfiguration => "ReShade.ini is missing. Launch the game once or use the official setup, then check again.",
        _ => $"Compatible. Minimum version {Minimum}."
    };

    internal static string BasePath(string binaryFolder)
    {
        var settings = IniSettings.Section(Path.Combine(binaryFolder, "ReShade.ini"), "INSTALL");
        foreach (var value in new[] { settings.GetValueOrDefault("BasePath"), Environment.GetEnvironmentVariable("RESHADE_BASE_PATH_OVERRIDE") })
        {
            if (string.IsNullOrWhiteSpace(value)) continue;
            try
            {
                var path = Path.GetFullPath(Environment.ExpandEnvironmentVariables(value), binaryFolder);
                if (Directory.Exists(path)) return Path.TrimEndingDirectorySeparator(path);
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException) { }
        }
        return binaryFolder;
    }
}
