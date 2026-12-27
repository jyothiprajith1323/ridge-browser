<#
Live checks and measurements for the native prototype. Run with PowerShell 7 as a STANDARD user on
an isolated Windows test desktop with no real accounts:

    pwsh -File apps\native-shell\scripts\live-check.ps1 -Isolated

Without -Isolated the harness skips the rows that could touch other things on the machine.

It needs the .NET 10 SDK and the WebView2 Runtime already installed. It installs nothing and changes
no setting. It stops only processes it started. Leave the desktop alone while it runs.
Exit codes: 0 all passed, 1 a check failed, 2 blocked (nothing live was run), 3 nothing failed but
event rows were not run.

-BaselineExe path\to\Ridge.Shell.exe also measures another build of the prototype, interleaved with this
one and Edge under the same milestones, for a before-and-after comparison.

-BinDir folder runs prebuilt, self-contained builds instead of building, for a test desktop with no
SDK (such as Windows Sandbox). The folder holds Preflight\, Shell\ and Live\, each a
`dotnet publish -c Release -r win-x64 --self-contained` output; see docs/windows-sandbox.md.

-TrustedServer file.pfx is handed to the harness for the client-certificate row. Only sandbox-run.ps1
makes such a file, inside the disposable Sandbox. This script never changes what is trusted.
#>
param([string]$Results = "live-results", [int]$Runs = 5, [switch]$Isolated, [string]$BaselineExe = "", [string]$BinDir = "",
    [string]$TrustedServer = "")

$ErrorActionPreference = "Stop"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
$env:DOTNET_NOLOGO = "1"
$root = Split-Path $PSScriptRoot -Parent
$Results = (New-Item -ItemType Directory -Force $Results).FullName
$script:failed = 0

function Record([string]$name, [bool]$ok, [string]$detail = "") {
    if (-not $ok) { $script:failed++ }
    $line = "$(if ($ok) { 'PASS' } else { 'FAIL' }) $name $detail".TrimEnd()
    Write-Host $line
    Add-Content (Join-Path $Results "checks.txt") $line
}

