using LidDock.Core.Models;
using LidDock.Windows.Watchers;
using Xunit;

namespace LidDock.Tests;

public class DisplayWatcherTests
{
    private static readonly physicalDisplayInfo monitor = new("Monitor", displayTechnology.hdmi, false, false, "monitor");

    [Theory]
    [InlineData(0u, "VGA", false)]
    [InlineData(1u, "S-Video", false)]
    [InlineData(4u, "DVI", false)]
    [InlineData(5u, "HDMI", false)]
    [InlineData(6u, "LVDS (Internal)", true)]
    [InlineData(11u, "eDP (Internal)", true)]
    [InlineData(13u, "UDI Embedded", true)]
    [InlineData(0x80000000u, "Internal Display", true)]
    public void nativeCodesIdentifyConnectorsAndBuiltInPanels(uint code, string label, bool isInternal)
    {
        var display = displayWatcher.createDisplay((displayTechnology)code, null, null);

        Assert.Equal(label, display.formattedTechnology);
        Assert.Equal(isInternal, display.isInternal);
    }

    [Fact]
    public async Task transientFailureWaitsForFreshTopologyWithoutPublishingAnEmptySet()
    {
        var delay = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = 0;
        using var watcher = new displayWatcher(() => ++attempts == 1 ? null : [monitor], () => delay.Task);
        var updates = new List<IReadOnlyList<physicalDisplayInfo>>();
        watcher.onDisplaysChanged += updates.Add;

        var refresh = watcher.refreshDisplaysAsync();
        Assert.False(refresh.IsCompleted);
        Assert.Empty(updates);
        delay.SetResult();
        await refresh;

        Assert.Equal(monitor, Assert.Single(Assert.Single(updates)));
        Assert.False(watcher.detectionFailed);
    }

    [Fact]
    public async Task repeatedFailuresClearPreviouslyConnectedOutputsWithoutPolling()
    {
        var attempts = 0;
        using var watcher = new displayWatcher(() => ++attempts == 1 ? [monitor] : null, () => Task.CompletedTask);
        var updates = new List<IReadOnlyList<physicalDisplayInfo>>();
        watcher.onDisplaysChanged += updates.Add;

        watcher.notifyDisplayConfigurationChanged();
        Assert.Equal(monitor, Assert.Single(Assert.Single(updates)));
        updates.Clear();
        await watcher.refreshDisplaysAsync();

        Assert.Equal(4, attempts);
        Assert.Empty(Assert.Single(updates));
        Assert.True(watcher.detectionFailed);
        Assert.Empty(watcher.queryConnectedDisplays());
    }

    [Fact]
    public async Task startupFailureAndVerifiedEmptyTopologyHaveDistinctNotificationStatus()
    {
        IReadOnlyList<physicalDisplayInfo>? result = null;
        using var watcher = new displayWatcher(() => result, () => Task.CompletedTask);
        var failures = new List<bool>();
        watcher.onDisplaysChanged += displays => failures.Add(watcher.detectionFailed);

        await watcher.refreshDisplaysAsync();
        result = [];
        Assert.Empty(watcher.queryConnectedDisplays());
        Assert.True(watcher.detectionFailed);
        watcher.notifyDisplayConfigurationChanged();

        Assert.Equal(new[] { true, false }, failures);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task supersededOrDisposedRefreshSkipsPendingRetry(bool dispose)
    {
        var delay = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = 0;
        using var watcher = new displayWatcher(() => ++attempts == 1 ? null : [monitor], () => delay.Task);
        var updates = new List<IReadOnlyList<physicalDisplayInfo>>();
        watcher.onDisplaysChanged += updates.Add;

        var pending = watcher.refreshDisplaysAsync();
        if (dispose)
        {
            watcher.dispose();
        }
        else
        {
            watcher.notifyDisplayConfigurationChanged();
        }
        delay.SetResult();
        await pending;

        Assert.Equal(dispose ? 1 : 2, attempts);
        Assert.Equal(dispose ? 0 : 1, updates.Count);
    }

    [Fact]
    public async Task newerDisconnectWinsEvenWhenAnOlderRetryIsAlreadyQuerying()
    {
        var attempts = 0;
        Action? disconnect = null;
        IReadOnlyList<physicalDisplayInfo>? query()
        {
            switch (++attempts)
            {
                case 1:
                    return null;
                case 2:
                    disconnect!();
                    return [monitor];
                default:
                    return [];
            }
        }

        using var watcher = new displayWatcher(query, () => Task.CompletedTask);
        disconnect = watcher.notifyDisplayConfigurationChanged;
        var updates = new List<IReadOnlyList<physicalDisplayInfo>>();
        watcher.onDisplaysChanged += updates.Add;

        await watcher.refreshDisplaysAsync();

        Assert.Empty(Assert.Single(updates));
        Assert.False(watcher.detectionFailed);
    }
}
