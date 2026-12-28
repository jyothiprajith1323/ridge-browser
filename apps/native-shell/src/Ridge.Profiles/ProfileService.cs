namespace Ridge.Profiles;

public enum SessionKind { Profile, Guest, Automation }

/// <summary>
/// One set of browser data in use. The engine needs the first four values and nothing else.
/// </summary>
/// <param name="Id">Opaque. For a kept profile it is the text of its <see cref="ProfileId"/>.</param>
/// <param name="BrowserData">For the engine only: the user data folder for exactly one environment.</param>
public sealed record BrowserSession(string Id, string Name, Persistence Persistence, string BrowserData, SessionKind Kind)
{
    /// <summary>A record prints every value, and the folder must not reach a log that way.</summary>
    public override string ToString() => $"{Kind} session";
}

/// <summary>A row of the profile page. A damaged profile has no name, kind, avatar or settings.</summary>
public sealed record ProfileSummary(
    ProfileId Id, string? Name, ProfileKind? Kind, Avatar? Avatar, ProfileSettings? Settings, bool Current)
{
    public bool Damaged => Name is null;
}

/// <param name="NotOpened">Why the wanted profile was not opened. A guest session is current instead.</param>
/// <param name="Profiles">What was finished, undone or kept from an earlier run.</param>
/// <param name="NotTidied">Why an earlier run's leftovers could not be looked at. The next start tries again.</param>
/// <param name="SessionsRemoved">Guest and automation sessions of an earlier run that are now gone.</param>
/// <param name="SessionsKept">Those still there: held by another window, or not removable yet.</param>
public sealed record Started(
    BrowserSession Current, Problem? NotOpened, Recovery Profiles, Problem? NotTidied, int SessionsRemoved, int SessionsKept);

/// <param name="LeftFiles">A guest session was closed and some of its files are still there. The next start tries again.</param>
public sealed record Switched(BrowserSession Current, bool LeftFiles);

/// <summary>
/// Everything the window and the profile page need, over <see cref="ProfileStore"/>,
/// <see cref="TemporarySessions"/> and <see cref="MigrationPlan"/>. One for each window.
///
/// Exactly one session is current between <see cref="StartAsync"/> and <see cref="ExitAsync"/>.
/// Automation sessions run beside it: they are never current, and nothing here gives one a profile.
///
/// Errors: every refusal is a <see cref="ProfileException"/> with a fixed code and sentence.
///
/// Threads: call from the interface thread. Async members do their file work elsewhere, and come back
/// for the callback, the event and the result. Other threads are safe too, but the callback and
/// the event then arrive there. The other members read or write small files and can wait up to two
/// seconds for another window. While one change runs, a second is refused with
/// <see cref="Problem.Changing"/>; reading always works.
/// </summary>
public sealed class ProfileService
{
    /// <summary>How long a closeViews callback may take before its engine counts as still running.</summary>
    public static readonly TimeSpan DefaultCloseLimit = TimeSpan.FromSeconds(30);

    /// <summary>The current session and what holds its folder: a profile or a guest session.</summary>
    private sealed class Held(BrowserSession session, OpenProfile? profile, TemporarySession? guest)
    {
        public BrowserSession Session { get; set; } = session;
        public OpenProfile? Profile { get; } = profile;
        public MigrationPlan? Plan { get; set; }

        /// <returns>False when a guest's files are still there.</returns>
        public bool Release()
        {
            Profile?.Dispose();
            return guest?.Close() ?? true;
        }
    }

    private sealed class Automation(TemporarySession session)
    {
        public TemporarySession Session { get; } = session;
        public bool Closing { get; set; }
    }

    private readonly ProfileStore store;
    private readonly TemporarySessions guests;
    private readonly TemporarySessions agents;
    private readonly TimeSpan closeLimit;
    private readonly Dictionary<string, Automation> automation = [];
    private volatile Held? current;
    private volatile bool exited;
    private int changing;

    /// <param name="root">Ridge's own folder. Profiles, guests and agents get a folder each inside it.</param>
    /// <param name="ownedByCaller">Whether a folder belongs to the person running Ridge.</param>
    public ProfileService(string root, Func<string, bool> ownedByCaller, TimeSpan? closeLimit = null)
    {
        this.closeLimit = closeLimit ?? DefaultCloseLimit;
        (store, guests, agents) = Guarded(() =>
        {
            var profiles = Path.Combine(root, "profiles");
            return (new ProfileStore(profiles, ownedByCaller),
                new TemporarySessions(Path.Combine(root, "guests"), TemporaryKind.Guest, profiles, ownedByCaller),
                new TemporarySessions(Path.Combine(root, "agents"), TemporaryKind.Agent, profiles, ownedByCaller));
        });
    }

    /// <summary>The list or the current session changed in this window. Changes by another window raise nothing.</summary>
    public event Action? Changed;

