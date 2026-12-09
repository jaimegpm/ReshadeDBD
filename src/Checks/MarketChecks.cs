using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ReshadeDBD.Library;
using ReshadeDBD.Market;
using ReshadeDBD.Market.Contracts;
using ReshadeDBD.Selector;
using ReshadeDBD.Storage;

internal static class MarketChecks
{
    internal static async Task Run(string root, Action<bool, string> check)
    {
        var settings = new SettingsStore(Path.Combine(root, "Market profile"));
        var library = new PresetLibrary(settings, Path.Combine(AppContext.BaseDirectory, "Assets"));
        var directory = new MarketSearch(MapDirectory.Open(library.Maps, []));
        var origin = new Uri("https://market.example.org/");
        var all = SubmissionFolder.Read(library.Folder(library.Active), CancellationToken.None);
        check(all.Files.Length == 22 && all.Suggest(directory).Length > 10, "all bundled KL presets pass Market intake without losing their real effect settings");

        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var bytes = Encoding.UTF8.GetBytes("Techniques=\n");
        var hash = MarketPolicy.Digest(bytes);
        var picture = new ImageObject("jpg", hash, bytes.Length, 64, 36);
        var pair = new PreviewPair("Autohaven Wreckers", picture, picture, picture);
        var file = new CatalogFile(Guid.NewGuid().ToString(), "nested/Ormond.ini", bytes.Length, hash, [], pair);
        var offer = new CatalogPack(Guid.NewGuid().ToString(), hash, "KL", "Creator", null, file.Id, [file],
            [new("autohavenwreckers", file.Id, pair)], hash);
        var catalog = new MarketCatalog(5, DateTimeOffset.UtcNow, "1", [offer], "https://review.example.org");
        byte[] Sign(MarketCatalog tree)
        {
            var payload = JsonSerializer.SerializeToUtf8Bytes(tree, MarketJson.Options);
            var signature = key.SignData(payload, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
            return JsonSerializer.SerializeToUtf8Bytes(new CatalogEnvelope(1, "qa", Convert.ToBase64String(payload), Convert.ToBase64String(signature)), MarketJson.Options);
        }
        var remote = Sign(catalog);
        var status = HttpStatusCode.OK;
        bool conditional = false;
        using var read = new HttpClient(new Handler((request, _) =>
        {
            conditional = request.Headers.IfNoneMatch.Count != 0;
            var response = new HttpResponseMessage(request.RequestUri!.AbsolutePath.EndsWith(".ini") ? HttpStatusCode.OK : status)
            {
                Content = new ByteArrayContent(request.RequestUri.AbsolutePath.EndsWith(".ini") ? bytes : remote)
            };
            response.Headers.ETag = new EntityTagHeaderValue("\"catalog\"");
            return Task.FromResult(response);
        }));
        var feed = new MarketFeed(Path.Combine(root, "Cache"), read, origin, data => MarketTrust.Verify(data, "qa", Convert.ToBase64String(key.ExportSubjectPublicKeyInfo())));
        var snapshot = await feed.RefreshAsync(default);
        status = HttpStatusCode.NotModified;
        check((await feed.RefreshAsync(default)).Notice == null && conditional, "the Market checks its signature and revalidates the cached catalog with its ETag");
        status = HttpStatusCode.OK;
        remote = Sign(catalog with { Sequence = 4 });
        check((await feed.RefreshAsync(default)).Catalog.Sequence == 5 && (await feed.RefreshAsync(default)).Notice != null, "an older signed catalog cannot replace a newer catalog");
        remote = Sign(catalog with { Packs = [] });
        check((await feed.RefreshAsync(default)).Notice != null, "a different index at the same sequence cannot replace the verified cache");
        remote = [1, 2, 3];
        check((await feed.RefreshAsync(default)).Catalog.Packs.Length == 1, "an unreadable remote index leaves the verified catalog usable");
        status = HttpStatusCode.ServiceUnavailable;
        check((await feed.RefreshAsync(default)).Notice!.Contains("offline"), "an offline Market can browse previously verified data");
        var child = directory.FindMaps("Azarov").First();
        check(directory.Matches(snapshot.Catalog, child).Single().Inherited == "Autohaven Wreckers" && directory.Matches(catalog, directory.FindMaps("Ormond")[0]).Length == 0 &&
            directory.Packs(catalog, "créator").Length == 1, "map search prefers reviewed mappings and realm inheritance and never advertises a default as a map preset");

        var installer = new MarketInstaller(settings, library, directory);
        var active = library.Active.Id;
        var target = new InstallDestination(null, offer.Title, null, false, null);
        var first = await installer.InstallAsync(offer, null, target, feed.PresetAsync, default);
        var second = await installer.InstallAsync(offer, null, target, feed.PresetAsync, default);
        check(first.Name == "KL (1)" && second.Name == "KL (2)" && library.Active.Id == active &&
              first.MapAssignments["Autohaven Wreckers"] == Path.Combine("nested", "Ormond.ini"), "whole-pack installs allocate the first free name and preserve active pack, nested files, and reviewed mappings");
        check(installer.Locate(offer).Label.StartsWith("Installed"), "download history verifies the actual installed files");
        File.WriteAllText(library.Presets(first).Single().FilePath, "Techniques=\n; local edit");
        File.Delete(library.Presets(second).Single().FilePath);
        check(installer.Locate(offer).Label.StartsWith("Local files"), "an edited or deleted copy is distinguished from an intact installation");

        var before = library.Presets(library.Active).Length;
        var otherBytes = Encoding.UTF8.GetBytes("Techniques=\n; approved test preset");
        var collision = library.Presets(library.Active).First(p => p.Map?.Name == "Ormond").RelativePath;
        var renamed = Path.GetFileNameWithoutExtension(collision) + " (1).ini";
        var changed = file with { RelativePath = collision, Sha256 = MarketPolicy.Digest(otherBytes), ByteLength = otherBytes.Length };
        var incoming = offer with { Files = [changed] };
        var added = await installer.InstallAsync(incoming, changed, new(active, null, "Ormond", true, null), (_, _) => Task.FromResult(otherBytes), default);
        check(added.MapAssignments["Ormond"] == renamed && library.Presets(added).Length == before + 1 &&
            library.Presets(added).Single(p => p.RelativePath == renamed).FilePath.StartsWith(library.ManagedRoot), "a single preset in bundled KL uses its per-user overlay and preserves a conflicting filename");
        await installer.InstallAsync(incoming, changed, new(active, null, "Autohaven Wreckers", false, null), (_, _) => Task.FromResult(otherBytes), default);
        check(library.Presets(library.Active).Length == before + 1 && !library.Active.MapAssignments.ContainsKey("Autohaven Wreckers"), "adding identical bytes reuses the file and keeps the selected assignment");
        var oldCount = library.Packs.Count;
        try { await installer.InstallAsync(offer, null, target, (_, _) => Task.FromResult(otherBytes), default); throw new Exception("Invalid download accepted."); }
        catch (InvalidDataException) { }
        check(library.Packs.Count == oldCount && new SettingsStore(settings.Root).Current.Packs.Single(p => p.Id == active).MarketFiles.Length == 1,
            "a rejected download leaves the library untouched and successful provenance survives restart");

        var partial = Path.Combine(settings.Root, "Market", "Transactions", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(partial);
        var overlay = Path.Combine(library.ManagedRoot, active);
        var interrupted = Path.Combine(overlay, "Interrupted.ini");
        var edited = Path.Combine(overlay, "Edited.ini");
        File.WriteAllBytes(interrupted, bytes);
        File.WriteAllBytes(edited, otherBytes);
        var journal = new { PackId = active, Files = new[]
        {
            new { RelativePath = "Interrupted.ini", Sha256 = hash, Ordinal = 0 },
            new { RelativePath = "Edited.ini", Sha256 = hash, Ordinal = 1 }
        } };
        File.WriteAllBytes(Path.Combine(partial, "journal.json"), JsonSerializer.SerializeToUtf8Bytes(journal));
        using (File.Open(interrupted, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            check(!MarketInstaller.Recover(settings, library) && Directory.Exists(partial) &&
                !library.Presets(library.Active).Any(p => p.FilePath == interrupted), "a locked uncommitted preset stays out of the library and its rollback remains pending");
            var independent = await installer.InstallAsync(offer, null, target, feed.PresetAsync, default);
            check(library.Presets(independent).Length == 1 && Directory.Exists(partial), "another pack can finish installing while the interrupted file is locked");
        }
        check(MarketInstaller.Recover(settings, library), "the next recovery completes when the external reader releases the preset");
        check(!File.Exists(interrupted) && File.Exists(edited) && !Directory.Exists(partial), "restart recovery rolls back incomplete files and keeps changes made after an interruption");

        var folder = Directory.CreateDirectory(Path.Combine(root, "One preset for review")).FullName;
        File.WriteAllBytes(Path.Combine(folder, "Autohaven.ini"), bytes);
        File.WriteAllText(Path.Combine(folder, "private.txt"), "Do not upload");
        var scan = SubmissionFolder.Read(folder, default);
        var draft = new DraftDescriptor(1, "Custom look", "Creator", "self", null, true, scan.Files.Select(f => f.Descriptor).ToArray(), scan.Suggest(directory));
        var store = new SubmissionStore(Path.Combine(settings.Root, "Receipts"));
        var receipt = store.Create(draft, scan, catalog.IntakeOrigin);
        check(scan.Excluded == 1 && store.List().Single().Secret == receipt.Secret &&
              !Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(settings.Root, "Receipts", receipt.Id, "receipt.dat"))).Contains(receipt.Secret),
              "a single-file pack has a recoverable encrypted receipt before contacting intake");
        var uploads = 0;
        var sealedAlready = false;
        using var transport = new HttpClient(new Handler(async (request, token) =>
        {
            if (request.Headers.Authorization?.Parameter != receipt.Secret || request.RequestUri!.Query.Length != 0) throw new Exception("Unsafe credential transport.");
            var route = request.RequestUri.AbsolutePath;
            if (route.EndsWith("/files/0"))
            {
                if (!(await request.Content!.ReadAsByteArrayAsync(token)).SequenceEqual(bytes)) throw new Exception("Wrong submitted bytes.");
                uploads++;
            }
            if (route.EndsWith("/submit") && !sealedAlready)
            {
                sealedAlready = true;
                throw new HttpRequestException("Dropped response");
            }
            var value = new SubmissionStatus(receipt.Id, sealedAlready ? "pending" : "draft", DateTimeOffset.UtcNow, uploads == 0 ? [] : [0]);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(value, options: MarketJson.Options) };
        }));
        var intake = new SubmissionClient(transport, store);
        try { await intake.SendAsync(receipt, catalog.IntakeOrigin, new Progress<string>(), default); throw new Exception("Expected interrupted response."); }
        catch (HttpRequestException) { }
        var sent = await intake.SendAsync(store.List().Single(), catalog.IntakeOrigin, new Progress<string>(), default);
        check(sent.Status.State == "pending" && uploads == 1 && !File.Exists(store.FilePath(receipt.Id, 0)), "a lost finalization response resumes one submission and clears accepted staged files");
        check((await intake.TrackAsync(sent.Code, catalog.IntakeOrigin, default)).Id == sent.Id && store.List().Length == 1,
            "restoring a tracking code verifies its status and keeps a single receipt");
    }

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => send(request, token);
    }
}
