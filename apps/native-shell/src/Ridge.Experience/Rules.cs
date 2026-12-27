using System.Globalization;
using System.Text;

namespace Ridge.Experience;

/// <summary>Text that arrives from pages, files or the keyboard, made safe to draw.</summary>
public static class TextRules
{
    public const int MaxTitle = 200, MaxName = 40, MaxNote = 12000, MaxAddress = 2048;

    /// <summary>
    /// One line without control characters or invisible formatting such as direction overrides, which can
    /// make a title read as another site's name.
    /// </summary>
    public static string Clean(string? text, int max = MaxTitle)
    {
        var kept = new StringBuilder();
        var space = false;
        foreach (var rune in (text ?? "").EnumerateRunes())
        {
            var category = Rune.GetUnicodeCategory(rune);
            if (Rune.IsWhiteSpace(rune) || category is UnicodeCategory.Control) { space = kept.Length > 0; continue; }
            if (category is UnicodeCategory.Format or UnicodeCategory.OtherNotAssigned or UnicodeCategory.PrivateUse) continue;
            if (kept.Length + (space ? 1 : 0) + rune.Utf16SequenceLength > max) break;
            if (space) { kept.Append(' '); space = false; }
            kept.Append(rune.ToString());
        }
        return kept.ToString();
    }

    private static readonly System.Text.RegularExpressions.Regex Addresses = new(
        @"(?:[a-z][a-z0-9+.-]*://|\bwww\.)([^\s/?#:]*)|^((?:[\w-]+\.)+[a-z]{2,})/\S*$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>
    /// A page's own title, or its host when the title holds the address of another site. A page writes its title,
    /// so it could otherwise make its tab read as a bank's. "README.md" and "Node.js" are left alone.
    /// </summary>
    public static string TitleFor(string host, string title)
    {
        static string Bare(string name) => name.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? name[4..] : name;
        // Wide and other look-alike forms of the same letters are read as the plain ones.
        var plain = Clean(title).Normalize(NormalizationForm.FormKC);
        foreach (System.Text.RegularExpressions.Match match in Addresses.Matches(plain))
            if (!string.Equals(Bare(match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value), Bare(host), StringComparison.OrdinalIgnoreCase)) return host;
        return title;
    }

    /// <summary>A note keeps its lines and loses other control characters.</summary>
    public static string Note(string? text)
    {
        var clean = new string((text ?? "").Where(c => c is '\n' or '\t' || !char.IsControl(c)).ToArray());
        if (clean.Length <= MaxNote) return clean;
        return clean[..(char.IsHighSurrogate(clean[MaxNote - 1]) ? MaxNote - 1 : MaxNote)];
    }
}

public enum EntryKind { Empty, Address, Words, Refused }

/// <summary>What typed text means. Reading it sends nothing anywhere.</summary>
public sealed record Entry(EntryKind Kind, string Text)
{
    public static Entry Read(string? typed)
    {
        var text = (typed ?? "").Trim();
        if (text.Length == 0) return new(EntryKind.Empty, "");
        if (text.Any(char.IsControl)) return Refuse("An address cannot contain control characters.");
        if (text.Length > TextRules.MaxAddress) return Refuse("That address is too long.");
        var scheme = text.IndexOf(':');
        var explicitly = text.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        if (!explicitly)
        {
            if (text.Any(char.IsWhiteSpace)) return new(EntryKind.Words, text);
            if (scheme > 0 && text[..scheme].All(c => char.IsAsciiLetterOrDigit(c) || c is '+' or '-') &&
                !IsPort(text[(scheme + 1)..]))
                return Refuse("Only https addresses can be opened.");
            if (!text.Split('/', '?', '#')[0].Contains('.')) return new(EntryKind.Words, text);
            text = "https://" + text;
        }
        else if (text.Any(char.IsWhiteSpace)) return Refuse("An address cannot contain spaces.");

        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Host.Length == 0)
            return Refuse("That is not a complete address.");
        if (uri.UserInfo.Length > 0 || text["https://".Length..].Split('/', '?', '#')[0].Contains('@'))
            return Refuse("Addresses with a user name or password are not opened.");
        if (uri.HostNameType != UriHostNameType.Dns || IsNumber(uri.Host.TrimEnd('.').Split('.')[^1])) return Refuse("Numeric addresses are not opened.");
        if (uri.Host.Any(c => c > 127) || uri.Host.Split('.').Any(l => l.StartsWith("xn--", StringComparison.OrdinalIgnoreCase)))
            return Refuse("Names with international characters are not opened: they can imitate another site.");
        // Escaping can make an address longer than what was typed.
        if (uri.AbsoluteUri.Length > TextRules.MaxAddress) return Refuse("That address is too long.");
        return new(EntryKind.Address, uri.AbsoluteUri);
    }

    private static Entry Refuse(string why) => new(EntryKind.Refused, why);

    /// <summary>What follows the colon in name:8080/path. Two slashes make the part before it a scheme.</summary>
    private static bool IsPort(string rest) => rest.Split('/', '?', '#')[0] is { Length: > 0 } port && port.All(char.IsAsciiDigit);

    /// <summary>A browser reads a name whose last part is a number as a numeric address, also with a final dot.</summary>
    private static bool IsNumber(string label) =>
        label.All(char.IsAsciiDigit) || (label.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && label[2..].All(char.IsAsciiHexDigit));

    /// <summary>
    /// What may be written to disk: no query and no fragment, which can carry private values. Empty when it
    /// could not be opened again, so that what is saved can always be read back.
    /// </summary>
    public static string ForDisk(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return "";
        var kept = $"https://{uri.Authority}{uri.AbsolutePath}";
        return Read(kept) is { Kind: EntryKind.Address } entry && entry.Text == kept ? kept : "";
    }

    public static string HostOf(string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) ? uri.Host : "";
}
