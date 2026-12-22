using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Data;
using LidDock.Core.Contracts;
using LidDock.Core.Models;
using LidDock.Diagnostics;

namespace LidDock.App.ViewModels;

public class diagnosticsViewModel : baseViewModel
{
    private readonly iClamshellStateMachine stateMachine;
    private readonly iDisplayWatcher displayWatcher;
    private readonly iLidWatcher lidWatcher;
    private readonly iPowerWatcher powerWatcher;
    private readonly iPowerSchemeManager powerSchemeManager;

    private clamshellState clamshellStateVal;
    private lidState lidStateVal;
    private systemPowerInfo currentPowerInfo = new systemPowerInfo(powerSourceType.unknown, 100, false);
    private uint? currentAcAction;
    private int graceSeconds;
    private string lastDisplayEventVal = "-";
    private string lastLidEventVal = "-";

    public ObservableCollection<logEntry> logEntries { get; } = new ObservableCollection<logEntry>();
    public ObservableCollection<physicalDisplayInfo> displaysList { get; } = new ObservableCollection<physicalDisplayInfo>();

    public clamshellState clamshellState
    {
        get => clamshellStateVal;
        set
        {
            if (setField(ref clamshellStateVal, value))
            {
                onPropertyChanged(nameof(formattedClamshellState));
            }
        }
    }

    public string formattedClamshellState => displayFormatters.formatClamshellState(clamshellState);

    public lidState lidState
    {
        get => lidStateVal;
        set
        {
            if (setField(ref lidStateVal, value))
            {
                onPropertyChanged(nameof(formattedLidState));
            }
        }
    }

    public string formattedLidState => displayFormatters.formatLidState(lidState);

    public string formattedPowerSource => displayFormatters.formatPowerSource(currentPowerInfo);

    public byte batteryPercent => currentPowerInfo.batteryPercent;

    public string displaysSummary => uiText.vietnamese
        ? $"{displaysList.Count} màn hình"
        : $"{displaysList.Count} Display Output(s)";

    public string powerPlanSummary => currentAcAction switch
    {
        null => uiText.pick("Unknown", "Không rõ"),
        0 => uiText.pick("Do Nothing (Clamshell Active)", "Không làm gì (chế độ gập máy đang bật)"),
        _ => uiText.pick("Sleep (Windows Default)", "Ngủ (mặc định của Windows)")
    };

    public string gracePeriodCountdown => graceSeconds > 0
        ? (uiText.vietnamese ? $"Còn {graceSeconds} giây" : $"{graceSeconds}s remaining")
        : uiText.pick("Not running", "Không hoạt động");

    public string lastDisplayEvent
    {
        get => lastDisplayEventVal;
        set => setField(ref lastDisplayEventVal, value);
    }

    public string lastLidEvent
    {
        get => lastLidEventVal;
        set => setField(ref lastLidEventVal, value);
    }

    public diagnosticsViewModel(
        iClamshellStateMachine stateMachine,
        iDisplayWatcher displayWatcher,
        iLidWatcher lidWatcher,
        iPowerWatcher powerWatcher,
        iPowerSchemeManager powerSchemeManager)
    {
        this.stateMachine = stateMachine;
        this.displayWatcher = displayWatcher;
        this.lidWatcher = lidWatcher;
        this.powerWatcher = powerWatcher;
        this.powerSchemeManager = powerSchemeManager;

        diagnosticsLogger.instance.onNewLogEntry += handleNewLogEntry;
        stateMachine.onStateChanged += handleStateChanged;
        displayWatcher.onDisplaysChanged += handleDisplaysChanged;
        lidWatcher.onLidStateChanged += handleLidChanged;
        powerWatcher.onPowerStatusChanged += handlePowerChanged;
        uiText.languageChanged += handleLanguageChanged;

        refreshAll();
    }

    private void handleLanguageChanged()
    {
        onPropertyChanged(string.Empty);
        CollectionViewSource.GetDefaultView(displaysList).Refresh();
        CollectionViewSource.GetDefaultView(logEntries).Refresh();
    }

    public void refreshAll()
    {
        clamshellState = stateMachine.getCurrentState();
        lidState = lidWatcher.queryLidState();
        currentPowerInfo = powerWatcher.queryPowerStatus();
        onPropertyChanged(nameof(formattedPowerSource));
        onPropertyChanged(nameof(batteryPercent));

        var displays = displayWatcher.queryConnectedDisplays();
        displaysList.Clear();
        foreach (var d in displays)
        {
            displaysList.Add(d);
        }
        onPropertyChanged(nameof(displaysSummary));

        updatePowerPlanSummary();
        updateGracePeriodCountdown();

        logEntries.Clear();
        foreach (var entry in diagnosticsLogger.instance.getEntries())
        {
            logEntries.Add(entry);
        }
    }

