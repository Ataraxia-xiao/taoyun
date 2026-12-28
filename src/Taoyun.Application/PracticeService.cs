using Taoyun.Domain;

namespace Taoyun.Application;

/// <summary>首页/统计页用的聚合快照。</summary>
public sealed record OverallStats(
    int TotalSeconds,
    int TotalDays,
    int TotalNotes,
    int SongsCompleted,
    int TotalSongPlays,
    int TotalAttempts,
    int TotalCorrect,
    int StreakDays,
    IReadOnlyList<DailyStat> LastDays,
    IReadOnlyList<NoteStat> NoteStats,
    IReadOnlyList<SongProgress> SongProgress,
    IReadOnlyList<AchievementUnlock> Achievements)
{
    public int TotalMinutes => (int)Math.Round(TotalSeconds / 60.0, MidpointRounding.AwayFromZero);

    public int FingeringAccuracy => TotalAttempts <= 0 ? 0 : (int)Math.Round(TotalCorrect * 100.0 / TotalAttempts, MidpointRounding.AwayFromZero);
}

/// <summary>练习记录服务：把吹奏、指法挑战、曲目跟奏写入本地数据库，并负责连续打卡与成就判定。</summary>
public sealed class PracticeService
{
    private readonly IPracticeRepository _repo;
    private readonly IClock _clock;
    private readonly IAppLogger _log;

    public PracticeService(IPracticeRepository repo, IClock clock, IAppLogger log)
    {
        _repo = repo;
        _clock = clock;
        _log = log;
    }

    public IClock Clock => _clock;

    /// <summary>记录自由演奏产生的时长与音符数。</summary>
    public async Task RecordPlayActivityAsync(int seconds, int notes, CancellationToken ct = default)
    {
        if (seconds <= 0 && notes <= 0) return;
        await _repo.AddDailyActivityAsync(_clock.Today, Math.Clamp(seconds, 0, 7200), Math.Max(0, notes), 0, ct).ConfigureAwait(false);
    }

    /// <summary>记录一次指法挑战作答（含用时）。</summary>
    public async Task<IReadOnlyList<AchievementUnlock>> RecordFingeringAttemptAsync(int noteIndex, bool correct, int elapsedSeconds, CancellationToken ct = default)
    {
        await _repo.AddNoteStatsAsync(new[] { (noteIndex, 1, correct ? 1 : 0) }, ct).ConfigureAwait(false);
        await _repo.AddDailyActivityAsync(_clock.Today, Math.Clamp(elapsedSeconds, 0, 300), correct ? 1 : 0, 0, ct).ConfigureAwait(false);
        return await CheckAchievementsAsync(ct).ConfigureAwait(false);
    }

    /// <summary>记录一次完成的曲目跟奏，返回成绩与最新解锁的成就。</summary>
    public async Task<SongAttemptResult> RecordSongAttemptAsync(
        Song song,
        int correct,
        int wrong,
        int elapsedSeconds,
        IReadOnlyDictionary<int, (int Attempts, int Correct)> noteStats,
        CancellationToken ct = default)
    {
        var accuracy = SongScorer.Accuracy(correct, wrong);
        var score = SongScorer.Score(accuracy);
        var before = await _repo.GetSongProgressAsync(song.Id, ct).ConfigureAwait(false);
        var progress = await _repo.UpsertSongAttemptAsync(song.Id, accuracy, score, completed: true, _clock.Now, ct).ConfigureAwait(false);
        if (noteStats.Count > 0)
        {
            await _repo.AddNoteStatsAsync(
                noteStats.Select(kv => (kv.Key, kv.Value.Attempts, kv.Value.Correct)),
                ct).ConfigureAwait(false);
        }
        await _repo.AddDailyActivityAsync(_clock.Today, Math.Clamp(elapsedSeconds, 0, 7200), correct, 1, ct).ConfigureAwait(false);
        var unlocked = await CheckAchievementsAsync(ct).ConfigureAwait(false);
        var isNewBest = before is null || accuracy > before.BestAccuracy;
        return new SongAttemptResult(progress, accuracy, isNewBest, unlocked);
    }

    public Task<DailyStat?> GetTodayAsync(CancellationToken ct = default) => _repo.GetDailyAsync(_clock.Today, ct);

    public Task<IReadOnlyList<SongProgress>> GetSongProgressAsync(CancellationToken ct = default) => _repo.GetAllSongProgressAsync(ct);

