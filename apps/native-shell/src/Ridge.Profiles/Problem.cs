namespace Ridge.Profiles;

/// <summary>Why a request was refused. Fixed words only: no path or name reaches a log from here.</summary>
public enum Problem
{
    Redirected, NotOurs, RealBrowserData, Overlapping, Busy, InUse, Unknown, BadName, NameTaken, TooMany,
    NotConfirmed, Damaged, Linked, BadFile, FileExists, NotAllowed, NotAccepted, Changing, EngineRunning, Disk,
}

public sealed class ProfileException(Problem problem) : Exception(Text(problem))
{
    public Problem Problem { get; } = problem;

    private static string Text(Problem problem) => problem switch
    {
        Problem.Redirected => "The folder is reached through a link, so it is not used.",
        Problem.NotOurs => "The folder was not made by Ridge or belongs to someone else.",
        Problem.RealBrowserData => "That folder belongs to another browser. Ridge never uses it.",
        Problem.Overlapping => "Agent sessions and profiles must be in separate folders.",
        Problem.Busy => "Another Ridge window is changing profiles. Try again.",
        Problem.InUse => "The profile is open. Close it first.",
        Problem.Unknown => "There is no such profile or account.",
        Problem.BadName => "Use 1 to 40 visible characters.",
        Problem.NameTaken => "That name is already used.",
        Problem.TooMany => "The limit is reached.",
        Problem.NotConfirmed => "The typed name does not match, so nothing was deleted.",
        Problem.Damaged => "The profile's description cannot be read. Its browser data was left alone.",
        Problem.Linked => "The profile contains a link, so nothing was deleted.",
        Problem.BadFile => "The file is not a valid Ridge file, so nothing was changed.",
        Problem.FileExists => "The file already exists.",
        Problem.NotAllowed => "That step does not follow from the current state.",
        Problem.NotAccepted => "Ridge has not passed its security acceptance, so no real account can be used.",
        Problem.Changing => "Ridge is still opening, closing or changing a profile. Wait a moment.",
        Problem.EngineRunning => "The browser engine has not stopped, so nothing was closed or deleted. Try again.",
        Problem.Disk => "Ridge could not read or write its files. Check the free space and try again.",
        _ => "The request was refused.",
    };
}
