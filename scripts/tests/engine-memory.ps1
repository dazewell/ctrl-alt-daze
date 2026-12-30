# The engine's memory must come back after runs and menus (D-202): 200 quiet runs, then 60 menus, may each leave at most
# +2 MB private (CLAUDE.md's budget). Only the built AOT engine has its GC settings, so run it after pack.ps1.
# CI only: the menus take the focus, and the runs would go to an engine that is already running.
param([string]$Folder = (Join-Path (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent) 'artifacts/publish'), [int]$Runs = 200, [int]$Menus = 60, [double]$AllowedMb = 2)
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'CI only: this opens menus on the desktop.' }
Add-Type -Namespace EngineMemory -Name Win32 -MemberDefinition @'
[DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowW(string cls, string title);
[DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
[DllImport("user32.dll")] static extern bool PostMessageW(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
public static bool MenuUp() { var menu = FindWindowW("CtrlAltDaze.Menu", null); return menu != IntPtr.Zero && IsWindowVisible(menu); }
public static void CloseMenu() { PostMessageW(FindWindowW("CtrlAltDaze.Menu", null), 0x0010, IntPtr.Zero, IntPtr.Zero); }
'@
$config = Join-Path $env:RUNNER_TEMP 'engine-memory.yaml'
Set-Content $config @'
version: 1
flows:
  quiet:
    name: Quiet
    popup: false
    nodes:
      - { id: wait, step: wait, with: { duration: 10ms } }
  menu:
    name: Menu
    nodes:
      - { id: show, step: menu.show, with: { items: [quiet] } }
'@
$engine = Start-Process (Join-Path $Folder 'CtrlAltDaze.exe') -ArgumentList "`"$config`"" -PassThru
$cad = Join-Path $Folder 'cad.exe'
function Wait-Menu([bool]$Up) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    while ([EngineMemory.Win32]::MenuUp() -ne $Up) {
        if ($clock.Elapsed.TotalSeconds -gt 10) { throw "the menu didn't $(if ($Up) { 'open' } else { 'close' }) in 10 s" }
        Start-Sleep -Milliseconds 20
    }
}
function Invoke-Runs([int]$Count) {
    foreach ($i in 1..$Count) {
        & $cad run quiet --wait | Out-Null
        if ($LASTEXITCODE) { throw "run $i exited $LASTEXITCODE" }
    }
}
function Invoke-Menus([int]$Count) {
    foreach ($i in 1..$Count) {
        & $cad run menu | Out-Null
        if ($LASTEXITCODE) { throw "menu $i exited $LASTEXITCODE" }
        Wait-Menu $true
        Start-Sleep -Milliseconds 200 # past the fade in
        [EngineMemory.Win32]::CloseMenu()
        Wait-Menu $false
    }
}
function Get-PrivateMb { Start-Sleep 10; $engine.Refresh(); $engine.PrivateMemorySize64 / 1MB }
function Test-Growth([string]$What, [int]$Count, [scriptblock]$Use) {
    & $Use 5 # what the first ones load once is not growth
    $before = Get-PrivateMb
    & $Use $Count
    $after = Get-PrivateMb
    $line = '{0} {1}: private {2:0.0} MB -> {3:0.0} MB ({4:+0.0;-0.0}, at most +{5})' -f $Count, $What, $before, $after, ($after - $before), $AllowedMb
    if ($after - $before -gt $AllowedMb) { throw "FAIL $line" }
    Write-Host "ok   $line"
}
try {
    Start-Sleep 5
    Test-Growth 'runs' $Runs ${function:Invoke-Runs}
    Test-Growth 'menus' $Menus ${function:Invoke-Menus}
} finally {
    if (-not $engine.HasExited) { Stop-Process -Id $engine.Id -Force }
}