    public string exportReport()
    {
        var snapshot = new systemDiagnosticsSnapshot
        {
            currentClamshellState = clamshellState,
            currentLidState = lidState,
            currentPowerInfo = powerWatcher.queryPowerStatus(),
            originalAcLidAction = powerSchemeManager.getOriginalAcLidAction(),
            originalDcLidAction = powerSchemeManager.getOriginalDcLidAction(),
            currentAcLidAction = powerSchemeManager.getCurrentAcLidAction(),
            connectedDisplays = displayWatcher.queryConnectedDisplays()
        };

        var targetFolder = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
        if (string.IsNullOrEmpty(targetFolder))
        {
            targetFolder = Path.Combine(Path.GetTempPath(), "LidDock");
        }

        return diagnosticsExporter.exportToFile(snapshot, targetFolder);
    }

    private void handleNewLogEntry(logEntry entry)
    {
        Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            logEntries.Add(entry);
        });
    }

    private void handleStateChanged(clamshellState state)
    {
        diagnosticsLogger.instance.logInfo(uiText.vietnamese
            ? $"Sự kiện giao diện: Trạng thái chuyển thành {displayFormatters.formatClamshellState(state)}"
            : $"UI Event: State changed to {displayFormatters.formatClamshellState(state)}");
        Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            clamshellState = state;
            updatePowerPlanSummary();
            updateGracePeriodCountdown();
        });
    }

    private void handleDisplaysChanged(System.Collections.Generic.IReadOnlyList<physicalDisplayInfo> displays)
    {
        diagnosticsLogger.instance.logInfo(uiText.vietnamese
            ? $"Sự kiện giao diện: Bố trí màn hình đã thay đổi ({displays.Count} màn hình)"
            : $"UI Event: Display topology changed ({displays.Count} output(s))");
        Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            displaysList.Clear();
            foreach (var d in displays)
            {
                displaysList.Add(d);
            }
            onPropertyChanged(nameof(displaysSummary));
            lastDisplayEvent = DateTime.Now.ToString("HH:mm:ss");
        });
    }

    private void handleLidChanged(lidState state)
    {
        diagnosticsLogger.instance.logInfo(uiText.vietnamese
            ? $"Sự kiện giao diện: Nắp máy: {displayFormatters.formatLidState(state)}"
            : $"UI Event: Lid {displayFormatters.formatLidState(state)}");
        Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            lidState = state;
            lastLidEvent = DateTime.Now.ToString("HH:mm:ss");
        });
    }

    private void handlePowerChanged(systemPowerInfo power)
    {
        diagnosticsLogger.instance.logInfo(uiText.vietnamese
            ? $"Sự kiện giao diện: Nguồn điện: {displayFormatters.formatPowerSource(power)}"
            : $"UI Event: Power {displayFormatters.formatPowerSource(power)}");
        Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            currentPowerInfo = power;
            onPropertyChanged(nameof(formattedPowerSource));
            onPropertyChanged(nameof(batteryPercent));
        });
    }

    public void updateLidState(lidState state)
    {
        Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            lidState = state;
            lidWatcher.notifyLidStateChanged(state == lidState.open);
            stateMachine.updateLidState(state);
            clamshellState = stateMachine.getCurrentState();
        });
    }

    public void onDisplayTopologyChanged()
    {
        displayWatcher.notifyDisplayConfigurationChanged();
    }

    public void onPowerStatusChanged()
    {
        powerWatcher.notifyPowerStatusChanged();
        pollDynamicMetrics();
    }

    public void onSettingsChanged()
    {
        Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            if (!settingsManager.tryLoadSettings(out var currentSettings))
            {
                return;
            }
            stateMachine.updateSettings(currentSettings);
            updatePowerPlanSummary();
            clamshellState = stateMachine.getCurrentState();
        });
    }

    public void pollDynamicMetrics()
    {
        Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            var power = powerWatcher.queryPowerStatus();
            if (power.batteryPercent != currentPowerInfo.batteryPercent ||
                power.powerSource != currentPowerInfo.powerSource ||
                power.isCharging != currentPowerInfo.isCharging)
            {
                currentPowerInfo = power;
                onPropertyChanged(nameof(formattedPowerSource));
                onPropertyChanged(nameof(batteryPercent));
                stateMachine.updatePowerInfo(power);
            }

            updatePowerPlanSummary();

            var state = stateMachine.getCurrentState();
            if (clamshellState != state)
            {
                clamshellState = state;
            }

            updateGracePeriodCountdown();
        });
    }

    private void updatePowerPlanSummary()
    {
        setField(ref currentAcAction, powerSchemeManager.getCurrentAcLidAction(), nameof(powerPlanSummary));
    }

    private void updateGracePeriodCountdown()
    {
        setField(ref graceSeconds, stateMachine.getGraceRemainingSeconds(), nameof(gracePeriodCountdown));
    }

    public void unsubscribe()
    {
        uiText.languageChanged -= handleLanguageChanged;
        diagnosticsLogger.instance.onNewLogEntry -= handleNewLogEntry;
        stateMachine.onStateChanged -= handleStateChanged;
        displayWatcher.onDisplaysChanged -= handleDisplaysChanged;
        lidWatcher.onLidStateChanged -= handleLidChanged;
        powerWatcher.onPowerStatusChanged -= handlePowerChanged;
        logEntries.Clear();
        displaysList.Clear();
    }
}
