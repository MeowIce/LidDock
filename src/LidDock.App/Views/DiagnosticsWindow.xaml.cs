using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using LidDock.App.Helpers;
using LidDock.App.ViewModels;
using LidDock.Core.Models;
using LidDock.Windows.Native;

namespace LidDock.App.Views;

public partial class DiagnosticsWindow : Window
{
    private readonly diagnosticsViewModel viewModel;
    private IntPtr lidNotificationHandle = IntPtr.Zero;
    private IntPtr powerNotificationHandle = IntPtr.Zero;
    private IntPtr batteryNotificationHandle = IntPtr.Zero;
    private uint settingsChangedMessage;
    private DispatcherTimer? dynamicMetricsTimer;

    internal static void applyLanguage(ResourceDictionary resources)
    {
        resources["diagTitle"] = uiText.pick("LidDock Diagnostics", "Chẩn đoán LidDock");
        resources["diagHeading"] = uiText.pick("Hardware Telemetry & Diagnostics", "Theo dõi và chẩn đoán phần cứng");
        resources["diagDescription"] = uiText.pick("Real-time system sensor observation, display topology and event trace logs.", "Theo dõi cảm biến hệ thống, bố trí màn hình và nhật ký sự kiện theo thời gian thực.");
        resources["diagClamshellState"] = uiText.pick("Clamshell State", "Trạng thái chế độ gập máy");
        resources["diagLidPosition"] = uiText.pick("Lid Sensor Position", "Trạng thái nắp máy");
        resources["diagPowerSource"] = uiText.pick("Power Source", "Nguồn điện");
        resources["diagBattery"] = uiText.pick("Battery Remaining", "Dung lượng pin còn lại");
        resources["diagDisplays"] = uiText.pick("Connected Displays", "Màn hình đã kết nối");
        resources["diagLidAction"] = uiText.pick("Windows Lid Close Action", "Thao tác của Windows khi gập máy");
        resources["diagProtectionTimer"] = uiText.pick("Protection Timer", "Bộ đếm thời gian bảo vệ");
        resources["diagLastDisplayEvent"] = uiText.pick("Last Display Event", "Sự kiện màn hình gần nhất");
        resources["diagLastLidEvent"] = uiText.pick("Last Lid Event", "Sự kiện nắp máy gần nhất");
        resources["diagTopology"] = uiText.pick("Detected Display Topology", "Bố trí màn hình đã phát hiện");
        resources["diagMonitor"] = uiText.pick("Monitor Name", "Tên màn hình");
        resources["diagTechnology"] = uiText.pick("Technology", "Công nghệ");
        resources["diagInternal"] = uiText.pick("Internal", "Tích hợp");
        resources["diagVirtual"] = uiText.pick("Virtual", "Ảo");
        resources["diagDevicePath"] = uiText.pick("Hardware Device Path", "Đường dẫn thiết bị phần cứng");
        resources["diagEventLog"] = uiText.pick("Live Event Trace Log", "Nhật ký sự kiện trực tiếp");
        resources["diagTimestamp"] = uiText.pick("Timestamp", "Thời điểm");
        resources["diagLevel"] = uiText.pick("Level", "Mức độ");
        resources["diagEventDetails"] = uiText.pick("Event Details", "Chi tiết sự kiện");
        resources["diagRefresh"] = uiText.pick("Refresh Sensors", "Cập nhật cảm biến");
        resources["diagExport"] = uiText.pick("Export Snapshot", "Xuất báo cáo");
        resources["diagClose"] = uiText.pick("Close", "Đóng");
        resources["diagTrue"] = uiText.pick("True", "Có");
        resources["diagFalse"] = uiText.pick("False", "Không");
    }

    public DiagnosticsWindow(diagnosticsViewModel viewModel)
    {
        InitializeComponent();
        this.viewModel = viewModel;
        DataContext = viewModel;
        SourceInitialized += onSourceInitialized;
        ContentRendered += onContentRendered;
    }

    private void onContentRendered(object? sender, EventArgs e)
    {
        ContentRendered -= onContentRendered;
        Task.Delay(800).ContinueWith(_ => memoryOptimizer.trimWorkingSet());
    }

