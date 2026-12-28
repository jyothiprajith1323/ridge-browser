using Ridge.Experience;
using Ridge.Profiles;

namespace Ridge.ProfilePage;

/// <summary>
/// The profile page, answered by <see cref="ProfileService"/>. The host starts the service first and ends it last.
/// After a switch the host builds a new engine and a new window content from <see cref="ProfileService.Current"/>.
///
/// Call it from the interface thread: it comes back there for its answers and for <see cref="Changed"/>. File work
/// is done elsewhere.
/// </summary>
public sealed class RidgeProfiles : IProfiles
{
    private readonly ProfileService service;
    private readonly Func<Task<bool>> closeViews;
    private IReadOnlyList<ProfileRow> rows;
    /// <summary>One reading at a time, so that an older one never replaces a newer one.</summary>
    private readonly SemaphoreSlim turn = new(1, 1);
    /// <summary>A change of this page reads the list itself, when its answer is back on the interface thread.</summary>
    private int busy;

    /// <param name="abilities">What the host allows. It leaves Switch out until kept profiles may be opened.</param>
    /// <param name="closeViews">As for <see cref="ProfileService.SwitchAsync"/>.</param>
    public RidgeProfiles(ProfileService service, ProfileAbility abilities, Func<Task<bool>> closeViews)
    {
        (this.service, Abilities, this.closeViews) = (service, abilities, closeViews);
        rows = Joined([]);
        service.Changed += () => { if (busy == 0) _ = Refresh(); };
    }

    public ProfileAbility Abilities { get; }
    public IReadOnlyList<ProfileRow> All => rows;
    public string CurrentId => service.Current?.Id ?? "";
    public MoveProgress? Move { get; private set; }
    public event Action? Changed;

    /// <summary>Reads the list again. Also after the checklist changed, which the service does not announce.</summary>
    public async Task Refresh()
    {
        await turn.WaitAsync();
        try
        {
            var current = service.Current;
            var (kept, move) = await Task.Run(() => (Read(service.List), current is { Kind: SessionKind.Profile } ? Read(() => service.Progress(ProfileId.Parse(current.Id))) : null));
            // Another window may be changing profiles. The list that is on screen stays until the next reading.
            if (kept is not null) rows = Joined(kept);
            Move = move is { Total: > 0 } ? new(move.Total, move.SignedIn, move.Skipped, move.Failed) : null;
        }
        finally { turn.Release(); }
        Changed?.Invoke();
    }

    private static T? Read<T>(Func<T> work) where T : class
    {
        try { return work(); }
        catch (ProfileException) { return null; }
    }

    /// <summary>A guest is not in the service's list, but it is what the person is in.</summary>
    private List<ProfileRow> Joined(IReadOnlyList<ProfileSummary> kept)
    {
        var all = kept.Select(p => new ProfileRow(p.Id.Value, p.Name ?? "Damaged profile", false, p.Damaged)).ToList();
        if (service.Current is { } now && all.All(p => p.Id != now.Id)) all.Insert(0, new(now.Id, now.Name, now.Persistence == Persistence.Disposable));
        return all;
    }

    public Task<string?> Create(string name) => Change(ProfileAbility.Create, () => Task.Run(() => service.Create(name, ProfileKind.Custom)));
    public Task<string?> Rename(string id, string name) => Change(ProfileAbility.Rename, () => Task.Run(() => service.Rename(ProfileId.Parse(id), name)));
    // These two start here, not elsewhere: the service comes back to this thread to close the views.
    public Task<string?> Switch(string id) => Change(ProfileAbility.Switch, () => service.SwitchAsync(ProfileId.Parse(id), closeViews));
    public Task<string?> Guest() => Change(ProfileAbility.Guest, () => service.SwitchToGuestAsync(closeViews));

    private async Task<string?> Change(ProfileAbility needed, Func<Task> work)
    {
        if (!Abilities.HasFlag(needed)) return "This version of the window cannot do that.";
        Interlocked.Increment(ref busy);
        try { await work(); }
        // Its sentences are fixed and hold no name and no path. Anything else is not known, so it is passed on.
        catch (ProfileException refused) { return refused.Message; }
        finally { Interlocked.Decrement(ref busy); }
        await Refresh();
        return null;
    }
}
