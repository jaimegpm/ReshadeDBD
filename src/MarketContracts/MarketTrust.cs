using System.Security.Cryptography;
using System.Text.Json;

namespace ReshadeDBD.Market.Contracts;

public static class MarketTrust
{
    public const string CatalogOrigin = "https://jaimegpm.github.io/ReshadeDBD-Market/";
    public const string KeyId = "market-p256-1";
    public const string PublicKey = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEttEqwSPG8m8yRsoe5SAfMjLvQsyzyuRTrX1RkbrqLscHsuz2EweQtlhZbDaeWLJZblyM7UrppzPZ85XEWHQS0w==";
    public const int MaxPayload = 4 * 1024 * 1024, MaxEnvelope = 5600000;

    public static MarketCatalog Verify(byte[] envelope) => Verify(envelope, KeyId, PublicKey);

    public static MarketCatalog Verify(byte[] envelope, string keyId, string publicKey)
    {
        MarketPolicy.Require(envelope.Length is > 0 and <= MaxEnvelope, "The Market index exceeds its size limit.");
        try
        {
            var signed = JsonSerializer.Deserialize<CatalogEnvelope>(envelope, MarketJson.Options);
            MarketPolicy.Require(signed is { SchemaVersion: 1, Payload: not null, Signature.Length: 88 } && signed.KeyId == keyId,
                "This Market index needs a supported signing key and schema.");
            var payload = Convert.FromBase64String(signed!.Payload!);
            var signature = Convert.FromBase64String(signed.Signature!);
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey), out _);
            MarketPolicy.Require(payload.Length is > 0 and <= MaxPayload && signature.Length == 64 &&
                ecdsa.VerifyData(payload, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation),
                "The Market index signature is invalid.");
            var catalog = JsonSerializer.Deserialize<MarketCatalog>(payload, MarketJson.Options);
            Validate(catalog);
            return catalog!;
        }
        catch (Exception ex) when (ex is FormatException or JsonException or CryptographicException)
        {
            throw new InvalidDataException("The Market index could not be verified.", ex);
        }
    }

    public static void Validate(MarketCatalog? c)
    {
        MarketPolicy.Require(c is { Sequence: > 0, Packs.Length: <= 4096 } && c.PublishedAt != default &&
            MarketPolicy.IsLabel(c.MapDirectoryVersion) && (c.IntakeOrigin == null || IsOrigin(c.IntakeOrigin)), "The Market index has invalid settings.");
        var ids = new HashSet<string>();
        foreach (var p in c!.Packs)
        {
            MarketPolicy.Require(p != null && IsId(p.Id) && ids.Add(p.Id) && MarketPolicy.IsDigest(p.RevisionId) && MarketPolicy.IsDigest(p.ReviewDigest) &&
                MarketPolicy.IsLabel(p.Title) && MarketPolicy.IsLabel(p.CreatorName) && MarketPolicy.IsSource(p.SourceUrl) &&
                p.Files is {Length: > 0 and <= MarketPolicy.MaxFiles} && p.Assignments is {Length: <= 256}, "A Market pack is invalid.");
            var files = new HashSet<string>();
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var maps = new HashSet<string>();
            long total = 0;
            foreach (var f in p!.Files)
            {
                MarketPolicy.Require(f != null && IsId(f.Id) && files.Add(f.Id) && MarketPolicy.IsDigest(f.Sha256) &&
                    f.ByteLength is > 0 and <= MarketPolicy.MaxFileBytes && f.Effects is {Length: <= 2048} && f.Effects.All(s => MarketPolicy.IsLabel(s, 160)), "A Market preset is invalid.");
                MarketPolicy.ValidatePath(f!.RelativePath);
                MarketPolicy.Require(paths.Add(f.RelativePath.Normalize()), "A Market pack contains duplicate paths.");
                total += f.ByteLength;
                CheckPair(f.Preview);
            }
            MarketPolicy.CheckDirectoryPaths(paths);
            MarketPolicy.Require(total <= MarketPolicy.MaxPackBytes && (p.DefaultFileId == null || files.Contains(p.DefaultFileId)), "A Market pack has an invalid default or size.");
            foreach (var a in p.Assignments)
            {
                MarketPolicy.Require(a != null && MarketPolicy.IsMapId(a.MapId) && maps.Add(a.MapId) && files.Contains(a.FileId), "A Market map assignment is invalid.");
                CheckPair(a!.Preview);
            }
        }
    }

    public static bool IsOrigin(string? s) => MarketPolicy.IsSource(s) && s != null && Uri.TryCreate(s, UriKind.Absolute, out var u) &&
        u.AbsolutePath == "/" && u.Query.Length == 0 && u.Fragment.Length == 0 && s == u.GetLeftPart(UriPartial.Authority);
    public static bool IsId(string? s) => Guid.TryParseExact(s, "D", out var id) && id != Guid.Empty && s == id.ToString("D");

    private static void CheckPair(PreviewPair? p)
    {
        MarketPolicy.Require(p != null && MarketPolicy.IsLabel(p.Scene) && ImageValid(p.Original) && ImageValid(p.Filtered) && ImageValid(p.Thumbnail) &&
            p.Original.Width == p.Filtered.Width && p.Original.Height == p.Filtered.Height, "A Market preview is invalid.");
    }

    private static bool ImageValid(ImageObject? i) => i != null && i.Type is "jpg" or "png" && MarketPolicy.IsDigest(i.Sha256) &&
        i.ByteLength is > 0 and <= MaxPayload && i.Width is > 0 and <= 1920 && i.Height is > 0 and <= 1080;
}
