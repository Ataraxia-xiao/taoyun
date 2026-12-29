using System.Diagnostics;
using Taoyun.Domain;

namespace Taoyun.Application;

/// <summary>陶笛播放编排：单音试听、曲目示范演奏、节拍器，统一经由 <see cref="IOcarinaAudioEngine"/> 发声。</summary>
public sealed class PlaybackService : IDisposable
{
    public const int DemoVoice = 20;
    /// <summary>单音试听 / 音阶试听专用声部（与用户按键的 0..12 及示范声部隔离）。</summary>
    public const int PreviewVoice = 22;
    /// <summary>软件琴键录音回放的声部基址：每个音用 ReplayVoiceBase + noteIndex 独立发声，支持和弦/重叠音。</summary>
    public const int ReplayVoiceBase = 24;

    private readonly IOcarinaAudioEngine _engine;
    private double _volume = 0.8;
    private int _previewSequence;

    public PlaybackService(IOcarinaAudioEngine engine) => _engine = engine;

    public bool IsAudioAvailable => _engine.IsAvailable;

    public void SetVolume(double volume)
    {
        _volume = Math.Clamp(volume, 0, 1);
        _engine.SetVolume(_volume);
    }

    public void SetTimbre(SoundTimbre timbre) => _engine.SetTimbre(timbre);

    public void NoteOn(int noteIndex, int? voiceId = null)
    {
        if (FingeringChart.TryGetByIndex(noteIndex, out var note))
            _engine.NoteOn(voiceId ?? noteIndex, note.Midi);
    }

    public void NoteOff(int noteIndex, int? voiceId = null) => _engine.NoteOff(voiceId ?? noteIndex);

    public void NoteOnMidi(int voiceId, int midi) => _engine.NoteOn(voiceId, midi);

    public void NoteOffVoice(int voiceId) => _engine.NoteOff(voiceId);

    public void StopAll() => _engine.AllNotesOff();

    public void Click(bool accent) => _engine.PlayClick(accent);

    /// <summary>播放一个音并持续指定毫秒（用于指法页试听、示范）。
    /// 使用独立的 <see cref="PreviewVoice"/>：快速连点试听时，旧音的取消回调不会把新音掐断。</summary>
    public async Task PlayNoteAsync(int noteIndex, int durationMs = 500, CancellationToken ct = default)
    {
        if (!FingeringChart.TryGetByIndex(noteIndex, out var note)) return;
        var seq = Interlocked.Increment(ref _previewSequence);
        _engine.NoteOn(PreviewVoice, note.Midi);
        try
        {
            await Task.Delay(Math.Max(1, durationMs), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // 取消时也要保证收音（仅当没有更新的试听接管声部时）
        }
        finally
        {
            if (Volatile.Read(ref _previewSequence) == seq)
                _engine.NoteOff(PreviewVoice);
        }
    }

    /// <summary>依次播放一段音阶/旋律试听（基于绝对时间轴，不累计漂移，也不受取消竞争影响）。</summary>
    public async Task PlaySequenceAsync(IEnumerable<int> noteIndexes, int noteMs = 280, int gapMs = 40, CancellationToken ct = default)
    {
        var seq = Interlocked.Increment(ref _previewSequence);
        var sw = Stopwatch.StartNew();
        var offset = 0.0;
        try
        {
            foreach (var idx in noteIndexes)
            {
                ct.ThrowIfCancellationRequested();
                if (!FingeringChart.TryGetByIndex(idx, out var note)) continue;
                await DelayUntilAsync(sw, offset, ct).ConfigureAwait(false);
                _engine.NoteOn(PreviewVoice, note.Midi);
                try
                {
                    await DelayUntilAsync(sw, offset + Math.Max(1, noteMs), ct).ConfigureAwait(false);
                }
                finally
                {
                    if (Volatile.Read(ref _previewSequence) == seq)
                        _engine.NoteOff(PreviewVoice);
                }
                offset += Math.Max(1, noteMs) + Math.Max(0, gapMs);
            }
        }
        finally
        {
            if (Volatile.Read(ref _previewSequence) == seq)
                _engine.NoteOff(PreviewVoice);
        }
    }

    /// <summary>按当前速度完整演奏曲目（示范模式），每个音符开始时触发回调。</summary>
    public async Task PlaySongAsync(Song song, int bpm, Action<SongNote>? onNote = null, CancellationToken ct = default)
    {
        if (bpm <= 0) bpm = 80;
        var beatMs = 60000.0 / bpm;
        var sw = Stopwatch.StartNew();
        try
        {
            foreach (var note in song.Notes)
            {
                ct.ThrowIfCancellationRequested();
                await DelayUntilAsync(sw, note.StartBeat * beatMs, ct).ConfigureAwait(false);
                // 先把声音发出来，再通知界面，避免界面刷新拖慢音符起始时间
                if (!note.IsRest && note.Note is not null)
                    _engine.NoteOn(DemoVoice, note.Note.Midi);
                onNote?.Invoke(note);

                await DelayUntilAsync(sw, (note.StartBeat + note.Beats) * beatMs, ct).ConfigureAwait(false);
                if (!note.IsRest && note.Note is not null)
                    _engine.NoteOff(DemoVoice);
            }
        }
        finally
        {
            _engine.NoteOff(DemoVoice);
        }
    }

    /// <summary>
    /// 精确等待到 <paramref name="targetMs"/>（基于 <see cref="Stopwatch"/> 的绝对时间轴，不累计漂移，也不受整数毫秒截断影响）。
    /// 配合音频引擎的 1ms 定时器精度，时值误差约 1–2ms。
    /// </summary>
    public static async Task DelayUntilAsync(Stopwatch sw, double targetMs, CancellationToken ct)
    {
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var remaining = targetMs - sw.Elapsed.TotalMilliseconds;
            if (remaining <= 0.5) return;
            if (remaining > 4.0)
                await Task.Delay((int)Math.Min(remaining - 2.0, 25.0), ct).ConfigureAwait(false);
            else
                await Task.Delay(1, ct).ConfigureAwait(false);
        }
    }

    public void Dispose() => _engine.AllNotesOff();
}
