# Builds lx.exe and installs it to %LOCALAPPDATA%\Programs\lx, replacing a running lx.
# Needs the .NET 8 SDK. Run from anywhere: .\install.ps1
$ErrorActionPreference = 'Stop'

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw 'dotnet not found: install the .NET 8 SDK from https://dot.net'
}

$project = Join-Path $PSScriptRoot 'src\Lx\Lx.csproj'
$out = Join-Path $PSScriptRoot 'out'
$target = Join-Path $env:LOCALAPPDATA 'Programs\lx'

# Not compressed and ReadyToRun, so the panel opens without delay after lx sat idle (see Lx.csproj).
dotnet publish $project -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishReadyToRun=true -o $out
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }

# A running lx holds lx.exe open, and a second start would only open its panel.
Get-Process -Name lx -ErrorAction SilentlyContinue | ForEach-Object {
    $_ | Stop-Process -Force
    $_.WaitForExit(5000) | Out-Null
}

New-Item -ItemType Directory -Force -Path $target | Out-Null
Copy-Item (Join-Path $out 'lx.exe') (Join-Path $target 'lx.exe') -Force

Start-Process (Join-Path $target 'lx.exe')
Write-Host "Installed $target\lx.exe and started it."
