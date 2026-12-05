using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

// ======================================================================
// 谱面音频播放引擎
//
// vendored 纯 C# 解码器（NLayer 解 MP3，NVorbis 解 OGG）
//   → PCM（float 交错）→ 1× 直通，低倍速使用 WSOLA 保持音高或线性重采样
//   → 16-bit PCM → winmm waveOut 输出。
//
// 播放时钟：以 waveOut 已播放采样数为准（waveOutGetPosition），换成谱面时间，
//   播放与倍速控制用此时钟更新判定线。
//
// 结构：
//   IPcmSource            解码器适配层（Mp3PcmSource / OggPcmSource）
//   PcmStreamRenderer     PCM 流式渲染基类（输入窗口 + 输出位置）
//   WsolaStretcher        0.2–1.0x 变速不变调
//   ResampleStretcher     0.2–1.0x 变速变调
//   WaveOutSink           waveOut 输出 + 已播放位置
//   BeatmapAudio          对控件暴露的播放接口
//
// vendored 源码与许可证见 THIRD_PARTY_NOTICES.md。
// ======================================================================
namespace StutterPro
{
    /// <summary>解码后的 PCM 数据源（float 交错，范围约 [-1,1]）。</summary>
    interface IPcmSource : IDisposable
    {
        int SampleRate { get; }
        int Channels { get; }
        /// <summary>总帧数（帧 = 每声道采样数）；未知返回 -1。</summary>
        long TotalFrames { get; }
        /// <summary>读取最多 count 个交错采样；返回实际读取数，0 = EOF。</summary>
        int Read(float[] buffer, int offset, int count);
        /// <summary>跳到指定帧。</summary>
        void SeekToFrame(long frame);
    }

    /// <summary>
    /// NLayer（vendored，MIT）mp3 解码适配。
    /// 注意（G/T55，2026-10-29）：NLayer 原版“向后 seek”会破坏内部读缓冲（上游 issue #7/#38，
    /// 已回移 PR #51 修复到 MpegStreamReader）。本类再做一层兜底：解码异常绝不逃逸（否则会杀死
    /// waveOut 泵线程，造成永久静音 + UI 卡死）；解不了就向前重同步，最坏返回 0 让上层按 EOF 收尾。
    /// SeekToFrame 统一先回退约 0.37s 连续解码再丢弃，让解码器带着前帧状态走到目标位置。
    /// </summary>
    sealed class Mp3PcmSource : IPcmSource
    {
        const int WarmFrames = 16384;      // ≈0.37s@44.1k / 0.5s@32k：连续解码热身后再丢弃

        /// <summary>累计触发“解码失败→向前重同步”的次数（诊断/回归用；正常播放应为 0）。</summary>
        internal static int DecodeRecoveryCount;

        readonly NLayer.MpegFile _file;
        readonly int _channels;
        readonly float[] _discard;
        int _skipSamples;
        long _frame;               // 下一份输出数据对应的媒体帧号
        long _decodePosFrame;      // 解码器当前实际到达的帧号（跳过预热期间领先 _frame）
        bool _hasRead;

        public Mp3PcmSource(string path)
        {
            _file = new NLayer.MpegFile(path);
            _channels = Math.Max(1, _file.Channels);
            _discard = new float[4096 * _channels];
        }

        public int SampleRate { get { return _file.SampleRate; } }
        public int Channels { get { return _file.Channels; } }

        public long TotalFrames
        {
            get
            {
                try
                {
                    long bytes = _file.Length;                 // float 交错字节数
                    int ch = _file.Channels;
                    if (bytes <= 0 || ch <= 0) return -1;
                    return bytes / (4L * ch);
                }
                catch { return -1; }
            }
        }

        public int Read(float[] buffer, int offset, int count)
        {
            if (_skipSamples > 0)
            {
                while (_skipSamples > 0)
                {
                    int want = Math.Min(_skipSamples, _discard.Length);
                    int n = SafeRead(_discard, 0, want);
                    if (n <= 0) { _skipSamples = 0; break; }
                    _skipSamples -= n;
                    _decodePosFrame += n / _channels;
                }
            }
            int got = SafeRead(buffer, offset, count);
            if (got > 0)
            {
                _frame += got / _channels;
                _decodePosFrame += got / _channels;
                _hasRead = true;
            }
            return got;
        }

        static bool IsRecoverable(Exception ex)
        {
            return ex is IndexOutOfRangeException || ex is InvalidDataException ||
                   ex is ArgumentException || ex is NullReferenceException ||
                   ex is InvalidOperationException;
        }

        /// <summary>
        /// 解码读取 + 兜底重同步。任何可恢复异常都不再逃逸：向后 seek 损坏读缓冲时
        /// （上游 issue #7/#38），宁可跳一小段也不让 waveOut 泵线程死掉。
        /// </summary>
        int SafeRead(float[] buffer, int offset, int count)
        {
            try
            {
                return _file.ReadSamples(buffer, offset, count);
            }
            catch (Exception ex)
            {
                if (!IsRecoverable(ex)) throw;
                // 旧实现：回到 _frame 前约 1s 重解码，坏码流会在同一位置再次抛异常并逃逸（泵线程死亡）。
                // 新实现：向前重同步（全新 Position 会重置解码器状态），最多 3 次；仍失败按 EOF 返回。
                System.Threading.Interlocked.Increment(ref DecodeRecoveryCount);
                long baseFrame = _decodePosFrame;
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    long ahead = (attempt + 1L) * Math.Max(8192, SampleRate / 2);   // 0.19–0.5s/次
                    long target = baseFrame + ahead;
                    try
                    {
                        _file.Position = target * _channels * 4L;
                        _decodePosFrame = target;
                        _skipSamples = 0;
                        return _file.ReadSamples(buffer, offset, count);
                    }
                    catch (Exception ex2)
                    {
                        if (!IsRecoverable(ex2)) throw;
                    }
                }
                return 0;
            }
        }

        public void SeekToFrame(long frame)
        {
            if (frame < 0) frame = 0;
            long start = frame > WarmFrames ? frame - WarmFrames : 0;
            bool positioned;
            if (!(_hasRead == false && start == 0))
            {
                try { _file.Position = start * _channels * 4L; positioned = true; }
                catch { positioned = false; }
            }
            else
            {
                positioned = true;   // 首次从 0 开始，无需定位
            }
            if (!positioned)
            {
                // 定位失败（解码器读缓冲/位流状态不一致）：不要回退到文件头再长距离解码（会在泵线程
                // 锁内造成秒级阻塞/静音）；这里先按目标登记，由 SafeRead 的向前重同步恢复。
                start = frame;
            }
            _frame = start;
            _decodePosFrame = start;
            _skipSamples = positioned ? (int)((frame - start) * _channels) : 0;
        }

