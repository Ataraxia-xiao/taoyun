using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Input;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Taoyun.App.Infrastructure;
using Taoyun.Application;
using Taoyun.Domain;
using Taoyun.Infrastructure.Sound;
using Taoyun.Infrastructure.System;

namespace Taoyun.App.ViewModels;

public sealed partial class PlayViewModel : ObservableObject, IPageViewModel, IKeyboardPlayable
{
    private sealed record RecordedNote(int NoteIndex, double StartMs, double DurationMs);

    private readonly PracticeService _practice;
    private readonly SettingsService _settings;
    private readonly PlaybackService _playback;
    private readonly MicrophoneService _mic;
    private readonly AppEvents _events;
    private readonly IAppLogger _log;

    [ObservableProperty] private ulong closedMask;
    [ObservableProperty] private string currentNoteTitle = "—";
    [ObservableProperty] private string currentNoteSub = "按住键盘上的音符键，或点击下方琴键开始演奏";
    [ObservableProperty] private double volume = 80;
    [ObservableProperty] private string volumeText = "80%";
    [ObservableProperty] private int bpm = 80;
    [ObservableProperty] private string bpmText = "80 BPM";
    [ObservableProperty] private bool isMetronomeOn;
    [ObservableProperty] private bool isRecording;
    [ObservableProperty] private string recordButtonText = "● 录下琴键";
    [ObservableProperty] private string recordStatus = "";
    [ObservableProperty] private bool hasRecording;
    [ObservableProperty] private bool isReplaying;
    [ObservableProperty] private string replayButtonText = "▶ 回放";
    [ObservableProperty] private string recentNotesText = "还没有吹奏记录";
    [ObservableProperty] private string audioNotice = "";

    // 麦克风（真实陶笛）听音与录音
    [ObservableProperty] private bool isMicListening;
    [ObservableProperty] private string micButtonText = "🎤 打开麦克风听音";
    [ObservableProperty] private string micStatus = "打开后对着麦克风吹真实陶笛，这里会实时显示识别到的音，并同步到左侧指法图。";
    [ObservableProperty] private string detectedText = "";
    [ObservableProperty] private double micLevel;
    [ObservableProperty] private string micLevelText = "";
    [ObservableProperty] private string micRawText = "";
    [ObservableProperty] private string micSilenceWarning = "";
    [ObservableProperty] private int selectedMicDeviceIndex;
    public ObservableCollection<string> MicDeviceNames { get; } = new();
    [ObservableProperty] private bool isMicRecording;
    [ObservableProperty] private string micRecordButtonText = "● 开始录音";
    [ObservableProperty] private string micRecordStatus = "";
    [ObservableProperty] private bool hasMicRecording;
    [ObservableProperty] private bool isMicPlaying;
    [ObservableProperty] private string micPlayButtonText = "▶ 播放录音";

    public ObservableCollection<OptionItem> TimbreOptions { get; } = new();
    public ObservableCollection<NotePadVm> TopPads { get; } = NoteKeyboard.BuildPads(new[] { 9, 10, 11, 12 });
    public ObservableCollection<NotePadVm> MidPads { get; } = NoteKeyboard.BuildPads(new[] { 2, 3, 4, 5, 6, 7, 8 });
    public ObservableCollection<NotePadVm> BottomPads { get; } = NoteKeyboard.BuildPads(new[] { 0, 1 });

    private readonly Dictionary<int, NotePadVm> _padByNote = new();
    private readonly HashSet<int> _activeNotes = new();
    private readonly List<int> _pressOrder = new();
    private readonly List<string> _recentNotes = new();

    private AppSettings _settingsModel = AppSettings.Default;
    private bool _suppressVolumeHandler;
    private CancellationTokenSource? _previewCts;
    private CancellationTokenSource? _replayCts;
    private CancellationTokenSource? _metroCts;
    private CancellationTokenSource? _saveCts;

    private readonly Stopwatch _recordClock = new();
    private readonly List<RecordedNote> _recorded = new();
    private readonly Dictionary<int, double> _recordStartMs = new();

