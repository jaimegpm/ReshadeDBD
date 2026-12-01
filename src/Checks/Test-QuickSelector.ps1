[CmdletBinding()]
param(
    [string]$Query = 'auto',
    [string]$Expected = 'Autohaven Wreckers',
    [switch]$ApplyToRunningGame,
    [switch]$ClickResult,
    [ValidateSet('Above','Below')][string]$Direction,
    [ValidateRange(1, 1000)][int]$ModifierLeadMs = 45,
    [ValidateRange(0, 10000)][int]$TypingDelayMs = 0
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class SelectorTestInput {
    [StructLayout(LayoutKind.Explicit, Size=40)] public struct Input {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public ushort Key;
        [FieldOffset(12)] public uint KeyFlags;
        [FieldOffset(20)] public uint MouseFlags;
    }
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr FindWindow(IntPtr kind, string title);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);
    [DllImport("user32.dll")] public static extern bool SetPhysicalCursorPos(int x, int y);
    [StructLayout(LayoutKind.Sequential)] public struct Point { public int X, Y; }
    [DllImport("user32.dll")] public static extern bool GetPhysicalCursorPos(out Point point);
    [DllImport("user32.dll")] static extern uint SendInput(uint count, Input[] input, int size);
    public static void Key(ushort key, bool up) {
        var input = new Input { Type=1, Key=key, KeyFlags=up ? 2u : 0u };
        if (SendInput(1,new[]{input},40)!=1) throw new InvalidOperationException("Keyboard input was unavailable.");
    }
    public static void Middle(bool up) {
        var input = new Input { MouseFlags=up ? 0x40u : 0x20u };
        if (SendInput(1,new[]{input},40)!=1) throw new InvalidOperationException("Mouse input was unavailable.");
    }
    public static void Click(int x, int y) {
        Point previous;
        if (!GetPhysicalCursorPos(out previous) || !SetPhysicalCursorPos(x,y)) throw new InvalidOperationException("The selected row is unavailable.");
        try {
            var input = new[]{new Input { MouseFlags=2 }, new Input { MouseFlags=4 }};
            if (SendInput(2,input,40)!=2) throw new InvalidOperationException("Mouse input was unavailable.");
        } finally { SetPhysicalCursorPos(previous.X,previous.Y); }
    }
}
"@
function Find-Control($Window, $Name) {
    $condition = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty, $Name)
    $Window.FindFirst([Windows.Automation.TreeScope]::Descendants, $condition)
}
function Test-Focus($Handle) {
    if ([SelectorTestInput]::GetForegroundWindow() -ne $Handle) { throw 'The selector does not own foreground input.' }
}
function Read-Preset($Config, $Key) {
    $line = Get-Content -LiteralPath $Config | Where-Object { $_ -like "$Key=*" } | Select-Object -First 1
    if ($line) { return $line.Substring($Key.Length + 1).Replace(',,',',') }
}
$processId = 0
$initial = [SelectorTestInput]::GetForegroundWindow()
[void][SelectorTestInput]::GetWindowThreadProcessId($initial, [ref]$processId)
$process = Get-Process -Id $processId
if ($ApplyToRunningGame -and $process.ProcessName -notlike 'DeadByDaylight*-Shipping') { throw 'Focus the running game before starting the live check.' }
if (!$ApplyToRunningGame -and $process.ProcessName -ne 'ReshadeDBD') { throw 'Focus the library before starting the selector check.' }
if ($ClickResult -and !$ApplyToRunningGame) { throw 'A result click applies a preset and requires the live check.' }
if ($ApplyToRunningGame) {
    $data = Join-Path $env:LOCALAPPDATA 'ReshadeDBD\Data'
    $game = (Get-Content -LiteralPath (Join-Path $data 'settings.json') -Raw | ConvertFrom-Json).GameFolder
    $config = Join-Path $game ('DeadByDaylight\Binaries\' + ($process.ProcessName -split '-')[1] + '\ReShade.ini')
    $startup = Read-Preset $config 'StartupPresetPath'
    $a = Join-Path $data 'Live presets\A.ini'
    $next = if ((Read-Preset $config 'PresetPath') -eq $a) { Join-Path $data 'Live presets\B.ini' } else { $a }
}
$timer = [Diagnostics.Stopwatch]::StartNew()
[SelectorTestInput]::Key(17, $false)
try {
    Start-Sleep -Milliseconds $ModifierLeadMs
    $timer.Restart()
    [SelectorTestInput]::Middle($false)
    Start-Sleep -Milliseconds 25
    [SelectorTestInput]::Middle($true)
}
finally { [SelectorTestInput]::Key(17, $true) }
do {
    $handle = [SelectorTestInput]::FindWindow([IntPtr]::Zero, 'Quick selector')
    if ($handle -ne [IntPtr]::Zero -and [SelectorTestInput]::GetForegroundWindow() -eq $handle) { break }
    Start-Sleep -Milliseconds 15
} while ($timer.ElapsedMilliseconds -lt 2500)
Test-Focus $handle
$focusTime = $timer.ElapsedMilliseconds
$window = [Windows.Automation.AutomationElement]::FromHandle($handle)
$queryBox = Find-Control $window 'Query'
if (!$queryBox.Current.HasKeyboardFocus) { throw 'The query field did not receive keyboard focus.' }
$before = $queryBox.Current.BoundingRectangle.Top
$queryBox.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($Query)
$deadline = (Get-Date).AddSeconds(3)
do {
    $list = Find-Control $window 'Results'
    $selection = if ($list) { $list.GetCurrentPattern([Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection() }
    if ($selection) { break }
    Start-Sleep -Milliseconds 20
} while ((Get-Date) -lt $deadline)
if (!$selection) { throw 'No search result was selected.' }
$labels = $selection.FindAll([Windows.Automation.TreeScope]::Descendants, [Windows.Automation.PropertyCondition]::new(
    [Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::Text)) | ForEach-Object {$_.Current.Name}
if ($labels -notcontains $Expected) { throw "Unexpected first result: $labels" }
if ([Math]::Abs($before - $queryBox.Current.BoundingRectangle.Top) -gt 1) { throw 'Typing moved the search field.' }
$row = $selection.Current.BoundingRectangle
if ($Direction -eq 'Above' -and $row.Bottom -gt $before) { throw 'Expected the best match above the field.' }
if ($Direction -eq 'Below' -and $row.Top -lt $queryBox.Current.BoundingRectangle.Bottom) { throw 'Expected the best match below the field.' }
if ($Direction) {
    $itemType = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::ListItem)
    $visible = $list.FindAll([Windows.Automation.TreeScope]::Children, $itemType) | Where-Object { !$_.Current.IsOffscreen }
    foreach ($item in $visible) {
        $bounds = $item.Current.BoundingRectangle
        if (($Direction -eq 'Above' -and $bounds.Top -gt $row.Top + 1) -or ($Direction -eq 'Below' -and $bounds.Top -lt $row.Top - 1)) {
            throw 'The best match is not next to the search field.'
        }
    }
}
Test-Focus $handle
$key = if ($ApplyToRunningGame) { 13 } else { 27 }
if ($TypingDelayMs) { Start-Sleep -Milliseconds $TypingDelayMs; Test-Focus $handle }
$timer.Restart()
$appliedAt = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
if ($ClickResult) {
    [SelectorTestInput]::Click([int]($row.Left + $row.Width / 2), [int]($row.Top + $row.Height / 2))
} else {
    [SelectorTestInput]::Key($key, $false)
    [SelectorTestInput]::Key($key, $true)
}
$confirmedMs = $null
if ($ApplyToRunningGame) {
    do {
        Start-Sleep -Milliseconds 50
        $active = Read-Preset $config 'PresetPath'
    } while ($active -ne $next -and $timer.ElapsedMilliseconds -lt 6000)
    if ($active -ne $next -or [SelectorTestInput]::GetForegroundWindow() -ne $initial) { throw 'The game did not confirm the requested live switch.' }
    if ((Read-Preset $config 'StartupPresetPath') -ne $startup) { throw 'Live switching changed the startup preset.' }
    $confirmedMs = $timer.ElapsedMilliseconds
}
[pscustomobject]@{FirstResult=$Expected; FocusMilliseconds=$focusTime; AnchorTop=$before; Labels=$labels; AppliedAtUtcMs=$appliedAt; ReShadeConfirmedMs=$confirmedMs} | ConvertTo-Json -Compress
