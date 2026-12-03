using System.Text.Json;
using System.Text.RegularExpressions;
using ReshadeDBD.Market.Contracts;

namespace ReshadeDBD.Market.Publisher;

internal sealed record ReviewedDescriptor(int SchemaVersion, string PackId, DraftDescriptor Submission);
internal sealed record Review(int Number, string Head, string Digest, ReviewedDescriptor Data, Dictionary<int, byte[]> Files);

internal static class PrivateReview
{
    internal const int OwnerId = 168587540, RepositoryId = 1481553702;
    internal const string Api = "repos/jaimegpm/ReshadeDBD-Market-Review";
    private static async Task<JsonElement> Pull(int number) => await Processes.Gh(Api + "/pulls/" + number);
    private static string Text(this JsonElement json, string key) => json.GetProperty(key).GetString()!;
    private static bool RepoIsInbox(JsonElement repo) => repo.GetProperty("id").GetInt64() == RepositoryId && repo.GetProperty("private").GetBoolean();

    public static async Task<string> Head(int number)
    {
        var pr = await Pull(number);
        var head = pr.GetProperty("head");
        var target = pr.GetProperty("base");
        string branch = head.Text("ref");
        if (!RepoIsInbox(head.GetProperty("repo")) || !RepoIsInbox(target.GetProperty("repo")) || target.Text("ref") != "main" ||
            !branch.StartsWith("submissions/", StringComparison.Ordinal) || !MarketTrust.IsId(branch[12..]))
            throw new InvalidDataException("This pull request does not belong to the Market review queue.");
        return head.Text("sha");
    }

    private static async Task<byte[]> Blob(string sha, int maximum)
    {
        if (!Regex.IsMatch(sha, "^[0-9a-f]{40}$")) throw new InvalidDataException("Invalid Git object.");
        var b = await Processes.Gh(Api + "/git/blobs/" + sha);
        if (b.Text("encoding") != "base64" || b.GetProperty("size").GetInt32() > maximum)
            throw new InvalidDataException("A review file exceeds its limit.");
        var bytes = Convert.FromBase64String(b.Text("content"));
        if (bytes.Length > maximum) throw new InvalidDataException("A review file exceeds its limit.");
        return bytes;
    }

    public static async Task<Review> Load(int number)
    {
        var user = await Processes.Gh("user");
        if (user.GetProperty("id").GetInt64() != OwnerId) throw new UnauthorizedAccessException("Sign in to GitHub as the Market owner.");
        string head = await Head(number);
        var tree = await Processes.Gh(Api + "/git/trees/" + head + "?recursive=1");
        if (tree.GetProperty("truncated").GetBoolean()) throw new InvalidDataException("The private review tree is too large.");
        var blobs = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var e in tree.GetProperty("tree").EnumerateArray())
        {
            string path = e.Text("path");
            if (e.Text("type") == "tree" && (path == "files" || path.StartsWith("files/", StringComparison.Ordinal))) continue;
            if (e.Text("mode") != "100644" || e.Text("type") != "blob" ||
                (path != "README.md" && path != "review.json" && !path.StartsWith("files/", StringComparison.Ordinal)))
                throw new InvalidDataException("The private review contains an unexpected object.");
            blobs.Add(path,e.Text("sha"));
        }
        var document = await Blob(blobs["review.json"], 262144);
        var review = JsonSerializer.Deserialize<ReviewedDescriptor>(document,MarketJson.Options);
        if (review is not { SchemaVersion: 1, Submission: not null } || !MarketTrust.IsId(review.PackId))
            throw new InvalidDataException("The review descriptor is invalid.");
        MarketPolicy.ValidateDraft(review.Submission);
        var files = new Dictionary<int, byte[]>();
        foreach (var f in review.Submission.Files)
        {
            string path = "files/" + f.RelativePath;
            if (!blobs.Remove(path,out var sha)) throw new InvalidDataException("Missing reviewed file: " + f.RelativePath);
            var bytes = await Blob(sha, (int)f.ByteLength);
            if (bytes.Length != f.ByteLength || MarketPolicy.Digest(bytes) != f.Sha256) throw new InvalidDataException("The review checksum changed for " + f.RelativePath);
            MarketPolicy.ValidateFile(f.RelativePath,bytes);
            files.Add(f.Ordinal,bytes);
        }
        if (blobs.Keys.Any(k => k.StartsWith("files/", StringComparison.Ordinal))) throw new InvalidDataException("The review includes an undeclared file.");
        return new(number,head,MarketPolicy.Digest(document),review,files);
    }

    public static async Task<bool> Approved(Review review)
    {
        if (await Head(review.Number) != review.Head) throw new InvalidOperationException("The proposal changed. Review the current revision.");
        string state = "";
        for (int page = 1; page <= 4; page++)
        {
            var batch = await Processes.Gh(Api + "/pulls/" + review.Number + "/reviews?per_page=100&page=" + page);
            foreach (var r in batch.EnumerateArray())
            {
                if (r.GetProperty("user").GetProperty("id").GetInt64() != OwnerId || r.Text("commit_id") != review.Head) continue;
                string decision = r.Text("state");
                if (decision is "APPROVED" or "CHANGES_REQUESTED" or "DISMISSED") state = decision;
            }
            if (batch.GetArrayLength() < 100) return state == "APPROVED";
        }
        throw new InvalidOperationException("Review history requires owner attention.");
    }

    public static async Task Approve(Review review)
    {
        if (await Approved(review)) return;
        await Processes.Gh(Api + "/pulls/" + review.Number + "/reviews", new { commit_id = review.Head, @event = "APPROVE", body = "Approved for the ReshadeDBD Market." });
        if (!await Approved(review)) throw new InvalidOperationException("GitHub did not confirm the approval for this revision.");
    }

    public static async Task MarkPublished(Review review, CatalogPack pack)
    {
        string marker = $"Market publication: {review.Head} {pack.Id} {pack.RevisionId} {review.Digest}";
        string endpoint = Api + "/issues/" + review.Number + "/comments";
        for (int page = 1; page <= 4; page++)
        {
            var comments = await Processes.Gh(endpoint + "?per_page=100&page=" + page);
            if (comments.EnumerateArray().Any(c => c.GetProperty("user").GetProperty("id").GetInt64() == OwnerId && c.Text("body") == marker))
            {
                await Close(review);
                return;
            }
            if (comments.GetArrayLength() < 100) break;
            if (page == 4) throw new InvalidOperationException("Comment history requires owner attention.");
        }
        if (!await Approved(review)) throw new InvalidOperationException("The approval changed before confirmation.");
        await Processes.Gh(endpoint,new { body = marker });
        await Close(review);
    }

    public static async Task RequestChanges(Review review, string note, bool reject)
    {
        if (!MarketPolicy.IsLabel(note,320)) throw new InvalidDataException("Use one shareable sentence of up to 320 characters.");
        if (await Head(review.Number) != review.Head) throw new InvalidOperationException("The private proposal changed.");
        string body = (reject ? "Market decision: reject\n" : "") + "Public note: " + note;
        await Processes.Gh(Api + "/pulls/" + review.Number + "/reviews", new { commit_id = review.Head, @event = "REQUEST_CHANGES", body });
        if (reject) await Close(review);
    }

    private static async Task Close(Review review)
    {
        var pr = await Pull(review.Number);
        if (pr.GetProperty("head").Text("sha") != review.Head) throw new InvalidOperationException("The private proposal changed.");
        if (pr.Text("state") == "open") await Processes.Gh(Api + "/pulls/" + review.Number, new { state = "closed" }, "PATCH");
    }
}