    private readonly Stopwatch _micRecordWatch = new();
    private DispatcherTimer? _micRecordTimer;
    private DispatcherTimer? _micPlayTimer;
    private string? _lastMicFile;
    private int _micActiveNote = -1;
    private long _lastLevelUiTicks;
    private long _lastAnalyzeUiTicks;
    private long _lastMicNoteTicks;
    private long _micZeroSinceTicks;
    private readonly List<int> _micDeviceIds = new();

    private DispatcherTimer? _timer;
    private int _notesInInterval;
    private int _pendingSeconds;
    private int _pendingNotes;
    private Task? _activityFlushTask;
    private int _scaleRunId;
    private int _scalePadIndex = -1;

    public PlayViewModel(
        PracticeService practice,
        SettingsService settings,
        PlaybackService playback,
        MicrophoneService mic,
        AppEvents events,
        IAppLogger log)
    {
        _practice = practice;
        _settings = settings;
        _playback = playback;
        _mic = mic;
        _events = events;
        _log = log;

        _mic.NoteOn += OnMicNoteOn;
        _mic.NoteOff += OnMicNoteOff;
        _mic.LevelChanged += OnMicLevel;
        _mic.Analyzed += OnMicAnalyzed;

        MicDeviceNames.Add("系统默认麦克风");
        foreach (var dev in MicrophoneService.ListInputDevices())
        {
            _micDeviceIds.Add(dev.DeviceId);
            MicDeviceNames.Add(dev.Name);
        }
        SelectedMicDeviceIndex = 0;

        TimbreOptions.Add(new OptionItem { Key = "0", Title = "经典陶笛", Hint = "温润近正弦" });
        TimbreOptions.Add(new OptionItem { Key = "1", Title = "空灵", Hint = "柔和长尾音" });
        TimbreOptions.Add(new OptionItem { Key = "2", Title = "明亮", Hint = "谐波更丰富" });

        foreach (var pad in TopPads.Concat(MidPads).Concat(BottomPads))
            _padByNote[pad.NoteIndex] = pad;
    }

    public async Task InitializeAsync(object? arg)
    {
        AudioNotice = _playback.IsAudioAvailable ? "" : "未检测到可用的音频输出设备，当前为静音演奏。";
        try
        {
            _settingsModel = await _settings.LoadAsync();
            _suppressVolumeHandler = true;
            Volume = _settingsModel.Volume;
            _suppressVolumeHandler = false;
            foreach (var option in TimbreOptions)
                option.IsSelected = option.Key == ((int)_settingsModel.Timbre).ToString();
        }
        catch (Exception ex)
        {
            _log.Error("加载演奏设置失败", ex);
        }

        StartTimer();
        UpdateRecentText();
    }

    public async Task OnNavigatedFromAsync()
    {
        StopMicAll();
        Deactivate();
        _timer?.Stop();
        await FlushActivityAsync();
    }

    public void Deactivate()
    {
        foreach (var idx in _activeNotes.ToList()) ReleaseNote(idx);
        StopReplay();
        StopMetronome();
        _previewCts?.Cancel();
        _playback.NoteOffVoice(PlaybackService.DemoVoice);
        // 注意：窗口失焦时不停计时器，回到窗口后还能继续累计练习时长；离开页面时才停止（见 OnNavigatedFromAsync）
        if (!IsMicListening && !IsMicRecording)
            ClearMicHighlight();
        FlushActivity();
    }

    // ---------------- 发声 ----------------

    private void AddRecent(OcarinaNote note)
    {
        _recentNotes.Add(note.JianpuLabel);
        if (_recentNotes.Count > 20) _recentNotes.RemoveRange(0, _recentNotes.Count - 20);
        UpdateRecentText();
    }

    private void UpdateRecentText()
        => RecentNotesText = _recentNotes.Count == 0 ? "还没有吹奏记录" : string.Join("  ", _recentNotes);

    public void PressNote(int noteIndex)
    {
        if (!FingeringChart.TryGetByIndex(noteIndex, out var note)) return;
        if (!_activeNotes.Add(noteIndex)) return;

        _pressOrder.Remove(noteIndex);
        _pressOrder.Add(noteIndex);
        _playback.NoteOn(noteIndex);
        if (_padByNote.TryGetValue(noteIndex, out var pad)) pad.IsActive = true;

        CurrentNoteTitle = note.DisplayName;
        CurrentNoteSub = $"{note.PitchName} · {note.Solfege} · {note.ClosedCount} 孔";
        ClosedMask = note.ClosedMask;
        _notesInInterval++;
        AddRecent(note);

        if (IsRecording)
            _recordStartMs[noteIndex] = _recordClock.Elapsed.TotalMilliseconds;
    }

