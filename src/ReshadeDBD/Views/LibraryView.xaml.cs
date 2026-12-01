using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using ReshadeDBD.Library;
using ReshadeDBD.Integration;
using ReshadeDBD.Storage;

namespace ReshadeDBD.Views;

public partial class LibraryView : UserControl
{
    public static readonly DependencyProperty AuditProperty = DependencyProperty.Register(nameof(Audit), typeof(EffectAudit), typeof(LibraryView));
    public EffectAudit? Audit { get => (EffectAudit?)GetValue(AuditProperty); private set => SetValue(AuditProperty, value); }

    private MainWindow shell = null!;
    private PresetLibrary library = null!;
    private bool syncing;
    private int photo;
    public Preset? Selected => PresetList.SelectedItem as Preset;
    public Realm? SceneMap => RealmBox.SelectedItem as Realm;
    public FrameworkElement[] TourTargets => [PackList, ImportButton, PreviewButton, SettingsButton];

    public LibraryView()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) ShowPhoto();
            else Scene.Fill = null;
        };
    }

    public void Connect(MainWindow window)
    {
        shell = window;
        library = window.Library;
        RealmBox.ItemsSource = library.Maps;
        RefreshPacks();
        var menu = new ContextMenu();
        var rename = new MenuItem { Header = "Rename pack" };
        rename.Click += RenameClick;
        menu.Items.Add(rename);
        PackList.ContextMenu = menu;
        PackList.PreviewMouseRightButtonDown += (_, args) =>
        {
            if (ItemsControl.ContainerFromElement(PackList, args.OriginalSource as DependencyObject) is ListBoxItem item)
                item.IsSelected = true;
        };
    }

    public void Reload() => RefreshPacks();

    public void CatalogChanged()
    {
        Audit = shell.Audit;
        PackCount.Text = $"{library.Presets(library.Active).Length} presets";
        RefreshPresets();
    }

    private void PackEffects(object sender, RoutedEventArgs e) => shell.ReviewEffects(true);
    private void PresetEffects(object sender, RoutedEventArgs e) => shell.ReviewEffects(false);

    private async void AddPresets(object sender, RoutedEventArgs e)
    {
        var pack = library.Active;
        var dialog = new OpenFileDialog { Title = "Add presets to " + pack.Name, Filter = "ReShade presets|*.ini", Multiselect = true };
        if (dialog.ShowDialog(shell) != true) return;
        try
        {
            await library.AddFilesAsync(pack, dialog.FileNames);
            await shell.CheckGameAsync();
        }
        catch (Exception ex) { shell.Report(ex.Message); }
    }

    private void SelectorClick(object sender, RoutedEventArgs e) => shell.OpenSelector();

    private void RefreshPacks()
    {
        syncing = true;
        PackList.ItemsSource = library.Packs;
        PackList.SelectedItem = library.Active;
        syncing = false;
        LoadPack();
    }

    private void LoadPack()
    {
        var pack = library.Active;
        PackTitle.Text = pack.Name;
        PackCount.Text = $"{library.Presets(pack).Length} presets";
        syncing = true;
        Search.Clear();
        syncing = false;
        RefreshPresets();
    }

    private void RefreshPresets()
    {
        var pack = library.Active;
        var list = PresetLibrary.Search(library.Presets(pack), Search.Text).ToArray();
        syncing = true;
        PresetList.ItemsSource = list;
        PresetList.SelectedItem = list.FirstOrDefault(p => p.RelativePath == pack.Selection) ?? list.FirstOrDefault();
        syncing = false;
        NoMatches.Visibility = list.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Detail.Visibility = list.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        ShowSelection();
    }

    private void PackChanged(object sender, SelectionChangedEventArgs e)
    {
        if (syncing || PackList.SelectedItem is not Pack pack || library == null)
            return;
        library.Activate(pack.Id);
        LoadPack();
    }
    private void SearchChanged(object sender, TextChangedEventArgs e)
    {
        if (!syncing && library != null)
            RefreshPresets();
    }
    private void PresetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!syncing && library != null)
            ShowSelection();
    }

    private void ShowSelection()
    {
        if (Selected is not { } preset)
            return;
        var prior = library.Active.Selection;
        library.Select(preset);
        PresetTitle.Text = preset.Name;
        FileLabel.Text = $"Preset file  /  {preset.RelativePath}";
        FileLabel.ToolTip = preset.FilePath;
        var saved = library.Maps.FirstOrDefault(m => m.Name == shell.Settings.Current.Realm);
        RealmBox.SelectedItem = prior == preset.RelativePath ? saved ?? preset.Map ?? library.Maps[0] : preset.Map ?? saved ?? library.Maps[0];
        RefreshStatus();
    }

    public void RefreshStatus()
    {
        Status.Text = shell.ConnectionText;
        InstallationButton.Content = shell.Game?.State switch
        {
            null => "Locate game", ReShadeState.Outdated => "Update ReShade",
            ReShadeState.Missing or ReShadeState.MissingConfiguration or ReShadeState.UnknownVersion => "Set up ReShade", _ => "Installation"
        };
        var ready = shell.Game?.Configured == true;
        PreviewButton.IsEnabled = LiveButton.IsEnabled = ready && Selected != null;
        var packMissing = shell.Audit.ForPack(library.Active.Id).Missing.Length > 0;
        PackEffectsButton.Content = packMissing && ready ? "Install missing pack effects" : "Check pack effects";
        const string installHelp = "Installs available files from the ReShade catalog and connects their folder to ReShade.";
        PackEffectsButton.ToolTip = packMissing && ready ? installHelp : "View the effects used by this pack.";
        var startup = shell.Integration?.StartupPath;
        var target = Selected == null ? null : Path.Combine(shell.Settings.Root, "Game presets", library.Active.Id, Selected.RelativePath);
        var pinned = startup != null && string.Equals(startup, target, StringComparison.OrdinalIgnoreCase);
        StartupButton.Content = pinned ? "Used at game launch" : "Use at game launch";
        StartupButton.IsEnabled = !pinned && ready && Selected != null;
        if (Selected is not { } p)
            return;
        var report = shell.Audit.For(p);
        EffectsLabel.Text = report.Summary + (report.Missing.Length == 0 ? "" : " You can still apply this preset.") +
            (report.Unqualified.Length == 0 ? "" : " Some techniques need runtime verification.");
        var canInstall = report.Missing.Length > 0 && ready;
        PresetEffectsButton.Visibility = canInstall || report.Unqualified.Length > 0 || report.Unreadable.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        PresetEffectsButton.Content = canInstall ? "Install missing effects" : "View effect details";
        PresetEffectsButton.ToolTip = canInstall ? installHelp : report.Summary;
    }

    private void RealmChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SceneMap is not { } realm || shell == null)
            return;
        photo = 0;
        ShowPhoto();
        shell.Settings.Change(s => s with { Realm = realm.Name });
    }

    private void ShowPhoto()
    {
        if (!IsVisible || SceneMap is not { } map)
            return;
        photo = (photo + map.Images.Length) % map.Images.Length;
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.DecodePixelWidth = 1000;
        bitmap.UriSource = new Uri(map.Images[photo]);
        bitmap.EndInit();
        bitmap.Freeze();
        Scene.Fill = new ImageBrush(bitmap) { Stretch = Stretch.UniformToFill };
        PhotoCount.Text = $"{photo + 1} / {map.Images.Length}";
    }
    private void SceneSized(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged && e.NewSize.Width > 0)
            Scene.Height = Math.Clamp(e.NewSize.Width * 9 / 16, 120, 420);
    }
    private void PreviousPhoto(object sender, RoutedEventArgs e)
    {
        photo--;
        ShowPhoto();
    }
    private void NextPhoto(object sender, RoutedEventArgs e)
    {
        photo++;
        ShowPhoto();
    }
    private void PreviewClick(object sender, RoutedEventArgs e)
    {
        if (Selected != null && SceneMap != null)
            shell.OpenPreview(Selected, SceneMap);
    }
    private async void ApplyClick(object sender, RoutedEventArgs e)
    {
        if (Selected == null) return;
        try { await shell.SwitchPresetAsync(Selected, 0, System.Windows.Input.ModifierKeys.None); }
        catch (Exception ex) { shell.SetSelectorStatus(ex.Message, !shell.IsVisible); }
    }
    private void StartupClick(object sender, RoutedEventArgs e)
    {
        if (Selected != null) shell.SetStartupDefault(Selected);
    }
    private void SettingsClick(object sender, RoutedEventArgs e) => shell.OpenSettings();
    private void GameClick(object sender, RoutedEventArgs e) => shell.OpenSettings(1);
    private void RenameClick(object sender, RoutedEventArgs e)
    {
        var name = InputDialog.Ask(shell, "Rename pack", "Pack name", library.Active.Name);
        if (name == null)
            return;
        shell.Guard(() => { library.Rename(library.Active.Id, name); RefreshPacks(); });
    }

    private async void ImportClick(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog { Title = "Import a preset folder", Multiselect = false };
        if (picker.ShowDialog(shell) != true)
            return;
        ImportButton.IsEnabled = false;
        try
        {
            var pack = await library.ImportAsync(picker.FolderName);
            RefreshPacks();
            await shell.CheckGameAsync();
            Status.Text = $"Imported {library.Presets(pack).Length} presets into {pack.Name}.";
        }
        catch (Exception ex) { shell.Report(ex.Message); }
        finally { ImportButton.IsEnabled = true; }
    }
}
