using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using Taoyun.App.Infrastructure;
using Taoyun.Application;
using Taoyun.Domain;

namespace Taoyun.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly IServiceProvider _sp;
    private readonly SettingsService _settings;
    private readonly PracticeService _practice;
    private readonly PlaybackService _playback;
    private readonly AppNavigation _nav;
    private readonly AppEvents _events;
    private readonly IAppLogger _log;
    private int _goalMinutes = 10;

    [ObservableProperty] private object? currentView;
    [ObservableProperty] private string pageTitle = "首页";
    [ObservableProperty] private string pageSub = "";
    [ObservableProperty] private string todayText = "今日 0 分钟";
    [ObservableProperty] private string streakText = "连续 0 天";
    [ObservableProperty] private bool isDarkTheme;
    [ObservableProperty] private bool isPerformanceMode;

    public ObservableCollection<NavItem> NavItems { get; } = new()
    {
        new NavItem { Key = "home", Label = "首页", Icon = "⌂" },
        new NavItem { Key = "fingering", Label = "指法", Icon = "◎" },
        new NavItem { Key = "learn", Label = "乐理", Icon = "♪" },
        new NavItem { Key = "play", Label = "演奏", Icon = "♫" },
        new NavItem { Key = "songs", Label = "曲目", Icon = "♬" },
        new NavItem { Key = "stats", Label = "统计", Icon = "▤" },
        new NavItem { Key = "settings", Label = "设置", Icon = "⚙" },
    };

    public MainViewModel(
        IServiceProvider sp,
        SettingsService settings,
        PracticeService practice,
        PlaybackService playback,
        AppNavigation nav,
        AppEvents events,
        IAppLogger log)
    {
        _sp = sp;
        _settings = settings;
        _practice = practice;
        _playback = playback;
        _nav = nav;
        _events = events;
        _log = log;

        _nav.NavigateRequested += (page, arg) => _ = NavigateAsync(page, arg);
        _events.StatsChanged += () => _ = RefreshTopBarAsync();
        _events.SettingsChanged += () => _ = ApplySettingsAsync();
        _events.PerformanceModeChanged += on => IsPerformanceMode = on;
    }

    public async Task InitializeAsync()
    {
        await ApplySettingsAsync();
        await NavigateAsync("home", null);
    }

    public async Task ApplySettingsAsync()
    {
        try
        {
            var settings = await _settings.LoadAsync();
            _goalMinutes = settings.DailyGoalMinutes;
            ThemeManager.Apply(settings.Theme == "Dark");
            IsDarkTheme = ThemeManager.IsDark;
            _playback.SetVolume(settings.Volume / 100.0);
            _playback.SetTimbre(settings.Timbre);
            await RefreshTopBarAsync();
        }
        catch (Exception ex)
        {
            _log.Error("应用设置失败", ex);
        }
    }

    public async Task NavigateAsync(string page, object? arg)
    {
        IsPerformanceMode = false;
        if (CurrentView is IKeyboardPlayable oldKey) oldKey.Deactivate();
        if (CurrentView is IPageViewModel oldPage)
        {
            try { await oldPage.OnNavigatedFromAsync(); }
            catch (Exception ex) { _log.Error("离开页面清理失败", ex); }
        }

        IPageViewModel vm;
        string title;
        string sub;
        switch (page)
        {
            case "fingering":
                vm = _sp.GetRequiredService<FingeringViewModel>();
                title = "指法";
                sub = "点一下音孔切换按住/放开：全部按住是低音6，逐个放开到高音4";
                break;
            case "learn":
                vm = _sp.GetRequiredService<LearnViewModel>();
                title = "陶韵学堂";
                sub = "指法、简谱、气息与练习方法，从零把 12 孔陶笛学明白";
                break;
            case "play":
                vm = _sp.GetRequiredService<PlayViewModel>();
                title = "演奏";
                sub = "按住音符键吹奏，松开收音；也可以直接用鼠标点琴键";
                break;
            case "songs":
                vm = _sp.GetRequiredService<SongsViewModel>();
                title = "曲目";
                sub = "先听一遍示范，再跟着高亮提示一个音一个音吹";
                break;
            case "stats":
                vm = _sp.GetRequiredService<StatsViewModel>();
                title = "统计";
                sub = "看见每天累积的练习痕迹，解锁属于你的成就";
                break;
            case "settings":
                vm = _sp.GetRequiredService<SettingsViewModel>();
                title = "设置";
                sub = "音色、音量与每日目标都保存在本机";
                break;
            default:
                page = "home";
                vm = _sp.GetRequiredService<HomeViewModel>();
                title = "首页";
                sub = "12 孔陶笛，从第一个音开始";
                break;
        }

        foreach (var item in NavItems) item.IsActive = item.Key == page;
        PageTitle = title;
        PageSub = sub;
        CurrentView = vm;

        try
        {
            await vm.InitializeAsync(arg);
        }
        catch (Exception ex)
        {
            _log.Error($"初始化页面 {page} 失败", ex);
        }
        await RefreshTopBarAsync();
    }

    public async Task RefreshTopBarAsync()
    {
        try
        {
            var today = await _practice.GetTodayAsync();
            var streak = await _practice.GetStreakAsync();
            var seconds = today?.PracticeSeconds ?? 0;
            var minutes = (int)Math.Round(seconds / 60.0, MidpointRounding.AwayFromZero);
            TodayText = $"今日 {minutes} / {_goalMinutes} 分钟";
            StreakText = $"连续 {streak} 天";
        }
        catch (Exception ex)
        {
            _log.Error("刷新顶栏失败", ex);
        }
    }

    [RelayCommand]
    private async Task Navigate(string key) => await NavigateAsync(key, null);

    [RelayCommand]
    private async Task ToggleTheme()
    {
        try
        {
            var s = await _settings.LoadAsync();
            var next = s with { Theme = s.Theme == "Dark" ? "Light" : "Dark" };
            await _settings.SaveAsync(next);
            await ApplySettingsAsync();
            _events.RaiseSettingsChanged();
        }
        catch (Exception ex)
        {
            _log.Error("切换主题失败", ex);
        }
    }

    /// <summary>窗口关闭前调用：停掉声音并补记本页尚未写入的练习数据。</summary>
    public void NotifyClosing()
    {
        try
        {
            if (CurrentView is IKeyboardPlayable kp) kp.Deactivate();
            if (CurrentView is IPageViewModel page)
                Task.Run(() => page.OnNavigatedFromAsync()).Wait(1500);
        }
        catch (Exception ex)
        {
            _log.Error("退出清理失败", ex);
        }
        _playback.StopAll();
    }
}
