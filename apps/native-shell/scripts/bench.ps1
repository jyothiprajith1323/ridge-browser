<#
Memory, processor, input/output and startup measurements of the native prototype against Microsoft
Edge. Run with PowerShell 7 as a STANDARD user on an isolated Windows test desktop, such as Windows
Sandbox, with prebuilt binaries. It installs nothing, changes no setting, sends no keys and stops only
processes it started. Leave the desktop alone while it runs.

    pwsh -File bench.ps1 -BinDir C:\RidgeRun\bin -Scenario tabs -TabCounts 1,2,5
    pwsh -File bench.ps1 -BinDir C:\RidgeRun\bin -Scenario idle,window -Runs 10
    pwsh -File bench.ps1 -Scenario tabs -PlanOnly        prints the number of runs and stops

-BinDir holds Preflight\ and Bench\, each a `dotnet publish -c Release -r win-x64 --self-contained` output.

Scenarios (each launch is new, with a new empty profile on both sides):
  tabs       1, 2, 5, 10 and 20 loaded pages, the first one selected
  inactive   10 loaded pages, 9 of them never selected, sampled again after two more minutes
  window     2 loaded pages: settled, minimised, restored
  idle       2 loaded pages, one row for each minute of continuous idle
  churn      1 loaded page, then a second page opened and closed again and again
  unstarted  Ridge only: 10 tabs with 1 started. A record of what an unstarted tab costs, not a comparison
  sleeping   Ridge only: 10 loaded pages, sampled awake and again with 9 of them asleep. The program asks for
             sleep at once; the application waits 15 minutes. Edge offers no way to ask, so no comparison
  opening    1 loaded page in four programs: Ridge before a change, Ridge, a Rust window and Edge. Only on
             request: it needs Before\ (an earlier Bench build) and Native\ (experiments/native-window) in -BinDir
  settling   1 loaded page in Ridge and Edge, looked at 15, 30, 35, 45, 60, 120 and 180 s after it is drawn.
             Shows how long each side stays busy after opening. Only on request. It runs before every other
             scenario and never reads Edge through accessibility
  resting10, resting20
             10 or 20 tabs in six ways, on one timetable: Ridge with every page awake, all but one asleep, all
             but one unloaded, and only one ever started; Edge with every page, and Edge with one page. Only on
             request. Compare rows with the same pages_live: awake and asleep with edge-all, unloaded and lazy
             with edge-one. Use -Runs 6, or a multiple, for a balanced order. One of them takes about an hour
             with 6 runs, and sandbox-run.ps1 stops after 90 minutes, so give each its own Sandbox session.
             Unloading needs a Bench build with `--unload N` (seconds after the last page, as `--sleep N`), which
             prints the mark `unloaded`. An older build answers `badarguments` and those rows are not complete
  starting   Ridge only: 1 loaded page with `--watch`, which makes the program record what it did itself while
             it started. Only on request, and never compared: watching adds work. Its marks go to
             bench-starting.csv. Values add up from the start, so subtract one moment from the next; a missing
             priority is 0. bench\Ridge.Shell.Bench\Watch.cs says what each one is

One outside signal says "ready", for every program: ready_ms, when the page's colour is found in the window's
own picture in two looks in a row. Each program is looked at the same way. A program's own marks (all_loaded_ms)
are kept as a record and are never compared. Every sample is timed from first_shown_ms.
  quiet_ms   when the program's processes first used under 5% of one core, and none came or went, between two
             looks about five seconds apart. Blank when that was not seen. It never decides when to sample.
             It moves in steps of five seconds: a program that is busy at any time in the first five seconds
             after its page is drawn gets about 5 s more, however short the work was

