using LidDock.Windows.Power;
using Xunit;

namespace LidDock.Tests;

public class PowerSchemeTests
{
    private static readonly Guid first = new("10000000-0000-0000-0000-000000000001");
    private static readonly Guid second = new("20000000-0000-0000-0000-000000000002");
    private readonly fakePlatform platform = new();

    [Fact]
    public void switchingPlansRestoresOnlyModifiedPlansWithoutReactivatingThem()
    {
        using var manager = new powerSchemeManager(platform);
        Assert.True(manager.applyClamshellAction(true, false));
        Assert.Equal((0u, 1u), platform.plans[first]);

        platform.active = second;
        Assert.True(manager.applyClamshellAction(true, true));
        Assert.Equal((2u, 1u), platform.plans[first]);
        Assert.Equal((0u, 0u), platform.plans[second]);

        platform.active = first;
        platform.plans[first] = (3, 2);
        using var restarted = new powerSchemeManager(platform);
        Assert.True(restarted.tryRestoreOriginalSettings());
        Assert.Equal((3u, 2u), platform.plans[first]);
        Assert.Equal((1u, 3u), platform.plans[second]);
        Assert.Equal(new[] { first, second }, platform.activations);
        Assert.Empty(platform.backups);
    }

    [Fact]
    public void repeatedApplicationsDoNotTriggerPowerNotifications()
    {
        using var manager = new powerSchemeManager(platform);
        Assert.True(manager.applyClamshellAction(true, true));
        Assert.True(manager.applyClamshellAction(true, true));
        Assert.Single(platform.activations);
        Assert.True(manager.tryRestoreOriginalSettings());
        Assert.True(manager.tryRestoreOriginalSettings());
        Assert.Equal(new[] { first, first }, platform.activations);
    }

    [Fact]
    public void failedInactiveRestoreSurvivesUntilBothPlansCanBeRecovered()
    {
        using var manager = new powerSchemeManager(platform);
        Assert.True(manager.applyClamshellAction(true, true));
        platform.active = second;
        platform.failure = "writeDc";
        Assert.False(manager.applyClamshellAction(true, true));
        Assert.Equal((2u, 1u), platform.backups[first]);
        platform.failure = null;
        using var restarted = new powerSchemeManager(platform);
        Assert.True(restarted.tryRestoreOriginalSettings());
        Assert.Equal((2u, 1u), platform.plans[first]);
        Assert.Equal((1u, 3u), platform.plans[second]);
        Assert.Empty(platform.backups);
    }

    [Fact]
    public void failedRecoveryDoesNotReactivateAnAlreadyAppliedPlan()
    {
        platform.backups[first] = (2, 1);
        platform.plans[first] = (0, 0);
        platform.active = second;
        platform.blockedPlan = first;
        using var manager = new powerSchemeManager(platform);
        Assert.False(manager.applyClamshellAction(true, true));
        Assert.False(manager.applyClamshellAction(true, true));
        Assert.Equal(new[] { second }, platform.activations);
        Assert.Equal((0u, 0u), platform.plans[second]);
        Assert.False(manager.tryRestoreOriginalSettings());
        Assert.Equal((1u, 3u), platform.plans[second]);
        Assert.Equal((2u, 1u), platform.backups[first]);
        Assert.DoesNotContain(second, platform.backups.Keys);
    }

    [Fact]
    public void backupAloneDoesNotOwnOrRestoreThePlan()
    {
        using var manager = new powerSchemeManager(platform);
        manager.backupOriginalSettings();
        Assert.Equal(2u, manager.getOriginalAcLidAction());
        Assert.Equal(1u, manager.getOriginalDcLidAction());
        platform.plans[first] = (1, 2);
        manager.restoreOriginalSettings();
        Assert.Equal((1u, 2u), platform.plans[first]);
        Assert.Empty(platform.activations);
    }

    [Theory]
    [InlineData("readAc")]
    [InlineData("readDc")]
    [InlineData("load")]
    [InlineData("save")]
    public void cannotOverrideWithoutReadableAndDurableOriginals(string failure)
    {
        using var manager = new powerSchemeManager(platform);
        platform.failure = failure;
        Assert.False(manager.applyClamshellAction(true, true));
        Assert.Equal((2u, 1u), platform.plans[first]);
        Assert.Empty(platform.activations);
        platform.failure = null;
        Assert.True(manager.applyClamshellAction(true, true));
        Assert.True(manager.tryRestoreOriginalSettings());
        Assert.Equal((2u, 1u), platform.plans[first]);
    }

