using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using LidDock.App.Helpers;
using LidDock.App.ViewModels;
using LidDock.App.Views;
using LidDock.Core.Models;
using LidDock.Core.Services;
using LidDock.Core.StateMachine;
using LidDock.Windows.Native;
using LidDock.Windows.Power;
using LidDock.Windows.Watchers;

namespace LidDock.App;

public partial class App : Application
{
    private static Mutex? singleInstanceMutex;
    private powerSchemeManager? powerManager;
    private clamshellStateMachine? stateMachine;
    private displayWatcher? displayWatcher;
    private lidWatcher? lidWatcher;
    private powerWatcher? powerWatcher;
    private settingsViewModel? settingsVm;
    private SettingsWindow? settingsWindowInstance;
    private DiagnosticsWindow? diagnosticsWindowInstance;
    private nativeMessageWindow? activationListener;
    private uint activationMessageId;
    private const uint hwndBroadcast = 0xffff;

    protected override void OnStartup(StartupEventArgs e)
    {
        try
        {
            singleInstanceMutex = new Mutex(true, "LidDock_UI_Mutex", out var createdNew);
            if (!createdNew)
            {
                requestRunningInstance(e.Args.Contains("--diagnostics") ? 2 : 1);
                Environment.Exit(0);
                return;
            }

            base.OnStartup(e);
            themeManager.applySystemTheme();

            if (e.Args.Contains("--uninstall"))
            {
                using var manager = new powerSchemeManager();
                settingsManager.performUninstall(e.Args.Contains("--keep-settings"), keepPowerBackup: !manager.tryRestoreOriginalSettings());
                Shutdown();
                Environment.Exit(0);
                return;
            }

            if (e.Args.Contains("--minimized"))
            {
                ensureDaemonRunning();
                Shutdown();
                Environment.Exit(0);
                return;
            }

            ensureDaemonRunning();

            var settings = settingsManager.loadSettings();
            uiText.vietnamese = settings.useVietnamese;
            applyLanguage();
            uiText.languageChanged += applyLanguage;
            settingsVm = new settingsViewModel(settings);
            startActivationListener();

            if (e.Args.Contains("--diagnostics"))
            {
                openDiagnostics();
            }
            else
            {
                openSettings();
            }
        }
        catch
        {
            Environment.Exit(1);
        }
    }

    private void applyLanguage()
    {
        SettingsWindow.applyLanguage(Resources);
        DiagnosticsWindow.applyLanguage(Resources);
    }

    private void startActivationListener()
    {
        try
        {
            activationMessageId = nativeMethods.registerWindowMessage("LidDock_UI_Activate");
            activationListener = new nativeMessageWindow();
            activationListener.onGenericMessage += (msg, wParam, lParam) =>
            {
                if (activationMessageId != 0 && (uint)msg == activationMessageId)
                {
                    var target = wParam.ToInt32();
                    Dispatcher.InvokeAsync(() =>
                    {
                        if (target == 2)
                        {
                            openDiagnostics();
                        }
                        else
                        {
                            openSettings();
                        }
                    });
                }
            };
            activationListener.initialize();
        }
        catch
        {
        }
    }

    private static void requestRunningInstance(int target)
    {
        try
        {
            var messageId = nativeMethods.registerWindowMessage("LidDock_UI_Activate");
            if (messageId != 0)
            {
                nativeMethods.postMessage((IntPtr)hwndBroadcast, messageId, (IntPtr)target, IntPtr.Zero);
            }
        }
        catch
        {
        }
    }

    private void ensureDaemonRunning()
    {
        try
        {
            var liddockCount = Process.GetProcessesByName("LidDock").Length;
            var daemonCount = Process.GetProcessesByName("LidDock.Daemon").Length;

            if (liddockCount == 0 && daemonCount == 0)
            {
                var permanentPath = settingsManager.getPermanentDaemonPath();
                if (File.Exists(permanentPath))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = permanentPath,
                        Arguments = "--minimized",
                        UseShellExecute = false,
                        CreateNoWindow = true
                    });
                    return;
                }

                using var appKey = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\LidDock");
                var savedPath = appKey?.GetValue("DaemonPath") as string;
                if (!string.IsNullOrEmpty(savedPath) && File.Exists(savedPath))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = savedPath,
                        Arguments = "--minimized",
                        UseShellExecute = false,
                        CreateNoWindow = true
                    });
                    return;
                }

                var baseDir = AppContext.BaseDirectory;
                var daemonPath = Path.Combine(baseDir, "LidDock.exe");
                if (!File.Exists(daemonPath))
                {
                    daemonPath = Path.Combine(baseDir, "LidDock.Daemon.exe");
                }

                if (File.Exists(daemonPath))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = daemonPath,
                        Arguments = "--minimized",
                        UseShellExecute = false,
                        CreateNoWindow = true
                    });
                }
            }
        }
        catch
        {
        }
    }

    private void openSettings()
    {
        if (settingsVm == null)
        {
            return;
        }

        try
        {
            if (settingsWindowInstance == null || !settingsWindowInstance.IsLoaded)
            {
                settingsWindowInstance = new SettingsWindow(settingsVm);
                MainWindow = settingsWindowInstance;
                settingsWindowInstance.onOpenDiagnosticsRequested += openDiagnostics;
                settingsWindowInstance.Closed += (s, e) =>
                {
                    settingsWindowInstance = null;
                    if (diagnosticsWindowInstance == null)
                    {
                        Shutdown();
                        Environment.Exit(0);
                    }
                };
                settingsWindowInstance.Show();
                settingsWindowInstance.Activate();
            }
            else
            {
                settingsWindowInstance.Activate();
            }
        }
        catch
        {
        }
    }

    private void ensureDiagnosticsComponents()
    {
        if (powerManager == null)
        {
            powerManager = new powerSchemeManager();
            stateMachine = new clamshellStateMachine(new readOnlyPowerSchemeManager(powerManager), settingsManager.loadSettings());
            displayWatcher = new displayWatcher();
            lidWatcher = new lidWatcher();
            powerWatcher = new powerWatcher();

            displayWatcher.onDisplaysChanged += d => stateMachine.updateDisplays(d, displayWatcher.detectionFailed);
            powerWatcher.onPowerStatusChanged += p => stateMachine.updatePowerInfo(p);
            lidWatcher.onLidStateChanged += l => stateMachine.updateLidState(l);

            displayWatcher.notifyDisplayConfigurationChanged();
            powerWatcher.notifyPowerStatusChanged();
            stateMachine.updateLidState(lidWatcher.queryLidState());
        }
    }

    private void openDiagnostics()
    {
        ensureDiagnosticsComponents();

        if (stateMachine == null || displayWatcher == null || lidWatcher == null || powerWatcher == null || powerManager == null)
        {
            return;
        }

        if (diagnosticsWindowInstance == null || !diagnosticsWindowInstance.IsLoaded)
        {
            var vm = new diagnosticsViewModel(stateMachine, displayWatcher, lidWatcher, powerWatcher, powerManager);
            diagnosticsWindowInstance = new DiagnosticsWindow(vm);
            if (MainWindow == null)
            {
                MainWindow = diagnosticsWindowInstance;
            }

            diagnosticsWindowInstance.Closed += (s, e) =>
            {
                diagnosticsWindowInstance = null;
                if (settingsWindowInstance == null)
                {
                    Shutdown();
                    Environment.Exit(0);
                }
            };
            diagnosticsWindowInstance.Show();
            diagnosticsWindowInstance.Activate();
        }
        else
        {
            diagnosticsWindowInstance.Activate();
        }
    }
}
