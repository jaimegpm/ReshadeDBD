using System.Security.Cryptography;
using System.Text.Json;
using ReshadeDBD.Market.Contracts;

namespace ReshadeDBD.Market.Publisher;

internal static class CatalogSigning
{
    public const string Filename = "catalog.json";
    public const string KeyName = "ReshadeDBD.Market.Catalog.1";

    public static string PrepareKey(int generation)
    {
        string name = "ReshadeDBD.Market.Catalog."+generation;
        var provider = CngProvider.MicrosoftSoftwareKeyStorageProvider;
        using var key = CngKey.Exists(name,provider) ? CngKey.Open(name,provider) :
            CngKey.Create(CngAlgorithm.ECDsaP256,name,new CngKeyCreationParameters
                { Provider = provider, KeyUsage = CngKeyUsages.Signing, ExportPolicy = CngExportPolicies.None });
        using var signer = new ECDsaCng(key);
        return Convert.ToBase64String(signer.ExportSubjectPublicKeyInfo());
    }

    public static void Write(string directory, MarketCatalog catalog)
    {
        MarketTrust.Validate(catalog);
        using var cng = CngKey.Open(KeyName, CngProvider.MicrosoftSoftwareKeyStorageProvider);
        using var owner = new ECDsaCng(cng);
        if (Convert.ToBase64String(owner.ExportSubjectPublicKeyInfo()) != MarketTrust.PublicKey)
            throw new InvalidDataException("This Windows account does not hold the current Market signing key.");
        var payload = JsonSerializer.SerializeToUtf8Bytes(catalog, MarketJson.Options);
        var signature = owner.SignData(payload, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        var signed = new CatalogEnvelope(1, MarketTrust.KeyId, Convert.ToBase64String(payload), Convert.ToBase64String(signature));
        var envelope = JsonSerializer.SerializeToUtf8Bytes(signed, MarketJson.Options);
        MarketTrust.Verify(envelope);
        var path = Path.Combine(directory, Filename);
        File.WriteAllBytes(path + ".new", envelope);
        File.Move(path + ".new", path, true);
    }

    public static MarketCatalog Read(string directory) => MarketTrust.Verify(File.ReadAllBytes(Path.Combine(directory, Filename)));
}
