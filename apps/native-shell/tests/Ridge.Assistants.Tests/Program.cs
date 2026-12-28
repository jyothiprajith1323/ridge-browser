// A small runner with no packages. Every expected case must run and pass: a case that goes missing
// or is added without being listed fails the run.
using Ridge.Assistants.Tests;

var cases = Cases.All().ToDictionary(c => c.Name, c => c.Body);
string[] expected =
[
    "the list is read as the program gives it", "no workspace is an empty list, and nothing is asked", "a program that is missing is said",
    "an earlier setup is named, and can still be stopped", "an answer that does not fit shows no list", "each change is one fixed command",
    "a refusal says that nothing was changed", "a lost answer is settled by reading again, or thrown", "it is read only while it is watched",
    "nothing is announced when nothing changed", "a slow look does not replace a newer one", "a limit that was not changed is not called done",
    "an assistant that has just closed counts as disconnected",
    "the real program answers, narrows and stops",
];
var failed = 0;
foreach (var name in expected)
{
    if (!cases.TryGetValue(name, out var body)) { Console.WriteLine($"MISSING {name}"); failed++; continue; }
    try { await body().WaitAsync(TimeSpan.FromMinutes(3)); Console.WriteLine($"PASS {name}"); }
    catch (Exception error) { Console.WriteLine($"FAIL {name}: {error.GetType().Name}: {error.Message}"); failed++; }
}
foreach (var name in cases.Keys.Except(expected)) { Console.WriteLine($"UNLISTED {name}"); failed++; }
Console.WriteLine($"{expected.Length - failed}/{expected.Length} expected cases passed");
return failed == 0 ? 0 : 1;
