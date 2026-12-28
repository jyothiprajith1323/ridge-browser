<#
LogonCommand for ridge-profiles.wsb. Runs inside Windows Sandbox only, in Windows PowerShell 5.1, as the
Sandbox's own account, and refuses to run anywhere else. It follows scripts\sandbox\sandbox-run.ps1:

  1. Records the preflight as the Sandbox account.
  2. Installs the mapped offline WebView2 Runtime if the image has none, or one below 157.
  3. Copies the programs to the Sandbox's own disk.
  4. Makes a throwaway standard user (Users only) with a random password held in memory.
  5. Runs Ridge.Profiles.Live as that user. All its values are made up; it uses no network.
  6. Copies only its output to the mapped results folder.

Input, mapped read-only (C:\RidgeLive\input-s3):
  sandbox-run-profiles.ps1
  bin\Preflight\, bin\Profiles\     from prepare-input.sh
  webview2\MicrosoftEdgeWebView2RuntimeInstallerX64.exe     official offline Evergreen installer

Results (C:\RidgeLive\results-s3\run-*): orchestration.txt, checks.txt, exit-code.txt. Exit code:
  0 all passed, 1 failed, 2 blocked before or during the run, 3 nothing failed but a row proves nothing.
#>
$ErrorActionPreference = "Stop"
$In = "C:\RidgeLive\input-s3"
$Out = "C:\RidgeLive\results-s3"
$Work = "C:\RidgeRun"
$UserName = "ridgelive"

# Before anything is written. The Sandbox account's name is documented; nothing else is checked.
if ($env:USERNAME -ne "WDAGUtilityAccount") { Write-Host "BLOCKED: not inside Windows Sandbox"; exit 2 }

$Run = Join-Path $Out "run-$((Get-Date).ToUniversalTime().ToString('yyyyMMddTHHmmssZ'))"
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
trap { Finish 2 "BLOCKED: $($_.Exception.Message)" }

# Step 1.
$preflight = & (Join-Path $In "bin\Preflight\Ridge.Preflight.exe")
$preflight | Set-Content (Join-Path $Run "preflight-sandbox-account.txt")
Copy-Item (Join-Path $In "SOURCE.txt") $Run

# Step 2. The registry key is the documented one.
$key = "HKLM:\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}"
function RuntimeMajor { $pv = (Get-ItemProperty $key -ErrorAction SilentlyContinue).pv; if ($pv) { [int]($pv.Split('.')[0]) } else { 0 } }
Note "webview2 before: $((Get-ItemProperty $key -ErrorAction SilentlyContinue).pv)"
if ((RuntimeMajor) -lt 157) {
    $installer = Join-Path $In "webview2\MicrosoftEdgeWebView2RuntimeInstallerX64.exe"
    if (-not (Test-Path $installer)) { Finish 2 "BLOCKED: WebView2 Runtime below 157 and no offline installer mapped" }
    $local = Join-Path $env:TEMP "MicrosoftEdgeWebView2RuntimeInstallerX64.exe"
    Copy-Item $installer $local
    Note "installer copied to the local disk"
    $p = Start-Process $local -ArgumentList "/silent", "/install" -PassThru
    $null = $p.Handle
    # It took 4 to 20 minutes in Session 1's runs, most likely because of the slow disk.
    foreach ($minute in 1..30) {
        if ($p.WaitForExit(60000)) { break }
        Note "installing, minute $minute"
    }
    if (-not $p.HasExited) { Finish 2 "BLOCKED: the WebView2 installer did not finish in 30 minutes" }
    Note "webview2 installer exit $($p.ExitCode); after: $((Get-ItemProperty $key -ErrorAction SilentlyContinue).pv)"
    if ((RuntimeMajor) -lt 157) { Finish 2 "BLOCKED: WebView2 Runtime still below 157" }
}

# Step 3. The new user cannot be assumed to read the mapped folder.
New-Item -ItemType Directory -Force $Work | Out-Null
Copy-Item -Recurse -Force (Join-Path $In "bin\Profiles") $Work

# Step 4.
$bytes = New-Object byte[] 24
[System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
$plain = "Rl1!" + [Convert]::ToBase64String($bytes)
$secure = ConvertTo-SecureString $plain -AsPlainText -Force
Remove-Variable plain, bytes
New-LocalUser -Name $UserName -Password $secure -AccountNeverExpires -PasswordNeverExpires -Description "Ridge profile check, disposable" | Out-Null
Add-LocalGroupMember -SID "S-1-5-32-545" -Member $UserName   # Users, by SID: names are localised
$results = Join-Path $Work "results"
New-Item -ItemType Directory -Force $results | Out-Null
& icacls.exe $Work /grant "${UserName}:(OI)(CI)RX" /T /Q | Out-Null
if ($LASTEXITCODE -ne 0) { Finish 2 "BLOCKED: could not grant the throwaway user read access" }

# Step 5. Its output is written by this account, so the throwaway user needs no writable folder here.
$credential = New-Object System.Management.Automation.PSCredential ($UserName, $secure)
Note "starting Ridge.Profiles.Live as the throwaway user"
$p = Start-Process (Join-Path $Work "Profiles\Ridge.Profiles.Live.exe") -Credential $credential -LoadUserProfile -WorkingDirectory $results -PassThru `
    -RedirectStandardOutput (Join-Path $results "checks.txt") -RedirectStandardError (Join-Path $results "checks-error.txt")
$null = $p.Handle   # keeps the handle open, or ExitCode comes back empty
$ended = $p.WaitForExit(1200000)   # the program ends itself after 15 minutes
if (-not $ended) { Stop-Process -Id $p.Id -Force }

# Step 6.
Copy-Item -Force (Join-Path $results "*") $Run
if (-not $ended) { Finish 2 "BLOCKED: the checks were stopped after 20 minutes" }
if ("$($p.ExitCode)" -eq "") { Finish 2 "BLOCKED: exit code unavailable" }
Finish $p.ExitCode "results copied; close the sandbox to discard everything else"