    /// <summary>Null before the start and after the exit.</summary>
    public BrowserSession? Current => current?.Session;

    public IReadOnlyList<ProfileSummary> List()
    {
        var open = current?.Profile?.Id;
        return Guarded(() => store.List().Select(p => Summary(p, open)).ToList());
    }

    /// <summary>
    /// Finishes what an earlier run left, then opens the wanted profile. Without one, or when it cannot
    /// be opened, a guest session is current. Call once, before anything else.
    /// </summary>
    public Task<Started> StartAsync(ProfileId? wanted = null) => Change(async () =>
    {
        if (current is not null) throw new ProfileException(Problem.NotAllowed);
        var (held, started) = await Task.Run(() => Guarded(() =>
        {
            // Tidying up must never keep a person out. What is left waits for the next start.
            Problem? untidy = null;
            T Tidy<T>(Func<T> work, T nothing)
            {
                try { return Guarded(work); }
                catch (ProfileException error) { untidy ??= error.Problem; return nothing; }
            }
            var recovery = Tidy(store.Recover, new Recovery(0, 0, 0, 0));
            var (guestsRemoved, guestsKept) = Tidy(guests.Sweep, (0, 0));
            var (agentsRemoved, agentsKept) = Tidy(agents.Sweep, (0, 0));
            Held? first = null;
            Problem? problem = null;
            if (wanted is { } id)
            {
                try { first = Guarded(() => Reserve(id)); }
                catch (ProfileException error) { problem = error.Problem; }
            }
            first ??= Reserve(null);
            return (first, new Started(first.Session, problem, recovery, untidy, guestsRemoved + agentsRemoved, guestsKept + agentsKept));
        }));
        current = held;
        return started;
    });

    /// <summary>
    /// Makes another profile current. Its place is taken first, then the current engine is stopped, and
    /// only then is the new BrowserData handed out. If any step fails the current session stays current.
    /// </summary>
    /// <param name="closeViews">
    /// Closes every view of the current session and waits for its browser process. True only when that
    /// process has gone. False, an exception or too long a wait all count as still running. It must be
    /// safe to call again after that. Not called when the profile is already current.
    /// </param>
    public Task<Switched> SwitchAsync(ProfileId id, Func<Task<bool>> closeViews) => SwitchTo(id, closeViews);

    /// <summary>Starts a new, empty guest session and makes it current. From a guest, that is a fresh one.</summary>
    /// <param name="closeViews">As for <see cref="SwitchAsync"/>.</param>
    public Task<Switched> SwitchToGuestAsync(Func<Task<bool>> closeViews) => SwitchTo(null, closeViews);

    private Task<Switched> SwitchTo(ProfileId? id, Func<Task<bool>> closeViews) => Change(async () =>
    {
        var before = current ?? throw new ProfileException(Problem.NotAllowed);
        if (id is not null && before.Profile?.Id == id) return new Switched(before.Session, false);
        var next = await Task.Run(() => Guarded(() => Reserve(id)));
        if (!await Stopped(closeViews))
        {
            await Task.Run(next.Release);
            throw new ProfileException(Problem.EngineRunning);
        }
        current = next;
        var clean = await Task.Run(before.Release);
        return new Switched(next.Session, !clean);
    });

    public ProfileSummary Create(string name, ProfileKind kind, Avatar? avatar = null) =>
        Edit(() => store.Create(name, kind, avatar));

    public ProfileSummary Rename(ProfileId id, string name) => Edit(() => store.Rename(id, name));

    public ProfileSummary SetAvatar(ProfileId id, Avatar avatar) => Edit(() => store.SetAvatar(id, avatar));

    public ProfileSummary SetSettings(ProfileId id, ProfileSettings settings) => Edit(() => store.SetSettings(id, settings));

    /// <summary>Gives a damaged profile a new name, kind and default settings. Its browser data stays.</summary>
    public ProfileSummary Repair(ProfileId id, string name, ProfileKind kind) => Edit(() => store.Repair(id, name, kind));

    /// <summary>
    /// Deletes a profile that is open nowhere. The person types its exact name, or its ID when it is damaged.
    /// </summary>
    /// <returns>False when it is gone from the list but some files are still held. The next start finishes.</returns>
    public Task<bool> DeleteAsync(ProfileId id, string typedName) =>
        Change(() => Task.Run(() => Guarded(() => store.Delete(id, typedName))));

    /// <summary>Numbers only, never a label. Works for every profile in the list, open or not.</summary>
    public Progress Progress(ProfileId id) => Guarded(() => store.Progress(id));

    /// <summary>
    /// The account checklist of the current profile, with its labels. The same object each time, until
    /// the profile is closed; after that it refuses to write. A guest session has none.
    /// </summary>
    public MigrationPlan Checklist()
    {
        var open = current;
        if (open?.Profile is null) throw new ProfileException(Problem.NotAllowed);
        lock (open) return open.Plan ??= Guarded(() => MigrationPlan.Load(open.Profile));
    }

