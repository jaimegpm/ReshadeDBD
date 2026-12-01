using System.Net.Http;

namespace ReshadeDBD.Integration.Effects;

public sealed record EffectInstallResult(int Installed, string[] Unlisted, string[] Ambiguous, string[] Unavailable);

public sealed class EffectInstaller(HttpClient client)
{
    internal static readonly EffectInstaller Official = new(new HttpClient());
    private readonly SemaphoreSlim installation = new(1, 1);

    public async Task<EffectInstallResult> InstallAsync(GameInstallation game, string data, IEnumerable<string> requested,
        IProgress<string>? progress, CancellationToken token)
    {
        await installation.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (!game.Configured) throw new InvalidOperationException(ReShadeCompatibility.Describe(game.State));
            var runtime = new ReShadeInstallation(game);
            var missing = requested.ToHashSet(StringComparer.OrdinalIgnoreCase);
            missing.ExceptWith(runtime.InstalledEffects());
            if (missing.Count == 0) return new(0, [], [], []);

            var library = new InstalledEffectLibrary(data);
            var connection = library.Changes(game);
            var stored = connection.Count == 0 ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) : library.FindStored(missing);
            var needed = missing.Except(stored, StringComparer.OrdinalIgnoreCase).ToArray();
            EffectPlan plan = new([], [], []);
            if (needed.Length > 0)
            {
                progress?.Report("Checking the ReShade catalog...");
                var catalog = new EffectCatalog(await client.GetStringAsync(EffectCatalog.Address, token).ConfigureAwait(false));
                plan = catalog.Resolve(needed);
            }
            if (stored.Count == 0 && plan.Downloads.Count == 0) return new(0, plan.Unlisted, plan.Ambiguous, []);
            if (connection.Count != 0) InstalledEffectLibrary.EnsureCanConnect(game);

            var work = Directory.CreateDirectory(Path.Combine(data, "effect-install-" + Guid.NewGuid().ToString("N")));
            try
            {
                var stage = Path.Combine(work.FullName, "files");
                var zip = Path.Combine(work.FullName, "package.zip");
                foreach (var (package, selected) in plan.Downloads.OrderByDescending(pair => pair.Key.Required))
                {
                    progress?.Report("Downloading " + package.Name + "...");
                    await DownloadAsync(package.Download, zip, token).ConfigureAwait(false);
                    EffectArchive.Stage(zip, package, selected, stage, token);
                }
                token.ThrowIfCancellationRequested();
                var expected = plan.Downloads.Values.SelectMany(names => names).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var staged = Directory.Exists(stage) ? Directory.GetFiles(stage, "*", SearchOption.AllDirectories) : [];
                if (stored.Count > 0 || staged.Any(path => expected.Contains(Path.GetFileName(path))))
                {
                    progress?.Report("Installing effect files...");
                    library.Publish(game, stage, staged, token);
                }
                var present = new ReShadeInstallation(game).InstalledEffects();
                expected.UnionWith(stored);
                return new(missing.Count(present.Contains), plan.Unlisted.Where(n => !present.Contains(n)).ToArray(), plan.Ambiguous.Where(n => !present.Contains(n)).ToArray(),
                    expected.Where(name => !present.Contains(name)).Order(StringComparer.OrdinalIgnoreCase).ToArray());
            }
            finally { work.Delete(true); }
        }
        finally { installation.Release(); }
    }

    private async Task DownloadAsync(Uri address, string file, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        using var response = await client.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        const long limit = 1024L * 1024 * 1024;
        if (response.Content.Headers.ContentLength > limit) throw new InvalidDataException("The effect download exceeds the package size limit.");
        using var output = File.Create(file);
        using var input = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        var buffer = new byte[81920];
        int read;
        while ((read = await input.ReadAsync(buffer, timeout.Token).ConfigureAwait(false)) != 0)
        {
            if (output.Length + read > limit) throw new InvalidDataException("The effect download exceeds the package size limit.");
            await output.WriteAsync(buffer.AsMemory(0, read), timeout.Token).ConfigureAwait(false);
        }
    }
}
