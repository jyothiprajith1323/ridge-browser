using System.Diagnostics;

namespace Ridge.Shell;

/// <summary>
/// Startup milestones in milliseconds since the process started, written once as one line to
/// standard error. Fixed names and integers only: no paths, addresses or titles. Nothing is
/// written when standard error is not redirected, which is the case for a normal launch.
/// </summary>
internal static class StartupMarks
{
    private static readonly DateTime Started = Process.GetCurrentProcess().StartTime;
    private static readonly List<(string Name, long Ms)> Marks = [];
    private static bool written;

    public static void Mark(string name)
    {
        if (written || Marks.Exists(m => m.Name == name)) return;
        Marks.Add((name, (long)(DateTime.Now - Started).TotalMilliseconds));
        // One line once the window is ready and the first page is drawn, in either order.
        if (Marks.Exists(m => m.Name == "ready") && Marks.Exists(m => m.Name == "shown0")) Write();
    }

    private static void Write()
    {
        if (written) return;
        written = true;
        if (!Console.IsErrorRedirected) return;
        Console.Error.WriteLine("ridge-startup-ms " + string.Join(" ", Marks.Select(m => $"{m.Name}={m.Ms}")));
        Console.Error.Flush();
    }
}