    /// <summary>
    /// A new, empty session for automation, beside the current one. It takes no profile, so none can be given.
    /// </summary>
    public BrowserSession StartAutomation()
    {
        lock (automation)
        {
            if (current is null || exited) throw new ProfileException(Problem.NotAllowed);
            var session = Guarded(agents.Start);
            automation.Add(session.Name, new Automation(session));
            return new BrowserSession(session.Name, "Automation", session.Persistence, session.BrowserData, SessionKind.Automation);
        }
    }

    /// <param name="closeViews">As for <see cref="SwitchAsync"/>, for this session's own engine.</param>
    /// <returns>False when it is closed but some files are still held. The next start finishes.</returns>
    public async Task<bool> CloseAutomationAsync(string id, Func<Task<bool>> closeViews)
    {
        Automation closing;
        lock (automation)
        {
            closing = automation.GetValueOrDefault(id) ?? throw new ProfileException(Problem.Unknown);
            if (closing.Closing) throw new ProfileException(Problem.Changing);
            closing.Closing = true;
        }
        if (!await Stopped(closeViews))
        {
            lock (automation) closing.Closing = false;
            throw new ProfileException(Problem.EngineRunning);
        }
        lock (automation) automation.Remove(id);
        return await Task.Run(closing.Session.Close);
    }

    /// <summary>
    /// Closes the current session and every automation session, and removes the temporary ones. Nothing
    /// can be opened or changed afterwards. If an engine is still running nothing is closed: try again,
    /// or end the program, and the next start cleans up.
    /// </summary>
    /// <param name="closeViews">Stops every engine of this window, automation included. True only when all have gone.</param>
    /// <returns>False when some temporary files are still held. The next start finishes.</returns>
    public Task<bool> ExitAsync(Func<Task<bool>> closeViews) => Change(async () =>
    {
        var last = current ?? throw new ProfileException(Problem.NotAllowed);
        // Set before the callback, so that no automation session starts behind its back.
        lock (automation) exited = true;
        if (!await Stopped(closeViews))
        {
            exited = false;
            throw new ProfileException(Problem.EngineRunning);
        }
        List<Automation> rest;
        lock (automation)
        {
            // One that is already closing is removed by the call that closes it.
            rest = automation.Values.Where(a => !a.Closing).ToList();
            foreach (var one in rest) automation.Remove(one.Session.Name);
        }
        current = null;
        return await Task.Run(() => rest.Aggregate(last.Release(), (clean, one) => one.Session.Close() && clean));
    });

    private Held Reserve(ProfileId? id)
    {
        if (id is { } wanted)
        {
            var open = store.Open(wanted);
            return new Held(new BrowserSession(wanted.Value, open.Details.Name, open.Persistence, open.BrowserData, SessionKind.Profile), open, null);
        }
        var guest = guests.Start();
        return new Held(new BrowserSession(guest.Name, "Guest", guest.Persistence, guest.BrowserData, SessionKind.Guest), null, guest);
    }

    /// <summary>
    /// Whatever goes wrong in the callback, the engine has to be taken as running. The shell logs its own
    /// errors: passing one on could carry a path past the fixed sentences.
    /// </summary>
    private async Task<bool> Stopped(Func<Task<bool>> closeViews)
    {
        try { return await closeViews().WaitAsync(closeLimit); }
        catch (Exception) { return false; }
    }

    private ProfileSummary Edit(Func<ProfileEntry> change)
    {
        Begin();
        ProfileSummary summary;
        try
        {
            var entry = Guarded(change);
            if (current is { Profile: { } open } held && open.Id == entry.Id && entry.Details is { } details)
                held.Session = held.Session with { Name = details.Name };
            summary = Summary(entry, current?.Profile?.Id);
        }
        finally { End(); }
        Changed?.Invoke();
        return summary;
    }

    private async Task<T> Change<T>(Func<Task<T>> change)
    {
        Begin();
        T result;
        try { result = await change(); }
        finally { End(); }
        Changed?.Invoke();
        return result;
    }

    private void Begin()
    {
        if (Interlocked.Exchange(ref changing, 1) != 0) throw new ProfileException(Problem.Changing);
        if (!exited) return;
        End();
        throw new ProfileException(Problem.NotAllowed);
    }

    private void End() => Volatile.Write(ref changing, 0);

    private static ProfileSummary Summary(ProfileEntry p, ProfileId? open) =>
        new(p.Id, p.Details?.Name, p.Details?.Kind, p.Details?.Avatar, p.Details?.Settings, p.Id == open);

    /// <summary>The system's own error texts carry paths, so they become one fixed sentence.</summary>
    private static T Guarded<T>(Func<T> body)
    {
        try { return body(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { throw new ProfileException(Problem.Disk); }
    }
}
