namespace Ridge.Shell.Policy;

public static class RuntimeFloor
{
    /// <summary>
    /// The oldest Evergreen runtime accepted: two majors behind the 159 that the pinned SDK
    /// 1.0.4402.50 pairs with, so that a machine still updating can run the prototype. It is not a
    /// security floor. Microsoft ships security updates only to the latest Stable release.
    /// </summary>
    public const int MinimumMajor = 157;

    public static bool Accepts(string? version) =>
        // Preview channels append a word, as in "160.0.1.0 beta". They are not accepted.
        Version.TryParse(version, out var parsed) && parsed.Major >= MinimumMajor;
}
