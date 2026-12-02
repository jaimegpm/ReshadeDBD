using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ReshadeDBD.Library;
using ReshadeDBD.Selector;
using ReshadeDBD.Storage;
using ReshadeDBD.Views;

internal static class DetectionViewChecks
{
    internal static void Run(string? screenshot = null)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var temp = Directory.CreateTempSubdirectory("ReshadeDBD-view-");
            try
            {
                Velopack.VelopackApp.Build().Run();
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/ReshadeDBD;component/Theme/Premium.xaml", UriKind.Relative) });
                var store = new SettingsStore(temp.FullName);
                var shell = new MainWindow(store, new PresetLibrary(store, Path.Combine(AppContext.BaseDirectory, "Assets")));
                var page = new SettingsView();
                page.Open(shell, 3);
                var view = page.DetectionSettings;
                view.ShowOptions(shell);
                void Require(bool ok, string error) { if (!ok) throw new InvalidOperationException(error); }
                Require(!view.Options.IsEnabled && !view.KeyRow.IsEnabled && !view.TestButton.IsEnabled, "A new installation must leave detection off.");
                view.EnabledSwitch.IsChecked = true;
                Require(view.Options.IsEnabled && !view.KeyRow.IsEnabled, "The recorder must follow the hold setting.");
                view.HoldSwitch.IsChecked = true;
                Require(view.KeyRow.IsEnabled, "Hold mode must expose the recorder.");
                var mouse = new SelectorShortcut(5, ModifierKeys.Control | ModifierKeys.Shift);
                shell.ChangeShortcut(ShortcutKind.Detection, mouse);
                shell.ChangeShortcut(ShortcutKind.Selector, mouse);
                Require(shell.ShortcutStatus(ShortcutKind.Selector) != null && store.Current.Selector.Shortcut != mouse, "Duplicate shortcuts must be rejected.");
                var oem = new SelectorShortcut(0xC0, ModifierKeys.Control | ModifierKeys.Shift);
                shell.ChangeShortcut(ShortcutKind.Selector, oem);
                Require(new SettingsStore(temp.FullName).Current.Selector.Shortcut == oem, "Regional keys and modifiers must persist.");
                view.ShowOptions(shell);
                if (screenshot != null)
                {
                    var surface = new System.Windows.Controls.Border { Child = page, Background = (Brush)app.FindResource("Ground") };
                    System.Windows.Documents.TextElement.SetForeground(surface, (Brush)app.FindResource("Ink"));
                    surface.Measure(new Size(1080, 682));
                    surface.Arrange(new Rect(0, 0, 1080, 682));
                    surface.UpdateLayout();
                    var bitmap = new RenderTargetBitmap(1080, 682, 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(surface);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var file = File.Create(screenshot);
                    encoder.Save(file);
                }
                view.EnabledSwitch.IsChecked = false;
                var restored = new SettingsStore(temp.FullName).Current.Detection;
                Require(!restored.Enabled && restored.HoldOnly && restored.Shortcut == mouse && !view.Options.IsEnabled, "Disabling must retain the user's shortcut and stop its controls.");
                shell.Exit();
                Console.WriteLine("PASS  detection settings, recorder conflicts, disabled states and instant persistence");
            }
            catch (Exception ex) { failure = ex; }
            finally { Directory.Delete(temp.FullName, true); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) throw new InvalidOperationException("The detection settings check failed.", failure);
    }
}