Push-Location $root
try {
    if ($BinDir) {
        # Prebuilt, self-contained builds: nothing is built or restored here.
        $BinDir = (Resolve-Path $BinDir).Path
        $bin = @{
            preflight = Join-Path $BinDir "Preflight\Ridge.Preflight.exe"
            shell     = Join-Path $BinDir "Shell\Ridge.Shell.exe"
            live      = Join-Path $BinDir "Live\Ridge.Shell.Live.exe"
        }
        foreach ($name in $bin.Keys) { if (-not (Test-Path $bin[$name])) { throw "-BinDir has no $name build" } }
    }
    else {
        foreach ($project in "src/Ridge.Preflight", "src/Ridge.Shell", "live/Ridge.Shell.Live") {
            dotnet restore $project --locked-mode | Out-Null
            dotnet build $project -c Release --no-restore -m:2 --disable-build-servers | Out-Null
            if ($LASTEXITCODE -ne 0) { throw "could not build $project" }
        }
    }
    $preflight = if ($BinDir) { & $bin.preflight } else { dotnet src/Ridge.Preflight/bin/Release/net10.0-windows/Ridge.Preflight.dll }
    $preflight | Tee-Object (Join-Path $Results "preflight.txt")
    if (-not ($preflight -contains "live-verification: eligible")) {
        Write-Host "BLOCKED: this session cannot run the live checks. Nothing live was run."
        exit 2
    }

    # Rows that could touch other things on the machine run only when this desktop is a disposable one.
    $harness = @(if ($Isolated) { "--isolated" }; if ($TrustedServer) { "--trusted-server"; $TrustedServer })
    $shots = Join-Path $Results "screenshots"
    $(if ($BinDir) { & $bin.live $shots @harness } else { dotnet live/Ridge.Shell.Live/bin/Release/net10.0-windows/Ridge.Shell.Live.dll $shots @harness }) |
        Tee-Object (Join-Path $Results "events.txt")
    $harnessExit = $LASTEXITCODE
    $incomplete = $harnessExit -eq 3
    if ($incomplete) {
        Write-Host "INCOMPLETE event matrix harness: rows were not run"
        Add-Content (Join-Path $Results "checks.txt") "INCOMPLETE event matrix harness"
    }
    else { Record "event matrix harness" ($harnessExit -eq 0) }

    $exe = if ($BinDir) { $bin.shell } else { Join-Path $root "src/Ridge.Shell/bin/Release/net10.0-windows/Ridge.Shell.exe" }
    $data = Join-Path ([IO.Path]::GetTempPath()) "ridge-native-shell"

    function Sessions { @(Get-ChildItem $data -Directory -Filter "session-*" -ErrorAction SilentlyContinue | ForEach-Object Name) }
    function Tree([int]$id) {
        $all = Get-CimInstance Win32_Process -Property ProcessId, ParentProcessId, CreationDate
        $born = @{}; foreach ($q in $all) { $born[[int]$q.ProcessId] = $q.CreationDate }
        $found = @($id); $queue = @($id)
        while ($queue.Count) {
            # Windows reuses process ids and never clears a parent id. A process older than its supposed
            # parent belongs to another tree, and must be neither counted nor stopped.
            $next = @($all | Where-Object { $queue -contains $_.ParentProcessId -and $_.CreationDate -ge $born[[int]$_.ParentProcessId] } |
                ForEach-Object { [int]$_.ProcessId } | Where-Object { $found -notcontains $_ })
            $found += $next; $queue = $next
        }
        $found
    }
    function Until([scriptblock]$what, [int]$seconds = 20) {
        $end = (Get-Date).AddSeconds($seconds)
        while ((Get-Date) -lt $end) { if (& $what) { return $true }; Start-Sleep -Milliseconds 200 }
        [bool](& $what)
    }
    function Open-Shell {
        $p = Start-Process $exe -PassThru
        if (-not (Until { $p.Refresh(); $p.MainWindowHandle -ne 0 })) { throw "no window appeared" }
        Start-Sleep 4
        $p
    }
    function Close-Own($p, [string]$what = "Ridge") {
        $ids = Tree $p.Id
        $p.CloseMainWindow() | Out-Null
        if (-not $p.WaitForExit(20000)) { Record "window closed when asked: $what" $false; Stop-Process -Id $ids -ErrorAction SilentlyContinue }
    }

    # A killed host leaves a folder; the next start removes it.
    $first = Open-Shell
    $left = Sessions
    $engine = Tree $first.Id
    Stop-Process -Id $first.Id -Force
    Record "engine exits after its host is killed" (Until { -not (Get-Process -Id $engine -ErrorAction SilentlyContinue) })
    $second = Open-Shell
    # Pictures of the application itself, its own window only, using accessibility actions and no keys.
    Add-Type -AssemblyName System.Drawing, UIAutomationClient, UIAutomationTypes
    Add-Type @"
using System; using System.Runtime.InteropServices;
public static class Shot {
  [StructLayout(LayoutKind.Sequential)] public struct Rect { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out Rect r);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint flags, int x, int y, uint data, UIntPtr extra);
}
"@
    [Shot]::SetProcessDPIAware() | Out-Null
    $pictures = (New-Item -ItemType Directory -Force (Join-Path $Results "screenshots")).FullName
    # A window's own content only. Nothing that overlaps it can appear.
    function Snapshot($p) {
        $r = New-Object Shot+Rect
        [Shot]::GetWindowRect($p.MainWindowHandle, [ref]$r) | Out-Null
        $bitmap = New-Object System.Drawing.Bitmap ([Math]::Max(1, $r.R - $r.L)), ([Math]::Max(1, $r.B - $r.T))
        $draw = [System.Drawing.Graphics]::FromImage($bitmap)
        $dc = $draw.GetHdc()
        [Shot]::PrintWindow($p.MainWindowHandle, $dc, 2) | Out-Null
        $draw.ReleaseHdc($dc); $draw.Dispose()
        $bitmap
    }
    function Picture($p, [string]$name) {
        # The first isolated run caught the window before WPF repainted at its final size: a pure black
        # band where the frame belongs. Wait, bounded, until the bottom-left corner of the frame is
        # painted; if it never is, keep the picture and say so, since that would be a real gap.
        Start-Sleep 1
        $end = (Get-Date).AddSeconds(5)
        while ($true) {
            $bitmap = Snapshot $p
            $c = $bitmap.GetPixel(4, [Math]::Max(0, $bitmap.Height - 4))
            if ($c.R + $c.G + $c.B -gt 0 -or (Get-Date) -gt $end) { break }
            $bitmap.Dispose(); Start-Sleep -Milliseconds 250
        }
        if ($c.R + $c.G + $c.B -eq 0) { Add-Content (Join-Path $Results "checks.txt") "NOTE ${name}: the frame's bottom corner was still unpainted after 5 s" }
        $bitmap.Save((Join-Path $pictures "$name.png")); $bitmap.Dispose()
    }
    function Element($p, $property, $value) {
        $window = [System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
        $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
            (New-Object System.Windows.Automation.PropertyCondition $property, $value))
    }
    # A tab is named after its page, and its state follows: "Beta fixture, beta.ridge.invalid, asleep". The page itself has
    # the same title, so only something that can be selected counts.
    function Tab($p, [string]$site) {
        $window = [System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
        $can = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::IsSelectionItemPatternAvailableProperty), $true
        $window.FindAll([System.Windows.Automation.TreeScope]::Descendants, $can) | Where-Object { $_.Current.Name -match "^$site\b" } | Select-Object -First 1
    }
    $name = [System.Windows.Automation.AutomationElement]::NameProperty
    # The owner heard Narrator repeat the tab names and the app name on its own after clicking a tab
    # (2026-12-26). Record where keyboard focus goes for six seconds after a selection: focus that keeps
    # moving with no input is what a screen reader keeps announcing. Names of fixture controls only.
    function Focus-Trace([string]$after) {
        $seen = New-Object System.Collections.Generic.List[string]; $last = $null
        $end = (Get-Date).AddSeconds(6)
        while ((Get-Date) -lt $end) {
            try { $f = [System.Windows.Automation.AutomationElement]::FocusedElement; $now = "$($f.Current.ControlType.ProgrammaticName -replace '^ControlType\.', '') '$($f.Current.Name)'" } catch { $now = "(none)" }
            if ($now -ne $last) { $seen.Add($now); $last = $now }
            Start-Sleep -Milliseconds 100
        }
        Add-Content (Join-Path $Results "focus.txt") "$($after): $($seen -join ' > ')"
        # A click can move focus a couple of times while things settle; more than four is focus moving on its own.
        Record "focus settles after $after ($($seen.Count) focus changes)" ($seen.Count -le 4)
    }
    Picture $second "app-tab-alpha"
    $beta = Tab $second "Beta"
    Record "the Beta tab is reachable by accessibility" ($null -ne $beta)
    if ($beta) {
        $beta.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        Focus-Trace "selecting Beta by accessibility"
        Picture $second "app-tab-beta"
        # A real mouse click, as the owner did. Isolated only: it moves the pointer on the whole desktop.
        $alpha = Tab $second "Alpha"
        if ($Isolated -and $alpha) {
            $r = $alpha.Current.BoundingRectangle
            [Shot]::SetCursorPos([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2)) | Out-Null
            [Shot]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero); [Shot]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
            Focus-Trace "clicking Alpha with the mouse"
        }
    }
    $link = Element $second $name "This outside link is refused."
    Record "the refused link is reachable by accessibility" ($null -ne $link)
    if ($link) {
        $link.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        Picture $second "app-blocked-link"
    }
    Record "next start removes a killed host's folder" (-not ($left | Where-Object { (Sessions) -contains $_ }))
    # Two launches at once use two folders.
    $third = Open-Shell
    Record "simultaneous launches are separate" ((Sessions).Count -eq 2)
    Close-Own $third; Close-Own $second
    Record "no session folder remains" ((Sessions).Count -eq 0)

    # Measurements: the same fixture, five alternated runs after one uncounted warm-up each.
    $edge = @("${env:ProgramFiles(x86)}", $env:ProgramFiles) | ForEach-Object { Join-Path $_ "Microsoft/Edge/Application/msedge.exe" } |
        Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $edge) {
        # Nothing failed: the comparison cannot run here. Rows already recorded stand.
        Write-Host "BLOCKED: Edge, needed for the measurements, was not found"
        Add-Content (Join-Path $Results "checks.txt") "BLOCKED measurements: Edge not found"
        exit $(if ($script:failed) { 1 } else { 2 })
    }
    $pages = @(foreach ($page in "alpha", "beta") {
        ([Uri](Join-Path $(if ($BinDir) { Split-Path $bin.shell } else { Join-Path $root "src/Ridge.Shell" }) "Fixtures/$page/index.html")).AbsoluteUri
    })
    # Edge opens as many pages as this Ridge build starts by itself. The uncounted Ridge warm-up says how
    # many: two in builds that start every tab, one in builds that start a tab when it is selected.
    $script:edgePages = 1
    $script:edgeLoaded = ""

    # How many fixture pages Edge has loaded, read from its tab titles: a tab has its page's title only
    # once the page has loaded. Used in the warm-up only, because accessibility changes what it measures.
    function Edge-Loaded($p) {
        $tab = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::ControlTypeProperty), ([System.Windows.Automation.ControlType]::TabItem)
        $count = 0; $end = (Get-Date).AddSeconds(10)
        do {
            try {
                $window = [System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
                $count = @($window.FindAll([System.Windows.Automation.TreeScope]::Descendants, $tab) | Where-Object { $_.Current.Name -match '(Alpha|Beta) fixture' }).Count
            } catch { $count = 0 }
            if ($count -ge $script:edgePages) { break }
            Start-Sleep -Milliseconds 500
        } while ((Get-Date) -lt $end)
        if ($count) { $count } else { "" } # none readable is unknown, not zero: the fixture was drawn
    }

    function Fixture-Shown($p) {
        $p.Refresh()
        if ($p.MainWindowHandle -eq 0) { return $false }
        $bitmap = Snapshot $p
        # Near the right edge: Ridge has its tab list on the left.
        $c = $bitmap.GetPixel([int]($bitmap.Width * 0.92), [int]($bitmap.Height / 2)); $bitmap.Dispose()
        $c.R -eq 0x17 -and $c.G -eq 0x18 -and $c.B -eq 0x1b
    }
    function Measure-One([string]$kind, [switch]$Warmup) {
        $profile = $null
        # Edge or WebView2 processes left by an earlier row compete with this one, so they are recorded.
        $others = @(Get-Process msedge, msedgewebview2 -ErrorAction SilentlyContinue).Count
        # Free memory changes the result on a small machine, so every row records it.
        $free = [Math]::Round((Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory / 1KB)
        $watch = [Diagnostics.Stopwatch]::StartNew()
        # Ridge writes its startup milestones to standard error when it is redirected (0.11 and later).
        $marks = Join-Path ([IO.Path]::GetTempPath()) "ridge-startup-$([guid]::NewGuid().ToString('N')).txt"
        if ($kind -eq "ridge") { $p = Start-Process $exe -PassThru -RedirectStandardError $marks }
        elseif ($kind -eq "baseline") { $p = Start-Process $BaselineExe -PassThru -RedirectStandardError $marks }
        else {
            # A new empty profile, InPrivate so that no operating-system account is signed in.
            $profile = Join-Path ([IO.Path]::GetTempPath()) "ridge-edge-baseline-$([guid]::NewGuid().ToString('N'))"
            $p = Start-Process $edge -PassThru -ArgumentList "--user-data-dir=`"$profile`"", "--inprivate",
                "--no-first-run", "--no-default-browser-check", "--disable-sync",
                "--disable-features=msImplicitSignin", "--disable-background-networking", "--window-size=1100,720",
                (($pages | Select-Object -First $script:edgePages | ForEach-Object { "`"$_`"" }) -join " ")
        }
        # The same two milestones for both: a top-level window exists, then the fixture's colour is drawn.
        $windowed = Until { $p.Refresh(); $p.MainWindowHandle -ne 0 } 60
        $window = $watch.Elapsed.TotalSeconds
        $shown = $windowed -and (Until { Fixture-Shown $p } 60)
        $launch = $watch.Elapsed.TotalSeconds
        Start-Sleep 15
        $last = @{}; $cpu = 0.0
        $clock = [Diagnostics.Stopwatch]::StartNew()
        foreach ($second in 0..20) {
            foreach ($q in Get-Process -Id (Tree $p.Id) -ErrorAction SilentlyContinue) {
                $now = $q.TotalProcessorTime.TotalSeconds
                if ($last.ContainsKey($q.Id)) { $cpu += [Math]::Max(0.0, $now - $last[$q.Id]) }
                elseif ($second -gt 0) { $cpu += $now }
                $last[$q.Id] = $now
            }
            if ($second -lt 20) { Start-Sleep -Milliseconds ([Math]::Max(0, ($second + 1) * 1000 - $clock.ElapsedMilliseconds)) }
        }
        $processes = @(Get-Process -Id (Tree $p.Id) -ErrorAction SilentlyContinue)
        $row = [pscustomobject]@{
            kind = $kind; shown = $shown; window_s = [Math]::Round($window, 2); launch_s = [Math]::Round($launch, 2)
            idle_cpu_pct_of_one_core = [Math]::Round(100 * $cpu / $clock.Elapsed.TotalSeconds, 2)
            private_mib = [Math]::Round(($processes | Measure-Object PrivateMemorySize64 -Sum).Sum / 1MB)
            working_set_mib = [Math]::Round(($processes | Measure-Object WorkingSet64 -Sum).Sum / 1MB)
            processes = $processes.Count
            free_mib_at_start = $free
        }
        # Renderer processes, extensions apart. Not a page count: engines keep spares and may share one.
        $ids = @($processes | ForEach-Object Id)
        $renderers = @(Get-CimInstance Win32_Process -Property ProcessId, CommandLine | Where-Object {
            $ids -contains [int]$_.ProcessId -and $_.CommandLine -match '--type=renderer' -and $_.CommandLine -notmatch '--extension-process' }).Count
        if ($Warmup -and $kind -eq "edge") { $script:edgeLoaded = Edge-Loaded $p }
        $closing = [Diagnostics.Stopwatch]::StartNew()
        Close-Own $p "$kind measurement"
        $row | Add-Member close_s ([Math]::Round($closing.Elapsed.TotalSeconds, 2))
        # Fixed names and integers only, so the line is safe to keep in the results.
        $line = if (Test-Path $marks) { Get-Content $marks | Where-Object { $_ -match '^ridge-startup-ms( [a-z0-9]+=[0-9]+)+$' } | Select-Object -First 1 }
        $row | Add-Member startup_marks $(if ($line) { $line.Substring(17) } else { "" })
        $ended = if (Test-Path $marks) { Get-Content $marks | Where-Object { $_ -match '^ridge-close-ms( [a-z]+=[0-9]+)+$' } | ForEach-Object { $_.Substring(15) } }
        # Columns added on 2026-12-27, after the older ones so that earlier results stay comparable.
        # requested: pages opened. loaded: pages known to have finished; blank means not known.
        if ($kind -eq "edge") {
            $requested = $script:edgePages; $loaded = $script:edgeLoaded
            $evidence = if ("$loaded") { "tab titles, in the warm-up" } else { "tab titles not readable" }
        }
        elseif ($line) {
            $requested = [regex]::Matches($line, ' navigate[0-9]+=').Count
            # shown0 proves the first page only. A second page's start is recorded, its end is not.
            $loaded = if ($shown -and $requested -eq 1) { 1 } else { "" }
            $evidence = "startup marks"
        }
        else { $requested = ""; $loaded = ""; $evidence = "this build reports no marks" }
        $row | Add-Member pages_requested $requested
        $row | Add-Member pages_loaded $loaded
        $row | Add-Member pages_evidence $evidence
        $row | Add-Member renderers $renderers
        $row | Add-Member other_engine_processes_at_start $others
        $row | Add-Member close_marks ("$($ended -join ' ')")
        Remove-Item $marks -ErrorAction SilentlyContinue
        if ($profile) { Start-Sleep 2; Remove-Item -Recurse -Force $profile -ErrorAction SilentlyContinue }
        $row
    }

    $kinds = @("ridge", "edge") + @(if ($BaselineExe) { "baseline" })
    if ($BaselineExe -and -not (Test-Path $BaselineExe)) { throw "the baseline build was not found" }
    # Ridge is first in $kinds, so Edge's page count is settled before Edge's own warm-up.
    foreach ($kind in $kinds) {
        $warm = Measure-One $kind -Warmup
        if ($kind -eq "ridge" -and $warm.pages_requested) { $script:edgePages = [Math]::Min($pages.Count, [int]$warm.pages_requested) }
    }
    $rows = foreach ($n in 1..$Runs) {
        # The order rotates each run, so no build is always first.
        $shift = $n % $kinds.Count
        foreach ($i in 0..($kinds.Count - 1)) { Measure-One $kinds[($i + $shift) % $kinds.Count] }
    }
    $rows | Export-Csv (Join-Path $Results "measurements.csv") -NoTypeInformation
    $rows | Format-Table | Out-String | Write-Host
    # Median, minimum and maximum of each measured column, per browser.
    $summary = foreach ($group in ($rows | Group-Object kind)) {
        foreach ($column in "window_s", "launch_s", "close_s", "idle_cpu_pct_of_one_core", "private_mib", "working_set_mib", "processes") {
            $values = @($group.Group | ForEach-Object { [double]$_.$column } | Sort-Object)
            $middle = [int][Math]::Floor($values.Count / 2)
            $median = if ($values.Count % 2) { $values[$middle] } else { ($values[$middle - 1] + $values[$middle]) / 2 }
            [pscustomobject]@{ kind = $group.Name; measure = $column; median = $median; min = $values[0]; max = $values[-1]; runs = $values.Count }
        }
    }
    $summary | Export-Csv (Join-Path $Results "summary.csv") -NoTypeInformation
    $summary | Format-Table | Out-String | Write-Host
    Record "every measured run showed the fixture" (-not ($rows | Where-Object { -not $_.shown }))
    # A memory or process comparison means something only when both sides opened the same number of pages.
    $compared = @($rows | Where-Object { $_.kind -in "ridge", "edge" })
    $unequal = @($compared | Where-Object { "$($_.pages_requested)" -ne "$script:edgePages" -or
        ("$($_.pages_loaded)" -and "$($_.pages_loaded)" -ne "$script:edgePages") })
    Record "Ridge and Edge opened the same number of pages" ($unequal.Count -eq 0) "($script:edgePages each)"
    if ($compared | Where-Object { "$($_.pages_loaded)" -eq "" }) {
        Add-Content (Join-Path $Results "checks.txt") "NOTE some rows could not confirm how many pages finished loading; see pages_evidence"
    }
    if ($rows | Where-Object { $_.kind -eq "baseline" -and "$($_.pages_requested)" -ne "$script:edgePages" }) {
        Add-Content (Join-Path $Results "checks.txt") "NOTE the baseline build's page count is unknown or different; do not compare its memory or processes"
    }

    Write-Host "Results are in the '$(Split-Path $Results -Leaf)' folder. Check the screenshots by eye."
    # 3 when nothing failed but event rows were not run: an incomplete matrix is not a pass.
    exit $(if ($script:failed) { 1 } elseif ($incomplete) { 3 } else { 0 })
}
finally { Pop-Location }
