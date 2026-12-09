using DocPro.Web.Components.Pages.Documents;

namespace DocPro.Web.Tests;

/// <summary>
/// Concurrent-save spec §4.1: the entry screen runs its database operations one at a time, so a
/// second insert of a new record, or two saves reading the same row version, can no longer
/// overlap across an await.
/// </summary>
public sealed class EntryOperationGateTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_second_operation_waits_for_the_first_to_finish()
    {
        using var gate = new EntryOperationGate();
        var release = new TaskCompletionSource();
        var order = new List<string>();

        var first = gate.RunAsync(async () => { order.Add("first-start"); await release.Task; order.Add("first-end"); });
        var second = gate.RunAsync(() => { order.Add("second"); return Task.CompletedTask; });
        await Task.Delay(50, Ct);
        Assert.Equal(["first-start"], order);

        release.SetResult();
        await Task.WhenAll(first, second);
        Assert.Equal(["first-start", "first-end", "second"], order);
    }

    [Fact]
    public async Task IsBusy_is_true_only_while_an_operation_runs()
    {
        using var gate = new EntryOperationGate();
        var release = new TaskCompletionSource();
        var busyInside = false;

        Assert.False(gate.IsBusy);

        var running = gate.RunAsync(async () => { busyInside = gate.IsBusy; await release.Task; });
        Assert.True(gate.IsBusy);

        release.SetResult();
        await running;

        Assert.True(busyInside);
        Assert.False(gate.IsBusy);
    }

    [Fact]
    public async Task A_quiet_operation_holds_the_gate_without_showing_it_busy()
    {
        using var gate = new EntryOperationGate();
        var releaseQuiet = new TaskCompletionSource();
        var releaseLoud = new TaskCompletionSource();

        var quiet = gate.RunAsync(() => releaseQuiet.Task, quiet: true);
        var loud = gate.RunAsync(() => releaseLoud.Task);
        Assert.True(gate.IsBusy);
        Assert.False(gate.ShowsBusy);

        // The loud one queued behind it takes its turn and shows.
        releaseQuiet.SetResult();
        await quiet;
        Assert.True(gate.ShowsBusy);

        releaseLoud.SetResult();
        await loud;
        Assert.False(gate.ShowsBusy);
    }

    [Fact]
    public async Task A_failing_operation_frees_the_gate()
    {
        using var gate = new EntryOperationGate();
        await Assert.ThrowsAsync<InvalidOperationException>(() => gate.RunAsync(() => throw new InvalidOperationException()));
        Assert.False(gate.IsBusy);
        var ran = false;
        await gate.RunAsync(() => { ran = true; return Task.CompletedTask; });
        Assert.True(ran);
    }

    [Fact]
    public async Task An_operation_with_a_result_hands_it_back()
    {
        using var gate = new EntryOperationGate();

        var result = await gate.RunAsync(() => Task.FromResult(42));

        Assert.Equal(42, result);
        Assert.False(gate.IsBusy);
    }

    [Fact]
    public async Task After_dispose_operations_are_dropped_silently()
    {
        var gate = new EntryOperationGate();
        gate.Dispose();
        var ran = false;
        await gate.RunAsync(() => { ran = true; return Task.CompletedTask; });
        var result = await gate.RunAsync(() => { ran = true; return Task.FromResult("ran"); });
        Assert.False(ran);
        Assert.Null(result);
    }

    [Fact]
    public async Task An_operation_queued_when_the_screen_is_disposed_is_dropped()
    {
        var gate = new EntryOperationGate();
        var release = new TaskCompletionSource();
        var secondRan = false;

        var first = gate.RunAsync(() => release.Task);
        var second = gate.RunAsync(() => { secondRan = true; return Task.CompletedTask; });

        gate.Dispose();
        release.SetResult();
        await Task.WhenAll(first, second);

        Assert.False(secondRan);
    }
}
