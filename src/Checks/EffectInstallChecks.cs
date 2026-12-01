using System.IO.Compression;
using System.Net;
using System.Text;
using ReshadeDBD.Integration;
using ReshadeDBD.Integration.Effects;

internal static class EffectInstallChecks
{
    private const string Catalog = """
        [base]
        Required=1
        PackageName=Standard
        InstallPath=.\reshade-shaders\Shaders
        TextureInstallPath=.\reshade-shaders\Textures
        DownloadUrl=https://packages.test/base.zip
        EffectFiles=Optional.fx
        [pack]
        PackageName=Colors
        InstallPath=.\reshade-shaders\Shaders\Colors
        TextureInstallPath=.\reshade-shaders\Textures\Colors
        DownloadUrl=https://packages.test/colors.zip
        EffectFiles=Warm.fx,Spare.fx,Denied.fx,Shared.fx,Stale.fx
        DenyEffectFiles=Denied.fx
        [other]
        PackageName=Other
        InstallPath=.\Shaders
        TextureInstallPath=.\Textures
        DownloadUrl=https://packages.test/other.zip
        EffectFiles=Shared.fx
        """;

    private sealed class Packages : HttpMessageHandler
    {
        internal readonly List<string> Requests = [];
        internal string? ExtraEntry;
        internal Action? BeforeColors;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var name = Path.GetFileName(request.RequestUri!.AbsolutePath);
            Requests.Add(name);
            if (name == "EffectPackages.ini") return Reply(new StringContent(Catalog));
            if (name == "base.zip") return Reply(Zip(["base/Shaders/Core.fxh", "base/Shaders/Optional.fx", "base/Textures/Shared.png"]));
            if (name != "colors.zip") throw new HttpRequestException("Unexpected package.");
            BeforeColors?.Invoke();
            token.ThrowIfCancellationRequested();
            List<string> files = ["colors/Shaders/Warm.fx", "colors/Shaders/Spare.fx", "colors/Shaders/Denied.fx",
                "colors/Shaders/Nested/Color.fxh", "colors/Textures/Nested/Color.png", "colors/Shaders/ignore.dll"];
            if (ExtraEntry != null) files.Add(ExtraEntry);
            return Reply(Zip(files));
        }

