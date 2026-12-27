using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Ridge.Profiles;

/// <summary>A random name for a folder. The display name is never part of a path.</summary>
public readonly partial record struct ProfileId
{
    public string Value { get; }

    private ProfileId(string value) => Value = value;

    internal static ProfileId New() =>
        new(Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)));

    public static ProfileId Parse(string value) =>
        Form().IsMatch(value) ? new ProfileId(value) : throw new ProfileException(Problem.Unknown);

    public override string ToString() => Value;

    [GeneratedRegex(@"\A[0-9a-f]{32}\z")]
    private static partial Regex Form();
}

/// <summary>Kinds that are kept. Guest and agent sessions are temporary and are not profiles.</summary>
public enum ProfileKind { Personal, Development, Research, Company, Custom }

/// <summary>What the engine needs to know, apart from the label a person chose.</summary>
public enum Persistence { Disposable, Persistent }

public enum AvatarColour { Slate, Blue, Teal, Green, Amber, Violet, Rose }

public enum AvatarSymbol { Initial, Person, Code, Book, Building, Star }

/// <summary>Chosen from fixed lists, so no picture is read from disk or fetched.</summary>
public sealed record Avatar(AvatarSymbol Symbol, AvatarColour Colour)
{
    public static Avatar For(ProfileKind kind) => kind switch
    {
        ProfileKind.Personal => new(AvatarSymbol.Person, AvatarColour.Blue),
        ProfileKind.Development => new(AvatarSymbol.Code, AvatarColour.Teal),
        ProfileKind.Research => new(AvatarSymbol.Book, AvatarColour.Violet),
        ProfileKind.Company => new(AvatarSymbol.Building, AvatarColour.Slate),
        _ => new(AvatarSymbol.Initial, AvatarColour.Slate),
    };
}

/// <summary>Convenience only. Nothing here can weaken a security property, by having no such field.</summary>
public sealed record ProfileSettings(bool SidebarCollapsed, bool DiscardIdleTabs, bool RestoreTabs)
{
    public static readonly ProfileSettings Default = new(false, true, false);
}

/// <summary>What is stored about a profile, and also all that a backup holds.</summary>
public sealed record ProfileDetails(string Name, ProfileKind Kind, Avatar Avatar, ProfileSettings Settings)
{
    public const int LongestName = 40;

    internal ProfileDetails Checked()
    {
        if (!IsName(Name)) throw new ProfileException(Problem.BadName);
        if (!Enum.IsDefined(Kind) || !Enum.IsDefined(Avatar.Symbol) || !Enum.IsDefined(Avatar.Colour))
            throw new ProfileException(Problem.BadFile);
        return this;
    }

    /// <summary>
    /// Visible characters only: a control or direction-changing character could make one profile
    /// look like another in the switcher.
    /// </summary>
    public static bool IsName(string name)
    {
        if (name.Length is 0 or > LongestName || name != name.Trim()) return false;
        foreach (var rune in name.EnumerateRunes())
        {
            if (rune == Rune.ReplacementChar) return false; // includes half of a surrogate pair
            if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format
                or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned
                or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator) return false;
        }
        return name.IsNormalized(NormalizationForm.FormC);
    }

    public static bool SameName(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}

public sealed record ProfileEntry(ProfileId Id, ProfileDetails? Details)
{
    /// <summary>The description could not be read. The browser data is untouched; see Repair.</summary>
    public bool Damaged => Details is null;
}
