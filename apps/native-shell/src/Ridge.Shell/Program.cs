// Every check that can refuse to start runs before anything is written, and before any window.
// There are no command-line options.
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using Ridge.Shell.Policy;
using Ridge.Windows;

namespace Ridge.Shell;

internal static partial class Program
{
    public const int Ok = 0;
    public const int PrivilegeRefused = 10;
    public const int RuntimeRefused = 11;
    public const int DataFolderRefused = 12;
    public const int BrowserFailed = 13;
    /// <summary>Closing took too long, so the program ended without finishing. The next start cleans up.</summary>
    public const int CloseForced = 14;

    public static string DataRoot => Path.Combine(Path.GetTempPath(), "ridge-native-shell");

    [STAThread]
    private static int Main()
    {
        if (Start(out var session, out var runtime) is var code and not Ok) return code;
        var setup = new ShellSetup(session!, runtime!, Fixtures.Tabs, Path.Combine(AppContext.BaseDirectory, "Fixtures"));
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        var window = new ShellWindow(setup);
        app.Run(window);
        return window.ExitCode;
    }

    /// <summary>The checks, in order. Shared with the live harness so it cannot skip one.</summary>
    internal static int Start(out Session? session, out string? runtime)
    {
        session = null;
        runtime = null;
        if (Privilege.Refusal(Token.Current()) is { } reason)
        {
            return Refuse(PrivilegeRefused, $"Ridge will not start because {reason}. Run it as a standard user.");
        }

        // These variables can change engine flags. They are removed from this process only.
        foreach (var name in Environment.GetEnvironmentVariables().Keys.Cast<string>().ToArray())
        {
            if (name.StartsWith("WEBVIEW2_", StringComparison.OrdinalIgnoreCase))
                Environment.SetEnvironmentVariable(name, null);
        }

        try { runtime = CoreWebView2Environment.GetAvailableBrowserVersionString(); }
        catch (WebView2RuntimeNotFoundException) { }
        if (!RuntimeFloor.Accepts(runtime))
        {
            var found = runtime is null ? "none was found" : $"this computer has {runtime}";
            return Refuse(RuntimeRefused,
                $"Ridge needs the Microsoft Edge WebView2 Runtime {RuntimeFloor.MinimumMajor} or later, and {found}. " +
                "Get it from https://developer.microsoft.com/microsoft-edge/webview2/. Ridge downloads nothing.");
        }

        try
        {
            var store = new SessionStore(DataRoot, OwnedByThisUser);
            store.Prepare();
            store.SweepStale();
            session = store.Create();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return Refuse(DataFolderRefused, "Ridge could not make a private temporary data folder.");
        }
        return Ok;
    }

    private static bool OwnedByThisUser(string path)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var owner = new DirectoryInfo(path).GetAccessControl().GetOwner(typeof(SecurityIdentifier));
        return owner is not null && owner.Equals(identity.User);
    }

    private static int Refuse(int code, string message)
    {
        // Started from Explorer there is no error stream, so the reason needs a box.
        if (GetStdHandle(-12) == IntPtr.Zero) MessageBox.Show(message, "Ridge", MessageBoxButton.OK, MessageBoxImage.Stop);
        else Console.Error.WriteLine(message);
        return code;
    }

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr GetStdHandle(int which);
}