        private static Task<HttpResponseMessage> Reply(HttpContent content) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        private static ByteArrayContent Zip(IEnumerable<string> names)
        {
            using var memory = new MemoryStream();
            using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, true))
                foreach (var name in names)
                {
                    using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                    writer.Write(name);
                }
            return new(memory.ToArray());
        }
    }

    private static GameInstallation Fixture(string root)
    {
        Directory.CreateDirectory(root);
        var game = new GameInstallation("Steam", root, Path.Combine(root, "IsolatedEffectTest.exe"), Path.Combine(root, "dxgi.dll"), "6.6.2");
        File.WriteAllText(game.Config, "[GENERAL]\nEffectSearchPaths=.\\Existing,\nTextureSearchPaths=.\\Images\nStartupPresetPath=Normal.ini\nPresetPath=Current.ini\nPerformanceMode=1\n", new UTF8Encoding(false));
        return game;
    }

    internal static async Task Run(string root, Action<bool, string> check)
    {
        var game = Fixture(Path.Combine(root, "Game"));
        var data = Directory.CreateDirectory(Path.Combine(root, "App data, local")).FullName;
        var transport = new Packages();
        using var client = new HttpClient(transport);
        var installer = new EffectInstaller(client);
        Task<EffectInstallResult> Run(params string[] names) => installer.InstallAsync(game, data, names, null, CancellationToken.None);
        var original = File.ReadAllText(game.Config);
        var unknown = await Run("Retired.fx", "Denied.fx", "Shared.fx");
        check(unknown.Installed == 0 && unknown.Unlisted.SequenceEqual(["Denied.fx", "Retired.fx"]) &&
            unknown.Ambiguous.SequenceEqual(["Shared.fx"]) && transport.Requests.SequenceEqual(["EffectPackages.ini"]) && File.ReadAllText(game.Config) == original,
            "unlisted, denied and ambiguous effects do not trigger downloads or changes to ReShade");

        var managed = Path.Combine(data, "Installed effects");
        var nested = Directory.CreateDirectory(Path.Combine(managed, "Shaders", "Colors", "Nested")).FullName;
        var existing = Path.Combine(nested, "Color.fxh");
        File.WriteAllText(existing, "local edit");
        var result = await Run("Warm.fx", "WARM.fx", "Retired.fx", "Stale.fx");
        var config = File.ReadAllText(game.Config);
        check(result.Installed == 1 && result.Unlisted.SequenceEqual(["Retired.fx"]) && result.Unavailable.SequenceEqual(["Stale.fx"]) &&
            transport.Requests.TakeLast(3).SequenceEqual(["EffectPackages.ini", "base.zip", "colors.zip"]),
            "one catalog lookup and one download per required package repair a mixed selection");
        check(new ReShadeInstallation(game).InstalledEffects().SetEquals(["Warm.fx"]) && File.Exists(Path.Combine(managed, "Shaders", "Core.fxh")) &&
            File.Exists(Path.Combine(managed, "Textures", "Colors", "Nested", "Color.png")) && File.ReadAllText(existing) == "local edit" &&
            !Directory.GetFiles(managed, "*.dll", SearchOption.AllDirectories).Any(), "the installed library exposes selected sources, headers and textures and preserves local files");
        check(config.Contains("App data,, local") && config.Contains(@"EffectSearchPaths=.\Existing,") && config.Contains("StartupPresetPath=Normal.ini") &&
            config.Contains("PresetPath=Current.ini") && config.Contains("PerformanceMode=1") && !Directory.GetFiles(game.Root, "*.fx", SearchOption.AllDirectories).Any(),
            "connecting the user library preserves current, startup and custom search paths without writing game binaries or shaders");
        check(new ReShadeInstallation(game).SearchPaths(true).SequenceEqual([Path.Combine(game.BaseFolder, "Existing"), Path.Combine(managed, "Shaders", "**")]),
            "a trailing search separator and commas in the user folder leave both search roots usable");
        var count = transport.Requests.Count;
        await Run("Warm.fx");
        check(transport.Requests.Count == count && config == File.ReadAllText(game.Config), "repeat installation performs no download or configuration write");

        var other = Fixture(Path.Combine(root, "Other game"));
        var reused = await installer.InstallAsync(other, data, ["Warm.fx"], null, CancellationToken.None);
        check(reused.Installed == 1 && transport.Requests.Count == count && new ReShadeInstallation(other).InstalledEffects().Contains("Warm.fx"),
            "another game installation can connect the same local effect library offline");

        var clean = Fixture(Path.Combine(root, "Clean game"));
        var cleanData = Directory.CreateDirectory(Path.Combine(root, "Clean user")).FullName;
        Task<EffectInstallResult> Clean(CancellationToken token) => installer.InstallAsync(clean, cleanData, ["Warm.fx"], null, token);
        var initial = File.ReadAllText(clean.Config);
        transport.ExtraEntry = "colors/Shaders/../../outside.fxh";
        try { await Clean(CancellationToken.None); throw new Exception("Invalid archive was accepted."); }
        catch (InvalidDataException) { }
        check(!Directory.EnumerateFileSystemEntries(cleanData).Any() && File.ReadAllText(clean.Config) == initial, "unsafe archive paths leave no published files or configuration changes");
        transport.ExtraEntry = null;
        using var stop = new CancellationTokenSource();
        transport.BeforeColors = stop.Cancel;
        try { await Clean(stop.Token); throw new Exception("Canceled download completed."); }
        catch (OperationCanceledException) { }
        check(!Directory.EnumerateFileSystemEntries(cleanData).Any(), "canceling a download removes staging and preserves existing effects");
        transport.BeforeColors = () => throw new HttpRequestException("Offline");
        try { await Clean(CancellationToken.None); throw new Exception("Failed archive was accepted."); }
        catch (HttpRequestException) { }
        check(!Directory.EnumerateFileSystemEntries(cleanData).Any() && File.ReadAllText(clean.Config) == initial, "network failure leaves a repeatable installation");
        transport.BeforeColors = null;
        File.WriteAllText(Path.Combine(cleanData, "Backups"), "existing file");
        try { await Clean(CancellationToken.None); throw new Exception("Configuration unexpectedly succeeded."); }
        catch (IOException) { }
        check(!Directory.GetFiles(cleanData, "*.fx*", SearchOption.AllDirectories).Any() && File.ReadAllText(clean.Config) == initial,
            "a configuration failure rolls back only the files added by the installation");
    }
}
