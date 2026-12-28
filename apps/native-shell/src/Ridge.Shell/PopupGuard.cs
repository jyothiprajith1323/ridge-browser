using System.Runtime.InteropServices;
using Ridge.Shell.Policy;

namespace Ridge.Shell;

/// <summary>
/// Keeps the engine's popups off the origin. A tall tooltip of a page is as high as the screen, and it is placed over
/// the window's top bar. The engine has no setting for it, so this listens for the engine's windows and moves such a
/// popup down to the page. Windows tells about it afterwards: for a moment it can still be seen.
/// </summary>
/// <remarks>Made, used and disposed on the interface thread, which receives the events.</remarks>
internal sealed partial class PopupGuard : IDisposable
{
    private const uint Shown = 0x8002, Moved = 0x800B;
    private const uint Root = 2;
    private const uint NoSize = 0x0001, NoOrder = 0x0004, NoActivate = 0x0010, NoOwnerOrder = 0x0200, NoWait = 0x4000;

    private readonly Func<Box?> bar;
    private readonly Heard heard; // kept, or the callback would be collected
    private uint watched;
    private IntPtr[] hooks = [];

    private delegate void Heard(IntPtr hook, uint what, IntPtr window, int part, int child, uint thread, uint time);

    /// <param name="bar">The part above the page, in screen pixels, or null while it is not shown.</param>
    public PopupGuard(Func<Box?> bar) => (this.bar, heard) = (bar, OnWindow);

    /// <summary>Listen to a browser process, which owns its pages' popups. Only one runs at a time.</summary>
    public void Watch(uint browser)
    {
        if (watched == browser) return;
        Dispose();
        watched = browser;
        var call = Marshal.GetFunctionPointerForDelegate(heard);
        hooks = [SetWinEventHook(Shown, Shown, 0, call, browser, 0, 0), SetWinEventHook(Moved, Moved, 0, call, browser, 0, 0)];
    }

    /// <summary>Whether Windows accepted both hooks. For the live checks.</summary>
    public bool Listening => hooks.Length == 2 && hooks.All(hook => hook != 0);

    private void OnWindow(IntPtr hook, uint what, IntPtr window, int part, int child, uint thread, uint time)
    {
        // Only a window itself, not a part of it such as its caret, and only one that stands on its own.
        if (part != 0 || child != 0 || window == 0 || GetAncestor(window, Root) != window || !IsWindowVisible(window)) return;
        // A system dialog, such as the file chooser, shows Windows' own text and can be moved by the person.
        if (!Named(window).StartsWith("Chrome_WidgetWin_", StringComparison.Ordinal)) return;
        if (bar() is not { } above || !GetWindowRect(window, out var at)) return;
        if (PopupPlace.Moved(new(at.Left, at.Top, at.Right, at.Bottom), above) is { } top)
            SetWindowPos(window, 0, at.Left, top, 0, 0, NoSize | NoOrder | NoActivate | NoOwnerOrder | NoWait);
    }

    private static unsafe string Named(IntPtr window)
    {
        var name = stackalloc char[64];
        return new string(name, 0, Math.Max(0, GetClassName(window, name, 64)));
    }

    public void Dispose()
    {
        foreach (var hook in hooks) if (hook != 0) UnhookWinEvent(hook);
        hooks = [];
        watched = 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Edges
    {
        public int Left, Top, Right, Bottom;
    }

    [LibraryImport("user32.dll")]
    private static partial IntPtr SetWinEventHook(uint from, uint to, IntPtr module, IntPtr call, uint process, uint thread, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnhookWinEvent(IntPtr hook);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetAncestor(IntPtr window, uint which);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(IntPtr window);

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW")]
    private static unsafe partial int GetClassName(IntPtr window, char* name, int size);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(IntPtr window, out Edges at);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
}
