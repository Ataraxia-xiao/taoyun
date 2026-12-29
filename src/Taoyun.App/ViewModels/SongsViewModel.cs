using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Taoyun.App.Infrastructure;
using Taoyun.Application;
using Taoyun.Domain;
using Taoyun.Infrastructure.Sound;

namespace Taoyun.App.ViewModels;

public sealed partial class SongListItemVm : ObservableObject
{
    public Song Song { get; init; } = null!;
    public string Title => Song.Title;
    public string Subtitle => Song.Subtitle;
    public string DifficultyLabel => Song.DifficultyLabel;
    public string RangeLabel => Song.RangeLabel;
    public string MetaText => $"{Song.PlayableCount} 个音 · {Song.Bpm} BPM";

    [ObservableProperty] private bool isSelected;
    [ObservableProperty] private bool completed;
    [ObservableProperty] private string bestText = "未练习";
    [ObservableProperty] private bool hasProgress;
}

public sealed partial class SheetNoteVm : ObservableObject
{
    public SongNote Note { get; init; } = null!;
    public string NumberText => Note.NumberText;
    public bool HasLowDot => Note.HasLowDot;
    public bool HasHighDot => Note.HasHighDot;
    public bool IsShort => Note.IsShort;
    public int DashCount => Note.DashCount;
    public bool HasDash => Note.DashCount > 0;
    public string DashText => Note.DashCount > 0 ? string.Join(" ", Enumerable.Repeat("—", Note.DashCount)) : "";
    public bool IsRest => Note.IsRest;

    [ObservableProperty] private bool isCurrent;
    [ObservableProperty] private bool isDone;
    [ObservableProperty] private bool isDemo;
}

public sealed class SongBarVm
{
    public int Index { get; init; }
    public IReadOnlyList<SheetNoteVm> Notes { get; init; } = Array.Empty<SheetNoteVm>();
}

public sealed partial class SongsViewModel : ObservableObject, IPageViewModel, IKeyboardPlayable
{
    private readonly PracticeService _practice;
    private readonly PlaybackService _playback;
    private readonly MicrophoneService _mic;
    private readonly ISongLibrary _library;
    private readonly AppEvents _events;
    private readonly IAppLogger _log;

    [ObservableProperty] private SongListItemVm? selectedSong;
    [ObservableProperty] private string title = "";
    [ObservableProperty] private string subtitle = "";
    [ObservableProperty] private string tip = "";
    [ObservableProperty] private string metaText = "";
    [ObservableProperty] private int bpm = 100;
    [ObservableProperty] private string bpmText = "100 BPM";
    [ObservableProperty] private bool isMetronomeOn;
    [ObservableProperty] private bool isDemoPlaying;
    [ObservableProperty] private string demoButtonText = "▶ 示范演奏";
    [ObservableProperty] private bool isFollowing;
    [ObservableProperty] private string followButtonText = "🎯 开始跟吹";
    [ObservableProperty] private string targetJianpu = "—";
    [ObservableProperty] private bool targetHasHighDot;
    [ObservableProperty] private bool targetHasLowDot;
    [ObservableProperty] private string targetNoteName = "";
    [ObservableProperty] private string targetKeyHint = "";
    [ObservableProperty] private ulong targetClosedMask;
    [ObservableProperty] private ulong boardClosedMask;
    [ObservableProperty] private string boardCardTitle = "下一个音（高亮 = 要按住的孔）";
    [ObservableProperty] private string targetProgressText = "0 / 0";
    [ObservableProperty] private string accuracyText = "准确率 —";
    [ObservableProperty] private string feedbackText = "";
    [ObservableProperty] private bool isCompleted;
    [ObservableProperty] private string completionTitle = "";
    [ObservableProperty] private string completionDetail = "";
    [ObservableProperty] private string unlockedText = "";
    [ObservableProperty] private string audioNotice = "";
    [ObservableProperty] private bool isMicOn;
    [ObservableProperty] private string micButtonText = "🎤 麦克风跟吹：关";
    [ObservableProperty] private string liveHeardText = "";
    [ObservableProperty] private string micSilenceWarning = "";
    [ObservableProperty] private bool isPerformanceMode;
    [ObservableProperty] private bool isSongDetailOpen;
    [ObservableProperty] private bool isLooseMode;
    [ObservableProperty] private string defaultBpmText = "";
    [ObservableProperty] private double progressPercent;
    [ObservableProperty] private int selectedMicDeviceIndex;
    /// <summary>当前正在吹/示范的曲谱音符（用于演奏模式音符轨道自动滚动到可见位置）。</summary>
    [ObservableProperty] private SheetNoteVm? activeSheetNote;

