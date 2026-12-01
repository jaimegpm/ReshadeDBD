using System.Text;
using System.Text.RegularExpressions;

namespace ReshadeDBD.Integration;

internal static class IniSettings
{
    public static Dictionary<string, string> Section(string file, string name)
    {
        var entries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(file))
            return entries;
        var section = "";
        foreach (var raw in File.ReadLines(file))
        {
            var line = raw.Trim();
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                section = line[1..^1];
                continue;
            }
            var split = line.IndexOf('=');
            if (split > 0 && section.Equals(name, StringComparison.OrdinalIgnoreCase))
                entries[line[..split].Trim()] = line[(split + 1)..].Trim();
        }
        return entries;
    }

    public static void SetPreset(string file, string preset)
    {
        using var reader = new StreamReader(file, new UTF8Encoding(false), true);
        var original = reader.ReadToEnd();
        var encoding = reader.CurrentEncoding;
        reader.Close();
        var delimiter = original.Contains("\r\n") ? "\r\n" : "\n";
        var lines = Regex.Split(original, @"\r?\n").ToList();
        var start = lines.FindIndex(l => l.Trim().Equals("[GENERAL]", StringComparison.OrdinalIgnoreCase));
        if (start < 0)
        {
            start = lines.Count;
            lines.Add("[GENERAL]");
        }
        var end = lines.FindIndex(start + 1, l => l.TrimStart().StartsWith('['));
        if (end < 0)
            end = lines.Count;
        var seen = false;
        for (var i = start + 1; i < end; i++)
        {
            var line = lines[i].Trim();
            var split = line.IndexOf('=');
            if (split < 0)
                continue;
            var key = line[..split].Trim();
            if (key.Equals("PresetPath", StringComparison.OrdinalIgnoreCase))
            {
                lines[i] = "PresetPath=" + preset;
                seen = true;
            }
            if (key.Equals("StartupPresetPath", StringComparison.OrdinalIgnoreCase) && line[(split + 1)..].Trim().Length > 0)
                lines[i] = "StartupPresetPath=" + preset;
        }
        if (!seen)
            lines.Insert(start + 1, "PresetPath=" + preset);
        var temp = file + ".ReshadeDBD-" + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, string.Join(delimiter, lines), encoding);
            File.Replace(temp, file, file + ".ReshadeDBD.bak", true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
