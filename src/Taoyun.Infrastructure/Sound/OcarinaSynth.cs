using Taoyun.Domain;

namespace Taoyun.Infrastructure.Sound;

/// <summary>
/// 陶笛音色合成器（纯 DSP、零依赖）：正弦基波 + 少量谐波 + 低通气息噪声 + 轻颤音 + 柔和起音，
/// 模拟陶笛近似 "正弦波 + 气声" 的音色。
/// 音准严格按十二平均律（A4 = 440 Hz）计算，起音音高偏差控制在 7 音分以内并迅速回准，
/// 颤音幅度约 ±2 音分，保证示范/节拍器声音"准且稳"。
/// 同一发声单元在收音状态下再次 NoteOn 会用极短淡出衔接后重新起音，同音反复也能清晰分开。
/// 所有操作线程安全，<see cref="Render"/> 在音频线程按块调用。
/// </summary>
public sealed class OcarinaSynth
{
    public const int SampleRate = 44100;
    /// <summary>最大同时发声数：满足按键 13 音 + 示范/试听声部 + 回放每音独立声部。</summary>
    public const int MaxVoices = 48;
    private const double TwoPi = Math.PI * 2.0;
    private const double RetriggerFadeSeconds = 0.005;

    private sealed class Voice
    {
        public bool Active;
        public bool Releasing;
        public int Midi;
        public double Phase;
        public double AgeSeconds;
        public float Envelope;
        public float Velocity;
        public bool Retriggering;
        public int PendingMidi;
        public float PendingVelocity;
    }

    private sealed class TimbreParams
    {
        public double H2;
        public double H3;
        public double H4;
        public double H5;
        public double Breath;
        public double VibRate;
        public double VibDepth;
        public double Attack;
        public double Release;
        public double Scoop;
        public double ScoopTau;
        public double Chiff;
        public double Warmth;
    }

    private static readonly TimbreParams OcarinaParams = new()
    {
        H2 = 0.19, H3 = 0.06, H4 = 0.02, H5 = 0.006, Breath = 0.022,
        VibRate = 5.0, VibDepth = 0.0012, Attack = 0.020, Release = 0.080,
        Scoop = 0.004, ScoopTau = 0.012, Chiff = 2.4, Warmth = 0.06,
    };

    private static readonly TimbreParams EtherealParams = new()
    {
        H2 = 0.08, H3 = 0.02, H4 = 0.004, H5 = 0.00, Breath = 0.012,
        VibRate = 4.6, VibDepth = 0.0018, Attack = 0.045, Release = 0.220,
        Scoop = 0.003, ScoopTau = 0.014, Chiff = 1.4, Warmth = 0.03,
    };

    private static readonly TimbreParams BrightParams = new()
    {
        H2 = 0.30, H3 = 0.14, H4 = 0.045, H5 = 0.012, Breath = 0.018,
        VibRate = 5.6, VibDepth = 0.0010, Attack = 0.014, Release = 0.060,
        Scoop = 0.004, ScoopTau = 0.010, Chiff = 2.8, Warmth = 0.09,
    };

    private readonly object _gate = new();
    private readonly Voice[] _voices = new Voice[MaxVoices];
    private readonly Random _rng = new(20261227);
    private double _noiseFilter;
    private double _masterVolume = 0.8;
    private SoundTimbre _timbre = SoundTimbre.Ocarina;

    // 节拍器点击音
    private bool _clickActive;
    private double _clickAge;
    private double _clickFreq;
    private double _clickGain;

    public OcarinaSynth()
    {
        for (var i = 0; i < MaxVoices; i++) _voices[i] = new Voice();
    }

    public double MasterVolume
    {
        get { lock (_gate) return _masterVolume; }
    }

    public SoundTimbre Timbre
    {
        get { lock (_gate) return _timbre; }
    }

    public bool HasActiveVoices
    {
        get
        {
            lock (_gate)
            {
                if (_clickActive) return true;
                for (var i = 0; i < MaxVoices; i++)
                    if (_voices[i].Active) return true;
                return false;
            }
        }
    }

    public void SetVolume(double volume)
    {
        lock (_gate) _masterVolume = Math.Clamp(volume, 0.0, 1.0);
    }

    public void SetTimbre(SoundTimbre timbre)
    {
        lock (_gate) _timbre = timbre;
    }

    public void NoteOn(int voiceId, int midi, double velocity = 1.0)
    {
        if (voiceId < 0 || voiceId >= MaxVoices) return;
        var clampedMidi = Math.Clamp(midi, 24, 108);
        var vel = (float)Math.Clamp(velocity, 0.0, 1.5);
        lock (_gate)
        {
            var v = _voices[voiceId];
            if (!v.Active)
            {
                v.Active = true;
                v.Releasing = false;
                v.Retriggering = false;
                v.Envelope = 0f;
                v.Phase = 0.0;
                v.AgeSeconds = 0.0;
                v.Midi = clampedMidi;
                v.Velocity = vel;
                return;
            }

            if (v.Retriggering)
            {
                // 淡出尚未完成就再次触发：直接更新目标音
                v.PendingMidi = clampedMidi;
                v.PendingVelocity = vel;
                return;
            }

            if (!v.Releasing && v.Midi == clampedMidi)
            {
                // 同一个音还在持续发声：只更新力度，不打断长音
                v.Velocity = vel;
                return;
            }

            // 正在收音（或换音）：极短淡出旧音后重新起音，让同音反复/切音清晰、不粘连也没爆音
            v.Retriggering = true;
            v.Releasing = false;
            v.PendingMidi = clampedMidi;
            v.PendingVelocity = vel;
        }
    }

