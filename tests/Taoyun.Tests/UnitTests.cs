using Taoyun.Application;
using Taoyun.Domain;
using Taoyun.Infrastructure.Data;
using Taoyun.Infrastructure.Seed;
using Taoyun.Infrastructure.Sound;

namespace Taoyun.Tests;

public sealed class FingeringChartTests
{
    [Fact]
    public void Chart_Has13Notes_FromA4ToF6_For12HoleOcarina()
    {
        Assert.Equal(12, FingeringChart.HoleCount);
        Assert.Equal(13, FingeringChart.Notes.Count);
        Assert.Equal(69, FingeringChart.Notes[0].Midi);
        Assert.Equal("A4", FingeringChart.Notes[0].PitchName);
        Assert.Equal("低音6", FingeringChart.Notes[0].DisplayName);
        Assert.Equal(71, FingeringChart.Notes[1].Midi);
        Assert.Equal("低音7", FingeringChart.Notes[1].DisplayName);
        Assert.Equal(72, FingeringChart.Notes[2].Midi);
        Assert.Equal("中音1", FingeringChart.Notes[2].DisplayName);
        Assert.Equal("中音5", FingeringChart.Notes[6].DisplayName);
        Assert.Equal("高音1", FingeringChart.Notes[9].DisplayName);
        Assert.Equal(89, FingeringChart.Notes[^1].Midi);
        Assert.Equal("F6", FingeringChart.Notes[^1].PitchName);
        Assert.Equal("高音4", FingeringChart.Notes[^1].DisplayName);
        Assert.False(FingeringChart.TryGetByDegree(5, -1, out _)); // 低音5（G4）低于 12 孔陶笛音域
        Assert.False(FingeringChart.TryGetByDegree(4, -1, out _)); // 低音4（F4）低于音域
        Assert.False(FingeringChart.TryGetByDegree(5, 1, out _));  // 高音5（G6）高于音域
        Assert.True(FingeringChart.TryGetByDegree(6, -1, out var lowLa));
        Assert.Equal(0, lowLa.Index);
        Assert.True(FingeringChart.TryGetByDegree(4, 1, out var highFa));
        Assert.Equal(12, highFa.Index);
    }

    [Fact]
    public void LowestNote_RequiresAll12HolesClosed_AndEachStepOpensOneHole()
    {
        var lowest = FingeringChart.Get(0);
        Assert.Equal(FingeringChart.AllClosedMask, lowest.ClosedMask);
        Assert.Equal(12, lowest.ClosedCount);
        Assert.Equal(0, FingeringChart.Get(12).ClosedCount);
        Assert.Equal(0UL, FingeringChart.Get(12).ClosedMask);

        for (var i = 1; i < FingeringChart.NoteCount; i++)
            Assert.Equal(FingeringChart.Get(i - 1).ClosedCount - 1, FingeringChart.Get(i).ClosedCount);

        // 放开顺序：左手大副孔 → 右手小副孔 → 右小指 → … → 左拇指
        Assert.Equal(12, FingeringChart.OpenOrder.Length);
        Assert.Equal(Hole.LeftSub, FingeringChart.OpenOrder[0]);
        Assert.Equal(Hole.RightSub, FingeringChart.OpenOrder[1]);
        Assert.Equal("左手", FingeringChart.HoleInfoOf(Hole.LeftSub).Hand);
        Assert.Equal("右手", FingeringChart.HoleInfoOf(Hole.RightSub).Hand);
        Assert.True(FingeringChart.HoleInfoOf(Hole.LeftSub).IsSub);
        Assert.True(FingeringChart.HoleInfoOf(Hole.RightSub).IsSub);
        Assert.Equal(Hole.LeftThumb, FingeringChart.OpenOrder[^1]);
    }

