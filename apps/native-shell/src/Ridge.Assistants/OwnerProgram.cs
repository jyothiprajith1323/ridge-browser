using System.Diagnostics;
using System.Text;

namespace Ridge.Assistants;

/// <summary>What the program answered. The word is one of Ridge's own, or empty.</summary>
public sealed record Answer(int Code, string Text);

public interface IOwnerProgram
{
    /// <summary>Its full path, or null when setup has not put it there.</summary>
    string? Path { get; }
    /// <summary>Setup has made a workspace. Only its name is looked at; the file is never opened here.</summary>
    bool HasWorkspace { get; }
    /// <summary>Runs `ridge assistant ARGUMENTS` to its end, however long that takes.</summary>
    Task<Answer> Ask(params string[] arguments);
}

/// <summary>
/// The copy of ridge.exe that setup makes for the person's own commands. It has no terminal here, so it refuses
/// everything that would give an assistant more.
/// </summary>
public sealed class OwnerProgram(string home) : IOwnerProgram
{
    /// <summary>The folder that setup and the program use when nobody names another one.</summary>
    public static OwnerProgram Default() => new(System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ridge"));

    private string Place => System.IO.Path.Combine(home, "bin", OperatingSystem.IsWindows() ? "ridge.exe" : "ridge");
    private string Workspace => System.IO.Path.Combine(home, "assistant");

    public string? Path => File.Exists(Place) ? Place : null;
    public bool HasWorkspace => File.Exists(System.IO.Path.Combine(Workspace, "assistant.db"));

    public async Task<Answer> Ask(params string[] arguments)
    {
        var start = new ProcessStartInfo(Place)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = home,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        // Each argument by itself, so that no shell and no quoting takes part. The workspace is named, so that
        // a variable of this process cannot lead the program to another one.
        foreach (var one in (string[])["assistant", "--workspace", Workspace, .. arguments]) start.ArgumentList.Add(one);
        // Starting a program can take long on a slow disk, and this is called from the interface thread.
        return await Task.Run(async () =>
        {
            using var program = Process.Start(start) ?? throw new InvalidOperationException("The program did not start.");
            program.StandardInput.Close();
            // Both are read, or a full pipe would hold the program up. What it says on the second is not used.
            var (said, aside) = (program.StandardOutput.ReadToEndAsync(), program.StandardError.ReadToEndAsync());
            await Task.WhenAll(said, aside);
            // It is not ended early: then nobody would know whether the change was made.
            await program.WaitForExitAsync();
            return new Answer(program.ExitCode, (await said).Trim());
        });
    }
}
