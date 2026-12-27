<#
Records the accessibility events Ridge raises, to explain a screen reader that keeps talking. Run by
sandbox-run.ps1 -Accessibility as the throwaway user, once with Narrator off and once with it on.

It moves the pointer and clicks, so it refuses to run anywhere but the Sandbox's throwaway account.
Names are written only for Ridge and its page engine (synthetic pages); any other program is "other".
Exit codes: 0 every step went quiet, 1 events kept arriving with no input or a
refusal was not announced, 2 could not run.
#>
param([string]$Results = ".", [string]$BinDir = "", [string]$Label = "trace", [switch]$CompileOnly)

$ErrorActionPreference = "Stop"
trap { Write-Host "BLOCKED: $($_.Exception.Message)"; exit 2 }
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, WindowsBase
Add-Type -ReferencedAssemblies UIAutomationClient, UIAutomationTypes, WindowsBase, System.Collections, System.Collections.Concurrent, System.Diagnostics.Process, System.ComponentModel.Primitives, System.Runtime, System.Runtime.InteropServices, System.Runtime.Extensions -TypeDefinition @"
using System; using System.Collections.Concurrent; using System.Diagnostics; using System.Runtime.InteropServices; using System.Windows.Automation;
public static class Trace {
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint flags, int x, int y, uint data, UIntPtr extra);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int t, uint flags);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  public static readonly ConcurrentQueue<string> Lines = new ConcurrentQueue<string>();
  public static readonly Stopwatch Clock = new Stopwatch();
  static readonly ConcurrentDictionary<int, bool> ours = new ConcurrentDictionary<int, bool>();
  public static bool Ours(int pid) {
    return ours.GetOrAdd(pid, id => { try { using (var p = Process.GetProcessById(id)) return p.ProcessName == "Ridge.Shell" || p.ProcessName == "msedgewebview2"; } catch { return false; } });
  }
  static void Add(string kind, object source, string more) {
    var who = "(gone)";
    try { var c = ((AutomationElement)source).Current; who = Ours(c.ProcessId) ? c.ControlType.ProgrammaticName.Replace("ControlType.", "") + " '" + c.Name + "'" : "other"; } catch { }
    Lines.Enqueue(Clock.ElapsedMilliseconds + "\t" + kind + "\t" + who + more);
  }
  public static void Start(IntPtr window) {
    Clock.Restart();
    var root = AutomationElement.FromHandle(window);
    Automation.AddAutomationFocusChangedEventHandler((s, e) => Add("focus", s, ""));
    foreach (var id in new[] { SelectionItemPattern.ElementSelectedEvent, InvokePattern.InvokedEvent, TextPattern.TextChangedEvent, AutomationElementIdentifiers.LiveRegionChangedEvent }) {
      try { Automation.AddAutomationEventHandler(id, root, TreeScope.Subtree, (s, e) => Add(e.EventId.ProgrammaticName, s, "")); }
      catch (Exception x) { Lines.Enqueue("0\tnot-listening\t" + id.ProgrammaticName + " " + x.GetType().Name); }
    }
    Automation.AddAutomationPropertyChangedEventHandler(root, TreeScope.Subtree, (s, e) => Add(e.Property.ProgrammaticName, s, ""),
      AutomationElement.NameProperty, AutomationElement.IsOffscreenProperty, AutomationElement.IsEnabledProperty, AutomationElement.ItemStatusProperty, SelectionItemPattern.IsSelectedProperty);
    Automation.AddStructureChangedEventHandler(root, TreeScope.Subtree, (s, e) => Add("structure", s, " " + e.StructureChangeType));
  }
}
"@
if ($CompileOnly) { Write-Host "compiled"; exit 0 }
if ($env:USERNAME -ne "ridgelive" -or -not (Test-Path "C:\RidgeRun")) { Write-Host "BLOCKED: only for the Sandbox's throwaway account"; exit 2 }

