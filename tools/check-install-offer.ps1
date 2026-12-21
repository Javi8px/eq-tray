$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/EQTrayShots.ps1"
Add-Type -AssemblyName UIAutomationClient

$setup = Join-Path $PSScriptRoot '..\dist\EQTray-Setup-1.0.2.exe'
$out = 'C:\temp'

function Get-Windows {
    $root = [System.Windows.Automation.AutomationElement]::RootElement
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Window)
    return $root.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)
}

function Find-Window([string]$like) {
    foreach ($w in Get-Windows) { if ($w.Current.Name -like $like) { return $w } }
    return $null
}

Get-Process -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -like '*EQTray-Setup*' } | Stop-Process -Force
Start-Process $setup

Start-Sleep -Seconds 4
$w = Find-Window 'Setup*'
if (-not $w) { throw 'offer dialog not found' }
$r = $w.Current.BoundingRectangle
[Win]::Capture([int]$r.X, [int]$r.Y, [int]$r.Width, [int]$r.Height, (Join-Path $out 'offer.png'))
Write-Output 'saved offer.png'

$cond = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
    [System.Windows.Automation.ControlType]::Button)
$cancel = $null
foreach ($b in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)) {
    if ($b.Current.Name -like 'Cancel*' -or $b.Current.Name -like 'Annul*') { $cancel = $b }
}
if (-not $cancel) { throw 'cancel button not found' }
$r = $cancel.Current.BoundingRectangle
[Win]::Click([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2), $false)
Start-Sleep -Seconds 3

$still = Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.Name -like '*EQTray-Setup*' }
Write-Output ("setup still running: " + ($null -ne $still))
Write-Output ("app exe present: " + (Test-Path 'C:\Program Files\EQ Tray\EQTray.exe'))
Write-Output ("app running: " + ($null -ne (Get-Process -Name EQTray -ErrorAction SilentlyContinue)))