    private void onSourceInitialized(object? sender, EventArgs e)
    {
        windowBackdropHelper.applyBackdrop(this, true);
        themeManager.applySystemTheme();

        var helper = new WindowInteropHelper(this);
        var source = HwndSource.FromHwnd(helper.Handle);
        if (source != null)
        {
            source.AddHook(wndProc);

            var lidGuid = nativeConstants.guidLidSwitchStateChange;
            lidNotificationHandle = nativeMethods.registerPowerSettingNotification(
                helper.Handle,
                ref lidGuid,
                nativeConstants.deviceNotifyWindowHandle);

            var powerGuid = nativeConstants.guidAcdcPowerSource;
            powerNotificationHandle = nativeMethods.registerPowerSettingNotification(
                helper.Handle,
                ref powerGuid,
                nativeConstants.deviceNotifyWindowHandle);

            var batteryGuid = nativeConstants.guidBatteryPercentageRemaining;
            batteryNotificationHandle = nativeMethods.registerPowerSettingNotification(
                helper.Handle,
                ref batteryGuid,
                nativeConstants.deviceNotifyWindowHandle);

            settingsChangedMessage = nativeMethods.registerWindowMessage("LidDock_SettingsChanged_Event");
        }

        dynamicMetricsTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        dynamicMetricsTimer.Tick += (s, e) =>
        {
            if (WindowState != WindowState.Minimized)
            {
                viewModel.pollDynamicMetrics();
            }
        };
        dynamicMetricsTimer.Start();
    }

    private IntPtr wndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int wmSettingChange = 0x001A;
        const int wmThemeChanged = 0x031A;
        const int wmDwmColorizationColorChanged = 0x0320;

        if (msg == wmSettingChange || msg == wmThemeChanged || msg == wmDwmColorizationColorChanged)
        {
            Dispatcher.InvokeAsync(() => themeManager.applySystemTheme(true));
            return IntPtr.Zero;
        }

        if (msg == nativeConstants.wmDisplayChange)
        {
            viewModel.onDisplayTopologyChanged();
            return IntPtr.Zero;
        }

        if (settingsChangedMessage != 0 && (uint)msg == settingsChangedMessage)
        {
            viewModel.onSettingsChanged();
            return IntPtr.Zero;
        }

        if (msg == nativeConstants.wmPowerBroadcast)
        {
            var wParamVal = wParam.ToInt64();
            if (wParamVal == nativeConstants.pbtApmPowerStatusChange)
            {
                viewModel.onPowerStatusChanged();
                return IntPtr.Zero;
            }

            if (wParamVal == nativeConstants.pbtPowerSettingChange && lParam != IntPtr.Zero)
            {
                var setting = Marshal.PtrToStructure<powerBroadcastSetting>(lParam);
                if (setting.powerSetting == nativeConstants.guidLidSwitchStateChange)
                {
                    var isLidOpen = (setting.dataLength == 1)
                        ? Marshal.ReadByte(lParam, 20) != 0
                        : Marshal.ReadInt32(lParam, 20) != 0;
                    viewModel.updateLidState(isLidOpen ? lidState.open : lidState.closed);
                }
                else if (setting.powerSetting == nativeConstants.guidAcdcPowerSource ||
                         setting.powerSetting == nativeConstants.guidBatteryPercentageRemaining)
                {
                    viewModel.onPowerStatusChanged();
                }
                return IntPtr.Zero;
            }
        }
        return IntPtr.Zero;
    }

    private void onRefreshClicked(object sender, RoutedEventArgs e)
    {
        viewModel.refreshAll();
    }

    private void onExportClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            var exportedFile = viewModel.exportReport();
            MessageBox.Show(
                uiText.vietnamese ? $"Đã lưu báo cáo chẩn đoán tại:\n{exportedFile}" : $"Diagnostics report saved to:\n{exportedFile}",
                uiText.pick("Report Exported", "Đã xuất báo cáo"), MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                uiText.vietnamese ? $"Không thể lưu báo cáo chẩn đoán.\n{ex.Message}" : $"The diagnostics report could not be saved.\n{ex.Message}",
                uiText.pick("Export Failed", "Xuất báo cáo thất bại"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void onCloseClicked(object sender, RoutedEventArgs e)
    {
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        dynamicMetricsTimer?.Stop();

        if (lidNotificationHandle != IntPtr.Zero)
        {
            nativeMethods.unregisterPowerSettingNotification(lidNotificationHandle);
            lidNotificationHandle = IntPtr.Zero;
        }

        if (powerNotificationHandle != IntPtr.Zero)
        {
            nativeMethods.unregisterPowerSettingNotification(powerNotificationHandle);
            powerNotificationHandle = IntPtr.Zero;
        }

        if (batteryNotificationHandle != IntPtr.Zero)
        {
            nativeMethods.unregisterPowerSettingNotification(batteryNotificationHandle);
            batteryNotificationHandle = IntPtr.Zero;
        }

        viewModel.unsubscribe();
        base.OnClosed(e);
        memoryOptimizer.trimWorkingSet();
    }
}
