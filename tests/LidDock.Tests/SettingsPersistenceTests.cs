using LidDock.Core.Models;
using Xunit;

namespace LidDock.Tests;

public class SettingsPersistenceTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("LidDock-");
    private string path => Path.Combine(directory.FullName, "settings.json");

    [Fact]
    public void languageSurvivesTrayChangesAndSwitchesBackWithoutChangingProfile()
    {
        File.WriteAllText(path, """{"activeProfile":"acOnly"}""");
        var ui = new settingsStore(path);
        var tray = new settingsStore(path);
        Assert.True(ui.tryLoad(out var original));
        Assert.False(original.useVietnamese);
        ui.update(s => s.useVietnamese = true);
        tray.update(s => s.amphetawinInfinite = true);
        Assert.True(ui.tryLoad(out var reloaded));
        Assert.True(reloaded.useVietnamese);
        Assert.Equal(operationalProfileType.acOnly, reloaded.activeProfile);
        ui.update(s => s.useVietnamese = false);
        Assert.True(tray.tryLoad(out var english));
        Assert.False(english.useVietnamese);
        Assert.True(english.amphetawinInfinite);
    }

    [Fact]
    public async Task concurrentTrayAndUiEditsMergeWithLatestSettings()
    {
        var ui = new settingsStore(path);
        var tray = new settingsStore(path);
        Assert.True(ui.tryLoad(out var initial));
        initial.disconnectDelaySeconds = 9;

        await Task.WhenAll(
            Task.Run(() => tray.update(s =>
            {
                s.activeProfile = operationalProfileType.acOnly;
                s.amphetawinInfinite = true;
                s.amphetawinUntilUtc = DateTime.MaxValue;
                s.autoAmphetawinOwned = false;
            })),
            Task.Run(() => ui.update(s => s.disconnectDelaySeconds = initial.disconnectDelaySeconds)));

        Assert.True(ui.tryLoad(out var saved));
        Assert.Equal(operationalProfileType.acOnly, saved.activeProfile);
        Assert.True(saved.amphetawinInfinite);
        Assert.Equal(DateTime.MaxValue, saved.amphetawinUntilUtc);
        Assert.Equal(9, saved.disconnectDelaySeconds);
    }

    [Fact]
    public void unchangedUpdatesDoNotRewriteTheFileOrLoseUnknownSettings()
    {
        const string original = """{"activeProfile":"custom","futureOption":42}""";
        File.WriteAllText(path, original);
        var store = new settingsStore(path);

        store.update(s => s.activeProfile = operationalProfileType.custom);
        Assert.Equal(original, File.ReadAllText(path));

        var saved = store.update(s => s.enableClamshell = false);
        Assert.False(saved.enableClamshell);
        Assert.Equal(operationalProfileType.custom, saved.activeProfile);
        using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(path));
        Assert.Equal(42, json.RootElement.GetProperty("futureOption").GetInt32());
    }

    [Theory]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("{\"activeProfile\":\"unsupported\"}")]
    public void damagedSettingsRequireExplicitRecoveryWithOriginalBackup(string damaged)
    {
        File.WriteAllText(path, damaged);
        var store = new settingsStore(path);

        Assert.False(store.tryLoad(out _));
        Assert.ThrowsAny<IOException>(() => store.update(s => s.enableClamshell = false));
        Assert.Equal(damaged, File.ReadAllText(path));

        store.update(s => s.enableClamshell = false, recover: true);
        var backup = Assert.Single(directory.GetFiles("*.bak"));
        Assert.Equal(damaged, File.ReadAllText(backup.FullName));
        Assert.True(store.tryLoad(out var saved));
        Assert.False(saved.enableClamshell);
    }

    [Fact]
    public void recoveryMergesPendingEditsIfTheFileWasRepairedWhilePrompting()
    {
        var store = new settingsStore(path);
        File.WriteAllText(path, "{");
        Assert.Throws<damagedSettingsException>(() => store.update(s => s.disconnectDelaySeconds = 7));
        File.WriteAllText(path, """{"activeProfile":"acOnly","amphetawinInfinite":true}""");

        var saved = store.update(s => s.disconnectDelaySeconds = 7, recover: true);

        Assert.Equal(operationalProfileType.acOnly, saved.activeProfile);
        Assert.True(saved.amphetawinInfinite);
        Assert.Equal(7, saved.disconnectDelaySeconds);
        Assert.Empty(directory.GetFiles("*.bak"));
    }

    [Fact]
    public void unreadableSettingsCannotBeResetEvenDuringRecovery()
    {
        const string original = "{\"enableClamshell\":false}";
        File.WriteAllText(path, original);
        var store = new settingsStore(path);

        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.False(store.tryLoad(out _));
            Assert.ThrowsAny<IOException>(() => store.update(s => s.enableClamshell = true, recover: true));
        }

        Assert.Equal(original, File.ReadAllText(path));
        Assert.Empty(directory.GetFiles("*.bak"));
    }

    [Fact]
    public void failedReplacementLeavesTheOriginalFileAndAllowsRetry()
    {
        const string original = """{"activeProfile":"acOnly"}""";
        File.WriteAllText(path, original);
        var store = new settingsStore(path);
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var error = Record.Exception(() => store.update(s => s.disconnectDelaySeconds = 10));
            Assert.True(error is IOException or UnauthorizedAccessException, error?.ToString());
        }

        Assert.Equal(original, File.ReadAllText(path));
        Assert.Empty(directory.GetFiles("*.tmp"));
        var saved = store.update(s => s.disconnectDelaySeconds = 10);
        Assert.Equal(operationalProfileType.acOnly, saved.activeProfile);
        Assert.Equal(10, saved.disconnectDelaySeconds);
    }

    public void Dispose() => directory.Delete(true);
}
