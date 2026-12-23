# BUILD.cmd: kompiluje program i aktualizuje jedyna robocza instalacje .build/work/app.
# Komunikaty bez polskich znakow, bo Windows PowerShell 5.1 czyta plik bez BOM jako ANSI.
param([switch]$Full)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$work = Join-Path $root '.build/work'
$app = Join-Path $work 'app'
$publish = Join-Path $work 'publish'
$exe = Join-Path $app 'SHANTIRI.exe'
# Dane uzytkownika w roboczej instalacji. BUILD nigdy ich nie rusza.
$kept = 'Data', 'Logs'

if (!(Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'Nie znaleziono dotnet. Zainstaluj .NET SDK 10 (x64).' }
$running = @(Get-Process -Name SHANTIRI -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq [IO.Path]::GetFullPath($exe) })
if ($running.Count) { throw 'Roboczy SHANTIRI jest uruchomiony. Zamknij go i ponow BUILD.cmd.' }

$stale = @($publish)
if ($Full) { $stale += (Join-Path $work 'bin'), (Join-Path $work 'obj') }
$stale | Where-Object { Test-Path -LiteralPath $_ } | Remove-Item -Recurse -Force

& dotnet publish (Join-Path $root 'src/Shantiri.Host/Shantiri.Host.csproj') -c Release -o $publish
if ($LASTEXITCODE -ne 0) { Write-Host 'BUILD: BLAD kompilacji. Robocza instalacja bez zmian.' -ForegroundColor Red; exit 1 }

[void](New-Item -ItemType Directory -Force -Path $app)
Get-ChildItem -LiteralPath $app -Force | Where-Object { $_.Name -notin $kept } | Remove-Item -Recurse -Force
Get-ChildItem -LiteralPath $publish -Force | Copy-Item -Destination $app -Recurse -Force
Remove-Item -LiteralPath $publish -Recurse -Force

Write-Host "BUILD: OK  $exe" -ForegroundColor Green
