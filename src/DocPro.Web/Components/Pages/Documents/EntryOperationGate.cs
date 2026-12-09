namespace DocPro.Web.Components.Pages.Documents;

/// <summary>
/// Lets the entry screen run one database operation at a time (concurrent-save spec §4.1).
///
/// A Blazor circuit runs one piece of code at a time, but not one <em>operation</em> at a time:
/// every await hands the circuit to whatever is next — the two-second autosave, a second click on
/// Save, the next file of an attach. Two inserts of the same new record (its id only arrives when
/// the first one returns) and two saves reading the same row version (the second then reports
/// "changed by another user" against itself) both came from that overlap. Whatever goes through
/// here waits for the operation before it, so the one queued behind a first insert finds the id
/// and carries on with an update.
///
/// Not re-entrant, on purpose: an operation that calls <see cref="RunAsync(Func{Task})"/> again
/// waits for itself forever. The screen wraps the service calls, never handlers that call each
/// other (<c>PublishAsync</c> calls <c>SaveCoreAsync</c>).
/// </summary>
internal sealed class EntryOperationGate : IDisposable
{
    // Never disposed: SemaphoreSlim leaves its asynchronous waiters pending forever when it is
    // disposed and throws from the Release still owed by the running operation. It holds nothing
    // that needs releasing unless AvailableWaitHandle is read, which this never does.
    private readonly SemaphoreSlim turn = new(1, 1);
    private volatile bool disposed;
    private volatile bool currentIsQuiet;

    /// <summary>
    /// Whether an operation holds the gate right now — what the screen disables its Save, Publish
    /// and attach buttons on. Only those: the form stays editable while a save runs.
    /// </summary>
    public bool IsBusy => turn.CurrentCount == 0;

    /// <summary>
    /// Whether the screen should show the gate as busy — greyed-out buttons. False while the
    /// operation holding the gate is a quiet one (the autosave): it lasts a few milliseconds and
    /// comes every couple of seconds while typing, so greying the toolbar for it made the row
    /// blink. A click during it is not lost — it queues behind it like any other turn.
    /// </summary>
    public bool ShowsBusy => IsBusy && !currentIsQuiet;

    /// <summary>
    /// Runs <paramref name="operation"/> once every operation started before it has finished. An
    /// exception from it reaches the caller, and the gate is free again either way. Once the
    /// screen is gone the operation is dropped without running: there is no record left on screen
    /// for it to save, and nobody left to tell.
    /// </summary>
    /// <param name="quiet">Run without showing the gate as busy (<see cref="ShowsBusy"/>).</param>
    public async Task RunAsync(Func<Task> operation, bool quiet = false)
    {
        ArgumentNullException.ThrowIfNull(operation);
        await RunAsync(async () =>
        {
            await operation();
            return true;
        }, quiet);
    }

    /// <inheritdoc cref="RunAsync(Func{Task})"/>
    /// <returns>What the operation returned, or <c>default</c> if it was dropped.</returns>
    public async Task<T?> RunAsync<T>(Func<Task<T>> operation, bool quiet = false)
    {
        ArgumentNullException.ThrowIfNull(operation);
        if (disposed)
        {
            return default;
        }

        // No ConfigureAwait(false): the operation touches component state and has to resume on the
        // circuit's dispatcher, which is where this was called from.
        await turn.WaitAsync();
        currentIsQuiet = quiet;
        try
        {
            // Checked again: the screen may have gone while this one waited its turn.
            return disposed ? default : await operation();
        }
        finally
        {
            currentIsQuiet = false;
            turn.Release();
        }
    }

    /// <summary>Drops every operation that has not started yet; the one running finishes.</summary>
    public void Dispose() => disposed = true;
}
