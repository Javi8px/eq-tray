param(
    [ValidateSet('dark', 'light')]
    [string]$Theme = 'dark'
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/EQTrayShots.ps1"

$raw = Join-Path $PSScriptRoot '..\dist\orig-shots'
$exe = 'C:\Program Files\EQ Tray\EQTray.exe'
$side = 440

function Find-InPanel {
    param($Panel, [string]$Name)
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty, $Name)
    return $Panel.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
}

function Center-Of($Element) {
    $r = $Element.Current.BoundingRectangle
    return @{ X = [int]($r.X + $r.Width / 2); Y = [int]($r.Y + $r.Height / 2) }
}

function Save-PanelShot([string]$Name) {
    $crop = Get-SquareCrop -Side $side
    [Win]::Capture($crop.Left, $crop.Top, $crop.Side, $crop.Side, (Join-Path $raw "$Name.png"))
    Write-Output ("saved $Name.png")
}

# Fresh start of the installed app, so the panel opens by itself.
Get-Process -Name EQTray -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Seconds 1
Start-Process $exe

$deadline = (Get-Date).AddSeconds(25)
do {
    Start-Sleep -Milliseconds 400
    $handle = Get-PanelHandle
} while ((Get-Date) -lt $deadline -and $handle -eq [IntPtr]::Zero)
if ($handle -eq [IntPtr]::Zero) { throw 'Panel window did not show up' }

# Let the show animation and the audio status settle.
Start-Sleep -Seconds 4

# The panel closes when it loses focus. If it is already gone, click the tray icon.
if (-not (Get-PanelRect)) {
    $icon = Get-TrayButtons | Where-Object { $_.Name -like 'EQ Tray*' } | Select-Object -First 1
    if ($icon) {
        Write-Output 'panel closed, clicking the tray icon'
        [Win]::Click([int]($icon.X + $icon.W / 2), [int]($icon.Y + $icon.H / 2), $false)
        Start-Sleep -Seconds 3
    }
}

$rect = Get-PanelRect
if (-not $rect) { throw 'Panel window not found' }
Write-Output ("panel window: " + $rect.Left + "," + $rect.Top + "," + $rect.Right + "," + $rect.Bottom)

if ($Theme -eq 'dark') {
    Save-PanelShot '40-panel-dark'
} else {
    Save-PanelShot '50-panel-light'
}

$panel = [System.Windows.Automation.AutomationElement]::FromHandle($handle)

# Presets page: click the scroll mark at the right of the sliders.
$scroll = Find-InPanel $panel 'Scroll down for presets'
if (-not $scroll) { throw 'Scroll button not found' }
$p = Center-Of $scroll
Write-Output ("scroll button at " + $p.X + "," + $p.Y)
[Win]::Click($p.X, $p.Y, $false)
Start-Sleep -Milliseconds 900

if ($Theme -eq 'dark') {
    Save-PanelShot '41-presets-dark'
} else {
    Save-PanelShot '51-presets-light'
}

# Back to the sliders.
$back = Find-InPanel $panel 'Back to the sliders'
if ($back) {
    $b = Center-Of $back
    [Win]::Click($b.X, $b.Y, $false)
    Start-Sleep -Milliseconds 700
}

# Settings menu.
$gear = Find-InPanel $panel 'Settings'
if ($gear) {
    $g = Center-Of $gear
    [Win]::Click($g.X, $g.Y, $false)
    Start-Sleep -Milliseconds 900
    if ($Theme -eq 'dark') {
        Save-PanelShot '42-settings-menu-dark'
    } else {
        Save-PanelShot '52-settings-menu-light'
    }
    [System.Windows.Forms.SendKeys]::SendWait('{ESC}')
    Start-Sleep -Milliseconds 700
}

# Panel while the DSP is turned off.
$toggle = Find-InPanel $panel 'Turn EQ Tray on or off'
if ($toggle) {
    $t = Center-Of $toggle
    [Win]::Click($t.X, $t.Y, $false)
    Start-Sleep -Milliseconds 1500
    if ($Theme -eq 'dark') {
        Save-PanelShot '43-panel-off-dark'
    } else {
        Save-PanelShot '53-panel-off-light'
    }
    [Win]::Click($t.X, $t.Y, $false)
    Start-Sleep -Milliseconds 1500
}

Write-Output 'done'
