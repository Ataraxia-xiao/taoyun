using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Taoyun.App.Infrastructure;
using Taoyun.Application;
using Taoyun.Domain;

namespace Taoyun.App.ViewModels;

public sealed partial class NoteChipVm : ObservableObject
{
    public OcarinaNote Note { get; init; } = null!;
    public string Jianpu => Note.JianpuLabel;
    public string PitchName => Note.PitchName;
    public string DisplayName => Note.DisplayName;
    public string Tooltip => $"{Note.FullName} · 按住 {Note.ClosedCount} 个孔";

    [ObservableProperty] private bool isSelected;
}

public sealed partial class FingeringViewModel : ObservableObject, IPageViewModel
{
    private readonly PracticeService _practice;
    private readonly PlaybackService _playback;
    private readonly AppEvents _events;
    private readonly IAppLogger _log;

    [ObservableProperty] private ulong closedMask;
    [ObservableProperty] private string currentNoteTitle = "—";
    [ObservableProperty] private string currentNoteSub = "";
    [ObservableProperty] private string statusText = "";
    [ObservableProperty] private bool isStandardFingering;
    [ObservableProperty] private bool isChallengeActive;
    [ObservableProperty] private string challengePrompt = "";
    [ObservableProperty] private string challengePromptSub = "";
    [ObservableProperty] private string challengeFeedback = "";
    [ObservableProperty] private int challengeCount;
    [ObservableProperty] private int challengeStreak;
    [ObservableProperty] private string challengeSummary = "";
    [ObservableProperty] private bool hasChallengeSummary;
    [ObservableProperty] private int activeHoleIndex = -1;
    [ObservableProperty] private bool isAnimating;
    [ObservableProperty] private string animateButtonText = "▶ 指法动画";

    public ObservableCollection<NoteChipVm> NoteChips { get; } = new();

    private int _selectedNoteIndex = 2; // 默认中音 1（C5）
    private int? _challengeTarget;
    private ulong? _lastJudgedMask;
    private readonly Stopwatch _promptWatch = new();
    private CancellationTokenSource? _previewCts;
    private CancellationTokenSource? _animCts;

    public FingeringViewModel(PracticeService practice, PlaybackService playback, AppEvents events, IAppLogger log)
    {
        _practice = practice;
        _playback = playback;
        _events = events;
        _log = log;

        foreach (var note in FingeringChart.Notes)
            NoteChips.Add(new NoteChipVm { Note = note });
    }

    public Task InitializeAsync(object? arg)
    {
        CancelAnimation();
        IsChallengeActive = false;
        HasChallengeSummary = false;
        ChallengeFeedback = "点一下音孔可以切换「按住 / 放开」；也可以点「▶ 指法动画」跟着一步步盖孔";
        SetMask(FingeringChart.Get(_selectedNoteIndex).ClosedMask, play: false, judge: false);
        return Task.CompletedTask;
    }

    public Task OnNavigatedFromAsync()
    {
        CancelAnimation();
        IsChallengeActive = false;
        _previewCts?.Cancel();
        _playback.StopAll();
        return Task.CompletedTask;
    }

    private void SetMask(ulong mask, bool play, bool judge)
    {
        ClosedMask = mask;
        UpdateDetected(mask);
        if (play && FingeringChart.TryDetect(mask, out var detected))
            Preview(detected.Index);
        if (judge && IsChallengeActive)
            JudgeChallenge(mask);
    }

    private void UpdateDetected(ulong mask)
    {
        if (FingeringChart.TryDetect(mask, out var note))
        {
            IsStandardFingering = true;
            CurrentNoteTitle = note.DisplayName;
            CurrentNoteSub = $"{note.PitchName} · {note.Solfege}";
            StatusText = $"标准指法：按住 {note.ClosedCount} 个孔，放开 {note.OpenCount} 个孔";
            _selectedNoteIndex = note.Index;
            SetChipSelection(note.Index);
        }
        else
        {
            IsStandardFingering = false;
            CurrentNoteTitle = "非标准指法";
            CurrentNoteSub = $"当前按住 {FingeringChart.ClosedCount(mask)} 个孔";
            StatusText = "继续调整音孔，凑成标准指法";
            SetChipSelection(null);
        }
    }

