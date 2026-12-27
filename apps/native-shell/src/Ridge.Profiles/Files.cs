using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ridge.Profiles;

/// <summary>Folder and file rules shared by profiles, temporary sessions and migration plans.</summary>
internal static class Files
{
    public const string Lock = "lock";

    // Strict: unknown fields, repeated fields, missing fields and nulls are all refused.
    private static readonly JsonSerializerOptions Json = new(JsonSerializerOptions.Strict)
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    public static bool IsLink(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    public static bool HasLink(string folder)
    {
        foreach (var entry in Directory.EnumerateFileSystemEntries(folder))
        {
            var attributes = File.GetAttributes(entry);
            if ((attributes & FileAttributes.ReparsePoint) != 0) return true;
            if ((attributes & FileAttributes.Directory) != 0 && HasLink(entry)) return true;
        }
        return false;
    }

    /// <summary>Makes the root if needed and refuses one that is redirected, foreign or another browser's.</summary>
    public static string Root(string path, Func<string, bool> ownedByCaller)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (OtherBrowsers.Owns(root)) throw new ProfileException(Problem.RealBrowserData);
        for (var at = root; at is not null; at = Path.GetDirectoryName(at))
        {
            if (Path.Exists(at) && IsLink(at)) throw new ProfileException(Problem.Redirected);
        }
        MakeFolder(root);
        if (!ownedByCaller(root)) throw new ProfileException(Problem.NotOurs);
        return root;
    }

    public static void MakeFolder(string path)
    {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(path);
        else Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    /// <returns>Null when something else holds it.</returns>
    public static FileStream? TryHold(string path)
    {
        try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) { return null; }
    }

    /// <summary>
    /// The engine keeps a file of this name open while it runs, so a browser that outlived its host
    /// is noticed. Call after <see cref="HasLink"/>: this walk would otherwise follow one.
    /// </summary>
    public static bool EngineRunning(string folder)
    {
        foreach (var live in Directory.EnumerateFiles(folder, "lockfile", SearchOption.AllDirectories))
        {
            try { new FileStream(live, FileMode.Open, FileAccess.ReadWrite, FileShare.None).Dispose(); }
            catch (IOException) { return true; }
        }
        return false;
    }

    /// <summary>A reader sees the old file or the new one, also after a crash part way.</summary>
    public static void Replace<T>(string path, T value)
    {
        var next = path + ".new";
        using (var stream = new FileStream(next, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, value, Json);
            stream.Flush(flushToDisk: true);
        }
        // On Windows a reader in another window can hold the old file for a moment.
        Patiently(() => { File.Move(next, path, overwrite: true); return true; });
    }

    /// <summary>For files whose content matters after a power cut.</summary>
    public static void WriteFlushed(string path, string text)
    {
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        stream.Write(System.Text.Encoding.UTF8.GetBytes(text));
        stream.Flush(flushToDisk: true);
    }

    /// <summary>Tries again when a file is held, for up to half a second. A missing file is not held.</summary>
    private static T Patiently<T>(Func<T> body)
    {
        for (var attempt = 0; ; attempt++)
        {
            try { return body(); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException
                && error is not (FileNotFoundException or DirectoryNotFoundException))
            {
                if (attempt == 20) throw new ProfileException(Problem.Busy);
                Thread.Sleep(25);
            }
        }
    }

    public static void WriteNew<T>(string path, T value)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            JsonSerializer.Serialize(stream, value, Json);
            stream.Flush(flushToDisk: true);
        }
        catch (IOException) when (Path.Exists(path)) { throw new ProfileException(Problem.FileExists); }
    }

    /// <summary>
    /// Everything read back is untrusted: capped before parsing, then parsed strictly. A file that
    /// is held is Busy and never BadFile, so a healthy profile is not taken for a damaged one.
    /// </summary>
    public static T Read<T>(string path, int limit) where T : class
    {
        try
        {
            if (IsLink(path)) throw new ProfileException(Problem.BadFile);
            using var stream = Patiently(() => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete));
            var data = new byte[limit + 1];
            var length = stream.ReadAtLeast(data, data.Length, throwOnEndOfStream: false);
            if (length > limit) throw new ProfileException(Problem.BadFile);
            return JsonSerializer.Deserialize<T>(data.AsSpan(0, length), Json) ?? throw new ProfileException(Problem.BadFile);
        }
        catch (Exception error) when (error is JsonException or IOException or NotSupportedException)
        {
            throw new ProfileException(Problem.BadFile);
        }
    }
}

/// <summary>Places that belong to installed browsers. A root inside one is refused, never read.</summary>
public static class OtherBrowsers
{
    private static readonly string[][] Places =
    [
        ["microsoft", "edge"], ["microsoft", "edge beta"], ["microsoft", "edge dev"], ["microsoft", "edge sxs"],
        ["google", "chrome"], ["google", "chrome beta"], ["google", "chrome dev"], ["google", "chrome sxs"],
        ["chromium"], ["google-chrome"], ["google-chrome-beta"], ["microsoft-edge"], ["microsoft-edge-dev"],
        ["bravesoftware"], ["vivaldi"], ["opera software"], ["mozilla"], [".mozilla"], ["firefox"], ["user data"],
    ];

    public static bool Owns(string path)
    {
        var parts = Path.GetFullPath(path).Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
            StringSplitOptions.RemoveEmptyEntries).Select(p => p.ToLowerInvariant()).ToArray();
        foreach (var place in Places)
        {
            for (var at = 0; at + place.Length <= parts.Length; at++)
            {
                if (parts.AsSpan(at, place.Length).SequenceEqual(place)) return true;
            }
        }
        // Inside a Chromium data folder under any other name.
        for (var at = Path.GetFullPath(path); at is not null; at = Path.GetDirectoryName(at))
        {
            if (File.Exists(Path.Combine(at, "Local State"))) return true;
        }
        return false;
    }
}
