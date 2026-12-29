using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Taoyun.Domain;

namespace Taoyun.Infrastructure.Sound;

/// <summary>
/// 麦克风服务（真实陶笛输入）：
/// 1) waveIn 实时采集麦克风，YIN 识别单音音高并映射到 12 孔陶笛的 13 个自然音，稳定后触发 <see cref="NoteOn"/>、声音停下触发 <see cref="NoteOff"/>；
/// 2) 同一份采集流可以边听边录成 WAV，并可通过 MCI 回放录音。
/// 采集与识别跑在独立后台线程，事件也在该线程触发，界面层需自行 Dispatcher 切回 UI 线程。
/// </summary>
public sealed class MicrophoneService : IDisposable
{
    public const int SampleRate = 44100;
    private const int BufferFrames = 2048;          // ≈46ms
    private const int BufferCount = 4;
    private const uint WaveMapper = 0xFFFFFFFF;
    private const uint WhdrDone = 0x00000001;
    private const uint WhdrPrepared = 0x00000002;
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

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WaveInCaps
    {
        public ushort wMid;
        public ushort wPid;
        public uint vDriverVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szPname;
        public uint dwFormats;
        public ushort wChannels;
        public ushort wReserved1;
    }

    /// <summary>录音输入设备（麦克风）。DeviceId 可直接传给 <see cref="SetListening(bool, int, out string?)"/>。</summary>
    public sealed record MicDeviceInfo(int DeviceId, string Name);

