using ReshadeDBD.Market.Contracts;
using ReshadeDBD.Market.Publisher;

try
{
    if (args is ["initialize", var location])
    {
        var directory = Directory.CreateDirectory(Path.GetFullPath(location)).FullName;
        if (File.Exists(Path.Combine(directory, CatalogSigning.Filename)))
            throw new IOException("The catalog already exists.");
        CatalogSigning.Write(directory, new MarketCatalog(1, DateTimeOffset.UtcNow, "1", []));
        File.WriteAllText(Path.Combine(directory, ".nojekyll"), "");
        return 0;
    }
    if (args is ["verify", var path])
    {
        var catalog = MarketTrust.Verify(File.ReadAllBytes(path));
        Console.WriteLine($"Verified catalog {catalog.Sequence} with {catalog.Packs.Length} packs.");
        return 0;
    }
    if (args is ["prepare-key", var generation] && int.TryParse(generation,out int n) && n > 0)
    {
        Console.WriteLine("market-p256-"+n+"\n"+CatalogSigning.PrepareKey(n));
        return 0;
    }
    if (args is ["configure-intake", var origin])
    {
        await PublicCatalog.Configure(origin);
        return 0;
    }
    if (args is ["withdraw", var packId])
    {
        if (!Confirm("Withdraw this pack from new installations?")) return 2;
        await PublicCatalog.Withdraw(packId);
        return 0;
    }
    if (args.Length >= 2 && int.TryParse(args[1],out int number) && number > 0 &&
        (args is ["inspect", _] or ["approve-and-publish", _, _, _] or ["request-changes", _, _] or ["reject", _, _]))
    {
        var review = await PrivateReview.Load(number);
        var d = review.Data.Submission;
        Console.WriteLine($"{d.Title} by {d.CreatorName}\nSource: {d.SourceUrl ?? "Original work"}\nPrivate head: {review.Head}\nReviewed digest: {review.Digest}");
        foreach (var f in d.Files)
        {
            var maps = d.ProposedAssignments.Where(a => a.FileOrdinal == f.Ordinal).Select(a => a.MapId);
            Console.WriteLine($"{f.RelativePath} ({f.ByteLength:N0} bytes)  {string.Join(", ",maps)}");
        }
        if (args[0] == "inspect") return 0;
        if (args[0] is "request-changes" or "reject")
        {
            if (!Confirm("Send this public note to the submitter: " + args[2])) return 2;
            await PrivateReview.RequestChanges(review,args[2],args[0] == "reject");
            return 0;
        }
        var previous = (await PublicCatalog.Online()).Packs.SingleOrDefault(p => p.Id == review.Data.PackId);
        if (previous != null && previous.CreatorName != d.CreatorName) throw new InvalidDataException("Existing pack lineage has a different creator.");
        if (previous?.ReviewDigest == review.Digest)
        {
            await PublicCatalog.ConfirmServed(review,previous);
            return 0;
        }
        if (!Confirm(previous == null ? "Approve this exact revision as a new public pack?" : "Approve this revision as an update to " + previous.Title + "?")) return 2;
        await PrivateReview.Approve(review);
        using var job = new Job();
        var pack = await new ReferenceRender(args[2],args[3],job.Folder).Build(review);
        var evidence = Directory.EnumerateFiles(Path.Combine(job.Folder,"render"),"evidence.json",SearchOption.AllDirectories)
            .Select(f => System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(File.ReadAllBytes(f))).ToArray();
        string archive = Directory.CreateDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ReshadeDBD.MarketPublisher","Evidence")).FullName;
        File.WriteAllBytes(Path.Combine(archive,pack.RevisionId+".json"),System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new { review.Head, review.Digest, evidence },MarketJson.Options));
        await PublicCatalog.Publish(review,pack,Path.Combine(job.Folder,"objects"));
        Console.WriteLine("Published and verified " + pack.Id);
        return 0;
    }
    Console.Error.WriteLine("Use inspect <PR>, approve-and-publish <PR> <desktop.exe> <game-folder>, request-changes|reject <PR> <note>, configure-intake <origin>, withdraw <pack-id>, prepare-key <generation>, initialize <directory>, or verify <catalog.json>.");
    return 2;
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

static bool Confirm(string message)
{
    Console.WriteLine(message + " Type yes to continue.");
    return string.Equals(Console.ReadLine()?.Trim(),"yes",StringComparison.Ordinal);
}