What makes the comparison fair, and where it is not:
  - Both sides load the same files, are timed by the same two outside milestones (a window exists; the
    page's colour is drawn) and are sampled the same time after the second. The order alternates.
  - Ridge serves the files from its own process; Edge reads them as file: addresses. Ridge gives each
    page its own host. Edge may put file: pages in fewer renderers, so `renderers` is recorded.
  - all_loaded_ms is Ridge's own clock. Edge has no equal signal, so it is never compared. Edge's page
    count is read from its tab titles after the last sample, because accessibility changes the numbers.
  - Closing a tab is not a Ridge feature: the bench program disposes the view. In Edge the page closes
    itself. The short-lived msedge.exe that hands Edge each new page is not counted.
  - working_set_mib counts shared pages once per process. private_mib does not.
  - io_*_mib is every read and write the processes asked for, pipes and cache hits included. It is not
    physical disk traffic, which needs an administrator to trace. A process that starts and ends between
    two samples, up to five seconds apart, is missed. During a block of churn cycles there is no sample,
    so churn's processor and io numbers leave out pages that came and went. Use its memory numbers.
  - disk_*_mib_phase is what the whole machine's disks moved in the phase, every program included. Blank
    when a standard user may not read the counters.
  - cpu_ms_phase of the first phase holds the end of starting up. It is not an idle figure; see `settling`.
  - Nothing here trims a working set. Only `sleeping` and `resting*` ask an engine to use less memory, with the
    same call as the application, and they measure exactly that.

Raw rows are added to bench-raw.csv after every launch. Warm-ups are kept as run 0, and tried up to three
times until the page is drawn. Rows that are not complete are kept, counted in the summary as excluded, and never averaged.
Exit codes: 0 complete, 2 blocked (nothing measured), 3 stopped early or some rows not complete.
#>
param(
    [string]$BinDir = "",
    [string]$Results = "bench-results",
    [string[]]$Scenario = @("tabs", "inactive", "window", "idle", "churn", "unstarted", "sleeping"),
    [string[]]$TabCounts = @("1", "2", "5", "10", "20"),
    [ValidateRange(5, 50)][int]$Runs = 5,
    # Below this much free memory Windows starts trimming processes, and the numbers stop meaning anything.
    [ValidateRange(200, 65536)][int]$FloorMiB = 600,
    [ValidateRange(10, 600)][int]$SettleSeconds = 30,
    [ValidateRange(1, 60)][int]$IdleMinutes = 5,
    [ValidateRange(5, 60)][int]$Cycles = 20,
    [switch]$PlanOnly
)
$ErrorActionPreference = "Stop"

# With -File, a list arrives as one string.
$Scenario = @($Scenario | ForEach-Object { $_ -split "," } | ForEach-Object { $_.Trim() } | Where-Object { $_ } | Select-Object -Unique)
$counts = @($TabCounts | ForEach-Object { $_ -split "," } | ForEach-Object { [int]$_ } | Sort-Object -Unique)
# The order they run in. settling is first, before anything has read Edge through accessibility.
$known = "settling", "tabs", "inactive", "window", "idle", "churn", "unstarted", "sleeping", "opening", "resting10", "resting20", "starting"
foreach ($name in $Scenario) { if ($name -notin $known) { throw "unknown scenario '$name'; choose from: $($known -join ', ')" } }
if (-not $counts.Count -or @($counts | Where-Object { $_ -lt 1 -or $_ -gt 50 }).Count) { throw "-TabCounts must be from 1 to 50" }
if ($Cycles % 5) { throw "-Cycles must be a multiple of 5" }

$block = 5; $holdSeconds = 3; $periodSeconds = 6; $restSeconds = 25
$quietSeconds = $SettleSeconds + 15 # from the first page to the first churn cycle, with the settled sample inside
$enoughForP95 = 20
$needed = 5
$both = @("ridge", "edge")
$resting = "ridge-awake", "ridge-asleep", "ridge-unloaded", "ridge-lazy", "edge-all", "edge-one"
$own = "ridge", "before", "native", "ridge-awake", "ridge-asleep", "ridge-unloaded", "ridge-lazy" # programs that print their own marks
$fourOrders = @((0, 1, 3, 2), (1, 2, 0, 3), (2, 3, 1, 0), (3, 0, 2, 1))
$sixOrder = 0, 1, 5, 2, 4, 3 # moved on by one each run: over six runs each takes each place and follows each other one once
$ages = 15, 30, 35, 45, 60, 120, 180 # seconds after the page is drawn, for settling

# Pages a program opens at the start. Two of the resting ones open a single page.
function Load-Of($c, [string]$kind) { if ($kind -in "ridge-lazy", "edge-one") { 1 } else { $c.load } }

function Condition([string]$scenario, [string]$condition, [int]$tabs, [int]$load, [string[]]$kinds, [int]$seconds, [int]$churn = 0) {
    [pscustomobject]@{ scenario = $scenario; condition = $condition; tabs = $tabs; load = $load; churn = $churn; kinds = $kinds; seconds = $seconds }
}
$plan = @(foreach ($name in $known) {
    if ($name -notin $Scenario) { continue }
    switch ($name) {
        "tabs" { foreach ($n in $counts) { Condition "tabs" "$n loaded" $n $n $both $SettleSeconds } }
        "inactive" { Condition "inactive" "10 loaded, 9 inactive" 10 10 $both ($SettleSeconds + 120) }
        "window" { Condition "window" "2 loaded" 2 2 $both ($SettleSeconds + 60) }
        "idle" { Condition "idle" "2 loaded" 2 2 $both ($SettleSeconds + 60 * $IdleMinutes) }
        "churn" { Condition "churn" "1 loaded, $Cycles cycles" (1 + $Cycles) 1 $both ($SettleSeconds + 15 + $Cycles * $periodSeconds + $Cycles / $block * $restSeconds) $Cycles }
        "unstarted" { Condition "unstarted" "10 tabs, 1 started" 10 1 @("ridge") $SettleSeconds }
        "sleeping" { Condition "sleeping" "10 loaded, 9 put to sleep" 10 10 @("ridge") (2 * $SettleSeconds + 15) }
        "opening" { Condition "opening" "1 loaded" 1 1 @("before", "ridge", "native", "edge") $SettleSeconds }
        "settling" { Condition "settling" "1 loaded" 1 1 $both $ages[-1] }
        "resting10" { Condition "resting10" "10 tabs" 10 10 $resting ($quietSeconds + $SettleSeconds) }
        "resting20" { Condition "resting20" "20 tabs" 20 20 $resting ($quietSeconds + $SettleSeconds) }
        "starting" { Condition "starting" "1 loaded, watched" 1 1 @("ridge") $SettleSeconds }
    }
})
$warmKinds = @(if ("opening" -in $Scenario) { "before", "native" }) + $both
$launches = 0; $waiting = 0
foreach ($c in $plan) { $launches += $Runs * $c.kinds.Count; $waiting += $Runs * $c.kinds.Count * $c.seconds }
Write-Host "Expected: $launches measured launches ($Runs for each condition and browser) and $($warmKinds.Count) uncounted warm-ups."
Write-Host "At least $([Math]::Ceiling($waiting / 60)) minutes of fixed waiting, plus the time to start and close each launch."
foreach ($c in $plan) { Write-Host "  $($c.scenario): $($c.condition), $($c.kinds -join ' and '), $Runs each" }
if ($PlanOnly) { exit 0 }

if (-not $BinDir) { throw "-BinDir is needed: bench.ps1 builds nothing" }
$BinDir = (Resolve-Path $BinDir).Path
$preflightExe = Join-Path $BinDir "Preflight\Ridge.Preflight.exe"
$benchExe = Join-Path $BinDir "Bench\Ridge.Shell.Bench.exe"
$exes = @{ ridge = $benchExe; before = Join-Path $BinDir "Before\Ridge.Shell.Bench.exe"; native = Join-Path $BinDir "Native\ridge-native-window.exe" }
foreach ($kind in $resting) { if ($kind -in $own) { $exes[$kind] = $benchExe } }
$wanted = @($preflightExe, $benchExe) + @(if ("opening" -in $Scenario) { $exes.before, $exes.native })
foreach ($file in $wanted) { if (-not (Test-Path $file)) { throw "-BinDir has no $(Split-Path $file -Leaf)" } }
$Results = (New-Item -ItemType Directory -Force $Results).FullName
$raw = Join-Path $Results "bench-raw.csv"
if (Test-Path $raw) { throw "the results folder already has rows; choose another -Results" }

$preflight = @(& $preflightExe)
$preflight | Set-Content (Join-Path $Results "preflight.txt")
if (-not ($preflight -contains "live-verification: eligible")) {
    Write-Host "BLOCKED: this session cannot run the prototype. Nothing was measured."
    exit 2
}
$edge = @("${env:ProgramFiles(x86)}", $env:ProgramFiles) | ForEach-Object { Join-Path $_ "Microsoft/Edge/Application/msedge.exe" } |
    Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $edge) { Write-Host "BLOCKED: Edge was not found. Nothing was measured."; exit 2 }

Add-Type -AssemblyName System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class Win {
  [StructLayout(LayoutKind.Sequential)] public struct Rect { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out Rect r);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int how);
  [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
}
"@
[Win]::SetProcessDPIAware() | Out-Null

