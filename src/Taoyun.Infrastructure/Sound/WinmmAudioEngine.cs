using System.Diagnostics;
using System.Runtime.InteropServices;
using Taoyun.Domain;

namespace Taoyun.Infrastructure.Sound;

/// <summary>
/// 基于 Windows winmm waveOut 的低延迟音频输出：4 × 256 帧 ≈ 23ms 缓冲，
/// 后台线程持续把 <see cref="OcarinaSynth"/> 的合成样本写入声卡；运行期间将系统定时器精度提高到 1ms，
/// 使演示演奏和节拍器的时值更准。无音频设备时静默降级（IsAvailable=false）。
/// </summary>
public sealed class WinmmAudioEngine : IOcarinaAudioEngine
{
    private const uint WaveMapper = 0xFFFFFFFF;
    private const uint CallbackNull = 0;
    private const uint WhdrDone = 0x00000001;
    private const int BufferFrames = 256;
    private const int BufferCount = 4;
    private static readonly int WaveHdrSize = Marshal.SizeOf<WaveHdr>();

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct WaveFormatEx
    {
        public ushort wFormatTag;
        public ushort nChannels;
        public uint nSamplesPerSec;
        public uint nAvgBytesPerSec;
        public ushort nBlockAlign;
        public ushort wBitsPerSample;
        public ushort cbSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveHdr
    {
        public IntPtr lpData;
        public uint dwBufferLength;
        public uint dwBytesRecorded;
        public IntPtr dwUser;
        public uint dwFlags;
        public uint dwLoops;
        public IntPtr lpNext;
        public IntPtr reserved;
    }

    [DllImport("winmm.dll")] private static extern uint waveOutGetNumDevs();
    [DllImport("winmm.dll")] private static extern int waveOutOpen(out IntPtr hwo, uint deviceId, ref WaveFormatEx format, IntPtr callback, IntPtr instance, uint flags);
    [DllImport("winmm.dll")] private static extern int waveOutPrepareHeader(IntPtr hwo, IntPtr header, int size);
    [DllImport("winmm.dll")] private static extern int waveOutWrite(IntPtr hwo, IntPtr header, int size);
    [DllImport("winmm.dll")] private static extern int waveOutReset(IntPtr hwo);
    [DllImport("winmm.dll")] private static extern int waveOutUnprepareHeader(IntPtr hwo, IntPtr header, int size);
    [DllImport("winmm.dll")] private static extern int waveOutClose(IntPtr hwo);
    [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint uPeriod);
    [DllImport("winmm.dll")] private static extern uint timeEndPeriod(uint uPeriod);

    private readonly OcarinaSynth _synth = new();
    private readonly IntPtr[] _data = new IntPtr[BufferCount];
    private readonly IntPtr[] _headers = new IntPtr[BufferCount];
    private readonly bool[] _prepared = new bool[BufferCount];
    private readonly bool[] _queued = new bool[BufferCount];
    private readonly double[] _queuedAtMs = new double[BufferCount];
    private readonly short[] _pcm = new short[BufferFrames];
    private readonly float[] _mix = new float[BufferFrames];
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private IntPtr _hwo = IntPtr.Zero;
    private Thread? _thread;
    private volatile bool _running;
    private int _disposed;
    private bool _timerPeriodRaised;

    public bool IsAvailable { get; private set; }

    public WinmmAudioEngine()
    {
        try
        {
            Start();
        }
        catch
        {
            IsAvailable = false;
            CleanupNative();
        }
    }

    private void Start()
    {
        if (waveOutGetNumDevs() == 0)
        {
            IsAvailable = false;
            return;
        }

        var format = new WaveFormatEx
        {
            wFormatTag = 1,
            nChannels = 1,
            nSamplesPerSec = OcarinaSynth.SampleRate,
            nAvgBytesPerSec = OcarinaSynth.SampleRate * 2,
            nBlockAlign = 2,
            wBitsPerSample = 16,
            cbSize = 0,
        };

        var openResult = waveOutOpen(out _hwo, WaveMapper, ref format, IntPtr.Zero, IntPtr.Zero, CallbackNull);
        if (openResult != 0 || _hwo == IntPtr.Zero)
        {
            IsAvailable = false;
            return;
        }

        var bytes = BufferFrames * 2;
        var zero = new byte[bytes];
        for (var i = 0; i < BufferCount; i++)
        {
            _data[i] = Marshal.AllocHGlobal(bytes);
            Marshal.Copy(zero, 0, _data[i], bytes);
            var hdr = new WaveHdr { lpData = _data[i], dwBufferLength = (uint)bytes };
            _headers[i] = Marshal.AllocHGlobal(WaveHdrSize);
            Marshal.StructureToPtr(hdr, _headers[i], false);
            if (waveOutPrepareHeader(_hwo, _headers[i], WaveHdrSize) != 0)
            {
                IsAvailable = false;
                CleanupNative();
                return;
            }
            _prepared[i] = true;
        }

        try
        {
            if (timeBeginPeriod(1) == 0) _timerPeriodRaised = true;
        }
        catch
        {
            // 定时器精度提升失败不影响音频输出
        }

        IsAvailable = true;
        _running = true;
        _thread = new Thread(AudioLoop)
        {
            IsBackground = true,
            Name = "TaoyunOcarinaAudio",
            Priority = ThreadPriority.Highest,
        };
        _thread.Start();
    }

    private void AudioLoop()
    {
        var bufferMs = BufferFrames * 1000.0 / OcarinaSynth.SampleRate;
        while (_running)
        {
            var wrote = false;
            for (var i = 0; i < BufferCount; i++)
            {
                if (_queued[i])
                {
                    // 缓冲至少播放到一定比例后才检查完成标记，避免读取到陈旧的 DONE 位
                    if (_clock.Elapsed.TotalMilliseconds - _queuedAtMs[i] < bufferMs * 0.6) continue;
                    var header = Marshal.PtrToStructure<WaveHdr>(_headers[i]);
                    if ((header.dwFlags & WhdrDone) == 0) continue;
                }

                _synth.Render(_mix);
                for (var j = 0; j < BufferFrames; j++)
                {
                    var sample = _mix[j];
                    _pcm[j] = (short)Math.Clamp((int)Math.Round(sample * 32767.0), -32768, 32767);
                }
                Marshal.Copy(_pcm, 0, _data[i], BufferFrames);
                var result = waveOutWrite(_hwo, _headers[i], WaveHdrSize);
                if (result == 0)
                {
                    _queued[i] = true;
                    _queuedAtMs[i] = _clock.Elapsed.TotalMilliseconds;
                    wrote = true;
                }
            }
            Thread.Sleep(wrote ? 1 : 2);
        }
    }

    public void SetVolume(double volume) => _synth.SetVolume(volume);

    public void SetTimbre(SoundTimbre timbre) => _synth.SetTimbre(timbre);

    public void NoteOn(int voiceId, int midiNote, double velocity = 1.0) => _synth.NoteOn(voiceId, midiNote, velocity);

    public void NoteOff(int voiceId) => _synth.NoteOff(voiceId);

    public void AllNotesOff() => _synth.AllNotesOff();

    public void PlayClick(bool accent) => _synth.PlayClick(accent);

    private void CleanupNative()
    {
        if (_timerPeriodRaised)
        {
            try { timeEndPeriod(1); } catch { /* 忽略定时器恢复失败 */ }
            _timerPeriodRaised = false;
        }
        if (_hwo != IntPtr.Zero)
        {
            waveOutReset(_hwo);
            for (var i = 0; i < BufferCount; i++)
            {
                if (_prepared[i] && _headers[i] != IntPtr.Zero)
                    waveOutUnprepareHeader(_hwo, _headers[i], WaveHdrSize);
                _prepared[i] = false;
            }
            waveOutClose(_hwo);
            _hwo = IntPtr.Zero;
        }
        for (var i = 0; i < BufferCount; i++)
        {
            if (_headers[i] != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(_headers[i]);
                _headers[i] = IntPtr.Zero;
            }
            if (_data[i] != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(_data[i]);
                _data[i] = IntPtr.Zero;
            }
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _running = false;
        try { _thread?.Join(600); } catch { /* 忽略线程收尾异常 */ }
        CleanupNative();
    }
}
