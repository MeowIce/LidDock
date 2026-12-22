using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LidDock.Core.Contracts;
using LidDock.Core.Models;
using LidDock.Core.Profiles;

namespace LidDock.Core.StateMachine;

public class clamshellStateMachine : iClamshellStateMachine
{
    private readonly iPowerSchemeManager powerManager;
    private readonly object syncLock = new object();
    private clamshellState currentState = clamshellState.normalMode;
    private CancellationTokenSource? gracePeriodCts;
    private long disconnectStartedMs;
    private long graceDeadlineMs;
    private long emergencyDeadlineMs;
    private bool displayDetectionFailed;
    private CancellationTokenSource? emergencyWatchdogCts;
    private lidState currentLidState = lidState.open;
    private IReadOnlyList<physicalDisplayInfo> currentDisplays = Array.Empty<physicalDisplayInfo>();
    private systemPowerInfo currentPowerInfo = new systemPowerInfo(powerSourceType.unknown, 100, false);
    private appSettings settings;

    public event Action<clamshellState>? onStateChanged;
    public event Action<string, string>? onNotificationRequested;

    public clamshellStateMachine(iPowerSchemeManager powerManager, appSettings? initialSettings = null)
    {
        this.powerManager = powerManager;
        settings = initialSettings ?? new appSettings();
    }

    public clamshellState getCurrentState()
    {
        lock (syncLock)
        {
            return currentState;
        }
    }

    public int getGraceRemainingSeconds()
    {
        lock (syncLock)
        {
            if (currentState != clamshellState.disconnectPending)
            {
                return 0;
            }

            return (int)Math.Ceiling(Math.Max(0, graceDeadlineMs - Environment.TickCount64) / 1000.0);
        }
    }

    public void updateSettings(appSettings newSettings)
    {
        lock (syncLock)
        {
            settings = newSettings;
            evaluateState();
            if (currentState == clamshellState.disconnectPending)
            {
                scheduleSleep();
            }
        }
    }

    public void updateLidState(lidState state)
    {
        lock (syncLock)
        {
            currentLidState = state;
            evaluateState();
        }
    }

    public void updateDisplays(IReadOnlyList<physicalDisplayInfo> displays, bool detectionFailed = false)
    {
        lock (syncLock)
        {
            displayDetectionFailed = detectionFailed;
            currentDisplays = displays;
            evaluateState();
        }
    }

    public void updatePowerInfo(systemPowerInfo powerInfo)
    {
        lock (syncLock)
        {
            currentPowerInfo = powerInfo;
            evaluateState();
        }
    }

    private bool hasEligibleExternalDisplay()
    {
        return currentDisplays.Any(d =>
        {
            if (d.isInternal)
            {
                return false;
            }
            if (settings.ignoreVirtualDisplays && d.isVirtual)
            {
                return false;
            }
            if (settings.ignoreWirelessDisplays && d.technology == displayTechnology.miracast)
            {
                return false;
            }
            if (settings.onlySelectedDisplaysTrigger && (settings.allowedDisplayPaths is null || !settings.allowedDisplayPaths.Contains(d.devicePath)))
            {
                return false;
            }
            return true;
        });
    }

    private void evaluateState()
    {
        var hasExternal = hasEligibleExternalDisplay();
        var isClamshellPermitted = profileEvaluator.shouldAllowClamshell(settings, currentPowerInfo, hasExternal);
        var isLidClosed = currentLidState == lidState.closed;

        if ((hasExternal || !settings.requireExternalDisplay) && isClamshellPermitted)
        {
            if (currentState == clamshellState.disconnectPending &&
                profileEvaluator.requiresAcPower(settings))
            {
                onNotificationRequested?.Invoke(
                    uiText.pick("LidDock - AC Power Restored", "LidDock - Đã kết nối lại nguồn điện"),
                    uiText.pick("AC power reconnected. Clamshell mode resumed.",
                        "Máy đã kết nối lại với nguồn điện. Chế độ gập máy đã hoạt động trở lại."));
            }

            cancelGracePeriod();

            var allowBattery = settings.activeProfile switch
            {
                operationalProfileType.alwaysClamshell => true,
                operationalProfileType.smartDocked => currentPowerInfo.batteryPercent >= settings.minimumBatteryThreshold,
                operationalProfileType.acOnly => false,
                operationalProfileType.custom => !settings.customRequireAcPower && currentPowerInfo.batteryPercent >= settings.minimumBatteryThreshold,
                _ => false
            };

            if (isLidClosed)
            {
                transitionTo(clamshellState.clamshellActive);
                powerManager.applyClamshellAction(true, allowBattery);
            }
            else
            {
                transitionTo(clamshellState.dockedLidOpen);
                powerManager.applyClamshellAction(true, allowBattery);
            }
        }
        else
        {
            if (!isLidClosed)
            {
                cancelGracePeriod();
                transitionTo(clamshellState.normalMode);
                powerManager.restoreOriginalSettings();
            }
            else
            {
                if (currentState == clamshellState.clamshellActive ||
                    (currentState == clamshellState.normalMode && displayDetectionFailed &&
                     settings.enableClamshell && settings.requireExternalDisplay))
                {
                    if (profileEvaluator.requiresAcPower(settings) &&
                        currentPowerInfo.powerSource != powerSourceType.acPower)
                    {
                        var delay = Math.Max(1, settings.disconnectDelaySeconds);
                        var delayText = settings.sleepOnDisconnectWithLidClosed
                            ? uiText.vietnamese
                                ? $"Máy sẽ chuyển sang chế độ ngủ sau {delay} giây để tránh quá nhiệt."
                                : $"Laptop will sleep in {delay}s to prevent overheating."
                            : uiText.pick("Laptop is entering sleep mode.", "Máy đang chuyển sang chế độ ngủ.");
                        onNotificationRequested?.Invoke(
                            uiText.pick("LidDock - AC Power Disconnected", "LidDock - Đã ngắt nguồn điện"),
                            uiText.vietnamese
                                ? $"Chế độ gập máy yêu cầu nguồn điện nhưng không phát hiện kết nối nguồn. {delayText}"
                                : $"AC power is required in Clamshell mode but is not available. {delayText}");
                    }

                    disconnectStartedMs = Environment.TickCount64;
                    emergencyDeadlineMs = long.MaxValue;
                    scheduleSleep();
                }
                else if (currentState == clamshellState.normalMode || currentState == clamshellState.dockedLidOpen)
                {
                    transitionTo(clamshellState.normalMode);
                    powerManager.restoreOriginalSettings();
                }
            }
        }
    }

