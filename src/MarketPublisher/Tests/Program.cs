using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ReshadeDBD.Market.Contracts;
using ReshadeDBD.Market.Publisher;

if (args is ["--workspace"])
{
    string folder;
    using (var job = new Job())
    {
        folder = job.Folder;
        var objects = Directory.CreateDirectory(Path.Combine(folder, ".git", "objects", "pack"));
        var index = Path.Combine(objects.FullName, "catalog.idx");
        File.WriteAllText(index, "temporary Git object");
        File.SetAttributes(index, File.GetAttributes(index) | FileAttributes.ReadOnly);
    }
    if (Directory.Exists(folder)) throw new IOException("The temporary catalog checkout survived cleanup.");
    Console.WriteLine("Removed a temporary checkout with a read-only Git object.");
    return;
}

if (args is ["--wire",var vector])
{
    var v = JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(vector));
    var e = JsonSerializer.SerializeToUtf8Bytes(v.GetProperty("envelope"));
    var c = MarketTrust.Verify(e,v.GetProperty("keyId").GetString()!,v.GetProperty("publicKey").GetString()!);
    if (c.Sequence != 3 || c.Packs.Length != 0) throw new InvalidDataException("Invalid signed wire vector.");
    var d = v.GetProperty("draft").Deserialize<DraftDescriptor>(MarketJson.Options)!;
    MarketPolicy.ValidateDraft(d);
    string[] Strings(string name) => v.GetProperty(name).EnumerateArray().Select(s => s.GetString()!).ToArray();
    if (Strings("validSources").Any(s => !MarketPolicy.IsSource(s)) || Strings("rejectedSources").Any(MarketPolicy.IsSource))
        throw new InvalidDataException("Source policies differ between providers.");
    foreach (var s in Strings("accepted")) MarketPolicy.ValidateFile("preset.ini",Encoding.UTF8.GetBytes(s));
    foreach (var s in Strings("rejected"))
    {
        try { MarketPolicy.ValidateFile("preset.ini",Encoding.UTF8.GetBytes(s)); throw new Exception("Invalid vector accepted."); }
        catch (InvalidDataException) { }
    }
    if (v.GetProperty("changesRequested").Deserialize<SubmissionStatus>(MarketJson.Options)?.State != "changesRequested")
        throw new InvalidDataException("Invalid submission status vector.");
    Console.WriteLine("Shared signature, manifest, status, INI and source vectors passed.");
    return;
}
if (args.Length != 3) throw new ArgumentException("Supply desktop.exe, the configured game folder and an empty fixture directory.");
string app = Path.GetFullPath(args[0]), output = Directory.CreateDirectory(Path.GetFullPath(args[2])).FullName;
if (Directory.EnumerateFileSystemEntries(output).Any()) throw new IOException("The fixture output must be empty.");
var fixtures = new ReferenceRender(app,args[1],output);
string assets = Path.Combine(Path.GetDirectoryName(app)!,"Assets","Packs","KL");
foreach (string f in Directory.GetFiles(assets,"*.ini",SearchOption.AllDirectories)) MarketPolicy.ValidateFile(Path.GetFileName(f),File.ReadAllBytes(f));
var neutral = Encoding.UTF8.GetBytes("Techniques=\n");
var filter = File.ReadAllBytes(Path.Combine(assets,"AutoHeaven.ini"));
async Task<CatalogPack> Make(string id, string title, string creator, byte[][] data, ProposedAssignment[] assignments)
{
    var files = new Dictionary<int,byte[]>();
    var manifest = data.Select((b,i) =>
    {
        files.Add(i,b);
        return new DraftFile(i,"Scenes/"+(i == 0 ? "Autohaven" : "Neutral")+".ini",b.Length,MarketPolicy.Digest(b));
    }).ToArray();
    var d = new DraftDescriptor(1,title,creator,"self",null,true,manifest,assignments,0);
    MarketPolicy.ValidateDraft(d);
    var descriptor = new ReviewedDescriptor(1,id,d);
    var hash = MarketPolicy.Digest(JsonSerializer.SerializeToUtf8Bytes(descriptor,MarketJson.Options));
    return await fixtures.Build(new Review(17,"a".PadRight(40,'a'),hash,descriptor,files));
}
var first = await Make("00000000-0000-4000-8000-000000000001","Reference pack","First creator",[filter,neutral],
    [new("autohavenwreckers",0),new("azarovsrestingplace",0)]);
var second = await Make("00000000-0000-4000-8000-000000000002","Neutral pack","Second creator",[neutral],[new("autohavenwreckers",0)]);
var catalog = new MarketCatalog(7,DateTimeOffset.UtcNow,"1",[first,second]);
var payload = JsonSerializer.SerializeToUtf8Bytes(catalog,MarketJson.Options);
using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
const string keyId = "local-market-test";
string publicKey = Convert.ToBase64String(signer.ExportSubjectPublicKeyInfo());
var signature = signer.SignData(payload,HashAlgorithmName.SHA256,DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
byte[] Envelope(byte[] sig) => JsonSerializer.SerializeToUtf8Bytes(new CatalogEnvelope(1,keyId,Convert.ToBase64String(payload),Convert.ToBase64String(sig)),MarketJson.Options);
var valid = Envelope(signature);
if (MarketTrust.Verify(valid,keyId,publicKey).Packs.Length != 2) throw new InvalidDataException("The signed fixture failed verification.");
signature[0] ^= 128;
var invalid = Envelope(signature);
try { MarketTrust.Verify(invalid,keyId,publicKey); throw new Exception("Invalid signature accepted."); }
catch (InvalidDataException) { }
try { MarketTrust.Verify(valid); throw new Exception("A test signer was accepted for production."); }
catch (InvalidDataException) { }
File.WriteAllBytes(Path.Combine(output,"catalog.json"),valid);
File.WriteAllBytes(Path.Combine(output,"invalid-signature.json"),invalid);
File.WriteAllText(Path.Combine(output,"public-key.txt"),publicKey);
Console.WriteLine($"Verified {catalog.Packs.Length} fixture packs and {Directory.GetFiles(Path.Combine(output,"objects")).Length} immutable objects.");
