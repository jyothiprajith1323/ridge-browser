namespace Ridge.Shell.Policy;

/// <summary>What the host does with one intercepted request.</summary>
public enum Serve
{
    /// <summary>Answered with 403. Nothing reaches the network.</summary>
    Refuse,
    /// <summary>Answered from the application's own packaged files.</summary>
    Packaged,
    /// <summary>Left to the engine. Only the live harness can ask for this, and only for loopback.</summary>
    PassThrough,
}

public static class Serving
{
    /// <summary>
    /// Every request gets an answer from the host unless it is one of the tab's exact destinations on a
    /// loopback test server and the caller asked for that explicitly. The application never asks, so
    /// nothing it loads can reach a network.
    /// </summary>
    public static Serve Decide(FixtureTab tab, string uri, bool loopbackForTests)
    {
        if (!tab.MayLoad(uri)) return Serve.Refuse;
        if (tab.Host.EndsWith(".ridge.invalid", StringComparison.Ordinal)) return Serve.Packaged;
        return loopbackForTests && Uri.TryCreate(uri, UriKind.Absolute, out var parsed) && parsed.Host == "127.0.0.1"
            ? Serve.PassThrough
            : Serve.Refuse;
    }
}
