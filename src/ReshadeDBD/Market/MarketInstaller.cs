using System.Security.Cryptography;
using System.Text.Json;
using ReshadeDBD.Library;
using ReshadeDBD.Market.Contracts;
using ReshadeDBD.Storage;

namespace ReshadeDBD.Market;

public sealed record MarketOrigin(string PackId, string RevisionId, string FileId, string RelativePath, string Sha256, string Operation);
internal sealed record InstallDestination(string? PackId, string? NewName, string? Map, bool Assign, string? PreviousAssignment);
internal sealed record LocalCopy(string Label, string? PackId = null);

internal sealed class MarketInstaller(SettingsStore settings, PresetLibrary library, MarketSearch directory)
{
    private sealed record WriteEntry(string RelativePath, string Sha256, int Ordinal);
    private sealed record Journal(string PackId, WriteEntry[] Files);
    private static string Transactions(SettingsStore store) => Path.Combine(store.Root, "Market", "Transactions");

    public async Task<Pack> InstallAsync(CatalogPack offer, CatalogFile? single, InstallDestination destination,
        Func<CatalogFile, CancellationToken, Task<byte[]>> download, CancellationToken token)
    {
        var files = single == null ? offer.Files : [single];
        var bytes = new Dictionary<string, byte[]>();
        foreach (var file in files)
        {
            token.ThrowIfCancellationRequested();
            var data = await download(file, token);
            if (data.LongLength != file.ByteLength || MarketFeed.Digest(data) != file.Sha256) throw new InvalidDataException("A preset failed verification.");
            MarketPolicy.ValidateFile(file.RelativePath, data);
            bytes.Add(file.Id, data);
        }
        var result = await Task.Run(() =>
        {
            lock (CommitLock)
            {
                Recover(settings, library);
                return Commit(offer, files, bytes, single == null, destination, token);
            }
        }, token);
        library.Invalidate(result.Id);
        return result;
    }

