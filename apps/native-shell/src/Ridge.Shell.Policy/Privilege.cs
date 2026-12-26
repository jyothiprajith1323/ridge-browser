namespace Ridge.Shell.Policy;

/// <summary>What the process token says. Read by the host; judged here.</summary>
public readonly record struct TokenFacts(bool Elevated, int IntegrityRid);

public static class Privilege
{
    public const int Medium = 0x2000;
    public const int High = 0x3000;

    /// <summary>Why the shell must not start, or null for an ordinary standard-user process.</summary>
    public static string? Refusal(TokenFacts token)
    {
        if (token.Elevated) return "it is running elevated";
        if (token.IntegrityRid >= High) return "it is running above normal integrity";
        // Below medium is not a session this prototype was designed or tested for.
        if (token.IntegrityRid < Medium) return "it is running below normal integrity";
        return null;
    }
}
