using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using ReshadeDBD.Library;
using ReshadeDBD.Storage;
using ReshadeDBD.Views;
using ReshadeDBD.Windows;
using Velopack;

internal static class TrayChecks
{
    internal static void Run(bool afterMarket)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            var profile = Directory.CreateTempSubdirectory("ReshadeDBD-tray-");
            try
            {
                VelopackApp.Build().Run();
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/ReshadeDBD;component/Theme/Premium.xaml", UriKind.Relative) });
                var store = new SettingsStore(profile.FullName);
                store.Change(s => s with { GuideSeen = true });
                var library = new PresetLibrary(store, Path.Combine(AppContext.BaseDirectory, "Assets"));
                var shell = new MainWindow(store, library, new ReleaseUpdates(new ReleaseFeed(profile.FullName)));
                var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                shell.AuditUpdated += () => ready.TrySetResult();
                app.Dispatcher.BeginInvoke(async () =>
                {
                    try
                    {
                        shell.StartHidden();
                        await ready.Task.WaitAsync(TimeSpan.FromSeconds(25));
                        if (afterMarket)
                        {
                            shell.ShowLibraryWindow();
                            shell.OpenMarket();
                            await Task.Delay(2500);
                            shell.Modal.ClosePanel();
                            shell.HideToTray();
                        }
                        await Task.Delay(2500);
                        using var process = Process.GetCurrentProcess();
                        var cpu = process.TotalProcessorTime;
                        var timer = Stopwatch.StartNew();
                        await Task.Delay(TimeSpan.FromSeconds(15));
                        process.Refresh();
                        var percent = (process.TotalProcessorTime - cpu).TotalMilliseconds * 100 / timer.Elapsed.TotalMilliseconds / Environment.ProcessorCount;
                        Console.WriteLine($"Tray after Market={afterMarket}, interval={timer.Elapsed.TotalSeconds:F1}s, logical CPUs={Environment.ProcessorCount}, CPU={percent:F4}%, working set={process.WorkingSet64 / 1048576d:F1} MiB");
                        if (shell.IsVisible || percent > .1) throw new Exception("The Release tray sample exceeded its idle CPU target.");
                    }
                    catch (Exception ex) { error = ex; }
                    finally { shell.Exit(); }
                });
                app.Run();
            }
            catch (Exception ex) { error = ex; }
            finally { profile.Delete(true); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null) throw new InvalidOperationException("The tray measurement failed.", error);
    }
}
