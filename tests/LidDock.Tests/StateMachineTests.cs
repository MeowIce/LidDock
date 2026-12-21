using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Xunit;
using LidDock.Core.Contracts;
using LidDock.Core.Models;
using LidDock.Core.Services;
using LidDock.Core.StateMachine;

namespace LidDock.Tests;

public class fakePowerSchemeManager : iPowerSchemeManager
{
    public bool isClamshellActive { get; private set; }
    public bool isSleepTriggered { get; private set; }
    public int restoreCallCount { get; private set; }
    public bool lastAppliedToBattery { get; private set; }

    public void backupOriginalSettings()
    {
    }

    public bool applyClamshellAction(bool enableClamshell, bool applyToBattery)
    {
        isClamshellActive = enableClamshell;
        lastAppliedToBattery = applyToBattery;
        return true;
    }

    public void restoreOriginalSettings()
    {
        isClamshellActive = false;
        restoreCallCount++;
    }

    public int sleepAttempts { get; private set; }
    public int failuresBeforeSleep { get; set; }

    public bool triggerImmediateSleep()
    {
        isSleepTriggered = ++sleepAttempts > failuresBeforeSleep;
        return isSleepTriggered;
    }

    public uint? getOriginalAcLidAction() => 1u;
    public uint? getOriginalDcLidAction() => 1u;
    public uint? getCurrentAcLidAction() => isClamshellActive ? 0u : 1u;

    void IDisposable.Dispose() => dispose();

    public void dispose()
    {
    }
}

public class stateMachineTests
{
    private static readonly physicalDisplayInfo monitor = new("Monitor", displayTechnology.hdmi, false, false, "A");