function Free { [int][Math]::Round((Get-CimInstance Win32_OperatingSystem -Property FreePhysicalMemory).FreePhysicalMemory / 1KB) }
function Until([scriptblock]$what, [int]$seconds, [int]$every) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    while ($clock.Elapsed.TotalSeconds -lt $seconds) { if (& $what) { return $true }; Start-Sleep -Milliseconds $every }
    [bool](& $what)
}
# Only messages written here reach the results. Any other error is named by type: its text could hold a path.
function Stop-Launch([string]$why) { throw [System.OperationCanceledException]::new($why) }

@("runs=$Runs settle_s=$SettleSeconds floor_mib=$FloorMiB idle_minutes=$IdleMinutes cycles=$Cycles"
  "scenarios=$($Scenario -join ',') tab_counts=$($counts -join ',')"
  "edge=$((Get-Item $edge).VersionInfo.ProductVersion)"
  @($preflight | Where-Object { $_ -match '^(os|dotnet-runtime|webview2-runtime|webview2-sdk): ' })
  "logical_processors=$([Environment]::ProcessorCount)"
  "memory_mib=$([int]((Get-CimInstance Win32_OperatingSystem).TotalVisibleMemorySize / 1KB)) free_mib=$(Free)"
) | Set-Content (Join-Path $Results "bench-setup.txt")

# The same files for both sides. The script in each page does nothing unless the address ends in #close,
# which only Edge's churn uses: Ridge is given the same bytes and an address without it.
$fixtures = Join-Path ([IO.Path]::GetTempPath()) "ridge-bench-pages-$([guid]::NewGuid().ToString('N'))"
$most = [Math]::Max(1, ($plan | Measure-Object tabs -Maximum).Maximum)
foreach ($n in 1..$most) {
    $folder = (New-Item -ItemType Directory -Force (Join-Path $fixtures "tab$n")).FullName
    Set-Content (Join-Path $folder "style.css") @'
:root { color-scheme: dark; }
body { margin: 0; background: #17181b; color: #ece9e2; font: 16px/1.5 "Segoe UI", sans-serif; }
main { max-width: 34rem; margin: 0 auto; padding: 3rem 1.5rem; }
'@
    Set-Content (Join-Path $folder "index.html") @"
<!doctype html>
<html lang="en">
<head>
  <meta charset="utf-8">
  <meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'self'; script-src 'unsafe-inline'; form-action 'none'; base-uri 'none'">
  <title>Bench page $n</title>
  <link rel="stylesheet" href="style.css">
  <script>if (location.hash === '#close') setTimeout(() => window.close(), $($holdSeconds * 1000));</script>
</head>
<body><main><h1>Bench page $n</h1><p>A synthetic page. Nothing here comes from a network.</p></main></body>
</html>
"@
}
function Page([int]$n) { ([Uri](Join-Path $fixtures "tab$n/index.html")).AbsoluteUri }

# One look at the launch's process tree. Each process is known by id and start time, because Windows
# reuses ids and never clears a parent id. The last totals of a process that has ended are kept.
function Observe($launch) {
    $all = @(Get-CimInstance Win32_Process -Property ProcessId, ParentProcessId, CreationDate, KernelModeTime, UserModeTime, ReadTransferCount, WriteTransferCount, CommandLine, Name)
    $children = @{}
    $queue = [System.Collections.Generic.Queue[object]]::new()
    foreach ($q in $all) {
        if (-not $children.ContainsKey([int]$q.ParentProcessId)) { $children[[int]$q.ParentProcessId] = [System.Collections.Generic.List[object]]::new() }
        $children[[int]$q.ParentProcessId].Add($q)
        # Start from the first process and from every known one, so a child outliving its parent stays.
        if (([int]$q.ProcessId -eq $launch.process.Id -and -not $launch.process.HasExited) -or
            $launch.seen.ContainsKey("$($q.ProcessId)/$($q.CreationDate.Ticks)")) { $queue.Enqueue($q) }
    }
    $live = @{}
    while ($queue.Count) {
        $q = $queue.Dequeue()
        if ($live.ContainsKey([int]$q.ProcessId)) { continue }
        $live[[int]$q.ProcessId] = $q
        $launch.seen["$($q.ProcessId)/$($q.CreationDate.Ticks)"] = [pscustomobject]@{
            id = [int]$q.ProcessId; ticks = $q.CreationDate.Ticks
            cpu = ([double]$q.KernelModeTime + [double]$q.UserModeTime) / 10000
            read = [double]$q.ReadTransferCount; write = [double]$q.WriteTransferCount
        }
        if ($children.ContainsKey([int]$q.ProcessId)) {
            foreach ($child in $children[[int]$q.ProcessId]) { if ($child.CreationDate -ge $q.CreationDate) { $queue.Enqueue($child) } }
        }
    }
    $launch.live = $live
    $launch.phasePeak = [Math]::Max([int]$launch.phasePeak, [int]$live.Count)
    # The first quiet stretch after opening: see quiet_ms at the top.
    $now = [double]$launch.watch.ElapsedMilliseconds
    $cpu = Total $launch "cpu"
    $set = @($live.Values | ForEach-Object { "$($_.ProcessId)/$($_.CreationDate.Ticks)" } | Sort-Object) -join " "
    $last = $launch.look
    if ($last -and -not $launch.finishing -and "$($launch.quiet)" -eq "" -and $now - $last.at -ge 4000 -and
        $set -eq $last.set -and ($cpu - $last.cpu) / ($now - $last.at) -lt 0.05) { $launch.quiet = [int]$last.at }
    $launch.look = @{ at = $now; cpu = $cpu; set = $set }
}
function Total($launch, [string]$what) { [double]($launch.seen.Values | Measure-Object $what -Sum).Sum }

# Wait while looking every five seconds, so that a process ending meanwhile is still counted.
function Rest($launch, [double]$seconds) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    while (($left = $seconds - $clock.Elapsed.TotalSeconds) -gt 0) {
        Start-Sleep -Milliseconds ([int](1000 * [Math]::Min(5.0, $left)))
        Observe $launch
        if ($launch.process.HasExited) { Stop-Launch "the program ended by itself" }
    }
}
# Wait until so many seconds after the page was drawn.
function Rest-Until($launch, [double]$seconds) { Rest $launch ($seconds - ($launch.watch.ElapsedMilliseconds - $launch.shown) / 1000.0) }
# What the whole machine's disks have moved since it started. Null when this user may not read it.
function Disk {
    if ($script:noDisk) { return $null }
    try {
        $d = Get-CimInstance Win32_PerfRawData_PerfDisk_PhysicalDisk -Filter "Name='_Total'" -Property DiskReadBytesPersec, DiskWriteBytesPersec -ErrorAction Stop
        if ($d) { return @{ read = [double]$d.DiskReadBytesPersec; write = [double]$d.DiskWriteBytesPersec } }
    } catch { }
    $script:noDisk = $true
    $null
}
function Begin-Phase($launch) {
    $launch.phasePeak = 0
    $launch.phaseDisk = Disk
    Observe $launch
    $launch.phaseClock = [Diagnostics.Stopwatch]::StartNew()
    $launch.phaseCpu = Total $launch "cpu"
    $launch.phaseRead = Total $launch "read"
    $launch.phaseWrite = Total $launch "write"
    $launch.phaseSeen = @($launch.seen.Keys)
    $launch.phaseLive = @($launch.live.Values | ForEach-Object { "$($_.ProcessId)/$($_.CreationDate.Ticks)" })
    if ("$($launch.openCpu)" -eq "") { $launch.openCpu = [Math]::Round($launch.phaseCpu) }
}

