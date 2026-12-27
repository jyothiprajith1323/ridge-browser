// A small runner with no packages, like Ridge.Shell.Tests. The count is checked, so a case that
// goes missing fails the run.
using Ridge.Profiles.Tests;

const int Expected = 43;
var failed = 0;
var ran = 0;
foreach (var (name, body) in ProfileCases.All().Concat(MigrationCases.All()))
{
    ran++;
    try { body(); Console.WriteLine($"PASS {name}"); }
    catch (Exception error) { Console.WriteLine($"FAIL {name}: {error.GetType().Name}: {error.Message}"); failed++; }
}
Console.WriteLine($"{ran - failed}/{Expected} expected cases passed");
return failed == 0 && ran == Expected ? 0 : 1;
