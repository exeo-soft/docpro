using System.Text.Json;
using DocPro.Data.Settings;
using DocPro.Data.Shortcuts;
using NSubstitute;

namespace DocPro.Data.Tests;

public sealed class ShortcutServiceTests
{
    [Fact]
    public async Task An_instance_that_has_never_been_configured_gets_the_defaults()
    {
        var bindings = await Service(stored: null).GetAsync(Token);

        Assert.Equal(ShortcutCatalog.Actions, bindings.Select(b => b.Action), StringComparer.Ordinal);
        Assert.Equal("KeyS", Binding(bindings, ShortcutCatalog.Save).Code);
    }

    /// <summary>
    /// The screen renders off this list, so a setting written by an older build must not be able to
    /// leave an action out of it — the operator would lose a shortcut with nothing to say why.
    /// </summary>
    [Fact]
    public async Task An_action_missing_from_storage_comes_back_on_its_default_key()
    {
        var partial = Json([new() { Action = ShortcutCatalog.Save, Code = "KeyQ", Ctrl = true }]);

        var bindings = await Service(partial).GetAsync(Token);

        Assert.Equal(ShortcutCatalog.Actions.Count, bindings.Count);
        Assert.Equal("KeyQ", Binding(bindings, ShortcutCatalog.Save).Code);
        Assert.Equal("F2", Binding(bindings, ShortcutCatalog.FocusTitle).Code);
    }

    [Fact]
    public async Task An_action_the_code_no_longer_has_is_dropped()
    {
        var withGhost = Json([new() { Action = "SendByPigeon", Code = "KeyG", Ctrl = true }]);

        var bindings = await Service(withGhost).GetAsync(Token);

        Assert.DoesNotContain(bindings, b => string.Equals(b.Action, "SendByPigeon", StringComparison.Ordinal));
        Assert.Equal(ShortcutCatalog.Actions.Count, bindings.Count);
    }

    [Fact]
    public async Task A_setting_that_is_not_json_falls_back_to_the_defaults_rather_than_throwing()
    {
        var bindings = await Service("not json at all").GetAsync(Token);

        Assert.Equal(ShortcutCatalog.Actions.Count, bindings.Count);
    }

    [Fact]
    public async Task Two_actions_on_one_keystroke_are_refused()
    {
        var bindings = ShortcutCatalog.CreateDefaults().ToList();
        var copy = Binding(bindings, ShortcutCatalog.Copy);
        copy.Code = "KeyS";
        copy.Ctrl = true;
        copy.Alt = false;

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Service(stored: null).SaveAsync(bindings, Token));

        Assert.Contains("Ctrl+KeyS", error.Message, StringComparison.Ordinal);
    }

    /// <summary>The same key under a different modifier is a different keystroke, not a clash.</summary>
    [Fact]
    public async Task The_same_key_under_another_modifier_is_allowed()
    {
        var settings = Substitute.For<IInstanceSettingsService>();
        var bindings = ShortcutCatalog.CreateDefaults().ToList();
        Binding(bindings, ShortcutCatalog.Copy).Code = "KeyS";

        await new ShortcutService(settings).SaveAsync(bindings, Token);

        await settings.Received(1).SetAsync("EntryForm", "Shortcuts", Arg.Any<string>(), isSecret: false, Arg.Any<CancellationToken>());
    }

    /// <summary>Unbound is a legal state, so two of them must not read as a collision on "".</summary>
    [Fact]
    public async Task More_than_one_action_may_be_left_unbound()
    {
        var settings = Substitute.For<IInstanceSettingsService>();
        var bindings = ShortcutCatalog.CreateDefaults().ToList();
        Binding(bindings, ShortcutCatalog.Copy).Code = null;
        Binding(bindings, ShortcutCatalog.Paste).Code = null;

        await new ShortcutService(settings).SaveAsync(bindings, Token);

        await settings.Received(1).SetAsync("EntryForm", "Shortcuts", Arg.Any<string>(), isSecret: false, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_keystroke_the_browser_keeps_for_itself_is_refused()
    {
        var bindings = ShortcutCatalog.CreateDefaults().ToList();
        Binding(bindings, ShortcutCatalog.Save).Code = "KeyW";

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Service(stored: null).SaveAsync(bindings, Token));

        Assert.Contains("Ctrl+KeyW", error.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The whole reason bindings store a physical key: a default of "s" would stop firing the
    /// moment a cataloguer switched the layout to Greek and that key started reporting "σ".
    /// </summary>
    [Fact]
    public void Every_default_is_stored_as_a_physical_key_code()
    {
        string[] characters = ["s", "n", "p", "c", "v", "+", "-", "0", "σ"];

        foreach (var binding in ShortcutCatalog.CreateDefaults().Where(b => b.IsBound))
        {
            Assert.DoesNotContain(binding.Code!, characters, StringComparer.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void No_two_defaults_share_a_keystroke()
    {
        var combinations = ShortcutCatalog.CreateDefaults().Where(b => b.IsBound).Select(b => b.Combination);

        Assert.Distinct(combinations, StringComparer.Ordinal);
    }

    [Fact]
    public void No_default_is_a_keystroke_the_browser_keeps() =>
        Assert.DoesNotContain(ShortcutCatalog.CreateDefaults(), ShortcutCatalog.IsReserved);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static ShortcutBinding Binding(IEnumerable<ShortcutBinding> bindings, string action) =>
        bindings.Single(b => string.Equals(b.Action, action, StringComparison.Ordinal));

    private static string Json(List<ShortcutBinding> bindings) =>
        JsonSerializer.Serialize(bindings, (JsonSerializerOptions?)null);

    private static ShortcutService Service(string? stored)
    {
        var settings = Substitute.For<IInstanceSettingsService>();
        settings.GetAsync("EntryForm", "Shortcuts", Arg.Any<CancellationToken>()).Returns(stored);
        return new ShortcutService(settings);
    }
}
