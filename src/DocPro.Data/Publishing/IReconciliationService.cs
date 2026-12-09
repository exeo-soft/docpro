using DocPro.Data.Cataloguing;

namespace DocPro.Data.Publishing;

/// <summary>
/// Checks that records we believe are published are still on the target (PLAN.md §6.6). Read-only
/// by design: it reports drift and changes nothing, locally or remotely.
/// </summary>
public interface IReconciliationService
{
    /// <summary>
    /// Runs one pass, resuming from the previous run's cursor. Returns null when no target is
    /// configured — there is nothing to reconcile against, and recording an empty run would only
    /// make the admin page look like everything had been checked.
    /// </summary>
    /// <param name="triggeredBy">The administrator who asked for it, or null for the nightly run.</param>
    Task<ReconciliationRun?> RunAsync(string? triggeredBy, CancellationToken cancellationToken = default);

    Task<ReconciliationRun?> GetLatestAsync(CancellationToken cancellationToken = default);
}