    public async Task<IReadOnlyList<DailyStat>> GetLastDaysAsync(int days, CancellationToken ct = default)
    {
        var today = _clock.Today;
        var stats = await _repo.GetDailyRangeAsync(today.AddDays(-(days - 1)), today, ct).ConfigureAwait(false);
        var map = stats.ToDictionary(s => s.Day);
        var result = new List<DailyStat>(days);
        for (var i = days - 1; i >= 0; i--)
        {
            var day = today.AddDays(-i);
            result.Add(map.TryGetValue(day, out var s) ? s : new DailyStat(day, 0, 0, 0));
        }
        return result;
    }

    public async Task<int> GetStreakAsync(CancellationToken ct = default)
    {
        var today = _clock.Today;
        var stats = await _repo.GetDailyRangeAsync(today.AddDays(-400), today, ct).ConfigureAwait(false);
        return ComputeStreak(stats, today);
    }

    /// <summary>连续打卡天数：今天有练习则从今天往回数，否则从昨天往回数。</summary>
    public static int ComputeStreak(IEnumerable<DailyStat> stats, DateOnly today)
    {
        var activeDays = stats.Where(s => s.HasActivity).Select(s => s.Day).ToHashSet();
        var cursor = activeDays.Contains(today) ? today : today.AddDays(-1);
        var streak = 0;
        while (activeDays.Contains(cursor))
        {
            streak++;
            cursor = cursor.AddDays(-1);
        }
        return streak;
    }

    public async Task<OverallStats> GetOverallStatsAsync(int days = 14, CancellationToken ct = default)
    {
        var today = _clock.Today;
        var daily = await _repo.GetDailyRangeAsync(today.AddDays(-400), today, ct).ConfigureAwait(false);
        var lastDays = await GetLastDaysAsync(days, ct).ConfigureAwait(false);
        var notes = await _repo.GetAllNoteStatsAsync(ct).ConfigureAwait(false);
        var songs = await _repo.GetAllSongProgressAsync(ct).ConfigureAwait(false);
        var achievements = await _repo.GetAchievementsAsync(ct).ConfigureAwait(false);

        return new OverallStats(
            TotalSeconds: daily.Sum(d => d.PracticeSeconds),
            TotalDays: daily.Count(d => d.HasActivity),
            TotalNotes: daily.Sum(d => d.NotesPlayed),
            SongsCompleted: songs.Count(s => s.Completed),
            TotalSongPlays: songs.Sum(s => s.Plays),
            TotalAttempts: notes.Sum(n => n.Attempts),
            TotalCorrect: notes.Sum(n => n.Correct),
            StreakDays: ComputeStreak(daily, today),
            LastDays: lastDays,
            NoteStats: notes,
            SongProgress: songs,
            Achievements: achievements);
    }

    /// <summary>按当前累计数据检查并解锁成就，返回本次新解锁的成就。</summary>
    public async Task<IReadOnlyList<AchievementUnlock>> CheckAchievementsAsync(CancellationToken ct = default)
    {
        try
        {
            var existing = await _repo.GetAchievementsAsync(ct).ConfigureAwait(false);
            var unlockedIds = existing.Select(a => a.Definition.Id).ToHashSet();
            var today = _clock.Today;
            var daily = await _repo.GetDailyRangeAsync(today.AddDays(-400), today, ct).ConfigureAwait(false);
            var notes = await _repo.GetAllNoteStatsAsync(ct).ConfigureAwait(false);
            var songs = await _repo.GetAllSongProgressAsync(ct).ConfigureAwait(false);

            var totalSeconds = daily.Sum(d => d.PracticeSeconds);
            var totalNotes = daily.Sum(d => d.NotesPlayed);
            var totalCorrect = notes.Sum(n => n.Correct);
            var completedSongs = songs.Count(s => s.Completed);
            var perfect = songs.Any(s => s.BestAccuracy >= 100);
            var streak = ComputeStreak(daily, today);

            bool IsMet(string id) => id switch
            {
                "first_note" => totalNotes >= 1,
                "fingering_20" => totalCorrect >= 20,
                "first_song" => completedSongs >= 1,
                "perfect_song" => perfect,
                "songs_5" => completedSongs >= 5,
                "streak_3" => streak >= 3,
                "streak_7" => streak >= 7,
                "minutes_60" => totalSeconds >= 3600,
                _ => false,
            };

            var newly = new List<AchievementUnlock>();
            foreach (var def in Achievements.All)
            {
                if (unlockedIds.Contains(def.Id) || !IsMet(def.Id)) continue;
                var now = _clock.Now;
                if (await _repo.TryUnlockAchievementAsync(def.Id, now, ct).ConfigureAwait(false))
                    newly.Add(new AchievementUnlock(def, now));
            }
            return newly;
        }
        catch (Exception ex)
        {
            _log.Error("检查成就失败", ex);
            return Array.Empty<AchievementUnlock>();
        }
    }

    public Task ResetAsync(CancellationToken ct = default) => _repo.ResetAllAsync(ct);
}