    [Fact]
    public void StandardFingerings_Match12HoleOcarinaChart()
    {
        // 低音7（B4）：只放开左手大副孔，右手小副孔还按着
        var b4 = FingeringChart.Get(1);
        Assert.False(FingeringChart.IsClosed(b4.ClosedMask, Hole.LeftSub));
        Assert.True(FingeringChart.IsClosed(b4.ClosedMask, Hole.RightSub));

        // 中音1（C5）：只放开两个副孔（左大 + 右小），10 个主音孔全部按住
        var c5 = FingeringChart.Get(2);
        Assert.False(FingeringChart.IsClosed(c5.ClosedMask, Hole.LeftSub));
        Assert.False(FingeringChart.IsClosed(c5.ClosedMask, Hole.RightSub));
        Assert.True(FingeringChart.IsClosed(c5.ClosedMask, Hole.RightPinky));
        Assert.True(FingeringChart.IsClosed(c5.ClosedMask, Hole.LeftThumb));
        Assert.Equal(10, c5.ClosedCount);

        // 中音6（A5）：右手全开（含右拇指），左手五指全部按住
        var a5 = FingeringChart.Get(7);
        foreach (var h in new[] { Hole.RightIndex, Hole.RightMiddle, Hole.RightRing, Hole.RightPinky, Hole.RightThumb })
            Assert.False(FingeringChart.IsClosed(a5.ClosedMask, h), h.ToString());
        foreach (var h in new[] { Hole.LeftIndex, Hole.LeftMiddle, Hole.LeftRing, Hole.LeftPinky, Hole.LeftThumb })
            Assert.True(FingeringChart.IsClosed(a5.ClosedMask, h), h.ToString());

        // 高音3（E6）：只剩左拇指按住；高音4（F6）：全部放开
        var e6 = FingeringChart.Get(11);
        Assert.Equal(FingeringChart.AllClosedMask & (1UL << (int)Hole.LeftThumb), e6.ClosedMask);
        Assert.Equal(0UL, FingeringChart.Get(12).ClosedMask);
    }

    [Fact]
    public void AllFingerings_AreUnique_AndRoundTripThroughDetect()
    {
        var masks = FingeringChart.Notes.Select(n => n.ClosedMask).ToList();
        Assert.Equal(masks.Count, masks.Distinct().Count());

        foreach (var note in FingeringChart.Notes)
        {
            Assert.True(FingeringChart.TryDetect(note.ClosedMask, out var detected));
            Assert.Equal(note.Index, detected.Index);
            Assert.True(FingeringChart.TryGetByMidi(note.Midi, out var byMidi));
            Assert.Equal(note.Index, byMidi.Index);
        }

        // 非标准指法：少放一个中间孔
        var badMask = FingeringChart.AllClosedMask ^ (1UL << (int)Hole.LeftIndex);
        Assert.False(FingeringChart.TryDetect(badMask, out _));
    }

    [Fact]
    public void Frequencies_MatchEqualTemperament()
    {
        Assert.Equal(440.0, FingeringChart.MidiToFrequency(69), 5);
        Assert.Equal(523.251, FingeringChart.MidiToFrequency(72), 2);
        var c5 = FingeringChart.Get(2);
        Assert.Equal("C5", c5.PitchName);
        Assert.Equal(523.251, c5.Frequency, 2);
    }

    [Fact]
    public void ToggleHole_FlipsBit()
    {
        var mask = FingeringChart.AllClosedMask;
        var toggled = FingeringChart.Toggle(mask, Hole.LeftSub);
        Assert.False(FingeringChart.IsClosed(toggled, Hole.LeftSub));
        Assert.Equal(11, FingeringChart.ClosedCount(toggled));
        Assert.Equal(mask, FingeringChart.Toggle(toggled, Hole.LeftSub));
    }
}

public sealed class JianpuParserTests
{
    [Fact]
    public void Parse_BasicMelody_RespectsBarsBeatsAndOctaves()
    {
        var sheet = JianpuParser.Parse("1 1 5 5 | 6 6 5:2 | 6,:0.5 7,:0.5");
        Assert.Equal(3, sheet.Bars.Count);
        Assert.Equal(9, sheet.Notes.Count);
        Assert.Equal(4, sheet.Bars[0].Notes.Count);
        Assert.Equal(2.0, sheet.Notes[6].Beats, 5);
        Assert.Equal(2, sheet.Notes[0].NoteIndex);    // 中音1 = C5
        Assert.Equal(7, sheet.Notes[4].NoteIndex);    // 中音6 = A5
        Assert.Equal(0, sheet.Notes[7].NoteIndex);    // 低音6 = A4
        Assert.Equal(-1, sheet.Notes[7].Octave);
        Assert.Equal(0.5, sheet.Notes[7].Beats, 5);
        Assert.Equal(1, sheet.Notes[8].NoteIndex);    // 低音7 = B4
        Assert.Equal(9.0, sheet.TotalBeats, 5);
    }

    [Fact]
    public void Parse_ExtensionDash_AddsBeatToPreviousNote()
    {
        var sheet = JianpuParser.Parse("5 - 3");
        Assert.Equal(2, sheet.Notes.Count);
        Assert.Equal(2.0, sheet.Notes[0].Beats, 5);
        Assert.Equal(1.0, sheet.Notes[1].Beats, 5);
        Assert.Equal(3.0, sheet.TotalBeats, 5);
    }