    public ObservableCollection<SongListItemVm> Songs { get; } = new();
    public int SongCount => Songs.Count;
    public ObservableCollection<SongBarVm> Bars { get; } = new();
    public ObservableCollection<NotePadVm> PadNotes { get; } = NoteKeyboard.BuildPads(Enumerable.Range(0, FingeringChart.NoteCount));
    public ObservableCollection<SheetNoteVm> StageNotes { get; } = new();
    public ObservableCollection<string> MicDeviceNames { get; } = new();

    private readonly List<SheetNoteVm> _flatNotes = new();
    private readonly Dictionary<int, SheetNoteVm> _flatByIndex = new();
    private readonly List<SheetNoteVm> _playable = new();
    private readonly Dictionary<int, (int Attempts, int Correct)> _runNoteStats = new();
    private readonly HashSet<int> _activeNotes = new();
    private readonly Stopwatch _followWatch = new();

    private int _targetPos;
    private int _correct;
    private int _wrong;
    private long _micZeroSinceTicks;
    private long _lastLiveUiTicks;
    private bool _userTurnedMicOff;
    private string? _lastFollowMicError;
    private readonly List<int> _micDeviceIds = new();
    private CancellationTokenSource? _demoCts;
    private CancellationTokenSource? _metroCts;
    private Task? _pendingPartialRecord;
    private Task? _pendingCompleteRecord;

    public SongsViewModel(
        PracticeService practice,
        PlaybackService playback,
        MicrophoneService mic,
        ISongLibrary library,
        AppEvents events,
        IAppLogger log)
    {
        _practice = practice;
        _playback = playback;
        _mic = mic;
        _library = library;
        _events = events;
        _log = log;

        _mic.NoteOn += OnMicNoteOn;
        _mic.LevelChanged += OnMicLevel;
        _mic.Analyzed += OnMicAnalyzed;
        _mic.SoundOnset += OnSoundOnset;

        MicDeviceNames.Add("系统默认麦克风");
        _micDeviceIds.Add(-1);
        try
        {
            foreach (var device in MicrophoneService.ListInputDevices())
            {
                MicDeviceNames.Add(device.Name);
                _micDeviceIds.Add(device.DeviceId);
            }
        }
        catch { /* 枚举失败时仍可用系统默认麦克风 */ }

        foreach (var song in library.Songs)
            Songs.Add(new SongListItemVm { Song = song });
    }

    public async Task InitializeAsync(object? arg)
    {
        AudioNotice = _playback.IsAudioAvailable ? "" : "未检测到可用的音频输出设备，当前为静音模式。";
        await RefreshProgressAsync();

        // 从首页推荐等带曲目 id 进入时，直接打开该曲目的练习页
        var requested = arg as string;
        if (!string.IsNullOrEmpty(requested))
        {
            var target = Songs.FirstOrDefault(s => s.Song.Id == requested) ?? Songs.FirstOrDefault();
            if (target is not null)
            {
                SelectSong(target);
                IsSongDetailOpen = true;
                return;
            }
        }

        // 从导航进入曲目页时展示一级的曲谱馆列表；先把默认曲目的曲谱准备好
        if (SelectedSong is null && Songs.FirstOrDefault() is { } first)
            SelectSong(first);
        IsSongDetailOpen = false;
    }

    public async Task OnNavigatedFromAsync()
    {
        if (IsPerformanceMode) SetPerformanceMode(false);
        StopEverything();
        await AwaitPendingRecordsAsync();
    }

    private async Task AwaitPendingRecordsAsync()
    {
        var partial = _pendingPartialRecord;
        var complete = _pendingCompleteRecord;
        _pendingPartialRecord = null;
        _pendingCompleteRecord = null;
        var tasks = new List<Task>();
        if (partial is not null) tasks.Add(partial);
        if (complete is not null) tasks.Add(complete);
        if (tasks.Count == 0) return;
        try { await Task.WhenAll(tasks); }
        catch { /* 记录方法内部已捕获并写入日志 */ }
    }

    public void Deactivate()
    {
        // 窗口失焦时只松开还按着的键盘音符，避免长音一直响；
        // 不打断跟吹/示范/演奏模式，切回窗口还能接着练（离开页面时由 StopEverything 完整清理）
        ReleaseActiveNotes();
    }

    private void StopEverything()
    {
        if (IsFollowing) StopFollow();
        StopDemo();
        _demoCts?.Cancel();
        StopMetronome();
        ReleaseActiveNotes();
        StopMic();
        _playback.NoteOffVoice(PlaybackService.DemoVoice);
        _followWatch.Stop();
    }

