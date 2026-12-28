using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Taoyun.App.Infrastructure;
using Taoyun.Application;
using Taoyun.Domain;

namespace Taoyun.App.ViewModels;

public sealed class RecentSongVm
{
    public string Title { get; init; } = "";
    public string Subtitle { get; init; } = "";
    public string AccuracyText { get; init; } = "";
    public string PlaysText { get; init; } = "";
    public int Progress { get; init; }
    public bool IsCompleted { get; init; }
}

public sealed partial class HomeViewModel : ObservableObject, IPageViewModel
{
    private static readonly string[] Tips =
    {
        "陶笛是「吹」与「按」的配合：换孔时气息不要断，指法变化越干脆，音与音之间越干净。",
        "高音区（高音1~高音4）需要更集中的气息，嘴型保持放松，想象把气吹成一条细线。",
        "低音区的副孔一定要盖严：轻轻用指腹贴住孔边，漏一点气音准就会偏低。",
        "第一次练一首新曲子，先慢速把每个音吹准，再逐步加快到原速。",
        "长音练习：每个音保持 6~8 秒，听一听音尾有没有往下掉，气息要均匀稳定。",
        "吹奏前做几次深呼吸，肩膀放松；紧张时音色会发紧、高音容易吹不上去。",
        "每天 10 分钟比周末一次练一小时更有效，先点「演奏」热热手指吧。",
        "指法不确定时，去「指法」页点一下那个音，看看哪些孔要按住，再跟着听一遍。",
    };

    private readonly PracticeService _practice;
    private readonly SettingsService _settings;
    private readonly ISongLibrary _songs;
    private readonly PlaybackService _playback;
    private readonly AppNavigation _nav;
    private readonly IAppLogger _log;

    [ObservableProperty] private string greeting = "你好";
    [ObservableProperty] private string dateText = "";
    [ObservableProperty] private string todayMinutesText = "0";
    [ObservableProperty] private string todayGoalText = "目标 10 分钟";
    [ObservableProperty] private double todayProgress;
    [ObservableProperty] private string todayProgressText = "";
    [ObservableProperty] private string todayNotesText = "0";
    [ObservableProperty] private string streakText = "0";
    [ObservableProperty] private string songProgressText = "0 / 0";
    [ObservableProperty] private string recommendedTitle = "";
    [ObservableProperty] private string recommendedSub = "";
    [ObservableProperty] private string recommendedTip = "";
    [ObservableProperty] private string recommendedActionText = "去练习";
    [ObservableProperty] private bool hasRecommended;
    [ObservableProperty] private string audioNotice = "";
    [ObservableProperty] private string tipOfDay = "";
    [ObservableProperty] private bool hasRecentSongs;

    public string RecommendedSongId { get; private set; } = "";

    public ObservableCollection<RecentSongVm> RecentSongs { get; } = new();

    public HomeViewModel(
        PracticeService practice,
        SettingsService settings,
        ISongLibrary songs,
        PlaybackService playback,
        AppNavigation nav,
        IAppLogger log)
    {
        _practice = practice;
        _settings = settings;
        _songs = songs;
        _playback = playback;
        _nav = nav;
        _log = log;
    }

    public async Task InitializeAsync(object? arg)
    {
        var now = DateTimeOffset.Now;
        Greeting = now.Hour < 6 ? "夜深了" : now.Hour < 12 ? "上午好" : now.Hour < 18 ? "下午好" : "晚上好";
        try { DateText = now.ToString("yyyy 年 M 月 d 日 · dddd", new CultureInfo("zh-CN")); }
        catch { DateText = now.ToString("yyyy 年 M 月 d 日"); }
        TipOfDay = Tips[Math.Abs(now.DayOfYear) % Tips.Length];
        AudioNotice = _playback.IsAudioAvailable ? "" : "未检测到可用的音频输出设备，发声功能已静音，其余功能仍可正常使用。";

        try
        {
            var settings = await _settings.LoadAsync();
            var stats = await _practice.GetOverallStatsAsync(7);
            var today = stats.LastDays.Count > 0 ? stats.LastDays[^1] : null;
            var todaySeconds = today?.PracticeSeconds ?? 0;
            TodayMinutesText = ((int)Math.Round(todaySeconds / 60.0, MidpointRounding.AwayFromZero)).ToString();
            TodayGoalText = $"目标 {settings.DailyGoalMinutes} 分钟";
            TodayProgress = settings.DailyGoalMinutes <= 0
                ? 0
                : Math.Min(100.0, todaySeconds / (settings.DailyGoalMinutes * 60.0) * 100.0);
            TodayProgressText = todaySeconds <= 0
                ? "今天还没开始，吹一个音就算数"
                : todaySeconds >= settings.DailyGoalMinutes * 60
                    ? "今日目标已达成，真不错！"
                    : $"已练习 {todaySeconds} 秒，继续保持";
            TodayNotesText = (today?.NotesPlayed ?? 0).ToString();
            StreakText = stats.StreakDays.ToString();
            SongProgressText = $"{stats.SongsCompleted} / {_songs.Songs.Count}";

            var progressMap = stats.SongProgress.ToDictionary(p => p.SongId);
            var recommended = _songs.Songs.FirstOrDefault(s =>
                                  !progressMap.TryGetValue(s.Id, out var p) || !p.Completed)
                              ?? _songs.Songs.OrderBy(s => progressMap.TryGetValue(s.Id, out var p) ? p.BestAccuracy : 0).FirstOrDefault();

            if (recommended is not null)
            {
                HasRecommended = true;
                RecommendedSongId = recommended.Id;
                RecommendedTitle = recommended.Title;
                RecommendedSub = $"{recommended.Subtitle} · {recommended.DifficultyLabel} · {recommended.RangeLabel}";
                RecommendedTip = recommended.Tip;
                RecommendedActionText = progressMap.TryGetValue(recommended.Id, out var rp) && rp.Completed
                    ? $"已通关 · 最佳 {rp.BestAccuracy}%"
                    : "去练习";
            }
            else
            {
                HasRecommended = false;
            }

            RecentSongs.Clear();
            foreach (var p in stats.SongProgress
                         .OrderByDescending(p => p.LastPlayedAt ?? DateTimeOffset.MinValue)
                         .Take(4))
            {
                var song = _songs.Find(p.SongId);
                if (song is null) continue;
                RecentSongs.Add(new RecentSongVm
                {
                    Title = song.Title,
                    Subtitle = song.Subtitle,
                    AccuracyText = $"{p.BestAccuracy}%",
                    PlaysText = $"练过 {p.Plays} 次",
                    Progress = p.BestAccuracy,
                    IsCompleted = p.Completed,
                });
            }
            HasRecentSongs = RecentSongs.Count > 0;
        }
        catch (Exception ex)
        {
            _log.Error("加载首页数据失败", ex);
        }
    }

    public Task OnNavigatedFromAsync() => Task.CompletedTask;

    [RelayCommand] private void GoPlay() => _nav.Navigate("play");
    [RelayCommand] private void GoFingering() => _nav.Navigate("fingering");
    [RelayCommand] private void GoLearn() => _nav.Navigate("learn");
    [RelayCommand] private void GoSongs() => _nav.Navigate("songs");
    [RelayCommand] private void GoStats() => _nav.Navigate("stats");
    [RelayCommand] private void GoRecommended() => _nav.Navigate("songs", RecommendedSongId);
}