    [Fact]
    public void Parse_Rest_IsKeptWithoutNoteIndex()
    {
        var sheet = JianpuParser.Parse("5 0:2 3");
        Assert.Equal(3, sheet.Notes.Count);
        Assert.True(sheet.Notes[1].IsRest);
        Assert.Null(sheet.Notes[1].NoteIndex);
        Assert.Equal("0", sheet.Notes[1].NumberText);
        Assert.Equal(4.0, sheet.TotalBeats, 5);
    }

    [Theory]
    [InlineData("3,")]     // E4 超出下限
    [InlineData("5,")]     // G4 接近但低于 12 孔陶笛下限（最低为 A4=低音6）
    [InlineData("5'")]     // G6 超出上限
    [InlineData("x")]      // 非法记号
    [InlineData("-")]      // 前面没有音符
    [InlineData("5:0")]    // 非法时值
    public void Parse_InvalidInput_ThrowsFormatException(string jianpu)
    {
        Assert.Throws<FormatException>(() => JianpuParser.Parse(jianpu));
    }

    [Fact]
    public void BuiltinLibrary_ContainsValidSongs_AllWithinRange()
    {
        var library = new BuiltinSongLibrary();
        Assert.True(library.Songs.Count >= 11);
        Assert.Contains(library.Songs, s => s.Id == "littleroot" && s.Title == "未白镇");
        Assert.Equal(library.Songs.Count, library.Songs.Select(s => s.Id).Distinct().Count());
        Assert.Equal(library.Songs.Count, library.Songs.Select(s => s.Title).Distinct().Count());

        foreach (var song in library.Songs)
        {
            Assert.True(song.PlayableCount > 0, song.Id);
            Assert.InRange(song.MinNoteIndex, 0, 12);
            Assert.InRange(song.MaxNoteIndex, 0, 12);
            Assert.True(song.TotalBeats > 0);
            Assert.NotNull(library.Find(song.Id));
            foreach (var note in song.Notes.Where(n => !n.IsRest))
            {
                Assert.NotNull(note.Note);
                Assert.True(FingeringChart.TryGetByIndex(note.NoteIndex!.Value, out _));
            }
        }
    }

    [Fact]
    public void LittlerootSong_MatchesProvidedSheet()
    {
        var song = new BuiltinSongLibrary().Find("littleroot")!;
        Assert.Equal(108, song.Bpm);
        Assert.Equal(41, song.Bars.Count);          // 引子 9 小节 + 反复段 16 小节 × 2 遍
        Assert.Equal(164.0, song.TotalBeats, 5);
        Assert.All(song.Bars, b => Assert.Equal(4.0, b.Notes.Sum(n => n.Beats), 5));

        // 第 1 小节：0 0 0 1 4 5（后四个音为八分音符）
        var bar1 = song.Bars[0].Notes;
        Assert.Equal(6, bar1.Count);
        Assert.True(bar1[0].IsRest);
        Assert.Equal(2, bar1[3].NoteIndex);         // 中音 1
        Assert.Equal(5, bar1[4].NoteIndex);         // 中音 4
        Assert.Equal(6, bar1[5].NoteIndex);         // 中音 5

        // 第 2 小节：6. 5 6 5 6 #6（升 6 用相邻的 7 近似）
        var bar2 = song.Bars[1].Notes;
        Assert.Equal(new[] { 6, 5, 6, 5, 6, 7 }, bar2.Select(n => n.Degree));
        Assert.Equal(1.5, bar2[0].Beats, 5);
        Assert.Equal(8, bar2[^1].NoteIndex);        // 中音 7

        // 第 3 小节：1'. 2' 6 0 6 #1'（升 1 用高音 1 近似）
        var bar3 = song.Bars[2].Notes;
        Assert.Equal(1.5, bar3[0].Beats, 5);
        Assert.Equal(9, bar3[0].NoteIndex);         // 高音 1
        Assert.Equal(9, bar3[^1].NoteIndex);

        // 连音线合并：5 - 5 → 2.5 拍
        Assert.Equal(2.5, song.Bars[19].Notes[0].Beats, 5);
        Assert.Equal(2.5, song.Bars[23].Notes[0].Beats, 5);

        // 结尾 G 调指法段换算回 C 调：7 7 1' 2' 5 4'
        var last = song.Bars[^1].Notes;
        Assert.Equal(new[] { 7, 7, 1, 2, 5, 4 }, last.Select(n => n.Degree));
        Assert.Equal(new[] { 8, 8, 9, 10, 6, 12 }, last.Select(n => n.NoteIndex!.Value));
        Assert.Equal(4, song.Bars.Count(b => b.Notes.Any(n => n.NoteIndex == 12))); // 反复两遍各到两次高音 4
    }

