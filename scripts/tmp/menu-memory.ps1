param([string]$Exe, [string]$Cad, [string]$Mode, [int[]]$Counts = @(40, 120, 240), [int]$Settle = 20)
$ErrorActionPreference = 'Stop'
Add-Type -TypeDefinition @'
using System; using System.Collections.Generic; using System.Runtime.InteropServices; using System.Linq;
public static class Map {
  [StructLayout(LayoutKind.Sequential)] struct MBI { public ulong Base, AllocBase; public uint AllocProt; public uint Part; public ulong Size; public uint State, Protect, Type; public uint Pad; }
  [DllImport("kernel32")] static extern IntPtr OpenProcess(uint a, bool i, int pid);
  [DllImport("kernel32")] static extern bool CloseHandle(IntPtr h);
  [DllImport("kernel32")] static extern UIntPtr VirtualQueryEx(IntPtr h, ulong addr, out MBI m, UIntPtr len);
  [DllImport("user32", CharSet=CharSet.Unicode)] static extern IntPtr FindWindowW(string c, string t);
  [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32")] static extern bool PostMessageW(IntPtr h, uint m, IntPtr w, IntPtr l);
  public static void Key(int i) { PostMessageW(FindWindowW("CtrlAltDaze.Tray", null), 0x312, (IntPtr)(0xA000 + i), IntPtr.Zero); }
  public static bool MenuUp() { var h = FindWindowW("CtrlAltDaze.Menu", null); return h != IntPtr.Zero && IsWindowVisible(h); }
  public static string Read(int pid) {
    var h = OpenProcess(0x410, false, pid); if (h == IntPtr.Zero) return "no access";
    var commit = new Dictionary<ulong, ulong>(); var total = new Dictionary<ulong, ulong>(); ulong a = 0, image = 0; MBI m;
    while (VirtualQueryEx(h, a, out m, (UIntPtr)Marshal.SizeOf(typeof(MBI))) != UIntPtr.Zero) {
      if (m.State != 0x10000) { ulong v; total.TryGetValue(m.AllocBase, out v); total[m.AllocBase] = v + m.Size;
        if (m.State == 0x1000 && m.Type == 0x20000) { commit.TryGetValue(m.AllocBase, out v); commit[m.AllocBase] = v + m.Size; }
        if (m.State == 0x1000 && m.Type == 0x1000000 && (m.Protect & 0xCC) != 0) image += m.Size; }
      if (m.Base + m.Size <= a) break; a = m.Base + m.Size; }
    CloseHandle(h);
    double mb = 1048576; ulong gc = 0, other = 0;
    foreach (var c in commit) if (total[c.Key] > (1UL << 32)) gc += c.Value; else other += c.Value;
    return string.Format("gcHeap {0:0.0} | other private {1:0.0} | image rw {2:0.0} | biggest other: {3}", gc/mb, other/mb, image/mb,
      string.Join(" ", commit.Where(c => total[c.Key] <= (1UL << 32)).OrderByDescending(c => c.Value).Take(6).Select(c => (c.Value/mb).ToString("0.0"))));
  } }
'@
$items = 1..12 | ForEach-Object { "f$_" }
$yaml = "version: 1`nflows:`n"
foreach ($i in $items) { $yaml += "  ${i}:`n    name: Flow number $i`n    nodes:`n      - { id: w, step: wait, with: { duration: 10ms } }`n" }
$yaml += "  menu:`n    name: Menu`n    nodes:`n      - { id: m, step: menu.show, with: { items: [$($items -join ', ')], closeAfter: 5s } }`n"
$yaml += "  quiet:`n    name: Quiet`n    popup: false`n    nodes:`n      - { id: w, step: wait, with: { duration: 10ms } }`n"
$config = Join-Path $env:TEMP "menu-memory.yaml"; Set-Content $config $yaml
if ($Mode -eq 'timeout') {
  $p = Start-Process $Exe -ArgumentList "`"$config`"" -PassThru; Start-Sleep 5
  foreach ($i in 1..3) { $sw = [Diagnostics.Stopwatch]::StartNew(); $c = Start-Process $Cad -ArgumentList 'run', 'menu', '--wait' -PassThru -WindowStyle Hidden; $null = $c.Handle
    $ended = $c.WaitForExit(20000); Start-Sleep 1; Write-Host "RESULT closes by itself: ended $ended after $($sw.ElapsedMilliseconds) ms, still up $([Map]::MenuUp())" }
  Get-Content "$env:LOCALAPPDATA\CtrlAltDaze\logs\*" -Tail 30; Stop-Process -Id $p.Id -Force; return }
$flow = @{ menu = 'menu'; popup = 'f1'; quiet = 'quiet' }[$Mode]
Write-Host "mode $Mode; GCGen0MaxBudget=$env:DOTNET_GCGen0MaxBudget; L3 KB: $((Get-CimInstance Win32_Processor).L3CacheSize) ; $((Get-CimInstance Win32_Processor).Name)"
$p = Start-Process $Exe -ArgumentList "`"$config`"" -PassThru
function Reading([int]$n) {
  Start-Sleep $Settle; $p.Refresh(); if ($p.HasExited) { throw "engine exited" }
  $pws = (Get-CimInstance Win32_PerfRawData_PerfProc_Process -Filter "IDProcess=$($p.Id)").WorkingSetPrivate
  Write-Host ("RESULT {0} after {1,3}: private {2:0.0} | private WS {3:0.0} | WS {4:0.0} | handles {5} | threads {6} | cpu {7:0} ms | {8}" -f $Mode, $n, ($p.PrivateMemorySize64/1MB), ($pws/1MB), ($p.WorkingSet64/1MB), $p.HandleCount, $p.Threads.Count, $p.TotalProcessorTime.TotalMilliseconds, [Map]::Read($p.Id))
}
try {
  Reading 0; $done = 0; $seen = 0; $codes = @{}
  foreach ($count in $Counts) {
    while ($done -lt $count) {
      if ($Mode -eq 'menu') {
        $sw = [Diagnostics.Stopwatch]::StartNew()
        $c = Start-Process $Cad -ArgumentList 'run', $flow, '--wait' -PassThru -WindowStyle Hidden; $null = $c.Handle
        while (-not [Map]::MenuUp() -and -not $c.HasExited -and $sw.ElapsedMilliseconds -lt 8000) { Start-Sleep -Milliseconds 20 }
        if ([Map]::MenuUp()) { $seen++; if ($done -eq 0) { Write-Host "menu up after $($sw.ElapsedMilliseconds) ms" }; Start-Sleep -Milliseconds 250; [Map]::Key(10) }
        if (-not $c.WaitForExit(15000)) { & $Cad status; & $Cad history --limit 5; throw "menu $done stuck: up $([Map]::MenuUp()), cad still running" }
        while ([Map]::MenuUp() -and $sw.ElapsedMilliseconds -lt 20000) { Start-Sleep -Milliseconds 20 }
        $code = $c.ExitCode
      } else { & $Cad run $flow --wait | Out-Null; $code = $LASTEXITCODE; if ($Mode -eq 'popup') { Start-Sleep -Milliseconds 1500 } }
      $codes["$code"]++; $done++
    }
    Write-Host "runs $done, menus seen $seen, exit codes $($codes | ConvertTo-Json -Compress)"
    Reading $done
  }
} finally { if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force }; Get-Content "$env:LOCALAPPDATA\CtrlAltDaze\logs\*" -Tail 8 -ErrorAction SilentlyContinue }

$trims = @(Get-Content "$env:LOCALAPPDATA\CtrlAltDaze\logs\*" | Select-String 'TMP trim (\w+) ([\d.,]+)' | ForEach-Object { [double]$_.Matches[0].Groups[2].Value }) | Sort-Object
if ($trims) { Write-Host "RESULT trims $($trims.Count), median $($trims[[int]($trims.Count/2)]) ms, worst $($trims[-1]) ms" }
