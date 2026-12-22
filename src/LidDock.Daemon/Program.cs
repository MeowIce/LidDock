using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using LidDock.Core.Models;
using LidDock.Core.Services;
using LidDock.Core.StateMachine;
using LidDock.Diagnostics;
using LidDock.Windows.Native;
using LidDock.Windows.Power;
using LidDock.Windows.Watchers;

namespace LidDock.Daemon;

internal static class Program
{
    private static Mutex? singleInstanceMutex;
    private static powerSchemeManager? powerManager;
    private static clamshellStateMachine? stateMachine;
    private static displayWatcher? displayWatcher;
    private static IReadOnlyList<physicalDisplayInfo> currentDisplays = Array.Empty<physicalDisplayInfo>();
    private static lidWatcher? lidWatcher;
    private static powerWatcher? powerWatcher;
    private static nativeMessageWindow? nativeWindow;
    private static daemonTrayManager? trayManager;
    private static keepAwakeManager? keepAwake;
    private static autoAmphetawinManager? autoAmphetawin;
    private static appSettings appSettings = new appSettings();
    private static FileSystemWatcher? settingsWatcher;
    private static CancellationTokenSource? workingSetTrimCts;
    private static Timer? maintenanceTimer;
    private static readonly object syncRoot = new object();
    private const int wmRefreshTray = 0x8001;
    private const int wmReloadSettings = 0x8002;

    [STAThread]
    static void Main(string[] args)
    {
        if (args.Contains("--uninstall"))
        {
            performUninstall(args.Contains("--silent"), args.Contains("--keep-settings"));
            return;
        }

        singleInstanceMutex = new Mutex(true, "LidDock_Daemon_Mutex", out var createdNew);
        if (!createdNew)
        {
            if (!args.Contains("--minimized"))
            {
                nativeTrayMenu.launchUi(string.Empty);
            }
            return;
        }

        var settingsLoaded = settingsManager.tryLoadSettings(out appSettings);
        if (!settingsLoaded)
        {
            appSettings = new appSettings { enableClamshell = false, autoCheckForUpdates = false };
        }
        uiText.vietnamese = appSettings.useVietnamese;

        try
        {
            settingsManager.ensurePermanentInstallation();
            var permanentPath = settingsManager.getPermanentDaemonPath();
            using var liddockKey = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\LidDock");
            liddockKey?.SetValue("DaemonPath", permanentPath);
            if (settingsLoaded)
            {
                settingsManager.updateAutoStartRegistry(appSettings.startWithWindows);
            }
        }
        catch
        {
        }

        powerManager = new powerSchemeManager { restoreOnDispose = true };

        stateMachine = new clamshellStateMachine(powerManager, appSettings);
        displayWatcher = new displayWatcher();
        lidWatcher = new lidWatcher();
        powerWatcher = new powerWatcher();
        nativeWindow = new nativeMessageWindow();
        trayManager = new daemonTrayManager();
        keepAwake = new keepAwakeManager();
        autoAmphetawin = new autoAmphetawinManager(applyAutoAmphetawin);

        nativeWindow.initialize();
        trayManager.initialize(nativeWindow.handle);
        if (!settingsLoaded)
        {
            trayManager.showToastNotification("LidDock", uiText.pick(
                "Cannot read settings. Clamshell mode is disabled until settings are restored.",
                "Không thể đọc cài đặt. Chế độ gập máy bị tắt cho đến khi bạn khôi phục cài đặt."));
        }
        keepAwake.onExpired += () => nativeMethods.postMessage(nativeWindow.handle, wmRefreshTray, IntPtr.Zero, IntPtr.Zero);

        nativeWindow.onGenericMessage += (msg, wParam, lParam) =>
        {
            if (msg == wmRefreshTray)
            {
                updateTrayDisplay();
            }
            else if (msg == wmReloadSettings)
            {
                onSettingsFileChanged();
            }
            else
            {
                trayManager?.handleWindowMessage(msg, wParam, lParam, appSettings, stateMachine, exitDaemon);
            }
        };

        trayManager.onInteractionCompleted += () => scheduleWorkingSetTrim(1500);

        hookEvents();
        startSettingsWatcher();

        refreshKeepAwake();
        refreshSystemState();
        autoAmphetawin.update(appSettings);

        var isMinimized = args.Contains("--minimized");
        if (!isMinimized)
        {
            Task.Run(() =>
            {
                try
                {
                    nativeTrayMenu.launchUi(string.Empty);
                }
                catch
                {
                }
            });
        }

        scheduleWorkingSetTrim(2000);
        maintenanceTimer = new Timer(_ => trimWorkingSet(), null, TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(10));

        if (appSettings.autoCheckForUpdates)
        {
            scheduleBackgroundUpdateCheck();
        }

        int ret;
        while ((ret = nativeMethods.getMessage(out var msg, IntPtr.Zero, 0, 0)) != 0)
        {
            if (ret == -1)
            {
                break;
            }

            nativeMethods.translateMessage(ref msg);
            nativeMethods.dispatchMessage(ref msg);
        }

        cleanup();
    }