    [Fact]
    public void SongScorer_ComputesAccuracyAndScore()
    {
        Assert.Equal(90, SongScorer.Accuracy(9, 1));
        Assert.Equal(0, SongScorer.Accuracy(0, 0));
        Assert.Equal(0, SongScorer.Accuracy(0, 4));
        Assert.Equal(100, SongScorer.Accuracy(5, 0));
        Assert.Equal(900, SongScorer.Score(90));
        Assert.Equal(1000, SongScorer.Score(100));
        Assert.Equal(0, SongScorer.Score(-5));
    }
}

public sealed class SynthTests
{
    [Fact]
    public void NoteOn_ProducesBoundedNonSilentOutput_AndNoteOffFadesToSilence()
    {
        var synth = new OcarinaSynth();
        synth.SetVolume(0.8);
        synth.NoteOn(0, 69);

        var buffer = new float[512];
        var energy = 0.0;
        for (var i = 0; i < 12; i++)
        {
            synth.Render(buffer);
            foreach (var s in buffer)
            {
                Assert.InRange(s, -1f, 1f);
                energy += s * s;
            }
        }
        Assert.True(energy > 0.05, "应当能合成出可听的信号");

        synth.NoteOff(0);
        for (var i = 0; i < 30; i++)
        {
            synth.Render(buffer);
            foreach (var s in buffer) Assert.InRange(s, -1f, 1f);
        }
        Assert.False(synth.HasActiveVoices);
        synth.Render(buffer);
        Assert.All(buffer, s => Assert.Equal(0f, s));
    }

    [Fact]
    public void AllNotesOff_ReleasesAllVoices()
    {
        var synth = new OcarinaSynth();
        synth.NoteOn(0, 72);
        synth.NoteOn(1, 76);
        Assert.True(synth.HasActiveVoices);
        synth.AllNotesOff();
        var buffer = new float[512];
        for (var i = 0; i < 40; i++) synth.Render(buffer);
        Assert.False(synth.HasActiveVoices);
    }

    [Fact]
    public void ZeroVolume_IsSilent()
    {
        var synth = new OcarinaSynth();
        synth.SetVolume(0);
        synth.NoteOn(0, 72);
        var buffer = new float[512];
        synth.Render(buffer);
        Assert.All(buffer, s => Assert.Equal(0f, s));
    }

    [Fact]
    public void Click_IsAudibleThenStops()
    {
        var synth = new OcarinaSynth();
        synth.SetVolume(0.8);
        synth.PlayClick(true);
        Assert.True(synth.HasActiveVoices);
        var buffer = new float[512];
        synth.Render(buffer);
        Assert.Contains(buffer, s => Math.Abs(s) > 0.001f);
        for (var i = 0; i < 30; i++) synth.Render(buffer);
        Assert.False(synth.HasActiveVoices);
    }

    private static double Rms(float[] buffer)
    {
        var sum = 0.0;
        foreach (var s in buffer) sum += s * s;
        return Math.Sqrt(sum / buffer.Length);
    }

    [Theory]
    [InlineData(SoundTimbre.Ocarina)]
    [InlineData(SoundTimbre.Ethereal)]
    [InlineData(SoundTimbre.Bright)]
    public void Synth_IsInTune_Within5Cents_ForAllOcarinaNotes(SoundTimbre timbre)
    {
        foreach (var note in FingeringChart.Notes)
        {
            var synth = new OcarinaSynth();
            synth.SetTimbre(timbre);
            synth.SetVolume(0.8);
            synth.NoteOn(0, note.Midi);

            var buffer = new float[512];
            var samples = new List<float>();
            var target = OcarinaSynth.SampleRate / 2 + 4096;
            while (samples.Count < target)
            {
                synth.Render(buffer);
                samples.AddRange(buffer);
            }

            // 取 0.25s 之后的稳态片段测音准（跳过起音瞬间），用与麦克风识别相同的 YIN 算法验证
            var start = OcarinaSynth.SampleRate / 4;
            var window = samples.Skip(start).Take(4096).ToArray();
            var result = PitchDetector.Analyze(window, OcarinaSynth.SampleRate);
            Assert.True(result.HasPitch, note.DisplayName);
            Assert.True(result.Confidence > 0.9, note.DisplayName);
            var cents = 1200.0 * Math.Log2(result.Frequency / note.Frequency);
            Assert.InRange(cents, -5.0, 5.0);
        }
    }

