using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ReshadeDBD.Integration;
using ReshadeDBD.Library;
using ReshadeDBD.Market.Contracts;
using ReshadeDBD.Selector;

namespace ReshadeDBD.Preview;

internal static partial class MarketRender
{
    internal static int Run(string[] args)
    {
        try
        {
            if (args[0] == "--market-maps")
            {
                var maps = MapDirectory.Open(MapCatalog.Open(Program.Assets), []).Select(m => new
                {
                    id = MapCatalog.Normalize(m.Name), scene = m.Album!.Name, photo = m.Album.Images[0]
                });
                File.WriteAllBytes(args[1], JsonSerializer.SerializeToUtf8Bytes(maps));
            }
            else Render(Path.GetFullPath(args[1]), args[2]);
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
    }

    private static void Render(string job, string gameFolder)
    {
        var game = GameInstallation.FromFolder(gameFolder);
        if (game?.Configured != true) throw new InvalidDataException("A configured ReShade installation is required to publish previews.");
        var preset = Path.Combine(job, "preset.ini");
        MarketPolicy.ValidateFile("preset.ini", File.ReadAllBytes(preset));
        var wanted = EffectRequirements.Read(preset);
        var installation = new ReShadeInstallation(game);
        if (wanted.Unqualified.Length != 0) throw new InvalidDataException("Review this preset and qualify its enabled techniques before publishing.");
        var missing = wanted.Files.Except(installation.InstalledEffects(), StringComparer.OrdinalIgnoreCase).ToArray();
        if (missing.Length != 0) throw new InvalidDataException("Install the required effects before rendering: " + string.Join(", ", missing));
        var session = Path.Combine(job, "render-" + Guid.NewGuid().ToString("N"));
        using var panel = new System.Windows.Forms.Panel { Width = EffectRenderer.Width, Height = EffectRenderer.Height };
        using var renderer = new EffectRenderer(panel.Handle, game, session);
        renderer.SetPhoto(Path.Combine(job, "source.jpg"));
        using var original = renderer.Capture(false);
        string[] compiled = [];
        if (wanted.Files.Count > 0)
        {
            renderer.SetPreset(new("preset.ini", preset, null));
            compiled = WaitForEffects(renderer, session, wanted.Files);
        }
        using var filtered = renderer.Capture(wanted.Files.Count > 0);
        var log = ReadLog(session);
        if (log.Contains("| ERROR |", StringComparison.Ordinal)) throw new InvalidDataException("ReShade reported a rendering error. Review the render log.");
        using var thumb = new Bitmap(filtered, 480, 270);
        original.Save(Path.Combine(job, "original.jpg"), ImageFormat.Jpeg);
        filtered.Save(Path.Combine(job, "filtered.jpg"), ImageFormat.Jpeg);
        thumb.Save(Path.Combine(job, "thumb.jpg"), ImageFormat.Jpeg);
        using var effects = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var path in compiled.Order(StringComparer.OrdinalIgnoreCase))
        {
            effects.AppendData(Encoding.UTF8.GetBytes(Path.GetFileName(path).ToUpperInvariant() + "\0"));
            using var stream = File.OpenRead(path);
            effects.AppendData(SHA256.HashData(stream));
        }
        using var runtime = File.OpenRead(game.Runtime!);
        File.WriteAllBytes(Path.Combine(job, "render.json"), JsonSerializer.SerializeToUtf8Bytes(new
        {
            runtimeSha256 = Convert.ToHexStringLower(SHA256.HashData(runtime)), effectsSha256 = Convert.ToHexStringLower(effects.GetHashAndReset())
        }));
    }

    private static string[] WaitForEffects(EffectRenderer renderer, string session, HashSet<string> required)
    {
        var elapsed = Stopwatch.StartNew();
        TimeSpan? ready = null;
        while (elapsed.Elapsed < TimeSpan.FromSeconds(75))
        {
            renderer.Frame(true);
            System.Windows.Forms.Application.DoEvents();
            var log = ReadLog(session);
            if (log.Contains("| ERROR |", StringComparison.Ordinal)) throw new InvalidDataException("ReShade could not compile or render this preset.");
            var paths = Compiled().Matches(log).Select(m => m.Groups[1].Value).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (required.IsSubsetOf(paths.Select(Path.GetFileName)!))
            {
                ready ??= elapsed.Elapsed;
                if (elapsed.Elapsed - ready > TimeSpan.FromSeconds(6)) return paths;
            }
            Thread.Sleep(45);
        }
        throw new TimeoutException("ReShade did not finish compiling the required effects.");
    }

    private static string ReadLog(string directory)
    {
        var path = Path.Combine(directory, "ReShade.log");
        if (!File.Exists(path)) return "";
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    [GeneratedRegex(@"Successfully compiled '(.+?\.fx)'", RegexOptions.IgnoreCase)]
    private static partial Regex Compiled();
}
