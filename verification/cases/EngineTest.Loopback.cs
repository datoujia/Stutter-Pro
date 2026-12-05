using System;
using System.Runtime.InteropServices;
using System.Threading;

// ======================================================================
// T29 测试专用：WASAPI loopback 采集（默认渲染端点的回环），用来测“真实可闻输出”
// 首次非静音时间。仅在测试/探针中使用，不进入产品逻辑。
// 说明：本文件放在 src\EngineTest.Loopback.cs（文件名匹配 EngineTest*.cs），
//       只会被编进 EngineTest.exe，不会进 app。
// ======================================================================
namespace StutterPro
{
    static class WasapiLoopback
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        class MMDeviceEnumeratorComObject { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
            int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
            int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
            int RegisterEndpointNotificationCallback(IntPtr client);
            int UnregisterEndpointNotificationCallback(IntPtr client);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            int Activate(ref Guid iid, int clsCtx, IntPtr activationParams,
                         [MarshalAs(UnmanagedType.IUnknown)] out object interfacePtr);
            int OpenPropertyStore(int access, out IntPtr props);
            int GetId(out IntPtr id);
            int GetState(out int state);
        }

        [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioClient
        {
            int Initialize(int shareMode, int streamFlags, long bufferDuration, long periodicity,
                           IntPtr format, IntPtr sessionGuid);
            int GetBufferSize(out int frames);
            int GetStreamLatency(out long latency);
            int GetCurrentPadding(out int padding);
            int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closestMatch);
            int GetMixFormat(out IntPtr format);
            int GetDevicePeriod(out long defaultPeriod, out long minPeriod);
            int Start();
            int Stop();
            int Reset();
            int SetEventHandle(IntPtr handle);
            int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
        }

        [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioCaptureClient
        {
            int GetBuffer(out IntPtr data, out int frames, out int flags,
                          out long devicePosition, out long qpcPosition);
            int ReleaseBuffer(int frames);
            int GetNextPacketSize(out int frames);
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        struct WAVEFORMATEX
        {
            public short wFormatTag;
            public short nChannels;
            public int nSamplesPerSec;
            public int nAvgBytesPerSec;
            public short nBlockAlign;
            public short wBitsPerSample;
            public short cbSize;
        }

        const int eRender = 0;
        const int eConsole = 0;
        const int CLSCTX_ALL = 23;
        const int AUDCLNT_SHAREMODE_SHARED = 0;
        const int AUDCLNT_STREAMFLAGS_LOOPBACK = 0x00020000;
        const int AUDCLNT_BUFFERFLAGS_SILENT = 0x2;

        static readonly Guid IID_IAudioClient = new Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2");
        static readonly Guid IID_IAudioCaptureClient = new Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317");

        static IAudioClient _client;
        static IAudioCaptureClient _capture;
        static bool _started;
        static int _channels = 2;
        static float _threshold = 0.0005f;

        public static bool IsAvailable
        {
            get
            {
                try { return TryOpen(); }
                catch { return false; }
            }
        }

        static bool TryOpen()
        {
            if (_started) return true;
            object devEnumObj = null;
            try
            {
                devEnumObj = new MMDeviceEnumeratorComObject();
                IMMDeviceEnumerator devEnum = (IMMDeviceEnumerator)devEnumObj;
                IMMDevice device;
                int hr = devEnum.GetDefaultAudioEndpoint(eRender, eConsole, out device);
                if (hr != 0 || device == null) return false;

                object clientObj;
                Guid iid = IID_IAudioClient;
                hr = device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out clientObj);
                if (hr != 0 || clientObj == null) return false;
                _client = (IAudioClient)clientObj;

                IntPtr fmtPtr;
                hr = _client.GetMixFormat(out fmtPtr);
                if (hr != 0 || fmtPtr == IntPtr.Zero) return false;
                WAVEFORMATEX fmt = (WAVEFORMATEX)Marshal.PtrToStructure(fmtPtr, typeof(WAVEFORMATEX));
                _channels = Math.Max(1, (int)fmt.nChannels);
                if (fmt.wBitsPerSample != 32)
                {
                    Marshal.FreeCoTaskMem(fmtPtr);
                    return false;   // 仅支持现代共享混音 32-bit float
                }

                long bufDur = 2000000;   // 200ms (100ns units)
                hr = _client.Initialize(AUDCLNT_SHAREMODE_SHARED, AUDCLNT_STREAMFLAGS_LOOPBACK,
                                        bufDur, 0, fmtPtr, IntPtr.Zero);
                Marshal.FreeCoTaskMem(fmtPtr);
                if (hr != 0) return false;

                object capObj;
                Guid capIid = IID_IAudioCaptureClient;
                hr = _client.GetService(ref capIid, out capObj);
                if (hr != 0 || capObj == null) return false;
                _capture = (IAudioCaptureClient)capObj;

                hr = _client.Start();
                if (hr != 0) return false;
                _started = true;
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool Start() { return TryOpen(); }

        public static void Stop()
        {
            try { if (_client != null && _started) _client.Stop(); } catch { }
            _started = false;
            _capture = null;
            _client = null;
        }

        /// <summary>把采集队列里目前所有数据读掉（用于测量的“清零”）。</summary>
        public static void Drain()
        {
            if (!_started) return;
            try
            {
                int packet;
                while (true)
                {
                    _capture.GetNextPacketSize(out packet);
                    if (packet <= 0) break;
                    IntPtr data;
                    int frames, flags;
                    long dpos, qpos;
                    if (_capture.GetBuffer(out data, out frames, out flags, out dpos, out qpos) != 0) break;
                    try { } finally { _capture.ReleaseBuffer(frames); }
                }
            }
            catch { }
        }

        /// <summary>
        /// 等待“首个非静音输出”返回延迟（ms）；返回 -1 表示超时。
        /// startPlayback 在计时开始时调用（如 Play/Resume）。
        /// </summary>
        public static double MeasureFirstSound(Action startPlayback, int timeoutMs)
        {
            if (!_started && !Start()) return -1;
            Drain();
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            startPlayback();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                if (ReadHasSound()) return sw.Elapsed.TotalMilliseconds;
                Thread.Sleep(1);
            }
            return -1;
        }

        static bool ReadHasSound()
        {
            try
            {
                int packet;
                while (true)
                {
                    _capture.GetNextPacketSize(out packet);
                    if (packet <= 0) break;
                    IntPtr data;
                    int frames, flags;
                    long dpos, qpos;
                    if (_capture.GetBuffer(out data, out frames, out flags, out dpos, out qpos) != 0) break;
                    bool sound = false;
                    try
                    {
                        if ((flags & AUDCLNT_BUFFERFLAGS_SILENT) == 0 && data != IntPtr.Zero && frames > 0)
                        {
                            int n = frames * _channels;
                            float[] buf = new float[n];
                            Marshal.Copy(data, buf, 0, n);
                            for (int i = 0; i < n; i++)
                            {
                                float a = buf[i] < 0 ? -buf[i] : buf[i];
                                if (a > _threshold) { sound = true; break; }
                            }
                        }
                    }
                    finally
                    {
                        _capture.ReleaseBuffer(frames);
                    }
                    if (sound) return true;
                }
            }
            catch { }
            return false;
        }
    }
}
