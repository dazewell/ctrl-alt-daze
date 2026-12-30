# The engine's memory must come back after runs (D-202): 200 quiet runs may leave at most +2 MB private (CLAUDE.md's budget;
# they left +10 before the GC budget was set). No menu or pop-up, so it opens no window. Run it after pack.ps1.
# It refuses to run beside a running engine, whose pipe the runs would go to.
param([string]$Folder = (Join-Path (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent) 'artifacts/publish'), [int]$Runs = 200, [double]$AllowedMb = 2)
$ErrorActionPreference = 'Stop'
if (Get-Process CtrlAltDaze -ErrorAction SilentlyContinue) { throw 'Ctrl Alt Daze is running: stop it first (scripts/stop.ps1).' }
$config = Join-Path ([IO.Path]::GetTempPath()) 'engine-memory.yaml'
Set-Content $config @'
version: 1
flows:
  quiet:
    name: Quiet
    popup: false
    nodes:
      - { id: wait, step: wait, with: { duration: 10ms } }
'@
$engine = Start-Process (Join-Path $Folder 'CtrlAltDaze.exe') -ArgumentList "`"$config`"" -PassThru
$cad = Join-Path $Folder 'cad.exe'
function Invoke-Runs([int]$Count) {
    foreach ($i in 1..$Count) {
        & $cad run quiet --wait | Out-Null
        if ($LASTEXITCODE) { throw "run $i exited $LASTEXITCODE" }
    }
}
function Get-PrivateMb { Start-Sleep 10; $engine.Refresh(); $engine.PrivateMemorySize64 / 1MB }
try {
    Start-Sleep 10
    Invoke-Runs 5 # what the first runs load once is not growth
    $before = Get-PrivateMb
    Invoke-Runs $Runs
    $after = Get-PrivateMb
    $line = '{0} runs: private {1:0.0} MB -> {2:0.0} MB (+{3:0.0}, at most +{4})' -f $Runs, $before, $after, ($after - $before), $AllowedMb
    if ($after - $before -gt $AllowedMb) { throw "FAIL $line" }
    Write-Host "ok   $line"
} finally {
    if (-not $engine.HasExited) { Stop-Process -Id $engine.Id -Force }
}
