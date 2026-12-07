using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        const BindingFlags RuntimePrivate = BindingFlags.Instance | BindingFlags.NonPublic;

        static void RunSection_99()
        {
            TestRuntimeAudioTail();
            TestRuntimeAudioCompensation();
            TestRuntimeDirectAudioSamples();
            TestRuntimeUiLatency();
            TestRuntimeDetachedEditors();
            if (Environment.GetEnvironmentVariable("SP_AUDIO_TEST") == "1") TestRuntimeAudioSwapAfterEof();
        }

        static void TestRuntimeAudioTail()
        {
            const int rate = 8000, startFrame = rate / 2;
            foreach (string mode in new[] { "resample", "WSOLA", "direct" })
            {
                using (var source = new UnknownLengthSource(new SineSource(rate, 1, 1.0, 100)))
                using (var renderer = mode == "direct" ? (PcmStreamRenderer)new DirectPcmRenderer(source, startFrame)
                    : mode == "WSOLA" ? (PcmStreamRenderer)new WsolaStretcher(source, 1.0, startFrame)
                    : new ResampleStretcher(source, 1.0, startFrame))
                {
                    var buffer = new float[128];
                    int reads = 0;
                    while (reads++ < 100 && renderer.Read(buffer, 0, buffer.Length) > 0) { }
                    Check("unknown-length audio after nonzero seek keeps the EOF tail (" + mode + ")",
                        reads < 100 && renderer.PositionMs >= 1250 && renderer.PositionMs < 1320,
                        "end=" + renderer.PositionMs + " ms");
                }
            }

            var ogg = AudioSamplePath("1615491 Camellia - Glitch Nerds (Evening's Extended Mix)", "audio.ogg");
            if (ogg == null)
            {
                Check("OGG seek fixture is present", false, "missing Glitch Nerds audio.ogg");
                return;
            }
            try
            {
                using (var source = new OggPcmSource(ogg))
                {
                    long chartFrame = source.TotalFrames + source.SampleRate;
                    using (var renderer = new DirectPcmRenderer(source, chartFrame))
                    {
                        var buffer = new float[32 * source.Channels];
                        int frames = renderer.Read(buffer, 0, 32);
                        Check("seeking charts past OGG EOF keeps the chart clock and stops at audio EOF",
                            renderer.StartMs == chartFrame * 1000.0 / source.SampleRate && renderer.IsExhausted &&
                            frames == 0 && renderer.PositionMs == renderer.StartMs,
                            "start=" + renderer.StartMs + " exhausted=" + renderer.IsExhausted);
                    }
                }
            }
            catch (Exception error)
            {
                Check("seeking charts past OGG EOF keeps the chart clock and stops at audio EOF", false, error.GetType().Name + ": " + error.Message);
            }
        }

        static void TestRuntimeAudioCompensation()
        {
            int previous = GlobalSettings.AudioAdvanceMs;
            try
            {
                var source = new SineSource(48000, 2, 4.0, 200);
                var frame = typeof(SineSource).GetField("_frame", RuntimePrivate);
                var create = typeof(BeatmapAudio).GetMethod("CreateRendererAt", RuntimePrivate);
                using (var audio = new BeatmapAudio())
                {
                    audio.LoadSourceForTest(source, 4000);
                    foreach (int advanceMs in new[] { -125, 0, 135 })
                    {
                        GlobalSettings.AudioAdvanceMs = advanceMs;
                        foreach (double speed in new[] { 0.2, 0.5, 1.0 })
                        foreach (bool keepPitch in new[] { false, true })
                        using (var renderer = (PcmStreamRenderer)create.Invoke(audio, new object[] { 500.0, speed, keepPitch }))
                        {
                            long decodedFrame = (long)frame.GetValue(source);
                            long expected = 24000 + (long)Math.Round(advanceMs * speed * 48);
                            Check("audio compensation preserves chart seek and offsets decoder " + advanceMs + "ms at "
                                + speed + "x (keep pitch " + keepPitch + ")", decodedFrame == expected && renderer.StartMs == 500,
                                "decoder=" + decodedFrame + " expected=" + expected + " chart=" + renderer.StartMs);
                        }
                    }
                }
            }
            finally { GlobalSettings.AudioAdvanceMs = previous; }
        }

        static void TestRuntimeDirectAudioSamples()
        {
            const int rate = 8000, channels = 2, requestedFrames = 701, offsetFrames = 3;
            const int startMs = 500;
            int previous = GlobalSettings.AudioAdvanceMs;
            try
            {
                var create = typeof(BeatmapAudio).GetMethod("CreateRendererAt", RuntimePrivate);
                using (var audio = new BeatmapAudio())
                using (var expectedSource = new SineSource(rate, channels, 1.0, 173))
                {
                    audio.LoadSourceForTest(new DirectAudioShortReads(new SineSource(rate, channels, 1.0, 173)), 1000);
                    var expected = new float[requestedFrames * channels];
                    foreach (int advanceMs in new[] { -125, 0, 135 })
                    foreach (bool keepPitch in new[] { false, true })
                    {
                        GlobalSettings.AudioAdvanceMs = advanceMs;
                        using (var renderer = (PcmStreamRenderer)create.Invoke(audio, new object[] { (double)startMs, 1.0, keepPitch }))
                        {
                            var buffer = Enumerable.Repeat(2f, (requestedFrames + offsetFrames + 1) * channels).ToArray();
                            expectedSource.SeekToFrame((startMs + advanceMs) * rate / 1000);
                            expectedSource.Read(expected, 0, expected.Length);
                            for (int i = 1; i < expected.Length; i += channels) expected[i] = -expected[i];
                            int frames = renderer.Read(buffer, offsetFrames, requestedFrames);
                            Check("1x audio copies compensated stereo PCM and preserves its chart clock ("
                                + advanceMs + " ms, keep pitch " + keepPitch + ")",
                                renderer is DirectPcmRenderer && frames == requestedFrames &&
                                expected.SequenceEqual(buffer.Skip(offsetFrames * channels).Take(expected.Length)) &&
                                buffer.Take(offsetFrames * channels).All(s => s == 2f) && buffer[buffer.Length - 1] == 2f &&
                                renderer.OutputFrames == frames && renderer.StartMs == startMs &&
                                renderer.PositionMs == startMs + requestedFrames * 1000.0 / rate, "frames=" + frames);
                        }
                    }
                }
            }
            finally { GlobalSettings.AudioAdvanceMs = previous; }
        }

        sealed class DirectAudioShortReads : IPcmSource
        {
            readonly IPcmSource _inner;

            internal DirectAudioShortReads(IPcmSource inner) { _inner = inner; }
            public int SampleRate { get { return _inner.SampleRate; } }
            public int Channels { get { return _inner.Channels; } }
            public long TotalFrames { get { return _inner.TotalFrames; } }
            public int Read(float[] buffer, int offset, int count)
            {
                int read = _inner.Read(buffer, offset, Math.Min(count, 113 * Channels));
                for (int i = offset + 1; i < offset + read; i += Channels) buffer[i] = -buffer[i];
                return read;
            }
            public void SeekToFrame(long frame) { _inner.SeekToFrame(frame); }
            public void Dispose() { _inner.Dispose(); }
        }

        static void TestRuntimeUiLatency()
        {
            using (var preview = new BeatmapPreview())
            {
                var handle = preview.Handle;
                var playing = typeof(BeatmapPreview).GetField("_playing", RuntimePrivate);
                var post = typeof(BeatmapPreview).GetMethod("OnHiResTick", RuntimePrivate);
                playing.SetValue(preview, true);
                try { post.Invoke(preview, new object[] { null }); }
                finally { playing.SetValue(preview, false); }
                Thread.Sleep(10);
                Application.DoEvents();
                Check("preview UI latency average uses the same units as the last queued callback",
                    preview.UiTickLatencyLastMs > 0 && Math.Abs(preview.UiTickLatencyAverageMs - preview.UiTickLatencyLastMs) < 0.001,
                    "average=" + preview.UiTickLatencyAverageMs + " last=" + preview.UiTickLatencyLastMs + " handle=" + handle);
            }
        }

        static void TestRuntimeDetachedEditors()
        {
            using (var main = new MainForm { StartPosition = FormStartPosition.Manual, Location = new Point(-20000, -20000) })
            {
                main.Show();
                Application.DoEvents();
                var pattern = (Button)typeof(MainForm).GetField("_viewPatternBtn", RuntimePrivate).GetValue(main);
                var beatmap = (Button)typeof(MainForm).GetField("_viewBeatmapBtn", RuntimePrivate).GetValue(main);
                var charts = (Control)typeof(MainForm).GetField("_charts", RuntimePrivate).GetValue(main);
                var host = (Control)typeof(MainForm).GetField("_beatmapHost", RuntimePrivate).GetValue(main);
                var patternTree = (Control)typeof(MainForm).GetField("_patternManager", RuntimePrivate).GetValue(main);
                var beatmapTabs = (Control)typeof(MainForm).GetField("_beatmapTabs", RuntimePrivate).GetValue(main);

                pattern.ContextMenuStrip.Items[0].PerformClick();
                beatmap.ContextMenuStrip.Items[0].PerformClick();
                var patternWindow = charts.FindForm();
                var beatmapWindow = host.FindForm();
                if (patternWindow == null || beatmapWindow == null || patternWindow == main || beatmapWindow == main || patternWindow == beatmapWindow)
                {
                    Check("pattern and beatmap detach independently", false, "missing separate editor windows");
                    return;
                }
                Check("detached editors use independent ordinary top-level windows",
                    patternWindow.Owner == null && beatmapWindow.Owner == null && !patternWindow.TopMost && !beatmapWindow.TopMost &&
                    patternTree.FindForm() == patternWindow && beatmapTabs.FindForm() == beatmapWindow && main.OwnedForms.Length == 0, "");
                TkrActivate(beatmapWindow.Handle);
                bool openedPattern = (bool)typeof(MainForm).GetMethod("ActivatePatternForTreeNavigation", RuntimePrivate).Invoke(main, null);
                Application.DoEvents();
                Check("pattern navigation activates the actual detached pattern window",
                    openedPattern && (Form.ActiveForm == patternWindow || patternWindow.ContainsFocus),
                    "opened=" + openedPattern + " active=" + (Form.ActiveForm == null ? "none" : Form.ActiveForm.Text) +
                    " focused=" + patternWindow.ContainsFocus);

                main.WindowState = FormWindowState.Minimized;
                Application.DoEvents();
                Check("minimizing main keeps detached editors visible", patternWindow.Visible && beatmapWindow.Visible &&
                    patternWindow.WindowState != FormWindowState.Minimized && beatmapWindow.WindowState != FormWindowState.Minimized, "");
                main.WindowState = FormWindowState.Normal;

                var key = Message.Create(patternWindow.Handle, 0x0100, new IntPtr((int)Keys.F12), IntPtr.Zero);
                patternWindow.GetType().GetMethod("ProcessCmdKey", RuntimePrivate).Invoke(patternWindow, new object[] { key, Keys.F12 });
                Check("detached F12 rehomes the original pattern editor and its tree", patternWindow.IsDisposed && charts.FindForm() == main &&
                    patternTree.FindForm() == main && host.FindForm() == beatmapWindow, "");

                var body = beatmapWindow.Controls.OfType<TableLayoutPanel>().Single();
                ((Button)body.GetControlFromPosition(0, 2)).PerformClick();
                Check("restore button rehomes the original beatmap editor and its tabs", beatmapWindow.IsDisposed && host.FindForm() == main &&
                    beatmapTabs.FindForm() == main && charts.FindForm() == main, "");

                // Enter through either editor's real menu, starting with both windows detached.
                pattern.ContextMenuStrip.Items[0].PerformClick();
                beatmap.ContextMenuStrip.Items[0].PerformClick();
                patternWindow = charts.FindForm();
                beatmapWindow = host.FindForm();
                beatmap.ContextMenuStrip.Items["showBothEditors"].PerformClick();
                Application.DoEvents();
                var left = (Control)typeof(MainForm).GetField("_leftPanel", RuntimePrivate).GetValue(main);
                var cycle = (Control)typeof(MainForm).GetField("_cycle", RuntimePrivate).GetValue(main);
                var output = (Control)typeof(MainForm).GetField("_noteOutputPanel", RuntimePrivate).GetValue(main);
                var manager = (Control)typeof(MainForm).GetField("_mappingPane", RuntimePrivate).GetValue(main);
                var viewport = (Control)typeof(MainForm).GetField("_combinedViewport", RuntimePrivate).GetValue(main);
                Check("combined editor docks both windows, shows real pattern editor to the right of the beatmap tree",
                    patternWindow.IsDisposed && beatmapWindow.IsDisposed && host.Visible && manager.Visible && beatmapTabs.Visible &&
                    viewport.Visible && manager.Right <= viewport.Left && viewport.Contains(left) && left.Visible && cycle.Visible &&
                    !patternTree.Visible && !output.Visible, "");
                var grid = (PatternGrid)typeof(MainForm).GetField("_grid", RuntimePrivate).GetValue(main);
                grid.Focus();
                var row = grid.Rows[grid.Rows.Add("", "0.5", "1")].Cells[2];
                row.Value = "4.25";
                beatmap.PerformClick();
                Check("switching from combined to beatmap returns the edited controls to the pattern page",
                    !viewport.Visible && charts.Contains(left) && charts.Contains(cycle) && host.Visible, "");
                pattern.PerformClick();
                Check("the full pattern page retains the edited cell and restores its tree and output",
                    patternTree.Visible && output.Visible && Convert.ToString(row.Value) == "4.25", "");
                pattern.ContextMenuStrip.Items["showBothEditors"].PerformClick();
                pattern.ContextMenuStrip.Items["showBothEditors"].PerformClick();
                Check("second Show Both click restores the active single view", !viewport.Visible && host.Visible, "");

                pattern.ContextMenuStrip.Items[0].PerformClick();
                beatmap.ContextMenuStrip.Items[0].PerformClick();
                patternWindow = charts.FindForm();
                beatmapWindow = host.FindForm();
                bool detachedAgain = patternWindow != main && beatmapWindow != main && patternWindow != beatmapWindow;
                typeof(MainForm).GetMethod("CaptureUi", RuntimePrivate).Invoke(main, null);
                var docs = (System.Collections.Generic.List<Doc>)typeof(MainForm).GetField("_docs", RuntimePrivate).GetValue(main);
                Check("combined editor test has exactly one isolated project", docs.Count == 1, "");
                foreach (var doc in docs) doc.Dirty = false;
                main.Close();
                Check("closing main disposes both independent editor windows", detachedAgain && main.IsDisposed &&
                    patternWindow != null && patternWindow.IsDisposed && beatmapWindow != null && beatmapWindow.IsDisposed, "");
            }
        }

        static void TestRuntimeAudioSwapAfterEof()
        {
            if (!WaveOutSink.DeviceAvailable)
            {
                Console.WriteLine("SKIP runtime audio EOF device path (no waveOut output device)");
                return;
            }

            int previous = GlobalSettings.AudioAdvanceMs;
            try
            {
                GlobalSettings.AudioAdvanceMs = 0;
                using (var audio = new BeatmapAudio())
                {
                    audio.LoadSourceForTest(new SineSource(48000, 2, 0.5, 200), 500);
                    audio.Muted = true;
                    Check("EOF device test starts a muted stream", audio.Play(450, 1.0, false), audio.DebugState);
                    if (!audio.IsPlaying) return;

                    Check("short stream reaches hardware drain", WaitForRuntimeAudio(delegate { return audio.IsDrained; }), audio.DebugState);
                    IntPtr device = audio.OutputHandle;
                    int opens = audio.DeviceOpenCount;
                    bool seek = audio.Seek(0);
                    Check("hot seek after EOF refills the same output device", seek && audio.OutputHandle == device && audio.DeviceOpenCount == opens &&
                        WaitForRuntimeAudio(delegate { return audio.PositionMs > 50; }), audio.DebugState);

                    Check("restarted stream drains again", WaitForRuntimeAudio(delegate { return audio.IsDrained; }), audio.DebugState);
                    audio.Pause();
                    audio.Seek(0);
                    audio.Resume();
                    Check("seek during pause after EOF resumes on the original device", audio.OutputHandle == device && audio.DeviceOpenCount == opens &&
                        WaitForRuntimeAudio(delegate { return audio.PositionMs > 50; }), audio.DebugState);
                }
            }
            finally { GlobalSettings.AudioAdvanceMs = previous; }
        }

        static bool WaitForRuntimeAudio(Func<bool> ready)
        {
            var watch = Stopwatch.StartNew();
            while (!ready())
            {
                if (watch.ElapsedMilliseconds >= 2000) return false;
                Thread.Sleep(5);
            }
            return true;
        }
    }
}