    private async Task RefreshProgressAsync()
    {
        try
        {
            var progress = await _practice.GetSongProgressAsync();
            var map = progress.ToDictionary(p => p.SongId);
            foreach (var item in Songs)
            {
                if (map.TryGetValue(item.Song.Id, out var p) && p.Plays > 0)
                {
                    item.HasProgress = true;
                    item.Completed = p.Completed;
                    item.BestText = $"最佳 {p.BestAccuracy}%";
                }
                else
                {
                    item.HasProgress = false;
                    item.Completed = false;
                    item.BestText = "未练习";
                }
            }
        }
        catch (Exception ex)
        {
            _log.Error("刷新曲目进度失败", ex);
        }
    }

    // ---------------- 曲目选择与曲谱 ----------------

    [RelayCommand]
    private void SelectSongItem(object? parameter)
    {
        if (parameter is not SongListItemVm item) return;
        SelectSong(item);
        IsSongDetailOpen = true;
    }

    /// <summary>从曲目练习页返回一级的曲谱馆列表。</summary>
    [RelayCommand]
    private void BackToLibrary()
    {
        StopEverything();
        IsSongDetailOpen = false;
        _ = RefreshProgressAsync();
    }

    public void SelectSong(SongListItemVm item)
    {
        if (IsFollowing) StopFollow();
        StopDemo();
        _demoCts?.Cancel();
        StopMetronome();
        ReleaseActiveNotes();

        foreach (var s in Songs) s.IsSelected = s == item;
        SelectedSong = item;
        var song = item.Song;

        Bpm = song.Bpm;
        DefaultBpmText = $"曲目默认 {song.Bpm} BPM";
        Title = song.Title;
        Subtitle = song.Subtitle;
        Tip = song.Tip;
        MetaText = $"{song.Subtitle} · {song.DifficultyLabel} · 音域 {song.RangeLabel} · {song.PlayableCount} 个音";

        IsCompleted = false;
        CompletionTitle = "";
        CompletionDetail = "";
        UnlockedText = "";
        IsFollowing = false;
        FollowButtonText = "🎯 开始跟吹";
        BoardCardTitle = "下一个音（高亮 = 要按住的孔）";
        LiveHeardText = "";
        FeedbackText = "先听「示范演奏」看孔位动画找感觉，或者直接点「开始跟吹」用真实陶笛跟着吹";

        BuildSheet(song);
        _targetPos = 0;
        _correct = 0;
        _wrong = 0;
        _runNoteStats.Clear();
        UpdateAccuracy();
        UpdateTarget();
    }

    private void BuildSheet(Song song)
    {
        Bars.Clear();
        _flatNotes.Clear();
        _flatByIndex.Clear();
        _playable.Clear();

        foreach (var bar in song.Bars)
        {
            var notes = new List<SheetNoteVm>(bar.Notes.Count);
            foreach (var note in bar.Notes)
            {
                var vm = new SheetNoteVm { Note = note };
                notes.Add(vm);
                _flatNotes.Add(vm);
                _flatByIndex[note.Index] = vm;
                if (!note.IsRest) _playable.Add(vm);
            }
            Bars.Add(new SongBarVm { Index = bar.Index, Notes = notes });
        }
        StageNotes.Clear();
        foreach (var vm in _playable) StageNotes.Add(vm);
    }

    private void ClearSheetStates()
    {
        foreach (var n in _flatNotes)
        {
            n.IsCurrent = false;
            n.IsDone = false;
            n.IsDemo = false;
        }
    }

    private void UpdateTarget()
    {
        foreach (var n in _playable) n.IsCurrent = false;
        if (_targetPos < 0 || _targetPos >= _playable.Count)
        {
            ActiveSheetNote = null;
            TargetJianpu = "—";
            TargetHasHighDot = false;
            TargetHasLowDot = false;
            TargetNoteName = "";
            TargetKeyHint = "";
            TargetClosedMask = 0;
            BoardClosedMask = 0;
            return;
        }

        var target = _playable[_targetPos];
        target.IsCurrent = true;
        ActiveSheetNote = target;
        var note = target.Note.Note!;
        TargetJianpu = target.Note.Degree.ToString();
        TargetHasHighDot = target.Note.HasHighDot;
        TargetHasLowDot = target.Note.HasLowDot;
        TargetNoteName = $"{note.DisplayName} · {note.PitchName} · {note.Solfege}";
        TargetKeyHint = $"金色高亮的孔用手指盖严；也可以按 {NoteKeyboard.Label(note.Index)} 键";
        TargetClosedMask = note.ClosedMask;
        BoardClosedMask = note.ClosedMask;
        TargetProgressText = $"{_targetPos} / {_playable.Count}";
        ProgressPercent = _playable.Count == 0 ? 0 : _targetPos * 100.0 / _playable.Count;
    }