    public void ReleaseNote(int noteIndex)
    {
        if (!_activeNotes.Remove(noteIndex)) return;
        _pressOrder.Remove(noteIndex);
        _playback.NoteOff(noteIndex);
        if (_padByNote.TryGetValue(noteIndex, out var pad)) pad.IsActive = false;

        if (IsRecording && _recordStartMs.Remove(noteIndex, out var start))
        {
            var duration = Math.Clamp(_recordClock.Elapsed.TotalMilliseconds - start, 80, 6000);
            _recorded.Add(new RecordedNote(noteIndex, start, duration));
        }

        if (_pressOrder.Count > 0)
        {
            var last = FingeringChart.Get(_pressOrder[^1]);
            CurrentNoteTitle = last.DisplayName;
            CurrentNoteSub = $"{last.PitchName} · {last.Solfege} · {last.ClosedCount} 孔";
            ClosedMask = last.ClosedMask;
        }
        else
        {
            CurrentNoteTitle = "—";
            CurrentNoteSub = "按住键盘上的音符键，或点击下方琴键开始演奏";
            ClosedMask = 0;
        }
    }

    public bool HandleKeyDown(Key key)
    {
        var idx = NoteKeyboard.FindNote(key);
        if (idx < 0) return false;
        PressNote(idx);
        return true;
    }

    public bool HandleKeyUp(Key key)
    {
        var idx = NoteKeyboard.FindNote(key);
        if (idx < 0) return false;
        ReleaseNote(idx);
        return true;
    }

    // ---------------- 设置项 ----------------

    partial void OnVolumeChanged(double value)
    {
        VolumeText = $"{Math.Round(value):0}%";
        _playback.SetVolume(value / 100.0);
        if (_suppressVolumeHandler) return;
        _settingsModel = _settingsModel with { Volume = (int)Math.Round(value) };
        _ = SaveSettingsDebouncedAsync(_settingsModel);
    }

    partial void OnBpmChanged(int value) => BpmText = $"{value} BPM";

    [RelayCommand]
    private void SelectTimbre(object? parameter)
    {
        if (parameter is not OptionItem option) return;
        if (!int.TryParse(option.Key, out var value) || !Enum.IsDefined(typeof(SoundTimbre), value)) return;
        var timbre = (SoundTimbre)value;
        foreach (var item in TimbreOptions) item.IsSelected = item == option;
        _playback.SetTimbre(timbre);
        _settingsModel = _settingsModel with { Timbre = timbre };
        _ = SaveSettingsNowAsync(_settingsModel);
        PreviewNote(2, 380);
    }

    private async Task SaveSettingsDebouncedAsync(AppSettings model)
    {
        _saveCts?.Cancel();
        var cts = new CancellationTokenSource();
        _saveCts = cts;
        try
        {
            await Task.Delay(400, cts.Token);
            await _settings.SaveAsync(model, cts.Token);
            _events.RaiseSettingsChanged();
        }
        catch (OperationCanceledException)
        {
            // 被更新的修改取消
        }
        catch (Exception ex)
        {
            _log.Error("保存演奏设置失败", ex);
        }
    }

    private async Task SaveSettingsNowAsync(AppSettings model)
    {
        try
        {
            await _settings.SaveAsync(model);
            _events.RaiseSettingsChanged();
        }
        catch (Exception ex)
        {
            _log.Error("保存演奏设置失败", ex);
        }
    }

    // ---------------- 试听 / 节拍器 / 录音回放 ----------------

    [RelayCommand]
    private void PlayScale()
    {
        _previewCts?.Cancel();
        _previewCts?.Dispose();
        var cts = new CancellationTokenSource();
        _previewCts = cts;
        _ = PlayScaleAsync(cts.Token);
    }

    private void ClearScalePad()
    {
        if (_scalePadIndex >= 0
            && _padByNote.TryGetValue(_scalePadIndex, out var old)
            && !_activeNotes.Contains(_scalePadIndex))
        {
            old.IsActive = false;
        }
        _scalePadIndex = -1;
    }