    [Theory]
    [InlineData("writeAc")]
    [InlineData("writeDc")]
    [InlineData("activate")]
    public void partialApplyAndRestoreKeepBothOriginalsAcrossRestart(string failure)
    {
        using var manager = new powerSchemeManager(platform);
        platform.failure = failure;
        Assert.False(manager.applyClamshellAction(true, true));
        Assert.Equal((2u, 1u), platform.backups[first]);
        platform.failure = null;
        Assert.True(manager.applyClamshellAction(true, true));
        Assert.Equal((0u, 0u), platform.plans[first]);
        Assert.Contains(first, platform.activations);

        platform.failure = failure;
        Assert.False(manager.tryRestoreOriginalSettings());
        Assert.Equal((2u, 1u), platform.backups[first]);
        platform.failure = null;
        using var restarted = new powerSchemeManager(platform);
        restarted.backupOriginalSettings();
        Assert.True(restarted.applyClamshellAction(true, false));
        Assert.Equal((0u, 1u), platform.plans[first]);
        Assert.True(restarted.tryRestoreOriginalSettings());
        Assert.Equal((2u, 1u), platform.plans[first]);
        Assert.Empty(platform.backups);
    }

    [Fact]
    public void lostActiveSchemeDoesNotReuseStaleGuidOrForgetPendingRestore()
    {
        using var manager = new powerSchemeManager(platform);
        Assert.True(manager.applyClamshellAction(true, true));
        platform.active = null;
        Assert.False(manager.tryRestoreOriginalSettings());
        Assert.Equal((2u, 1u), platform.backups[first]);
        Assert.Equal((0u, 0u), platform.plans[first]);
        platform.active = second;
        Assert.True(manager.tryRestoreOriginalSettings());
        Assert.Equal((2u, 1u), platform.plans[first]);
        Assert.Equal(new[] { first }, platform.activations);
    }

    [Fact]
    public void switchDuringWriteCannotForcePreviousSchemeBackOn()
    {
        using var manager = new powerSchemeManager(platform);
        platform.switchOnWrite = true;
        Assert.False(manager.applyClamshellAction(true, true));
        Assert.Empty(platform.activations);
        Assert.True(manager.tryRestoreOriginalSettings());
        Assert.Equal((2u, 1u), platform.plans[first]);
        Assert.Equal((1u, 3u), platform.plans[second]);
        Assert.Empty(platform.activations);
    }

    [Fact]
    public void legacyOverrideIsBoundBeforeRetryingOnAnotherPlan()
    {
        platform.legacy = (2, 1);
        platform.plans[first] = (0, 0);
        platform.failure = "activate";
        using var manager = new powerSchemeManager(platform);
        Assert.False(manager.tryRestoreOriginalSettings());
        platform.active = second;
        platform.failure = null;
        using var restarted = new powerSchemeManager(platform);
        Assert.True(restarted.tryRestoreOriginalSettings());
        Assert.Equal((2u, 1u), platform.plans[first]);
        Assert.Equal((1u, 3u), platform.plans[second]);
        Assert.Empty(platform.activations);
        Assert.Empty(platform.backups);
    }

    [Fact]
    public void mismatchedLegacyBackupDoesNotOverwriteUnrelatedActivePlan()
    {
        platform.legacy = (2, 1);
        platform.active = second;
        using var manager = new powerSchemeManager(platform);
        Assert.False(manager.tryRestoreOriginalSettings());
        Assert.Equal((1u, 3u), platform.plans[second]);
        Assert.Empty(platform.activations);
        Assert.Equal(((uint?)2, (uint?)1), platform.legacy);
    }

    private sealed class fakePlatform : iPowerPlatform
    {
        public Guid? active = first;
        public Guid? blockedPlan;
        public string? failure;
        public bool switchOnWrite;
        public (uint? ac, uint? dc) legacy;
        public readonly Dictionary<Guid, (uint ac, uint dc)> plans = new() { [first] = (2, 1), [second] = (1, 3) };
        public readonly Dictionary<Guid, (uint ac, uint dc)> backups = new();
        public readonly List<Guid> activations = new();

        public Guid? getActiveScheme() => active;

        public uint? readAction(Guid id, bool ac) => failure == (ac ? "readAc" : "readDc")
            ? null : ac ? plans[id].ac : plans[id].dc;

        public bool writeAction(Guid id, bool ac, uint action)
        {
            if (id == blockedPlan || failure == (ac ? "writeAc" : "writeDc")) return false;
            plans[id] = ac ? (action, plans[id].dc) : (plans[id].ac, action);
            if (switchOnWrite) active = second;
            return true;
        }

        public bool activate(Guid id)
        {
            if (failure == "activate") return false;
            activations.Add(id);
            active = id;
            return true;
        }

        public Dictionary<Guid, (uint ac, uint dc)> loadBackups(out (uint? ac, uint? dc) old)
        {
            if (failure == "load") throw new IOException();
            old = legacy;
            return new(backups);
        }

        public void saveBackup(Guid id, (uint ac, uint dc) actions)
        {
            if (failure == "save") throw new UnauthorizedAccessException();
            backups[id] = actions;
        }

        public void removeBackup(Guid id) => backups.Remove(id);
        public void removeLegacyBackup() => legacy = default;
    }
}