    private void UpdateAccuracy()
    {
        var total = _correct + _wrong;
        AccuracyText = total == 0 ? "准确率 —" : $"准确率 {SongScorer.Accuracy(_correct, _wrong)}%（对 {_correct} · 错 {_wrong}）";
    }

    partial void OnBpmChanged(int value) => BpmText = $"{value} BPM";

    [RelayCommand]
    private void ResetBpm()
    {
        if (SelectedSong is not null) Bpm = SelectedSong.Song.Bpm;
    }

    private int SelectedMicDeviceId => SelectedMicDeviceIndex >= 0 && SelectedMicDeviceIndex < _micDeviceIds.Count
        ? _micDeviceIds[SelectedMicDeviceIndex]
        : -1;

    private string SelectedMicDeviceName => SelectedMicDeviceIndex >= 0 && SelectedMicDeviceIndex < MicDeviceNames.Count
        ? MicDeviceNames[SelectedMicDeviceIndex]
        : "系统默认麦克风";

    partial void OnSelectedMicDeviceIndexChanged(int value)
    {
        _micZeroSinceTicks = 0;
        MicSilenceWarning = "";
        var id = SelectedMicDeviceId;
        if (IsMicOn)
        {
            if (_mic.SetListening(true, id, out var error))
            {
                FeedbackText = $"已切换麦克风：{SelectedMicDeviceName}";
            }
            else
            {
                IsMicOn = false;
                MicButtonText = "🎤 麦克风跟吹：关";
                FeedbackText = error ?? "切换麦克风失败";
            }
        }
        else
        {
            _mic.SetPreferredDevice(id);
        }
    }

    partial void OnIsLooseModeChanged(bool value)
    {
        if (IsFollowing)
            FeedbackText = value
                ? "宽松模式：对着麦克风随便吹一声就会自动过到下一个音，照屏幕指法吹就行"
                : "严格模式：吹对目标音才会自动前进（每个音之间稍微断一下气）";
    }

    [RelayCommand]
    private void UseStrictJudge() => IsLooseMode = false;

    [RelayCommand]
    private void UseLooseJudge() => IsLooseMode = true;

    partial void OnIsMetronomeOnChanged(bool value)
    {
        if (value && IsFollowing) StartMetronome();
        else if (!value) StopMetronome();
    }

    [RelayCommand]
    private void ToggleMetronome() => IsMetronomeOn = !IsMetronomeOn;

    // ---------------- 示范演奏 ----------------

    [RelayCommand]
    private void PlayDemo()
    {
        if (IsDemoPlaying)
        {
            StopDemo();
            return;
        }
        if (SelectedSong is null) return;
        if (IsFollowing) StopFollow();
        ClearSheetStates();
        _demoCts?.Cancel();
        _demoCts?.Dispose();
        var cts = new CancellationTokenSource();
        _demoCts = cts;
        IsDemoPlaying = true;
        DemoButtonText = "⏹ 停止示范";
        BoardCardTitle = "示范中（高亮 = 要按住的孔）";
        FeedbackText = "正在示范演奏… 看指法图：金色呼吸圈标出的孔用手指盖严，深色的放开";
        _ = RunDemoAsync(SelectedSong.Song, cts);
    }