    private async Task PlayScaleAsync(CancellationToken ct)
    {
        var runId = Interlocked.Increment(ref _scaleRunId);
        ClearScalePad();
        var sequence = Enumerable.Range(0, FingeringChart.NoteCount)
            .Concat(Enumerable.Range(0, FingeringChart.NoteCount - 1).Reverse())
            .ToList();
        var sw = Stopwatch.StartNew();
        var offset = 0.0;
        try
        {
            foreach (var idx in sequence)
            {
                ct.ThrowIfCancellationRequested();
                await PlaybackService.DelayUntilAsync(sw, offset, ct);
                if (Volatile.Read(ref _scaleRunId) != runId) return;
                var note = FingeringChart.Get(idx);
                if (_padByNote.TryGetValue(idx, out var pad)) pad.IsActive = true;
                _scalePadIndex = idx;
                CurrentNoteTitle = note.DisplayName;
                CurrentNoteSub = $"{note.PitchName} · {note.Solfege} · 音阶试听";
                ClosedMask = note.ClosedMask;
                _playback.NoteOn(idx, PlaybackService.DemoVoice);
                try
                {
                    await PlaybackService.DelayUntilAsync(sw, offset + 230, ct);
                }
                finally
                {
                    if (Volatile.Read(ref _scaleRunId) == runId)
                    {
                        _playback.NoteOff(idx, PlaybackService.DemoVoice);
                        ClearScalePad();
                    }
                }
                offset += 260;
            }
        }
        catch (OperationCanceledException)
        {
            // 停止试听
        }
        finally
        {
            if (Volatile.Read(ref _scaleRunId) == runId)
            {
                _playback.NoteOffVoice(PlaybackService.DemoVoice);
                ClearScalePad();
                if (_activeNotes.Count == 0)
                {
                    CurrentNoteTitle = "—";
                    CurrentNoteSub = "按住键盘上的音符键，或点击下方琴键开始演奏";
                    ClosedMask = 0;
                }
            }
        }
    }

    private void PreviewNote(int noteIndex, int durationMs)
    {
        _previewCts?.Cancel();
        _previewCts?.Dispose();
        var cts = new CancellationTokenSource();
        _previewCts = cts;
        _ = _playback.PlayNoteAsync(noteIndex, durationMs, cts.Token);
    }

