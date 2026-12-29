using System.ComponentModel;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Taoyun.App.Infrastructure;
using Taoyun.App.ViewModels;

namespace Taoyun.App;

public partial class MainWindow : Window
{
    private INotifyPropertyChanged? _currentPageNotifier;

    public MainWindow()
    {
        InitializeComponent();
        FitToWorkArea();
        PreviewKeyDown += OnWindowPreviewKeyDown;
        PreviewKeyUp += OnWindowPreviewKeyUp;
    }

    /// <summary>按屏幕工作区（已含系统缩放）限制窗口大小并居中，避免高分屏下窗口过高导致顶部被挡。</summary>
    private void FitToWorkArea()
    {
        var work = SystemParameters.WorkArea;
        if (work.Width <= 0 || work.Height <= 0) return;

        MinWidth = Math.Min(960, work.Width);
        MinHeight = Math.Min(580, work.Height);
        Width = Math.Max(MinWidth, Math.Min(1240, work.Width - 16));
        Height = Math.Max(MinHeight, Math.Min(800, work.Height - 16));
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = work.Left + Math.Max(0, (work.Width - Width) / 2);
        Top = work.Top + Math.Max(0, (work.Height - Height) / 2);
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm)
        {
            vm.PropertyChanged += OnMainViewModelPropertyChanged;
            try { await vm.InitializeAsync(); }
            catch (Exception ex) { MessageBox.Show("初始化界面失败：" + ex.Message, "陶韵", MessageBoxButton.OK, MessageBoxImage.Warning); }
        }
    }

    private void OnMainViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.CurrentView))
        {
            // 监听当前页面内部的二级页切换（如曲谱馆 ↔ 曲目练习页），切换时也要回到顶部
            if (_currentPageNotifier is not null)
                _currentPageNotifier.PropertyChanged -= OnCurrentPagePropertyChanged;
            _currentPageNotifier = (DataContext as MainViewModel)?.CurrentView as INotifyPropertyChanged;
            if (_currentPageNotifier is not null)
                _currentPageNotifier.PropertyChanged += OnCurrentPagePropertyChanged;
        }
        if (e.PropertyName is nameof(MainViewModel.CurrentView) or nameof(MainViewModel.IsPerformanceMode))
            ScrollMainToTop();
    }

    private void OnCurrentPagePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SongsViewModel.IsSongDetailOpen))
            ScrollMainToTop();
    }

    private void ScrollMainToTop()
    {
        // 切换页面、进入演奏模式或二级页时回到顶部，避免沿用上一页的滚动位置
        MainScroll.ScrollToTop();
        Dispatcher.BeginInvoke(new Action(() =>
        {
            MainScroll.UpdateLayout();
            MainScroll.ScrollToTop();
            MainScroll.ScrollToVerticalOffset(0);
        }), DispatcherPriority.ApplicationIdle);
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;
        if (Keyboard.Modifiers != ModifierKeys.None) return;
        if (Keyboard.FocusedElement is TextBoxBase) return;
        if (e.Key == Key.Escape && vm.CurrentView is SongsViewModel songs && songs.IsPerformanceMode)
        {
            // 演奏模式按 Esc 直接退出
            songs.ExitPerformanceModeCommand.Execute(null);
            e.Handled = true;
            return;
        }
        if (vm.CurrentView is not IKeyboardPlayable playable) return;

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (playable.HandleKeyDown(key))
            e.Handled = true;
    }

    private void OnWindowPreviewKeyUp(object sender, KeyEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;
        if (vm.CurrentView is not IKeyboardPlayable playable) return;

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (playable.HandleKeyUp(key))
            e.Handled = true;
    }

    private void OnDeactivated(object? sender, EventArgs e)
    {
        // 切出窗口时松开所有按键，避免长音一直响
        if (DataContext is MainViewModel vm && vm.CurrentView is IKeyboardPlayable playable)
            playable.Deactivate();
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (DataContext is MainViewModel vm)
            vm.NotifyClosing();
    }
}