    [Fact]
    public void RetriggerSameNote_RearticulatesWithShortDip()
    {
        var synth = new OcarinaSynth();
        synth.SetVolume(0.8);
        synth.NoteOn(0, 72);
        var buffer = new float[512];
        for (var i = 0; i < 12; i++) synth.Render(buffer);
        var steady = Rms(buffer);

        // 模拟示范演奏中的相邻同音：先收音再立刻重吹
        synth.NoteOff(0);
        synth.NoteOn(0, 72);
        var rmsAfter = new List<double>();
        for (var i = 0; i < 6; i++)
        {
            synth.Render(buffer);
            rmsAfter.Add(Rms(buffer));
        }
        Assert.True(rmsAfter.Min() < steady * 0.6, $"同音反复应重新起音形成短衰减谷：min={rmsAfter.Min():0.000}, steady={steady:0.000}");

        for (var i = 0; i < 8; i++) synth.Render(buffer);
        Assert.True(Rms(buffer) > steady * 0.75, "重新起音后应恢复到正常响度");
    }
}

public sealed class PracticeServiceTests : IDisposable
{
    private sealed class FakeClock : IClock
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 27, 10, 0, 0, TimeSpan.FromHours(8));
        public DateOnly Today => DateOnly.FromDateTime(Now.DateTime);
    }

    private sealed class NullLogger : IAppLogger
    {
        public void Info(string message) { }
        public void Warn(string message) { }
        public void Error(string message, Exception? exception = null) { }
    }

    private readonly string _dbPath;
    private readonly SqliteDb _db;
    private readonly SqlitePracticeRepository _repo;
    private readonly FakeClock _clock = new();
    private readonly PracticeService _service;
    private readonly BuiltinSongLibrary _songs = new();

    public PracticeServiceTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"taoyun-test-{Guid.NewGuid():N}.db");
        _db = new SqliteDb(_dbPath);
        new DatabaseInitializer(_db).InitializeAsync().GetAwaiter().GetResult();
        _repo = new SqlitePracticeRepository(_db);
        _service = new PracticeService(_repo, _clock, new NullLogger());
    }

    public void Dispose()
    {
        _db.Dispose();
        try
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(_dbPath)) File.Delete(_dbPath);
            if (File.Exists(_dbPath + "-wal")) File.Delete(_dbPath + "-wal");
            if (File.Exists(_dbPath + "-shm")) File.Delete(_dbPath + "-shm");
        }
        catch { /* 清理失败忽略 */ }
    }

    [Fact]
    public async Task PlayActivity_AccumulatesPerDay()
    {
        await _service.RecordPlayActivityAsync(30, 12);
        await _service.RecordPlayActivityAsync(45, 8);
        var today = await _service.GetTodayAsync();
        Assert.NotNull(today);
        Assert.Equal(75, today!.PracticeSeconds);
        Assert.Equal(20, today.NotesPlayed);
        Assert.Equal(1, today.PracticeMinutes);
    }

    [Fact]
    public async Task FingeringAttempt_UnlocksFirstNoteOnce_AndTracksStats()
    {
        var first = await _service.RecordFingeringAttemptAsync(4, true, 4);
        Assert.Contains(first, a => a.Definition.Id == "first_note");

        var second = await _service.RecordFingeringAttemptAsync(4, true, 3);
        Assert.DoesNotContain(second, a => a.Definition.Id == "first_note");

        var stats = await _service.GetOverallStatsAsync();
        Assert.Equal(2, stats.TotalAttempts);
        Assert.Equal(2, stats.TotalCorrect);
        Assert.Equal(100, stats.FingeringAccuracy);
        Assert.Equal(7, stats.TotalSeconds);
        Assert.Equal(1, stats.StreakDays);
    }

    [Fact]
    public async Task SongAttempt_StoresBestProgress_AndUnlocksAchievements()
    {
        var song = _songs.Songs[0];
        var notes = new Dictionary<int, (int Attempts, int Correct)> { [4] = (2, 2) };

        var result = await _service.RecordSongAttemptAsync(song, correct: song.PlayableCount, wrong: 0, elapsedSeconds: 42, notes);
        Assert.Equal(100, result.NewAccuracy);
        Assert.Equal(1000, result.Progress.BestScore);
        Assert.True(result.Progress.Completed);
        Assert.True(result.IsNewBestAccuracy);
        Assert.Contains(result.NewAchievements, a => a.Definition.Id == "first_song");
        Assert.Contains(result.NewAchievements, a => a.Definition.Id == "perfect_song");

        // 第二次成绩更差：保留最好成绩
        var worse = await _service.RecordSongAttemptAsync(song, correct: 5, wrong: 5, elapsedSeconds: 20, new Dictionary<int, (int, int)>());
        Assert.Equal(50, worse.NewAccuracy);
        Assert.False(worse.IsNewBestAccuracy);
        Assert.Equal(100, worse.Progress.BestAccuracy);
        Assert.Equal(2, worse.Progress.Plays);

        var all = await _service.GetOverallStatsAsync();
        Assert.Equal(1, all.SongsCompleted);
        Assert.Equal(2, all.TotalSongPlays);
        var stat = all.NoteStats.Single(n => n.NoteIndex == 4);
        Assert.Equal(2, stat.Attempts);
        Assert.Equal(2, stat.Correct);
    }

    [Fact]
    public async Task Streak_CountsConsecutiveActiveDays()
    {
        var today = _clock.Today;
        // 今天、昨天、前天都有练习
        await _repo.AddDailyActivityAsync(today.AddDays(-2), 60, 1, 0);
        await _repo.AddDailyActivityAsync(today.AddDays(-1), 60, 1, 0);
        await _repo.AddDailyActivityAsync(today, 60, 1, 0);
        Assert.Equal(3, await _service.GetStreakAsync());

        // 昨天、前天有练习但今天还没有：应从昨天起算 2 天
        var stats = new[]
        {
            new DailyStat(today.AddDays(-2), 60, 1, 0),
            new DailyStat(today.AddDays(-1), 60, 1, 0),
        };
        Assert.Equal(2, PracticeService.ComputeStreak(stats, today));
        Assert.Equal(0, PracticeService.ComputeStreak(Array.Empty<DailyStat>(), today));
    }

    [Fact]
    public async Task Minutes60_UnlocksAfterHourOfPractice()
    {
        await _service.RecordPlayActivityAsync(3600, 10);
        var unlocked = await _service.CheckAchievementsAsync();
        Assert.Contains(unlocked, a => a.Definition.Id == "minutes_60");
        Assert.Contains(unlocked, a => a.Definition.Id == "first_note");
    }

    [Fact]
    public async Task ConcurrentActivityWrites_AreAllPersisted()
    {
        var tasks = Enumerable.Range(0, 60).Select(_ => _service.RecordPlayActivityAsync(10, 1)).ToArray();
        await Task.WhenAll(tasks);
        var today = await _service.GetTodayAsync();
        Assert.NotNull(today);
        Assert.Equal(600, today!.PracticeSeconds);
        Assert.Equal(60, today.NotesPlayed);
    }

    [Fact]
    public async Task ResetAll_ClearsLearningData_ButKeepsSettings()
    {
        var store = new SqliteSettingsStore(_db);
        await store.SetAsync("volume", "55");
        await _service.RecordFingeringAttemptAsync(0, true, 5);
        await _service.RecordSongAttemptAsync(_songs.Songs[0], 1, 0, 10, new Dictionary<int, (int, int)>());

        await _service.ResetAsync();

        var stats = await _service.GetOverallStatsAsync();
        Assert.Equal(0, stats.TotalSeconds);
        Assert.Equal(0, stats.TotalNotes);
        Assert.Equal(0, stats.SongsCompleted);
        Assert.Empty(stats.Achievements);
        Assert.Equal("55", await store.GetAsync("volume"));
    }

    [Fact]
    public async Task SettingsService_RoundTripsAndNormalizes()
    {
        var store = new SqliteSettingsStore(_db);
        var settings = new SettingsService(store);

        var defaults = await settings.LoadAsync();
        Assert.Equal(80, defaults.Volume);
        Assert.Equal(SoundTimbre.Ocarina, defaults.Timbre);
        Assert.Equal("Light", defaults.Theme);

        await settings.SaveAsync(new AppSettings(Volume: 120, Timbre: SoundTimbre.Bright, DailyGoalMinutes: 15, Theme: "Dark"));
        var loaded = await settings.LoadAsync();
        Assert.Equal(100, loaded.Volume);
        Assert.Equal(SoundTimbre.Bright, loaded.Timbre);
        Assert.Equal(15, loaded.DailyGoalMinutes);
        Assert.Equal("Dark", loaded.Theme);
    }
}