    private void SetChipSelection(int? index)
    {
        foreach (var chip in NoteChips)
            chip.IsSelected = index is int i && chip.Note.Index == i;
    }

    /// <summary>由指法板的 HoleClicked 事件调用：切换某个音孔的开合。</summary>
    public void ToggleHole(Hole hole)
    {
        if (IsAnimating) return;
        var mask = FingeringChart.Toggle(ClosedMask, hole);
        SetMask(mask, play: true, judge: true);
    }

    [RelayCommand]
    private void SelectNote(object? parameter)
    {
        if (IsChallengeActive || parameter is not NoteChipVm chip) return;
        CancelAnimation();
        _selectedNoteIndex = chip.Note.Index;
        SetMask(chip.Note.ClosedMask, play: true, judge: false);
    }

    [RelayCommand]
    private void CloseAll()
    {
        CancelAnimation();
        SetMask(FingeringChart.AllClosedMask, play: true, judge: IsChallengeActive);
    }

    [RelayCommand]
    private void OpenAll()
    {
        CancelAnimation();
        SetMask(0UL, play: false, judge: IsChallengeActive);
    }

    [RelayCommand]
    private void PlayCurrent()
    {
        if (FingeringChart.TryDetect(ClosedMask, out var note))
            Preview(note.Index);
    }

    private void Preview(int noteIndex, int durationMs = 450)
    {
        _previewCts?.Cancel();
        _previewCts?.Dispose();
        var cts = new CancellationTokenSource();
        _previewCts = cts;
        _ = _playback.PlayNoteAsync(noteIndex, durationMs, cts.Token);
    }

    // ---------------- 指法动画演示 ----------------

    [RelayCommand]
    private async Task ToggleFingeringAnimation()
    {
        if (IsAnimating)
        {
            CancelAnimation();
            return;
        }
        if (IsChallengeActive) return;

        var note = FingeringChart.Get(_selectedNoteIndex);
        var holes = FingeringChart.Holes
            .Where(h => FingeringChart.IsClosed(note.ClosedMask, h.Hole))
            .Select(h => h.Hole)
            .ToList();

        var cts = new CancellationTokenSource();
        _animCts = cts;
        IsAnimating = true;
        AnimateButtonText = "⏹ 停止演示";
        try
        {
            // 演示过程中保持目标音标题不变，只逐步改变孔位（中间状态恰好撞上别的标准指法时也不切换标题）
            ActiveHoleIndex = -1;
            CurrentNoteTitle = note.DisplayName;
            CurrentNoteSub = $"{note.PitchName} · {note.Solfege}";
            IsStandardFingering = true;
            SetChipSelection(note.Index);
            ClosedMask = 0UL;
            StatusText = $"准备：{note.DisplayName} 要按住 {holes.Count} 个孔，跟着高亮逐个盖住";
            await Task.Delay(550, cts.Token);

            ulong mask = 0;
            for (var i = 0; i < holes.Count; i++)
            {
                cts.Token.ThrowIfCancellationRequested();
                var hole = holes[i];
                mask |= 1UL << (int)hole;
                ActiveHoleIndex = (int)hole;
                ClosedMask = mask;
                var info = FingeringChart.HoleInfoOf(hole);
                StatusText = $"第 {i + 1} / {holes.Count} 步：{info.ShortName} 按住（用指腹盖严，不要漏气）";
                await Task.Delay(380, cts.Token);
            }

            ActiveHoleIndex = -1;
            SetMask(note.ClosedMask, play: true, judge: false);
            StatusText = $"完成：{note.DisplayName}（{note.PitchName}）——按住金色呼吸圈标出的 {note.ClosedCount} 个孔，其余 {note.OpenCount} 个孔放开";
        }
        catch (OperationCanceledException)
        {
            // 停止演示
        }
        finally
        {
            cts.Dispose();
            if (_animCts == cts)
            {
                _animCts = null;
                IsAnimating = false;
                AnimateButtonText = "▶ 指法动画";
                ActiveHoleIndex = -1;
            }
        }
    }

