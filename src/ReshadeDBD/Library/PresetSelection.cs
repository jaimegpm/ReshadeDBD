namespace ReshadeDBD.Library;

internal sealed record PresetSelection(Preset Preset, string? Map = null, bool IsDefault = false)
{
    public string? Detail => (IsDefault, Map) switch
    {
        (true, null) => "Pack default",
        (true, _) => $"Pack default for {Map}",
        _ => string.Equals(Map, Preset.Name, StringComparison.OrdinalIgnoreCase) ? null : Map
    };
}