    [DllImport("winmm.dll")] private static extern uint waveInGetNumDevs();
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] private static extern int waveInGetDevCapsW(UIntPtr deviceId, out WaveInCaps caps, uint size);
    [DllImport("winmm.dll")] private static extern int waveInOpen(out IntPtr hwi, uint deviceId, ref WaveFormatEx format, IntPtr callback, IntPtr instance, uint flags);
    [DllImport("winmm.dll")] private static extern int waveInPrepareHeader(IntPtr hwi, IntPtr header, int size);
    [DllImport("winmm.dll")] private static extern int waveInUnprepareHeader(IntPtr hwi, IntPtr header, int size);
    [DllImport("winmm.dll")] private static extern int waveInAddBuffer(IntPtr hwi, IntPtr header, int size);
    [DllImport("winmm.dll")] private static extern int waveInStart(IntPtr hwi);
    [DllImport("winmm.dll")] private static extern int waveInStop(IntPtr hwi);
    [DllImport("winmm.dll")] private static extern int waveInReset(IntPtr hwi);
    [DllImport("winmm.dll")] private static extern int waveInClose(IntPtr hwi);
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] private static extern int mciSendString(string command, StringBuilder? ret, int retLen, IntPtr hwnd);
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] private static extern bool mciGetErrorString(int error, StringBuilder buffer, int length);

    /// <summary>识别到一个稳定的陶笛音（note.Index：0..12）。同音持续吹响只触发一次，停一下再吹才会再次触发。</summary>
    public event Action<int>? NoteOn;
    /// <summary>声音停止（静音约 90ms 后触发一次）。</summary>
    public event Action? NoteOff;
    /// <summary>音量包络（0..1，约 10 次/秒）。</summary>
    public event Action<double>? LevelChanged;
    /// <summary>每帧实时音高分析（基频 Hz、置信度）；没识别到时基频为 0。</summary>
    public event Action<double, double>? Analyzed;
    /// <summary>检测到一次新的吹气/发声起音（只看音量，不要求音高正确，用于宽松跟吹模式）。</summary>
    public event Action? SoundOnset;

    private readonly object _gate = new();
    private readonly object _wavLock = new();

    private IntPtr _hwi = IntPtr.Zero;
    private IntPtr[] _data = Array.Empty<IntPtr>();
    private IntPtr[] _hdr = Array.Empty<IntPtr>();
    private Thread? _thread;
    private volatile bool _running;
    private bool _listenRequested;
    private bool _recordRequested;
    private int _deviceId = -1;
    private int _disposed;

    // 音频线程专用缓冲
    private readonly short[] _shortBuf = new short[BufferFrames];
    private readonly byte[] _byteBuf = new byte[BufferFrames * 2];
    private readonly float[] _window = new float[BufferFrames * 2];
    private int _windowBuffers;
    private int _levelCounter;
    private bool _soundArmed = true;

    // 音高稳定判定（音频线程专用，内部自带状态）
    private readonly OcarinaPitchTracker _tracker = new();

    // 录音状态
    private FileStream? _wavStream;
    private long _wavDataBytes;
    private string? _recordPath;

    // 播放别名
    private const string PlayAlias = "taoyunplay";
    private readonly object _playLock = new();

    public MicrophoneService()
    {
        _tracker.NoteOn += index =>
        {
            try { NoteOn?.Invoke(index); } catch { /* 忽略订阅异常 */ }
        };
        _tracker.NoteOff += () =>
        {
            try { NoteOff?.Invoke(); } catch { /* 忽略订阅异常 */ }
        };
        _tracker.Analyzed += (freq, conf) =>
        {
            try { Analyzed?.Invoke(freq, conf); } catch { /* 忽略订阅异常 */ }
        };
    }

    public bool IsListening
    {
        get { lock (_gate) return _listenRequested; }
    }

    public bool IsCapturing
    {
        get { lock (_gate) return _hwi != IntPtr.Zero; }
    }

    public bool IsRecording
    {
        get { lock (_wavLock) return _wavStream is not null; }
    }

    // ---------------- 麦克风听音 ----------------

    /// <summary>枚举本机所有录音输入设备（麦克风）。</summary>
    public static IReadOnlyList<MicDeviceInfo> ListInputDevices()
    {
        var list = new List<MicDeviceInfo>();
        try
        {
            var count = (int)waveInGetNumDevs();
            for (var i = 0; i < count; i++)
            {
                if (waveInGetDevCapsW(new UIntPtr((uint)i), out var caps, (uint)Marshal.SizeOf<WaveInCaps>()) != 0) continue;
                var name = caps.szPname?.Trim();
                if (string.IsNullOrEmpty(name)) name = $"麦克风 {i + 1}";
                list.Add(new MicDeviceInfo(i, name));
            }
        }
        catch
        {
            // 忽略枚举失败
        }
        return list;
    }

    public bool SetListening(bool on, out string? error) => SetListening(on, -1, out error);

    /// <summary>未采集时预先选择要使用的录音设备（-1 = 系统默认）；正在听音/录音时请改用 <see cref="SetListening(bool, int, out string?)"/>。</summary>
    public bool SetPreferredDevice(int deviceId)
    {
        lock (_gate)
        {
            if (_hwi != IntPtr.Zero) return false;
            _deviceId = deviceId;
            return true;
        }
    }

    /// <param name="deviceId">录音设备号；-1 表示系统默认麦克风（WAVE_MAPPER）。</param>
    public bool SetListening(bool on, int deviceId, out string? error)
    {
        error = null;
        lock (_gate)
        {
            if (on)
            {
                if (deviceId != _deviceId && _hwi != IntPtr.Zero)
                {
                    // 切换设备：停掉旧设备重新打开（如果正在录音，录音流保持，电集短暂中断后继续）
                    StopCaptureLocked();
                }
                _deviceId = deviceId;
                _listenRequested = true;
                if (!EnsureCaptureLocked(out error))
                {
                    _listenRequested = false;
                    return false;
                }
                return true;
            }

            _listenRequested = false;
            if (!_recordRequested) StopCaptureLocked();
            return true;
        }
    }

    private bool EnsureCaptureLocked(out string? error)
    {
        error = null;
        if (_hwi != IntPtr.Zero) return true;

        if (waveInGetNumDevs() == 0)
        {
            error = "没有检测到麦克风设备。请接上麦克风（或带麦克风的耳机）后再试。";
            return false;
        }

        var format = new WaveFormatEx
        {
            wFormatTag = 1,
            nChannels = 1,
            nSamplesPerSec = SampleRate,
            nAvgBytesPerSec = SampleRate * 2,
            nBlockAlign = 2,
            wBitsPerSample = 16,
            cbSize = 0,
        };

        var openDevice = _deviceId >= 0 ? (uint)_deviceId : WaveMapper;
        var result = waveInOpen(out _hwi, openDevice, ref format, IntPtr.Zero, IntPtr.Zero, 0);
        if (result != 0 || _hwi == IntPtr.Zero)
        {
            _hwi = IntPtr.Zero;
            error = DescribeWaveInError(result);
            return false;
        }

        try
        {
            _data = new IntPtr[BufferCount];
            _hdr = new IntPtr[BufferCount];
            var bytes = BufferFrames * 2;
            var zero = new byte[bytes];
            for (var i = 0; i < BufferCount; i++)
            {
                _data[i] = Marshal.AllocHGlobal(bytes);
                Marshal.Copy(zero, 0, _data[i], bytes);
                var header = new WaveHdr
                {
                    lpData = _data[i],
                    dwBufferLength = (uint)bytes,
                };
                _hdr[i] = Marshal.AllocHGlobal(WaveHdrSize);
                Marshal.StructureToPtr(header, _hdr[i], false);
                var prep = waveInPrepareHeader(_hwi, _hdr[i], WaveHdrSize);
                if (prep != 0) throw new InvalidOperationException($"waveInPrepareHeader 失败（错误码 {prep}）");
                var add = waveInAddBuffer(_hwi, _hdr[i], WaveHdrSize);
                if (add != 0) throw new InvalidOperationException($"waveInAddBuffer 失败（错误码 {add}）");
            }

            var start = waveInStart(_hwi);
            if (start != 0) throw new InvalidOperationException($"waveInStart 失败（错误码 {start}）");

            Array.Clear(_window);
            _windowBuffers = 0;
            _levelCounter = 0;
            _soundArmed = true;
            _tracker.Reset();

            _running = true;
            _thread = new Thread(CaptureLoop)
            {
                IsBackground = true,
                Name = "TaoyunMicCapture",
                Priority = ThreadPriority.AboveNormal,
            };
            _thread.Start();
            return true;
        }
        catch (Exception ex)
        {
            error = "无法启动麦克风采集：" + ex.Message + "。请检查麦克风是否被其他程序占用，以及系统隐私设置是否允许桌面应用使用麦克风。";
            StopCaptureLocked();
            return false;
        }
    }

    private void StopCaptureLocked()
    {
        _running = false;
        var thread = _thread;
        _thread = null;
        if (thread is not null && thread != Thread.CurrentThread)
        {
            try { thread.Join(1200); } catch { /* 忽略 */ }
        }

        if (_hwi == IntPtr.Zero) return;
        try { waveInStop(_hwi); } catch { /* 忽略 */ }
        try { waveInReset(_hwi); } catch { /* 忽略 */ }
        for (var i = 0; i < _hdr.Length; i++)
        {
            if (_hdr[i] != IntPtr.Zero)
            {
                try { waveInUnprepareHeader(_hwi, _hdr[i], WaveHdrSize); } catch { /* 忽略 */ }
                Marshal.FreeHGlobal(_hdr[i]);
            }
            if (_data[i] != IntPtr.Zero) Marshal.FreeHGlobal(_data[i]);
        }
        _hdr = Array.Empty<IntPtr>();
        _data = Array.Empty<IntPtr>();
        try { waveInClose(_hwi); } catch { /* 忽略 */ }
        _hwi = IntPtr.Zero;
    }

    private void CaptureLoop()
    {
        try
        {
            while (_running)
            {
                var any = false;
                for (var i = 0; i < _hdr.Length; i++)
                {
                    if (!_running) return;
                    var headerPtr = _hdr[i];
                    if (headerPtr == IntPtr.Zero) continue;
                    var hdr = Marshal.PtrToStructure<WaveHdr>(headerPtr);
                    if ((hdr.dwFlags & WhdrDone) == 0) continue;

                    any = true;
                    var bytes = (int)hdr.dwBytesRecorded;
                    if (bytes > BufferFrames * 2) bytes = BufferFrames * 2;
                    var count = bytes / 2;
                    if (count > 0)
                    {
                        Marshal.Copy(_data[i], _shortBuf, 0, count);
                        ProcessSamples(count, bytes);
                    }

                    // 只清 DONE 位，保留 PREPARED 位（否则 waveInAddBuffer 会返回参数错误 34，采集就停了）
                    hdr.dwFlags = WhdrPrepared;
                    hdr.dwBytesRecorded = 0;
                    Marshal.StructureToPtr(hdr, headerPtr, false);
                    if (_running) waveInAddBuffer(_hwi, headerPtr, WaveHdrSize);
                }
                if (!any) Thread.Sleep(8);
            }
        }
        catch
        {
            // 采集线程异常时安静退出，由上层状态提示
            _running = false;
        }
    }

    private void ProcessSamples(int count, int bytes)
    {
        // 1) 录音写文件
        lock (_wavLock)
        {
            if (_wavStream is not null)
            {
                Buffer.BlockCopy(_shortBuf, 0, _byteBuf, 0, Math.Min(bytes, _byteBuf.Length));
                try
                {
                    _wavStream.Write(_byteBuf, 0, bytes);
                    _wavDataBytes += bytes;
                }
                catch
                {
                    // 写盘失败不打断听音
                }
            }
        }

        // 2) 音量
        double sumSq = 0;
        for (var i = 0; i < count; i++)
        {
            var v = _shortBuf[i] / 32768.0;
            sumSq += v * v;
        }
        var rms = Math.Sqrt(sumSq / Math.Max(1, count));

        // 吹气起音检测（只看音量包络）：超过阈值触发一次，回落后重新待命
        if (_soundArmed && rms > 0.0035)
        {
            _soundArmed = false;
            try { SoundOnset?.Invoke(); } catch { /* 忽略订阅异常 */ }
        }
        else if (!_soundArmed && rms < 0.0015)
        {
            _soundArmed = true;
        }

        if (++_levelCounter >= 2)
        {
            _levelCounter = 0;
            // 分贝刻度：-60dB→0，-15dB→1，麦克风阵列原始输入较轻也能看到音量条跳动
            var level = Math.Clamp((20 * Math.Log10(rms + 1e-9) + 60) / 45, 0, 1);
            try { LevelChanged?.Invoke(level); } catch { /* 忽略订阅异常 */ }
        }

        // 3) 滚动 4096 窗（93ms @44.1k）直接做基频识别（不做降采样，高音区精度更高）
        var bufferLen = BufferFrames;
        Array.Copy(_window, bufferLen, _window, 0, bufferLen);
        for (var i = 0; i < bufferLen; i++)
            _window[bufferLen + i] = i < count ? _shortBuf[i] / 32768f : 0f;
        if (++_windowBuffers < 2) return;

        _tracker.PushFrame(_window, SampleRate, rms);
    }

    private static string DescribeWaveInError(int code) => code switch
    {
        2 => "声卡不支持当前录音格式。",
        4 => "无法访问麦克风：可能被其他程序占用，或系统隐私设置禁止了麦克风（设置 → 隐私和安全性 → 麦克风 → 允许桌面应用访问）。",
        5 => "麦克风设备无法打开。",
        32 => "没有可用的录音驱动。",
        _ => $"无法打开麦克风（错误码 {code}）。请检查麦克风是否插好、是否被其他程序占用，以及系统是否允许本应用使用麦克风。",
    };

    // ---------------- 录音到 WAV ----------------

    public bool StartRecording(string wavPath, out string? error)
    {
        error = null;
        lock (_wavLock)
        {
            if (_wavStream is not null)
            {
                error = "当前已经在录音了。";
                return false;
            }
            try
            {
                var dir = Path.GetDirectoryName(wavPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var fs = new FileStream(wavPath, FileMode.Create, FileAccess.ReadWrite, FileShare.Read);
                WriteWavHeader(fs, 0);
                _wavStream = fs;
                _wavDataBytes = 0;
                _recordPath = wavPath;
            }
            catch (Exception ex)
            {
                error = "无法创建录音文件：" + ex.Message;
                return false;
            }
        }

        lock (_gate)
        {
            _recordRequested = true;
            if (!EnsureCaptureLocked(out error))
            {
                _recordRequested = false;
                lock (_wavLock) CloseWavLocked();
                return false;
            }
        }
        return true;
    }

    public string? StopRecording(out string? error)
    {
        error = null;
        string? path;
        lock (_wavLock)
        {
            if (_wavStream is null)
            {
                error = "当前没有在录音。";
                return null;
            }
            path = _recordPath;
            CloseWavLocked();
        }

        lock (_gate)
        {
            _recordRequested = false;
            if (!_listenRequested) StopCaptureLocked();
        }
        return path;
    }

    private void CloseWavLocked()
    {
        var fs = _wavStream;
        if (fs is null) return;
        _wavStream = null;
        try
        {
            fs.Seek(0, SeekOrigin.Begin);
            WriteWavHeader(fs, _wavDataBytes);
            fs.Flush();
        }
        catch
        {
            // 忽略收尾错误
        }
        finally
        {
            try { fs.Dispose(); } catch { /* 忽略 */ }
        }
        _recordPath = null;
    }

    private static void WriteWavHeader(Stream stream, long dataBytes)
    {
        var dataSize = (uint)Math.Clamp(dataBytes, 0, uint.MaxValue - 64);
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);
        writer.Write(Encoding.ASCII.GetBytes("RIFF"));
        writer.Write(36 + dataSize);
        writer.Write(Encoding.ASCII.GetBytes("WAVE"));
        writer.Write(Encoding.ASCII.GetBytes("fmt "));
        writer.Write(16);                       // fmt chunk size
        writer.Write((short)1);                 // PCM
        writer.Write((short)1);                 // mono
        writer.Write(SampleRate);               // sample rate
        writer.Write(SampleRate * 2);           // byte rate
        writer.Write((short)2);                 // block align
        writer.Write((short)16);                // bits per sample
        writer.Write(Encoding.ASCII.GetBytes("data"));
        writer.Write(dataSize);
    }

    // ---------------- 录音回放（MCI） ----------------

    public bool PlayWav(string path, out string? error)
    {
        error = null;
        if (!File.Exists(path))
        {
            error = "录音文件不存在。";
            return false;
        }
        lock (_playLock)
        {
            StopWavLocked();
            var full = Path.GetFullPath(path);
            var sb = new StringBuilder(256);
            var rc = mciSendString($"open \"{full}\" type waveaudio alias {PlayAlias}", null, 0, IntPtr.Zero);
            if (rc != 0)
            {
                error = "无法打开录音文件：" + DescribeMciError(rc);
                return false;
            }
            rc = mciSendString($"play {PlayAlias}", null, 0, IntPtr.Zero);
            if (rc != 0)
            {
                error = "无法播放录音：" + DescribeMciError(rc);
                StopWavLocked();
                return false;
            }
            return true;
        }
    }

    public bool IsWavPlaying()
    {
        lock (_playLock)
        {
            var sb = new StringBuilder(64);
            var rc = mciSendString($"status {PlayAlias} mode", sb, sb.Capacity, IntPtr.Zero);
            if (rc != 0) return false;
            return sb.ToString().Trim().Equals("playing", StringComparison.OrdinalIgnoreCase);
        }
    }

    public void StopWavPlayback()
    {
        lock (_playLock) StopWavLocked();
    }

    private static void StopWavLocked()
    {
        mciSendString($"stop {PlayAlias}", null, 0, IntPtr.Zero);
        mciSendString($"close {PlayAlias}", null, 0, IntPtr.Zero);
    }

    private static string DescribeMciError(int code)
    {
        var sb = new StringBuilder(256);
        try
        {
            if (mciGetErrorString(code, sb, sb.Capacity) && sb.Length > 0)
                return sb.ToString();
        }
        catch
        {
            // 忽略
        }
        return $"错误码 {code}";
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        lock (_wavLock) CloseWavLocked();
        lock (_playLock) StopWavLocked();
        lock (_gate)
        {
            _listenRequested = false;
            _recordRequested = false;
            StopCaptureLocked();
        }
    }
}
