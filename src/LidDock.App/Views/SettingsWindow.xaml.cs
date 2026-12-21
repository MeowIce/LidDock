using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Navigation;
using LidDock.App.Helpers;
using LidDock.App.ViewModels;
using LidDock.Core.Models;
using LidDock.Windows.Native;
using Microsoft.Win32;

namespace LidDock.App.Views;

public partial class SettingsWindow : Window
{
    private uint settingsChangedMessage;

    public SettingsWindow(settingsViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        viewModel.PropertyChanged += onViewModelPropertyChanged;
        viewModel.saveRequested += onSaveRequested;
        if (viewModel.onlySelectedDisplaysTrigger)
        {
            displaySelectionPanel.MaxHeight = double.PositiveInfinity;
        }
        SourceInitialized += onSourceInitialized;
        ContentRendered += onContentRendered;
        StateChanged += onStateChanged;
        Activated += onActivated;
    }

    private void onSourceInitialized(object? sender, EventArgs e)
    {
        windowBackdropHelper.applyBackdrop(this, true);
        themeManager.applySystemTheme();

        var helper = new WindowInteropHelper(this);
        var source = HwndSource.FromHwnd(helper.Handle);
        source?.AddHook(wndProc);
        settingsChangedMessage = nativeMethods.registerWindowMessage("LidDock_SettingsChanged_Event");
    }

    private IntPtr wndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int wmSettingChange = 0x001A;
        const int wmThemeChanged = 0x031A;
        const int wmDwmColorizationColorChanged = 0x0320;

        if (msg == wmSettingChange || msg == wmThemeChanged || msg == wmDwmColorizationColorChanged)
        {
            Dispatcher.InvokeAsync(() => themeManager.applySystemTheme(true));
        }

        if (settingsChangedMessage != 0 && msg == (int)settingsChangedMessage)
        {
            (DataContext as settingsViewModel)?.refreshSettingsFromDisk();
        }
        return IntPtr.Zero;
    }

    private void onContentRendered(object? sender, EventArgs e)
    {
        ContentRendered -= onContentRendered;
        Task.Delay(800).ContinueWith(_ => memoryOptimizer.trimWorkingSet());
    }

    private void onStateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized)
        {
            Task.Run(memoryOptimizer.trimWorkingSet);
        }
    }

    public event Action? onOpenDiagnosticsRequested;

    private void onDiagnosticsClicked(object sender, RoutedEventArgs e)
    {
        onOpenDiagnosticsRequested?.Invoke();
    }

    private void onCloseClicked(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private async void onCheckForUpdatesClicked(object sender, RoutedEventArgs e)
    {
        if (DataContext is settingsViewModel vm)
        {
            await vm.checkForUpdatesAsync();
        }
    }

    private void onActivated(object? sender, EventArgs e)
    {
        if (DataContext is settingsViewModel vm)
        {
            vm.refreshSettingsFromDisk();
            vm.refreshDisplayList();
            vm.refreshAmphetawinState();
        }
    }

    private void onChooseAutoAppClicked(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Choose an application",
            Filter = "Applications (*.exe)|*.exe",
            CheckFileExists = true,
            Multiselect = false
        };

        if (dialog.ShowDialog(this) == true)
        {
            (DataContext as settingsViewModel)?.setAutoAmphetawinApp(dialog.FileName);
        }
    }

    private void onClearAutoAppClicked(object sender, RoutedEventArgs e)
    {
        (DataContext as settingsViewModel)?.setAutoAmphetawinApp(null);
    }

    private void onViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(settingsViewModel.onlySelectedDisplaysTrigger))
        {
            animateDisplaySelection((DataContext as settingsViewModel)?.onlySelectedDisplaysTrigger == true);
        }
    }

    private void animateDisplaySelection(bool expand)
    {
        var naturalHeight = displaySelectionContent.ActualHeight;
        var currentMaxHeight = displaySelectionPanel.MaxHeight;
        if (double.IsPositiveInfinity(currentMaxHeight))
        {
            currentMaxHeight = naturalHeight;
        }

        displaySelectionPanel.MaxHeight = expand ? double.PositiveInfinity : 0;

        var animation = new DoubleAnimation(currentMaxHeight, expand ? naturalHeight + 8 : 0, TimeSpan.FromMilliseconds(expand ? 260 : 200))
        {
            EasingFunction = new CubicEase { EasingMode = expand ? EasingMode.EaseOut : EasingMode.EaseIn },
            FillBehavior = FillBehavior.Stop
        };
        displaySelectionPanel.BeginAnimation(FrameworkElement.MaxHeightProperty, animation);
    }

    private void onHyperlinkRequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
            e.Handled = true;
        }
        catch
        {
        }
    }

    private void onSaveRequested() => saveChanges(false);

    private bool saveChanges(bool closing)
    {
        if (DataContext is not settingsViewModel vm)
        {
            return true;
        }

        try
        {
            try
            {
                vm.save();
                return true;
            }
            catch (damagedSettingsException ex)
            {
                var choice = MessageBox.Show(this,
                    $"{ex.Message}\n\nBack up the original file and reset settings to defaults with your pending changes?",
                    "Recover LidDock settings", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
                if (choice == MessageBoxResult.Yes)
                {
                    vm.save(recover: true);
                    return true;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"LidDock could not save your settings.\n{ex.Message}",
                "Settings not saved", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        if (closing && MessageBox.Show(this, "Close without saving your pending changes?", "Settings not saved",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
        {
            vm.discardChanges();
            return true;
        }
        return false;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!e.Cancel)
        {
            e.Cancel = !saveChanges(true);
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        if (DataContext is settingsViewModel vm)
        {
            vm.saveRequested -= onSaveRequested;
            vm.PropertyChanged -= onViewModelPropertyChanged;
        }
        Task.Run(memoryOptimizer.trimWorkingSet);
        base.OnClosed(e);
    }
}