    public void NoteOff(int voiceId)
    {
        if (voiceId < 0 || voiceId >= MaxVoices) return;
        lock (_gate)
        {
            var v = _voices[voiceId];
            if (!v.Active) return;
            if (v.Retriggering)
            {
                // 取消尚未起音的新音，只让旧音自然收尾
                v.Retriggering = false;
            }
            v.Releasing = true;
        }
    }

    public void AllNotesOff()
    {
        lock (_gate)
        {
            foreach (var v in _voices)
            {
                if (!v.Active) continue;
                v.Retriggering = false;
                v.Releasing = true;
            }
        }
    }

    public void PlayClick(bool accent)
    {
        lock (_gate)
        {
            _clickActive = true;
            _clickAge = 0;
            _clickFreq = accent ? 1760.0 : 1318.5;
            _clickGain = accent ? 0.42 : 0.26;
        }
    }

    /// <summary>渲染单声道浮点样本（-1..1），直接覆盖 <paramref name="buffer"/>。</summary>
    public void Render(Span<float> buffer)
    {
        buffer.Clear();
        lock (_gate)
        {
            var p = GetParams(_timbre);
            const double dt = 1.0 / SampleRate;
            var master = (float)(_masterVolume * 0.42);
            if (master <= 0f)
            {
                _clickActive = false;
                return;
            }

            for (var n = 0; n < buffer.Length; n++)
            {
                double mixed = 0.0;

                for (var vi = 0; vi < MaxVoices; vi++)
                {
                    var v = _voices[vi];
                    if (!v.Active) continue;

                    if (v.Retriggering)
                    {
                        v.Envelope -= (float)(dt / RetriggerFadeSeconds);
                        if (v.Envelope <= 0f)
                        {
                            // 旧音淡出完成：切到待起音音高，从零包络/相位重新起音
                            v.Envelope = 0f;
                            v.Midi = v.PendingMidi;
                            v.Velocity = v.PendingVelocity;
                            v.Phase = 0.0;
                            v.AgeSeconds = 0.0;
                            v.Retriggering = false;
                            v.Releasing = false;
                        }
                    }
                    else if (v.Releasing)
                    {
                        v.Envelope -= (float)(dt / p.Release);
                        if (v.Envelope <= 0f)
                        {
                            v.Envelope = 0f;
                            v.Active = false;
                            continue;
                        }
                    }
                    else
                    {
                        v.AgeSeconds += dt;
                        v.Envelope = Math.Min(1f, v.Envelope + (float)(dt / p.Attack));
                    }

                    var age = v.AgeSeconds;
                    var freq = 440.0 * Math.Pow(2.0, (v.Midi - 69) / 12.0);
                    // 极浅的起音校准（≤7 音分，十几毫秒内回到准音），保留吹奏感但不跑音
                    var scoop = 1.0 - p.Scoop * Math.Exp(-age / p.ScoopTau);
                    // 延迟进入的轻颤音（约 ±2 音分）
                    var vibRamp = Math.Clamp((age - 0.22) / 0.50, 0.0, 1.0);
                    var vibPhase = TwoPi * p.VibRate * age;
                    var vibrato = 1.0 + p.VibDepth * vibRamp * Math.Sin(vibPhase);
                    v.Phase += freq * scoop * vibrato / SampleRate;
                    if (v.Phase >= 1.0) v.Phase -= Math.Floor(v.Phase);

                    var ph = v.Phase * TwoPi;
                    // 谐波随气息逐渐打开，避免机械的固定电子音
                    var open = 1.0 + p.Warmth * (1.0 - Math.Exp(-age / 0.16));
                    var wave = Math.Sin(ph)
                               + p.H2 * open * Math.Sin(2.0 * ph)
                               + p.H3 * open * Math.Sin(3.0 * ph)
                               + p.H4 * open * Math.Sin(4.0 * ph)
                               + p.H5 * Math.Sin(5.0 * ph);

                    // 气息噪声（低通白噪声，起音瞬间更明显）
                    var white = _rng.NextDouble() * 2.0 - 1.0;
                    _noiseFilter += 0.22 * (white - _noiseFilter);
                    var noiseLevel = p.Breath * (1.0 + p.Chiff * Math.Exp(-age / 0.03));

                    var decay = 0.88 + 0.12 * Math.Exp(-age / 0.5);
                    // 随颤音轻微起伏的音量，听起来更像真实的气息而不是电子长音
                    var shimmer = 1.0 - 0.018 * vibRamp * (0.5 + 0.5 * Math.Sin(vibPhase + 0.7));
                    mixed += (wave * decay + _noiseFilter * noiseLevel) * v.Envelope * v.Velocity * shimmer;
                }

                if (_clickActive)
                {
                    mixed += Math.Sin(TwoPi * _clickFreq * _clickAge + 0.0) * _clickGain * Math.Exp(-_clickAge / 0.012);
                    _clickAge += dt;
                    if (_clickAge > 0.09) _clickActive = false;
                }

                buffer[n] = (float)Math.Tanh(mixed * master);
            }
        }
    }

    private static TimbreParams GetParams(SoundTimbre timbre) => timbre switch
    {
        SoundTimbre.Ethereal => EtherealParams,
        SoundTimbre.Bright => BrightParams,
        _ => OcarinaParams,
    };
}
