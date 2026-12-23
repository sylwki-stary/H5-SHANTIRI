# BRANCH.cmd: wybor galezi z GitHuba, pobranie i opcjonalnie BUILD + TEST.
# Tylko pobiera: bez push, bez reset, bez usuwania niescalonej pracy.
param([switch]$Main, [switch]$NoTest)

# Continue, bo Windows PowerShell 5.1 zamienia zwykle komunikaty gita na stderr w wyjatek.
# O bledzie decyduje $LASTEXITCODE.
$ErrorActionPreference = 'Continue'
$root = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $root -ErrorAction Stop

function Invoke-Git {
    $output = @(& git @args 2>&1 | ForEach-Object { "$_" })
    if ($LASTEXITCODE -ne 0) {
        $output | ForEach-Object { Write-Host "  $_" }
        throw "git $($args -join ' ') zakonczyl sie bledem ($LASTEXITCODE)."
    }
    return $output
}

function Remove-MergedBranches {
    # Lokalne galezie, ktorych nie ma juz na GitHubie. -d odmawia, gdy praca nie jest scalona.
    foreach ($line in (Invoke-Git branch --format '%(refname:short)|%(upstream:track)')) {
        $name, $track = $line.Split('|')
        if ($track -ne '[gone]' -or $name -eq 'main') { continue }
        & git branch -d $name 2>&1 | Out-Null
        if ($LASTEXITCODE -eq 0) { Write-Host "Usunieto scalona galaz lokalna: $name" }
        else { Write-Host "Zostawiam galaz $name, bo nie jest scalona z main." }
    }
}

if (!(Get-Command git -ErrorAction SilentlyContinue)) { throw 'Nie znaleziono programu git.' }

$dirty = @(Invoke-Git status --porcelain)
if ($dirty.Count) {
    Write-Host 'Masz niezapisane zmiany, wiec nie zmieniam galezi:' -ForegroundColor Yellow
    $dirty | ForEach-Object { Write-Host "  $_" }
    exit 1
}

Write-Host 'Pobieram liste galezi z GitHuba...'
Invoke-Git fetch --prune origin | Out-Null

if ($Main) {
    $target = 'main'
} else {
    $branches = @(Invoke-Git for-each-ref refs/remotes/origin --sort=-committerdate --format '%(refname:lstrip=3)|%(committerdate:short)|%(subject)' |
        Where-Object { $_ -notmatch '^(HEAD|main)\|' })
    Write-Host "Obecna galaz: $(Invoke-Git rev-parse --abbrev-ref HEAD)" -ForegroundColor Cyan
    Write-Host '  [0] main'
    for ($i = 0; $i -lt $branches.Count; $i++) {
        $name, $date, $subject = $branches[$i].Split('|', 3)
        Write-Host "  [$($i + 1)] $name  ($date)  $subject"
    }
    $choice = Read-Host 'Numer galezi (Enter = bez zmian)'
    if (!$choice) { exit 0 }
    $index = 0
    if (![int]::TryParse($choice, [ref]$index) -or $index -lt 0 -or $index -gt $branches.Count) {
        Write-Host "Nieprawidlowy wybor: $choice" -ForegroundColor Red
        exit 1
    }
    $target = if ($index -eq 0) { 'main' } else { $branches[$index - 1].Split('|')[0] }
}

& git show-ref --verify --quiet "refs/heads/$target"
if ($LASTEXITCODE -eq 0) {
    Invoke-Git checkout $target | Out-Null
    Invoke-Git merge --ff-only "origin/$target" | Out-Null
} else {
    Invoke-Git checkout -b $target --track "origin/$target" | Out-Null
}
Write-Host "Jestes na galezi $target, ostatnia zmiana: $(Invoke-Git log -1 --format='%h %s')" -ForegroundColor Green
if ($target -eq 'main') { Remove-MergedBranches }

if ($NoTest -or (Read-Host 'Uruchomic BUILD i TEST? [T/n]') -match '^[nN]') { exit 0 }

& (Join-Path $root 'BUILD.cmd')
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
& (Join-Path $root 'TEST_SHANTIRI.cmd')
exit $LASTEXITCODE
