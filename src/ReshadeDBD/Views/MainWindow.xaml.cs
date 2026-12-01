using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using ReshadeDBD.Integration;
using ReshadeDBD.Library;
using ReshadeDBD.Storage;
using ReshadeDBD.Windows;

namespace ReshadeDBD.Views;

public partial class MainWindow : Window
{
    public SettingsStore Settings { get; }
    public PresetLibrary Library { get; }
    public GameInstallation? Game { get; private set; }
    public ReShadeInstallation? Integration { get; private set; }
    public string UpdateStatus { get; private set; }="Checking for updates...";
    public int EffectCount=>effects.Count;
    public string ConnectionText { get; private set; }="Looking for Dead by Daylight...";
    private HashSet<string> effects=new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,string[]> required=new(StringComparer.OrdinalIgnoreCase);
    private readonly TrayIcon tray;
    private readonly DispatcherTimer placementTimer=new() { Interval=TimeSpan.FromMilliseconds(300) };
    private Process? viewer;
    private bool exiting,ready;
    private int detection;

    public MainWindow(SettingsStore settings,PresetLibrary library)
    {
        Settings=settings; Library=library;
        InitializeComponent();
        LibraryPage.Connect(this);
        ApplyZoom();
        SourceInitialized+=(_,_)=>WindowPlacement.Restore(this,Settings.Current.Window);
        placementTimer.Tick+=(_,_)=>SavePlacement();
        LocationChanged+=(_,_)=>QueuePlacement(); SizeChanged+=(_,_)=>QueuePlacement();
        StateChanged+=(_,_)=>QueuePlacement(); Deactivated+=(_,_)=>SavePlacement();
        Guide.Finished+=()=>settings.Change(s=>s with { GuideSeen=true });
        tray=new TrayIcon(ShowLibraryWindow,()=>{ShowLibraryWindow();OpenSettings();},Exit);
        Application.Current.SessionEnding+=(_,_)=>{exiting=true;SavePlacement();};
        Loaded+=async (_,_)=>{ready=true;SavePlacement();await CheckGameAsync(); if(!Settings.Current.GuideSeen && IsVisible) ShowGuide(); await CheckUpdates();};
        PreviewMouseWheel+=(_,e)=>{if(Keyboard.Modifiers.HasFlag(ModifierKeys.Control)){Zoom(e.Delta>0 ? 10 : -10);e.Handled=true;}};
        PreviewKeyDown+=OnKey;
    }

    private async Task CheckUpdates()
    {
        try { UpdateStatus=await ReleaseUpdates.CheckAsync(Settings.Root); }
        catch(Exception){ UpdateStatus="The update channel is currently unavailable."; }
        SettingsPage.Refresh();
    }