    private void scheduleSleep()
    {
        var now = Environment.TickCount64;
        var emergency = disconnectStartedMs + Math.Max(1, settings.emergencyFallbackSeconds) * 1000L;
        var delay = settings.sleepOnDisconnectWithLidClosed ? Math.Max(1, settings.disconnectDelaySeconds) * 1000L : 0;
        var deadline = disconnectStartedMs + delay;
        if (settings.amphetawinUntilUtc is DateTime until)
        {
            var remaining = (long)Math.Ceiling((until - DateTime.UtcNow).TotalMilliseconds);
            if (remaining > 0)
            {
                deadline = Math.Max(deadline, now + remaining);
            }
        }

        if (emergency < emergencyDeadlineMs)
        {
            emergencyDeadlineMs = emergency;
            scheduleTimer(ref emergencyWatchdogCts, emergencyDeadlineMs - now);
        }

        deadline = Math.Min(deadline, emergencyDeadlineMs);
        if (deadline <= now)
        {
            attemptSleep(false);
            return;
        }

        if (gracePeriodCts == null || graceDeadlineMs != deadline)
        {
            graceDeadlineMs = deadline;
            scheduleTimer(ref gracePeriodCts, deadline - now);
        }
        transitionTo(clamshellState.disconnectPending);
    }

    private void scheduleTimer(ref CancellationTokenSource? timer, long delayMs, bool retry = false)
    {
        cancelTimer(ref timer);
        timer = new CancellationTokenSource();
        var token = timer.Token;
        Task.Delay((int)Math.Clamp(delayMs, 1, int.MaxValue), token).ContinueWith(_ =>
        {
            lock (syncLock)
            {
                if (token.IsCancellationRequested || currentLidState != lidState.closed ||
                    currentState != (retry ? clamshellState.sleepFailed : clamshellState.disconnectPending))
                {
                    return;
                }

                if (profileEvaluator.shouldAllowClamshell(settings, currentPowerInfo, hasEligibleExternalDisplay()))
                {
                    evaluateState();
                    return;
                }
                attemptSleep(retry);
            }
        }, CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
    }

    private void attemptSleep(bool retry)
    {
        cancelGracePeriod();
        powerManager.restoreOriginalSettings();
        if (powerManager.triggerImmediateSleep())
        {
            transitionTo(clamshellState.enteringSleep);
            return;
        }

        transitionTo(clamshellState.sleepFailed);
        if (!retry)
        {
            scheduleTimer(ref gracePeriodCts, 1000, retry: true);
        }
        onNotificationRequested?.Invoke(uiText.pick("LidDock - Sleep Failed", "LidDock - Không thể chuyển sang chế độ ngủ"), retry
            ? uiText.pick("Windows could not put the laptop to sleep. Open the lid and check power settings.",
                "Windows không thể đưa máy vào chế độ ngủ. Hãy mở nắp máy và kiểm tra cài đặt nguồn điện.")
            : uiText.pick("Windows rejected sleep. LidDock will retry in one second.",
                "Windows đã từ chối yêu cầu chuyển sang chế độ ngủ. LidDock sẽ thử lại sau một giây."));
    }

    private static void cancelTimer(ref CancellationTokenSource? timer)
    {
        timer?.Cancel();
        timer?.Dispose();
        timer = null;
    }

    private void cancelGracePeriod()
    {
        cancelTimer(ref gracePeriodCts);
        cancelTimer(ref emergencyWatchdogCts);
    }

    private void transitionTo(clamshellState newState)
    {
        if (currentState == newState)
        {
            return;
        }

        currentState = newState;
        onStateChanged?.Invoke(newState);
    }

    void IDisposable.Dispose() => dispose();

    public void dispose()
    {
        lock (syncLock)
        {
            cancelGracePeriod();
        }
    }
}