    private static void hookEvents()
    {
        if (nativeWindow == null || displayWatcher == null || lidWatcher == null || powerWatcher == null || stateMachine == null || trayManager == null)
        {
            return;
        }

        nativeWindow.onSettingsChangedMessage += () =>
        {
            if (settingsWatcher == null)
            {
                onSettingsFileChanged();
            }
        };

        nativeWindow.onDisplayChangedMessage += () =>
        {
            diagnosticsLogger.instance.logInfo("Daemon Event: WM_DISPLAYCHANGE");
            displayWatcher.notifyDisplayConfigurationChanged();
        };

        nativeWindow.onLidStateChangedMessage += isOpen =>
        {
            diagnosticsLogger.instance.logInfo($"Daemon Event: Lid {(isOpen ? "Open" : "Closed")}");
            lidWatcher.notifyLidStateChanged(isOpen);
            stateMachine.updateLidState(isOpen ? lidState.open : lidState.closed);
        };

        nativeWindow.onPowerSourceChangedMessage += () =>
        {
            diagnosticsLogger.instance.logInfo("Daemon Event: Power source changed");
            powerWatcher.notifyPowerStatusChanged();
        };

        nativeWindow.onSystemResumedMessage += () =>
        {
            diagnosticsLogger.instance.logInfo("Daemon Event: System resumed");
            refreshSystemState();
        };

        nativeWindow.onTaskbarCreatedMessage += () =>
        {
            trayManager.recreateIcon();
            updateTrayDisplay();
        };

        displayWatcher.onDisplaysChanged += displays =>
        {
            var previousState = stateMachine.getCurrentState();
            currentDisplays = displays;
            stateMachine.updateDisplays(displays, displayWatcher.detectionFailed);
            if (stateMachine.getCurrentState() == previousState)
            {
                updateTrayDisplay();
            }
        };

        powerWatcher.onPowerStatusChanged += power =>
        {
            var previousState = stateMachine.getCurrentState();
            stateMachine.updatePowerInfo(power);
            if (stateMachine.getCurrentState() == previousState)
            {
                updateTrayDisplay();
            }
        };

        stateMachine.onStateChanged += state =>
        {
            updateTrayDisplay();
        };

        stateMachine.onNotificationRequested += (title, message) =>
        {
            diagnosticsLogger.instance.logWarning($"{title}: {message}");
            trayManager?.showToastNotification(title, message, true);
        };
    }

    private static void refreshKeepAwake()
    {
        if (keepAwake == null)
        {
            return;
        }

        var wasActive = keepAwake.isActive;
        keepAwake.refresh(appSettings.amphetawinUntilUtc);
        var isActive = keepAwake.isActive;

        if (!wasActive && isActive)
        {
            var activeUntilUtc = keepAwake.getActiveUntilUtc();
            if (activeUntilUtc == DateTime.MaxValue)
            {
                if (appSettings.autoAmphetawinOwned)
                {
                    var appName = string.IsNullOrEmpty(appSettings.autoAmphetawinExecutablePath)
                        ? uiText.pick("the selected app", "ứng dụng đã chọn")
                        : Path.GetFileName(appSettings.autoAmphetawinExecutablePath);
                    diagnosticsLogger.instance.logInfo($"Daemon Event: Amphetawin active indefinitely for {appName}");
                    trayManager?.showToastNotification(
                        "Amphetawin",
                        uiText.vietnamese
                            ? $"Máy sẽ không tự động ngủ trong suốt thời gian {appName} đang chạy."
                            : $"Automatic sleep stays disabled indefinitely while {appName} is running.",
                        false);
                }
                else
                {
                    diagnosticsLogger.instance.logInfo("Daemon Event: Amphetawin active indefinitely");
                    trayManager?.showToastNotification(
                        "Amphetawin",
                        uiText.pick("Automatic sleep is disabled indefinitely. Turn off Amphetawin to allow sleep.",
                            "Máy sẽ không tự động ngủ cho đến khi bạn tắt Amphetawin."),
                        false);
                }
            }
            else
            {
                var untilText = activeUntilUtc.ToLocalTime().ToString("HH:mm");
                diagnosticsLogger.instance.logInfo($"Daemon Event: Amphetawin active until {untilText}");
                trayManager?.showToastNotification(
                    "Amphetawin",
                    uiText.vietnamese
                        ? $"Máy sẽ không tự động ngủ cho đến {untilText}."
                        : $"Automatic sleep is disabled. The system will stay awake until {untilText}.",
                    false);
            }
        }
    }