public class PitchDetectorTests
{
    private static float[] OcarinaLikeTone(double freq, int sampleRate = 22050, int count = 2048, double amp = 0.35)
    {
        var data = new float[count];
        for (var i = 0; i < count; i++)
        {
            data[i] = (float)(amp * Math.Sin(2 * Math.PI * freq * i / sampleRate)
                              + amp * 0.35 * Math.Sin(4 * Math.PI * freq * i / sampleRate)
                              + amp * 0.18 * Math.Sin(6 * Math.PI * freq * i / sampleRate));
        }
        return data;
    }

    [Theory]
    [InlineData(440.0)]     // 低音6 A4
    [InlineData(523.25)]    // 中音1 C5
    [InlineData(659.25)]    // 中音4 E5
    [InlineData(1396.91)]   // 高音4 F6
    public void Analyze_DetectsOcarinaNotes(double freq)
    {
        var result = PitchDetector.Analyze(OcarinaLikeTone(freq), 22050);
        Assert.True(result.HasPitch);
        Assert.InRange(result.Frequency, freq * 0.98, freq * 1.02);
        Assert.True(result.Confidence > 0.7);
    }

    [Fact]
    public void Analyze_SilenceHasNoPitch()
    {
        var result = PitchDetector.Analyze(new float[2048], 22050);
        Assert.False(result.HasPitch);
    }

