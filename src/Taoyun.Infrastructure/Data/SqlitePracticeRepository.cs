using Microsoft.Data.Sqlite;
using Taoyun.Domain;

namespace Taoyun.Infrastructure.Data;

public sealed class SqlitePracticeRepository : IPracticeRepository
{
    private readonly SqliteDb _db;

    public SqlitePracticeRepository(SqliteDb db) => _db = db;

    public Task AddDailyActivityAsync(DateOnly day, int addSeconds, int addNotes, int addSongs, CancellationToken ct = default)
        => _db.WriteAsync(async (conn, tx) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = @"
INSERT INTO daily_stats(day, practice_seconds, notes_played, songs_played)
VALUES($d, $s, $n, $g)
ON CONFLICT(day) DO UPDATE SET
  practice_seconds = practice_seconds + excluded.practice_seconds,
  notes_played = notes_played + excluded.notes_played,
  songs_played = songs_played + excluded.songs_played;";
            cmd.Parameters.AddWithValue("$d", DbConvert.Day(day));
            cmd.Parameters.AddWithValue("$s", Math.Max(0, addSeconds));
            cmd.Parameters.AddWithValue("$n", Math.Max(0, addNotes));
            cmd.Parameters.AddWithValue("$g", Math.Max(0, addSongs));
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }, ct);

    public Task<DailyStat?> GetDailyAsync(DateOnly day, CancellationToken ct = default)
        => _db.ReadAsync(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT day, practice_seconds, notes_played, songs_played FROM daily_stats WHERE day = $d;";
            cmd.Parameters.AddWithValue("$d", DbConvert.Day(day));
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            return await reader.ReadAsync(ct).ConfigureAwait(false) ? ReadDaily(reader) : null;
        }, ct);

    public Task<IReadOnlyList<DailyStat>> GetDailyRangeAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
        => _db.ReadAsync<IReadOnlyList<DailyStat>>(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT day, practice_seconds, notes_played, songs_played FROM daily_stats WHERE day >= $from AND day <= $to ORDER BY day;";
            cmd.Parameters.AddWithValue("$from", DbConvert.Day(from));
            cmd.Parameters.AddWithValue("$to", DbConvert.Day(to));
            var list = new List<DailyStat>();
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
                list.Add(ReadDaily(reader));
            return list;
        }, ct);

    private static DailyStat ReadDaily(SqliteDataReader r) => new(
        DbConvert.ParseDay(r.GetString(0)),
        r.GetInt32(1),
        r.GetInt32(2),
        r.GetInt32(3));

    public Task AddNoteStatsAsync(IEnumerable<(int NoteIndex, int Attempts, int Correct)> items, CancellationToken ct = default)
    {
        var snapshot = items.Where(i => i.Attempts > 0 || i.Correct > 0).ToList();
        if (snapshot.Count == 0) return Task.CompletedTask;
        return _db.WriteAsync(async (conn, tx) =>
        {
            foreach (var (noteIndex, attempts, correct) in snapshot)
            {
                await using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = @"
INSERT INTO note_stats(note_index, attempts, correct) VALUES($i, $a, $c)
ON CONFLICT(note_index) DO UPDATE SET
  attempts = attempts + excluded.attempts,
  correct = correct + excluded.correct;";
                cmd.Parameters.AddWithValue("$i", noteIndex);
                cmd.Parameters.AddWithValue("$a", Math.Max(0, attempts));
                cmd.Parameters.AddWithValue("$c", Math.Max(0, correct));
                await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
        }, ct);
    }

    public Task<IReadOnlyList<NoteStat>> GetAllNoteStatsAsync(CancellationToken ct = default)
        => _db.ReadAsync<IReadOnlyList<NoteStat>>(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT note_index, attempts, correct FROM note_stats ORDER BY note_index;";
            var list = new List<NoteStat>();
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
                list.Add(new NoteStat(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2)));
            return list;
        }, ct);

    public Task<SongProgress> UpsertSongAttemptAsync(string songId, int accuracy, int score, bool completed, DateTimeOffset at, CancellationToken ct = default)
        => _db.WriteAsync(async (conn, tx) =>
        {
            var now = DbConvert.Iso(at);
            await using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = @"
INSERT INTO song_progress(song_id, plays, best_accuracy, best_score, completed, last_played_at, updated_at)
VALUES($id, 1, $acc, $score, $comp, $now, $now)
ON CONFLICT(song_id) DO UPDATE SET
  plays = plays + 1,
  best_accuracy = MAX(best_accuracy, excluded.best_accuracy),
  best_score = MAX(best_score, excluded.best_score),
  completed = MAX(completed, excluded.completed),
  last_played_at = excluded.last_played_at,
  updated_at = excluded.updated_at;";
                cmd.Parameters.AddWithValue("$id", songId);
                cmd.Parameters.AddWithValue("$acc", Math.Clamp(accuracy, 0, 100));
                cmd.Parameters.AddWithValue("$score", Math.Max(0, score));
                cmd.Parameters.AddWithValue("$comp", completed ? 1 : 0);
                cmd.Parameters.AddWithValue("$now", now);
                await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await using var read = conn.CreateCommand();
            read.Transaction = tx;
            read.CommandText = "SELECT song_id, plays, best_accuracy, best_score, completed, last_played_at FROM song_progress WHERE song_id = $id;";
            read.Parameters.AddWithValue("$id", songId);
            await using var reader = await read.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (await reader.ReadAsync(ct).ConfigureAwait(false))
                return ReadSongProgress(reader);
            return new SongProgress(songId, 1, accuracy, score, completed, at);
        }, ct);

    public Task<IReadOnlyList<SongProgress>> GetAllSongProgressAsync(CancellationToken ct = default)
        => _db.ReadAsync<IReadOnlyList<SongProgress>>(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT song_id, plays, best_accuracy, best_score, completed, last_played_at FROM song_progress ORDER BY plays DESC, song_id;";
            var list = new List<SongProgress>();
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
                list.Add(ReadSongProgress(reader));
            return list;
        }, ct);

    public Task<SongProgress?> GetSongProgressAsync(string songId, CancellationToken ct = default)
        => _db.ReadAsync(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT song_id, plays, best_accuracy, best_score, completed, last_played_at FROM song_progress WHERE song_id = $id;";
            cmd.Parameters.AddWithValue("$id", songId);
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            return await reader.ReadAsync(ct).ConfigureAwait(false) ? ReadSongProgress(reader) : null;
        }, ct);

    private static SongProgress ReadSongProgress(SqliteDataReader r) => new(
        r.GetString(0),
        r.GetInt32(1),
        r.GetInt32(2),
        r.GetInt32(3),
        r.GetInt32(4) != 0,
        r.IsDBNull(5) ? null : DbConvert.ParseNullableIso(r.GetString(5)));

    public Task<IReadOnlyList<AchievementUnlock>> GetAchievementsAsync(CancellationToken ct = default)
        => _db.ReadAsync<IReadOnlyList<AchievementUnlock>>(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT id, unlocked_at FROM achievements ORDER BY unlocked_at;";
            var list = new List<AchievementUnlock>();
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                var def = Achievements.Find(reader.GetString(0));
                if (def is null) continue;
                var at = DbConvert.ParseNullableIso(reader.GetString(1)) ?? DateTimeOffset.MinValue;
                list.Add(new AchievementUnlock(def, at));
            }
            return list;
        }, ct);

    public Task<bool> TryUnlockAchievementAsync(string achievementId, DateTimeOffset at, CancellationToken ct = default)
        => _db.WriteAsync(async (conn, tx) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT OR IGNORE INTO achievements(id, unlocked_at) VALUES($id, $at);";
            cmd.Parameters.AddWithValue("$id", achievementId);
            cmd.Parameters.AddWithValue("$at", DbConvert.Iso(at));
            var rows = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            return rows > 0;
        }, ct);

    public Task ResetAllAsync(CancellationToken ct = default)
        => _db.WriteAsync(async (conn, tx) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM daily_stats; DELETE FROM song_progress; DELETE FROM note_stats; DELETE FROM achievements;";
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }, ct);
}

public sealed class SqliteSettingsStore : ISettingsStore
{
    private readonly SqliteDb _db;

    public SqliteSettingsStore(SqliteDb db) => _db = db;

    public Task<string?> GetAsync(string key, CancellationToken ct = default)
        => _db.ReadAsync(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT value FROM settings WHERE key = $k;";
            cmd.Parameters.AddWithValue("$k", key);
            var value = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            return value is null or DBNull ? null : Convert.ToString(value);
        }, ct);

    public Task SetAsync(string key, string value, CancellationToken ct = default)
        => _db.WriteAsync(async (conn, tx) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO settings(key, value) VALUES($k, $v) ON CONFLICT(key) DO UPDATE SET value = excluded.value;";
            cmd.Parameters.AddWithValue("$k", key);
            cmd.Parameters.AddWithValue("$v", value);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }, ct);
}