        public void Dispose()
        {
            _file.Dispose();
        }
    }

    /// <summary>NVorbis（vendored，Ms-PL v0.8.4）ogg 解码适配。</summary>
    sealed class OggPcmSource : IPcmSource
    {
        readonly NVorbis.VorbisReader _reader;

        public OggPcmSource(string path)
        {
            _reader = new NVorbis.VorbisReader(path);
        }

        public int SampleRate { get { return _reader.SampleRate; } }
        public int Channels { get { return _reader.Channels; } }

        public long TotalFrames
        {
            get
            {
                try
                {
                    long total = _reader.TotalSamples;
                    // NVorbis 对不可 seek 的流返回 long.MaxValue（“未知”），归一成 -1
                    if (total <= 0 || total >= long.MaxValue / 2) return -1;
                    return total;
                }
                catch { return -1; }
            }
        }

        public int Read(float[] buffer, int offset, int count)
        {
            return _reader.ReadSamples(buffer, offset, count);
        }

        public void SeekToFrame(long frame)
        {
            if (frame < 0) frame = 0;
            _reader.DecodedPosition = frame;
        }

        public void Dispose()
        {
            _reader.Dispose();
        }
    }

    /// <summary>
    /// PCM 流式渲染基类：维护一段可增长的输入窗口（按绝对帧号寻址），
    /// 子类实现时间伸缩/重采样；输出位置按“已输出帧 × 倍速”换算成媒体时间。
    /// </summary>
    abstract class PcmStreamRenderer : IDisposable
    {
        protected readonly IPcmSource Source;
        protected readonly int Channels;
        protected readonly int SampleRate;
        protected readonly long TotalFrames;
        protected readonly long StartFrame;

        protected float[] In;
        protected long InAbsFrame;
        protected int InFrames;
        protected bool Eof;

        protected PcmStreamRenderer(IPcmSource src, long startFrame)
        {
            Source = src;
            Channels = Math.Max(1, src.Channels);
            SampleRate = Math.Max(1, src.SampleRate);
            TotalFrames = src.TotalFrames;
            StartFrame = Math.Max(0, startFrame);
            InAbsFrame = StartFrame;
            // The chart can extend past the music. Keep its clock position while
            // seeking the decoder only as far as its last available frame.
            Source.SeekToFrame(TotalFrames > 0 ? Math.Min(StartFrame, TotalFrames) : StartFrame);
        }

        public int SourceChannels { get { return Channels; } }
        public int SourceRate { get { return SampleRate; } }

        /// <summary>播放倍速（0.2–1.0）。</summary>
        public abstract double Speed { get; }

        /// <summary>已输出的帧数。</summary>
        public abstract long OutputFrames { get; }

        /// <summary>起始媒体时间（ms）。</summary>
        public double StartMs { get { return StartFrame * 1000.0 / SampleRate; } }

        /// <summary>当前渲染到的媒体时间（ms）。</summary>
        public double PositionMs { get { return StartMs + OutputFrames * Speed * 1000.0 / SampleRate; } }

        /// <summary>本段媒体的总时长（ms；未知返回 -1）。</summary>
        public double TotalMs
        {
            get { return TotalFrames > 0 ? TotalFrames * 1000.0 / SampleRate : -1; }
        }

        /// <summary>解码源是否已经读到结尾。</summary>
        public bool SourceEof { get { return Eof; } }

        /// <summary>渲染输出是否已经越过媒体结尾（可以收工）。</summary>
        public bool IsExhausted
        {
            get
            {
                if (!Eof) return false;
                if (TotalFrames > 0) return PositionMs >= TotalMs - 1.0;
                // 未知总长（TotalFrames<=0）：读到 EOF 后再多渲染 250ms 静音收尾，避免无限输出
                double inputEndMs = (InAbsFrame + InFrames) * 1000.0 / SampleRate;
                return PositionMs >= inputEndMs + 250.0;
            }
        }

        /// <summary>渲染最多 frames 帧（交错）；返回 0 表示媒体已结束。</summary>
        public abstract int Read(float[] dst, int dstOffset, int frames);

        /// <summary>确保输入窗口覆盖绝对帧 [absFrame, absFrame+frames)。</summary>
        protected void EnsureInput(long absFrame, int frames)
        {
            if (absFrame < InAbsFrame) absFrame = InAbsFrame;    // 只向前读；回退由重建渲染器解决
            int needEnd = (int)(absFrame - InAbsFrame) + frames;
            if (needEnd <= InFrames) return;
            if (In == null) In = new float[8192 * Channels];

            // 丢掉窗口前段已用不到的数据（相关性搜索会回看少量帧）
            long keepFrom = absFrame - 8;
            if (keepFrom < InAbsFrame) keepFrom = InAbsFrame;
            int dropFrames = (int)(keepFrom - InAbsFrame);
            if (dropFrames > 4096)
            {
                int keepSamples = (InFrames - dropFrames) * Channels;
                if (keepSamples > 0) Array.Copy(In, dropFrames * Channels, In, 0, keepSamples);
                InAbsFrame += dropFrames;
                InFrames -= dropFrames;
            }

            int needFrames = (int)(absFrame - InAbsFrame) + frames;
            while (InFrames < needFrames && !Eof)
            {
                if ((InFrames + 8192) * Channels > In.Length)
                {
                    int newLen = Math.Max(In.Length * 2, (InFrames + 16384) * Channels);
                    float[] bigger = new float[newLen];
                    Array.Copy(In, 0, bigger, 0, InFrames * Channels);
                    In = bigger;
                }
                int got = Source.Read(In, InFrames * Channels, 4096 * Channels);
                if (got <= 0) { Eof = true; break; }
                InFrames += got / Channels;
            }
        }

        /// <summary>取绝对帧号 frame、声道 ch 的输入采样；越界返回 0。</summary>
        protected float At(long frame, int ch)
        {
            long idx = frame - InAbsFrame;
            if (idx < 0 || idx >= InFrames) return 0f;
            return In[idx * Channels + ch];
        }

        public virtual void Dispose()
        {
            // 解码源由 BeatmapAudio 统一持有/释放（换倍速时可能重建渲染器）
        }
    }

    /// <summary>1×：把解码源的交错采样直接写入输出缓冲，沿用谱面时钟及 EOF 收尾。</summary>
    sealed class DirectPcmRenderer : PcmStreamRenderer
    {
        long _outFrames;

        public DirectPcmRenderer(IPcmSource source, long startFrame) : base(source, startFrame) { }

        public override double Speed { get { return 1.0; } }
        public override long OutputFrames { get { return _outFrames; } }

        public override int Read(float[] dst, int dstOffset, int frames)
        {
            if (frames <= 0 || IsExhausted) return 0;
            int offset = dstOffset * Channels;
            int length = frames * Channels;
            int samples = 0;
            while (!Eof && samples < length)
            {
                int read = Source.Read(dst, offset + samples, length - samples);
                if (read <= 0)
                {
                    // With no input window, its empty range starts at the last decoded frame.
                    InAbsFrame = StartFrame + _outFrames + samples / Channels;
                    Eof = true;
                    break;
                }
                samples += read;
            }
            if (samples == 0 && IsExhausted) return 0;
            int completeSamples = samples / Channels * Channels;
            if (completeSamples < length)
                Array.Clear(dst, offset + completeSamples, length - completeSamples);
            _outFrames += frames;
            return frames;
        }
    }

    /// <summary>
    /// WSOLA 时间伸缩（勾选“倍速播放时保持音高”）：输出帧数 = 输入帧数 / speed，音高不变。
    /// 帧长 1024 帧、输出跳距 512 帧；每步在 ±32 帧内找与前一块尾部波形最相似的输入位置，
    /// 再做半帧线性交叠。0.2x 时会有轻微 artifacts（低延迟预览可接受）。
    /// </summary>
    sealed class WsolaStretcher : PcmStreamRenderer
    {
        const int FrameFrames = 1024;
        const int HopFrames = FrameFrames / 2;
        const int SearchFrames = 32;

        readonly double _speed;
        readonly float[] _prevTail;
        readonly float[] _hopBuf;
        int _hopUsed;
        long _outFrames;

        public WsolaStretcher(IPcmSource src, double speed, long startFrame)
            : base(src, startFrame)
        {
            _speed = ClampSpeed(speed);
            _prevTail = new float[HopFrames * Channels];
            _hopBuf = new float[HopFrames * Channels];
            _hopUsed = HopFrames;       // 初始“无缓存”
        }

        public override double Speed { get { return _speed; } }
        public override long OutputFrames { get { return _outFrames; } }

        public override int Read(float[] dst, int dstOffset, int frames)
        {
            if (frames <= 0) return 0;
            int produced = 0;
            while (produced < frames)
            {
                if (_hopUsed >= HopFrames)
                {
                    if (IsExhausted) break;
                    ProduceHop();
                    _hopUsed = 0;
                }
                int copy = Math.Min(HopFrames - _hopUsed, frames - produced);
                Array.Copy(_hopBuf, _hopUsed * Channels,
                           dst, (dstOffset + produced) * Channels, copy * Channels);
                _hopUsed += copy;
                produced += copy;
            }
            return produced;
        }

        void ProduceHop()
        {
            long nominal = StartFrame + (long)Math.Round(_outFrames * _speed);
            EnsureInput(Math.Max(InAbsFrame, nominal - SearchFrames), FrameFrames + 2 * SearchFrames);

            int bestOffset = 0;
            if (_outFrames > 0)
            {
                double bestScore = double.MinValue;
                for (int delta = -SearchFrames; delta <= SearchFrames; delta++)
                {
                    long cand = nominal + delta;
                    if (cand < InAbsFrame) continue;
                    double score = 0;
                    for (int i = 0; i < HopFrames; i++)
                        for (int ch = 0; ch < Channels; ch++)
                            score += At(cand + i, ch) * _prevTail[i * Channels + ch];
                    if (score > bestScore) { bestScore = score; bestOffset = delta; }
                }
            }

            long start = nominal + bestOffset;
            for (int i = 0; i < HopFrames; i++)
            {
                float w = i / (float)HopFrames;
                for (int ch = 0; ch < Channels; ch++)
                {
                    float cur = At(start + i, ch);
                    float v = _outFrames > 0 ? cur * w + _prevTail[i * Channels + ch] * (1f - w) : cur;
                    _hopBuf[i * Channels + ch] = v;
                }
            }
            for (int i = 0; i < HopFrames; i++)
                for (int ch = 0; ch < Channels; ch++)
                    _prevTail[i * Channels + ch] = At(start + HopFrames + i, ch);
            _outFrames += HopFrames;
        }

        internal static double ClampSpeed(double speed)
        {
            if (speed < 0.2) speed = 0.2;
            if (speed > 1.0) speed = 1.0;
            return speed;
        }
    }

    /// <summary>
    /// 线性重采样变速（不勾选“保持音高”：倍速下降时音高一起变低，像磁带慢放）。
    /// 输出第 j 帧 = 输入第 j×speed 帧（帧间线性插值）。
    /// </summary>
    sealed class ResampleStretcher : PcmStreamRenderer
    {
        readonly double _speed;
        long _outFrames;

        public ResampleStretcher(IPcmSource src, double speed, long startFrame)
            : base(src, startFrame)
        {
            _speed = WsolaStretcher.ClampSpeed(speed);
        }

        public override double Speed { get { return _speed; } }
        public override long OutputFrames { get { return _outFrames; } }

        public override int Read(float[] dst, int dstOffset, int frames)
        {
            if (frames <= 0) return 0;
            if (IsExhausted) return 0;
            long from = StartFrame + (long)Math.Floor(_outFrames * _speed);
            EnsureInput(from, (int)Math.Ceiling(frames * _speed) + 2);
            for (int i = 0; i < frames; i++)
            {
                double pos = (_outFrames + i) * _speed;
                long i0 = (long)Math.Floor(pos);
                float frac = (float)(pos - i0);
                for (int ch = 0; ch < Channels; ch++)
                {
                    float a = At(StartFrame + i0, ch);
                    float b = At(StartFrame + i0 + 1, ch);
                    dst[dstOffset + i * Channels + ch] = a + (b - a) * frac;
                }
            }
            _outFrames += frames;
            return frames;
        }
    }

    /// <summary>
    /// winmm waveOut 输出 + 播放位置（音频时钟）。
    /// 后台线程：渲染 PCM → 16bit → waveOutWrite，保持 3 个缓冲在飞；
    /// waveOutGetPosition 得到“已播放采样数”，换算成媒体时间。
    /// </summary>
    sealed class WaveOutSink : IDisposable
    {
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        struct WAVEFORMATEX
        {
            public short wFormatTag, nChannels;
            public int nSamplesPerSec, nAvgBytesPerSec;
            public short nBlockAlign, wBitsPerSample, cbSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct WAVEHDR
        {
            public IntPtr lpData;
            public int dwBufferLength, dwBytesRecorded;
            public IntPtr dwUser;
            public int dwFlags, dwLoops;
            public IntPtr lpNext, reserved;
        }

        // winmm 的 MMTIME：wType(4B) + 8 字节 union（TIME_SAMPLES 只用低 32 位），共 12 字节。
        // 之前多声明了填充字段（32B），本机可用但不是标准布局；这里按标准声明并传 sizeof。
        [StructLayout(LayoutKind.Sequential)]
        struct MMTIME
        {
            public int wType;
            public int value;       // TIME_SAMPLES：已播放采样数（低 32 位足够）
            public int valueHigh;   // union 高位（保留，通常为 0）
        }

        [DllImport("winmm.dll")] static extern int waveOutGetNumDevs();
        [DllImport("winmm.dll")] static extern int waveOutOpen(out IntPtr hwo, int uDeviceID, ref WAVEFORMATEX pwfx, IntPtr dwCallback, IntPtr dwInstance, int dwFlags);
        [DllImport("winmm.dll")] static extern int waveOutClose(IntPtr hwo);
        [DllImport("winmm.dll")] static extern int waveOutPrepareHeader(IntPtr hwo, IntPtr pwh, int cbwh);
        [DllImport("winmm.dll")] static extern int waveOutUnprepareHeader(IntPtr hwo, IntPtr pwh, int cbwh);
        [DllImport("winmm.dll")] static extern int waveOutWrite(IntPtr hwo, IntPtr pwh, int cbwh);
        [DllImport("winmm.dll")] static extern int waveOutReset(IntPtr hwo);
        [DllImport("winmm.dll")] static extern int waveOutPause(IntPtr hwo);
        [DllImport("winmm.dll")] static extern int waveOutRestart(IntPtr hwo);
        [DllImport("winmm.dll")] static extern int waveOutGetPosition(IntPtr hwo, ref MMTIME pmmt, int cbmmt);
        [DllImport("winmm.dll")] static extern int waveOutSetVolume(IntPtr hwo, int dwVolume);

        const int WAVE_MAPPER = -1;
        const int TIME_SAMPLES = 0x0002;
        const int WHDR_DONE = 0x00000001;
        const int ChunkFrames = 1024;
        const int BufferCount = 6;      // 留足余量：缓冲未播完前复用会 waveOutWrite 失败

        volatile PcmStreamRenderer _renderer;
        readonly object _renderLock = new object();
        readonly int _channels, _rate;
        readonly float[] _renderBuf;
        readonly byte[][] _data = new byte[BufferCount][];
        readonly IntPtr[] _hdr = new IntPtr[BufferCount];
        readonly IntPtr[] _nativeData = new IntPtr[BufferCount];
        readonly bool[] _everWritten = new bool[BufferCount];

        IntPtr _hwo = IntPtr.Zero;
        volatile bool _running, _paused, _rendererDone, _disposed;
        volatile bool _faulted;             // 泵线程因异常退出：Sink 不可再用，需上层重建输出流
        Thread _thread;
        long _writtenFrames, _playedFrames;
        int _chunkIndex;
        int _preparedHeaders;
        double _positionBaseMs;             // 时钟基准：普通流 = renderer.StartMs；恢复保留流 = 暂停位置
        volatile int _volume = 0xFFFF;
        string _error = "";
        string _errorDetail = "";

        /// <summary>MMTIME 结构大小（标准布局应为 12；测试断言用）。</summary>
        internal static int MmTimeSize { get { return Marshal.SizeOf(typeof(MMTIME)); } }

        public WaveOutSink(PcmStreamRenderer renderer)
        {
            _renderer = renderer;
            _channels = renderer.SourceChannels;
            _rate = renderer.SourceRate;
            _positionBaseMs = renderer.StartMs;
            _renderBuf = new float[ChunkFrames * _channels];
            int bytes = ChunkFrames * _channels * 2;
            for (int i = 0; i < BufferCount; i++) _data[i] = new byte[bytes];
        }

        public static bool DeviceAvailable
        {
            get { try { return waveOutGetNumDevs() > 0; } catch { return false; } }
        }

        public string LastError { get { return _error; } }
        public bool IsRendererDone { get { return _rendererDone; } }
        public bool IsRunning { get { return _running; } }
        /// <summary>泵线程是否已因解码/写入异常退出（Sink 不可再用；上层应重建输出流）。</summary>
        public bool IsFaulted { get { return _faulted; } }
        /// <summary>测试/诊断用：设备句柄（验证 seek/暂停不重开设备）。</summary>
        internal IntPtr DeviceHandle { get { return _hwo; } }
        internal static int OpenCount;
        /// <summary>累计泵线程异常退出次数（诊断/回归用；正常播放应始终为 0 增量）。</summary>
        internal static int FaultCount;
        public long WrittenFrames { get { return System.Threading.Interlocked.Read(ref _writtenFrames); } }
        public long PlayedFrames { get { return System.Threading.Interlocked.Read(ref _playedFrames); } }
        /// <summary>最近一次 Dispose 时泵线程是否未能及时退出（诊断/保护用）。</summary>
        public bool LastDisposeThreadAlive { get { return _lastDisposeThreadAlive; } }
        bool _lastDisposeThreadAlive;

        /// <summary>音频时钟：已播放采样数换算成媒体时间（ms）。</summary>
        public double PositionMs
        {
            get
            {
                // 直接向设备取播放位置（不止依赖泵线程缓存）：暂停/恢复后时钟立刻恢复推进，
                // 也让 UI/测量的首帧延迟更真实。
                if (_hwo != IntPtr.Zero && _running) UpdatePlayed();
                PcmStreamRenderer r = _renderer;
                return _positionBaseMs + _playedFrames * r.Speed * 1000.0 / _rate;
            }
        }

        /// <summary>全部音频都已写完并播完。</summary>
        public bool IsDrained
        {
            get { return _rendererDone && _playedFrames >= _writtenFrames - ChunkFrames / 2; }
        }

        public bool Start()
        {
            if (_disposed || _hwo != IntPtr.Zero) return false;
            if (!DeviceAvailable) { _error = L.T("系统没有可用的音频输出设备", "No audio output device is available"); return false; }

            WAVEFORMATEX fmt = new WAVEFORMATEX();
            fmt.wFormatTag = 1;
            fmt.nChannels = (short)_channels;
            fmt.nSamplesPerSec = _rate;
            fmt.wBitsPerSample = 16;
            fmt.nBlockAlign = (short)(_channels * 2);
            fmt.nAvgBytesPerSec = _rate * fmt.nBlockAlign;
            fmt.cbSize = 0;

            int rc = waveOutOpen(out _hwo, WAVE_MAPPER, ref fmt, IntPtr.Zero, IntPtr.Zero, 0);
            if (rc != 0) { _error = L.T("waveOutOpen 失败 (rc=", "waveOutOpen failed (rc=") + rc + ")"; _hwo = IntPtr.Zero; return false; }
            System.Threading.Interlocked.Increment(ref OpenCount);

            ApplyVolume();
            for (int i = 0; i < BufferCount; i++)
            {
                _hdr[i] = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WAVEHDR)));
                _nativeData[i] = Marshal.AllocHGlobal(_data[i].Length);
                WAVEHDR h = new WAVEHDR();
                h.lpData = _nativeData[i];
                h.dwBufferLength = _data[i].Length;
                Marshal.StructureToPtr(h, _hdr[i], false);
                int prc = waveOutPrepareHeader(_hwo, _hdr[i], Marshal.SizeOf(typeof(WAVEHDR)));
                if (prc != 0)
                {
                    _error = L.T("waveOutPrepareHeader 失败 (rc=", "waveOutPrepareHeader failed (rc=") + prc + ")";
                    // Dispose releases the prepared prefix and any allocated buffers.
                    return false;
                }
                _preparedHeaders++;
            }

            _writtenFrames = 0;
            _playedFrames = 0;
            _chunkIndex = 0;
            for (int i = 0; i < BufferCount; i++) _everWritten[i] = false;
            _rendererDone = false;
            _paused = false;
            _faulted = false;
            _running = true;
            _thread = new Thread(PumpThread);
            _thread.IsBackground = true;
            _thread.Name = "BeatmapAudioPump";
            _thread.Start();
            return true;
        }

        /// <summary>0..65535，越小越静音；用于验证时静音。</summary>
        public int Volume
        {
            get { return _volume; }
            set
            {
                _volume = value < 0 ? 0 : (value > 0xFFFF ? 0xFFFF : value);
                ApplyVolume();
            }
        }

        void ApplyVolume()
        {
            if (_hwo == IntPtr.Zero) return;
            int v = (_volume & 0xFFFF) | ((_volume & 0xFFFF) << 16);
            try { waveOutSetVolume(_hwo, v); } catch { }
        }

        public void Pause()
        {
            if (!_running || _paused) return;
            _paused = true;
            try { waveOutPause(_hwo); } catch { }
        }

        /// <summary>
        /// T25：播放中热切换渲染器（实时改倍速）。设备与泵线程保持常开：
        /// 加锁 → waveOutReset 丢弃已排队缓冲 → 换渲染器并重置计数器 → 重启，避免 ~55ms 设备重开。
        /// </summary>
        public bool SwapRenderer(PcmStreamRenderer renderer)
        {
            return SwapRenderer(renderer, double.NaN);
        }

        /// <summary>
        /// 同 SwapRenderer，但可指定时钟基准（T29 恢复“保留 renderer”时传暂停位置；
        /// 普通换渲染器传 NaN → 用 renderer.StartMs）。
        /// </summary>
        public bool SwapRenderer(PcmStreamRenderer renderer, double basePositionMs)
        {
            if (renderer == null || _disposed || _faulted || _hwo == IntPtr.Zero) return false;
            if (renderer.SourceChannels != _channels || renderer.SourceRate != _rate) return false;
            lock (_renderLock)
            {
                return SwapLocked(renderer, basePositionMs);
            }
        }

        /// <summary>
        /// T48：在泵线程锁内创建并换入 renderer（工厂里可安全 Seek 解码源）。
        /// 用于播放中 seek/改倍速：避免新 renderer 构造时 Seek 共享解码源与泵线程 Read 并发，
        /// 造成长谱快速滚轮时解码竞态/静音/误判 EOF。
        /// </summary>
        public bool SwapRendererFactory(Func<PcmStreamRenderer> factory, double basePositionMs)
        {
            if (factory == null || _disposed || _faulted || _hwo == IntPtr.Zero) return false;
            lock (_renderLock)
            {
                if (_disposed || _faulted || _hwo == IntPtr.Zero) return false;
                PcmStreamRenderer renderer = null;
                try { renderer = factory(); } catch { renderer = null; }
                if (renderer == null) return false;
                if (renderer.SourceChannels != _channels || renderer.SourceRate != _rate)
                {
                    try { renderer.Dispose(); } catch { }
                    return false;
                }
                return SwapLocked(renderer, basePositionMs);
            }
        }

        /// <summary>调用方必须已持有 _renderLock。</summary>
        bool SwapLocked(PcmStreamRenderer renderer, double basePositionMs)
        {
            if (_disposed || _faulted || _hwo == IntPtr.Zero) return false;
            _paused = true;
            try { waveOutReset(_hwo); } catch { }
            _renderer = renderer;
            _positionBaseMs = double.IsNaN(basePositionMs) ? renderer.StartMs : basePositionMs;
            _writtenFrames = 0;
            _playedFrames = 0;
            _chunkIndex = 0;
            for (int i = 0; i < BufferCount; i++) _everWritten[i] = false;
            _rendererDone = false;
            _error = "";
            _paused = false;
            try { waveOutRestart(_hwo); } catch { }
            return true;
        }

        void PumpThread()
        {
            int writeFailures = 0;
            while (_running)
            {
                try
                {
                    if (_paused) { Thread.Sleep(10); continue; }
                    UpdatePlayed();
                    if (_rendererDone)
                    {
                        // The decoder can reach EOF before the queued audio finishes.
                        // Keep the pump available for a seek or a pause/resume swap.
                        Thread.Sleep(5);
                        continue;
                    }
                    if (_writtenFrames - _playedFrames >= (BufferCount - 1) * ChunkFrames)
                    {
                        Thread.Sleep(5);
                        continue;
                    }
                    int buf = _chunkIndex;

                    // 复用缓冲前必须等设备把上一轮播完（WHDR_DONE），否则 waveOutWrite 会失败/截断
                    if (_everWritten[buf])
                    {
                        WAVEHDR prev = (WAVEHDR)Marshal.PtrToStructure(_hdr[buf], typeof(WAVEHDR));
                        if ((prev.dwFlags & WHDR_DONE) == 0)
                        {
                            Thread.Sleep(2);
                            continue;
                        }
                    }

                    lock (_renderLock)
                    {
                        if (_paused || _rendererDone) continue;
                        PcmStreamRenderer renderer = _renderer;
                        int frames = renderer.Read(_renderBuf, 0, ChunkFrames);
                        if (frames <= 0) { _rendererDone = true; continue; }

                        int samples = frames * _channels;
                        byte[] dst = _data[buf];
                        for (int i = 0; i < samples; i++)
                        {
                            float v = _renderBuf[i];
                            if (v > 1f) v = 1f;
                            else if (v < -1f) v = -1f;
                            short s = (short)Math.Round(v * 32767f);
                            dst[i * 2] = (byte)(s & 0xFF);
                            dst[i * 2 + 1] = (byte)((s >> 8) & 0xFF);
                        }

                        WAVEHDR h = (WAVEHDR)Marshal.PtrToStructure(_hdr[buf], typeof(WAVEHDR));
                        h.dwBufferLength = frames * _channels * 2;
                        h.dwFlags &= ~WHDR_DONE;
                        Marshal.StructureToPtr(h, _hdr[buf], false);
                        Marshal.Copy(dst, 0, h.lpData, h.dwBufferLength);
                        int wrc = waveOutWrite(_hwo, _hdr[buf], Marshal.SizeOf(typeof(WAVEHDR)));
                        if (wrc != 0)
                        {
                            // 偶发设备忙/未播完：短暂等待后重试同一缓冲；连续失败才判定异常
                            writeFailures++;
                            if (writeFailures > 200)
                            {
                                _error = L.T("waveOutWrite 连续失败 (rc=", "waveOutWrite failed repeatedly (rc=") + wrc + ")";
                                _rendererDone = true;
                                break;
                            }
                            continue;
                        }
                        writeFailures = 0;
                        _everWritten[buf] = true;
                        _writtenFrames += frames;
                        _chunkIndex = (buf + 1) % BufferCount;
                    }
                    if (writeFailures > 0) { Thread.Sleep(3); }
                }
                catch (Exception ex)
                {
                    _error = ex.GetType().Name + ": " + ex.Message;
                    _errorDetail = ex.ToString();
                    System.Threading.Interlocked.Increment(ref FaultCount);
                    _faulted = true;        // 标记 Sink 不可用：上层 seek/换倍速会失败并重建输出流
                    _rendererDone = true;
                    break;
                }
            }
        }

        void UpdatePlayed()
        {
            try
            {
                MMTIME t = new MMTIME();
                t.wType = TIME_SAMPLES;
                if (waveOutGetPosition(_hwo, ref t, Marshal.SizeOf(typeof(MMTIME))) == 0)
                    _playedFrames = t.value & 0xFFFFFFFFL;
            }
            catch { }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _running = false;
            // 先 Reset 唤醒可能阻塞在 waveOutWrite/播放中的泵线程，再等它退出；
            // 线程若仍未退出，就不释放 native 缓冲/句柄（宁可有界泄漏，也不 use-after-free）。
            if (_hwo != IntPtr.Zero) { try { waveOutReset(_hwo); } catch { } }
            bool threadAlive = false;
            try
            {
                if (_thread != null)
                {
                    // 多轮 Reset + Join：确保旧泵线程彻底退出，避免它和新 Play 并发访问同一解码源。
                    for (int i = 0; i < 10 && _thread.IsAlive; i++)
                    {
                        if (_hwo != IntPtr.Zero) { try { waveOutReset(_hwo); } catch { } }
                        if (_thread.Join(500)) break;
                    }
                    threadAlive = _thread.IsAlive;
                }
            }
            catch { threadAlive = _thread != null && _thread.IsAlive; }
            _lastDisposeThreadAlive = threadAlive;

            if (threadAlive)
            {
                _error = (_error.Length > 0 ? _error + L.T("；", "; ") : "") +
                         L.T("音频泵线程未在 5s 内退出，native 资源保留（避免 use-after-free）", "Audio output did not stop within 5 seconds. Device resources were retained.");
                return;
            }

            if (_hwo != IntPtr.Zero)
            {
                for (int i = 0; i < _preparedHeaders; i++)
                    try { waveOutUnprepareHeader(_hwo, _hdr[i], Marshal.SizeOf(typeof(WAVEHDR))); } catch { }
                int result = -1;
                try { result = waveOutClose(_hwo); } catch { }
                if (result != 0)
                {
                    // The driver can still own queued buffers if Reset or Close failed.
                    _error = L.T("waveOutClose 失败 (rc=", "waveOutClose failed (rc=") + result + L.T(")，缓冲区仍由设备使用", "). The device is still using the buffers.");
                    return;
                }
                _hwo = IntPtr.Zero;
                for (int i = 0; i < BufferCount; i++)
                {
                    if (_nativeData[i] != IntPtr.Zero) Marshal.FreeHGlobal(_nativeData[i]);
                    if (_hdr[i] != IntPtr.Zero) Marshal.FreeHGlobal(_hdr[i]);
                }
            }
        }
    }

    /// <summary>
    /// T29：暂停期间给设备持续供零采样的“静音源/渲染器”。
    /// 目的：paused 的 waveOut 流不足以让音频端点保持活跃；暂停时改为继续播放静音，
    /// 端点一直有活跃数据流（等价于“后台常驻 osu”的效果），恢复时不用等端点唤醒。
    /// </summary>
    sealed class SilencePcmSource : IPcmSource
    {
        readonly int _rate, _channels;
        public SilencePcmSource(int rate, int channels)
        {
            _rate = Math.Max(1, rate);
            _channels = Math.Max(1, channels);
        }
        public int SampleRate { get { return _rate; } }
        public int Channels { get { return _channels; } }
        public long TotalFrames { get { return -1; } }
        public int Read(float[] buffer, int offset, int count) { return 0; }
        public void SeekToFrame(long frame) { }
        public void Dispose() { }
    }

    sealed class SilenceRenderer : PcmStreamRenderer
    {
        long _outFrames;
        public SilenceRenderer(int rate, int channels) : base(new SilencePcmSource(rate, channels), 0) { }
        public override double Speed { get { return 1.0; } }
        public override long OutputFrames { get { return _outFrames; } }
        public override int Read(float[] dst, int dstOffset, int frames)
        {
            if (frames <= 0) return 0;
            int n = frames * SourceChannels;
            for (int i = 0; i < n; i++) dst[dstOffset + i] = 0f;
            _outFrames += frames;
            return frames;
        }
    }

    /// <summary>
    /// 对控件暴露的音频播放接口（T17）：加载音频、播放/暂停、倍速、音高保持。
    /// 控件只依赖本类；解码器/输出细节全在内部。
    /// </summary>
    sealed class BeatmapAudio : IDisposable
    {
        IPcmSource _source;
        WaveOutSink _sink;
        PcmStreamRenderer _renderer;
        string _path = "";
        string _lastError = "";
        bool _hasAudio;
        bool _playing;
        bool _paused;
        bool _muted;
        int _volumePercent = 100;       // T25：0–100，默认 100；实时应用到 waveOut 设备音量
        double _speed = 1.0;
        bool _keepPitch = true;
        int _rate, _channels;
        double _durationMs;
        double _pausedAtMs;
        double _lastPositionMs;

        public bool HasAudio { get { return _hasAudio; } }
        public string AudioPath { get { return _path; } }
        public string LastError { get { return _lastError; } }
        public int SampleRate { get { return _rate; } }
        public int Channels { get { return _channels; } }
        public double DurationMs { get { return _durationMs <= 0 ? _durationMs : _durationMs - Math.Min(0, GlobalSettings.AudioAdvanceMs) * _speed; } }
        public bool IsPlaying { get { return _playing && !_paused; } }
        public bool IsPaused { get { return _paused; } }

        /// <summary>当前媒体时间（ms）：播放中取音频时钟，暂停取暂停点。</summary>
        public double PositionMs
        {
            get
            {
                if (_sink != null && _playing && !_paused) _lastPositionMs = _sink.PositionMs;
                return _lastPositionMs;
            }
        }

        /// <summary>全部写完且播完（控件据此自动暂停）。</summary>
        public bool IsDrained
        {
            get { return _sink != null && _sink.IsDrained; }
        }

        public bool DeviceAvailable { get { return WaveOutSink.DeviceAvailable; } }

        /// <summary>测试用：当前流实际应用的 waveOut 音量（0..65535；无流返回 -1）。</summary>
        internal int AppliedWaveVolume { get { return _sink == null ? -1 : _sink.Volume; } }

        /// <summary>测试/诊断用：输出流最近一次错误（空串=正常）。</summary>
        internal string OutputError { get { return _sink == null ? "" : _sink.LastError; } }

        /// <summary>测试/诊断用：泵线程是否已因异常退出（需要重建输出流）。</summary>
        internal bool OutputFaulted { get { return _sink != null && _sink.IsFaulted; } }

        /// <summary>测试/诊断用：进程内累计泵线程异常退出次数（静态；用于回归断言“0 增量”）。</summary>
        internal int OutputFaultCount { get { return WaveOutSink.FaultCount; } }

        /// <summary>测试/诊断用：进程内累计 MP3 解码失败恢复次数（静态；正常应为 0 增量）。</summary>
        internal int DecodeRecoveryTotal { get { return Mp3PcmSource.DecodeRecoveryCount; } }

        /// <summary>音量百分比换算成 waveOut 音量（0..65535；静音开关不改此期望值）。</summary>
        internal int DesiredWaveVolume { get { return _volumePercent * 0xFFFF / 100; } }

        /// <summary>测试/诊断用：音频引擎内部状态一句话。</summary>
        internal string DebugState
        {
            get
            {
                return "hasAudio=" + _hasAudio + " playing=" + _playing + " paused=" + _paused +
                       " sink=" + (_sink == null ? "null" : ("run=" + _sink.IsRunning +
                       " drained=" + _sink.IsDrained + " rendererDone=" + _sink.IsRendererDone +
                       " written=" + _sink.WrittenFrames + " played=" + _sink.PlayedFrames +
                       " posMs=" + Math.Round(_sink.PositionMs) +
                       " threadAlive=" + _sink.LastDisposeThreadAlive +
                       " err='" + _sink.LastError + "'")) +
                       " pos=" + Math.Round(PositionMs) + " err='" + _lastError + "'";
            }
        }

        /// <summary>静音（自动化验证用；不影响真实听感评估时可用）。</summary>
        public bool Muted
        {
            get { return _muted; }
            set { _muted = value; ApplySinkVolume(); }
        }

        /// <summary>T25：音量百分比 0–100（实时应用到当前 waveOut 设备；之后新开的流也沿用）。</summary>
        public int VolumePercent
        {
            get { return _volumePercent; }
            set
            {
                int v = value < 0 ? 0 : (value > 100 ? 100 : value);
                if (v == _volumePercent) return;
                _volumePercent = v;
                ApplySinkVolume();
            }
        }

        void ApplySinkVolume()
        {
            if (_sink == null) return;
            _sink.Volume = _muted ? 0 : _volumePercent * 0xFFFF / 100;
        }

        /// <summary>
        /// 诊断/测试用（T29）：直接注入一个合成 PCM 源（如持续正弦测试音），避免音乐静音段干扰
        /// “真实首次出声”测量；不参与产品加载路径。
        /// </summary>
        internal bool LoadSourceForTest(IPcmSource source, double durationMs)
        {
            DisposePlayback();
            if (_source != null) { try { _source.Dispose(); } catch { } _source = null; }
            if (source == null) { _hasAudio = false; return false; }
            _source = source;
            _rate = Math.Max(1, source.SampleRate);
            _channels = Math.Max(1, source.Channels);
            _durationMs = durationMs;
            _lastError = "";
            _path = "<test-source>";
            _hasAudio = true;
            return true;
        }

        /// <summary>加载音频文件（mp3/ogg）。已加载时先释放旧音频。成功返回 true。</summary>
        public bool Load(string path)
        {
            DisposePlayback();
            if (_source != null) { try { _source.Dispose(); } catch { } _source = null; }
            _hasAudio = false;
            _path = path ?? "";
            _lastError = "";
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                _lastError = L.T("音频文件不存在：", "Audio file not found: ") + (path ?? "");
                return false;
            }
            try
            {
                string ext = Path.GetExtension(path).ToLowerInvariant();
                if (ext == ".mp3") _source = new Mp3PcmSource(path);
                else if (ext == ".ogg") _source = new OggPcmSource(path);
                else { _lastError = L.T("不支持的音频格式：", "Unsupported audio format: ") + ext; return false; }

                _rate = _source.SampleRate;
                _channels = _source.Channels;
                _durationMs = _source.TotalFrames > 0
                    ? _source.TotalFrames * 1000.0 / Math.Max(1, _rate)
                    : -1;
                _hasAudio = true;
                return true;
            }
            catch (Exception ex)
            {
                _hasAudio = false;
                _lastError = L.T("音频解码失败：", "Could not decode audio: ") + ex.GetType().Name + ": " + ex.Message;
                return false;
            }
        }

        /// <summary>
        /// 从指定媒体时间开始播放。低于 1× 时，keepPitch 决定使用 WSOLA 或线性重采样。
        /// </summary>
        public bool Play(double fromMs, double speed, bool keepPitch)
        {
            if (!_hasAudio) return false;
            DisposePlayback();
            _speed = WsolaStretcher.ClampSpeed(speed);
            _keepPitch = keepPitch;
            _lastPositionMs = Math.Max(0, fromMs);
            try
            {
                _renderer = CreateRendererAt(_lastPositionMs, _speed, keepPitch);
                _sink = new WaveOutSink(_renderer);
                ApplySinkVolume();
                if (!_sink.Start())
                {
                    _lastError = _sink.LastError;
                    DisposePlayback();
                    return false;
                }
                _playing = true;
                _paused = false;
                return true;
            }
            catch (Exception ex)
            {
                _lastError = ex.GetType().Name + ": " + ex.Message;
                DisposePlayback();
                return false;
            }
        }

        public void Pause()
        {
            if (!_playing || _paused) return;
            double pos = _sink != null ? _sink.PositionMs : _lastPositionMs;
            _lastPositionMs = pos;
            _pausedAtMs = pos;
            _paused = true;
            if (_sink != null)
            {
                // T29：暂停时继续给设备喂静音（保持端点活跃/唤醒状态），并丢弃暂停前排队的真实音频缓冲。
                if (!_sink.SwapRenderer(new SilenceRenderer(_rate, _channels)))
                    _sink.Pause();
            }
            _renderer = null;
        }

        public void Resume()
        {
            if (!_playing || !_paused) return;
            _paused = false;
            if (_sink != null)
            {
                // 从暂停位置重建 renderer（保证与暂停点严格对齐；read-ahead 差异不导致前跳），
                // 设备一直是活跃的（暂停期间在播静音），所以这里只有解码/填充的短延迟。
                PcmStreamRenderer next = CreateRendererAt(_lastPositionMs, _speed, _keepPitch);
                if (_sink.SwapRenderer(next, _lastPositionMs))
                {
                    _renderer = next;
                }
                else
                {
                    try { next.Dispose(); } catch { }
                    // 兜底：SwapRenderer 失败时不能只 Resume 静音流（会出现“UI 在播放却无声”）。
                    // 释放设备并从暂停位置重新开流；仍失败则记录错误供 UI 降级提示。
                    double resumePos = _lastPositionMs;
                    DisposePlayback();
                    if (Play(resumePos, _speed, _keepPitch))
                        _lastError = "";
                    else
                        _lastError = L.T("恢复音频失败：无法重建输出流", "Could not resume playback: could not reopen the output stream");
                }
            }
        }

        /// <summary>T48：在指定媒体位置创建渲染器（调用方需保证解码源访问串行化）。</summary>
        PcmStreamRenderer CreateRendererAt(double pos, double speed, bool keepPitch)
        {
            long frame = (long)Math.Round(Math.Max(0, pos) * _rate / 1000.0);
            long advance = (long)Math.Round(GlobalSettings.AudioAdvanceMs * speed * _rate / 1000.0);
            IPcmSource input = advance == 0 ? _source : new OffsetPcmSource(_source, advance);
            if (speed == 1.0) return new DirectPcmRenderer(input, frame);
            return keepPitch
                ? (PcmStreamRenderer)new WsolaStretcher(input, speed, frame)
                : new ResampleStretcher(input, speed, frame);
        }

        /// <summary>
        /// T25：播放中实时改倍速。优先用 sink 工厂热切换（设备常开、丢弃旧缓冲、
        /// 新渲染器从当前媒体位置继续；工厂在泵线程锁内执行，避免与解码源 Read 竞态），
        /// 失败时由控件层回退 Stop+Play。
        /// </summary>
        public bool ChangeSpeed(double speed, bool keepPitch)
        {
            if (!_hasAudio) return false;
            double newSpeed = WsolaStretcher.ClampSpeed(speed);
            if (!_playing || _paused)
            {
                _speed = newSpeed;
                _keepPitch = keepPitch;
                return true;
            }
            if (_sink == null) return false;
            try
            {
                double pos = PositionMs;
                PcmStreamRenderer made = null;
                bool ok = _sink.SwapRendererFactory(
                    delegate { made = CreateRendererAt(pos, newSpeed, keepPitch); return made; }, double.NaN);
                if (ok)
                {
                    _renderer = made;
                    _speed = newSpeed;
                    _keepPitch = keepPitch;
                    _lastPositionMs = pos;
                    return true;
                }
                if (made != null) { try { made.Dispose(); } catch { } }
            }
            catch (Exception ex)
            {
                _lastError = L.T("切换倍速失败：", "Could not change playback rate: ") + ex.GetType().Name + ": " + ex.Message;
            }
            return false;
        }

        /// <summary>
        /// T29b/T48：seek（滚轮/时间轴拖动/ScrollToTime 用）——**不关闭设备**：
        /// 暂停态只更新暂停位置（静音保活流继续跑）；播放态在泵线程锁内换新 renderer
        /// （工厂构造时 Seek 解码源，避免与泵线程 Read 并发造成长谱滚轮竞态/静音）。
        /// </summary>
        public bool Seek(double ms)
        {
            if (!_hasAudio) return false;
            double pos = ms < 0 ? 0 : ms;
            if (_paused || !_playing)
            {
                _lastPositionMs = pos;
                _pausedAtMs = pos;
                return true;
            }
            if (_sink == null) { _lastPositionMs = pos; return false; }
            try
            {
                PcmStreamRenderer made = null;
                bool ok = _sink.SwapRendererFactory(
                    delegate { made = CreateRendererAt(pos, _speed, _keepPitch); return made; }, pos);
                if (ok)
                {
                    _renderer = made;
                    _lastPositionMs = pos;
                    return true;
                }
                if (made != null) { try { made.Dispose(); } catch { } }
            }
            catch (Exception ex)
            {
                _lastError = L.T("seek 失败：", "Could not seek: ") + ex.GetType().Name + ": " + ex.Message;
            }
            // 兜底：仅当换渲染器失败才重开设备
            DisposePlayback();
            return Play(pos, _speed, _keepPitch);
        }

        /// <summary>测试/诊断用：当前输出设备句柄（IntPtr.Zero=无设备）。</summary>
        internal IntPtr OutputHandle { get { return _sink == null ? IntPtr.Zero : _sink.DeviceHandle; } }

        /// <summary>测试/诊断用：waveOutOpen 累计次数。</summary>
        internal int DeviceOpenCount { get { return WaveOutSink.OpenCount; } }

        /// <summary>停止并释放输出（下次 Play 会重新创建）。</summary>
        public void Stop()
        {
            DisposePlayback();
            _playing = false;
            _paused = false;
        }

        void DisposePlayback()
        {
            if (_sink != null) { try { _sink.Dispose(); } catch { } _sink = null; }
            if (_renderer != null) { try { _renderer.Dispose(); } catch { } _renderer = null; }
        }

        /// <summary>释放全部资源（含解码源）。</summary>
        public void Dispose()
        {
            DisposePlayback();
            if (_source != null) { try { _source.Dispose(); } catch { } _source = null; }
            _hasAudio = false;
            _playing = false;
        }
    }
}
