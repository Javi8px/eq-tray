$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/EQTrayShots.ps1"
Add-Type -AssemblyName UIAutomationClient

$img = Join-Path $PSScriptRoot '..\docs\manual\img'
$setup = Join-Path $PSScriptRoot '..\dist\EQTray-Setup-1.0.2.exe'
$unins = 'C:\Program Files\EQ Tray\unins000.exe'
$title = 'Setup - EQ Tray version 1.0.2'

function Get-SetupRect {
    $h = [Win]::FindByTitle($title)
    if ($h -eq [IntPtr]::Zero) { return $null }
    $r = New-Object Win+RECT
    [Win]::GetWindowRect($h, [ref]$r) | Out-Null
    return $r
}

function Shot {
    param([string]$Name)
    $r = Get-SetupRect
    if (-not $r) { throw "setup window is gone before $Name" }
    $path = Join-Path $img $Name
    [Win]::Capture($r.Left, $r.Top, ($r.Right - $r.Left), ($r.Bottom - $r.Top), $path)
    Write-Output "saved $Name"
}

function Enter-Default {
    $h = [Win]::FindByTitle($title)
    if ($h -ne [IntPtr]::Zero) { [Win]::SetForegroundWindow($h) | Out-Null }
    Start-Sleep -Milliseconds 300
    [System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
    Start-Sleep -Milliseconds 1200
}

function Find-Button([IntPtr]$handle, [string]$like) {
    $win = [System.Windows.Automation.AutomationElement]::FromHandle($handle)
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Button)
    foreach ($b in $win.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)) {
        if ($b.Current.Name -like $like) { return $b }
    }
    return $null
}

# Clean start: no running app, no old setup, no installed copy.
Get-Process -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -like '*EQTray-Setup*' -or $_.Name -eq 'EQTray' } |
    Stop-Process -Force
Start-Sleep -Seconds 1
if (Test-Path $unins) {
    Start-Process $unins -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -Wait
    Start-Sleep -Seconds 2
}

Start-Process $setup
$deadline = (Get-Date).AddSeconds(30)
while (-not (Get-SetupRect) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 300 }
if (-not (Get-SetupRect)) { throw 'setup window did not open' }
Start-Sleep -Milliseconds 1200

Shot '01-destination.png'
Enter-Default
Shot '02-tasks.png'
Enter-Default
Shot '03-ready.png'

Enter-Default   # Install

# Wait for the finish page: its button is Finish.
$deadline = (Get-Date).AddSeconds(120)
$h = [IntPtr]::Zero
do {
    Start-Sleep -Milliseconds 500
    $h = [Win]::FindByTitle($title)
    if ($h -eq [IntPtr]::Zero) { break }
    $finish = Find-Button $h 'Finish*'
} while (-not $finish -and (Get-Date) -lt $deadline)
if (-not $finish) { throw 'the finish page did not show up' }

Start-Sleep -Milliseconds 800
Shot '04-finish.png'

# Finish: the app starts from the postinstall step.
Enter-Default
Start-Sleep -Seconds 3
Write-Output ("setup window still open: " + ($null -ne (Get-SetupRect)))
Write-Output ("app running: " + ($null -ne (Get-Process -Name EQTray -ErrorAction SilentlyContinue)))
