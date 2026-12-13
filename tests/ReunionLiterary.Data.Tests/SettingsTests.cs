using ReunionLiterary.Data.Tests.Infrastructure;

namespace ReunionLiterary.Data.Tests;

/// <summary>A.4 "Change setting / palette slot": both versioned, so history uses the values in force then.</summary>
public abstract class SettingsTests(IDatabaseProvider provider) : DataTestBase(provider)
{
    public sealed class Sqlite() : SettingsTests(SqliteProvider.Instance);

    public sealed class Postgres(PostgresServer server) : SettingsTests(server);

    [Fact]
    public async Task Settings_start_with_the_template_defaults_and_keep_their_history_A9()
    {
        var u = await H.CreateClassicAsync();
        var before = H.Tick();
        H.Tick();

        await H.Settings.SetSettingAsync(u.Id, "WordsPerPage", "300");

        Assert.Equal("350", (await H.Settings.GetSettingsAsync(u.Id, before))["WordsPerPage"]);
        var current = await H.Settings.GetSettingsAsync(u.Id);
        Assert.Equal("300", current["WordsPerPage"]);
        Assert.Equal("false", current["IsProtected"]);
    }

    [Fact]
    public async Task A_new_setting_key_can_be_added()
    {
        var u = await H.CreateClassicAsync();

        await H.Settings.SetSettingAsync(u.Id, "Custom", "x");

        Assert.Equal("x", (await H.Settings.GetSettingsAsync(u.Id))["Custom"]);
    }

    [Fact]
    public async Task Known_settings_refuse_values_of_the_wrong_type_A9()
    {
        var u = await H.CreateClassicAsync();

        await AssertFailsAsync(DataErrorCode.Invalid, () => H.Settings.SetSettingAsync(u.Id, "WordsPerPage", "abc"));
        await AssertFailsAsync(DataErrorCode.Invalid, () => H.Settings.SetSettingAsync(u.Id, "IsProtected", "yes"));
        Assert.Equal("350", (await H.Settings.GetSettingsAsync(u.Id))["WordsPerPage"]);
    }

    [Fact]
    public async Task Palette_slots_change_with_history_F72()
    {
        var u = await H.CreateClassicAsync();
        var before = H.Tick();
        H.Tick();

        await H.Settings.SetPaletteSlotAsync(u.Id, 1, "#AA0000", "needs revision");

        Assert.Equal("#FF0000", (await H.Settings.GetPaletteAsync(u.Id, before))[1].ColorHex);
        var slot = (await H.Settings.GetPaletteAsync(u.Id))[1];
        Assert.Equal("#AA0000", slot.ColorHex);
        Assert.Equal("needs revision", slot.Label);
        Assert.Equal(10, (await H.Settings.GetPaletteAsync(u.Id)).Count);
    }

    [Fact]
    public async Task Bad_palette_colors_are_refused()
    {
        var u = await H.CreateClassicAsync();

        await AssertFailsAsync(DataErrorCode.Invalid, () => H.Settings.SetPaletteSlotAsync(u.Id, 1, "red", null));
    }
}