    private async Task RunDemoAsync(Song song, CancellationTokenSource cts)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        try
        {
            await _playback.PlaySongAsync(song, Bpm, note =>
            {
                // 异步派发界面高亮，不阻塞音频线程的精确排程
                dispatcher?.BeginInvoke(new Action(() =>
                {
                    foreach (var n in _flatNotes) n.IsDemo = false;
                    if (!note.IsRest && note.Note is not null)
                    {
                        BoardClosedMask = note.Note.ClosedMask;
                        if (_flatByIndex.TryGetValue(note.Index, out var vm))
                        {
                            vm.IsDemo = true;
                            ActiveSheetNote = vm;
                            TargetJianpu = note.Degree.ToString();
                            TargetHasHighDot = note.HasHighDot;
                            TargetHasLowDot = note.HasLowDot;
                        }
                        else
                        {
                            ActiveSheetNote = null;
                            TargetJianpu = note.Degree.ToString();
                            TargetHasHighDot = note.HasHighDot;
                            TargetHasLowDot = note.HasLowDot;
                        }
                        TargetNoteName = $"{note.Note.DisplayName} · {note.Note.PitchName} · {note.Note.Solfege}";
                        TargetKeyHint = "跟着指法图，把金色呼吸圈标出的孔按住";
                    }
                    else
                    {
                        ActiveSheetNote = null;
                        BoardClosedMask = 0;
                        TargetJianpu = "0";
                        TargetHasHighDot = false;
                        TargetHasLowDot = false;
                        TargetNoteName = "休止（停一下）";
                        TargetKeyHint = "松开手指，稍等再接下一个音";
                    }
                }));
            }, cts.Token);
        }
        catch (OperationCanceledException)
        {
            // 停止示范
        }
        catch (Exception ex)
        {
            _log.Error("示范演奏失败", ex);
        }
        finally
        {
            if (_demoCts == cts)
            {
                void End()
                {
                    IsDemoPlaying = false;
                    DemoButtonText = "▶ 示范演奏";
                    BoardCardTitle = "下一个音（高亮 = 要按住的孔）";
                    foreach (var n in _flatNotes) n.IsDemo = false;
                    UpdateTarget();
                    if (!IsFollowing && !IsCompleted) FeedbackText = "示范结束，轮到你来吹了";
                }
                if (dispatcher is not null) dispatcher.Invoke(End);
                else End();
            }
        }
    }

    private void StopDemo()
    {
        _demoCts?.Cancel();
        _demoCts = null;
        _playback.NoteOffVoice(PlaybackService.DemoVoice);
        var needRestore = IsDemoPlaying || BoardCardTitle.StartsWith("示范中");
        IsDemoPlaying = false;
        DemoButtonText = "▶ 示范演奏";
        BoardCardTitle = "下一个音（高亮 = 要按住的孔）";
        foreach (var n in _flatNotes) n.IsDemo = false;
        if (needRestore && SelectedSong is not null)
            UpdateTarget();
    }

    // ---------------- 跟奏 ----------------

    [RelayCommand]
    private void StartFollow()
    {
        if (SelectedSong is null) return;
        if (IsFollowing) StopFollow();
        StopDemo();
        _demoCts?.Cancel();
        ReleaseActiveNotes();
        ClearSheetStates();

        _targetPos = 0;
        _correct = 0;
        _wrong = 0;
        _runNoteStats.Clear();
        IsCompleted = false;
        CompletionTitle = "";
        CompletionDetail = "";
        UnlockedText = "";

        // 开始跟吹时自动打开麦克风（除非用户刚刚手动关掉了它），不用再去找麦克风开关
        _lastFollowMicError = null;
        if (!IsMicOn && !_userTurnedMicOff)
        {
            if (_mic.SetListening(true, SelectedMicDeviceId, out var micError))
            {
                IsMicOn = true;
                MicButtonText = "🎤 麦克风跟吹：开";
            }
            else
            {
                _lastFollowMicError = micError ?? "无法打开麦克风";
            }
        }
        _micZeroSinceTicks = 0;
        MicSilenceWarning = "";
        LiveHeardText = "";

        IsFollowing = true;
        FollowButtonText = "■ 结束跟吹";
        FeedbackText = IsMicOn
            ? IsLooseMode
                ? "宽松模式：对着麦克风随便吹一声就会自动过到下一个音，照屏幕指法吹就行"
                : "开始跟吹啦！对着麦克风吹出目标音，吹对会自动前进；每个音之间稍微断一下气"
            : _lastFollowMicError is not null
                ? $"开始跟吹啦！{_lastFollowMicError}——可以先用键盘或下方琴键跟吹"
                : "开始跟吹啦！麦克风已手动关闭——可以先用键盘/下方琴键，或点「🎤 麦克风跟吹」重新打开";
        UpdateAccuracy();
        _followWatch.Restart();
        UpdateTarget();

        if (IsMetronomeOn) StartMetronome();
    }

    [RelayCommand]
    private void StopFollow()
    {
        if (!IsFollowing) return;
        IsFollowing = false;
        FollowButtonText = "🎯 开始跟吹";
        StopMetronome();
        ReleaseActiveNotes();
        LiveHeardText = "";
        StopMic();
        _followWatch.Stop();
        var elapsed = (int)Math.Round(_followWatch.Elapsed.TotalSeconds);
        FeedbackText = "已结束本次跟吹";
        if (elapsed > 0 || _correct > 0)
            _pendingPartialRecord = RecordPartialAsync(elapsed, _correct);
    }

    private async Task RecordPartialAsync(int seconds, int notes)
    {
        try
        {
            await _practice.RecordPlayActivityAsync(seconds, notes);
            _events.RaiseStatsChanged();
        }
        catch (Exception ex)
        {
            _log.Error("记录跟奏练习失败", ex);
        }
    }

    private void Judge(int noteIndex)
    {
        if (!IsFollowing || _targetPos >= _playable.Count) return;
        var targetVm = _playable[_targetPos];
        var targetNote = targetVm.Note.Note!;

        _runNoteStats.TryGetValue(targetNote.Index, out var stat);
        stat.Attempts++;

        if (noteIndex == targetNote.Index)
        {
            stat.Correct++;
            _runNoteStats[targetNote.Index] = stat;
            _correct++;
            targetVm.IsDone = true;
            _targetPos++;
            MicSilenceWarning = "";
            _micZeroSinceTicks = 0;
            UpdateAccuracy();
            if (_targetPos >= _playable.Count)
            {
                Complete();
                return;
            }
            UpdateTarget();
            FeedbackText = _targetPos % 8 == 0 ? "吹得不错，继续！" : "✓ 对啦，接着往下吹";
        }
        else
        {
            _runNoteStats[targetNote.Index] = stat;
            _wrong++;
            UpdateAccuracy();
            var heard = FingeringChart.Get(noteIndex);
            FeedbackText = $"✗ 听到的是「{heard.DisplayName}」（{heard.PitchName}），目标是「{targetNote.DisplayName}」（{targetNote.PitchName}）· 再吹一次";
        }
    }

    [RelayCommand]
    private void SkipTarget()
    {
        if (!IsFollowing || _targetPos >= _playable.Count) return;
        _targetPos++;
        if (_targetPos >= _playable.Count)
        {
            Complete();
            return;
        }
        UpdateTarget();
        FeedbackText = "已跳过这个音，继续吹下一个";
    }

    private void Complete()
    {
        IsFollowing = false;
        FollowButtonText = "🎯 开始跟吹";
        StopMetronome();
        _followWatch.Stop();
        ReleaseActiveNotes();
        LiveHeardText = "";
        MicSilenceWarning = "";
        StopMic();

        IsCompleted = true;
        var accuracy = SongScorer.Accuracy(_correct, _wrong);
        var score = SongScorer.Score(accuracy);
        var elapsed = (int)Math.Round(_followWatch.Elapsed.TotalSeconds);
        var song = SelectedSong!.Song;

        foreach (var n in _playable) n.IsCurrent = false;
        ActiveSheetNote = null;
        TargetClosedMask = 0;
        BoardClosedMask = 0;
        TargetJianpu = "—";
        TargetHasHighDot = false;
        TargetHasLowDot = false;
        TargetNoteName = "";
        TargetKeyHint = "";
        TargetProgressText = $"{_playable.Count} / {_playable.Count}";
        ProgressPercent = 100;
        AccuracyText = $"准确率 {accuracy}%（对 {_correct} · 错 {_wrong}）";
        FeedbackText = "";
        CompletionTitle = $"🎉 完成《{song.Title}》！";
        CompletionDetail = $"准确率 {accuracy}% · 得分 {score} / 1000 · 用时 {elapsed} 秒";
        UnlockedText = "";

        var snapshot = new Dictionary<int, (int Attempts, int Correct)>(_runNoteStats);
        var correct = _correct;
        var wrong = _wrong;
        _pendingCompleteRecord = RecordCompleteAsync(song, correct, wrong, elapsed, snapshot);
    }

    private async Task RecordCompleteAsync(Song song, int correct, int wrong, int elapsed, Dictionary<int, (int Attempts, int Correct)> noteStats)
    {
        try
        {
            var result = await _practice.RecordSongAttemptAsync(song, correct, wrong, elapsed, noteStats);
            CompletionDetail = $"准确率 {result.NewAccuracy}% · 得分 {SongScorer.Score(result.NewAccuracy)} / 1000 · 用时 {elapsed} 秒"
                               + (result.IsNewBestAccuracy ? " · 新纪录！" : $" · 最佳 {result.Progress.BestAccuracy}%");
            if (result.NewAchievements.Count > 0)
                UnlockedText = "🏅 新成就：" + string.Join("、", result.NewAchievements.Select(a => a.Definition.Title));
            await RefreshProgressAsync();
            _events.RaiseStatsChanged();
        }
        catch (Exception ex)
        {
            _log.Error("记录曲目成绩失败", ex);
        }
    }

    // ---------------- 演奏模式（只保留跟吹演奏需要的元素） ----------------

    [RelayCommand]
    private void EnterPerformanceMode()
    {
        if (SelectedSong is null) return;
        if (!IsFollowing) StartFollow();
        SetPerformanceMode(true);
    }

    [RelayCommand]
    private void ExitPerformanceMode()
    {
        if (IsFollowing) StopFollow();
        SetPerformanceMode(false);
    }

    /// <summary>演奏模式完成后直接回到曲谱馆列表。</summary>
    [RelayCommand]
    private void ExitPerformanceToLibrary()
    {
        if (IsFollowing) StopFollow();
        SetPerformanceMode(false);
        BackToLibrary();
    }

    private void SetPerformanceMode(bool on)
    {
        if (IsPerformanceMode == on) return;
        IsPerformanceMode = on;
        _events.RaisePerformanceModeChanged(on);
    }

    // ---------------- 麦克风跟吹（听真实陶笛） ----------------

    [RelayCommand]
    private void ToggleMic()
    {
        if (IsMicOn)
        {
            _userTurnedMicOff = true;
            StopMic();
            FeedbackText = "麦克风已关闭";
            return;
        }
        if (_mic.SetListening(true, SelectedMicDeviceId, out var error))
        {
            _userTurnedMicOff = false;
            IsMicOn = true;
            MicButtonText = "🎤 麦克风跟吹：开";
            _micZeroSinceTicks = 0;
            MicSilenceWarning = "";
            FeedbackText = IsFollowing
                ? IsLooseMode
                    ? "宽松模式：对着麦克风随便吹一声就会自动过到下一个音，照屏幕指法吹就行"
                    : "正在听麦克风：吹出目标音会自动前进（每个音之间稍微断一下气）"
                : "麦克风已打开！点「开始跟吹」，然后对着麦克风吹你的真实陶笛";
        }
        else
        {
            IsMicOn = false;
            MicButtonText = "🎤 麦克风跟吹：关";
            FeedbackText = error ?? "无法打开麦克风";
        }
    }

    private void StopMic()
    {
        _mic.SetListening(false, out _);
        IsMicOn = false;
        MicButtonText = "🎤 麦克风跟吹：关";
        LiveHeardText = "";
        MicSilenceWarning = "";
        _micZeroSinceTicks = 0;
    }

    private void OnMicNoteOn(int noteIndex)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null) { ApplyMicNoteOn(noteIndex); return; }
        dispatcher.BeginInvoke(() => ApplyMicNoteOn(noteIndex));
    }

    private void ApplyMicNoteOn(int noteIndex)
    {
        if (!IsMicOn || !IsFollowing) return;
        MicSilenceWarning = "";
        _micZeroSinceTicks = 0;
        if (IsLooseMode) return; // 宽松模式下不看音高，只由吹气起音推进
        Judge(noteIndex);
    }

    private void OnSoundOnset()
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null) { ApplySoundOnset(); return; }
        dispatcher.BeginInvoke(ApplySoundOnset);
    }

    private void ApplySoundOnset()
    {
        if (!IsMicOn || !IsFollowing || !IsLooseMode) return;
        if (_targetPos >= _playable.Count) return;
        AdvanceLoose();
    }

    private void AdvanceLoose()
    {
        if (!IsFollowing || _targetPos < 0 || _targetPos >= _playable.Count) return;
        var targetVm = _playable[_targetPos];
        var targetNote = targetVm.Note.Note!;
        _runNoteStats.TryGetValue(targetNote.Index, out var stat);
        stat.Attempts++;
        stat.Correct++;
        _runNoteStats[targetNote.Index] = stat;
        _correct++;
        targetVm.IsDone = true;
        _targetPos++;
        MicSilenceWarning = "";
        _micZeroSinceTicks = 0;
        UpdateAccuracy();
        if (_targetPos >= _playable.Count)
        {
            Complete();
            return;
        }
        UpdateTarget();
        FeedbackText = "✓ 听到吹气声，过！照着指法吹下一个音";
    }

    private void OnMicLevel(double level)
    {
        var pct = (int)Math.Round(Math.Clamp(level, 0, 1) * 100);
        var now = Environment.TickCount64;
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        void Apply()
        {
            if (!IsMicOn) return;
            if (pct <= 1)
            {
                if (_micZeroSinceTicks == 0) _micZeroSinceTicks = now;
                if (now - _micZeroSinceTicks >= 2000)
                    MicSilenceWarning = "⚠ 麦克风一直返回静音（音量为 0）。如果你正对着陶笛吹：请按笔记本键盘上的麦克风静音键（惠普 EliteBook 通常在顶部，灯亮 = 静音），或在 Windows「设置 → 系统 → 声音 → 输入」里检查输入音量和静音，或换一个麦克风设备。";
            }
            else
            {
                _micZeroSinceTicks = 0;
                MicSilenceWarning = "";
            }
        }
        if (dispatcher is null) Apply();
        else dispatcher.BeginInvoke(Apply);
    }

    private void OnMicAnalyzed(double frequency, double confidence)
    {
        if (!IsMicOn || !IsFollowing) return;
        var now = Environment.TickCount64;
        if (now - _lastLiveUiTicks < 120) return;
        _lastLiveUiTicks = now;

        var text = "🎤 正在听…（吹响就会显示听到的音）";
        if (frequency > 0 && confidence >= 0.45)
        {
            var idx = OcarinaPitchTracker.MapToOcarinaIndex(frequency);
            if (idx >= 0)
            {
                var n = FingeringChart.Get(idx);
                var cents = 1200.0 * Math.Log2(frequency / FingeringChart.MidiToFrequency(n.Midi));
                var centsInt = (int)Math.Round(cents);
                var tuning = Math.Abs(centsInt) <= 10
                    ? "准"
                    : centsInt < 0 ? $"偏低 {-centsInt}" : $"偏高 {centsInt}";
                text = $"🎤 听到：{n.DisplayName} {n.PitchName}（{tuning}，{centsInt:+0;-0} 音分）";
            }
            else
            {
                text = $"🎤 听到约 {frequency:0} Hz（不在陶笛音域内）";
            }
        }

        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        void Apply()
        {
            if (!IsMicOn || !IsFollowing) return;
            LiveHeardText = text;
        }
        if (dispatcher is null) Apply();
        else dispatcher.BeginInvoke(Apply);
    }

    // ---------------- 键盘 / 屏幕音符 ----------------

    public bool HandleKeyDown(Key key)
    {
        var idx = NoteKeyboard.FindNote(key);
        if (idx < 0) return false;
        if (!IsFollowing) return false;
        if (!_activeNotes.Add(idx)) return true;
        _playback.NoteOn(idx);
        if (IsLooseMode) AdvanceLoose();
        else Judge(idx);
        return true;
    }

    public bool HandleKeyUp(Key key)
    {
        var idx = NoteKeyboard.FindNote(key);
        if (idx < 0) return false;
        if (_activeNotes.Remove(idx))
            _playback.NoteOff(idx);
        return IsFollowing;
    }

    [RelayCommand]
    private void PlayPad(object? parameter)
    {
        if (parameter is not NotePadVm pad) return;
        if (IsFollowing)
        {
            _playback.NoteOn(pad.NoteIndex);
            if (IsLooseMode) AdvanceLoose();
            else Judge(pad.NoteIndex);
            _ = ReleasePadLaterAsync(pad.NoteIndex);
        }
        else
        {
            _ = _playback.PlayNoteAsync(pad.NoteIndex, 350);
        }
    }

    private async Task ReleasePadLaterAsync(int noteIndex)
    {
        try { await Task.Delay(200); }
        catch { /* 忽略 */ }
        _playback.NoteOff(noteIndex);
    }

    private void ReleaseActiveNotes()
    {
        foreach (var idx in _activeNotes.ToList())
        {
            _playback.NoteOff(idx);
        }
        _activeNotes.Clear();
    }

    // ---------------- 节拍器 ----------------

    private void StartMetronome()
    {
        StopMetronome();
        var cts = new CancellationTokenSource();
        _metroCts = cts;
        _ = MetronomeLoopAsync(cts.Token);
    }

    private void StopMetronome()
    {
        _metroCts?.Cancel();
        _metroCts?.Dispose();
        _metroCts = null;
    }

    private async Task MetronomeLoopAsync(CancellationToken ct)
    {
        // 按 Stopwatch 绝对时间轴排拍，避免每拍 Task.Delay 的截断与累计漂移
        var beat = 0;
        var sw = Stopwatch.StartNew();
        var nextMs = 0.0;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await PlaybackService.DelayUntilAsync(sw, nextMs, ct).ConfigureAwait(false);
                _playback.Click(beat % 4 == 0);
                beat++;
                var interval = 60000.0 / Math.Max(40, Bpm);
                nextMs += interval;
                var now = sw.Elapsed.TotalMilliseconds;
                if (nextMs < now) nextMs = now + interval; // 卡顿后直接对齐当前时间，不补发连拍
            }
        }
        catch (OperationCanceledException)
        {
            // 停止节拍器
        }
    }
}
