using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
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
    private readonly Grid topScrollBlurLayers = createBlurEdge(true);
    private readonly Grid bottomScrollBlurLayers = createBlurEdge(false);

    public SettingsWindow(settingsViewModel viewModel)
    {
        InitializeComponent();
        scrollBlurBoundary.Children.Add(topScrollBlurLayers);
        scrollBlurBoundary.Children.Add(bottomScrollBlurLayers);
        Loaded += (_, _) => updateScrollBlur();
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

    private void onTabScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, sender))
        {
            updateScrollBlur();
        }
    }

    private void onTabSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, sender))
        {
            hideScrollBlur();
            Dispatcher.InvokeAsync(updateScrollBlur, System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    private void updateScrollBlur()
    {
        if (tabControl.SelectedContent is not ScrollViewer scroll ||
            scroll.Template?.FindName("PART_ScrollContentPresenter", scroll) is not ScrollContentPresenter viewport ||
            !viewport.IsDescendantOf(tabControl) || viewport.ActualWidth <= 0 || viewport.ActualHeight <= 0)
        {
            hideScrollBlur();
            return;
        }

        var origin = viewport.TranslatePoint(new Point(), scrollBlurBoundary);
        var height = Math.Min(32, viewport.ActualHeight / 2);
        updateBlurEdge(topScrollBlurLayers, viewport, origin, height, 0, scroll.VerticalOffset);
        updateBlurEdge(bottomScrollBlurLayers, viewport, origin, height, viewport.ActualHeight - height,
            scroll.ScrollableHeight - scroll.VerticalOffset);
    }

    private static void updateBlurEdge(Grid edge, ScrollContentPresenter viewport, Point origin, double height, double y, double remaining)
    {
        if (remaining <= 0.5)
        {
            hideBlurEdge(edge);
            return;
        }

        edge.Width = viewport.ActualWidth;
        edge.Height = height;
        edge.Opacity = Math.Min(1, remaining / 12);
        Canvas.SetLeft(edge, origin.X);
        Canvas.SetTop(edge, origin.Y + y);
        var sample = new Rect(0, y, viewport.ActualWidth, height);
        foreach (Border layer in edge.Children)
        {
            var brush = (VisualBrush)layer.Background;
            brush.Visual = viewport;
            brush.Viewbox = sample;
        }
        edge.Visibility = Visibility.Visible;
    }

    private void hideScrollBlur()
    {
        hideBlurEdge(topScrollBlurLayers);
        hideBlurEdge(bottomScrollBlurLayers);
    }

    private static void hideBlurEdge(Grid edge)
    {
        if (edge.Visibility == Visibility.Collapsed) return;
        edge.Visibility = Visibility.Collapsed;
        foreach (Border layer in edge.Children)
        {
            ((VisualBrush)layer.Background).Visual = null;
        }
    }

    private static Grid createBlurEdge(bool top)
    {
        var edge = new Grid { ClipToBounds = true, Visibility = Visibility.Collapsed };
        foreach (var (radius, depth, opacity) in new[] { (2, 1.0, 0.50), (4, 0.80, 0.55), (8, 0.56, 0.65), (14, 0.32, 0.80) })
        {
            var mask = new LinearGradientBrush(Colors.Black, Colors.Transparent,
                new Point(0, top ? 0 : 1), new Point(0, top ? depth : 1 - depth));
            mask.Freeze();
            var effect = new BlurEffect { Radius = radius };
            effect.Freeze();
            edge.Children.Add(new Border
            {
                Background = new VisualBrush { ViewboxUnits = BrushMappingMode.Absolute },
                Effect = effect,
                OpacityMask = mask,
                Opacity = opacity
            });
        }
        return edge;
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
            Title = uiText.pick("Choose an application", "Chọn ứng dụng"),
            Filter = uiText.pick("Applications (*.exe)|*.exe", "Ứng dụng (*.exe)|*.exe"),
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
                    uiText.vietnamese
                        ? $"{ex.Message}\n\nSao lưu tệp gốc, khôi phục cài đặt mặc định rồi áp dụng các thay đổi chưa lưu?"
                        : $"{ex.Message}\n\nBack up the original file and reset settings to defaults with your pending changes?",
                    uiText.pick("Recover LidDock settings", "Khôi phục cài đặt LidDock"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
                if (choice == MessageBoxResult.Yes)
                {
                    vm.save(recover: true);
                    return true;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, uiText.vietnamese
                ? $"LidDock không thể lưu cài đặt của bạn.\n{ex.Message}"
                : $"LidDock could not save your settings.\n{ex.Message}",
                uiText.pick("Settings not saved", "Chưa lưu cài đặt"), MessageBoxButton.OK, MessageBoxImage.Error);
        }

        if (closing && MessageBox.Show(this, uiText.pick("Close without saving your pending changes?", "Đóng mà không lưu các thay đổi?"),
            uiText.pick("Settings not saved", "Chưa lưu cài đặt"),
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
