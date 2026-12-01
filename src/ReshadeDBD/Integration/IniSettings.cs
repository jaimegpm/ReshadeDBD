using System.Text;
using System.Text.RegularExpressions;
using System.Security.Cryptography;

namespace ReshadeDBD.Integration;

internal static class IniSettings
{
    public static Dictionary<string, string> Section(string file, string name)
    {
        var entries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(file))
            return entries;
        foreach (var entry in Entries(File.ReadLines(file), name))
            entries[entry.Key] = entry.Value;
        return entries;
    }

    internal static IEnumerable<(string Section, string Key, string Value)> Entries(IEnumerable<string> lines, string? filter = null)
    {
        var section = "";
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] is ';' or '#') continue;
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                section = line[1..^1];
                continue;
            }
            if (filter != null && !section.Equals(filter, StringComparison.OrdinalIgnoreCase)) continue;
            var split = line.IndexOf('=');
            if (split > 0) yield return (section, line[..split].Trim(), line[(split + 1)..].Trim());
        }
    }

    public static string[] Values(string value)
    {
        var result = new List<string>();
        var part = new StringBuilder();
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] != ',') part.Append(value[i]);
            else if (i + 1 < value.Length && value[i + 1] == ',') { part.Append(','); i++; }
            else { result.Add(part.ToString().Trim()); part.Clear(); }
        }
        if (part.Length > 0) result.Add(part.ToString().Trim());
        return result.ToArray();
    }

    public static void WriteGeneral(string file, Dictionary<string, string> changes, string data)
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
        var remaining = new Dictionary<string, string>(changes, StringComparer.OrdinalIgnoreCase);
        for (var i = start + 1; i < end; i++)
        {
            var line = lines[i];
            var split = line.IndexOf('=');
            if (split < 0) continue;
            var key = line[..split].Trim();
            if (!changes.TryGetValue(key, out var value)) continue;
            lines[i] = line[..(split + 1)] + value;
            remaining.Remove(key);
        }
        lines.InsertRange(start + 1, remaining.Select(pair => pair.Key + "=" + pair.Value));
        var temp = file + ".ReshadeDBD-" + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, string.Join(delimiter, lines), encoding);
            var backupFolder = Directory.CreateDirectory(Path.Combine(data, "Backups")).FullName;
            var location = SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(file).ToUpperInvariant()));
            var backup = Path.Combine(backupFolder, $"ReShade-{Convert.ToHexString(location.AsSpan(0, 8))}-original.ini");
            if (!File.Exists(backup)) File.Copy(file, backup);
            File.Replace(temp, file, file + ".ReshadeDBD.bak", true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
