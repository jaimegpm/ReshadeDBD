using System.Text.Json;
using System.Text.Json.Serialization;

namespace ReshadeDBD.Market.Contracts;

public sealed record DraftDescriptor(int SchemaVersion, string Title, string CreatorName, string Relationship, string? SourceUrl,
    bool RedistributionConfirmed, DraftFile[] Files, ProposedAssignment[] ProposedAssignments, int? DefaultFileOrdinal = null, string? SubmitterAlias = null);
public sealed record DraftFile(int Ordinal, string RelativePath, long ByteLength, string Sha256);
public sealed record ProposedAssignment(string MapId, int FileOrdinal);
public sealed record SubmissionStatus(string SubmissionId, string State, DateTimeOffset UpdatedAt, int[]? ReceivedOrdinals = null,
    DateTimeOffset? ExpiresAt = null, string? ReviewerMessage = null, string? PublicPackId = null, string? PublicRevisionId = null);
public sealed record CatalogEnvelope(int SchemaVersion, string KeyId, string Payload, string Signature);
public sealed record MarketCatalog(long Sequence, DateTimeOffset PublishedAt, string MapDirectoryVersion, CatalogPack[] Packs, string? IntakeOrigin = null);
public sealed record CatalogPack(string Id, string RevisionId, string Title, string CreatorName, string? SourceUrl, string? DefaultFileId,
    CatalogFile[] Files, CatalogAssignment[] Assignments, string ReviewDigest);
public sealed record CatalogFile(string Id, string RelativePath, long ByteLength, string Sha256, string[] Effects, PreviewPair Preview);
public sealed record CatalogAssignment(string MapId, string FileId, PreviewPair Preview);
public sealed record PreviewPair(string Scene, ImageObject Original, ImageObject Filtered, ImageObject Thumbnail);
public sealed record ImageObject(string Type, string Sha256, int ByteLength, int Width, int Height);

public static class MarketJson
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNameCaseInsensitive = false,
        NumberHandling = JsonNumberHandling.Strict,
        MaxDepth = 16
    };
}