[Trace]::SetProcessDPIAware() | Out-Null
$file = Join-Path $Results "accessibility-$Label.txt"
$script:noisy = 0; $script:missed = 0; $script:silent = 0
$p = Start-Process (Join-Path $BinDir "Shell\Ridge.Shell.exe") -PassThru
$end = (Get-Date).AddSeconds(120)
do { Start-Sleep -Milliseconds 300; $p.Refresh() } while ($p.MainWindowHandle -eq 0 -and (Get-Date) -lt $end)
if ($p.MainWindowHandle -eq 0) { throw "no window appeared" }
$window = [System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
function Find([string]$name) {
    $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
        (New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::NameProperty), $name))
}
# A tab is named after its page, so it is found by the start of its name among the things that can be selected.
function Tab([string]$site) {
    $can = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::IsSelectionItemPatternAvailableProperty), $true
    $window.FindAll([System.Windows.Automation.TreeScope]::Descendants, $can) | Where-Object { $_.Current.Name -match "^$site\b" } | Select-Object -First 1
}
# The page is shown once its document can be found.
do { Start-Sleep -Milliseconds 500 } while (-not (Find "This outside link is refused.") -and (Get-Date) -lt $end)
Start-Sleep 3
# In front of anything Narrator opens on its first start (-1 topmost; keep size and place).
[Trace]::SetWindowPos($p.MainWindowHandle, [IntPtr]::new(-1), 0, 0, 0, 0, 0x0003) | Out-Null
[Trace]::Start($p.MainWindowHandle)

function Step([string]$what, [string]$click, [switch]$Announced) {
    if ($click) {
        $r = $(if ($click -in "Alpha", "Beta") { Tab $click } else { Find $click }).Current.BoundingRectangle
        $x = [int]($r.X + $r.Width / 2); $y = [int]($r.Y + $r.Height / 2)
        $under = [System.Windows.Automation.AutomationElement]::FromPoint((New-Object System.Windows.Point $x, $y))
        if (-not [Trace]::Ours($under.Current.ProcessId)) { Add-Content $file "NOT RUN $($what): another window covers it"; $script:missed++; return }
        [Trace]::SetCursorPos($x, $y) | Out-Null
        [Trace]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); [Trace]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero)
    }
    $from = [Trace]::Clock.ElapsedMilliseconds
    Start-Sleep 10
    $events = @([Trace]::Lines.ToArray() | ForEach-Object { $t, $kind, $who = $_ -split "`t", 3; [pscustomobject]@{ at = [long]$t - $from; what = "$kind $who" } } | Where-Object { $_.at -ge -200 })
    # Six seconds is ample for a click to settle. What arrives after that, nobody asked for.
    $late = @($events | Where-Object { $_.at -gt 6000 })
    # A refusal must reach a screen reader: the status line reports itself as a changed live region.
    $said = @($events | Where-Object { $_.what -like "*LiveRegionChanged* Text 'Blocked in *" })
    $spoken = @($said | Where-Object { $_.what -like "*a link or page outside this tab.'" }).Count
    # Said once: with Narrator on, each event can arrive twice within milliseconds; a repeat comes 3 s later.
    $again = @($said | Where-Object { $_.at -gt $said[0].at + 1000 }).Count
    $verdict = if ($late.Count -gt 3) { $script:noisy++; "FAIL" } elseif ($Announced -and ($spoken -eq 0 -or $spoken -ne $said.Count -or $again)) { $script:silent++; "FAIL" } else { "PASS" }
    $line = "$verdict $($what): $($events.Count) events, $($late.Count) after 6 s$(if ($Announced) { ", $spoken announced, $again repeated" })"
    Write-Host $line
    Add-Content $file $line
    $events | Group-Object what | Sort-Object Count -Descending | Select-Object -First 25 | ForEach-Object { Add-Content $file "    $($_.Count) x $($_.Name)" }
    Add-Content $file "  in order:"
    $events | Select-Object -First 40 | ForEach-Object { Add-Content $file "    +$($_.at) ms $($_.what)" }
}
Step "no input" ""
Step "click Beta" "Beta"
Step "click Alpha" "Alpha"
Step "click Maximise" "Maximise or restore"
Step "click Restore" "Maximise or restore"
Step "click the outside link" "This outside link is refused." -Announced
Step "no input again" ""

$p.CloseMainWindow() | Out-Null
if (-not $p.WaitForExit(20000)) { Add-Content $file "NOTE Ridge did not close when asked"; Stop-Process -Id $p.Id -Force }
[Environment]::Exit($(if ($script:noisy -or $script:silent) { 1 } elseif ($script:missed) { 2 } else { 0 }))
