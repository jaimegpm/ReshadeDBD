using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using ReshadeDBD.Integration;
using ReshadeDBD.Library;
using ReshadeDBD.Storage;
using ReshadeDBD.Windows;
using Forms = System.Windows.Forms;

namespace ReshadeDBD.Preview;

public partial class PreviewWindow : Window
{
    private readonly GameInstallation game;
    private readonly string session;
    private readonly Forms.Panel panel = new() { TabStop = false, BackColor = System.Drawing.Color.Black };
    private readonly DispatcherTimer timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(33) };
    private EffectRenderer? renderer;
    private int index;
    private bool filtered = true, fullscreen;
    private WindowState previous;
    private readonly WindowPreferences preferences;

    public PreviewWindow(GameInstallation game, PresetLibrary library, Pack pack, string preset, string realm, SettingsStore settings)
    {
        this.game = game;
        session = PreviewSessions.Folder(settings.Root, Environment.ProcessId);
        InitializeComponent();
        Surface.Child = panel;
        MapBox.ItemsSource = library.Maps;
        MapBox.SelectedItem = library.Maps.FirstOrDefault(m => m.Name == realm) ?? library.Maps[0];
        var presets = library.Presets(pack);
        PresetBox.ItemsSource = presets;
        PresetBox.SelectedItem = presets.FirstOrDefault(p => p.RelativePath == preset) ?? presets[0];
        preferences = new WindowPreferences(this, settings, true, percent => ToolbarScale.ScaleX = ToolbarScale.ScaleY = percent / 100d);
        Closing += (_, _) => preferences.Save();
        ContentRendered += Start;
        timer.Tick += (_, _) => { try { renderer?.Frame(filtered); } catch (Exception ex) { Fail(ex); } };
        PreviewKeyDown += OnKey;
        panel.MouseDoubleClick += (_, _) => ToggleFullscreen();
        StateChanged += (_, _) => { if (WindowState == WindowState.Minimized) timer.Stop(); else if (renderer != null) timer.Start(); };
        Closed += (_, _) => { timer.Stop(); renderer?.Dispose(); Surface.Dispose(); };
    }

    private void Start(object? sender, EventArgs e)
    {
        if (renderer != null)
            return;
        try
        {
            renderer = new EffectRenderer(panel.Handle, game, session);
            ShowPhoto();
            ChangePreset();
            timer.Start();
        }
        catch (Exception ex) { Fail(ex); }
    }

    private void Fail(Exception ex)
    {
        timer.Stop();
        var directory = Directory.GetParent(session)!;
        directory.Create();
        File.WriteAllText(Path.Combine(directory.FullName, "viewer-error.txt"), ex.ToString());
        MessageBox.Show(this, ex.Message, "The preview stopped", MessageBoxButton.OK, MessageBoxImage.Warning);
        Close();
    }

    private void StageSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var width = Math.Min(e.NewSize.Width, e.NewSize.Height * 16 / 9);
        Surface.Width = Math.Max(1, width);
        Surface.Height = Math.Max(1, width * 9 / 16);
    }

    private void ShowPhoto()
    {
        if (MapBox.SelectedItem is not Realm map)
            return;
        index = (index % map.Images.Length + map.Images.Length) % map.Images.Length;
        renderer?.SetPhoto(map.Images[index]);
        Count.Text = $"{index + 1} / {map.Images.Length}";
    }

    private void ChangePreset()
    {
        if (PresetBox.SelectedItem is not Preset preset)
            return;
        renderer?.SetPreset(preset);
        Title = $"{preset.Name} | Map preview | ReshadeDBD";
    }

    private void MapChanged(object sender, EventArgs e)
    {
        index = 0;
        ShowPhoto();
    }
    private void PresetChanged(object sender, EventArgs e)
    {
        try
        {
            ChangePreset();
        }
        catch (Exception ex) { Fail(ex); }
    }
    private void PreviousPhoto(object sender, RoutedEventArgs e)
    {
        index--;
        ShowPhoto();
    }
    private void NextPhoto(object sender, RoutedEventArgs e)
    {
        index++;
        ShowPhoto();
    }
    private void Compare(object sender, RoutedEventArgs e)
    {
        filtered = !filtered;
        CompareButton.Content = filtered ? "Show original" : "Show preset";
        Controls.Ui.SetIcon(CompareButton, (System.Windows.Media.Geometry)FindResource(filtered ? "IconEyeOff" : "IconEye"));
    }
    private void Fullscreen(object sender, RoutedEventArgs e) => ToggleFullscreen();
    private void ToggleFullscreen()
    {
        if (!fullscreen)
            preferences.Save();
        preferences.SuspendPlacement = true;
        fullscreen = !fullscreen;
        if (fullscreen)
        {
            previous = WindowState;
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
        }
        else
        {
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
            WindowState = previous;
        }
        Toolbar.Visibility = fullscreen ? Visibility.Collapsed : Visibility.Visible;
        if (!fullscreen)
            Dispatcher.BeginInvoke(() => preferences.SuspendPlacement = false);
    }
    private void OnKey(object sender, KeyEventArgs e)
    {
        if (MapBox.IsDropDownOpen || PresetBox.IsDropDownOpen)
            return;
        switch (e.Key)
        {
            case Key.F11:
                ToggleFullscreen();
                break;
            case Key.Escape:
                if (fullscreen)
                    ToggleFullscreen();
                else
                    Close();
                break;
            case Key.Left:
                index--;
                ShowPhoto();
                break;
            case Key.Right:
                index++;
                ShowPhoto();
                break;
            case Key.PageDown:
                PresetBox.SelectedIndex = (PresetBox.SelectedIndex + 1) % PresetBox.Items.Count;
                break;
            case Key.PageUp:
                PresetBox.SelectedIndex = (PresetBox.SelectedIndex - 1 + PresetBox.Items.Count) % PresetBox.Items.Count;
                break;
            case Key.Space:
                Compare(this, e);
                break;
            default:
                return;
        }
        e.Handled = true;
    }
}
