<#
LogonCommand for ridge-live.wsb, and with -Accessibility for ridge-accessibility.wsb. Runs inside Windows Sandbox only, in Windows
PowerShell 5.1, as the sandbox's own account (WDAGUtilityAccount, documented as "should be an
administrator account"). It refuses to run anywhere else.

What it does:
  1. Records the preflight as the sandbox account (expected BLOCKED: the negative control).
  2. Records the WebView2 Runtime version; installs the mapped offline Evergreen installer only if
     the runtime is missing or below 157. The install happens inside the disposable VM only.
  3. Copies the read-only input to a local folder and expands portable PowerShell 7.
  4. Creates a throwaway local STANDARD user (member of Users only) with a random in-memory password,
     and a one-day certificate for 127.0.0.1 that this VM alone trusts, for the client-certificate row.
  5. Runs live-check.ps1 -Isolated as that user (Secondary Logon, same interactive session, profile
     loaded) against the prebuilt binaries.
  6. Copies only that user's results folder to the mapped results folder.

Expected input (C:\RidgeLive\input, mapped read-only):
  sandbox-run.ps1
  native-shell\          apps\native-shell from the commit under test (scripts, Fixtures)
  bin\preflight\         self-contained win-x64 publish of src\Ridge.Preflight
  bin\shell\             self-contained win-x64 publish of src\Ridge.Shell (Ridge.Shell.exe, Fixtures)
  bin\live\              self-contained win-x64 publish of live\Ridge.Shell.Live
  pwsh\PowerShell-*-win-x64.zip            portable PowerShell 7 (official release zip)
  webview2\MicrosoftEdgeWebView2RuntimeInstallerX64.exe   optional, offline Evergreen installer

UNVERIFIED (each needs a first real run to confirm):
  U1 the sandbox account's token is elevated (step 1 records it either way);
  U2 Start-Process -Credential gives the new user a usable window on the sandbox desktop (the API docs
     say the caller must grant desktop access; in practice the Secondary Logon service does this),
     and that the seclogon service is available in the sandbox image (its state is recorded);
  U3 the inbox WebView2 Runtime version in the sandbox image, and whether the offline installer
     succeeds with networking disabled. Linked to U1: the installer installs per-machine only when
     its caller is elevated; otherwise it installs per-user for the sandbox account, the throwaway
     user cannot see it, and the HKLM re-check below blocks the run;
  U4 loopback (127.0.0.1) works with Networking=Disable;
  U5 resolved: live-check.ps1 has -BinDir since 0.11.
#>
# -Bench takes scenario names for bench.ps1, such as "tabs,window", and runs only that (ridge-bench.wsb).
# -BenchRuns sets the runs of each condition. "opening" needs a multiple of 4 for a balanced order.
# -BenchMinutes is the limit for all of it. One long session saves installing the engine again.
param([switch]$Accessibility, [string]$Bench = "", [int]$BenchRuns = 5, [int]$BenchMinutes = 90)
$ErrorActionPreference = "Stop"
$In = "C:\RidgeLive\input"
$Out = "C:\RidgeLive\results"
$Work = "C:\RidgeRun"
$UserName = "ridgelive"
$stamp = (Get-Date).ToUniversalTime().ToString("yyyyMMddTHHmmssZ")
$Run = Join-Path $Out "run-$stamp"
New-Item -ItemType Directory -Force $Run | Out-Null

function Note([string]$line) {
    $text = "$((Get-Date).ToUniversalTime().ToString('HH:mm:ss')) $line"
    Write-Host $text
    Add-Content (Join-Path $Run "orchestration.txt") $text
}
function Finish([int]$code, [string]$why) {
    Note "END exit=$code $why"
    Set-Content (Join-Path $Run "exit-code.txt") $code
    exit $code
}
# Any unexpected error ends the run as blocked, with the message recorded and no partial copy.
trap { Finish 2 "BLOCKED: $($_.Exception.Message)" }

# Refuse to run outside the sandbox. The sandbox account name is documented; nothing else is checked.
if ($env:USERNAME -ne "WDAGUtilityAccount") { Finish 2 "BLOCKED: not inside Windows Sandbox" }

