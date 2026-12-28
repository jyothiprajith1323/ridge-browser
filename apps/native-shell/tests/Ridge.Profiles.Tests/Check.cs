using Ridge.Profiles;

namespace Ridge.Profiles.Tests;

internal static class Check
{
    public static void True(bool value, string what = "condition")
    {
        if (!value) throw new InvalidOperationException($"not true: {what}");
    }

    public static void Same<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"expected {expected}, got {actual}");
    }

    public static void Refused(Problem problem, Action body)
    {
        try { body(); }
        catch (ProfileException error) { Same(problem, error.Problem); return; }
        throw new InvalidOperationException($"was not refused with {problem}");
    }

    public static void Refused(Problem problem, Func<Task> body) => Refused(problem, () => body().GetAwaiter().GetResult());

    public static T Wait<T>(Task<T> task) => task.GetAwaiter().GetResult();

    public static void Scratch(Action<string> body)
    {
        var folder = Directory.CreateTempSubdirectory("ridge-profiles-test-").FullName;
        try { body(folder); }
        finally
        {
            Unlink(folder);
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>A recursive delete fails on a Windows junction, so links go first, one by one.</summary>
    private static void Unlink(string folder)
    {
        foreach (var entry in Directory.GetDirectories(folder))
        {
            if ((File.GetAttributes(entry) & FileAttributes.ReparsePoint) != 0) Directory.Delete(entry);
            else Unlink(entry);
        }
    }

    public static ProfileStore Store(string folder) => new(Path.Combine(folder, "profiles"), _ => true);

    public static string FolderOf(ProfileStore store, ProfileEntry p) => Path.Combine(store.Root, "profile-" + p.Id);

    /// <summary>A junction on Windows, which needs no privilege, and a symbolic link elsewhere.</summary>
    public static void Link(string at, string target)
    {
        if (!OperatingSystem.IsWindows()) { Directory.CreateSymbolicLink(at, target); return; }
        using var made = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", at, target])
        { RedirectStandardOutput = true, UseShellExecute = false })!;
        made.WaitForExit();
        Same(0, made.ExitCode);
    }
}
