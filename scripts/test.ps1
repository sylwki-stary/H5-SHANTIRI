# TEST_SHANTIRI.cmd: regresja. Osobna od BUILD, nie zmienia roboczej instalacji.
# -Only: nazwy zestawow po przecinku, np. -Only Core,Startup.
param([string]$Only)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$bin = Join-Path $root '.build/work/bin'
$logs = Join-Path $root '.build/logs/tests'
$latest = Join-Path $logs 'latest'
$lastFailure = Join-Path $logs 'last-failure.zip'

if (!(Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'Nie znaleziono dotnet. Zainstaluj .NET SDK 10 (x64).' }

$suites = @(Get-ChildItem -LiteralPath (Join-Path $root 'tests') -Directory |
    ForEach-Object { $_.Name -replace '^Shantiri\.(.+)\.Tests$', '$1' }) + 'Startup'
if ($Only) {
    $wanted = @($Only.Split(',') | ForEach-Object { $_.Trim() } | Where-Object { $_ })
    $unknown = @($wanted | Where-Object { $_ -notin $suites })
    if ($unknown.Count) { throw "Nieznany zestaw: $($unknown -join ', '). Dostepne: $($suites -join ', ')" }
    $suites = @($suites | Where-Object { $_ -in $wanted })
}

if (Test-Path -LiteralPath $latest) { Remove-Item -LiteralPath $latest -Recurse -Force }
[void](New-Item -ItemType Directory -Force -Path $latest)

& dotnet build (Join-Path $root 'SHANTIRI.slnx') -c Release
if ($LASTEXITCODE -ne 0) { Write-Host 'TEST: BLAD kompilacji, testy nie ruszyly.' -ForegroundColor Red; exit 1 }

function Invoke-TestProject([string]$Suite, [string]$Log) {
    # Tekst na stderr nie jest wyjatkiem. O wyniku decyduje kod wyjscia.
    $ErrorActionPreference = 'Continue'
    & dotnet (Join-Path $bin "Shantiri.$Suite.Tests/release/Shantiri.$Suite.Tests.dll") 2>&1 |
        ForEach-Object { "$_" } | Out-File -FilePath $Log -Encoding utf8
    return $LASTEXITCODE -eq 0
}

function Invoke-Startup([string]$Log) {
    # Uruchamia skompilowany program: okno i wszystkie widoki maja sie wczytac, zapisac znacznik i samo zamknac.
    $marker = Join-Path $latest 'Startup.marker'
    $process = Start-Process -FilePath (Join-Path $bin 'Shantiri.Host/release/SHANTIRI.exe') `
        -ArgumentList '--startup-smoke', "`"$marker`"" -PassThru
    [void]$process.Handle   # bez tego Windows PowerShell 5.1 gubi ExitCode
    if (!$process.WaitForExit(60000)) {
        $process.Kill()
        'Okno nie wczytalo sie w 60 sekund.' | Out-File -FilePath $Log -Encoding utf8
        return $false
    }
    "Kod wyjscia: $($process.ExitCode), znacznik: $(Test-Path -LiteralPath $marker)" | Out-File -FilePath $Log -Encoding utf8
    if (Test-Path -LiteralPath "$marker.errors.txt") {
        Get-Content -LiteralPath "$marker.errors.txt" -Encoding UTF8 | Out-File -FilePath $Log -Encoding utf8 -Append
    }
    return $process.ExitCode -eq 0 -and (Test-Path -LiteralPath $marker)
}

$failed = @()
foreach ($suite in $suites) {
    $log = Join-Path $latest "$suite.log"
    $passed = if ($suite -eq 'Startup') { Invoke-Startup $log } else { Invoke-TestProject $suite $log }
    if ($passed) {
        Write-Host "[PASS] $suite" -ForegroundColor Green
    } else {
        $failed += $suite
        Write-Host "[FAIL] $suite" -ForegroundColor Red
        Get-Content -LiteralPath $log -Tail 40 | ForEach-Object { Write-Host "  $_" }
    }
}

if ($failed.Count) {
    Compress-Archive -Path (Join-Path $latest '*') -DestinationPath $lastFailure -Force
    Write-Host "TEST: BLAD w $($failed.Count) z $($suites.Count): $($failed -join ', '). Logi: $lastFailure" -ForegroundColor Red
    exit 1
}
Write-Host "TEST: OK, zestawy: $($suites.Count). Logi: $latest" -ForegroundColor Green