    public async Task CheckGameAsync(string? manual=null)
    {
        var request=++detection;
        try
        {
            var saved=Settings.Current.GameFolder;
            var result=await Task.Run(()=>
            {
                var game=manual==null ? GameLocator.Discover(saved) : GameInstallation.FromFolder(manual);
                var runtime=game?.Configured==true ? new ReShadeInstallation(game) : null;
                return (game,runtime,installed:runtime?.InstalledEffects() ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            });
            if(request!=detection) return;
            if(manual!=null && result.game==null) {Report("Choose the Dead by Daylight folder containing DeadByDaylight and its Binaries folder.");return;}
            Game=result.game; Integration=result.runtime; effects=result.installed;
            if(Game!=null) Settings.Change(s=>s with { GameFolder=Game.Root });
            ConnectionText=Game==null ? "Game not found. Choose an installation." : Game.Configured ? $"{Game.Store}   /   ReShade {Game.Version}" : $"{Game.Store}   /   ReShade setup required";
        }
        catch(Exception ex){if(request!=detection)return;ConnectionText=ex.Message; }
        LibraryPage.RefreshStatus();SettingsPage.Refresh();
    }
    public string[] MissingEffects(Preset preset)
    {
        if(!required.TryGetValue(preset.FilePath,out var names)) required[preset.FilePath]=names=ReShadeInstallation.RequiredEffects(preset.FilePath);
        return names.Where(n=>!effects.Contains(n)).ToArray();
    }
    public void Apply(Preset preset)
    {
        if(Integration==null) return;
        if(MessageBox.Show(this,$"Use {preset.Name} the next time Dead by Daylight starts? Your current ReShade configuration will be backed up.","Change startup preset",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes) return;
        Guard(()=>{ Integration.ApplyForNextLaunch(preset,Library.Active,Settings.Root); Integration=new ReShadeInstallation(Game!); ConnectionText=$"Startup preset: {preset.Name}"; LibraryPage.RefreshStatus();SettingsPage.Refresh(); });
    }

    public async void OpenPreview(Preset preset,Realm realm)
    {
        if(Game?.Configured!=true)return;
        try
        {
            if(viewer is { HasExited:false } existing){existing.CloseMainWindow();await existing.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));}
            var start=new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute=false };
            foreach(var arg in new[] { "--preview",Library.Active.Id,preset.RelativePath,realm.Name,Game.Root }) start.ArgumentList.Add(arg);
            var process=Process.Start(start) ?? throw new IOException("Windows could not start the preview.");
            viewer=process;
            await process.WaitForExitAsync();
            var folder=Path.Combine(Settings.Root,"Preview","session-"+process.Id);
            if(Directory.Exists(folder))
            {
                var log=Path.Combine(folder,"ReShade.log");
                if(File.Exists(log))File.Copy(log,Path.Combine(Settings.Root,"Preview","last-session.log"),true);
                Directory.Delete(folder,true);
            }
            if(viewer==process)viewer=null;
            process.Dispose();
        }
        catch(Exception ex){if(!exiting)Report(ex.Message);}
    }
    public void OpenSettings(int section=0){if(Guide.IsVisible)Guide.End(); LibraryPage.Visibility=Visibility.Collapsed; SettingsPage.Visibility=Visibility.Visible;SettingsPage.Open(this,section);}
    public void OpenLibrary(){SettingsPage.Visibility=Visibility.Collapsed; LibraryPage.Visibility=Visibility.Visible;}
    public void ShowLibraryWindow(){Show(); if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal; Activate();OpenLibrary();}
    public void ShowGuide(){OpenLibrary(); Guide.Start(LibraryPage.TourTargets);}
    public void Guard(Action action){try{action();}catch(Exception ex){Report(ex.Message);}}
    public void Report(string message)=>MessageBox.Show(this,message,"ReshadeDBD",MessageBoxButton.OK,MessageBoxImage.Information);
    public void Zoom(int delta){Settings.Change(s=>s with { Zoom=delta==0 ? 100 : Math.Clamp(s.Zoom+delta,75,175) });ApplyZoom();SettingsPage.Refresh();}
    private void ApplyZoom(){UiScale.ScaleX=UiScale.ScaleY=Settings.Current.Zoom/100d;FitWorkspace();}
    private void ViewportChanged(object sender,SizeChangedEventArgs e)=>FitWorkspace();
    private void FitWorkspace()
    {
        if(Viewport.ActualWidth<=0 || Workspace==null)return;
        Workspace.Width=Math.Max(Workspace.MinWidth,Math.Floor(Viewport.ActualWidth/UiScale.ScaleX));
        Workspace.Height=Math.Max(Workspace.MinHeight,Math.Floor(Viewport.ActualHeight/UiScale.ScaleY));
    }
    private void OnKey(object sender,KeyEventArgs e)
    {
        if(Guide.IsVisible && e.Key==Key.Escape){Guide.End();e.Handled=true;return;}
        if(!Keyboard.Modifiers.HasFlag(ModifierKeys.Control))return;
        switch(e.Key)
        {
            case Key.OemPlus: case Key.Add: Zoom(10);break;
            case Key.OemMinus: case Key.Subtract: Zoom(-10);break;
            case Key.D0: case Key.NumPad0: Zoom(0);break;
            default:return;
        }
        e.Handled=true;
    }
    private void QueuePlacement(){if(!ready||!IsVisible)return;placementTimer.Stop();placementTimer.Start();}
    private void SavePlacement(){placementTimer.Stop();if(!ready||!IsVisible)return;Settings.Change(s=>s with { Window=WindowPlacement.Capture(this,s.Window) });}
    protected override void OnClosing(CancelEventArgs e)
    {
        SavePlacement();
        if(viewer is {HasExited:false})viewer.CloseMainWindow();
        if(!exiting){e.Cancel=true;Hide();}
        base.OnClosing(e);
    }
    internal void Exit(){exiting=true;Close();Application.Current.Shutdown();}
    protected override void OnClosed(EventArgs e){placementTimer.Stop();tray.Dispose();base.OnClosed(e);}
}