    private Pack Commit(CatalogPack offer, CatalogFile[] files, Dictionary<string, byte[]> bytes, bool whole, InstallDestination target, CancellationToken token)
    {
        var operation = Guid.NewGuid().ToString("N");
        var stage = Path.Combine(Transactions(settings), operation);
        Pack? installed = null;
        try
        {
            settings.Change(s =>
            {
                token.ThrowIfCancellationRequested();
                var isNew = target.PackId == null;
                var pack = isNew ? new Pack(Guid.NewGuid().ToString("N"), PresetLibrary.AvailableName(target.NewName ?? offer.Title, s.Packs), false)
                    : s.Packs.FirstOrDefault(p => p.Id == target.PackId) ?? throw new InvalidDataException("The destination pack was removed. Choose another pack.");
                if (target.Assign && target.Map != null && !string.Equals(pack.MapAssignments.GetValueOrDefault(target.Map), target.PreviousAssignment, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("The map assignment changed. Review the destination again.");
                var folder = Path.Combine(library.ManagedRoot, pack.Id);
                var existing = isNew ? [] : library.ReadCatalog([pack])[pack.Id];
                var taken = existing.Select(p => p.RelativePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var writes = new List<WriteEntry>();
                var paths = new Dictionary<string, string>();
                var origins = pack.MarketFiles.ToList();
                Directory.CreateDirectory(stage);
                foreach (var file in files)
                {
                    var path = DiskPath(file.RelativePath);
                    var identical = whole ? null : existing.FirstOrDefault(p => SameFile(p.FilePath, file.Sha256, file.ByteLength));
                    if (identical != null) path = identical.RelativePath;
                    else
                    {
                        var parent = Path.GetDirectoryName(path) ?? "";
                        var basename = Path.GetFileNameWithoutExtension(path);
                        for (var n = 1; taken.Contains(path) || Path.Exists(SafePath(folder, path)); n++)
                        {
                            var suffix = $" ({n}).ini";
                            var room = 180 - (parent.Length == 0 ? 0 : parent.Length + 1) - suffix.Length;
                            if (room < 1) throw new InvalidDataException("This preset path is too long to save another copy.");
                            path = Path.Combine(parent, basename[..Math.Min(room, basename.Length)] + suffix);
                        }
                        taken.Add(path);
                        var ordinal = writes.Count;
                        AtomicFile.Write(Path.Combine(stage, ordinal.ToString()), bytes[file.Id]);
                        writes.Add(new(path, file.Sha256, ordinal));
                    }
                    paths.Add(file.Id, path);
                    origins.RemoveAll(o => o.PackId == offer.Id && o.FileId == file.Id && o.RelativePath.Equals(path, StringComparison.OrdinalIgnoreCase));
                    origins.Add(new(offer.Id, offer.RevisionId, file.Id, path, file.Sha256, operation));
                }
                var mappings = new Dictionary<string, string>(pack.MapAssignments, StringComparer.OrdinalIgnoreCase);
                if (whole)
                {
                    foreach (var a in offer.Assignments)
                        if (directory.ById.TryGetValue(a.MapId, out var map)) mappings[map.Name] = paths[a.FileId];
                }
                else if (target.Assign && target.Map != null) mappings[target.Map] = paths[files[0].Id];
                var selectedPaths = mappings.Values.ToHashSet(StringComparer.OrdinalIgnoreCase);
                installed = pack with
                {
                    MarketFiles = origins.ToArray(), MarketPackId = whole ? offer.Id : pack.MarketPackId,
                    MarketRevisionId = whole ? offer.RevisionId : pack.MarketRevisionId, MapAssignments = mappings,
                    DefaultPreset = isNew ? (offer.DefaultFileId is { } id && paths.TryGetValue(id, out var fallback) ? fallback : paths[files[0].Id]) : pack.DefaultPreset,
                    StandalonePresets = pack.StandalonePresets.Where(p => !selectedPaths.Contains(p)).ToArray()
                };
                AtomicFile.Write(Path.Combine(stage, "journal.json"), JsonSerializer.SerializeToUtf8Bytes(new Journal(pack.Id, writes.ToArray())));
                token.ThrowIfCancellationRequested();
                foreach (var w in writes)
                {
                    var path = SafePath(folder, w.RelativePath);
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    File.Move(Path.Combine(stage, w.Ordinal.ToString()), path);
                }
                return s with { Packs = isNew ? [.. s.Packs, installed] : s.Packs.Select(p => p.Id == installed.Id ? installed : p).ToArray() };
            });
            return installed!;
        }
        finally { Recover(settings, library); }
    }

    private static readonly object CommitLock = new();

    public static bool Recover(SettingsStore settings, PresetLibrary library)
    {
        lock (CommitLock)
        {
            var root = Transactions(settings);
            var held = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var complete = true;
            try
            {
                string[] paths;
                try { paths = Directory.GetDirectories(root); }
                catch (DirectoryNotFoundException) { paths = []; }
                if (paths.Length > 0) settings.Change(s =>
                {
                    foreach (var path in paths)
                    {
                        try { if (!RecoverOperation(path, library, s.Packs, held)) complete = false; }
                        catch (DirectoryNotFoundException) when (!Directory.Exists(path)) { }
                        catch (Exception ex) when (IsRecoveryError(ex)) { complete = false; }
                    }
                    return s;
                });
            }
            catch (Exception ex) when (IsRecoveryError(ex)) { return false; }
            library.ExcludePendingFiles(held);
            return complete;
        }
    }

    private static bool IsRecoveryError(Exception ex) => ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException;

    private static bool RecoverOperation(string stage, PresetLibrary library, Pack[] packs, HashSet<string> held)
    {
        var operation = Path.GetFileName(stage);
        if (!Guid.TryParseExact(operation, "N", out _) || File.GetAttributes(stage).HasFlag(FileAttributes.ReparsePoint)) return true;
        var file = Path.Combine(stage, "journal.json");
        if (File.Exists(file) && !packs.Any(p => p.MarketFiles.Any(o => o.Operation == operation)))
        {
            if (JsonSerializer.Deserialize<Journal>(File.ReadAllBytes(file)) is not { Files: not null } journal) return false;
            var pack = packs.FirstOrDefault(p => p.Id == journal.PackId);
            if (pack?.Bundled != true && !Guid.TryParseExact(journal.PackId, "N", out _)) return false;
            var folder = Path.Combine(library.ManagedRoot, journal.PackId);
            var complete = true;
            foreach (var entry in journal.Files)
            {
                if (entry == null || string.IsNullOrEmpty(entry.RelativePath) || entry.Ordinal < 0) return false;
                var dest = SafePath(folder, entry.RelativePath);
                // A missing staged file has moved into the pack, where a later install may now own it.
                if (File.Exists(Path.Combine(stage, entry.Ordinal.ToString())) ||
                    pack?.MarketFiles.Any(o => o.Sha256 == entry.Sha256 && o.RelativePath.Equals(entry.RelativePath, StringComparison.OrdinalIgnoreCase)) == true) continue;
                try
                {
                    if (!SameFile(dest, entry.Sha256)) continue;
                    File.Delete(dest);
                    if (pack != null) library.Invalidate(pack.Id);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    held.Add(dest);
                    complete = false;
                }
            }
            if (!complete) return false;
            if (pack == null && Directory.Exists(folder)) RemoveEmptyFolders(folder);
        }
        Directory.Delete(stage, true);
        return true;
    }

    private static void RemoveEmptyFolders(string folder)
    {
        if (File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint)) return;
        foreach (var child in Directory.EnumerateDirectories(folder)) RemoveEmptyFolders(child);
        if (!Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
    }

    public LocalCopy Locate(CatalogPack offer, CatalogFile? file = null)
    {
        LocalCopy result = new("");
        foreach (var pack in library.Packs)
        {
            var whole = pack.MarketPackId == offer.Id;
            if (file == null && !whole) continue;
            var origins = pack.MarketFiles.Where(o => o.PackId == offer.Id && (file == null || o.FileId == file.Id)).ToArray();
            if (origins.Length == 0) continue;
            if (file == null ? pack.MarketRevisionId != offer.RevisionId : origins.All(o => o.RevisionId != offer.RevisionId))
            {
                if (result.PackId == null) result = new("Previous version in " + pack.Name, pack.Id);
                continue;
            }
            var expected = file == null ? offer.Files : [file];
            var found = library.ReadCatalog([pack])[pack.Id].ToDictionary(p => p.RelativePath, StringComparer.OrdinalIgnoreCase);
            var all = true;
            foreach (var f in expected)
            {
                if (!origins.Any(o => o.FileId == f.Id && o.RevisionId == offer.RevisionId && found.TryGetValue(o.RelativePath, out var p) && SameFile(p.FilePath, f.Sha256, f.ByteLength)))
                { all = false; break; }
            }
            if (all) return new("Installed in " + pack.Name, pack.Id);
            result = new("Local files changed or missing in " + pack.Name, pack.Id);
        }
        return result;
    }

    private static bool SameFile(string path, string hash, long? size = null)
    {
        if (!File.Exists(path) || size.HasValue && new FileInfo(path).Length != size || new FileInfo(path).Length > 256 * 1024) return false;
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream)) == hash;
    }

    private static string DiskPath(string value)
    {
        MarketPolicy.ValidatePath(value);
        return value.Replace('/', Path.DirectorySeparatorChar);
    }

    private static string SafePath(string folder, string relative)
    {
        var path = Path.Combine(folder, DiskPath(relative.Replace('\\', '/')));
        for (var dir = new DirectoryInfo(Path.GetDirectoryName(path)!); dir != null; dir = dir.Parent)
            if (dir.Exists && dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new InvalidDataException("Choose a pack outside linked folders.");
        return path;
    }
}