# What each process is for, as "name=count/private MiB". Only the engine's own fixed type names are kept,
# never the rest of a command line.
function Kinds($launch, $processes) {
    $memory = @{}; foreach ($q in $processes) { $memory[[int]$q.Id] = [double]$q.PrivateMemorySize64 }
    $count = @{}; $sum = @{}
    foreach ($q in $launch.live.Values) {
        $line = "$($q.CommandLine)"
        $name = if ($line -cmatch '--utility-sub-type=([A-Za-z0-9_.]+)') { "utility:$($Matches[1])" }
            elseif ($line -match '--type=renderer' -and $line -match '--extension-process') { "extension-renderer" }
            elseif ($line -cmatch '--type=([a-z-]+)') { $Matches[1] }
            elseif (-not $line) { "unknown" }
            elseif ($q.Name -in "msedge.exe", "msedgewebview2.exe") { "browser" }
            else { "host" }
        $count[$name] = 1 + [int]$count[$name]
        $sum[$name] = [double]$sum[$name] + [double]$memory[[int]$q.ProcessId]
    }
    @($count.Keys | Sort-Object | ForEach-Object { "$_=$($count[$_])/$([Math]::Round($sum[$_] / 1MB, 1))" }) -join " "
}

# Every row has the same columns, whatever happened, so that rows can always be added to the same file.
function New-Row($c, [string]$kind, [int]$run, [int]$order, [string]$phase) {
    [pscustomobject][ordered]@{
        run = $run; order = $order; scenario = $c.scenario; condition = $c.condition; kind = $kind; phase = $phase
        complete = $false; note = ""; tabs = $c.tabs; pages_requested = Load-Of $c $kind; pages_loaded = ""; pages_evidence = ""
        window_ms = ""; first_shown_ms = ""; all_loaded_ms = ""; restore_ms = ""; phase_s = ""
        cpu_ms_total = ""; cpu_ms_phase = ""; cpu_pct_of_one_core = ""
        window_gone_ms = ""; exited_ms = ""
        private_mib = ""; working_set_mib = ""; private_growth_mib = ""; processes = ""; renderers = ""
        io_read_mib = ""; io_write_mib = ""; free_mib_at_start = ""; free_mib = ""; other_engine_processes_at_start = ""
        # Added after run 15, last, so that earlier files still line up. pages_live: pages that exist at the
        # sample, asleep ones included. sample_s: from the launch to the sample.
        ready_ms = ""; quiet_ms = ""; sample_s = ""; pages_live = ""; pages_asleep = ""; cpu_ms_open = ""
        io_read_mib_phase = ""; io_write_mib_phase = ""; disk_read_mib_phase = ""; disk_write_mib_phase = ""
        processes_started = ""; processes_ended = ""; processes_peak = ""; process_kinds = ""
        # How often this session had read Edge through accessibility before the launch.
        accessibility_reads_before = ""; last_colour = ""; window_replaced = ""
    }
}
function End-Phase($launch, $c, [string]$kind, [int]$run, [int]$order, [string]$phase) {
    Observe $launch
    $seconds = $launch.phaseClock.Elapsed.TotalSeconds
    $sampled = $launch.watch.Elapsed.TotalSeconds
    $processes = @(Get-Process -Id @($launch.live.Keys) -ErrorAction SilentlyContinue)
    $row = New-Row $c $kind $run $order $phase
    $row.window_ms = $launch.window; $row.first_shown_ms = $launch.shown
    $row.free_mib_at_start = $launch.free; $row.other_engine_processes_at_start = $launch.others
    $row.phase_s = [Math]::Round($seconds, 1)
    $cpu = Total $launch "cpu"
    $row.cpu_ms_total = [Math]::Round($cpu)
    $row.cpu_ms_phase = [Math]::Round($cpu - $launch.phaseCpu)
    $row.cpu_pct_of_one_core = [Math]::Round(($cpu - $launch.phaseCpu) / ($seconds * 10), 2)
    $row.private_mib = [Math]::Round(($processes | Measure-Object PrivateMemorySize64 -Sum).Sum / 1MB, 1)
    $row.working_set_mib = [Math]::Round(($processes | Measure-Object WorkingSet64 -Sum).Sum / 1MB, 1)
    if ($launch.rows.Count -eq 0) { $launch.firstPrivate = $row.private_mib }
    $row.private_growth_mib = [Math]::Round($row.private_mib - $launch.firstPrivate, 1)
    $row.processes = $processes.Count
    # Extension processes apart. Not a page count: engines keep spare renderers and may share one.
    $row.renderers = @($launch.live.Values | Where-Object { $_.CommandLine -match '--type=renderer' -and $_.CommandLine -notmatch '--extension-process' }).Count
    $row.io_read_mib = [Math]::Round((Total $launch "read") / 1MB, 1)
    $row.io_write_mib = [Math]::Round((Total $launch "write") / 1MB, 1)
    $row.sample_s = [Math]::Round($sampled, 1)
    $row.pages_live = $launch.pagesLive; $row.pages_asleep = $launch.pagesAsleep
    $row.cpu_ms_open = $launch.openCpu
    $row.io_read_mib_phase = [Math]::Round(((Total $launch "read") - $launch.phaseRead) / 1MB, 2)
    $row.io_write_mib_phase = [Math]::Round(((Total $launch "write") - $launch.phaseWrite) / 1MB, 2)
    $disk = Disk
    if ($disk -and $launch.phaseDisk) {
        $row.disk_read_mib_phase = [Math]::Round(($disk.read - $launch.phaseDisk.read) / 1MB, 2)
        $row.disk_write_mib_phase = [Math]::Round(($disk.write - $launch.phaseDisk.write) / 1MB, 2)
    }
    $alive = @($launch.live.Values | ForEach-Object { "$($_.ProcessId)/$($_.CreationDate.Ticks)" })
    $new = @($launch.seen.Keys | Where-Object { $_ -notin $launch.phaseSeen })
    $row.processes_started = $new.Count
    $row.processes_ended = @(@($launch.phaseLive) + $new | Where-Object { $_ -notin $alive }).Count
    $row.processes_peak = $launch.phasePeak
    $row.process_kinds = Kinds $launch $processes
    $row.free_mib = Free
    $script:lowest = [Math]::Min($script:lowest, $row.free_mib)
    $row.complete = $true
    $launch.rows.Add($row)
}