    private void CancelAnimation()
    {
        var wasAnimating = IsAnimating;
        var cts = _animCts;
        _animCts = null;
        if (cts is not null)
        {
            try { cts.Cancel(); } catch { /* 忽略 */ }
        }
        if (!wasAnimating) return;
        IsAnimating = false;
        AnimateButtonText = "▶ 指法动画";
        ActiveHoleIndex = -1;
        SetMask(FingeringChart.Get(_selectedNoteIndex).ClosedMask, play: false, judge: false);
    }

    // ---------------- 指法挑战 ----------------

    [RelayCommand]
    private void StartChallenge()
    {
        CancelAnimation();
        IsChallengeActive = true;
        HasChallengeSummary = false;
        ChallengeCount = 0;
        ChallengeStreak = 0;
        ChallengeSummary = "";
        ChallengeFeedback = "点击音孔，把指法调整成目标音符";
        _challengeTarget = null;
        NextChallengePrompt();
    }

    [RelayCommand]
    private void StopChallenge()
    {
        IsChallengeActive = false;
        ChallengeSummary = $"本次答对 {ChallengeCount} 题 · 最高连对 {ChallengeStreak} 题";
        HasChallengeSummary = ChallengeCount > 0 || ChallengeStreak > 0;
        UpdateDetected(ClosedMask);
    }

    [RelayCommand]
    private void SkipChallenge()
    {
        if (!IsChallengeActive) return;
        ChallengeStreak = 0;
        ChallengeFeedback = "换一个音试试";
        NextChallengePrompt();
    }

    private void NextChallengePrompt()
    {
        int next;
        do { next = Random.Shared.Next(FingeringChart.NoteCount); }
        while (next == _challengeTarget);
        _challengeTarget = next;
        _lastJudgedMask = null;
        var note = FingeringChart.Get(next);
        ChallengePrompt = note.DisplayName;
        ChallengePromptSub = $"{note.PitchName} · {note.Solfege}";
        _promptWatch.Restart();
    }

    private void JudgeChallenge(ulong mask)
    {
        if (_challengeTarget is not int targetIndex) return;
        var target = FingeringChart.Get(targetIndex);

        if (mask == target.ClosedMask)
        {
            ChallengeCount++;
            ChallengeStreak++;
            ChallengeFeedback = $"✓ 正确！{target.DisplayName}（{target.PitchName}）";
            var elapsed = (int)Math.Clamp(_promptWatch.Elapsed.TotalSeconds, 0, 300);
            _promptWatch.Restart();
            NextChallengePrompt();
            _ = RecordAttemptAsync(target.Index, true, elapsed);
            return;
        }

        if (FingeringChart.TryDetect(mask, out var other))
        {
            if (_lastJudgedMask == mask) return;
            _lastJudgedMask = mask;
            ChallengeStreak = 0;
            ChallengeFeedback = $"✗ 这是「{other.DisplayName}」的指法，目标是「{target.DisplayName}」";
            var elapsed = (int)Math.Clamp(_promptWatch.Elapsed.TotalSeconds, 0, 300);
            _ = RecordAttemptAsync(target.Index, false, elapsed);
            return;
        }

        if (_lastJudgedMask != mask)
        {
            _lastJudgedMask = mask;
            ChallengeFeedback = "还不是标准指法，继续调整音孔";
        }
    }

    private async Task RecordAttemptAsync(int noteIndex, bool correct, int elapsedSeconds)
    {
        try
        {
            var unlocked = await _practice.RecordFingeringAttemptAsync(noteIndex, correct, elapsedSeconds);
            _events.RaiseStatsChanged();
            if (unlocked.Count > 0)
                ChallengeFeedback = $"🏅 解锁成就：{unlocked[0].Definition.Title}";
        }
        catch (Exception ex)
        {
            _log.Error("记录指法练习失败", ex);
        }
    }
}
