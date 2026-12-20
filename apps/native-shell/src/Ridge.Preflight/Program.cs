// Measures whether this Windows session could run the live checks. It changes nothing, creates no
// profile and prints no account, machine, SID or path. It has no option that skips anything.
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;
using Ridge.Shell.Policy;
using Ridge.Windows;

var watchdog = new Thread(() => { Thread.Sleep(30_000); Console.WriteLine("preflight: TIMEOUT"); Environment.Exit(3); })
    { IsBackground = true };
watchdog.Start();

void Report(string name, object value) => Console.WriteLine($"{name}: {value}");

Report("os", Environment.OSVersion.Version);
Report("process-architecture", RuntimeInformation.ProcessArchitecture);
Report("dotnet-runtime", Environment.Version);
Report("webview2-sdk", typeof(CoreWebView2Environment).Assembly.GetName().Version!);

var token = Token.Current();
Report("token-elevated", token.Elevated);
Report("integrity-rid", $"0x{token.IntegrityRid:X4}");
var refusal = Privilege.Refusal(token);
Report("standard-user-session", refusal is null ? "yes" : $"no, {refusal}");

Report("user-interactive", Environment.UserInteractive);
Report("session-id", System.Diagnostics.Process.GetCurrentProcess().SessionId);
Report("window-station", Desktop.Name(Desktop.GetProcessWindowStation()));
Report("thread-desktop", Desktop.Name(Desktop.GetThreadDesktop(Desktop.GetCurrentThreadId())));
var input = Desktop.OpenInputDesktop(0, false, 0x0001);
Report("input-desktop-readable", input != IntPtr.Zero);
if (input != IntPtr.Zero) Desktop.CloseDesktop(input);

string? runtime = null;
try { runtime = CoreWebView2Environment.GetAvailableBrowserVersionString(); }
catch (WebView2RuntimeNotFoundException) { }
Report("webview2-runtime", runtime ?? "not found");

// Names only: values could hold paths.
var variables = Environment.GetEnvironmentVariables().Keys.Cast<string>()
    .Where(k => k.StartsWith("WEBVIEW2_", StringComparison.OrdinalIgnoreCase)).Order().ToArray();
Report("webview2-environment-overrides", variables.Length == 0 ? "none" : string.Join(",", variables));
foreach (var (hive, root) in new[] { ("machine", Registry.LocalMachine), ("user", Registry.CurrentUser) })
{
    using var key = root.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Edge\WebView2");
    var names = key?.GetSubKeyNames() ?? [];
    Report($"webview2-{hive}-policies", names.Length == 0 ? "none" : string.Join(",", names));
}

var eligible = refusal is null && Environment.UserInteractive && runtime is not null;
Report("live-verification", eligible ? "eligible" : "BLOCKED");
return 0;

internal static partial class Desktop
{
    public static string Name(IntPtr handle)
    {
        var buffer = new byte[256];
        return GetUserObjectInformationW(handle, 2, buffer, buffer.Length, out var used) && used >= 2
            ? Encoding.Unicode.GetString(buffer, 0, used - 2)
            : "unknown";
    }

    [LibraryImport("user32.dll")] public static partial IntPtr GetProcessWindowStation();
    [LibraryImport("user32.dll")] public static partial IntPtr GetThreadDesktop(uint thread);
    [LibraryImport("kernel32.dll")] public static partial uint GetCurrentThreadId();
    [LibraryImport("user32.dll")] public static partial IntPtr OpenInputDesktop(uint flags, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint access);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CloseDesktop(IntPtr desktop);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetUserObjectInformationW(IntPtr handle, int index, [Out] byte[] info, int length, out int needed);
}
