// A small runner with no packages. Every expected case must run and pass: a case that goes missing
// or is added without being listed fails the run.
using System.Diagnostics;
using Ridge.Shell.Tests;

var cases = Cases.All().Concat(LifecycleCases.All()).ToDictionary(c => c.Name, c => c.Body);
List<string> expected = [.. Cases.Expected(OperatingSystem.IsWindows()), .. LifecycleCases.Expected];
var failed = 0;
foreach (var name in expected)
{
    if (!cases.TryGetValue(name, out var body)) { Console.WriteLine($"MISSING {name}"); failed++; continue; }
    try { body(); Console.WriteLine($"PASS {name}"); }
    catch (Exception error) { Console.WriteLine($"FAIL {name}: {error.GetType().Name}: {error.Message}"); failed++; }
}
foreach (var name in cases.Keys.Except(expected)) { Console.WriteLine($"UNLISTED {name}"); failed++; }
Console.WriteLine($"{expected.Count - failed}/{expected.Count} expected cases passed");
return failed == 0 ? 0 : 1;
