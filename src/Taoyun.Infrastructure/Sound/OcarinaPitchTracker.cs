using Taoyun.Domain;

namespace Taoyun.Infrastructure.Sound;

/// <summary>
/// 把连续的单音帧（建议 22050Hz、2048 点）转成稳定的陶笛音事件：
/// 连续 2 帧识别为同一音才触发一次 <see cref="NoteOn"/>（避免噪声抖动误触发）；
/// 连续 2 帧无声/不成音触发一次 <see cref="NoteOff"/>；停顿后再吹同一个音会再次触发 <see cref="NoteOn"/>。
/// </summary>
public sealed class OcarinaPitchTracker
{
    private int _candidate = -1;
    private int _candidateFrames;
    private int _activeNote = -1;
    private int _silenceFrames;
    private double _activeAvg;
    private double _rearmLevel;
    private int _rearmFrames;
    private readonly double[] _freqBuf = new double[3];
    private int _freqPos;
    private int _freqCount;

    /// <summary>稳定识别到一个陶笛音（note.Index 0..12）。</summary>
    public event Action<int>? NoteOn;
    /// <summary>声音停止。</summary>
    public event Action? NoteOff;
    /// <summary>每帧分析结果（基频 Hz、置信度 0..1）；没识别到音高时基频为 0。</summary>
    public event Action<double, double>? Analyzed;

    public int ActiveNote => _activeNote;

    /// <param name="currentRms">当前 46ms 采集块的实际音量；不传则用分析窗口估算。</param>
    public void PushFrame(float[] samples, int sampleRate, double currentRms = -1)
    {
        var result = PitchDetector.Analyze(samples, sampleRate);

        // 连续 3 帧频率取中值，抹平单帧抖动，临时跑音不会跳到相邻音上
        double analyzedFreq = 0;
        var smoothed = 0.0;
        if (result.HasPitch && result.Confidence >= 0.50)
        {
            _freqBuf[_freqPos] = result.Frequency;
            _freqPos = (_freqPos + 1) % _freqBuf.Length;
            if (_freqCount < _freqBuf.Length) _freqCount++;
            smoothed = Median(_freqBuf, _freqCount);
            analyzedFreq = smoothed;
        }
        else
        {
            _freqCount = 0;
            _freqPos = 0;
        }
        Analyzed?.Invoke(analyzedFreq, result.Confidence);

        var noteIndex = -1;
        if (result.HasPitch && result.Confidence >= 0.55)
            noteIndex = MapToOcarinaIndex(smoothed);

        var level = currentRms >= 0 ? currentRms : ComputeRms(samples);

        // 吐音/断气检测：正在响一个音时，如果音量明显回落，就认为这个音结束，
        // 这样同一个音连续重复（如《小星星》的 1 1 5 5 6 6）也能重新触发。
        if (_activeNote >= 0)
        {
            if (_activeAvg > 0 && level < _activeAvg * 0.35)
            {
                _rearmLevel = _activeAvg * 0.55; // 重新吹响时音量要回升到这个程度才算新音，避免衰减尾巴误触发
                _rearmFrames = 4;
                _activeNote = -1;
                _activeAvg = 0;
                _candidate = -1;
                _candidateFrames = 0;
                _silenceFrames = 1;
                NoteOff?.Invoke();
                return; // 这一帧是吐音/断气的瞬间，不用它来触发新音
            }
            _activeAvg = _activeAvg <= 0 ? level : _activeAvg * 0.85 + level * 0.15;
        }

        if (_rearmFrames > 0)
        {
            if (level >= _rearmLevel)
            {
                _rearmFrames = 0;
                _rearmLevel = 0;
            }
            else
            {
                _rearmFrames--;
                if (_rearmFrames <= 0)
                {
                    _rearmLevel = 0;
                }
                else
                {
                    _candidate = -1;
                    _candidateFrames = 0;
                    _silenceFrames++;
                    return;
                }
            }
        }

        if (noteIndex >= 0)
        {
            _silenceFrames = 0;
            if (noteIndex == _candidate) _candidateFrames++;
            else { _candidate = noteIndex; _candidateFrames = 1; }

            if (_candidateFrames >= 2 && _activeNote != noteIndex)
            {
                _activeNote = noteIndex;
                _activeAvg = level;
                NoteOn?.Invoke(noteIndex);
            }
        }
        else
        {
            _candidate = -1;
            _candidateFrames = 0;
            _silenceFrames++;
            if (_silenceFrames >= 2 && _activeNote >= 0)
            {
                _activeNote = -1;
                _activeAvg = 0;
                NoteOff?.Invoke();
            }
        }
    }

    private static double Median(double[] buffer, int count)
    {
        if (count <= 0) return 0;
        if (count == 1) return buffer[0];
        if (count == 2) return 0.5 * (buffer[0] + buffer[1]);
        var a = buffer[0];
        var b = buffer[1];
        var c = buffer[2];
        if (a > b) (a, b) = (b, a);
        if (b > c) (b, c) = (c, b);
        if (a > b) (a, b) = (b, a);
        return b;
    }

    private static double ComputeRms(float[] samples)
    {
        double sum = 0;
        for (var i = 0; i < samples.Length; i++) sum += samples[i] * samples[i];
        return Math.Sqrt(sum / Math.Max(1, samples.Length));
    }

    public void Reset()
    {
        _candidate = -1;
        _candidateFrames = 0;
        _activeNote = -1;
        _silenceFrames = 0;
        _activeAvg = 0;
        _rearmLevel = 0;
        _rearmFrames = 0;
        _freqPos = 0;
        _freqCount = 0;
    }

    /// <summary>把识别到的基频对应到 12 孔陶笛的 13 个自然音；允许 ±110 音分（新手吹跑调也能跟上，演奏曲目时吹错音仍会被识别成相邻的错音），超出音域视为没吹准（返回 -1）。</summary>
    public static int MapToOcarinaIndex(double frequency)
    {
        var bestIndex = -1;
        var bestCents = double.MaxValue;
        foreach (var note in FingeringChart.Notes)
        {
            var f = FingeringChart.MidiToFrequency(note.Midi);
            var cents = Math.Abs(1200.0 * Math.Log2(frequency / f));
            if (cents < bestCents)
            {
                bestCents = cents;
                bestIndex = note.Index;
            }
        }
        return bestCents <= 110 ? bestIndex : -1;
    }
}
