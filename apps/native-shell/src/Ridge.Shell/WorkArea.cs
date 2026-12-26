using System.Runtime.InteropServices;

namespace Ridge.Shell;

/// <summary>
/// Windows maximises a window without a system frame over the whole monitor, taskbar included. This
/// answers its question about the maximised size with the free area of the monitor the window is on.
/// </summary>
internal static partial class WorkArea
{
    private const int GetMinMaxInfo = 0x0024;
    private const uint NearestMonitor = 2;

    /// <summary>A window hook. It never marks the message handled, so WPF still applies its own limits.</summary>
    public static IntPtr Hook(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != GetMinMaxInfo) return IntPtr.Zero;
        var monitor = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(MonitorFromWindow(window, NearestMonitor), ref monitor)) return IntPtr.Zero;
        var limits = Marshal.PtrToStructure<MinMaxInfo>(lParam);
        // The position is relative to the monitor, not to the desktop.
        limits.MaxX = monitor.WorkLeft - monitor.Left;
        limits.MaxY = monitor.WorkTop - monitor.Top;
        limits.MaxWidth = monitor.WorkRight - monitor.WorkLeft;
        limits.MaxHeight = monitor.WorkBottom - monitor.WorkTop;
        Marshal.StructureToPtr(limits, lParam, false);
        return IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public int ReservedX, ReservedY, MaxWidth, MaxHeight, MaxX, MaxY, MinTrackX, MinTrackY, MaxTrackX, MaxTrackY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size, Left, Top, Right, Bottom, WorkLeft, WorkTop, WorkRight, WorkBottom;
        public uint Flags;
    }

    [LibraryImport("user32.dll")]
    private static partial IntPtr MonitorFromWindow(IntPtr window, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
}
