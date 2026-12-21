$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/EQTrayShots.ps1"

$setup = Join-Path $PSScriptRoot '..\dist\EQTray-Setup-1.0.2.exe'
$out = 'C:\temp'
$title = 'Setup - EQ Tray version 1.0.2'

function Get-Rect {
    $h = [Win]::FindByTitle($title)
    if ($h -eq [IntPtr]::Zero) { return $null }
    $r = New-Object Win+RECT
    [Win]::GetWindowRect($h, [ref]$r) | Out-Null
    return $r
}

Get-Process -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -like '*EQTray-Setup*' } | Stop-Process -Force
Start-Process $setup

$deadline = (Get-Date).AddSeconds(25)
while (-not (Get-Rect) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 500 }
if (-not (Get-Rect)) { throw 'setup window not found' }
Start-Sleep -Seconds 1

# Page 1, then Enter to each next page. The last one is the finish page.
$i = 1
do {
    $r = Get-Rect
    if (-not $r) { break }
    [Win]::Capture($r.Left, $r.Top, ($r.Right - $r.Left), ($r.Bottom - $r.Top),
        (Join-Path $out ("wizard{0}.png" -f $i)))
    Write-Output "saved page $i"

    $h = [Win]::FindByTitle($title)
    [Win]::SetForegroundWindow($h) | Out-Null
    Start-Sleep -Milliseconds 400
    [System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
    Start-Sleep -Milliseconds 1800
    $i++
} while ($i -le 6)

Get-Process -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -like '*EQTray-Setup*' } | Stop-Process -Force
Write-Output 'closed'
