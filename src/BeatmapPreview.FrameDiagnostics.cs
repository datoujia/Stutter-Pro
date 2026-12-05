using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace StutterPro
{
    // Opt-in diagnostic only. No per-frame I/O, UI, or allocation; at most 65536 samples.
    // WM_PAINT includes the framework's double-buffer transfer. OnPaint phases exclude it.
    partial class BeatmapPreview
    {
        struct PlaybackTraceSample
        {
            internal long Start, End, Paint0, Paint1, Paint2, Paint3, Paint4, Paint5;
            internal long BeforeCopy, Hdc, Blit, Release;
            internal int CacheBuilds;
            internal long ClockTicks, ClockCalls, Fires, Posts, Requests;
            internal double Judge, QueueMs;
            internal int Gc0, Gc1, Gc2;
        }
        PlaybackTraceSample[] _playbackTrace;
        int _playbackTraceCount;
        readonly long[] _tracePaintMarks = new long[10];
        long _traceClockTicks, _traceClockCalls;
        string _traceCopyInfo;
        void TracePaintMark(int phase)
        {
            if (_playbackTrace != null) _tracePaintMarks[phase] = Stopwatch.GetTimestamp();
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg != WmPaint)
            { base.WndProc(ref m); return; }
            if (_playbackTrace == null)
            { if (!TryPaintGpuPreview(ref m)) base.WndProc(ref m); return; }
            long start = Stopwatch.GetTimestamp();
            Array.Clear(_tracePaintMarks, 0, _tracePaintMarks.Length);
            if (!TryPaintGpuPreview(ref m)) base.WndProc(ref m);
            long end = Stopwatch.GetTimestamp();
            if (_playbackTraceCount >= _playbackTrace.Length) return;
            PlaybackTraceSample s = new PlaybackTraceSample();
            s.Start = start; s.End = end;
            s.Paint0 = _tracePaintMarks[0]; s.Paint1 = _tracePaintMarks[1];
            s.Paint2 = _tracePaintMarks[2]; s.Paint3 = _tracePaintMarks[3];
            s.Paint4 = _tracePaintMarks[4]; s.Paint5 = _tracePaintMarks[5];
            s.BeforeCopy = _tracePaintMarks[6]; s.Hdc = _tracePaintMarks[7];
            s.Blit = _tracePaintMarks[8]; s.Release = _tracePaintMarks[9];
            s.CacheBuilds = _staticCacheBuildCount;
            s.ClockTicks = _traceClockTicks; s.ClockCalls = _traceClockCalls;
            s.Fires = HiResTickFires; s.Posts = HiResPostCount; s.Requests = _framePaintCount;
            s.Judge = _judgeTime; s.QueueMs = _uiTickLatencyLastMs;
            s.Gc0 = GC.CollectionCount(0); s.Gc1 = GC.CollectionCount(1); s.Gc2 = GC.CollectionCount(2);
            _playbackTrace[_playbackTraceCount++] = s;
            _traceClockTicks = _traceClockCalls = 0;
        }
        internal void BeginPlaybackTrace()
        {
            _playbackTraceCount = 0;
            _traceClockTicks = _traceClockCalls = 0;
            _playbackTrace = new PlaybackTraceSample[65536];
        }
        internal void EndPlaybackTrace(string path)
        {
            PlaybackTraceSample[] samples = _playbackTrace;
            _playbackTrace = null;
            if (samples == null) return;
            using (StreamWriter w = new StreamWriter(path, false, new UTF8Encoding(false)))
            {
                w.WriteLine("start,end,paint0,paint1,paint2,paint3,paint4,paint5,clockTicks,clockCalls,fires,posts,requests,judge,queueMs,gc0,gc1,gc2,beforeCopy,hdc,blit,release,cacheBuilds");
                for (int i = 0; i < _playbackTraceCount; i++)
                {
                    PlaybackTraceSample s = samples[i];
                    w.WriteLine(string.Join(",", new string[] { s.Start.ToString(), s.End.ToString(),
                        s.Paint0.ToString(), s.Paint1.ToString(), s.Paint2.ToString(), s.Paint3.ToString(),
                        s.Paint4.ToString(), s.Paint5.ToString(), s.ClockTicks.ToString(), s.ClockCalls.ToString(),
                        s.Fires.ToString(), s.Posts.ToString(), s.Requests.ToString(),
                        s.Judge.ToString("R", CultureInfo.InvariantCulture), s.QueueMs.ToString("R", CultureInfo.InvariantCulture),
                        s.Gc0.ToString(), s.Gc1.ToString(), s.Gc2.ToString(), s.BeforeCopy.ToString(),
                        s.Hdc.ToString(), s.Blit.ToString(), s.Release.ToString(), s.CacheBuilds.ToString() }));
                }
            }
            File.WriteAllText(path + ".meta", "frequency=" + Stopwatch.Frequency + "\r\ncount=" + _playbackTraceCount +
                "\r\ntargetFps=" + _targetFrameRate + "\r\nhighRes=" + _hiResTimerHighRes +
                "\r\nperiodMs=" + _hiResPeriodMs + "\r\naudioActive=" + _audioActive + "\r\naudioError=" + AudioError +
                "\r\nvolume=" + VolumePercent + "\r\nspan=" + PreviewSpanMs.ToString("R", CultureInfo.InvariantCulture) +
                "\r\nscale=" + Ui.Scale.ToString(CultureInfo.InvariantCulture) + "\r\nclient=" + ClientSize + "\r\n" +
                GpuPreviewTrace());
            File.AppendAllText(path + ".meta", "copyInfo=" + _traceCopyInfo + "\r\n");
        }
    }

    partial class MainForm
    {
        internal static void TraceStartup(string stage)
        {
            string name = ValidatedPlaybackTracePath();
            if (string.IsNullOrEmpty(name)) return;
            try { File.AppendAllText(name + ".startup", DateTime.UtcNow.ToString("O") + " " + stage + "\r\n"); }
            catch { }
        }
        // Only the explicit --beatmap diagnostic route calls this. Environment variables
        // must opt in AND isolate all data; ordinary launches never alter playback or exit.
        internal void StartPlaybackTraceIfRequested()
        {
            string output = ValidatedPlaybackTracePath();
            if (output == null) return;
            string svMode = Environment.GetEnvironmentVariable("SP_PLAYBACK_SV_EFFECTS");
            if (svMode == "on" || svMode == "off")
                for (int i = 0; i < 2; i++) _svEffectChecks[i].Checked = svMode == "on";
            double seek = TraceNumber("SP_PLAYBACK_START", 199000, 0, 3600000);
            double seconds = TraceNumber("SP_PLAYBACK_SECONDS", 20, 5, 60);
            double span = TraceNumber("SP_PLAYBACK_SPAN", 4000, 100, 60000);
            // Only this isolated instance is muted; audio still decodes and uses its real device clock.
            _beatmapPreview.VolumePercent = 0;
            _beatmapPreview.TargetFrameRate = 240;
            _beatmapPreview.PreviewSpanMs = span;
            WindowState = FormWindowState.Maximized;
            TraceStartup("trace timer initialized");
            Timer timer = new Timer();
            timer.Interval = 100;
            Stopwatch elapsed = Stopwatch.StartNew();
            System.Threading.Timer deadline = null;
            timer.Tick += delegate
            {
                if (elapsed.Elapsed.TotalSeconds >= 2)
                {
                    timer.Stop();
                    TraceStartup("before seek/play");
                    _beatmapPreview.ScrollToTime(Math.Max(0, seek - 2000));
                    _beatmapPreview.Play();
                    TraceStartup("after play");
                    _beatmapPreview.BeginPlaybackTrace();
                    // Thread timer can post a bounded stop even when WM_TIMER is starved.
                    // Raw samples include 2s warmup; analysis excludes them by QPC timestamp.
                    deadline = new System.Threading.Timer(delegate
                    {
                        try { BeginInvoke(new Action(delegate
                        {
                            _beatmapPreview.EndPlaybackTrace(output);
                            _beatmapPreview.Pause();
                            deadline.Dispose(); timer.Dispose();
                            Dispose(); // isolated fixture; not an exit/save-path test
                            Application.ExitThread();
                        })); } catch { }
                    }, null, (int)((seconds + 2) * 1000), System.Threading.Timeout.Infinite);
                }
            };
            FormClosed += delegate { timer.Stop(); timer.Dispose(); if (deadline != null) deadline.Dispose(); };
            timer.Start();
        }
        static string ValidatedPlaybackTracePath()
        {
            try
            {
                string name = Environment.GetEnvironmentVariable("SP_PLAYBACK_TRACE");
                string data = Environment.GetEnvironmentVariable("SP_DATA");
                string temp = Environment.GetEnvironmentVariable("TEMP");
                string tmp = Environment.GetEnvironmentVariable("TMP");
                if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(data) || string.IsNullOrEmpty(temp) ||
                    !string.Equals(temp, tmp, StringComparison.OrdinalIgnoreCase)) return null;
                string root = Path.GetFullPath(temp).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                string fullData = Path.GetFullPath(data).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                string output = Path.GetFullPath(name);
                return fullData.StartsWith(root, StringComparison.OrdinalIgnoreCase) &&
                    output.StartsWith(fullData, StringComparison.OrdinalIgnoreCase) ? output : null;
            }
            catch (ArgumentException) { return null; }
            catch (NotSupportedException) { return null; }
            catch (IOException) { return null; }
            catch (System.Security.SecurityException) { return null; }
        }
        static double TraceNumber(string name, double fallback, double min, double max)
        {
            double value;
            if (!double.TryParse(Environment.GetEnvironmentVariable(name), NumberStyles.Float,
                CultureInfo.InvariantCulture, out value) || double.IsNaN(value) || double.IsInfinity(value)) return fallback;
            return Math.Max(min, Math.Min(max, value));
        }
    }
}