    private static void refreshSystemState()
    {
        if (nativeWindow == null || displayWatcher == null || lidWatcher == null || powerWatcher == null || stateMachine == null)
        {
            return;
        }

        nativeWindow.refreshLidNotification();
        powerWatcher.notifyPowerStatusChanged();
        displayWatcher.notifyDisplayConfigurationChanged();
        stateMachine.updateLidState(lidWatcher.queryLidState());
        updateTrayDisplay();
    }

    private static void updateTrayDisplay()
    {
        if (trayManager == null || stateMachine == null || displayWatcher == null || lidWatcher == null || powerWatcher == null)
        {
            return;
        }

        var state = stateMachine.getCurrentState();
        var extDisplay = currentDisplays.FirstOrDefault(d => !d.isInternal && !d.isVirtual);
        var monitorName = extDisplay != null
            ? $"{extDisplay.friendlyName} ({extDisplay.formattedTechnology})"
            : uiText.pick("None Detected", "Không phát hiện");
        var lid = lidWatcher.queryLidState();
        var power = powerWatcher.queryPowerStatus();

        lock (syncRoot)
        {
            trayManager.updateStatus(state, monitorName, lid, power, keepAwake?.isActive == true);
        }

        scheduleWorkingSetTrim(3000);
    }

    private static void startSettingsWatcher()
    {
        try
        {
            var settingsDir = Path.GetDirectoryName(settingsManager.getSettingsFilePath());
            if (!string.IsNullOrEmpty(settingsDir))
            {
                if (!Directory.Exists(settingsDir))
                {
                    Directory.CreateDirectory(settingsDir);
                }

                settingsWatcher = new FileSystemWatcher(settingsDir, "settings.json")
                {
                    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                    EnableRaisingEvents = true
                };

                settingsWatcher.Changed += queueSettingsReload;
                settingsWatcher.Created += queueSettingsReload;
                settingsWatcher.Renamed += queueSettingsReload;
            }
        }
        catch
        {
        }
    }

    private static void queueSettingsReload(object sender, FileSystemEventArgs args)
    {
        if (nativeWindow?.handle is IntPtr handle && handle != IntPtr.Zero)
        {
            nativeMethods.postMessage(handle, wmReloadSettings, IntPtr.Zero, IntPtr.Zero);
        }
    }

    private static void onSettingsFileChanged()
    {
        try
        {
            if (!settingsManager.tryLoadSettings(out var newSettings))
            {
                diagnosticsLogger.instance.logWarning("Unable to read settings. Keeping the last applied configuration.");
                return;
            }
            diagnosticsLogger.instance.logInfo("Daemon Event: Settings applied");
            appSettings = newSettings;
            uiText.vietnamese = appSettings.useVietnamese;

            stateMachine?.updateSettings(newSettings);
            autoAmphetawin?.update(newSettings);
            refreshKeepAwake();
            updateTrayDisplay();
            scheduleWorkingSetTrim(1000);
        }
        catch
        {
        }
    }

