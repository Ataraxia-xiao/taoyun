using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Taoyun.App.Infrastructure;
using Taoyun.Application;
using Taoyun.Domain;

namespace Taoyun.App.ViewModels;

public sealed class DayBarVm
{
    public string DayLabel { get; init; } = "";
    public string Tooltip { get; init; } = "";
    public int Seconds { get; init; }
    public bool IsToday { get; init; }
}

public sealed class SongScoreVm
{
    public string Title { get; init; } = "";
    public string Subtitle { get; init; } = "";
    public string BestText { get; init; } = "未练习";
    public string PlaysText { get; init; } = "";
    public int BestAccuracy { get; init; }
    public bool Completed { get; init; }
    public bool HasPlayed { get; init; }
}

public sealed class NoteMasteryVm
{
    public string DisplayName { get; init; } = "";
    public string Jianpu { get; init; } = "";
    public string PitchName { get; init; } = "";
    public int Accuracy { get; init; }
    public bool HasData { get; init; }
    public string Detail { get; init; } = "";
}

public sealed class AchievementVm
{
    public string Icon { get; init; } = "";
    public string Title { get; init; } = "";
    public string Description { get; init; } = "";
    public bool IsUnlocked { get; init; }
    public string UnlockedText { get; init; } = "";
}

public sealed partial class StatsViewModel : ObservableObject, IPageViewModel
{
    private readonly PracticeService _practice;
    private readonly ISongLibrary _songs;
    private readonly IAppLogger _log;

    [ObservableProperty] private string totalMinutesText = "0";
    [ObservableProperty] private string totalDaysText = "0";
    [ObservableProperty] private string totalNotesText = "0";
    [ObservableProperty] private string songsCompletedText = "0 / 0";
    [ObservableProperty] private string accuracyText = "—";
    [ObservableProperty] private string streakText = "0";
    [ObservableProperty] private string unlockedCountText = "";
    [ObservableProperty] private bool hasAnyData;

    public ObservableCollection<DayBarVm> Days { get; } = new();
    public ObservableCollection<SongScoreVm> Songs { get; } = new();
    public ObservableCollection<NoteMasteryVm> Notes { get; } = new();
    public ObservableCollection<AchievementVm> Achievements { get; } = new();

    public StatsViewModel(PracticeService practice, ISongLibrary songs, IAppLogger log)
    {
        _practice = practice;
        _songs = songs;
        _log = log;
    }

    public async Task InitializeAsync(object? arg)
    {
        try
        {
            var stats = await _practice.GetOverallStatsAsync(14);
            TotalMinutesText = stats.TotalMinutes.ToString();
            TotalDaysText = stats.TotalDays.ToString();
            TotalNotesText = stats.TotalNotes.ToString();
            SongsCompletedText = $"{stats.SongsCompleted} / {_songs.Songs.Count}";
            AccuracyText = stats.TotalAttempts == 0 ? "—" : $"{stats.FingeringAccuracy}%";
            StreakText = stats.StreakDays.ToString();
            HasAnyData = stats.TotalDays > 0;

            var today = _practice.Clock.Today;
            Days.Clear();
            foreach (var d in stats.LastDays)
            {
                Days.Add(new DayBarVm
                {
                    DayLabel = d.Day.ToString("M/d"),
                    Tooltip = $"{d.Day:yyyy-MM-dd} · {d.PracticeMinutes} 分钟 · {d.NotesPlayed} 个音符",
                    Seconds = d.PracticeSeconds,
                    IsToday = d.Day == today,
                });
            }

            var progressMap = stats.SongProgress.ToDictionary(p => p.SongId);
            Songs.Clear();
            foreach (var song in _songs.Songs)
            {
                if (progressMap.TryGetValue(song.Id, out var p) && p.Plays > 0)
                {
                    Songs.Add(new SongScoreVm
                    {
                        Title = song.Title,
                        Subtitle = song.Subtitle,
                        BestText = $"{p.BestAccuracy}%",
                        PlaysText = $"练过 {p.Plays} 次",
                        BestAccuracy = p.BestAccuracy,
                        Completed = p.Completed,
                        HasPlayed = true,
                    });
                }
                else
                {
                    Songs.Add(new SongScoreVm
                    {
                        Title = song.Title,
                        Subtitle = song.Subtitle,
                        BestText = "未练习",
                        PlaysText = "",
                        BestAccuracy = 0,
                        Completed = false,
                        HasPlayed = false,
                    });
                }
            }

            var noteMap = stats.NoteStats.ToDictionary(n => n.NoteIndex);
            Notes.Clear();
            foreach (var note in FingeringChart.Notes)
            {
                if (noteMap.TryGetValue(note.Index, out var s) && s.Attempts > 0)
                {
                    Notes.Add(new NoteMasteryVm
                    {
                        DisplayName = note.DisplayName,
                        Jianpu = note.JianpuLabel,
                        PitchName = note.PitchName,
                        Accuracy = s.Accuracy,
                        HasData = true,
                        Detail = $"对 {s.Correct} / {s.Attempts} 次",
                    });
                }
                else
                {
                    Notes.Add(new NoteMasteryVm
                    {
                        DisplayName = note.DisplayName,
                        Jianpu = note.JianpuLabel,
                        PitchName = note.PitchName,
                        Accuracy = 0,
                        HasData = false,
                        Detail = "还没练过",
                    });
                }
            }

            var unlockedMap = stats.Achievements.ToDictionary(a => a.Definition.Id);
            Achievements.Clear();
            foreach (var def in Taoyun.Domain.Achievements.All)
            {
                var unlocked = unlockedMap.TryGetValue(def.Id, out var u);
                Achievements.Add(new AchievementVm
                {
                    Icon = def.Icon,
                    Title = def.Title,
                    Description = def.Description,
                    IsUnlocked = unlocked,
                    UnlockedText = unlocked ? u!.UnlockedAt.ToLocalTime().ToString("M月d日") : "",
                });
            }
            UnlockedCountText = $"已解锁 {unlockedMap.Count} / {Taoyun.Domain.Achievements.All.Count}";
        }
        catch (Exception ex)
        {
            _log.Error("加载统计失败", ex);
        }
    }

    public Task OnNavigatedFromAsync() => Task.CompletedTask;
}
