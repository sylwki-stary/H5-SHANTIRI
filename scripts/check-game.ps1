# CHECK_GAME.cmd: otwiera wszystkie pliki gry zbudowanym programem i zapisuje raport w .build/logs/game.
# Plikow gry i ustawien programu nie zmienia. Ctrl+C przerywa sprawdzenie.
param([string]$Game)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$exe = Join-Path $root '.build/work/app/SHANTIRI.exe'
$output = Join-Path $root '.build/logs/game'

if (!(Test-Path -LiteralPath $exe)) { throw 'Nie ma zbudowanego programu. Uruchom najpierw BUILD.cmd.' }
if (Test-Path -LiteralPath $output) { Remove-Item -LiteralPath $output -Recurse -Force }
[void](New-Item -ItemType Directory -Force -Path $output)

$arguments = @('--check-game', "`"$output`"")
# Ukosnik przed cudzyslowem zepsulby podzial argumentow.
if ($Game) { $arguments += "`"$($Game.TrimEnd('\'))`"" }
Write-Host 'Sprawdzam pliki gry. Przy pelnej grze to moze potrwac wiele minut.'
$process = Start-Process -FilePath $exe -ArgumentList $arguments -PassThru
[void]$process.Handle   # bez tego Windows PowerShell 5.1 gubi ExitCode
try {
    $shown = ''
    while (!$process.WaitForExit(2000)) {
        $text = Get-Content -LiteralPath (Join-Path $output 'progress.txt') -TotalCount 1 -ErrorAction SilentlyContinue
        if ($text -and $text -ne $shown) { Write-Host "  $text"; $shown = $text }
    }
} finally {
    if (!$process.HasExited) { $process.Kill() }
}

$problem = Join-Path $output 'error.txt'
if ($process.ExitCode -ne 0) {
    if (Test-Path -LiteralPath $problem) { Get-Content -LiteralPath $problem -Encoding UTF8 | ForEach-Object { Write-Host "  $_" } }
    Write-Host "CHECK: BLAD, sprawdzenie nie doszlo do konca (kod $($process.ExitCode)). Ostatni postep: $shown" -ForegroundColor Red
    exit 1
}
$report = Join-Path $output 'raport.txt'
Get-Content -LiteralPath $report -Encoding UTF8 | Where-Object { $_ -like '=== *(plik*' } | ForEach-Object { Write-Host "  $_" }
Write-Host "CHECK: OK. Raport: $report" -ForegroundColor Green
exit 0