    private static void applyAutoAmphetawin(appSettings snapshot, DateTime? untilUtc)
    {
        try
        {
            settingsManager.updateSettings(current =>
            {
                if (current.amphetawinUntilUtc != snapshot.amphetawinUntilUtc ||
                    current.autoAmphetawinOwned != snapshot.autoAmphetawinOwned ||
                    current.autoAmphetawinEnabled != snapshot.autoAmphetawinEnabled ||
                    current.autoAmphetawinProcessName != snapshot.autoAmphetawinProcessName ||
                    (!untilUtc.HasValue && !current.autoAmphetawinOwned))
                {
                    return;
                }
                current.amphetawinUntilUtc = untilUtc;
                current.autoAmphetawinOwned = untilUtc.HasValue;
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            diagnosticsLogger.instance.logWarning($"Could not save Amphetawin: {ex.Message}");
            trayManager?.showToastNotification("LidDock", uiText.pick(
                "Could not save the automatic Amphetawin session.", "Không thể lưu phiên Amphetawin tự động."));
        }
    }

    private static void scheduleWorkingSetTrim(int delayMs)
    {
        lock (syncRoot)
        {
            workingSetTrimCts?.Cancel();
            workingSetTrimCts?.Dispose();
            var cts = new CancellationTokenSource();
            workingSetTrimCts = cts;

            Task.Delay(delayMs, cts.Token).ContinueWith(t =>
            {
                if (!t.IsCanceled)
                {
                    trimWorkingSet();
                }
            }, TaskScheduler.Default);
        }
    }

    private static void trimWorkingSet()
    {
        try
        {
            System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(2, GCCollectionMode.Aggressive, true, true);
            GC.WaitForPendingFinalizers();
            GC.Collect(2, GCCollectionMode.Aggressive, true, true);

            var handle = nativeMethods.getCurrentProcess();
            if (handle != IntPtr.Zero)
            {
                nativeMethods.emptyWorkingSet(handle);
                nativeMethods.setProcessWorkingSetSize(handle, (IntPtr)(-1), (IntPtr)(-1));
            }
        }
        catch
        {
        }
    }

    private static void exitDaemon()
    {
        nativeMethods.postQuitMessage(0);
    }

    private static void scheduleBackgroundUpdateCheck()
    {
        Task.Run(async () =>
        {
            try
            {
                await Task.Delay(10000);

                if (!appSettings.autoCheckForUpdates)
                {
                    return;
                }

                var now = DateTime.UtcNow;
                if (appSettings.lastUpdateCheckUtc.HasValue && (now - appSettings.lastUpdateCheckUtc.Value).TotalHours < 24)
                {
                    return;
                }

                using var checker = new updateChecker();
                var currentVer = typeof(Program).Assembly.GetName().Version ?? new Version(1, 0, 0);
                var result = await checker.checkForUpdatesAsync(currentVer);

                settingsManager.updateSettings(current => current.lastUpdateCheckUtc = now);

                if (result.isUpdateAvailable && result.latestVersion != null)
                {
                    trayManager?.showToastNotification(
                        uiText.pick("LidDock Update Available", "Có bản cập nhật LidDock"),
                        uiText.vietnamese
                            ? $"Đã có phiên bản v{result.latestVersion}. Nhấp đúp vào biểu tượng trên khay hệ thống để xem."
                            : $"Version v{result.latestVersion} is available. Double-click tray icon to view.",
                        false);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                diagnosticsLogger.instance.logWarning($"Could not save update check time: {ex.Message}");
            }
            finally
            {
                scheduleWorkingSetTrim(1000);
            }
        });
    }

    private static void cleanup()
    {
        displayWatcher?.dispose();
        maintenanceTimer?.Dispose();
        settingsWatcher?.Dispose();
        workingSetTrimCts?.Cancel();
        workingSetTrimCts?.Dispose();
        autoAmphetawin?.dispose();
        keepAwake?.dispose();
        trayManager?.dispose();
        nativeWindow?.dispose();
        stateMachine?.dispose();
        powerManager?.dispose();

        if (singleInstanceMutex != null)
        {
            singleInstanceMutex.ReleaseMutex();
            singleInstanceMutex.Dispose();
        }
    }

    private static void performUninstall(bool silent, bool keepSettings)
    {
        try
        {
            var currentId = Environment.ProcessId;
            foreach (var p in Process.GetProcessesByName("LidDock"))
            {
                if (p.Id != currentId)
                {
                    try
                    {
                        p.Kill();
                        p.WaitForExit(1500);
                    }
                    catch
                    {
                    }
                }
            }

            foreach (var p in Process.GetProcessesByName("LidDock.UI"))
            {
                try
                {
                    p.Kill();
                    p.WaitForExit(1500);
                }
                catch
                {
                }
            }
        }
        catch
        {
        }

        var restored = false;
        try
        {
            using var pm = new powerSchemeManager();
            restored = pm.tryRestoreOriginalSettings();
        }
        catch
        {
        }

        if (!silent && File.Exists(settingsManager.getSettingsFilePath()) && settingsManager.tryLoadSettings(out var settings))
        {
            uiText.vietnamese = settings.useVietnamese;
        }

        try
        {
            settingsManager.performUninstall(keepSettings, keepPowerBackup: !restored);
        }
        catch
        {
        }

        if (!silent)
        {
            nativeMethods.messageBox(
                IntPtr.Zero,
                restored
                    ? uiText.pick("LidDock has been completely removed and Windows power settings restored.",
                        "Đã gỡ bỏ hoàn toàn LidDock và khôi phục cài đặt nguồn điện của Windows.")
                    : uiText.pick("Windows power settings could not be restored. The power backup was retained.",
                        "Không thể khôi phục cài đặt nguồn điện của Windows. Bản sao lưu cài đặt nguồn điện đã được giữ lại."),
                uiText.pick("LidDock Uninstaller", "Gỡ cài đặt LidDock"),
                restored ? 0x00000040u : 0x00000030u);
        }
    }
}