function Shown($launch) {
    $r = New-Object Win+Rect
    [Win]::GetWindowRect($launch.handle, [ref]$r) | Out-Null
    if ($r.R - $r.L -lt 100 -or $r.B - $r.T -lt 100) { $launch.colour = "window too small"; return $false }
    $bitmap = New-Object System.Drawing.Bitmap ($r.R - $r.L), ($r.B - $r.T)
    $draw = [System.Drawing.Graphics]::FromImage($bitmap)
    $dc = $draw.GetHdc()
    [Win]::PrintWindow($launch.handle, $dc, 2) | Out-Null
    $draw.ReleaseHdc($dc); $draw.Dispose()
    # Near the right edge: Ridge has its tab list on the left.
    $c = $bitmap.GetPixel([int]($bitmap.Width * 0.92), [int]($bitmap.Height / 2)); $bitmap.Dispose()
    $launch.colour = "{0:x2}{1:x2}{2:x2}" -f $c.R, $c.G, $c.B
    $c.R -eq 0x17 -and $c.G -eq 0x18 -and $c.B -eq 0x1b
}
function Marks($launch) {
    $marks = @{}
    foreach ($line in @(Get-Content $launch.output -ErrorAction SilentlyContinue)) {
        if ($line -match '^ridge-bench ([a-z]+[0-9]*)=([0-9]+)$') { $marks[$Matches[1]] = [long]$Matches[2] }
    }
    $marks
}
# Every mark of a watched launch, one to a row. The digits at the end of a name say which moment it is from.
$moments = "start", "built", "rendered", "ready", "shown", "1 s", "2 s", "3 s", "5 s", "7 s", "10 s"
function Save-Starting($launch, [int]$run, [bool]$complete) {
    $rows = foreach ($line in @(Get-Content $launch.output -ErrorAction SilentlyContinue)) {
        if ($line -match '^ridge-bench ([a-z]+)([0-9]*)=([0-9]+)$') {
            [pscustomobject][ordered]@{
                run = $run; complete = $complete; moment = if ($Matches[2]) { $moments[[int]$Matches[2]] } else { "" }
                measure = $Matches[1]; value = [long]$Matches[3]
            }
        }
    }
    if ($rows) { $rows | Export-Csv (Join-Path $Results "bench-starting.csv") -NoTypeInformation -Append }
}
function Wait-Mark($launch, [string]$name, [int]$seconds) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    while ($true) {
        $marks = Marks $launch
        if ($marks.ContainsKey($name)) { return $marks[$name] }
        foreach ($bad in "failed", "refused", "badarguments") { if ($marks.ContainsKey($bad)) { Stop-Launch "the bench program reported: $bad" } }
        if ($launch.process.HasExited) { Stop-Launch "the bench program ended by itself" }
        if ($clock.Elapsed.TotalSeconds -gt $seconds) { Stop-Launch "no '$name' within $seconds s" }
        Start-Sleep -Milliseconds 200
    }
}

