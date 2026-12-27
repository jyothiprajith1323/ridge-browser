using System.Diagnostics;

namespace Ridge.Shell;

/// <summary>
/// The steps of closing in milliseconds, as one line on standard error when that is redirected: fixed names
/// and integers only. It also ends the program when closing hangs, since nobody can see the window any more.
/// The browser processes end with their host, and the next start removes the folder.
/// </summary>
internal sealed class CloseMarks
{
    /// <summary>More than the wait for the browser, and time to remove its data on a slow disk.</summary>
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(15);
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly List<string> marks = [];
    private readonly Timer limit;

    /// <param name="code">The code the program would end with, kept when it is not zero.</param>
    public CloseMarks(Func<int> code) =>
        // Not on the interface thread: that is the thread that may hang.
        limit = new Timer(_ =>
        {
            Mark("forced");
            Write();
            Environment.Exit(code() is var own and not 0 ? own : Program.CloseForced);
        }, null, Deadline, Timeout.InfiniteTimeSpan);

    public void Mark(string name) { lock (marks) marks.Add($"{name}={clock.ElapsedMilliseconds}"); }

    /// <param name="programEnds">Keep the limit until the program has ended. A test program goes on after its window.</param>
    public void Finished(bool programEnds)
    {
        if (!programEnds) limit.Dispose();
        Write();
    }

    private void Write()
    {
        if (!Console.IsErrorRedirected) return;
        lock (marks)
        {
            Console.Error.WriteLine("ridge-close-ms " + string.Join(" ", marks));
            Console.Error.Flush();
            marks.Clear();
        }
    }
}