    [Fact]
    public void honorsSavedSettingsOnFirstDisplayEvent()
    {
        var power = new fakePowerSchemeManager();
        using var machine = new clamshellStateMachine(power, new appSettings { enableClamshell = false });
        machine.updateDisplays([monitor]);
        Assert.False(power.isClamshellActive);
        Assert.Equal(clamshellState.normalMode, machine.getCurrentState());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void protectsClosedStartupWhenDetectionFails(bool lidFirst)
    {
        using var machine = new clamshellStateMachine(new fakePowerSchemeManager());
        if (lidFirst) machine.updateLidState(lidState.closed);
        machine.updateDisplays([], detectionFailed: true);
        if (!lidFirst) machine.updateLidState(lidState.closed);
        Assert.Equal(clamshellState.disconnectPending, machine.getCurrentState());
        machine.updateDisplays([monitor]);
        Assert.Equal(clamshellState.clamshellActive, machine.getCurrentState());
    }

    [Fact]
    public async Task settingsCannotPostponeEmergencySleep()
    {
        var power = new fakePowerSchemeManager();
        var settings = new appSettings { amphetawinUntilUtc = DateTime.MaxValue, emergencyFallbackSeconds = 2 };
        using var machine = new clamshellStateMachine(power, settings);
        machine.updateDisplays([monitor]);
        machine.updateLidState(lidState.closed);
        machine.updateDisplays([]);
        await Task.Delay(1100);
        settings.emergencyFallbackSeconds = 60;
        machine.updateSettings(settings);
        await Task.Delay(1300);
        Assert.Equal(clamshellState.enteringSleep, machine.getCurrentState());
        Assert.Equal(1, power.sleepAttempts);
    }

    [Theory]
    [InlineData(false, 1, clamshellState.enteringSleep)]
    [InlineData(true, 2, clamshellState.sleepFailed)]
    public async Task retriesRejectedSleepOnceAndReportsFailure(bool delayed, int failures, clamshellState expected)
    {
        var power = new fakePowerSchemeManager { failuresBeforeSleep = failures };
        using var machine = new clamshellStateMachine(power, new appSettings
        {
            sleepOnDisconnectWithLidClosed = delayed, disconnectDelaySeconds = 1
        });
        var warned = false;
        machine.onNotificationRequested += (_, _) => warned = true;
        machine.updateDisplays([monitor]);
        machine.updateLidState(lidState.closed);
        machine.updateDisplays([]);
        await Task.Delay(delayed ? 2400 : 1400);
        Assert.Equal(expected, machine.getCurrentState());
        Assert.Equal(2, power.sleepAttempts);
        Assert.True(warned);
    }

    [Fact]
    public async Task openingLidCancelsSleepRetry()
    {
        var power = new fakePowerSchemeManager { failuresBeforeSleep = 1 };
        using var machine = new clamshellStateMachine(power, new appSettings { sleepOnDisconnectWithLidClosed = false });
        machine.updateDisplays([monitor]);
        machine.updateLidState(lidState.closed);
        machine.updateDisplays([]);
        Assert.Equal(clamshellState.sleepFailed, machine.getCurrentState());
        machine.updateLidState(lidState.open);
        await Task.Delay(1200);
        Assert.Equal(clamshellState.normalMode, machine.getCurrentState());
        Assert.Equal(1, power.sleepAttempts);
    }
    [Fact]
    public void shouldTransitionToDockedLidOpenWhenDisplayConnected()
    {
        var fakePower = new fakePowerSchemeManager();
        using var machine = new clamshellStateMachine(fakePower);

        var displays = new List<physicalDisplayInfo>
        {
            new physicalDisplayInfo("Dell Monitor", displayTechnology.displayPortExternal, false, false, "path1")
        };

        machine.updateDisplays(displays);

        Assert.Equal(clamshellState.dockedLidOpen, machine.getCurrentState());
        Assert.True(fakePower.isClamshellActive);
    }

    [Fact]
    public void shouldTransitionToClamshellActiveWhenLidClosedWithDisplay()
    {
        var fakePower = new fakePowerSchemeManager();
        using var machine = new clamshellStateMachine(fakePower);

        var displays = new List<physicalDisplayInfo>
        {
            new physicalDisplayInfo("Dell Monitor", displayTechnology.displayPortExternal, false, false, "path1")
        };

        machine.updateDisplays(displays);
        machine.updateLidState(lidState.closed);

        Assert.Equal(clamshellState.clamshellActive, machine.getCurrentState());
        Assert.True(fakePower.isClamshellActive);
    }

    [Fact]
    public void shouldStartGracePeriodWhenDisplayDisconnectedWithLidClosed()
    {
        var fakePower = new fakePowerSchemeManager();
        using var machine = new clamshellStateMachine(fakePower);

        var displays = new List<physicalDisplayInfo>
        {
            new physicalDisplayInfo("Dell Monitor", displayTechnology.displayPortExternal, false, false, "path1")
        };

        machine.updateDisplays(displays);
        machine.updateLidState(lidState.closed);

        machine.updateDisplays(new List<physicalDisplayInfo>());

        Assert.Equal(clamshellState.disconnectPending, machine.getCurrentState());
    }

    [Fact]
    public void shouldCancelGracePeriodWhenDisplayReconnected()
    {
        var fakePower = new fakePowerSchemeManager();
        using var machine = new clamshellStateMachine(fakePower);

        var externalDisplay = new physicalDisplayInfo("Dell Monitor", displayTechnology.displayPortExternal, false, false, "path1");

        machine.updateDisplays(new List<physicalDisplayInfo> { externalDisplay });
        machine.updateLidState(lidState.closed);

        machine.updateDisplays(new List<physicalDisplayInfo>());
        Assert.Equal(clamshellState.disconnectPending, machine.getCurrentState());

        machine.updateDisplays(new List<physicalDisplayInfo> { externalDisplay });
        Assert.Equal(clamshellState.clamshellActive, machine.getCurrentState());
    }

    [Fact]
    public void shouldTransitionToNormalModeWhenLidOpenedAfterDisconnect()
    {
        var fakePower = new fakePowerSchemeManager();
        using var machine = new clamshellStateMachine(fakePower);

        var externalDisplay = new physicalDisplayInfo("Dell Monitor", displayTechnology.displayPortExternal, false, false, "path1");

        machine.updateDisplays(new List<physicalDisplayInfo> { externalDisplay });
        machine.updateLidState(lidState.closed);

        machine.updateDisplays(new List<physicalDisplayInfo>());
        Assert.Equal(clamshellState.disconnectPending, machine.getCurrentState());

        machine.updateLidState(lidState.open);
        Assert.Equal(clamshellState.normalMode, machine.getCurrentState());
        Assert.False(fakePower.isClamshellActive);
    }

    [Fact]
    public async Task shouldDisengageWhenAcPowerLostInAcOnlyProfile()
    {
        var fakePower = new fakePowerSchemeManager();
        using var machine = new clamshellStateMachine(fakePower);

        var settings = new appSettings
        {
            activeProfile = operationalProfileType.acOnly,
            disconnectDelaySeconds = 1,
            sleepOnDisconnectWithLidClosed = true
        };
        machine.updateSettings(settings);

        var externalDisplay = new physicalDisplayInfo("Dell Monitor", displayTechnology.displayPortExternal, false, false, "path1");
        machine.updateDisplays(new List<physicalDisplayInfo> { externalDisplay });
        machine.updatePowerInfo(new systemPowerInfo(powerSourceType.acPower, 100, false));
        machine.updateLidState(lidState.closed);

        Assert.Equal(clamshellState.clamshellActive, machine.getCurrentState());

        string? notificationTitle = null;
        string? notificationMessage = null;
        machine.onNotificationRequested += (title, msg) =>
        {
            notificationTitle = title;
            notificationMessage = msg;
        };

        machine.updatePowerInfo(new systemPowerInfo(powerSourceType.battery, 95, false));
        Assert.Equal(clamshellState.disconnectPending, machine.getCurrentState());
        Assert.NotNull(notificationTitle);
        Assert.Contains("AC Power", notificationTitle);
        Assert.NotNull(notificationMessage);

        await Task.Delay(1300);

        Assert.Equal(clamshellState.enteringSleep, machine.getCurrentState());
        Assert.False(fakePower.isClamshellActive);
        Assert.True(fakePower.isSleepTriggered);
    }

    [Fact]
    public void shouldApplyClamshellToBatteryForCustomProfileAboveThreshold()
    {
        var fakePower = new fakePowerSchemeManager();
        using var machine = new clamshellStateMachine(fakePower);

        var settings = new appSettings
        {
            activeProfile = operationalProfileType.custom,
            customRequireAcPower = false,
            minimumBatteryThreshold = 15
        };
        machine.updateSettings(settings);

        var externalDisplay = new physicalDisplayInfo("Dell Monitor", displayTechnology.displayPortExternal, false, false, "path1");
        machine.updateDisplays(new List<physicalDisplayInfo> { externalDisplay });
        machine.updatePowerInfo(new systemPowerInfo(powerSourceType.battery, 50, false));
        machine.updateLidState(lidState.closed);

        Assert.Equal(clamshellState.clamshellActive, machine.getCurrentState());
        Assert.True(fakePower.lastAppliedToBattery);
    }

    [Fact]
    public void shouldNotApplyClamshellToBatteryForCustomProfileRequiringAc()
    {
        var fakePower = new fakePowerSchemeManager();
        using var machine = new clamshellStateMachine(fakePower);

        var settings = new appSettings
        {
            activeProfile = operationalProfileType.custom,
            customRequireAcPower = true
        };
        machine.updateSettings(settings);

        var externalDisplay = new physicalDisplayInfo("Dell Monitor", displayTechnology.displayPortExternal, false, false, "path1");
        machine.updateDisplays(new List<physicalDisplayInfo> { externalDisplay });
        machine.updatePowerInfo(new systemPowerInfo(powerSourceType.acPower, 100, true));
        machine.updateLidState(lidState.closed);

        Assert.Equal(clamshellState.clamshellActive, machine.getCurrentState());
        Assert.False(fakePower.lastAppliedToBattery);
    }

    [Fact]
    public async Task shouldDisengageWhenAcPowerLostInCustomProfileRequiringAc()
    {
        var fakePower = new fakePowerSchemeManager();
        using var machine = new clamshellStateMachine(fakePower);

        var settings = new appSettings
        {
            activeProfile = operationalProfileType.custom,
            customRequireAcPower = true,
            disconnectDelaySeconds = 1,
            sleepOnDisconnectWithLidClosed = true
        };
        machine.updateSettings(settings);

        var externalDisplay = new physicalDisplayInfo("Dell Monitor", displayTechnology.displayPortExternal, false, false, "path1");
        machine.updateDisplays(new List<physicalDisplayInfo> { externalDisplay });
        machine.updatePowerInfo(new systemPowerInfo(powerSourceType.acPower, 100, false));
        machine.updateLidState(lidState.closed);

        Assert.Equal(clamshellState.clamshellActive, machine.getCurrentState());

        string? notificationTitle = null;
        string? notificationMessage = null;
        machine.onNotificationRequested += (title, msg) =>
        {
            notificationTitle = title;
            notificationMessage = msg;
        };

        machine.updatePowerInfo(new systemPowerInfo(powerSourceType.battery, 95, false));
        Assert.Equal(clamshellState.disconnectPending, machine.getCurrentState());
        Assert.NotNull(notificationTitle);
        Assert.Contains("AC Power", notificationTitle);
        Assert.DoesNotContain("AC Only", notificationMessage);

        await Task.Delay(1300);

        Assert.Equal(clamshellState.enteringSleep, machine.getCurrentState());
        Assert.False(fakePower.isClamshellActive);
        Assert.True(fakePower.isSleepTriggered);
    }

    [Fact]
    public async Task shouldStartGracePeriodWhenBatteryDropsBelowThresholdInCustomProfileWithoutAcRequirement()
    {
        var fakePower = new fakePowerSchemeManager();
        using var machine = new clamshellStateMachine(fakePower);

        var settings = new appSettings
        {
            activeProfile = operationalProfileType.custom,
            customRequireAcPower = false,
            minimumBatteryThreshold = 20,
            disconnectDelaySeconds = 1,
            sleepOnDisconnectWithLidClosed = true
        };
        machine.updateSettings(settings);

        var externalDisplay = new physicalDisplayInfo("Dell Monitor", displayTechnology.displayPortExternal, false, false, "path1");
        machine.updateDisplays(new List<physicalDisplayInfo> { externalDisplay });
        machine.updatePowerInfo(new systemPowerInfo(powerSourceType.acPower, 100, true));
        machine.updateLidState(lidState.closed);

        Assert.Equal(clamshellState.clamshellActive, machine.getCurrentState());

        string? notificationTitle = null;
        machine.onNotificationRequested += (title, _) => notificationTitle = title;

        machine.updatePowerInfo(new systemPowerInfo(powerSourceType.battery, 10, false));
        Assert.Equal(clamshellState.disconnectPending, machine.getCurrentState());
        Assert.Null(notificationTitle);

        await Task.Delay(1300);

        Assert.Equal(clamshellState.enteringSleep, machine.getCurrentState());
        Assert.False(fakePower.isClamshellActive);
        Assert.True(fakePower.isSleepTriggered);
    }

    [Fact]
    public void shouldEngageClamshellWithoutDisplayWhenDisplayNotRequired()
    {
        var fakePower = new fakePowerSchemeManager();
        using var machine = new clamshellStateMachine(fakePower);

        machine.updateSettings(new appSettings
        {
            activeProfile = operationalProfileType.smartDocked,
            requireExternalDisplay = false
        });

        machine.updateDisplays(new List<physicalDisplayInfo>());
        machine.updateLidState(lidState.closed);

        Assert.Equal(clamshellState.clamshellActive, machine.getCurrentState());
        Assert.True(fakePower.isClamshellActive);
    }

    [Fact]
    public void shouldStayActiveWhenDisplayDisconnectsIfDisplayNotRequired()
    {
        var fakePower = new fakePowerSchemeManager();
        using var machine = new clamshellStateMachine(fakePower);

        machine.updateSettings(new appSettings
        {
            activeProfile = operationalProfileType.smartDocked,
            requireExternalDisplay = false
        });

        var externalDisplay = new physicalDisplayInfo("Dell Monitor", displayTechnology.displayPortExternal, false, false, "path1");
        machine.updateDisplays(new List<physicalDisplayInfo> { externalDisplay });
        machine.updateLidState(lidState.closed);

        Assert.Equal(clamshellState.clamshellActive, machine.getCurrentState());

        machine.updateDisplays(new List<physicalDisplayInfo>());

        Assert.Equal(clamshellState.clamshellActive, machine.getCurrentState());
        Assert.True(fakePower.isClamshellActive);
    }

    [Fact]
    public async Task shouldReportGracePeriodCountdownWhileDisconnectPending()
    {
        var fakePower = new fakePowerSchemeManager();
        using var machine = new clamshellStateMachine(fakePower);

        var settings = new appSettings
        {
            activeProfile = operationalProfileType.acOnly,
            disconnectDelaySeconds = 2,
            sleepOnDisconnectWithLidClosed = true
        };
        machine.updateSettings(settings);

        var externalDisplay = new physicalDisplayInfo("Dell Monitor", displayTechnology.displayPortExternal, false, false, "path1");
        machine.updateDisplays(new List<physicalDisplayInfo> { externalDisplay });
        machine.updatePowerInfo(new systemPowerInfo(powerSourceType.acPower, 100, false));
        machine.updateLidState(lidState.closed);

        Assert.Equal(0, machine.getGraceRemainingSeconds());

        machine.updatePowerInfo(new systemPowerInfo(powerSourceType.battery, 95, false));
        Assert.Equal(clamshellState.disconnectPending, machine.getCurrentState());
        Assert.InRange(machine.getGraceRemainingSeconds(), 1, 2);

        await Task.Delay(2300);

        Assert.Equal(0, machine.getGraceRemainingSeconds());
    }

    [Fact]
    public void shouldBlockPowerSchemeWritesWhenUsingReadOnlyManager()
    {
        var fakePower = new fakePowerSchemeManager();
        var readOnlyPower = new readOnlyPowerSchemeManager(fakePower);
        using var machine = new clamshellStateMachine(readOnlyPower);

        machine.updateSettings(new appSettings
        {
            activeProfile = operationalProfileType.smartDocked,
            sleepOnDisconnectWithLidClosed = false
        });

        var externalDisplay = new physicalDisplayInfo("Dell Monitor", displayTechnology.displayPortExternal, false, false, "path1");
        machine.updateDisplays(new List<physicalDisplayInfo> { externalDisplay });
        machine.updateLidState(lidState.closed);

        Assert.Equal(clamshellState.clamshellActive, machine.getCurrentState());
        Assert.False(fakePower.isClamshellActive);

        machine.updateDisplays(new List<physicalDisplayInfo>());

        Assert.Equal(clamshellState.enteringSleep, machine.getCurrentState());
        Assert.Equal(0, fakePower.restoreCallCount);
        Assert.False(fakePower.isSleepTriggered);
        Assert.Equal(1u, readOnlyPower.getOriginalAcLidAction());
        Assert.Equal(1u, readOnlyPower.getCurrentAcLidAction());
    }

    [Fact]
    public async Task shouldPostponeSafetySleepWhileAmphetawinActive()
    {
        var fakePower = new fakePowerSchemeManager();
        using var machine = new clamshellStateMachine(fakePower);

        machine.updateSettings(new appSettings
        {
            activeProfile = operationalProfileType.smartDocked,
            disconnectDelaySeconds = 1,
            amphetawinUntilUtc = DateTime.UtcNow.AddSeconds(5),
            emergencyFallbackSeconds = 60
        });

        var externalDisplay = new physicalDisplayInfo("Dell Monitor", displayTechnology.displayPortExternal, false, false, "path1");
        machine.updateDisplays(new List<physicalDisplayInfo> { externalDisplay });
        machine.updateLidState(lidState.closed);
        Assert.Equal(clamshellState.clamshellActive, machine.getCurrentState());

        machine.updateDisplays(new List<physicalDisplayInfo>());
        Assert.Equal(clamshellState.disconnectPending, machine.getCurrentState());

        await Task.Delay(2200);
        Assert.False(fakePower.isSleepTriggered);
        Assert.Equal(clamshellState.disconnectPending, machine.getCurrentState());

        await Task.Delay(3400);
        Assert.True(fakePower.isSleepTriggered);
        Assert.Equal(clamshellState.enteringSleep, machine.getCurrentState());
    }

    [Fact]
    public async Task shouldCapAmphetawinPostponeWithEmergencyFallback()
    {
        var fakePower = new fakePowerSchemeManager();
        using var machine = new clamshellStateMachine(fakePower);

        machine.updateSettings(new appSettings
        {
            activeProfile = operationalProfileType.smartDocked,
            disconnectDelaySeconds = 1,
            amphetawinUntilUtc = DateTime.UtcNow.AddSeconds(30),
            emergencyFallbackSeconds = 2
        });

        var externalDisplay = new physicalDisplayInfo("Dell Monitor", displayTechnology.displayPortExternal, false, false, "path1");
        machine.updateDisplays(new List<physicalDisplayInfo> { externalDisplay });
        machine.updateLidState(lidState.closed);

        machine.updateDisplays(new List<physicalDisplayInfo>());
        Assert.Equal(clamshellState.disconnectPending, machine.getCurrentState());

        await Task.Delay(1200);
        Assert.False(fakePower.isSleepTriggered);

        await Task.Delay(1300);
        Assert.True(fakePower.isSleepTriggered);
        Assert.Equal(clamshellState.enteringSleep, machine.getCurrentState());
    }

    [Fact]
    public async Task shouldPostponeImmediateSleepPathWhileAmphetawinActive()
    {
        var fakePower = new fakePowerSchemeManager();
        using var machine = new clamshellStateMachine(fakePower);

        machine.updateSettings(new appSettings
        {
            activeProfile = operationalProfileType.smartDocked,
            disconnectDelaySeconds = 1,
            sleepOnDisconnectWithLidClosed = false,
            amphetawinUntilUtc = DateTime.UtcNow.AddSeconds(2),
            emergencyFallbackSeconds = 60
        });

        var externalDisplay = new physicalDisplayInfo("Dell Monitor", displayTechnology.displayPortExternal, false, false, "path1");
        machine.updateDisplays(new List<physicalDisplayInfo> { externalDisplay });
        machine.updateLidState(lidState.closed);
        Assert.Equal(clamshellState.clamshellActive, machine.getCurrentState());

        machine.updateDisplays(new List<physicalDisplayInfo>());
        Assert.False(fakePower.isSleepTriggered);
        Assert.Equal(clamshellState.disconnectPending, machine.getCurrentState());

        await Task.Delay(2500);
        Assert.True(fakePower.isSleepTriggered);
        Assert.Equal(clamshellState.enteringSleep, machine.getCurrentState());
    }

    [Fact]
    public async Task shouldRearmPendingSleepTimerWhenSettingsChange()
    {
        var fakePower = new fakePowerSchemeManager();
        using var machine = new clamshellStateMachine(fakePower);

        machine.updateSettings(new appSettings
        {
            activeProfile = operationalProfileType.smartDocked,
            disconnectDelaySeconds = 1,
            amphetawinUntilUtc = DateTime.UtcNow.AddSeconds(30),
            emergencyFallbackSeconds = 60
        });

        var externalDisplay = new physicalDisplayInfo("Dell Monitor", displayTechnology.displayPortExternal, false, false, "path1");
        machine.updateDisplays(new List<physicalDisplayInfo> { externalDisplay });
        machine.updateLidState(lidState.closed);

        machine.updateDisplays(new List<physicalDisplayInfo>());
        Assert.Equal(clamshellState.disconnectPending, machine.getCurrentState());

        machine.updateSettings(new appSettings
        {
            activeProfile = operationalProfileType.smartDocked,
            disconnectDelaySeconds = 1,
            amphetawinUntilUtc = DateTime.UtcNow.AddSeconds(2),
            emergencyFallbackSeconds = 60
        });

        await Task.Delay(1200);
        Assert.False(fakePower.isSleepTriggered);

        await Task.Delay(1500);
        Assert.True(fakePower.isSleepTriggered);
        Assert.Equal(clamshellState.enteringSleep, machine.getCurrentState());
    }

    [Fact]
    public void shouldOnlyEngageForSelectedDisplaysWhenSelectionModeIsEnabled()
    {
        var fakePower = new fakePowerSchemeManager();
        using var machine = new clamshellStateMachine(fakePower);

        machine.updateSettings(new appSettings
        {
            activeProfile = operationalProfileType.smartDocked,
            onlySelectedDisplaysTrigger = true,
            allowedDisplayPaths = new List<string> { "path1" }
        });

        var otherDisplay = new physicalDisplayInfo("Other Monitor", displayTechnology.hdmi, false, false, "path2");
        machine.updateDisplays(new List<physicalDisplayInfo> { otherDisplay });
        machine.updateLidState(lidState.closed);

        Assert.Equal(clamshellState.normalMode, machine.getCurrentState());
        Assert.False(fakePower.isClamshellActive);

        var selectedDisplay = new physicalDisplayInfo("Dell Monitor", displayTechnology.displayPortExternal, false, false, "path1");
        machine.updateDisplays(new List<physicalDisplayInfo> { selectedDisplay });

        Assert.Equal(clamshellState.clamshellActive, machine.getCurrentState());
        Assert.True(fakePower.isClamshellActive);
    }

    [Fact]
    public void shouldIgnoreDisplaySelectionWhenSelectionModeIsDisabled()
    {
        var fakePower = new fakePowerSchemeManager();
        using var machine = new clamshellStateMachine(fakePower);

        machine.updateSettings(new appSettings
        {
            activeProfile = operationalProfileType.smartDocked,
            allowedDisplayPaths = new List<string> { "path1" }
        });

        var otherDisplay = new physicalDisplayInfo("Other Monitor", displayTechnology.hdmi, false, false, "path2");
        machine.updateDisplays(new List<physicalDisplayInfo> { otherDisplay });
        machine.updateLidState(lidState.closed);

        Assert.Equal(clamshellState.clamshellActive, machine.getCurrentState());
        Assert.True(fakePower.isClamshellActive);
    }
}
