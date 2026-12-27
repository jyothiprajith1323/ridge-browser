namespace Ridge.Profiles;

/// <summary>Words shown beside the checklist. The evidence for each is in docs/account-migration.md.</summary>
public static class Guidance
{
    public const string Rollback =
        "Sign out on the provider's page in Ridge, then end the Ridge session in the provider's own security settings. "
        + "To undo everything, delete the Ridge profile. Edge was never changed, so it still works as before.";

    public const string NotMoved =
        "Bookmarks, favourites, extensions, history, passwords, cookies and sessions are not moved.";

    public static string For(AccountProvider provider) => provider switch
    {
        AccountProvider.Microsoft => "Sign in on Microsoft's page. Approve with your authenticator, passkey or Windows Hello if asked.",
        AccountProvider.Google => "Google does not allow sign-in in embedded browsers, and Ridge is one. Keep using Google in Edge. Do not work around the refusal.",
        AccountProvider.GitHub => "Sign in on GitHub's page. Have your passkey, security key or authenticator ready, and your recovery codes stored safely.",
        AccountProvider.Organisation => "Ask your administrator first. A rule that requires a managed browser or device may refuse Ridge.",
        _ => "Sign in on the site's own page, using your password manager. Check the address before you type.",
    };

    public static string After(FailureReason reason) => reason switch
    {
        FailureReason.ProviderRefusedBrowser => "The provider does not accept this browser. Keep using Edge for this account, or skip it.",
        FailureReason.SecondFactorUnavailable => "Use another second factor you already set up, or a recovery code. Do not turn the second factor off.",
        FailureReason.PasskeyUnavailable => "Try the passkey on your phone or a security key, or another method the provider offers.",
        FailureReason.WrongAccount => "Sign out on the provider's page, then start this step again.",
        FailureReason.OrganisationPolicy => "Your organisation decides this. Keep using the browser it supports.",
        FailureReason.CancelledByPerson => "Nothing was changed. Start again when you are ready.",
        FailureReason.NetworkProblem => "Check the connection, then start this step again.",
        _ => "Start again, or skip this account and keep using Edge for it.",
    };
}
