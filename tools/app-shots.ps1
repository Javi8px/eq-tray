param(
    [string]$PanelName = '10-panel',
    [string]$MenuName = '11-settings-menu',
    [string]$OffName = '12-panel-off'
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/EQTrayShots.ps1"

$img = Join-Path $PSScriptRoot '..\docs\manual\img'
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

# The panel closes when it loses focus. If it is already gone, click the tray icon.
Start-Sleep -Seconds 4
if (-not (Get-PanelRect)) {
    $icon = Get-TrayButtons | Where-Object { $_.Name -like 'EQ Tray*' } | Select-Object -First 1
    if ($icon) {
        Write-Output 'panel closed, clicking the tray icon'
        [Win]::Click([int]($icon.X + $icon.W / 2), [int]($icon.Y + $icon.H / 2), $false)
        Start-Sleep -Seconds 3
    }
}
$rect = Get-PanelRect
Write-Output ("panel window: " + $rect.Left + "," + $rect.Top + "," + $rect.Right + "," + $rect.Bottom)
$crop = Get-SquareCrop -Side $side
Write-Output ("crop: " + $crop.Left + "," + $crop.Top + " size " + $crop.Side)

[Win]::Capture($crop.Left, $crop.Top, $side, $side, (Join-Path $img "$PanelName.png"))
Write-Output "saved $PanelName.png"

$panel = [System.Windows.Automation.AutomationElement]::FromHandle($handle)

# Settings menu.
$gear = Find-InPanel $panel 'Settings'
if ($gear) {
    $p = Center-Of $gear
    Write-Output ("gear at " + $p.X + "," + $p.Y)
    [Win]::Click($p.X, $p.Y, $false)
    Start-Sleep -Milliseconds 900
    [Win]::Capture($crop.Left, $crop.Top, $side, $side, (Join-Path $img "$MenuName.png"))
    Write-Output "saved $MenuName.png"
    [System.Windows.Forms.SendKeys]::SendWait('{ESC}')
    Start-Sleep -Milliseconds 700
}

# Panel while the DSP is turned off.
$toggle = Find-InPanel $panel 'Turn EQ Tray on or off'
if ($toggle) {
    $p = Center-Of $toggle
    Write-Output ("toggle at " + $p.X + "," + $p.Y)
    [Win]::Click($p.X, $p.Y, $false)
    Start-Sleep -Milliseconds 1500
    [Win]::Capture($crop.Left, $crop.Top, $side, $side, (Join-Path $img "$OffName.png"))
    Write-Output "saved $OffName.png"
    [Win]::Click($p.X, $p.Y, $false)
    Start-Sleep -Milliseconds 1500
}

Write-Output 'done'
