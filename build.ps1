$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root

Write-Host "Publishing EQ Tray..."
dotnet publish "src/EQTray/EQTray.csproj" -c Release -r win-x64 --self-contained false -o "publish"
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed." }

$iscc = @(
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1

if (-not $iscc) {
    throw "Inno Setup 6 was not found. Install it from https://jrsoftware.org/isdl.php"
}

Write-Host "Building installer with $iscc"
& $iscc "installer\EQTray.iss"
if ($LASTEXITCODE -ne 0) { throw "ISCC failed." }

Write-Host "Done. Installer is in dist\."
