namespace Taoyun.Domain;

public enum SoundTimbre
{
    Ocarina = 0,
    Ethereal = 1,
    Bright = 2,
}

public sealed record DailyStat(DateOnly Day, int PracticeSeconds, int NotesPlayed, int SongsPlayed)
{
    public int PracticeMinutes => (int)Math.Round(PracticeSeconds / 60.0, MidpointRounding.AwayFromZero);

    public bool HasActivity => PracticeSeconds > 0 || NotesPlayed > 0 || SongsPlayed > 0;
}

public sealed record SongProgress(
    string SongId,
    int Plays,
    int BestAccuracy,
    int BestScore,
    bool Completed,
    DateTimeOffset? LastPlayedAt);

public sealed record NoteStat(int NoteIndex, int Attempts, int Correct)
{
    public int Accuracy => Attempts <= 0 ? 0 : (int)Math.Round(Correct * 100.0 / Attempts, MidpointRounding.AwayFromZero);
}

public sealed record AchievementDef(string Id, string Title, string Description, string Icon);

public sealed record AchievementUnlock(AchievementDef Definition, DateTimeOffset UnlockedAt);

public sealed record SongAttemptResult(
    SongProgress Progress,
    int NewAccuracy,
    bool IsNewBestAccuracy,
    IReadOnlyList<AchievementUnlock> NewAchievements);

public static class Achievements
{
    public static readonly IReadOnlyList<AchievementDef> All = new AchievementDef[]
    {
        new("first_note", "初试啼声", "第一次吹响陶笛音符", "🎵"),
        new("fingering_20", "指法入门", "累计吹对 20 个音符", "🎯"),
        new("first_song", "第一首曲子", "完整跟奏完任意一首曲目", "🏆"),
        new("perfect_song", "完美演奏", "某首曲目达到 100% 准确率", "💯"),
        new("songs_5", "曲目达人", "完成 5 首不同曲目", "🎶"),
        new("streak_3", "三日坚持", "连续练习 3 天", "🔥"),
        new("streak_7", "七日不辍", "连续练习 7 天", "📅"),
        new("minutes_60", "一小时", "累计练习满 60 分钟", "⏱"),
    };

    public static AchievementDef? Find(string id) => All.FirstOrDefault(a => a.Id == id);
}