function Edge-Arguments($launch, [string[]]$urls) {
    # The same as live-check.ps1: a new empty profile, InPrivate so that no system account is signed in.
    @("--user-data-dir=`"$($launch.data)`"", "--inprivate", "--no-first-run", "--no-default-browser-check", "--disable-sync",
      "--disable-features=msImplicitSignin", "--disable-background-networking", "--window-size=1100,720") + @($urls | ForEach-Object { "`"$_`"" })
}
function Start-One($launch, $c, [string]$kind) {
    $launch.free = Free
    $script:lowest = [Math]::Min($script:lowest, $launch.free)
    $launch.others = @(Get-Process msedge, msedgewebview2 -ErrorAction SilentlyContinue).Count
    $load = Load-Of $c $kind
    $launch.pagesLive = $load; $launch.pagesAsleep = 0
    $launch.accessibility = $script:accessibilityReads
    if ($kind -in $own) {
        $list = @("`"$fixtures`"", "--tabs", $c.tabs, "--load", $load)
        if ($c.churn) { $list += "--churn", $c.churn, "--block", $block, "--delay", $quietSeconds,"--hold", $holdSeconds, "--period", $periodSeconds, "--rest", $restSeconds }
        if ($c.scenario -eq "sleeping" -or $kind -eq "ridge-asleep") { $list += "--sleep", $quietSeconds }
        if ($kind -eq "ridge-unloaded") { $list += "--unload", $quietSeconds }
        if ($c.scenario -eq "starting") { $list += "--watch" }
        $launch.watch = [Diagnostics.Stopwatch]::StartNew()
        $launch.process = Start-Process $exes[$kind] -PassThru -ArgumentList $list -RedirectStandardOutput $launch.output -RedirectStandardError "$($launch.output).err"
    }
    else {
        $list = Edge-Arguments $launch @(foreach ($n in 1..$load) { Page $n })
        $launch.watch = [Diagnostics.Stopwatch]::StartNew()
        $launch.process = Start-Process $edge -PassThru -ArgumentList $list
    }
    $null = $launch.process.Handle
    if (-not (Until { $launch.process.Refresh(); $launch.process.HasExited -or $launch.process.MainWindowHandle -ne 0 } 60 20) -or $launch.process.HasExited) { Stop-Launch "no window appeared" }
    $launch.window = [int]$launch.watch.ElapsedMilliseconds
    $launch.handle = $launch.process.MainWindowHandle
    # The main window is asked for again on every look: a program may show another one first. Once the page
    # is drawn it is kept, because a minimised window may no longer be reported as the main one.
    $look = {
        $launch.process.Refresh()
        if ($launch.process.HasExited) { Stop-Launch "the program ended before its page was drawn" }
        $main = $launch.process.MainWindowHandle
        if ($main -ne [IntPtr]::Zero -and $main -ne $launch.handle) { $launch.handle = $main; $launch.replaced = $true }
        Shown $launch
    }
    if (-not (Until $look 90 50)) { Stop-Launch "the page was not drawn" }
    $launch.shown = [int]$launch.watch.ElapsedMilliseconds
    # Ready: still drawn at the next look.
    Start-Sleep -Milliseconds 50
    if (-not (& $look) -and -not (Until { (& $look) -and $(Start-Sleep -Milliseconds 50; & $look) } 30 50)) { Stop-Launch "the page did not stay drawn" }
    $launch.ready = [int]$launch.watch.ElapsedMilliseconds
}

# Edge's loaded pages, from its tab titles: a tab has its page's title only once the page has loaded.
function Edge-Loaded($launch, [int]$wanted) {
    $script:accessibilityReads++
    $tab = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::ControlTypeProperty), ([System.Windows.Automation.ControlType]::TabItem)
    $script:tabCount = 0
    Until {
        try {
            $window = [System.Windows.Automation.AutomationElement]::FromHandle($launch.handle)
            $script:tabCount = @($window.FindAll([System.Windows.Automation.TreeScope]::Descendants, $tab) | Where-Object { $_.Current.Name -match 'Bench page [0-9]+' }).Count
        } catch { $script:tabCount = 0 }
        $script:tabCount -ge $wanted
    } 15 500 | Out-Null
    if ($script:tabCount) { $script:tabCount } else { "" }
}

# One page only: its title in the window title, which needs no accessibility.
function Edge-Titled($launch) {
    if (Until { $launch.process.Refresh(); $launch.process.MainWindowTitle -match "Bench page 1(?![0-9])" } 10 200) { 1 } else { "" }
}

# Edge shows the selected page's title in its window title, so a cycle can be followed without touching it.
function Edge-Cycle($launch, [int]$n) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    Start-Process $edge -ArgumentList (Edge-Arguments $launch @("$(Page $n)#close")) | Out-Null
    $title = "Bench page $n(?![0-9])"
    if (-not (Until { $launch.process.Refresh(); $launch.process.MainWindowTitle -match $title } 20 100)) { Stop-Launch "Edge did not show the new page" }
    if (-not (Until { $launch.process.Refresh(); $launch.process.MainWindowTitle -notmatch $title } 20 100)) { Stop-Launch "Edge's page did not close itself" }
    $left = $periodSeconds * 1000 - $clock.ElapsedMilliseconds
    if ($left -gt 0) { Start-Sleep -Milliseconds $left }
}

function Close-One($launch) {
    $said = ""
    if (-not $launch.process) { return $said }
    $launch.finishing = $true
    if (-not $launch.process.HasExited) {
        try { Observe $launch } catch { $said = "the last look at the processes failed" }
        $launch.process.Refresh()
        $clock = [Diagnostics.Stopwatch]::StartNew()
        $launch.process.CloseMainWindow() | Out-Null
        # What a person sees, then what is really finished.
        if ($launch.handle -ne [IntPtr]::Zero -and (Until { -not [Win]::IsWindowVisible($launch.handle) } 30 10)) { $launch.gone = [int]$clock.ElapsedMilliseconds }
        if ($launch.process.WaitForExit(30000)) { $launch.exited = [int]$clock.ElapsedMilliseconds } else { $said = "did not close when asked" }
    }
    # Anything of this launch still running would be measured, or compete, in the next one. Only processes
    # seen in this tree, with the same start time, are stopped.
    $own = { @(foreach ($s in $launch.seen.Values) {
        $q = Get-Process -Id $s.id -ErrorAction SilentlyContinue
        if ($q) { try { if ([Math]::Abs($q.StartTime.Ticks - $s.ticks) -lt 10000) { $q } } catch { } }
    }) }
    if (-not (Until { (& $own).Count -eq 0 } 10 500)) {
        $left = @(& $own)
        $left | Stop-Process -Force -ErrorAction SilentlyContinue
        $said = (@($said, "$($left.Count) process(es) stopped after closing") | Where-Object { $_ }) -join "; "
    }
    $said
}

function Measure-Launch($c, [string]$kind, [int]$run, [int]$order) {
    $id = [guid]::NewGuid().ToString('N')
    $temp = [IO.Path]::GetTempPath()
    $launch = @{
        process = $null; handle = [IntPtr]::Zero; seen = @{}; live = @{}; rows = [System.Collections.Generic.List[object]]::new()
        output = Join-Path $temp "ridge-bench-out-$id.txt"; data = Join-Path $temp "ridge-bench-edge-$id"
        window = ""; shown = ""; gone = ""; exited = ""; free = ""; others = ""; watch = $null; phaseClock = $null; phaseCpu = 0.0; firstPrivate = 0.0
        ready = ""; quiet = ""; look = $null; finishing = $false; openCpu = ""; colour = ""; replaced = $false; accessibility = 0
        phasePeak = 0; phaseRead = 0.0; phaseWrite = 0.0; phaseDisk = $null; phaseSeen = @(); phaseLive = @(); pagesLive = ""; pagesAsleep = ""
    }
    $why = ""; $allLoaded = ""; $loaded = ""; $evidence = ""
    $at = @($c, $kind, $run, $order)
    $isEdge = $kind -like "edge*"; $load = Load-Of $c $kind
    $script:drawn = $false
    try {
        Start-One $launch $c $kind
        $script:drawn = $true
        Begin-Phase $launch
        Rest $launch $(if ($c.scenario -eq "settling") { [Math]::Max(1.0, $ages[0] - ($launch.watch.ElapsedMilliseconds - $launch.shown) / 1000.0) } else { $SettleSeconds })
        if ($kind -in $own) {
            # Normally long past. When it is not, the sample waits for every page, and phase_s shows it.
            $allLoaded = Wait-Mark $launch "allloaded" 120
            $loaded = $load; $evidence = "the program's own tab gates"
        }
        End-Phase $launch @at $(if ($c.scenario -eq "settling") { "$($ages[0]) s after drawn" } else { "settled" })
        switch ($c.scenario) {
            "inactive" { Begin-Phase $launch; Rest $launch 120; End-Phase $launch @at "after 2 more minutes" }
            "idle" { foreach ($minute in 1..$IdleMinutes) { Begin-Phase $launch; Rest $launch 60; End-Phase $launch @at "idle minute $minute" } }
            "starting" { Wait-Mark $launch "watched" 60 | Out-Null }
            "settling" { foreach ($age in $ages[1..($ages.Count - 1)]) { Begin-Phase $launch; Rest-Until $launch $age; End-Phase $launch @at "$age s after drawn" } }
            { $_ -like "resting*" } {
                # Every program waits the same time, and only some then change. The change itself is not
                # inside a phase: the next one begins when the program says it is done.
                Rest-Until $launch $quietSeconds
                if ($kind -eq "ridge-asleep") { Wait-Mark $launch "asleep" 120 | Out-Null; $launch.pagesAsleep = $load - 1 }
                if ($kind -eq "ridge-unloaded") { Wait-Mark $launch "unloaded" 120 | Out-Null; $launch.pagesLive = 1 }
                Begin-Phase $launch; Rest $launch $SettleSeconds; End-Phase $launch @at "after the change"
            }
            "sleeping" { Wait-Mark $launch "asleep" ($quietSeconds + 60) | Out-Null; $launch.pagesAsleep = $c.load - 1; Begin-Phase $launch; Rest $launch $SettleSeconds; End-Phase $launch @at "9 asleep" }
            "window" {
                [Win]::ShowWindow($launch.handle, 6) | Out-Null
                if (-not (Until { [Win]::IsIconic($launch.handle) } 10 50)) { Stop-Launch "the window did not minimise" }
                Begin-Phase $launch; Rest $launch 30; End-Phase $launch @at "minimised"
                $restoring = [Diagnostics.Stopwatch]::StartNew()
                [Win]::ShowWindow($launch.handle, 9) | Out-Null
                if (-not (Until { -not [Win]::IsIconic($launch.handle) -and (Shown $launch) } 30 20)) { Stop-Launch "the page was not drawn after restoring" }
                $drawn = [int]$restoring.ElapsedMilliseconds
                Begin-Phase $launch; Rest $launch 30; End-Phase $launch @at "restored"
                $launch.rows[$launch.rows.Count - 1].restore_ms = $drawn
            }
            "churn" {
                Begin-Phase $launch
                # The bench program keeps its own time: its first cycle comes $quietSeconds after the page,
                # and $restSeconds pass between blocks. Edge is given exactly the same pauses, because a
                # longer one would let a browser give more memory back.
                $next = $launch.shown + 1000 * $quietSeconds
                for ($cycle = $block; $cycle -le $c.churn; $cycle += $block) {
                    if ($kind -in $own) { Wait-Mark $launch "cycle$cycle" ($quietSeconds + $restSeconds + $block * ($periodSeconds + 30)) | Out-Null }
                    else {
                        $pause = $next - $launch.watch.ElapsedMilliseconds
                        if ($pause -gt 0) { Start-Sleep -Milliseconds $pause }
                        foreach ($n in ($cycle - $block + 1)..$cycle) { Edge-Cycle $launch ($c.load + $n) }
                        $next = $launch.watch.ElapsedMilliseconds + 1000 * $restSeconds
                    }
                    Rest $launch 10
                    End-Phase $launch @at "after $cycle cycles"
                    Begin-Phase $launch
                }
            }
        }
        $launch.finishing = $true
        if ($isEdge -and $c.scenario -in "warm-up", "settling") {
            $loaded = Edge-Titled $launch
            $evidence = if ("$loaded") { "window title, after the last sample" } else { "window title not readable" }
        }
        elseif ($isEdge) {
            $loaded = Edge-Loaded $launch $load
            $evidence = if ("$loaded") { "tab titles, after the last sample" } else { "tab titles not readable" }
            if ("$loaded" -and $loaded -ne $load) { Stop-Launch "Edge had $loaded pages, not $load" }
        }
    }
    catch [System.OperationCanceledException] { $why = $_.Exception.Message }
    catch { $why = "error: $($_.Exception.GetType().Name)" }
    finally {
        $closing = try { Close-One $launch } catch { "closing failed: $($_.Exception.GetType().Name)" }
        # Rows already taken are kept. A launch that failed has a row of its own that says why.
        if ($why) {
            $row = New-Row $c $kind $run $order "failed"
            $row.window_ms = $launch.window; $row.first_shown_ms = $launch.shown; $row.free_mib_at_start = $launch.free
            $row.other_engine_processes_at_start = $launch.others
            # What it was doing when it was given up: work, or waiting.
            if ($launch.live.Count) {
                $row.cpu_ms_total = [Math]::Round((Total $launch "cpu")); $row.processes = $launch.live.Count
                $row.io_read_mib = [Math]::Round((Total $launch "read") / 1MB, 1); $row.io_write_mib = [Math]::Round((Total $launch "write") / 1MB, 1)
            }
            $launch.rows.Add($row)
            $script:incomplete = $true
        }
        foreach ($row in $launch.rows) {
            $row.ready_ms = $launch.ready; $row.quiet_ms = $launch.quiet
            $row.accessibility_reads_before = $launch.accessibility; $row.last_colour = $launch.colour; $row.window_replaced = $launch.replaced
            $row.window_gone_ms = $launch.gone; $row.exited_ms = $launch.exited
            $row.all_loaded_ms = $allLoaded; $row.pages_loaded = $loaded; $row.pages_evidence = $evidence
            $row.note = (@($why, $closing) | Where-Object { $_ }) -join "; "
            if ($why -like "Edge had *") { $row.complete = $false }
        }
        if ($launch.rows.Count) { $launch.rows | Export-Csv $raw -NoTypeInformation -Append }
        if ($c.scenario -eq "starting") { Save-Starting $launch $run (-not $why) }
        Remove-Item $launch.output, "$($launch.output).err" -ErrorAction SilentlyContinue
        if (Test-Path $launch.data) { Start-Sleep 2; Remove-Item -Recurse -Force $launch.data -ErrorAction SilentlyContinue }
    }
    Write-Host "  $kind, run ${run}: $(if ($why) { "NOT COMPLETE, $why" } else { "drawn after $($launch.shown) ms, $($launch.rows[$launch.rows.Count - 1].private_mib) MiB private, $($launch.rows[$launch.rows.Count - 1].processes) processes" })"
}

$script:incomplete = $false
$script:lowest = [int]::MaxValue
$script:accessibilityReads = 0
$script:noDisk = $false
$script:drawn = $false
$stopped = $false
try {
    Write-Host "Warm-ups, kept as run 0 and not summarised"
    $warm = Condition "warm-up" "1 loaded" 1 1 $both $SettleSeconds
    # A program that never drew its page is not warm. The order column of run 0 is the try.
    foreach ($kind in $warmKinds) { foreach ($try in 1..3) { Measure-Launch $warm $kind 0 $try; if ($script:drawn) { break } } }
    $script:incomplete = $false # a warm-up that failed is in the raw rows; the measured runs decide

    $tooMany = $false # set when a tab count used too much memory: higher counts are not tried
    foreach ($c in $plan) {
        if ($c.scenario -eq "tabs" -and $tooMany) {
            $row = New-Row $c "none" 0 0 "not run"
            $row.note = "a lower tab count reached the memory floor of $FloorMiB MiB"
            $row | Export-Csv $raw -NoTypeInformation -Append
            continue
        }
        Write-Host "$($c.scenario): $($c.condition)"
        foreach ($run in 1..$Runs) {
            $script:lowest = Free
            if ($script:lowest -ge $FloorMiB) {
                # Ridge first in odd runs, Edge first in even ones. A round is always finished, so that both
                # sides have the same number of launches.
                $order = [string[]]$c.kinds.Clone()
                if ($run % 2 -eq 0) { [array]::Reverse($order) }
                # With four: over every four runs each takes each place once and follows each other one once.
                if ($order.Count -eq 4) { $order = [string[]]@($fourOrders[($run - 1) % 4] | ForEach-Object { $c.kinds[$_] }) }
                if ($order.Count -eq 6) { $order = [string[]]@($sixOrder | ForEach-Object { $c.kinds[($_ + $run - 1) % 6] }) }
                foreach ($i in 0..($order.Count - 1)) { Measure-Launch $c $order[$i] $run ($i + 1) }
            }
            if ($script:lowest -lt $FloorMiB) {
                $row = New-Row $c "none" $run 0 "stopped"
                $row.free_mib = $script:lowest
                $row.note = "free memory fell to $($script:lowest) MiB, below the floor of $FloorMiB MiB; no further runs of this condition"
                $row | Export-Csv $raw -NoTypeInformation -Append
                Write-Host "  STOPPED: $($row.note)"
                $stopped = $true
                if ($c.scenario -eq "tabs") { $tooMany = $true }
                break
            }
        }
    }
}
finally {
    Remove-Item -Recurse -Force $fixtures -ErrorAction SilentlyContinue
    if (Test-Path $raw) {
        # Built from the file, so an interrupted run is summarised from what it kept.
        $rows = @(Import-Csv $raw | Where-Object { [int]$_.run -gt 0 -and $_.kind -ne "none" })
        $measures = "window_ms", "first_shown_ms", "window_gone_ms", "exited_ms", "restore_ms", "cpu_ms_total", "cpu_ms_phase", "cpu_pct_of_one_core", "private_mib",
            "private_growth_mib", "working_set_mib", "io_read_mib", "io_write_mib", "processes", "renderers",
            "ready_ms", "quiet_ms", "sample_s", "pages_live", "cpu_ms_open", "io_read_mib_phase", "io_write_mib_phase", "disk_read_mib_phase", "disk_write_mib_phase",
            "processes_started", "processes_ended", "processes_peak"
        $summary = foreach ($group in ($rows | Where-Object { $_.phase -ne "failed" } | Group-Object scenario, condition, phase)) {
            $first = $group.Group[0]
            $same = @($rows | Where-Object { $_.scenario -eq $first.scenario -and $_.condition -eq $first.condition })
            $sides = @{}
            $here = if ($first.scenario -eq "opening") { @("before", "ridge", "native", "edge") } elseif ($first.scenario -like "resting*") { $resting } else { $both }
            foreach ($kind in $here) { $sides[$kind] = @($group.Group | Where-Object { $_.kind -eq $kind -and $_.complete -eq "True" }) }
            $unconfirmed = @($group.Group | Where-Object { $_.complete -eq "True" -and $_.pages_loaded -ne $_.pages_requested }).Count
            $comparable = if ($first.scenario -in "unstarted", "sleeping", "starting") { "no: Ridge only" }
                elseif (@($here | Where-Object { $sides[$_].Count -lt $needed }).Count) { "no: fewer than $needed complete runs on a side" }
                elseif ($unconfirmed) { "with care: $unconfirmed row(s) without a confirmed page count" }
                elseif ($first.scenario -like "resting*") { "only between kinds with the same pages_live" }
                else { "yes" }
            foreach ($kind in $here) {
                if (-not $sides[$kind].Count) { continue }
                foreach ($measure in $measures) {
                    $values = @($sides[$kind] | Where-Object { $_.$measure -ne "" } | ForEach-Object { [double]$_.$measure } | Sort-Object)
                    if (-not $values.Count) { continue }
                    $middle = [int][Math]::Floor($values.Count / 2)
                    [pscustomobject][ordered]@{
                        scenario = $first.scenario; condition = $first.condition; phase = $first.phase; kind = $kind; measure = $measure
                        median = if ($values.Count % 2) { $values[$middle] } else { [Math]::Round(($values[$middle - 1] + $values[$middle]) / 2, 2) }
                        # With fewer than 20 values the 95th percentile is only the largest one again.
                        p95 = if ($values.Count -ge $enoughForP95) { $values[[int][Math]::Ceiling(0.95 * $values.Count) - 1] } else { "" }
                        min = $values[0]; max = $values[-1]; runs = $values.Count
                        excluded = @($same | Where-Object { $_.kind -eq $kind } | ForEach-Object run | Sort-Object -Unique).Count - $sides[$kind].Count
                        comparable = $comparable
                    }
                }
            }
        }
        if ($summary) {
            $summary | Export-Csv (Join-Path $Results "bench-summary.csv") -NoTypeInformation
            $summary | Where-Object { $_.measure -in "first_shown_ms", "private_mib", "processes", "pages_live" } | Format-Table | Out-String -Width 200 | Write-Host
        }
        # A side that could not be measured often says more than one that could.
        $lost = @($rows | Where-Object { $_.phase -eq "failed" })
        if ($lost.Count) { Write-Host "$($lost.Count) launch(es) were not complete; see the notes in bench-raw.csv" }
    }
}
Write-Host "Results are in the '$(Split-Path $Results -Leaf)' folder."
exit $(if ($script:incomplete -or $stopped) { 3 } else { 0 })
