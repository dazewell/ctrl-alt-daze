# Opens the built editor on a scratch copy of samples/choices.yaml and checks that the panel's choices show what
# the file says (X-023). The window shows for up to a minute or two; nothing touches the user's config or devices.
#   pwsh scripts/tests/editor-choices.ps1            after a Release build
# -Pictures <folder> keeps a picture of some windows, dark and light.
param([string]$Configuration = 'Release', [string]$Pictures)
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$exe = Join-Path $repo "src\CtrlAltDaze.Editor\bin\$Configuration\net10.0-windows10.0.26100.0\win-x64\CtrlAltDaze.Editor.exe"
$work = Join-Path ([IO.Path]::GetTempPath()) ('cad-choices-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory $work | Out-Null
try {
    $config = Join-Path $work 'config.yaml'
    $log = Join-Path $work 'choices.log'
    Copy-Item (Join-Path $repo 'samples\choices.yaml') $config
    $started = Get-Date
    $p = Start-Process $exe -ArgumentList '--config', "`"$config`"", '--choices-probe', "`"$log`"" -PassThru
    $null = $p.Handle # keeps ExitCode readable after it ends
    $ended = $p.WaitForExit(180000)
    if (-not $ended) { $p.Kill($true) }
    Get-Content $log -ErrorAction SilentlyContinue
    Get-Content "$log.crash" -ErrorAction SilentlyContinue
    if ($ended -and $p.ExitCode -notin 0, 1) {
        Get-Content "$log.thrown" -Tail 60 -ErrorAction SilentlyContinue
        Start-Sleep 3 # Windows writes its report a little later
        Get-WinEvent -FilterHashtable @{ LogName = 'Application'; StartTime = $started; Id = 1000, 1001, 1026 } -ErrorAction SilentlyContinue |
            Where-Object Message -Match 'CtrlAltDaze' | ForEach-Object { $_.Message }
    }
    if (-not $ended) { throw 'the editor did not finish in 3 minutes' }
    if ($p.ExitCode -ne 0 -or -not (Select-String -Path $log -Pattern '^done$' -Quiet -ErrorAction SilentlyContinue)) {
        throw "a choice is not shown as saved (exit $($p.ExitCode)); see above"
    }
} finally {
    if ($Pictures) {
        New-Item -ItemType Directory $Pictures -Force | Out-Null
        Copy-Item (Join-Path $work '*.png') $Pictures -ErrorAction SilentlyContinue
    }
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}