    [Fact]
    public void Analyze_WhiteNoiseHasNoPitch()
    {
        var rnd = new Random(42);
        var data = new float[2048];
        for (var i = 0; i < data.Length; i++) data[i] = (float)(rnd.NextDouble() * 0.6 - 0.3);
        var result = PitchDetector.Analyze(data, 22050);
        Assert.False(result.HasPitch);
    }
}

public class OcarinaPitchTrackerTests
{
    private static float[] Tone(double freq)
    {
        var data = new float[2048];
        for (var i = 0; i < data.Length; i++)
            data[i] = (float)(0.35 * Math.Sin(2 * Math.PI * freq * i / 22050.0)
                              + 0.12 * Math.Sin(4 * Math.PI * freq * i / 22050.0));
        return data;
    }

    [Fact]
    public void Tracker_FiresNoteOnOnce_ThenOff_ThenAllowsRetrigger()
    {
        var tracker = new OcarinaPitchTracker();
        var ons = new List<int>();
        var offs = 0;
        tracker.NoteOn += ons.Add;
        tracker.NoteOff += () => offs++;

        var c5 = Tone(523.25);
        var silence = new float[2048];

        tracker.PushFrame(c5, 22050);
        Assert.Empty(ons);
        tracker.PushFrame(c5, 22050);
        Assert.Equal(new[] { 2 }, ons);                 // 中音1（C5）
        Assert.Equal(2, tracker.ActiveNote);

        tracker.PushFrame(c5, 22050);
        Assert.Single(ons);                             // 持续吹奏不重复触发

        tracker.PushFrame(silence, 22050);
        Assert.Equal(1, offs);                         // 音量突然回落到静音，立即判定这个音结束
        Assert.Equal(-1, tracker.ActiveNote);

        tracker.PushFrame(c5, 22050);
        tracker.PushFrame(c5, 22050);
        Assert.Equal(2, ons.Count);                     // 停顿后再吹同一个音可再次触发
    }

    [Fact]
    public void Tracker_RetriggersSameNote_AfterVolumeDip()
    {
        // 模拟同音重复（如 1 1 5 5）：不经过完全静音，而是吐音时音量瞬间回落
        var tracker = new OcarinaPitchTracker();
        var ons = new List<int>();
        var offs = 0;
        tracker.NoteOn += ons.Add;
        tracker.NoteOff += () => offs++;
        var c5 = Tone(523.25);

        tracker.PushFrame(c5, 22050, 0.25);
        tracker.PushFrame(c5, 22050, 0.25);
        Assert.Equal(new[] { 2 }, ons);

        tracker.PushFrame(c5, 22050, 0.02);            // 吐音瞬间音量骤降
        tracker.PushFrame(c5, 22050, 0.25);
        tracker.PushFrame(c5, 22050, 0.25);
        Assert.Equal(1, offs);
        Assert.Equal(new[] { 2, 2 }, ons);             // 同一个音再次触发
    }

    [Fact]
    public void Tracker_LegatoToAnotherNote_FiresNewNote()
    {
        var tracker = new OcarinaPitchTracker();
        var ons = new List<int>();
        tracker.NoteOn += ons.Add;

        var a4 = Tone(440.0);
        var g5 = Tone(783.99);
        tracker.PushFrame(a4, 22050);
        tracker.PushFrame(a4, 22050);
        tracker.PushFrame(g5, 22050);
        tracker.PushFrame(g5, 22050);
        tracker.PushFrame(g5, 22050);                   // 3 帧中值滤波后新音稳定

        Assert.Equal(new[] { 0, 6 }, ons);               // 低音6（A4）→ 中音5（G5）
    }

    [Theory]
    [InlineData(440.0, 0)]
    [InlineData(523.25, 2)]
    [InlineData(783.99, 6)]
    [InlineData(1396.91, 12)]
    public void MapToOcarinaIndex_MapsNaturalNotes(double freq, int expectedIndex)
    {
        Assert.Equal(expectedIndex, OcarinaPitchTracker.MapToOcarinaIndex(freq));
    }

