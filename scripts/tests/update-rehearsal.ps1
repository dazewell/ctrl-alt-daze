# Rehearses updates end to end with real packages, installs and the real updater (D-170): an ordinary update installs, a
# major one waits, and one already on disk waits too until the choice is "auto". CI only: it installs, starts and kills the
# app and changes the per-user update choices, so it refuses to run on anyone's PC. Run it after pack.ps1 (it repacks artifacts/publish).
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'CI only: this installs over and stops a real Ctrl Alt Daze.' }
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$work = Join-Path $env:RUNNER_TEMP 'update-rehearsal'
$feed = Join-Path $work 'feed'; $app = Join-Path $work 'app'
New-Item -ItemType Directory -Force $feed | Out-Null
$env:CTRLALTDAZE_UPDATE_SOURCE = $feed

function Pack([string]$Version) {
  dotnet vpk pack --packId CtrlAltDazeApp --packVersion $Version --packDir (Join-Path $root 'artifacts/publish') --mainExe CtrlAltDaze.exe `
    --channel x64 --delta None --outputDir $feed | Out-Null
  if ($LASTEXITCODE) { throw "vpk pack $Version failed ($LASTEXITCODE)" }
}
function Get-Installed { ([xml](Get-Content (Join-Path $app 'current/sq.version') -Raw)).package.metadata.version }
function Stop-App { Get-Process CtrlAltDaze -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 1 }
function Start-App { Start-Process (Join-Path $app 'current/CtrlAltDaze.exe') }
function Wait-Installed([string]$Version) {
  foreach ($i in 1..60) { if ((Test-Path (Join-Path $app 'current/sq.version')) -and (Get-Installed) -eq $Version) { return }; Start-Sleep 1 }
  throw "still $(Get-Installed) after 60 s, wanted $Version"
}
function Check([string]$What, $Got, $Want) {
  if ("$Got" -ne "$Want") { throw "FAIL ${What}: got '$Got', wanted '$Want'" }
  Write-Host "ok   $What"
}
function Update([string[]]$More = @()) {
  $errors = Join-Path $work 'cad-errors.txt'
  foreach ($try in 1..5) {
    $out = & (Join-Path $app 'current/cad.exe') update --json @More 2>$errors
    if (-not $LASTEXITCODE) { return $out | ConvertFrom-Json }
    $why = Get-Content $errors -Raw
    # The updater of the start just before can still hold its lock for a moment; any other failure is real.
    if ($why -notmatch 'exclusive lock') { break }
    Start-Sleep 3
  }
  throw "cad update failed: $why $out"
}

Push-Location $root
try {
  Pack '1.90.0'
  Copy-Item (Join-Path $feed 'CtrlAltDazeApp-x64-Setup.exe') (Join-Path $work 'Setup.exe')
  Pack '1.91.0'; Pack '2.0.0'

  # Not -Wait: it would also wait for the engine Setup starts (build skill).
  $setup = Start-Process (Join-Path $work 'Setup.exe') -ArgumentList '--silent', '--installto', $app -PassThru
  if (-not $setup.WaitForExit(120000)) { throw 'Setup still running after 2 minutes' }
  Wait-Installed '1.90.0'
  Stop-App

  $u = Update
  Check 'an ordinary update downloads' $u.pending '1.91.0'
  Check 'and the major one is only offered' $u.majorOffer '2.0.0'
  Start-App; Wait-Installed '1.91.0'
  Write-Host 'ok   the next start installs the ordinary update'
  Stop-App

  Check 'nothing downloads while only a major update is out' (Update).pending ''
  Check 'auto downloads the major update' (Update '--major', 'auto').pending '2.0.0'
  $u = Update '--major', 'ask'
  Check 'back on ask the downloaded one no longer waits for a start' $u.pending ''
  Check 'it is offered again' $u.majorOffer '2.0.0'
  Start-App; Start-Sleep 15
  Check 'a start leaves it alone' (Get-Installed) '1.91.0'
  Check 'and the app runs' ([bool](Get-Process CtrlAltDaze -ErrorAction SilentlyContinue)) $true
  Stop-App

  Check 'off does not offer it' (Update '--major', 'off').majorOffer ''
  Update '--major', 'auto' | Out-Null
  Start-App; Wait-Installed '2.0.0'
  Write-Host 'ok   auto installs it at the next start'
} finally {
  Stop-App
  Pop-Location
}
