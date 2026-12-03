using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ReshadeDBD.Market.Contracts;

public static partial class MarketPolicy
{
    public const int MaxFiles = 128, MaxFileBytes = 256 * 1024, MaxPackBytes = 4 * 1024 * 1024;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    internal static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException(message);
    }

    public static string Digest(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    public static bool IsDigest(string? text) => text is { Length: 64 } && text.All(c => char.IsAsciiDigit(c) || c is >= 'a' and <= 'f');
    public static bool IsMapId(string? value) => value is { Length: > 0 and <= 100 } && value.All(c => char.IsAsciiDigit(c) || c is >= 'a' and <= 'z');
    public static bool IsLabel(string? text, int limit = 100) => text is {Length: > 0} && text.Length <= limit && text == text.Trim() &&
        !text.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format);

    public static bool IsSource(string? text)
    {
        if (text == null) return true;
        if (!IsLabel(text, 2048) || text.Contains('\\') || !text.StartsWith("https://",StringComparison.OrdinalIgnoreCase) || !Uri.TryCreate(text, UriKind.Absolute, out var u) ||
            u.Scheme != "https" || u.UserInfo.Length != 0 || !u.IsDefaultPort || u.HostNameType != UriHostNameType.Dns ||
            u.IsLoopback || !u.IdnHost.Contains('.') || u.Fragment.Length != 0) return false;
        var host = u.IdnHost.ToLowerInvariant();
        if (PrivateSuffix().IsMatch(host) || !PublicHost().IsMatch(host)) return false;
        var path = Uri.UnescapeDataString(u.AbsolutePath);
        if (path.Contains('%') || path.Contains('\\') || path.Any(char.IsControl) || SecretEndpoint().IsMatch(path)) return false;
        return u.Query.Length == 0 || (host is "youtube.com" or "www.youtube.com" or "m.youtube.com") &&
            path == "/watch" && YoutubeQuery().IsMatch(u.Query);
    }

    public static void ValidatePath(string relativePath)
    {
        Require(relativePath is { Length: > 0 and <= 180 } && relativePath.EndsWith(".ini", StringComparison.OrdinalIgnoreCase),
            "Choose an INI file with a relative path of up to 180 characters.");
        var parts = relativePath!.Split('/');
        Require(parts.Length <= 9 && parts.All(p => IsLabel(p, 180) && !p.StartsWith('.') && !p.EndsWith('.') &&
            !p.Any(c => "<>:\"\\|?*".Contains(c)) && !DeviceName().IsMatch(p.Split('.')[0].TrimEnd())), "Use an ordinary Windows filename and at most eight folders.");
    }

    public static void ValidateDraft(DraftDescriptor d)
    {
        Require(d is { SchemaVersion: 1 } && IsLabel(d.Title) && IsLabel(d.CreatorName), "Enter a pack name and creator of up to 100 characters.");
        Require(d!.Relationship is "self" or "thirdParty" && d.RedistributionConfirmed, "Confirm permission to share the complete pack.");
        Require(IsSource(d.SourceUrl) && (d.Relationship == "self" || d.SourceUrl != null), "Enter a public HTTPS source for the original creator.");
        Require(d.SubmitterAlias == null || IsLabel(d.SubmitterAlias), "Use a short submitter name.");
        Require(d.Files is {Length: > 0 and <= MaxFiles}, "Choose a folder with between 1 and 128 presets.");
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        for (int i = 0; i < d.Files!.Length; i++)
        {
            var f = d.Files[i];
            Require(f != null && f.Ordinal == i && f.ByteLength is > 0 and <= MaxFileBytes && IsDigest(f.Sha256), "A preset size, file order or checksum is invalid.");
            ValidatePath(f!.RelativePath);
            Require(paths.Add(f.RelativePath.Normalize()), "Two presets have the same Windows path.");
            total += f.ByteLength;
        }
        CheckDirectoryPaths(paths);
        Require(total <= MaxPackBytes, "A pack can contain up to 4 MiB of preset data.");
        Require(d.DefaultFileOrdinal == null || d.DefaultFileOrdinal >= 0 && d.DefaultFileOrdinal < d.Files.Length, "Choose a default from this pack.");
        var maps = new HashSet<string>();
        Require(d.ProposedAssignments is {Length: <= 256} && d.ProposedAssignments.All(a => a != null && IsMapId(a.MapId) && maps.Add(a.MapId) &&
            a.FileOrdinal >= 0 && a.FileOrdinal < d.Files.Length), "Every map must point to a preset in this pack.");
    }

    internal static void CheckDirectoryPaths(HashSet<string> paths)
    {
        foreach (var path in paths)
            for (int cut = path.IndexOf('/'); cut >= 0; cut = path.IndexOf('/',cut+1))
                Require(!paths.Contains(path[..cut]), "A preset filename is also used as a folder.");
    }

    public static string[] ValidateFile(string relativePath, byte[] content)
    {
        ValidatePath(relativePath);
        Require(content.Length is > 0 and <= MaxFileBytes, "A preset must fit within 256 KiB.");
        string text;
        try { text = Utf8.GetString(content); }
        catch (DecoderFallbackException) { throw new InvalidDataException("Save the preset as UTF-8."); }
        var effects = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool section = false, techniques = false;
        foreach (var raw in text.TrimStart('\ufeff').Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            Require(Utf8.GetByteCount(line) <= 65536 && !line.Any(c => char.IsControl(c) && c != '\t'),
                "The preset contains an unsupported control character or an oversized line.");
            line = line.Trim();
            if (line.Length == 0 || line[0] is ';' or '#') continue;
            if (line.StartsWith('['))
            {
                Require(line.EndsWith(']') && Shader().IsMatch(line[1..^1]), "Only shader settings sections are supported.");
                section = true;
                continue;
            }
            int cut = line.IndexOf('=');
            Require(cut > 0, "A preset setting is missing its value.");
            string key = line[..cut].Trim(), value = line[(cut + 1)..].Trim();
            if (key == "PreprocessorDefinitions")
            {
                Require(value.Length == 0 || value.Split(',').All(v => Macro().IsMatch(v.Trim())), "Only simple numeric or boolean shader definitions are supported.");
            }
            else if (!section && key is "Techniques" or "TechniqueSorting")
            {
                if (key == "Techniques")
                {
                    Require(!techniques, "The preset declares Techniques more than once.");
                    techniques = true;
                }
                if (value.Length == 0) continue;
                foreach (var token in value.Split(','))
                {
                    var parts = token.Trim().Split('@');
                    Require(parts.Length is 1 or 2 && Identifier().IsMatch(parts[0]) && (parts.Length == 1 || Shader().IsMatch(parts[1])), "A shader technique name is invalid.");
                    if (key == "Techniques") effects.Add(parts.Length == 2 ? parts[1] : parts[0]);
                }
            }
            else if (!section && key.StartsWith("Key", StringComparison.Ordinal))
            {
                var name = key[3..].Split('@');
                Require(name.Length is 1 or 2 && Identifier().IsMatch(name[0]) && (name.Length == 1 || Shader().IsMatch(name[1])) &&
                    Hotkey().IsMatch(value), "A shader shortcut is invalid.");
            }
            else
            {
                Require(section && Identifier().IsMatch(key) && value.Length != 0 && value.Split(',').All(v => Scalar().IsMatch(v.Trim())), "Only numeric or boolean shader settings are supported.");
            }
        }
        Require(techniques, "A ReShade preset must declare Techniques, including a neutral preset.");
        return [.. effects];
    }

    [GeneratedRegex(@"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|(?:COM|LPT)[1-9¹²³])$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DeviceName();
    [GeneratedRegex(@"\.(?:localhost|local|internal|intranet|private|lan|home|corp|localdomain|test|invalid|onion|arpa)$")] private static partial Regex PrivateSuffix();
    [GeneratedRegex(@"^(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+(?:[a-z]{2,63}|xn--[a-z0-9-]{2,59})$")] private static partial Regex PublicHost();
    [GeneratedRegex(@"(?:^|/)(?:api|webhooks?|hooks|oauth2?|token|tokens|login)(?:/|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex SecretEndpoint();
    [GeneratedRegex(@"^\?v=[a-zA-Z0-9_-]{11}$")] private static partial Regex YoutubeQuery();
    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]{0,159}$")] private static partial Regex Identifier();
    [GeneratedRegex(@"^[A-Za-z0-9_][A-Za-z0-9_ .()+-]{0,117}\.[fF][xX]$")] private static partial Regex Shader();
    [GeneratedRegex(@"^(?:[-+]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][-+]?[0-9]{1,3})?|true|false)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Scalar();
    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]{0,127}=(?:[-+]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][-+]?[0-9]{1,3})?|true|false)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Macro();
    [GeneratedRegex(@"^[0-9]{1,3}(?:,[0-9]{1,3}){0,3}$")] private static partial Regex Hotkey();
}