    [Fact]
    public void MapToOcarinaIndex_RejectsOutOfRangeNote()
    {
        // G4（392Hz）比 12 孔 AC 陶笛最低音 A4（440Hz）还低约 200 音分，不在音域内
        Assert.Equal(-1, OcarinaPitchTracker.MapToOcarinaIndex(392.0));
    }

    [Fact]
    public void Tracker_WhiteNoiseDoesNotTriggerNoteOn()
    {
        var tracker = new OcarinaPitchTracker();
        var ons = new List<int>();
        tracker.NoteOn += ons.Add;
        var rnd = new Random(7);
        for (var f = 0; f < 30; f++)
        {
            var data = new float[2048];
            for (var i = 0; i < data.Length; i++) data[i] = (float)(rnd.NextDouble() * 0.6 - 0.3);
            tracker.PushFrame(data, 22050);
        }
        Assert.Empty(ons);
    }

    [Fact]
    public void Tracker_DetectsNoisyOcarinaTone()
    {
        var tracker = new OcarinaPitchTracker();
        var ons = new List<int>();
        tracker.NoteOn += ons.Add;
        var rnd = new Random(3);
        for (var f = 0; f < 6; f++)
        {
            var data = Tone(523.25);
            for (var i = 0; i < data.Length; i++) data[i] += (float)(rnd.NextDouble() * 0.08 - 0.04);
            tracker.PushFrame(data, 22050);
        }
        Assert.Equal(new[] { 2 }, ons);
    }
}

public sealed class PlaybackServiceTests
{
    private sealed class FakeAudioEngine : IOcarinaAudioEngine
    {
        public bool IsAvailable => true;
        public List<(int Voice, int Midi)> NoteOns { get; } = new();
        public List<int> NoteOffs { get; } = new();
        public void SetVolume(double volume) { }
        public void SetTimbre(SoundTimbre timbre) { }
        public void NoteOn(int voiceId, int midiNote, double velocity = 1.0) => NoteOns.Add((voiceId, midiNote));
        public void NoteOff(int voiceId) => NoteOffs.Add(voiceId);
        public void AllNotesOff() { }
        public void PlayClick(bool accent) { }
        public void Dispose() { }
    }

    [Fact]
    public async Task PlayNoteAsync_NewPreviewPreemptsOld_OldCancelDoesNotCutNew()
    {
        var engine = new FakeAudioEngine();
        using var playback = new PlaybackService(engine);

        using var firstCts = new CancellationTokenSource();
        var first = playback.PlayNoteAsync(2, 5000, firstCts.Token);
        firstCts.Cancel();

        using var secondCts = new CancellationTokenSource();
        var second = playback.PlayNoteAsync(3, 5000, secondCts.Token);
        await first;

        Assert.Equal(2, engine.NoteOns.Count(n => n.Voice == PlaybackService.PreviewVoice));
        Assert.Empty(engine.NoteOffs); // 旧试听的取消回调不能把新试听掐断

        secondCts.Cancel();
        await second;
        Assert.Single(engine.NoteOffs);
        Assert.Equal(PlaybackService.PreviewVoice, engine.NoteOffs[0]);
    }

    [Fact]
    public async Task PlayNoteAsync_UsesPreviewVoice_AndDoesNotTouchKeyboardVoice()
    {
        var engine = new FakeAudioEngine();
        using var playback = new PlaybackService(engine);
        playback.NoteOn(5, 5); // 模拟用户正按住的琴键声部

        await playback.PlayNoteAsync(5, 10);

        Assert.Contains((PlaybackService.PreviewVoice, FingeringChart.Get(5).Midi), engine.NoteOns);
        Assert.Equal(new[] { PlaybackService.PreviewVoice }, engine.NoteOffs);
    }

    [Fact]
    public void Synth_HasEnoughVoices_ForAllReplayNotes()
    {
        Assert.True(OcarinaSynth.MaxVoices >= PlaybackService.ReplayVoiceBase + FingeringChart.NoteCount);
    }

    [Fact]
    public void Synth_HighReplayVoiceIndex_ProducesSound()
    {
        var synth = new OcarinaSynth();
        synth.SetVolume(0.8);
        synth.NoteOn(PlaybackService.ReplayVoiceBase + 12, FingeringChart.Get(12).Midi);
        Assert.True(synth.HasActiveVoices);
        var buffer = new float[512];
        synth.Render(buffer);
        Assert.Contains(buffer, s => Math.Abs(s) > 0.001f);
    }
}
