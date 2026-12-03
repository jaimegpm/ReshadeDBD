using ReshadeDBD.Library;
using ReshadeDBD.Market.Contracts;

namespace ReshadeDBD.Market;

internal sealed record SubmissionFile(DraftFile Descriptor, byte[] Bytes)
{
    public string Name => Descriptor.RelativePath;
    public override string ToString() => Name;
}

internal sealed record SubmissionFolder(string Folder, SubmissionFile[] Files, int Excluded)
{
    public int Total => Files.Sum(f => f.Bytes.Length);

    public static SubmissionFolder Read(string folder, CancellationToken token)
    {
        if (File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint)) throw new InvalidDataException("Choose a folder that is not a link.");
        var files = new List<SubmissionFile>();
        var paths = new List<string>();
        var excluded = 0;
        var entries = Directory.EnumerateFiles(folder, "*", new EnumerationOptions
        {
            RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false
        });
        foreach (var path in entries)
        {
            token.ThrowIfCancellationRequested();
            if (Path.GetExtension(path).Equals(".ini", StringComparison.OrdinalIgnoreCase)) paths.Add(path);
            else excluded++;
            if (paths.Count > 128) throw new InvalidDataException("Choose a folder with up to 128 preset files.");
        }
        var total = 0;
        foreach (var path in paths.Order(StringComparer.OrdinalIgnoreCase))
        {
            token.ThrowIfCancellationRequested();
            var relative = Path.GetRelativePath(folder, path).Replace('\\', '/');
            MarketPolicy.ValidatePath(relative);
            using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (input.Length > 256 * 1024) throw new InvalidDataException(relative + " exceeds 256 KiB.");
            total += checked((int)input.Length);
            if (total > 4 * 1024 * 1024) throw new InvalidDataException("A submission can contain up to 4 MiB of presets.");
            var bytes = new byte[input.Length];
            input.ReadExactly(bytes);
            try { MarketPolicy.ValidateFile(relative, bytes); }
            catch (InvalidDataException ex) { throw new InvalidDataException(relative + ": " + ex.Message, ex); }
            files.Add(new(new(files.Count, relative, bytes.Length, MarketFeed.Digest(bytes)), bytes));
        }
        if (files.Count == 0) throw new InvalidDataException("Choose a folder containing at least one ReShade preset.");
        return new(folder, files.ToArray(), excluded);
    }

    public ProposedAssignment[] Suggest(MarketSearch directory)
    {
        return Files.Select(f =>
        {
            var name = MapCatalog.Normalize(Path.GetFileNameWithoutExtension(f.Name));
            var hits = directory.Maps.Select(m => (map: m, length: m.Keys.Where(k => k.Length > 0 && name.Contains(k, StringComparison.Ordinal)).Select(k => k == name ? int.MaxValue : k.Length).DefaultIfEmpty().Max()))
                .Where(h => h.length > 0).OrderByDescending(h => h.length).ThenBy(h => h.map.Parent != null).ToArray();
            if (hits.Length == 0 || hits.Length > 1 && hits[1].length == hits[0].length && (hits[1].map.Parent == null) == (hits[0].map.Parent == null)) return null;
            return new ProposedAssignment(MapCatalog.Normalize(hits[0].map.Name), f.Descriptor.Ordinal);
        }).OfType<ProposedAssignment>().GroupBy(a => a.MapId).Where(g => g.Count() == 1).Select(g => g.Single()).ToArray();
    }
}