# Step 1: preflight as the sandbox account. Its token facts answer whether this account is elevated.
$adminPreflight = & (Join-Path $In "bin\preflight\Ridge.Preflight.exe")
$adminPreflight | Set-Content (Join-Path $Run "preflight-sandbox-account.txt")
Note "sandbox account: $(($adminPreflight | Select-String 'token-elevated|integrity-rid|live-verification') -join '; ')"

# Step 2: WebView2 Runtime version, per the documented registry key.
$key = "HKLM:\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}"
function RuntimeMajor { $pv = (Get-ItemProperty $key -ErrorAction SilentlyContinue).pv; if ($pv) { [int]($pv.Split('.')[0]) } else { 0 } }
# What the installer was doing, kept because closing the Sandbox deletes it. The logs are the VM's own.
function Save-InstallerState {
    Get-Process | Where-Object { $_.Name -match "Edge|WebView2|setup|msiexec|TiWorker|TrustedInstaller" } |
        ForEach-Object { Note "still running: $($_.Name), cpu $([int]$_.CPU) s" }
    foreach ($log in "$env:ProgramData\Microsoft\EdgeUpdate\Log\MicrosoftEdgeUpdate.log", "$env:TEMP\msedge_installer.log", "$env:SystemRoot\Temp\msedge_installer.log") {
        # The image ships an old msedge_installer.log from its own build. Only this run's logs count.
        if ((Test-Path $log) -and (Get-Item $log).LastWriteTime -lt $script:installStart) { Note "$(Split-Path $log -Leaf) is older than this run, not kept" }
        elseif (Test-Path $log) { Get-Content $log -Tail 400 | Set-Content (Join-Path $Run "installer-$((Split-Path (Split-Path $log) -Leaf))-$(Split-Path $log -Leaf)") }
        else { Note "no installer log at $(Split-Path $log -Leaf)" }
    }
}
Note "webview2 before: $((Get-ItemProperty $key -ErrorAction SilentlyContinue).pv)"
# The preflight's line comes from the same API the app calls; it is recorded beside the registry value.
Note "webview2 per preflight: $(($adminPreflight | Select-String '^webview2-runtime:') -join '')"
if ((RuntimeMajor) -lt 157) {
    $installer = Join-Path $In "webview2\MicrosoftEdgeWebView2RuntimeInstallerX64.exe"
    if (-not (Test-Path $installer)) { Finish 2 "BLOCKED: WebView2 Runtime below 157 and no offline installer mapped" }
    # It takes 4 to 8 minutes when it works. In runs 8 to 10 (2026-12-26) it stalled, with trivial steps tens
    # of seconds apart. It now starts from the local disk, and a sample each minute shows whether the
    # machine is short of processor, disk or memory. The wait is bounded.
    $local = Join-Path $env:TEMP "MicrosoftEdgeWebView2RuntimeInstallerX64.exe"
    Copy-Item $installer $local
    Note "installer copied to the local disk"
    $script:installStart = Get-Date
    $p = Start-Process $local -ArgumentList "/silent", "/install" -PassThru
    $null = $p.Handle
    foreach ($minute in 1..20) {
        if ($p.WaitForExit(60000)) { break }
        $disk = Get-CimInstance Win32_PerfFormattedData_PerfDisk_PhysicalDisk -Filter "Name='_Total'" -ErrorAction SilentlyContinue
        $cpu = Get-CimInstance Win32_PerfFormattedData_PerfOS_Processor -Filter "Name='_Total'" -ErrorAction SilentlyContinue
        $free = [int]((Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory / 1KB)
        Note "installing, minute ${minute}: cpu $($cpu.PercentProcessorTime)%, disk queue $($disk.CurrentDiskQueueLength), read $([int]($disk.DiskReadBytesPersec / 1KB)) KB/s, write $([int]($disk.DiskWriteBytesPersec / 1KB)) KB/s, free $free MB"
    }
    if (-not $p.HasExited) { Save-InstallerState; Finish 2 "BLOCKED: the WebView2 installer did not finish in 20 minutes" }
    Note "webview2 installer exit $($p.ExitCode); after: $((Get-ItemProperty $key -ErrorAction SilentlyContinue).pv)"
    if ((RuntimeMajor) -lt 157) { Save-InstallerState; Finish 2 "BLOCKED: WebView2 Runtime still below 157" }
}
$edge = @("${env:ProgramFiles(x86)}", $env:ProgramFiles) | ForEach-Object { Join-Path $_ "Microsoft\Edge\Application\msedge.exe" } |
    Where-Object { Test-Path $_ } | Select-Object -First 1
Note "edge baseline: $(if ($edge) { (Get-Item $edge).VersionInfo.ProductVersion } else { 'not found' })"

# Step 3: local copies. The new user cannot be assumed to read the mapped folder.
New-Item -ItemType Directory -Force $Work | Out-Null
Copy-Item -Recurse -Force (Join-Path $In "native-shell"), (Join-Path $In "bin") $Work
$zip = Get-ChildItem (Join-Path $In "pwsh") -Filter "PowerShell-*-win-x64.zip" | Select-Object -First 1
if (-not $zip) { Finish 2 "BLOCKED: portable PowerShell 7 zip not mapped" }
Expand-Archive $zip.FullName (Join-Path $Work "pwsh") -Force
$pwsh = Join-Path $Work "pwsh\pwsh.exe"
$script = Join-Path $Work "native-shell\scripts\live-check.ps1"

# U5: live-check.ps1 must accept prebuilt binaries; otherwise it would try to build with dotnet.
$ast = [System.Management.Automation.Language.Parser]::ParseFile($script, [ref]$null, [ref]$null)
if (-not ($ast.ParamBlock.Parameters | Where-Object { $_.Name.VariablePath.UserPath -eq "BinDir" })) {
    Finish 2 "BLOCKED: live-check.ps1 has no -BinDir parameter (see feasibility.md, required change)"
}

# Step 4: throwaway standard user. Random password, held only in memory, never written or logged.
$bytes = New-Object byte[] 24
[System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
$plain = "Rl1!" + [Convert]::ToBase64String($bytes)
$secure = ConvertTo-SecureString $plain -AsPlainText -Force
Remove-Variable plain, bytes
New-LocalUser -Name $UserName -Password $secure -AccountNeverExpires -PasswordNeverExpires `
    -Description "Ridge live check, disposable" | Out-Null
# New-LocalUser adds no group; the account must be in Users to sign in, and in nothing else.
Add-LocalGroupMember -SID "S-1-5-32-545" -Member $UserName   # Users, by SID: names are localised
$seclogon = Get-Service seclogon -ErrorAction SilentlyContinue
Note "secondary logon service: $(if ($seclogon) { "$($seclogon.Status) $($seclogon.StartType)" } else { 'absent' })"
$groups = Get-LocalGroup | Where-Object { Get-LocalGroupMember $_ -ErrorAction SilentlyContinue | Where-Object Name -like "*\$UserName" }
Note "throwaway user groups: $(($groups | ForEach-Object Name) -join ',')"
if ($groups | Where-Object { $_.SID.Value -eq "S-1-5-32-544" }) { Finish 2 "BLOCKED: throwaway user is an administrator" }

$userResults = Join-Path $Work "results"
New-Item -ItemType Directory -Force $userResults | Out-Null
& icacls.exe $Work /grant "${UserName}:(OI)(CI)RX" /T /Q | Out-Null
if ($LASTEXITCODE -ne 0) { Finish 2 "BLOCKED: could not grant the throwaway user read access" }
& icacls.exe $userResults /grant "${UserName}:(OI)(CI)M" /T /Q | Out-Null
if ($LASTEXITCODE -ne 0) { Finish 2 "BLOCKED: could not grant the throwaway user its results folder" }

# A server certificate the engine accepts, or it never gets as far as asking for a client certificate.
# Trusted in this disposable VM only (the owner allowed that on 2026-12-27, for the Sandbox and nowhere
# else): the account check at the top has already refused any other machine. The key stays in the work
# folder, which is never copied out, and goes when the Sandbox closes.
$trusted = Join-Path $Work "loopback.pfx"
$made = New-SelfSignedCertificate -Subject "CN=Ridge Sandbox loopback" -CertStoreLocation "Cert:\LocalMachine\My" `
    -KeyExportPolicy Exportable -KeyAlgorithm RSA -KeyLength 2048 -HashAlgorithm SHA256 -NotAfter (Get-Date).AddDays(1) `
    -TextExtension "2.5.29.17={text}IPAddress=127.0.0.1", "2.5.29.37={text}1.3.6.1.5.5.7.3.1"
[IO.File]::WriteAllBytes($trusted, $made.Export([Security.Cryptography.X509Certificates.X509ContentType]::Pfx))
$public = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2 (, $made.RawData)
$store = New-Object System.Security.Cryptography.X509Certificates.X509Store "Root", "LocalMachine"
$store.Open("ReadWrite")
$store.Add($public)
$store.Close()
Note "loopback certificate trusted in this Sandbox only: $([bool](Get-ChildItem Cert:\LocalMachine\Root | Where-Object Thumbprint -eq $made.Thumbprint))"

# Step 5: live-check as the standard user. -LoadUserProfile gives it its own profile and %TEMP%, so the
# data-folder ownership checks test that user. A scheduled task is not used: an interactive task needs
# the user signed in, and a non-interactive one gets no visible desktop (preflight would say BLOCKED).
$credential = New-Object System.Management.Automation.PSCredential ($UserName, $secure)
if ($Accessibility) {
    # Only the accessibility trace, with Narrator off and then on. Narrator is started by the Sandbox's
    # own account, as the owner did by hand.
    $trace = Join-Path $Work "native-shell\scripts\sandbox\accessibility-trace.ps1"
    $worst = 0
    foreach ($label in "narrator-off", "narrator-on") {
        if ($label -eq "narrator-on") {
            Start-Process (Join-Path $env:SystemRoot "System32\Narrator.exe")
            Start-Sleep 15
            $running = [bool](Get-Process Narrator -ErrorAction SilentlyContinue)
            Note "Narrator running: $running"
            if (-not $running) { $worst = 2; break }
        }
        $p = Start-Process $pwsh -Credential $credential -LoadUserProfile -WorkingDirectory $userResults -PassThru `
            -ArgumentList "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", "`"$trace`"", "-Results", "`"$userResults`"", "-BinDir", "`"$Work\bin`"", "-Label", $label `
            -RedirectStandardOutput (Join-Path $userResults "console-$label.txt") -RedirectStandardError (Join-Path $userResults "console-error-$label.txt")
        $null = $p.Handle
        if (-not $p.WaitForExit(420000)) { Note "$label trace stopped after 7 minutes"; Stop-Process -Id $p.Id -Force; $worst = 2; continue }
        Note "$label trace exit $($p.ExitCode) (0 quiet, 1 events kept arriving, 2 could not run)"
        $worst = [Math]::Max($worst, [int]$p.ExitCode)
    }
    # The refusal rows of the live matrix too, without the measurements: one Sandbox start covers both.
    $p = Start-Process (Join-Path $Work "bin\Live\Ridge.Shell.Live.exe") -Credential $credential -LoadUserProfile -WorkingDirectory $userResults -PassThru `
        -ArgumentList "`"$userResults\screenshots`"", "--isolated", "--trusted-server", "`"$trusted`"" -RedirectStandardOutput (Join-Path $userResults "events.txt") -RedirectStandardError (Join-Path $userResults "events-error.txt")
    $null = $p.Handle
    if ($p.WaitForExit(300000)) {
        Note "event matrix exit $($p.ExitCode) (0 complete, 1 failed, 3 rows not run)"
        if ($p.ExitCode -notin 0, 3) { $worst = [Math]::Max($worst, 1) }
    }
    else { Note "event matrix stopped after 5 minutes"; Stop-Process -Id $p.Id -Force; $worst = 2 }
    Get-Process Narrator -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Copy-Item -Recurse -Force (Join-Path $userResults "*") $Run
    Finish $worst "accessibility trace copied; close the sandbox to discard everything else"
}
if ($Bench) {
    # Only the measurements against Edge. The raw rows are copied out every minute, so that a stopped or
    # closed Sandbox loses nothing already measured.
    $benchScript = Join-Path $Work "native-shell\scripts\bench.ps1"
    if (-not (Test-Path $benchScript)) { Finish 2 "BLOCKED: this input has no bench.ps1" }
    $benchResults = Join-Path $userResults "bench"
    Note "starting bench.ps1 -Scenario $Bench as the throwaway user"
    $p = Start-Process $pwsh -Credential $credential -LoadUserProfile -WorkingDirectory $userResults -PassThru `
        -ArgumentList "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", "`"$benchScript`"", "-BinDir", "`"$Work\bin`"", "-Results", "`"$benchResults`"", "-Scenario", $Bench, "-Runs", $BenchRuns `
        -RedirectStandardOutput (Join-Path $userResults "console.txt") -RedirectStandardError (Join-Path $userResults "console-error.txt")
    $null = $p.Handle
    $deadline = (Get-Date).AddMinutes($BenchMinutes)
    while (-not $p.WaitForExit(60000) -and (Get-Date) -lt $deadline) {
        Copy-Item -Recurse -Force (Join-Path $userResults "*") $Run -ErrorAction SilentlyContinue
    }
    if ($p.HasExited) { $code = $p.ExitCode } else { Note "bench stopped after $BenchMinutes minutes"; Stop-Process -Id $p.Id -Force; $code = 3 }
    if ("$code" -eq "") { Note "bench exit code unavailable"; $code = 2 }
    Note "bench exit $code (0 complete, 2 blocked, 3 stopped early or some rows not complete)"
    Copy-Item -Recurse -Force (Join-Path $userResults "*") $Run
    Finish $code "measurements copied; close the sandbox to discard everything else"
}
$arguments = @("-NoProfile", "-ExecutionPolicy", "Bypass", "-File", "`"$script`"", "-Isolated",
    "-Results", "`"$userResults\live-results`"", "-BinDir", "`"$Work\bin`"", "-TrustedServer", "`"$trusted`"")
# The startup comparison: a baseline build mapped as bin\Baseline is measured in the same rotation.
$baseline = Join-Path $Work "bin\Baseline\Ridge.Shell.exe"
if (Test-Path $baseline) { $arguments += @("-BaselineExe", "`"$baseline`"") }
Note "baseline build: $(Test-Path $baseline)"
Note "starting live-check.ps1 -Isolated as the throwaway user"
$p = Start-Process $pwsh -Credential $credential -LoadUserProfile -WorkingDirectory $userResults `
    -ArgumentList $arguments -RedirectStandardOutput (Join-Path $userResults "console.txt") `
    -RedirectStandardError (Join-Path $userResults "console-error.txt") -PassThru
# Wait on live-check alone, not on Edge helpers it may leave (Start-Process -Wait waits for every
# descendant). Reading Handle now keeps it open, or ExitCode comes back empty after a -Credential
# start: the second run then reported a failed live-check as exit 0.
$null = $p.Handle
$p.WaitForExit()
$code = $p.ExitCode
if ($null -eq $code -or "$code" -eq "") { Note "live-check exit code unavailable"; $code = 2 }
Note "live-check exit $code (0 complete, 1 failed, 2 blocked, 3 incomplete)"
# Name, then stop, anything the throwaway user still runs, so the account can be removed.
$left = Get-CimInstance Win32_Process | Where-Object { (Invoke-CimMethod -InputObject $_ -MethodName GetOwner -ErrorAction SilentlyContinue).User -eq $UserName }
foreach ($q in $left) { Note "left running after live-check: $($q.Name)"; Stop-Process -Id $q.ProcessId -Force -ErrorAction SilentlyContinue }

# Step 6: only the results folder leaves the sandbox.
Copy-Item -Recurse -Force (Join-Path $userResults "*") $Run
# Leave Ridge open as the standard user for the owner's manual checks (docs/manual-checks.md): the
# Sandbox's own account is an administrator, and Ridge refuses to start elevated. The account is kept,
# since its window is open; closing the Sandbox discards both.
Start-Process (Join-Path $Work "bin\Shell\Ridge.Shell.exe") -Credential $credential -LoadUserProfile -WorkingDirectory $userResults
Note "Ridge left open as the standard user for manual checks"
Finish $code "results copied; close the sandbox to discard everything else"
