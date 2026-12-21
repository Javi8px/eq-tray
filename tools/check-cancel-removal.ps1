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

function Find-Window([string]$name) {
    foreach ($w in Get-Windows) { if ($w.Current.Name -eq $name) { return $w } }
    return $null
}

function Dialog-Text($win) {
    $texts = @()
    $all = $win.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.Condition]::TrueCondition)
    foreach ($e in $all) {
        if ($e.Current.Name -and $e.Current.Name.Length -gt 20) { $texts += $e.Current.Name }
    }
    return ($texts -join ' | ')
}

function Invoke-Button($win, [string[]]$names) {
    if (-not $win) { Write-Output 'no window'; return $false }
    $all = $win.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.Condition]::TrueCondition)
    foreach ($n in $names) {
        foreach ($e in $all) {
            if ($e.Current.Name -like $n) {
                Write-Output ("invoke '" + $e.Current.Name + "'")
                $e.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
                Start-Sleep -Seconds 1
                return $true
            }
        }
    }
    Write-Output ("no button: " + ($names -join ', '))
    return $false
}

function Shot($win, [string]$name) {
    if (-not $win) { return }
    [Win]::SetForegroundWindow([IntPtr]$win.Current.NativeWindowHandle) | Out-Null
    Start-Sleep -Milliseconds 600
    $r = $win.Current.BoundingRectangle
    [Win]::Capture([int]$r.X - 4, [int]$r.Y - 30, [int]$r.Width + 8, [int]$r.Height + 34, (Join-Path $out $name))
    Write-Output ("saved $name")
}

Get-Process -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -like '*EQTray-Setup*' } | Stop-Process -Force
Start-Sleep -Seconds 1
Start-Process $setup

Start-Sleep -Seconds 4
$w = Find-Window 'Setup'
Write-Output ("offer: " + (Dialog-Text $w))
Invoke-Button $w @('Ja', 'Yes') | Out-Null

Start-Sleep -Seconds 5
$w = Find-Window 'EQ Tray Uninstall'
Write-Output ("uninstaller: " + (Dialog-Text $w))
Shot $w 'c2-confirm.png'
Invoke-Button $w @('Nee', 'No') | Out-Null    # cancel the removal

Start-Sleep -Seconds 5
$w = Find-Window 'Setup'
Write-Output ("result box: " + (Dialog-Text $w))
Shot $w 'c3-result.png'
Invoke-Button $w @('OK') | Out-Null

Start-Sleep -Seconds 2
Write-Output ("setup exe still running: " + ($null -ne (Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.Name -like '*EQTray-Setup*' })))
Write-Output ("app exe present: " + (Test-Path 'C:\Program Files\EQ Tray\EQTray.exe'))
Write-Output ("app running: " + ($null -ne (Get-Process -Name EQTray -ErrorAction SilentlyContinue)))
