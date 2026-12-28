namespace Taoyun.Domain;

public interface IClock
{
    DateTimeOffset Now { get; }
    DateOnly Today { get; }
}

public interface IAppLogger
{
    void Info(string message);
    void Warn(string message);
    void Error(string message, Exception? exception = null);
}

public interface IOcarinaAudioEngine : IDisposable
{
    bool IsAvailable { get; }
    void SetVolume(double volume);
    void SetTimbre(SoundTimbre timbre);
    void NoteOn(int voiceId, int midiNote, double velocity = 1.0);
    void NoteOff(int voiceId);
    void AllNotesOff();
    void PlayClick(bool accent);
}

public interface ISongLibrary
{
    IReadOnlyList<Song> Songs { get; }
    Song? Find(string id);
}

public interface IPracticeRepository
{
    Task AddDailyActivityAsync(DateOnly day, int addSeconds, int addNotes, int addSongs, CancellationToken ct = default);
    Task<DailyStat?> GetDailyAsync(DateOnly day, CancellationToken ct = default);
    Task<IReadOnlyList<DailyStat>> GetDailyRangeAsync(DateOnly from, DateOnly to, CancellationToken ct = default);

    Task AddNoteStatsAsync(IEnumerable<(int NoteIndex, int Attempts, int Correct)> items, CancellationToken ct = default);
    Task<IReadOnlyList<NoteStat>> GetAllNoteStatsAsync(CancellationToken ct = default);

    Task<SongProgress> UpsertSongAttemptAsync(string songId, int accuracy, int score, bool completed, DateTimeOffset at, CancellationToken ct = default);
    Task<IReadOnlyList<SongProgress>> GetAllSongProgressAsync(CancellationToken ct = default);
    Task<SongProgress?> GetSongProgressAsync(string songId, CancellationToken ct = default);

    Task<IReadOnlyList<AchievementUnlock>> GetAchievementsAsync(CancellationToken ct = default);
    Task<bool> TryUnlockAchievementAsync(string achievementId, DateTimeOffset at, CancellationToken ct = default);

    Task ResetAllAsync(CancellationToken ct = default);
}

public interface ISettingsStore
{
    Task<string?> GetAsync(string key, CancellationToken ct = default);
    Task SetAsync(string key, string value, CancellationToken ct = default);
}