    [RelayCommand]
    private void ToggleMetronome()
    {
        IsMetronomeOn = !IsMetronomeOn;
        if (IsMetronomeOn)
        {
            StopMetronome();
            var cts = new CancellationTokenSource();
            _metroCts = cts;
            _ = MetronomeLoopAsync(cts.Token);
        }
        else
        {
            StopMetronome();
        }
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

    [RelayCommand]
    private void ToggleRecord()
    {
        if (IsRecording)
        {
            StopRecording();
            return;
        }
        StopReplay();
        _recorded.Clear();
        _recordStartMs.Clear();
        _recordClock.Restart();
        foreach (var active in _activeNotes)
            _recordStartMs[active] = 0;
        IsRecording = true;
        RecordButtonText = "■ 停止录琴键";
        RecordStatus = "正在录软件琴键上的演奏… 弹完后点「停止录琴键」";
        HasRecording = false;
    }

    private void StopRecording()
    {
        if (!IsRecording) return;
        var now = _recordClock.Elapsed.TotalMilliseconds;
        foreach (var (noteIndex, start) in _recordStartMs)
        {
            var duration = Math.Clamp(now - start, 80, 6000);
            _recorded.Add(new RecordedNote(noteIndex, start, duration));
        }
        _recordStartMs.Clear();
        _recordClock.Stop();
        IsRecording = false;
        RecordButtonText = "● 录下琴键";
        HasRecording = _recorded.Count > 0;
        RecordStatus = HasRecording ? $"已录下 {_recorded.Count} 个音，可以回放了" : "没有录到音符，再试一次吧";
    }

    [RelayCommand]
    private void Replay()
    {
        if (!HasRecording || IsRecording) return;
        if (IsReplaying)
        {
            StopReplay();
            return;
        }
        StopReplay();
        if (_recorded.Count == 0) return;
        var cts = new CancellationTokenSource();
        _replayCts = cts;
        IsReplaying = true;
        ReplayButtonText = "■ 停止回放";
        _ = ReplayLoopAsync(_recorded.ToList(), cts);
    }

    private async Task ReplayLoopAsync(List<RecordedNote> notes, CancellationTokenSource cts)
    {
        var ct = cts.Token;
        var sw = Stopwatch.StartNew();
        try
        {
            // 每个记录音符独立排程、独立声部：和弦/重叠音能同时回放，也不会互相阻塞
            var tasks = notes.OrderBy(n => n.StartMs).Select(ev => ReplayNoteAsync(ev, sw, ct)).ToList();
            await Task.WhenAll(tasks);
        }
        catch (OperationCanceledException)
        {
            // 停止回放
        }
        finally
        {
            StopReplayVoices();
            if (ReferenceEquals(_replayCts, cts))
            {
                _replayCts = null;
                IsReplaying = false;
                ReplayButtonText = "▶ 回放";
            }
            cts.Dispose();
        }
    }

    private async Task ReplayNoteAsync(RecordedNote ev, Stopwatch sw, CancellationToken ct)
    {
        var voice = PlaybackService.ReplayVoiceBase + ev.NoteIndex;
        await PlaybackService.DelayUntilAsync(sw, ev.StartMs, ct).ConfigureAwait(false);
        _playback.NoteOn(ev.NoteIndex, voice);
        try
        {
            await PlaybackService.DelayUntilAsync(sw, ev.StartMs + Math.Clamp(ev.DurationMs, 80, 6000), ct).ConfigureAwait(false);
        }
        finally
        {
            _playback.NoteOff(ev.NoteIndex, voice);
        }
    }

    private void StopReplayVoices()
    {
        for (var i = 0; i < FingeringChart.NoteCount; i++)
            _playback.NoteOffVoice(PlaybackService.ReplayVoiceBase + i);
    }

    private void StopReplay()
    {
        var cts = _replayCts;
        _replayCts = null;
        if (cts is not null)
        {
            try { cts.Cancel(); } catch { /* 忽略 */ }
        }
        StopReplayVoices();
        IsReplaying = false;
        ReplayButtonText = "▶ 回放";
    }

    // ---------------- 麦克风听音 / 录音（真实陶笛） ----------------

    private int SelectedMicDeviceId =>
        SelectedMicDeviceIndex <= 0 || SelectedMicDeviceIndex - 1 >= _micDeviceIds.Count
            ? -1
            : _micDeviceIds[SelectedMicDeviceIndex - 1];

    private string SelectedMicDeviceName =>
        SelectedMicDeviceIndex >= 0 && SelectedMicDeviceIndex < MicDeviceNames.Count
            ? MicDeviceNames[SelectedMicDeviceIndex]
            : "系统默认麦克风";

    partial void OnSelectedMicDeviceIndexChanged(int value)
    {
        var deviceId = SelectedMicDeviceId;
        if (IsMicListening)
        {
            if (_mic.SetListening(true, deviceId, out var error))
            {
                MicStatus = ListeningStatusText();
            }
            else
            {
                IsMicListening = false;
                MicButtonText = "🎤 打开麦克风听音";
                MicStatus = error ?? "无法打开所选麦克风。";
                DetectedText = "";
                MicLevel = 0;
                MicLevelText = "";
            }
        }
        else if (!IsMicRecording)
        {
            _mic.SetPreferredDevice(deviceId);
            if (MicStatus.StartsWith("麦克风已关闭") || MicStatus.StartsWith("已选择麦克风"))
                MicStatus = $"已选择麦克风：{SelectedMicDeviceName}，点「🎤 打开麦克风听音」开始听。";
        }
    }

    private string ListeningStatusText() =>
        $"正在用「{SelectedMicDeviceName}」听你吹真实陶笛… 吹响后这里会显示识别到的音，并同步到左侧指法图。（吹气时看下面输入音量：一直是 0 就换一个麦克风或检查系统麦克风权限/静音；音量会跳但不出音名，就靠近一点、把气流吹稳）";

    [RelayCommand]
    private void ToggleMic()
    {
        if (IsMicListening)
        {
            StopMic();
            return;
        }

        if (_mic.SetListening(true, SelectedMicDeviceId, out var error))
        {
            IsMicListening = true;
            MicButtonText = "🎤 关闭麦克风听音";
            MicStatus = ListeningStatusText();
            DetectedText = "🎤 正在听…（吹响陶笛就会显示音名）";
            MicLevelText = "输入音量 0%";
            MicRawText = "实时音高：—";
            MicSilenceWarning = "";
            _micZeroSinceTicks = 0;
        }
        else
        {
            IsMicListening = false;
            MicButtonText = "🎤 打开麦克风听音";
            MicStatus = error ?? "无法打开麦克风。";
            DetectedText = "";
        }
    }

    private void StopMic()
    {
        _mic.SetListening(false, out _);
        IsMicListening = false;
        MicButtonText = "🎤 打开麦克风听音";
        if (IsMicRecording)
        {
            MicStatus = "麦克风听音显示已关闭（录音仍在进行）";
        }
        else
        {
            MicStatus = "麦克风已关闭。";
            DetectedText = "";
            MicLevel = 0;
            MicLevelText = "";
            MicRawText = "";
            MicSilenceWarning = "";
            _micZeroSinceTicks = 0;
            ClearMicHighlight();
        }
    }

    private void StopMicAll()
    {
        if (IsMicRecording) StopMicRecord();
        StopWavPlay();
        _mic.SetListening(false, out _);
        IsMicListening = false;
        MicButtonText = "🎤 打开麦克风听音";
        MicStatus = "打开后对着麦克风吹真实陶笛，这里会实时显示识别到的音，并同步到左侧指法图。";
        DetectedText = "";
        MicLevel = 0;
        MicLevelText = "";
        MicRawText = "";
        MicSilenceWarning = "";
        _micZeroSinceTicks = 0;
        ClearMicHighlight();
    }

    private void OnMicAnalyzed(double frequency, double confidence)
    {
        var now = Environment.TickCount64;
        if (now - _lastAnalyzeUiTicks < 120) return;
        _lastAnalyzeUiTicks = now;
        var text = frequency > 0
            ? $"实时音高约 {frequency:0} Hz（置信度 {Math.Clamp(confidence, 0, 1) * 100:0}%）"
            : "实时音高：—（还没听到稳定的音高）";
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        void Apply()
        {
            if (!IsMicListening && !IsMicRecording) return;
            MicRawText = text;
        }
        if (dispatcher is null) Apply();
        else dispatcher.BeginInvoke(Apply);
    }

    private void OnMicLevel(double level)
    {
        var now = Environment.TickCount64;
        if (now - _lastLevelUiTicks < 80) return;
        _lastLevelUiTicks = now;
        var pct = (int)Math.Round(Math.Clamp(level, 0, 1) * 100);
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        void Apply()
        {
            if (!IsMicListening && !IsMicRecording) return;
            MicLevel = pct;
            if (pct <= 1)
            {
                if (_micZeroSinceTicks == 0) _micZeroSinceTicks = now;
                MicLevelText = "输入音量 0%（吹气时音量条应该跳动；一直为 0 说明麦克风没收到声音）";
                if (now - _micZeroSinceTicks >= 2000)
                    MicSilenceWarning = $"⚠ 麦克风「{SelectedMicDeviceName}」已经连续 2 秒多没有任何声音信号（返回全 0）。如果你正在吹陶笛：请按笔记本键盘上的麦克风静音键（惠普 EliteBook 通常在键盘顶部，指示灯亮 = 静音），或在 Windows「设置 → 系统 → 声音 → 输入」里确认输入音量和静音状态，或在上方换一个麦克风设备。";
                return;
            }
            _micZeroSinceTicks = 0;
            MicSilenceWarning = "";
            var db = pct * 0.45 - 60;
            var heardNoNote = Environment.TickCount64 - _lastMicNoteTicks > 1200;
            MicLevelText = $"输入音量 {pct}%（约 {db:0} dB）" + (heardNoNote ? " · 已收到声音，但还没稳定成陶笛音：靠近麦克风一点、把气流吹稳吹饱满" : "");
        }
        if (dispatcher is null) Apply();
        else dispatcher.BeginInvoke(Apply);
    }

    private void OnMicNoteOn(int noteIndex)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null) { ApplyMicNoteOn(noteIndex); return; }
        dispatcher.BeginInvoke(() => ApplyMicNoteOn(noteIndex));
    }

    private void OnMicNoteOff()
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null) { ApplyMicNoteOff(); return; }
        dispatcher.BeginInvoke(ApplyMicNoteOff);
    }

    private void ApplyMicNoteOn(int noteIndex)
    {
        if (!IsMicListening && !IsMicRecording) return;
        if (!FingeringChart.TryGetByIndex(noteIndex, out var note)) return;

        if (_micActiveNote >= 0 && _micActiveNote != noteIndex && _padByNote.TryGetValue(_micActiveNote, out var oldPad))
            oldPad.IsActive = _activeNotes.Contains(_micActiveNote);
        _micActiveNote = noteIndex;
        if (_padByNote.TryGetValue(noteIndex, out var pad) && !_activeNotes.Contains(noteIndex))
            pad.IsActive = true;

        if (_activeNotes.Count == 0)
        {
            CurrentNoteTitle = note.DisplayName;
            CurrentNoteSub = $"{note.PitchName} · {note.Solfege} · 麦克风听到";
            ClosedMask = note.ClosedMask;
        }
        DetectedText = $"🎤 听到：{note.DisplayName}（{note.PitchName} · {note.Solfege}）";
        _lastMicNoteTicks = Environment.TickCount64;
        _micZeroSinceTicks = 0;
        MicSilenceWarning = "";
        AddRecent(note);
        _notesInInterval++;
    }

    private void ApplyMicNoteOff()
    {
        if (!IsMicListening && !IsMicRecording) return;
        ResetMicPads();
        if (IsMicListening)
            DetectedText = "🎤 正在听…（吹响陶笛就会显示音名）";
    }

    private void ResetMicPads()
    {
        if (_micActiveNote >= 0)
        {
            if (_padByNote.TryGetValue(_micActiveNote, out var pad) && !_activeNotes.Contains(_micActiveNote))
                pad.IsActive = false;
            _micActiveNote = -1;
        }
    }

    private void ClearMicHighlight()
    {
        ResetMicPads();
        if (_activeNotes.Count == 0 && !IsMicListening && !IsMicRecording)
        {
            CurrentNoteTitle = "—";
            CurrentNoteSub = "按住键盘上的音符键，或点击下方琴键开始演奏";
            ClosedMask = 0;
        }
    }

    [RelayCommand]
    private void ToggleMicRecord()
    {
        if (IsMicRecording)
        {
            StopMicRecord();
            return;
        }

        StopWavPlay();
        if (!IsMicListening) _mic.SetPreferredDevice(SelectedMicDeviceId);
        var dir = Path.Combine(AppPaths.DataDirectory, "recordings");
        var path = Path.Combine(dir, $"taoyun-{DateTime.Now:yyyyMMdd-HHmmss}.wav");
        if (!_mic.StartRecording(path, out var error))
        {
            MicRecordStatus = error ?? "无法开始录音。";
            return;
        }

        _micRecordWatch.Restart();
        IsMicRecording = true;
        HasMicRecording = false;
        MicRecordButtonText = "■ 停止录音";
        MicRecordStatus = "● 录音中… 0.0 秒（对着麦克风吹陶笛，再点「停止录音」保存）";
        if (_micRecordTimer is null)
        {
            _micRecordTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            _micRecordTimer.Tick += (_, _) =>
            {
                if (!IsMicRecording) { _micRecordTimer?.Stop(); return; }
                var sec = _micRecordWatch.Elapsed.TotalSeconds;
                MicRecordStatus = $"● 录音中… {sec:0.0} 秒（再点「停止录音」保存并回放）";
            };
        }
        _micRecordTimer.Start();
    }

    private void StopMicRecord()
    {
        if (!IsMicRecording) return;
        _micRecordWatch.Stop();
        _micRecordTimer?.Stop();
        var path = _mic.StopRecording(out var error);
        IsMicRecording = false;
        MicRecordButtonText = "● 开始录音";
        if (!string.IsNullOrEmpty(path) && File.Exists(path))
        {
            _lastMicFile = path;
            HasMicRecording = true;
            var sec = _micRecordWatch.Elapsed.TotalSeconds;
            var kb = Math.Max(1, new FileInfo(path).Length / 1024);
            MicRecordStatus = $"已保存录音（{sec:0.0} 秒，{kb} KB）：{Path.GetFileName(path)}，点「播放录音」听听";
        }
        else
        {
            HasMicRecording = false;
            MicRecordStatus = error ?? "录音失败，没有保存文件。";
        }
        if (!IsMicListening)
        {
            // 录音结束后采集已停止，避免界面还停留在「录音仍在进行」的旧文案
            MicStatus = "麦克风已关闭。";
            ClearMicHighlight();
            DetectedText = "";
            MicLevel = 0;
            MicLevelText = "";
            MicRawText = "";
            MicSilenceWarning = "";
            _micZeroSinceTicks = 0;
        }
    }

    [RelayCommand]
    private void ToggleMicPlay()
    {
        if (IsMicPlaying)
        {
            StopWavPlay();
            return;
        }

        if (!HasMicRecording || string.IsNullOrEmpty(_lastMicFile) || !File.Exists(_lastMicFile))
        {
            MicRecordStatus = "还没有可播放的录音，先点「开始录音」录一段吧。";
            return;
        }
        if (!_mic.PlayWav(_lastMicFile, out var error))
        {
            MicRecordStatus = error ?? "无法播放录音。";
            return;
        }

        IsMicPlaying = true;
        MicPlayButtonText = "■ 停止播放";
        MicRecordStatus = "正在回放录音…";
        if (_micPlayTimer is null)
        {
            _micPlayTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _micPlayTimer.Tick += (_, _) =>
            {
                if (!IsMicPlaying) { _micPlayTimer?.Stop(); return; }
                if (!_mic.IsWavPlaying()) StopWavPlay(finished: true);
            };
        }
        _micPlayTimer.Start();
    }

    private void StopWavPlay(bool finished = false)
    {
        _mic.StopWavPlayback();
        _micPlayTimer?.Stop();
        var wasPlaying = IsMicPlaying;
        IsMicPlaying = false;
        MicPlayButtonText = "▶ 播放录音";
        if (wasPlaying && HasMicRecording)
            MicRecordStatus = finished ? "回放结束，可以再点「播放录音」重听" : "已停止回放";
    }

    // ---------------- 练习时长记录 ----------------

    private void StartTimer()
    {
        if (_timer is null)
        {
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
            _timer.Tick += (_, _) => OnTimerTick();
        }
        _timer.Start();
    }

    private void OnTimerTick()
    {
        if (_notesInInterval > 0)
        {
            _pendingSeconds += 10;
            _pendingNotes += _notesInInterval;
            _notesInInterval = 0;
        }
        if (_pendingSeconds >= 30 || _pendingNotes >= 30)
            FlushActivity();
    }

    private void FlushActivity()
    {
        if (_pendingSeconds <= 0 && _pendingNotes <= 0) return;
        var seconds = _pendingSeconds;
        var notes = _pendingNotes;
        _pendingSeconds = 0;
        _pendingNotes = 0;
        _activityFlushTask = RecordActivityAsync(seconds, notes);
    }

    private async Task FlushActivityAsync()
    {
        // 先等待之前（失焦/切页时）已经发起但可能还没写完的那笔记录，避免退出时丢数据
        var pending = _activityFlushTask;
        if (_pendingSeconds > 0 || _pendingNotes > 0)
        {
            var seconds = _pendingSeconds;
            var notes = _pendingNotes;
            _pendingSeconds = 0;
            _pendingNotes = 0;
            pending = RecordActivityAsync(seconds, notes);
            _activityFlushTask = pending;
        }
        if (pending is not null)
        {
            try { await pending; }
            catch { /* RecordActivityAsync 内部已记录日志 */ }
        }
    }

    private async Task RecordActivityAsync(int seconds, int notes)
    {
        try
        {
            await _practice.RecordPlayActivityAsync(seconds, notes);
            _events.RaiseStatsChanged();
        }
        catch (Exception ex)
        {
            _log.Error("记录演奏练习失败", ex);
        }
    }
}
