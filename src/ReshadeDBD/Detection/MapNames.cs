using System.Globalization;
using System.Text;
using System.Text.Json;
using ReshadeDBD.Library;
using ReshadeDBD.Selector;

namespace ReshadeDBD.Detection;

internal sealed record DetectedMap(string Name, string Realm, string? Variant = null, bool Numbered = false)
{
    private static readonly string[] Numbers = ["I", "II", "III", "IV", "V"];

    public string Title => Variant == null ? Name : Name + " " + Variant;

    public Preset? Resolve(SelectorIndex index)
    {
        Preset? Find(string title) => index.Assignment(title)?.Preset;
        var shared = Find(Name) ?? Find(Realm) ?? index.Fallback;
        if (Variant != null) return Find(Name + " " + Variant) ?? shared;
        if (Numbered)
        {
            var choices = Numbers.Select(n => Find(Name + " " + n) ?? shared).Distinct().Take(2).ToArray();
            return choices.Length == 1 ? choices[0] : null;
        }
        if (Name == "Raccoon City Police Station")
        {
            var east = Find(Name + " East Wing") ?? shared;
            var west = Find(Name + " West Wing") ?? shared;
            return east == west ? east : null;
        }
        return shared;
    }
}

internal sealed class MapNames
{
    private sealed record Region(string[] Realm, string[][] Maps);
    private sealed record Entry(string Text, string RealmText, DetectedMap Map, string? Direction);
    private readonly List<Entry> entries = [];
    private readonly Dictionary<string, string> realms = new(StringComparer.Ordinal);
    private static readonly string[] Numbers = ["I", "II", "III", "IV", "V"];

    public MapNames(string file, string model)
    {
        var regions = JsonSerializer.Deserialize<Region[]>(File.ReadAllText(file)) ?? throw new InvalidDataException("Map names are unavailable.");
        IEnumerable<string> Labels(string[] names) => model == "eng" ? names.Take(1) : names.Skip(1);
        foreach (var region in regions)
        {
            var realm = region.Realm[0];
            foreach (var label in Labels(region.Realm)) realms[Fold(label)] = realm;
            foreach (var names in region.Maps)
            {
                var number = names[0] == "Badham Preschool";
                var map = new DetectedMap(names[0], realm, Numbered: number);
                foreach (var label in Labels(names))
                {
                    Add(label, map);
                    if (number) foreach (var n in Numbers) Add(label + " " + n, map with { Variant = n });
                }
                if (names[0] == "Treatment Theatre" && model == "eng") Add("Treatment Theater", map);
            }
        }
        var station = new DetectedMap("Raccoon City Police Station", "Raccoon City");
        if (model == "eng") Add(station.Name, station);
        else
        {
            Add("Comisaría de Raccoon City", station);
            Add("Departamento de policía de Raccoon City", station);
        }
    }

    private void Add(string text, DetectedMap map)
    {
        var folded = Fold(text);
        var direction = folded.Split(' ').FirstOrDefault(w => w is "west" or "east" or "oeste" or "este");
        entries.Add(new(folded, map.Realm, map, direction));
    }

    internal static string Fold(string text)
    {
        var result = new StringBuilder();
        var space = false;
        foreach (var ch in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            if (ch is '\'' or '’') continue;
            if (!char.IsLetterOrDigit(ch)) { space = true; continue; }
            if (space && result.Length > 0) result.Append(' ');
            result.Append(char.ToLowerInvariant(ch));
            space = false;
        }
        return result.ToString();
    }

    public DetectedMap? Match(string title, string realm, bool strongLayout, bool aligned = false)
    {
        var text = Fold(title);
        var lastSpace = title.TrimEnd().LastIndexOf(' ');
        if (lastSpace >= 0)
        {
            var suffix = title[(lastSpace + 1)..].TrimEnd();
            var stem = Fold(title[..lastSpace]);
            if (suffix.Contains('|') && suffix.All(c => c is '|' or 'I' or 'V') &&
                entries.Any(e => e.Map.Numbered && e.Text == stem && e.Map.Variant == null))
            {
                var roman = suffix.Replace('|', 'I');
                text = Numbers.Contains(roman) ? stem + " " + roman.ToLowerInvariant() : stem;
            }
        }
        if (text.Length < 4) return null;
        var parent = realms.GetValueOrDefault(Fold(realm));
        var exact = entries.FirstOrDefault(e => e.Text == text && (parent == null || e.RealmText == parent));
        if (exact != null && (strongLayout || parent != null)) return exact.Map;
        if (text.Length < 7 || (!aligned && !strongLayout && parent == null)) return null;

        var words = text.Split(' ');
        var letters = text.Replace(" ", "");
        var best = 0d;
        var next = 0d;
        DetectedMap? match = null;
        foreach (var entry in entries)
        {
            if (parent != null && parent != entry.RealmText) continue;
            if (entry.Direction != null && !words.Contains(entry.Direction)) continue;
            if (entry.Map.Numbered && (entry.Map.Variant?.ToLowerInvariant() != (Numbers.Contains(words[^1].ToUpperInvariant()) ? words[^1] : null))) continue;
            var length = Math.Max(text.Length, entry.Text.Length);
            if (Math.Abs(text.Length - entry.Text.Length) > length / 5) continue;
            var score = 1d - (double)Distance(text, entry.Text) / length;
            var corroborated = aligned && !entry.Map.Numbered && entry.Direction == null && letters.Length >= 13 &&
                entry.Text.Split(' ').Count(word => word.Length >= 4 && words.Contains(word)) >= 2;
            if (corroborated)
            {
                var expected = entry.Text.Replace(" ", "");
                var agreement = 1d - (double)Distance(letters, expected) / Math.Max(letters.Length, expected.Length);
                if (agreement >= .875) score = Math.Max(score, agreement + .04);
            }
            if (!strongLayout && parent == null && !corroborated) continue;
            if (score > best)
            {
                if (match != entry.Map) next = Math.Max(next, best);
                (best, match) = (score, entry.Map);
            }
            else if (match != entry.Map) next = Math.Max(next, score);
        }
        return best >= (parent == null ? .91 : .84) && best - next >= .065 ? match : null;
    }

    private static int Distance(string a, string b)
    {
        Span<int> row = stackalloc int[b.Length + 1];
        for (var j = 0; j < row.Length; j++) row[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            var diagonal = row[0];
            row[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var above = row[j];
                row[j] = Math.Min(Math.Min(row[j - 1], above) + 1, diagonal + (a[i - 1] == b[j - 1] ? 0 : 1));
                diagonal = above;
            }
        }
        return row[^1];
    }
}
