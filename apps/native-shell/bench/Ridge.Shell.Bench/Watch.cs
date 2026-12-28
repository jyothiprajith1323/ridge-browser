using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Ridge.Shell.Bench;

/// <summary>
/// What the program did itself while it started, for --watch. Interface thread only. Every value adds up from
/// the start, except that operations are counted from the moment "start". The number at the end of a name is
/// the moment. Nothing is printed until the last one, so that printing is not measured.
///
///   at             milliseconds since the process started
///   uicpu          processor time of the interface thread, ms
///   hostcpu        processor time of this process, all threads, ms. The engine's processes are not in it
///   jit, jitui     time spent compiling methods, ms: on all threads, and on the interface thread
///   jitmethods     methods compiled
///   gczero, gcone, gctwo, gcpause    garbage collections of each generation, and their pauses, ms
///   ops, opsus     and the name of a priority: dispatcher operations that ended, and their time in microseconds.
///                  Clock time, not processor time. Drawing and layout are "render". An operation inside another
///                  is taken off the outer one. Window messages are not operations, so they are not here.
///                  Until "shown", "normal" also holds this program's own look every 20 ms
/// </summary>
internal sealed class Watch
{
    /// <summary>Before the application object, when the window is built, when it is first drawn, when the page was asked for, when its gate opened.</summary>
    public const int Start = 0, Built = 1, Rendered = 2, Ready = 3, Shown = 4;
    /// <summary>The moments from 5 on, in seconds after ready.</summary>
    private static readonly int[] Seconds = [1, 2, 3, 5, 7, 10];
    private const int Priorities = (int)DispatcherPriority.Send + 1;

    private readonly List<(string Name, long Value)> taken = [];
    private readonly long[] count = new long[Priorities];
    private readonly long[] ticks = new long[Priorities];
    private readonly Stack<(long Began, long Within)> running = new();

    public Watch()
    {
        var hooks = Dispatcher.CurrentDispatcher.Hooks;
        hooks.OperationStarted += (_, _) => running.Push((Stopwatch.GetTimestamp(), 0));
        hooks.OperationCompleted += (_, e) =>
        {
            if (!running.TryPop(out var one)) return;
            var whole = Stopwatch.GetTimestamp() - one.Began;
            var priority = Math.Clamp((int)e.Operation.Priority, 0, Priorities - 1);
            count[priority]++;
            ticks[priority] += whole - one.Within;
            if (running.TryPop(out var outer)) running.Push((outer.Began, outer.Within + whole));
        };
    }

    public void Take(int moment)
    {
        void Add(string name, long value) => taken.Add(($"{name}{moment}", value));
        Add("at", BenchProgram.Age);
        if (GetThreadTimes(GetCurrentThread(), out _, out _, out var kernel, out var user))
            Add("uicpu", (kernel + user) / TimeSpan.TicksPerMillisecond);
        Add("hostcpu", (long)Environment.CpuUsage.TotalTime.TotalMilliseconds);
        Add("jit", (long)JitInfo.GetCompilationTime().TotalMilliseconds);
        Add("jitui", (long)JitInfo.GetCompilationTime(currentThread: true).TotalMilliseconds);
        Add("jitmethods", JitInfo.GetCompiledMethodCount());
        Add("gczero", GC.CollectionCount(0));
        Add("gcone", GC.CollectionCount(1));
        Add("gctwo", GC.CollectionCount(2));
        Add("gcpause", (long)GC.GetTotalPauseDuration().TotalMilliseconds);
        for (var at = 0; at < Priorities; at++)
        {
            if (count[at] == 0) continue;
            var name = ((DispatcherPriority)at).ToString().ToLowerInvariant();
            Add($"ops{name}", count[at]);
            Add($"opsus{name}", (long)Stopwatch.GetElapsedTime(0, ticks[at]).TotalMicroseconds);
        }
    }

    /// <summary>Take the later moments. Called at ready.</summary>
    public async Task Follow()
    {
        var clock = Stopwatch.StartNew();
        for (var i = 0; i < Seconds.Length; i++)
        {
            var left = TimeSpan.FromSeconds(Seconds[i]) - clock.Elapsed;
            if (left > TimeSpan.Zero) await Task.Delay(left);
            Take(Shown + 1 + i);
        }
    }

    public void Print()
    {
        foreach (var (name, value) in taken) BenchProgram.Write(name, value);
        BenchProgram.Mark("watched");
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentThread();

    /// <summary>In units of 100 nanoseconds.</summary>
    [DllImport("kernel32.dll")]
    private static extern bool GetThreadTimes(IntPtr thread, out long created, out long ended, out long kernel, out long user);
}
