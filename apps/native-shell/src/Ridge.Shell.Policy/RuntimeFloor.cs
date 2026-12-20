namespace Ridge.Shell.Policy;

public static class RuntimeFloor
{
    /// <summary>
    /// The oldest Evergreen runtime accepted. The pinned SDK 1.0.4402.50 pairs with runtime 159,
    /// and Edge supports the three latest stable majors. Raise this together with the SDK.
    /// </summary>
    public const int MinimumMajor = 157;

    public static bool Accepts(string? version) =>
        // Preview channels append a word, as in "160.0.1.0 beta". They are not accepted.
        Version.TryParse(version, out var parsed) && parsed.Major >= MinimumMajor;
}
