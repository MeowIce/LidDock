using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Threading;
using LidDock.Core.Contracts;
using LidDock.Core.Models;
using LidDock.Core.Services;
using LidDock.Windows.Watchers;

namespace LidDock.App.ViewModels;

public class settingsViewModel : baseViewModel
{
    private appSettings settings;
    private readonly iUpdateChecker updateCheckerInstance;
    private readonly displayWatcher settingsDisplayWatcher = new displayWatcher();
    private readonly DispatcherTimer saveTimer;
    private Action<appSettings>? pendingChanges;
    public event Action? saveRequested;

    public settingsViewModel(appSettings settings, iUpdateChecker? updateChecker = null)
    {
        this.settings = settings;
        this.updateCheckerInstance = updateChecker ?? new updateChecker();
        settings.allowedDisplayPaths ??= new List<string>();
        saveTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(400)
        };
        saveTimer.Tick += (s, e) =>
        {
            saveTimer.Stop();
            saveRequested?.Invoke();
        };
    }

    public string appVersion { get; } = getAppVersion();
    public string author => "MeowIce";
    public string githubUrl => "https://github.com/MeowIce/LidDock";
    public string[] durationUnitOptions { get; } = { "Minutes", "Hours" };

    public bool enableClamshell
    {
        get => settings.enableClamshell;
        set
        {
            if (settings.enableClamshell != value)
            {
                changeSettings(s => s.enableClamshell = value);
                onPropertyChanged();
            }
        }
    }

    public bool startWithWindows
    {
        get => settings.startWithWindows;
        set
        {
            if (settings.startWithWindows != value)
            {
                changeSettings(s =>
                {
                    s.startWithWindows = value;
                    s.startMinimized = value;
                });
                onPropertyChanged();
                onPropertyChanged(nameof(startMinimized));
            }
        }
    }

    public bool startMinimized
    {
        get => settings.startMinimized;
        set
        {
            if (settings.startMinimized != value)
            {
                changeSettings(s => s.startMinimized = value);
                onPropertyChanged();
            }
        }
    }

    public int disconnectDelaySeconds
    {
        get => settings.disconnectDelaySeconds;
        set
        {
            if (settings.disconnectDelaySeconds != value)
            {
                changeSettings(s => s.disconnectDelaySeconds = value);
                onPropertyChanged();
            }
        }
    }

    public bool requireExternalDisplay
    {
        get => settings.requireExternalDisplay;
        set
        {
            if (settings.requireExternalDisplay != value)
            {
                changeSettings(s => s.requireExternalDisplay = value);
                onPropertyChanged();
                onPropertyChanged(nameof(externalDisplayNote));
            }
        }
    }

    public string externalDisplayNote => settings.requireExternalDisplay
        ? "Clamshell mode engages only while an external display is connected."
        : "Laptop keeps running with the lid closed even without an external display. Keep it in a ventilated place; battery and AC rules still apply.";

    public bool ignoreVirtualDisplays
    {
        get => settings.ignoreVirtualDisplays;
        set
        {
            if (settings.ignoreVirtualDisplays != value)
            {
                changeSettings(s => s.ignoreVirtualDisplays = value);
                onPropertyChanged();
            }
        }
    }

    public bool ignoreWirelessDisplays
    {
        get => settings.ignoreWirelessDisplays;
        set
        {
            if (settings.ignoreWirelessDisplays != value)
            {
                changeSettings(s => s.ignoreWirelessDisplays = value);
                onPropertyChanged();
            }
        }
    }

    public bool onlySelectedDisplaysTrigger
    {
        get => settings.onlySelectedDisplaysTrigger;
        set
        {
            if (settings.onlySelectedDisplaysTrigger != value)
            {
                changeSettings(s => s.onlySelectedDisplaysTrigger = value);
                onPropertyChanged();
                onPropertyChanged(nameof(displaySelectionNote));
            }
        }
    }

    public ObservableCollection<selectableDisplay> detectedDisplays { get; } = new ObservableCollection<selectableDisplay>();

    public bool hasNoDetectedDisplays => detectedDisplays.Count == 0;

    public void refreshDisplayList()
    {
        var displays = settingsDisplayWatcher.queryConnectedDisplays();
        detectedDisplays.Clear();
        foreach (var display in displays)
        {
            if (display.isInternal || string.IsNullOrEmpty(display.devicePath))
            {
                continue;
            }

            var subtitle = display.formattedTechnology;
            if (display.isVirtual)
            {
                subtitle += " (virtual)";
            }

            detectedDisplays.Add(new selectableDisplay(
                display.devicePath,
                display.friendlyName,
                subtitle,
                settings.allowedDisplayPaths.Contains(display.devicePath),
                onDisplaySelectionToggled));
        }

        onPropertyChanged(nameof(hasNoDetectedDisplays));
    }

    private void onDisplaySelectionToggled(string devicePath, bool isChecked)
    {
        changeSettings(s =>
        {
            if (!isChecked)
            {
                s.allowedDisplayPaths.Remove(devicePath);
            }
            else if (!s.allowedDisplayPaths.Contains(devicePath))
            {
                s.allowedDisplayPaths.Add(devicePath);
            }
        });
    }

    public string displaySelectionNote => settings.onlySelectedDisplaysTrigger
        ? "Only displays turned on below trigger Clamshell Mode."
        : "Every external display triggers Clamshell Mode.";

    public bool sleepOnDisconnectWithLidClosed
    {
        get => settings.sleepOnDisconnectWithLidClosed;
        set
        {
            if (settings.sleepOnDisconnectWithLidClosed != value)
            {
                changeSettings(s => s.sleepOnDisconnectWithLidClosed = value);
                onPropertyChanged();
                onPropertyChanged(nameof(isDisconnectDelayEnabled));
                onPropertyChanged(nameof(disconnectDelayNote));
            }
        }
    }

    public bool isDisconnectDelayEnabled => settings.sleepOnDisconnectWithLidClosed;

    public string disconnectDelayNote => settings.sleepOnDisconnectWithLidClosed
        ? "Grace delay before putting laptop to sleep when the external display or charger disconnects with lid closed."
        : "The laptop sleeps immediately on disconnect unless Amphetawin is active.";

    public bool amphetawinEnabled
    {
        get => settings.amphetawinUntilUtc.HasValue && settings.amphetawinUntilUtc.Value > DateTime.UtcNow;
        set
        {
            if (amphetawinEnabled != value)
            {
                setManualSession(value, settings.amphetawinInfinite);
                onPropertyChanged();
                onPropertyChanged(nameof(amphetawinNote));
            }
        }
    }

    private void setManualSession(bool enabled, bool infinite)
    {
        DateTime? until = enabled
            ? (infinite ? DateTime.MaxValue : DateTime.UtcNow.AddMinutes(Math.Max(1, settings.amphetawinMinutes)))
            : null;
        changeSettings(s =>
        {
            if (enabled)
            {
                s.amphetawinInfinite = infinite;
            }
            s.amphetawinUntilUtc = until;
            s.autoAmphetawinOwned = false;
        });
    }

    public bool amphetawinInfinite
    {
        get => settings.amphetawinInfinite;
        set
        {
            if (settings.amphetawinInfinite == value)
            {
                return;
            }

            if (amphetawinEnabled)
            {
                setManualSession(true, value);
            }
            else
            {
                changeSettings(s => s.amphetawinInfinite = value);
            }

            onPropertyChanged();
            onPropertyChanged(nameof(amphetawinTimed));
            onPropertyChanged(nameof(amphetawinNote));
        }
    }

    public bool amphetawinTimed => !settings.amphetawinInfinite;

    public bool amphetawinDurationInHours
    {
        get => settings.amphetawinDurationInHours;
        set
        {
            if (settings.amphetawinDurationInHours == value)
            {
                return;
            }

            var minutes = Math.Clamp(settings.amphetawinMinutes, 1, 1440);
            changeSettings(s =>
            {
                s.amphetawinDurationInHours = value;
                s.amphetawinMinutes = value
                    ? Math.Clamp((int)Math.Round(minutes / 60.0, MidpointRounding.AwayFromZero), 1, 24) * 60
                    : minutes;
            });
            onPropertyChanged();
            onPropertyChanged(nameof(amphetawinDurationUnit));
            onPropertyChanged(nameof(amphetawinDurationValue));
            onPropertyChanged(nameof(amphetawinNote));
        }
    }

    public string amphetawinDurationUnit
    {
        get => settings.amphetawinDurationInHours ? "Hours" : "Minutes";
        set
        {
            if (value != "Minutes" && value != "Hours")
            {
                return;
            }

            amphetawinDurationInHours = value == "Hours";
            onPropertyChanged();
        }
    }

    public int amphetawinDurationValue
    {
        get => settings.amphetawinDurationInHours
            ? Math.Clamp((int)Math.Round(settings.amphetawinMinutes / 60.0, MidpointRounding.AwayFromZero), 1, 24)
            : Math.Clamp(settings.amphetawinMinutes, 1, 1440);
        set
        {
            var clamped = settings.amphetawinDurationInHours ? Math.Clamp(value, 1, 24) : Math.Clamp(value, 1, 1440);
            var minutes = settings.amphetawinDurationInHours ? clamped * 60 : clamped;
            if (settings.amphetawinMinutes == minutes)
            {
                return;
            }

            changeSettings(s => s.amphetawinMinutes = minutes);
            onPropertyChanged();
            onPropertyChanged(nameof(amphetawinNote));
        }
    }

    public string amphetawinNote => amphetawinEnabled
        ? (settings.amphetawinUntilUtc == DateTime.MaxValue
            ? (settings.autoAmphetawinOwned
                ? $"Active indefinitely while {autoAmphetawinAppDisplayName} is running. The system will not sleep automatically; safety sleep on disconnect is postponed but never beyond the emergency fallback."
                : "Active indefinitely. The system will not sleep automatically; safety sleep on disconnect is postponed but never beyond the emergency fallback.")
            : $"Active until {settings.amphetawinUntilUtc!.Value.ToLocalTime():HH:mm}. The system will not sleep automatically; safety sleep is postponed but never beyond the emergency fallback.")
        : "Disables automatic sleep for the chosen duration so the system stays awake. Safety sleep on disconnect is postponed, but never beyond the emergency fallback.";

    public void refreshAmphetawinState()
    {
        onPropertyChanged(nameof(amphetawinEnabled));
        onPropertyChanged(nameof(amphetawinNote));
    }

    public bool autoAmphetawinEnabled
    {
        get => settings.autoAmphetawinEnabled;
        set
        {
            if (settings.autoAmphetawinEnabled == value)
            {
                return;
            }

            changeSettings(s => s.autoAmphetawinEnabled = value);
            onPropertyChanged();
            onPropertyChanged(nameof(autoAmphetawinNote));
        }
    }

    public string autoAmphetawinAppDisplayName => autoAmphetawinHasApp
        ? Path.GetFileName(settings.autoAmphetawinExecutablePath!)
        : "No app selected";

    public string autoAmphetawinAppPath => settings.autoAmphetawinExecutablePath ?? string.Empty;

    public bool autoAmphetawinHasApp => !string.IsNullOrEmpty(settings.autoAmphetawinExecutablePath);

    public bool autoAmphetawinInfinite
    {
        get => settings.autoAmphetawinInfinite;
        set
        {
            if (settings.autoAmphetawinInfinite == value)
            {
                return;
            }

            changeSettings(s => s.autoAmphetawinInfinite = value);
            onPropertyChanged();
            onPropertyChanged(nameof(autoAmphetawinTimed));
            onPropertyChanged(nameof(autoAmphetawinNote));
            onPropertyChanged(nameof(autoAmphetawinBehaviorNote));
        }
    }

    public bool autoAmphetawinTimed
    {
        get => !settings.autoAmphetawinInfinite;
        set
        {
            if (value && settings.autoAmphetawinInfinite)
            {
                autoAmphetawinInfinite = false;
            }
        }
    }

    public bool autoAmphetawinDurationInHours
    {
        get => settings.autoAmphetawinDurationInHours;
        set
        {
            if (settings.autoAmphetawinDurationInHours == value)
            {
                return;
            }

            var minutes = Math.Clamp(settings.autoAmphetawinDurationMinutes, 1, 1440);
            changeSettings(s =>
            {
                s.autoAmphetawinDurationInHours = value;
                s.autoAmphetawinDurationMinutes = value
                    ? Math.Clamp((int)Math.Round(minutes / 60.0, MidpointRounding.AwayFromZero), 1, 24) * 60
                    : minutes;
            });
            onPropertyChanged();
            onPropertyChanged(nameof(autoAmphetawinDurationUnit));
            onPropertyChanged(nameof(autoAmphetawinDurationValue));
            onPropertyChanged(nameof(autoAmphetawinDurationUnitLabel));
            onPropertyChanged(nameof(autoAmphetawinNote));
        }
    }

    public string autoAmphetawinDurationUnit
    {
        get => settings.autoAmphetawinDurationInHours ? "Hours" : "Minutes";
        set
        {
            if (value != "Minutes" && value != "Hours")
            {
                return;
            }

            autoAmphetawinDurationInHours = value == "Hours";
            onPropertyChanged();
        }
    }

    public int autoAmphetawinDurationValue
    {
        get => settings.autoAmphetawinDurationInHours
            ? Math.Clamp(settings.autoAmphetawinDurationMinutes / 60, 1, 24)
            : Math.Clamp(settings.autoAmphetawinDurationMinutes, 1, 1440);
        set
        {
            var clamped = settings.autoAmphetawinDurationInHours ? Math.Clamp(value, 1, 24) : Math.Clamp(value, 1, 1440);
            var minutes = settings.autoAmphetawinDurationInHours ? clamped * 60 : clamped;
            if (settings.autoAmphetawinDurationMinutes == minutes)
            {
                return;
            }

            changeSettings(s => s.autoAmphetawinDurationMinutes = minutes);
            onPropertyChanged();
            onPropertyChanged(nameof(autoAmphetawinNote));
        }
    }

    public string autoAmphetawinDurationUnitLabel => settings.autoAmphetawinDurationInHours ? "hours" : "minutes";

    public string autoAmphetawinNote
    {
        get
        {
            if (!settings.autoAmphetawinEnabled)
            {
                return "Start Amphetawin automatically when a chosen app is running, and stop it when the app closes.";
            }

            if (!autoAmphetawinHasApp)
            {
                return "Choose an app below. Amphetawin starts when it launches.";
            }

            return settings.autoAmphetawinInfinite
                ? $"Active while {autoAmphetawinAppDisplayName} is running."
                : $"Active for {autoAmphetawinDurationValue} {autoAmphetawinDurationUnitLabel} each time {autoAmphetawinAppDisplayName} launches.";
        }
    }

    public string autoAmphetawinBehaviorNote => settings.autoAmphetawinInfinite
        ? "Stays active for the whole app session. Disconnect safety sleep still respects the emergency fallback."
        : "Stops after the chosen duration. It does not restart until the app is reopened.";

    public void setAutoAmphetawinApp(string? path)
    {
        var normalized = string.IsNullOrWhiteSpace(path) ? null : path;
        if (settings.autoAmphetawinExecutablePath == normalized)
        {
            return;
        }

        var processName = normalized == null ? null : Path.GetFileNameWithoutExtension(normalized);
        changeSettings(s =>
        {
            s.autoAmphetawinExecutablePath = normalized;
            s.autoAmphetawinProcessName = processName;
        });
        onPropertyChanged(nameof(autoAmphetawinAppDisplayName));
        onPropertyChanged(nameof(autoAmphetawinAppPath));
        onPropertyChanged(nameof(autoAmphetawinHasApp));
        onPropertyChanged(nameof(autoAmphetawinNote));
        onPropertyChanged(nameof(amphetawinNote));
    }

    public void refreshSettingsFromDisk()
    {
        if (settingsManager.tryLoadSettings(out var fresh))
        {
            pendingChanges?.Invoke(fresh);
            applySettings(fresh);
        }
    }

    private void applySettings(appSettings fresh)
    {
        var previous = settings;
        settings = fresh;
        if (previous.activeProfile != fresh.activeProfile)
        {
            notifyProfileChanged();
        }
        if (previous.enableClamshell != fresh.enableClamshell)
        {
            onPropertyChanged(nameof(enableClamshell));
        }
        if (previous.startWithWindows != fresh.startWithWindows)
        {
            onPropertyChanged(nameof(startWithWindows));
        }
        if (previous.amphetawinInfinite != fresh.amphetawinInfinite)
        {
            onPropertyChanged(nameof(amphetawinInfinite));
            onPropertyChanged(nameof(amphetawinTimed));
        }
        if (previous.amphetawinUntilUtc != fresh.amphetawinUntilUtc || previous.autoAmphetawinOwned != fresh.autoAmphetawinOwned)
        {
            refreshAmphetawinState();
        }
    }

    public int emergencyFallbackMinutes
    {
        get => Math.Max(1, settings.emergencyFallbackSeconds / 60);
        set
        {
            var seconds = Math.Max(60, value * 60);
            if (settings.emergencyFallbackSeconds != seconds)
            {
                changeSettings(s => s.emergencyFallbackSeconds = seconds);
                onPropertyChanged();
            }
        }
    }

    public string emergencyFallbackNote => "Hard cutoff: even while Amphetawin is active, the laptop is put to sleep after this long when the lid is closed without clamshell permission.";

    public byte minimumBatteryThreshold
    {
        get => settings.minimumBatteryThreshold;
        set
        {
            if (settings.minimumBatteryThreshold != value)
            {
                changeSettings(s => s.minimumBatteryThreshold = value);
                onPropertyChanged();
            }
        }
    }

    public bool customRequireAcPower
    {
        get => settings.customRequireAcPower;
        set
        {
            if (settings.customRequireAcPower != value)
            {
                changeSettings(s => s.customRequireAcPower = value);
                onPropertyChanged();
                onPropertyChanged(nameof(isCustomThresholdEnabled));
                onPropertyChanged(nameof(batteryThresholdNote));
            }
        }
    }

    public bool isProfileCustom
    {
        get => settings.activeProfile == operationalProfileType.custom;
        set => selectProfile(operationalProfileType.custom, value);
    }

    public bool isBatteryThresholdEnabled => settings.activeProfile == operationalProfileType.smartDocked;

    public bool isCustomThresholdEnabled => !settings.customRequireAcPower;

    public string batteryThresholdNote => settings.activeProfile switch
    {
        operationalProfileType.acOnly => "Not applicable: AC Power Only profile strictly requires AC wall power and never operates on battery.",
        operationalProfileType.alwaysClamshell => "Not applicable: Always Clamshell profile keeps clamshell active regardless of battery level.",
        operationalProfileType.custom when settings.customRequireAcPower =>
            "Not applicable: Custom profile requires AC power. The threshold applies only when AC power is optional.",
        _ => "Clamshell mode will disengage when battery drops below this threshold while undocked from AC power."
    };

    public string safetyBatteryThresholdNote => settings.activeProfile == operationalProfileType.custom
        ? "Set in the Profiles tab for the Custom profile."
        : batteryThresholdNote;

    public bool isProfileSmartDocked
    {
        get => settings.activeProfile == operationalProfileType.smartDocked;
        set => selectProfile(operationalProfileType.smartDocked, value);
    }

    public bool isProfileAcOnly
    {
        get => settings.activeProfile == operationalProfileType.acOnly;
        set => selectProfile(operationalProfileType.acOnly, value);
    }

    public bool isProfileAlwaysClamshell
    {
        get => settings.activeProfile == operationalProfileType.alwaysClamshell;
        set => selectProfile(operationalProfileType.alwaysClamshell, value);
    }

    private void selectProfile(operationalProfileType profile, bool selected)
    {
        if (selected && settings.activeProfile != profile)
        {
            changeSettings(s => s.activeProfile = profile);
            notifyProfileChanged();
        }
    }

    private void notifyProfileChanged()
    {
        onPropertyChanged(nameof(isProfileSmartDocked));
        onPropertyChanged(nameof(isProfileAcOnly));
        onPropertyChanged(nameof(isProfileAlwaysClamshell));
        onPropertyChanged(nameof(isProfileCustom));
        onPropertyChanged(nameof(isBatteryThresholdEnabled));
        onPropertyChanged(nameof(batteryThresholdNote));
        onPropertyChanged(nameof(safetyBatteryThresholdNote));
    }

    public bool autoCheckForUpdates
    {
        get => settings.autoCheckForUpdates;
        set
        {
            if (settings.autoCheckForUpdates != value)
            {
                changeSettings(s => s.autoCheckForUpdates = value);
                onPropertyChanged();
            }
        }
    }

    public bool isCheckingForUpdates { get; private set; }
    public bool canCheckForUpdates => !isCheckingForUpdates;
    public string updateStatusMessage { get; private set; } = "Check for updates from GitHub Releases.";
    public bool isUpdateAvailable { get; private set; }
    public string latestVersionUrl { get; private set; } = "https://github.com/MeowIce/LidDock/releases/latest";
    public string latestVersionString { get; private set; } = string.Empty;

    public async Task checkForUpdatesAsync()
    {
        if (isCheckingForUpdates)
        {
            return;
        }

        isCheckingForUpdates = true;
        updateStatusMessage = "Checking for updates...";
        isUpdateAvailable = false;
        onPropertyChanged(nameof(isCheckingForUpdates));
        onPropertyChanged(nameof(canCheckForUpdates));
        onPropertyChanged(nameof(updateStatusMessage));
        onPropertyChanged(nameof(isUpdateAvailable));

        try
        {
            var cleanVer = appVersion.Split('-')[0];
            var currentVer = Version.TryParse(cleanVer, out var parsed) ? parsed : new Version(1, 0, 1);
            var result = await updateCheckerInstance.checkForUpdatesAsync(currentVer);
            var now = DateTime.UtcNow;
            changeSettings(s => s.lastUpdateCheckUtc = now);

            if (result.isUpdateAvailable && result.latestVersion != null)
            {
                isUpdateAvailable = true;
                latestVersionString = $"v{result.latestVersion}";
                latestVersionUrl = string.IsNullOrEmpty(result.releaseUrl) ? githubUrl + "/releases/latest" : result.releaseUrl;
                updateStatusMessage = $"New version {latestVersionString} is available!";
            }
            else if (!string.IsNullOrEmpty(result.errorMessage))
            {
                updateStatusMessage = $"Check failed: {result.errorMessage}";
            }
            else
            {
                updateStatusMessage = "You are using the latest version of LidDock.";
            }
        }
        catch (Exception ex)
        {
            updateStatusMessage = $"Error checking updates: {ex.Message}";
        }
        finally
        {
            isCheckingForUpdates = false;
            onPropertyChanged(nameof(isCheckingForUpdates));
            onPropertyChanged(nameof(canCheckForUpdates));
            onPropertyChanged(nameof(updateStatusMessage));
            onPropertyChanged(nameof(isUpdateAvailable));
            onPropertyChanged(nameof(latestVersionString));
            onPropertyChanged(nameof(latestVersionUrl));
        }
    }

    public void save(bool recover = false)
    {
        saveTimer.Stop();
        if (pendingChanges == null)
        {
            return;
        }

        var saved = recover
            ? settingsManager.recoverSettings(pendingChanges)
            : settingsManager.updateSettings(pendingChanges);
        pendingChanges = null;
        applySettings(saved);
        if (recover)
        {
            onPropertyChanged(string.Empty);
            refreshDisplayList();
        }
    }

    public void discardChanges()
    {
        saveTimer.Stop();
        pendingChanges = null;
        settings = settingsManager.loadSettings();
    }

    private static string getAppVersion()
    {
        var version = typeof(settingsViewModel).Assembly.GetName().Version;
        return version == null ? "?" : $"{version.Major}.{version.Minor}.{version.Build}";
    }

    private void changeSettings(Action<appSettings> mutate)
    {
        mutate(settings);
        pendingChanges += mutate;
        saveTimer.Stop();
        saveTimer.Start();
    }
}
