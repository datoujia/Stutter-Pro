using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        // ==================================================================
        // 58. 谱面预览控件（阶段4 第二步 T15/T16 改造后）：
        //     倒置 + 判定线底部 20% + 21 级对数缩放 + 时间轴（当前时间/播放/倍速）。
        //
        // 样例谱面放在 verification/fixtures/sample_4k.osu，由验证入口统一定位。
        // 找不到时只打印 SKIP、仍跑不依赖文件的纯逻辑用例——把 exe 拷到临时目录
        // 单独跑（并发验证时常见）不会误报 FAIL。
        // ==================================================================
        static void RunSection_58()
        {
            using (var tone = new SineSource(1000, 1, 1, 50))
            {
                var raw = new float[5];
                tone.SeekToFrame(7);
                tone.Read(raw, 0, 5);
                var shifted = new float[5];
                var ahead = new OffsetPcmSource(tone, 7);
                ahead.SeekToFrame(0);
                ahead.Read(shifted, 0, 5);
                Check("audio compensation: positive advances by exact samples",
                    Array.TrueForAll(new[] { 0, 1, 2, 3, 4 }, i => shifted[i] == raw[i]), "");
                var late = new OffsetPcmSource(tone, -3);
                late.SeekToFrame(0);
                late.Read(shifted, 0, 5);
                Check("audio compensation: negative inserts silence and retains the tail",
                    shifted[0] == 0 && shifted[1] == 0 && shifted[2] == 0 && shifted[4] != 0 && late.TotalFrames == 1003, "");
                late.SeekToFrame(10);
                late.Read(shifted, 0, 5);
                Check("audio compensation: seek uses chart coordinates", shifted[0] == raw[0] && shifted[4] == raw[4], "");
            }
            BeatmapPreview pv = null;
            try
            {
                string osu = SampleChartPath;
                bool hasSample = File.Exists(osu);

                pv = new BeatmapPreview();
                pv.Size = new Size(820, 620);
                Check("beatmap preview: empty before load", !pv.HasBeatmap && pv.NoteCount == 0 &&
                      BeatmapPreview.EmptyHint.Length > 0, null);

                // ---- T15 API 清理：删除「适应」与旧 Zoom/HeaderRects，只留 +/− 21 级 ----
                Check("beatmap preview: old fit/zoom API is gone, ladder API present",
                      typeof(BeatmapPreview).GetMethod("ZoomToFit") == null &&
                      typeof(BeatmapPreview).GetProperty("Zoom") == null &&
                      typeof(BeatmapPreview).GetProperty("PreviewSpanMs") != null &&
                      typeof(BeatmapPreview).GetProperty("PlaybackSpeed") != null &&
                      typeof(BeatmapPreview).GetMethod("TogglePlay") != null,
                      null);

                // ---- 有样例谱面才跑的数据用例 ---------------------------------
                if (hasSample)
                {
                    bool ok = pv.LoadBeatmap(osu);
                    Check("beatmap preview: load sample_4k.osu", ok && pv.HasBeatmap, pv.LastError);
                    Check("beatmap preview: successful load clears LastError",
                          pv.LastError.Length == 0, pv.LastError);
                    Check("beatmap preview: keys/notes from chart", pv.Keys == 4 && pv.NoteCount == 280,
                          "keys=" + pv.Keys + " notes=" + pv.NoteCount);
                    Check("beatmap preview: longest-time / LN count", pv.LongNoteCount == 10 &&
                          pv.FirstTimeMs == 1000 && pv.LastTimeMs == 20837,
                          "ln=" + pv.LongNoteCount + " first=" + pv.FirstTimeMs + " last=" + pv.LastTimeMs);
                    Check("beatmap preview: chart model is reachable",
                          pv.Chart != null && pv.Chart.TimingPoints.Count == 5, null);
                }
                else
                {
                    Console.WriteLine("SKIP  beatmap preview: sample_4k.osu not found (" + osu + ")");
                }

                // ---- T15：判定线在轨道区域**底部** 20%（顶部往下 80%）--------
                pv.RecalcLayout();
                Rectangle stage = pv.StageRect;
                int wantJudge = stage.Top + (int)Math.Round(stage.Height * (1.0 - BeatmapPreview.JudgeBottomRatio));
                Check("beatmap preview: judge line sits at the bottom 20% of the stage",
                      pv.JudgeY == wantJudge &&
                      pv.JudgeY > stage.Top + stage.Height * 0.7 &&
                      pv.JudgeY < stage.Bottom,
                      "judge=" + pv.JudgeY + " stage=" + stage);

                // ---- T15：竖直方向倒置（更晚在上、更早在下）------------------
                float yLater = pv.YOf(pv.TimeAtJudgeLine + 500);
                float yEarlier = pv.YOf(pv.TimeAtJudgeLine - 500);
                Check("beatmap preview: time axis is inverted (later on top, earlier below)",
                      yLater < yEarlier &&
                      Math.Abs(pv.YOf(pv.TimeAtJudgeLine) - pv.JudgeY) < 1.0,
                      "laterY=" + yLater + " earlierY=" + yEarlier + " judge=" + pv.JudgeY);
                Check("beatmap preview: time<->pixel roundtrip",
                      Math.Abs(pv.TimeAtY(pv.YOf(5000)) - 5000) < 0.05, "back=" + pv.TimeAtY(pv.YOf(5000)));

                // ---- T15：默认显示区间 2000ms；可见时间跨度 = PreviewSpanMs ----
                Check("beatmap preview: default preview span is 2000ms (level 10)",
                      Math.Abs(pv.PreviewSpanMs - 2000.0) < 1e-9 && pv.ZoomLevel == 10,
                      "span=" + pv.PreviewSpanMs + " level=" + pv.ZoomLevel);
                Check("beatmap preview: visible time span matches PreviewSpanMs",
                      Math.Abs((pv.TimeAtY(stage.Top) - pv.TimeAtY(stage.Bottom)) - pv.PreviewSpanMs) < 1e-6,
                      "span=" + (pv.TimeAtY(stage.Top) - pv.TimeAtY(stage.Bottom)) + " want=" + pv.PreviewSpanMs);

                // ---- T15：21 级对数梯级（与 C 的 BeatmapZoom 完全一致）--------
                bool ladderOk = true;
                string ladderDetail = "";
                for (int i = 0; i < 21; i++)
                {
                    double want = BeatmapZoom.SpanOfLevel(i);
                    double got = BeatmapPreview.SpanOfLevel(i);
                    int back = BeatmapPreview.LevelOfSpan(want);
                    if (Math.Abs(got - want) > 1e-9 || back != i)
                    {
                        ladderOk = false;
                        ladderDetail = "level=" + i + " want=" + want + " got=" + got + " back=" + back;
                        break;
                    }
                }
                Check("beatmap preview: 21-level log ladder matches BeatmapZoom", ladderOk, ladderDetail);
                Check("beatmap preview: ladder ends are 200 / 2000 / 20000 ms",
                      Math.Abs(BeatmapPreview.SpanOfLevel(0) - 200) < 1e-9 &&
                      Math.Abs(BeatmapPreview.SpanOfLevel(10) - 2000) < 1e-9 &&
                      Math.Abs(BeatmapPreview.SpanOfLevel(20) - 20000) < 1e-9, null);
                Check("beatmap preview: ladder step is x10^(1/10)",
                      Math.Abs(BeatmapPreview.SpanOfLevel(11) / BeatmapPreview.SpanOfLevel(10) -
                               Math.Pow(10.0, 0.1)) < 1e-9, null);

                // ---- T32：+ = 放大（区间缩短）/ − = 缩小（区间拓宽）---------
                pv.PreviewSpanMs = 2000;
                pv.ZoomIn();
                Check("beatmap preview: zoom-in (+) shortens span one ladder level (T32)",
                      pv.ZoomLevel == 9 && Math.Abs(pv.PreviewSpanMs - BeatmapZoom.SpanOfLevel(9)) < 1e-9,
                      "level=" + pv.ZoomLevel + " span=" + pv.PreviewSpanMs);
                pv.ZoomOut();
                pv.ZoomOut();
                Check("beatmap preview: zoom-out (-) widens span one level each (T32)", pv.ZoomLevel == 11 &&
                      Math.Abs(pv.PreviewSpanMs - BeatmapZoom.SpanOfLevel(11)) < 1e-9,
                      "level=" + pv.ZoomLevel);
                pv.PreviewSpanMs = 200;
                pv.ZoomIn();
                Check("beatmap preview: cannot zoom in past 200ms",
                      pv.ZoomLevel == 0 && Math.Abs(pv.PreviewSpanMs - 200) < 1e-9,
                      "level=" + pv.ZoomLevel);
                pv.PreviewSpanMs = 20000;
                pv.ZoomOut();
                Check("beatmap preview: cannot zoom out past 20000ms",
                      pv.ZoomLevel == 20 && Math.Abs(pv.PreviewSpanMs - 20000) < 1e-9,
                      "level=" + pv.ZoomLevel);
                pv.PreviewSpanMs = 5000;
                int snapLevel = BeatmapZoom.LevelOfSpan(5000);
                Check("beatmap preview: PreviewSpanMs snaps to the nearest ladder level",
                      pv.ZoomLevel == snapLevel &&
                      Math.Abs(pv.PreviewSpanMs - BeatmapZoom.SpanOfLevel(snapLevel)) < 1e-9,
                      "level=" + pv.ZoomLevel + " span=" + pv.PreviewSpanMs + " want=" + snapLevel);
                pv.PreviewSpanMs = 123456;      // 越界夹到 20000
                bool clampHi = Math.Abs(pv.PreviewSpanMs - 20000) < 1e-9;
                pv.PreviewSpanMs = 1;           // 小于下限 → 夹到 200ms（不是默认值）
                bool clampLo = Math.Abs(pv.PreviewSpanMs - 200) < 1e-9;
                pv.PreviewSpanMs = 0;           // 非法值（<=0）→ 回落默认 2000ms
                Check("beatmap preview: PreviewSpanMs clamps / falls back to default",
                      clampHi && clampLo && Math.Abs(pv.PreviewSpanMs - 2000) < 1e-9,
                      "hi=" + clampHi + " lo=" + clampLo + " now=" + pv.PreviewSpanMs);

                // ---- T15：PreviewSpanChanged（A 写回项目文件的触发点）---------
                int spanEvents = 0;
                EventHandler onSpan = delegate { spanEvents++; };
                pv.PreviewSpanChanged += onSpan;
                pv.PreviewSpanMs = 2000;
                int beforeEvents = spanEvents;
                pv.ZoomIn();
                pv.ZoomOut();
                pv.PreviewSpanChanged -= onSpan;
                Check("beatmap preview: PreviewSpanChanged fires on ladder changes",
                      spanEvents >= beforeEvents + 2, "events=" + spanEvents);
                pv.PreviewSpanMs = 2000;

                // ---- T16：倍速 0.2–1.0x，0.1 步进，默认 1.0x -------------------
                Check("beatmap preview: default playback speed is 1.0x",
                      Math.Abs(pv.PlaybackSpeed - 1.0) < 1e-9 && pv.SpeedStepIndex == 8,
                      "" + pv.PlaybackSpeed);
                pv.PlaybackSpeed = 0.2;
                bool speedMin = Math.Abs(pv.PlaybackSpeed - 0.2) < 1e-9 && pv.SpeedStepIndex == 0;
                pv.PlaybackSpeed = 0.55;
                bool speedSnap = Math.Abs(pv.PlaybackSpeed - 0.6) < 1e-9;
                pv.PlaybackSpeed = 2.5;
                bool speedHi = Math.Abs(pv.PlaybackSpeed - 1.0) < 1e-9;
                pv.PlaybackSpeed = 0.05;
                bool speedLo = Math.Abs(pv.PlaybackSpeed - 0.2) < 1e-9;
                Check("beatmap preview: speed clamps to [0.2,1.0] and snaps to 0.1",
                      speedMin && speedSnap && speedHi && speedLo,
                      "snap=" + speedSnap + " hi=" + speedHi + " lo=" + speedLo);
                pv.PlaybackSpeed = 1.0;

                // ---- T16：时间轴布局（时间在左、播放键在右、倍速条再右）-------
                pv.RecalcLayout();
                Rectangle axis = pv.AxisRect;
                Rectangle timeRect = pv.TimeTextRect;
                Rectangle playRect = pv.PlayButtonRect;
                Rectangle speedTrackRect = pv.SpeedTrackRect;
                Check("beatmap preview: timeline layout = time left, play button, speed bar",
                      axis.Contains(timeRect) && axis.Contains(playRect) && axis.Contains(speedTrackRect) &&
                      timeRect.Left >= axis.Left && timeRect.Right <= playRect.Left &&
                      playRect.Right <= speedTrackRect.Left && speedTrackRect.Right <= axis.Right,
                      "axis=" + axis + " time=" + timeRect + " play=" + playRect + " speed=" + speedTrackRect);
                Rectangle timelineRect = pv.TimelineRect;
                Check("beatmap preview: single-line timeline has a separate operable seek hit area",
                      pv.TimelineVisible && axis.Contains(timelineRect) &&
                      timelineRect.Left >= timeRect.Right && timelineRect.Right <= playRect.Left &&
                      timelineRect.Width > Ui.S(100) && timelineRect.Height == 1 &&
                      axis.Contains(pv.TimelineHitRect) && pv.TimelineHitRect.Height >= pv.PreviewLayoutPixel(20),
                      "timeline=" + timelineRect + " axis=" + axis);
                if (hasSample)
                {
                    // T32：概览条左端 = 音频原点 0:00.000（不是首 note 时间）
                    Check("beatmap preview: timeline overview maps whole chart with playhead inside (T21/T32)",
                          pv.TimelineStartMs == 0 && pv.TimelineStartMs != pv.FirstTimeMs &&
                          pv.TimelineEndMs == pv.LastTimeMs &&
                          pv.PlayheadX >= timelineRect.Left && pv.PlayheadX <= timelineRect.Right,
                          "start=" + pv.TimelineStartMs + " end=" + pv.TimelineEndMs +
                          " first=" + pv.FirstTimeMs + " x=" + pv.PlayheadX + " bar=" + timelineRect);
                }
                Check("beatmap preview: play button text follows playback state",
                      pv.PlayButtonText == "播放" && !pv.IsPlaying, pv.PlayButtonText);
                Check("beatmap preview: speed drag bar maps ends to 0.2x / 1.0x",
                      pv.SpeedStepAtX(speedTrackRect.Left) == 0 &&
                      pv.SpeedStepAtX(speedTrackRect.Right) == 8 &&
                      pv.SpeedStepAtX(speedTrackRect.Left + speedTrackRect.Width / 2) >= 3 &&
                      pv.SpeedStepAtX(speedTrackRect.Left + speedTrackRect.Width / 2) <= 5,
                      "left=" + pv.SpeedStepAtX(speedTrackRect.Left) +
                      " mid=" + pv.SpeedStepAtX(speedTrackRect.Left + speedTrackRect.Width / 2) +
                      " right=" + pv.SpeedStepAtX(speedTrackRect.Right));

                // ---- T16：播放/暂停状态机 + 内部时钟（无音频降级路径）---------
                if (hasSample)
                {
                    pv.PlaybackSpeed = 1.0;
                    pv.ScrollToTime(pv.FirstTimeMs + 1000);
                    int tStart = pv.TimeAtJudgeLine;
                    int playheadBefore = pv.PlayheadX;
                    pv.Play();
                    Check("beatmap preview: play sets the playing state / button text",
                          pv.IsPlaying && pv.PlayButtonText == "暂停",
                          "playing=" + pv.IsPlaying + " text=" + pv.PlayButtonText);
                    pv.AdvancePlayback(1000);
                    Check("beatmap preview: internal clock advances judge time at 1x",
                          Math.Abs(pv.TimeAtJudgeLine - (tStart + 1000)) <= 2,
                          "start=" + tStart + " now=" + pv.TimeAtJudgeLine);
                    Check("beatmap preview: timeline playhead follows playback automatically (T21)",
                          pv.PlayheadX > playheadBefore,
                          "before=" + playheadBefore + " now=" + pv.PlayheadX + " t=" + pv.TimeAtJudgeLine);
                    pv.Pause();
                    int tPaused = pv.TimeAtJudgeLine;
                    pv.AdvancePlayback(1000);
                    Check("beatmap preview: pause stops the clock",
                          !pv.IsPlaying && pv.PlayButtonText == "播放" && pv.TimeAtJudgeLine == tPaused,
                          "paused=" + tPaused + " now=" + pv.TimeAtJudgeLine);

                    pv.ScrollToTime(pv.FirstTimeMs + 1000);
                    pv.PlaybackSpeed = 0.5;
                    int tHalf0 = pv.TimeAtJudgeLine;
                    pv.Play();
                    pv.AdvancePlayback(1000);
                    Check("beatmap preview: clock speed follows the speed slider",
                          Math.Abs(pv.TimeAtJudgeLine - (tHalf0 + 500)) <= 2,
                          "start=" + tHalf0 + " now=" + pv.TimeAtJudgeLine);
                    pv.Pause();
                    pv.PlaybackSpeed = 1.0;

                    pv.ScrollToTime(pv.LastTimeMs - 100);
                    pv.Play();
                    pv.AdvancePlayback(1000);
                    Check("beatmap preview: playback auto-stops at the chart end",
                          !pv.IsPlaying && Math.Abs(pv.TimeAtJudgeLine - pv.LastTimeMs) <= 1,
                          "judge=" + pv.TimeAtJudgeLine + " last=" + pv.LastTimeMs);

                    // T21：播放中滚轮不再被忽略——吸附到节拍线并保持播放（内部时钟路径）
                    pv.ScrollToTime(pv.FirstTimeMs + 1000);
                    pv.Play();
                    int tWheel0 = pv.TimeAtJudgeLine;
                    pv.WheelScroll(-120, false);    // 下滚 = 更晚
                    int tWheel1 = pv.TimeAtJudgeLine;
                    bool wheelPlaying = pv.IsPlaying;
                    pv.Pause();
                    Check("beatmap preview: wheel while playing seeks the judge line and keeps playing",
                          wheelPlaying && tWheel1 > tWheel0,
                          "before=" + tWheel0 + " after=" + tWheel1 + " playing=" + wheelPlaying);
                }

                // ---- 当前时间文字（时间轴左侧，1ms 精度；T26 默认 mm:ss.mmm）----
                Check("beatmap preview: current time label is mm:ss.mmm (T26)",
                      BeatmapPreview.TimeLabel(83456) == "01:23.456" &&
                      BeatmapPreview.TimeLabel(999) == "00:00.999" &&
                      BeatmapPreview.TimeLabel(61001) == "01:01.001",
                      BeatmapPreview.TimeLabel(83456) + " / " + BeatmapPreview.TimeLabel(999) +
                      " / " + BeatmapPreview.TimeLabel(61001));
                if (hasSample)
                {
                    pv.ScrollToTime(12345);
                    Check("beatmap preview: current time label tracks the judge line",
                          pv.CurrentTimeLabel == "00:12.345" &&
                          pv.CurrentTimeLabel == BeatmapPreview.TimeLabel(pv.TimeAtJudgeLine),
                          pv.CurrentTimeLabel);
                }

                // ---- 有谱面时的拍线 / 滚动 / 滚轮 ---------------------------
                if (hasSample)
                {
                    List<double> b1 = pv.BeatLines(1000, 2000, 4);
                    Check("beatmap preview: beat lines 1/4 within 1s",
                          b1.Count == 13 && Math.Abs(b1[0] - 1000) < 1e-6 &&
                          Math.Abs(b1[b1.Count - 1] - 2000) < 1e-6,
                          "count=" + b1.Count);
                    if (b1.Count >= 2)
                        Check("beatmap preview: beat line spacing = beat/4",
                              Math.Abs(b1[1] - b1[0] - 333.333333333333 / 4) < 1e-3,
                              (b1[1] - b1[0]).ToString(CultureInfo.InvariantCulture));
                    List<double> b2 = pv.BeatLines(6300, 6400, 1);
                    Check("beatmap preview: green line does not reset the beat grid",
                          b2.Count == 1 && Math.Abs(b2[0] - 6333.3333333) < 0.01,
                          "count=" + b2.Count);
                    pv.BeatDivisor = 8;
                    Check("beatmap preview: divisor 1/8 gives double the lines",
                          pv.BeatLines(1000, 1170, 8).Count == 5 &&
                          pv.BeatLines(1000, 1170, 4).Count == 3, null);
                    pv.BeatDivisor = 4;

                    // T38：滚轮/滚动限制在 [0, 时间轴末尾]（不再允许负值/越末尾）
                    pv.ScrollToTime(-999999);
                    int lo = pv.TimeAtJudgeLine;
                    pv.ScrollToTime(9999999);
                    int hi = pv.TimeAtJudgeLine;
                    Check("beatmap preview: scroll clamps to [0, timeline end] (T38)",
                          lo == 0 && hi == pv.TimelineEndMs, "lo=" + lo + " hi=" + hi +
                          " end=" + pv.TimelineEndMs);

                    // T21：滚轮吸附节拍细分线（sample_4k：红线 1000ms 起、180BPM、1/4 = 83.333ms）
                    // 方向沿用 T19/T20：向下滚（Delta<0）= 更晚时间，向上滚 = 更早时间
                    pv.BeatDivisor = 4;
                    pv.ScrollToTime(5000);
                    int t0 = pv.TimeAtJudgeLine;
                    pv.WheelScroll(-120, false);
                    int t1 = pv.TimeAtJudgeLine;
                    pv.WheelScroll(120, false);
                    int t2 = pv.TimeAtJudgeLine;
                    double gridStep = 333.333333333 / 4.0;
                    Check("beatmap preview: wheel down/up snaps later/earlier to subdivision lines",
                          Math.Abs(t0 - 5000) <= 1 &&
                          Math.Abs(t1 - (5000 + gridStep)) <= 1 &&
                          Math.Abs(t2 - 5000) <= 1,
                          "t0=" + t0 + " t1=" + t1 + " t2=" + t2 + " step=" + gridStep);

                    // T21/T32：时间轴播放头跟随判定线（左端=音频原点 0:00.000）
                    pv.RecalcLayout();
                    Rectangle tl = pv.TimelineRect;
                    pv.ScrollToTime(0);
                    int xStart = pv.PlayheadX;
                    pv.ScrollToTime(pv.LastTimeMs / 2);
                    int xMid = pv.PlayheadX;
                    pv.ScrollToTime(pv.LastTimeMs);
                    int xEnd = pv.PlayheadX;
                    Check("beatmap preview: timeline playhead follows the judge line",
                          Math.Abs(xStart - tl.Left) <= 1 && Math.Abs(xEnd - tl.Right) <= 1 &&
                          xMid > xStart + tl.Width / 4 && xMid < xEnd - tl.Width / 4,
                          "start=" + xStart + " mid=" + xMid + " end=" + xEnd + " bar=" + tl);
                }

                // ---- T21：用户示例（格线 500/600/700/800/900ms）吸附 + Shift×4 + 拖动 seek ----
                BeatmapPreview snap = new BeatmapPreview();
                snap.Size = new Size(820, 620);
                bool snapOk = snap.LoadBeatmapText(
                    "osu file format v14\r\n[General]\r\nMode: 3\r\n[Difficulty]\r\nCircleSize:4\r\n" +
                    "[TimingPoints]\r\n500,400,4,0,0,100,1,0\r\n[HitObjects]\r\n" +
                    "64,192,600,1,0,0:0:0:0:\r\n192,192,1200,1,0,0:0:0:0:\r\n" +
                    "256,192,2400,1,0,0:0:0:0:\r\n320,192,4200,1,0,0:0:0:0:\r\n");
                if (snapOk)
                {
                    snap.RecalcLayout();
                    snap.BeatDivisor = 4;   // 红线 500ms + 400ms/拍 → 格线 500/600/700/800/900...
                    // 方向：下滚(-120)=更晚、上滚(120)=更早；对应判定线/视图“向上 800、向下 600”
                    snap.ScrollToTime(700);
                    snap.WheelScroll(-120, false);
                    int sLater = snap.TimeAtJudgeLine;
                    snap.ScrollToTime(700);
                    snap.WheelScroll(120, false);
                    int sEarlier = snap.TimeAtJudgeLine;
                    Check("beatmap preview: wheel snap example: 700 -> later 800 / earlier 600",
                          Math.Abs(sLater - 800) <= 1 && Math.Abs(sEarlier - 600) <= 1,
                          "later=" + sLater + " earlier=" + sEarlier);

                    snap.ScrollToTime(650);
                    snap.WheelScroll(120, false);
                    int s650Earlier = snap.TimeAtJudgeLine;
                    snap.ScrollToTime(650);
                    snap.WheelScroll(-120, false);
                    int s650Later = snap.TimeAtJudgeLine;
                    Check("beatmap preview: wheel snap between lines: 650 -> earlier 600 / later 700",
                          Math.Abs(s650Earlier - 600) <= 1 && Math.Abs(s650Later - 700) <= 1,
                          "earlier=" + s650Earlier + " later=" + s650Later);

                    snap.ScrollToTime(600);
                    snap.WheelScroll(-120, true);   // Shift 一格 = 四格（更晚）：600→1000
                    int sShiftLater = snap.TimeAtJudgeLine;
                    snap.ScrollToTime(1000);
                    snap.WheelScroll(120, true);    // 1000→600
                    int sShiftEarlier = snap.TimeAtJudgeLine;
                    Check("beatmap preview: Shift+wheel moves four subdivision lines",
                          Math.Abs(sShiftLater - 1000) <= 1 && Math.Abs(sShiftEarlier - 600) <= 1,
                          "later=" + sShiftLater + " earlier=" + sShiftEarlier);

                    snap.ScrollToTime(600);
                    snap.WheelScroll(-240, false);  // 下滚两格 → 800
                    int sTwo = snap.TimeAtJudgeLine;
                    Check("beatmap preview: multi-notch wheel steps that many lines",
                          Math.Abs(sTwo - 800) <= 1, "" + sTwo);

                    // 拖动概览条 seek（暂停态）：条 1/4 处 → 时间约 1/4 全谱（左端=0:00.000）
                    snap.ScrollToTime(0);
                    Rectangle stl = snap.TimelineRect;
                    int qx = stl.Left + Math.Max(1, stl.Width / 4);
                    snap.TimelineDragBegin(qx);
                    snap.TimelineDragMove(qx);
                    snap.TimelineDragEnd(qx);
                    int dragTime = snap.TimeAtJudgeLine;
                    int wantDrag = snap.LastTimeMs / 4;
                    int dragTol = Math.Max(20, snap.LastTimeMs / 200);
                    Check("beatmap preview: dragging the timeline seeks to the matching chart time",
                          Math.Abs(dragTime - wantDrag) <= dragTol,
                          "drag=" + dragTime + " want=" + wantDrag);

                    // 播放中拖动：拖动期间暂停、松手后从新位置继续播放（双向同步）
                    snap.ScrollToTime(0);
                    snap.Play();
                    bool beforeDrag = snap.IsPlaying;
                    int thirdX = stl.Left + Math.Max(1, stl.Width / 3);
                    snap.TimelineDragBegin(stl.Left + stl.Width / 2);
                    bool duringDrag = snap.IsPlaying;
                    snap.TimelineDragMove(thirdX);
                    snap.TimelineDragEnd(thirdX);
                    bool afterDrag = snap.IsPlaying;
                    int afterTime = snap.TimeAtJudgeLine;
                    snap.Pause();
                    int wantThird = snap.LastTimeMs / 3;
                    int scrubTol = Math.Max(20, snap.LastTimeMs / 150);
                    Check("beatmap preview: timeline scrub pauses while dragging and resumes at the new position",
                          beforeDrag && !duringDrag && afterDrag &&
                          Math.Abs(afterTime - wantThird) <= scrubTol,
                          "before=" + beforeDrag + " during=" + duringDrag + " after=" + afterDrag +
                          " t=" + afterTime + " want=" + wantThird);

                    // P3：拖到谱面末尾松手不自动恢复播放（否则 Play() 会从头开始）
                    snap.ScrollToTime(snap.FirstTimeMs);
                    snap.Play();
                    snap.TimelineDragBegin(stl.Left + stl.Width / 2);
                    snap.TimelineDragMove(stl.Right);
                    snap.TimelineDragEnd(stl.Right);
                    bool endPlaying = snap.IsPlaying;
                    int endTime = snap.TimeAtJudgeLine;
                    Check("beatmap preview: scrubbing to the chart end stays paused",
                          !endPlaying && Math.Abs(endTime - snap.LastTimeMs) <= 1,
                          "playing=" + endPlaying + " t=" + endTime + " last=" + snap.LastTimeMs);

                    // P3：隐藏（切视图/Alt-Tab）时拖动态被复位
                    snap.TimelineDragBegin(stl.Left + stl.Width / 2);
                    bool draggingNow = snap.IsDragging;
                    snap.Visible = false;
                    bool afterHidden = snap.IsDragging;
                    snap.Visible = true;
                    Check("beatmap preview: hiding clears residual timeline drag state",
                          draggingNow && !afterHidden,
                          "dragging=" + draggingNow + " afterHidden=" + afterHidden);

                    // P3：Dispose 时也清掉残留拖动态
                    snap.TimelineDragBegin(stl.Left + stl.Width / 2);
                    bool residual = snap.IsDragging;
                    snap.Dispose();
                    Check("beatmap preview: dispose clears residual drag state",
                          residual && !snap.IsDragging, null);
                }
                else Check("beatmap preview: snap test chart loads", false, snap.LastError);
                snap.Dispose();

                // ---- 坏文件 / 空谱面 -----------------------------------------
                BeatmapPreview bad = new BeatmapPreview();
                bool badOk = bad.LoadBeatmap(Path.Combine(Path.GetTempPath(), "sp_no_such_chart.osu"));
                Check("beatmap preview: missing file returns false + LastError",
                      !badOk && bad.LastError.Length > 0 && !bad.HasBeatmap, bad.LastError);
                BeatmapPreview empty = new BeatmapPreview();
                bool emptyOk = empty.LoadBeatmapText(
                    "osu file format v14\r\n[General]\r\nMode: 3\r\n" +
                    "[TimingPoints]\r\n1000,500,4,0,0,100,1,0\r\n");
                Check("beatmap preview: chart without notes reports a reason",
                      !emptyOk && !empty.HasBeatmap && empty.LastError.Length > 0, empty.LastError);
                empty.Dispose();

                // ---- T33：标准/特殊细分集合、向下取整、默认 1/4 ---------------
                pv.SpecialSubdivisions = false;
                pv.BeatDivisor = 4;
                pv.BeatDivisor = 7;      // 未开特殊：1/7 → 向下取 1/6
                Check("beatmap preview: standard mode snaps special divisor down (1/7->1/6) (T33)",
                      pv.BeatDivisor == 6, "" + pv.BeatDivisor);
                pv.BeatDivisor = 5;      // 1/5 → 1/4
                bool snap5 = pv.BeatDivisor == 4;
                pv.BeatDivisor = 9;      // 1/9 → 1/8
                bool snap9 = pv.BeatDivisor == 8;
                pv.BeatDivisor = 13;     // 1/13 → 1/12
                bool snap13 = pv.BeatDivisor == 12;
                pv.BeatDivisor = 4;
                Check("beatmap preview: standard mode snaps 1/5->1/4, 1/9->1/8, 1/13->1/12 (T38)",
                      snap5 && snap9 && snap13 && pv.BeatDivisor == 4,
                      "5=" + snap5 + " 9=" + snap9 + " 13=" + snap13);
                Check("beatmap preview: standard divisor set includes measure and eight subdivisions",
                      BeatmapPreview.StandardDivisors.Length == 9 && BeatmapPreview.StandardDivisors[0] == 0 &&
                      Array.IndexOf(BeatmapPreview.StandardDivisors, 12) >= 0 &&
                      Array.IndexOf(BeatmapPreview.StandardDivisors, 16) >= 0,
                      "n=" + BeatmapPreview.StandardDivisors.Length);
                pv.SpecialSubdivisions = true;
                pv.BeatDivisor = 5;
                bool special5 = pv.BeatDivisor == 5;
                pv.BeatDivisor = 7;
                bool special7 = pv.BeatDivisor == 7;
                pv.BeatDivisor = 16;
                bool special16 = pv.BeatDivisor == 16;
                Check("beatmap preview: special mode allows measure and subdivisions 1..16",
                      special5 && special7 && special16 && BeatmapPreview.SpecialDivisors.Length == 17 &&
                      BeatmapPreview.SpecialDivisors[0] == 0,
                      "5=" + special5 + " 7=" + special7 + " 16=" + special16);
                pv.BeatDivisor = 7;
                pv.SpecialSubdivisions = false;   // 勾选→不勾选：7 → 6
                Check("beatmap preview: toggling special off snaps current special divisor down (T38)",
                      !pv.SpecialSubdivisions && pv.BeatDivisor == 6, "" + pv.BeatDivisor);

                // ---- T58/T74：目标播放帧率（默认240；60/120/144/180/240/480；不影响播放时钟）----
                {
                    Check("beatmap preview: target frame rate defaults to 240 (T58)",
                          pv.TargetFrameRate == 240, "" + pv.TargetFrameRate);
                    int fpsEvents = 0;
                    EventHandler onFps = delegate { fpsEvents++; };
                    pv.TargetFrameRateChanged += onFps;
                    pv.TargetFrameRate = 60;
                    bool fps60 = pv.TargetFrameRate == 60 &&
                                 Math.Abs(pv.FramePeriodTicks - Stopwatch.Frequency / 60.0) < 2;
                    pv.TargetFrameRate = 120;
                    bool fps120 = pv.TargetFrameRate == 120;
                    pv.TargetFrameRate = 144;
                    bool fps144 = pv.TargetFrameRate == 144 &&
                                  Math.Abs(pv.FramePeriodTicks - Stopwatch.Frequency / 144.0) < 2;
                    pv.TargetFrameRate = 180;
                    bool fps180 = pv.TargetFrameRate == 180 &&
                                  Math.Abs(pv.FramePeriodTicks - Stopwatch.Frequency / 180.0) < 2;
                    pv.TargetFrameRate = 480;
                    bool fps480 = pv.TargetFrameRate == 480 &&
                                  Math.Abs(pv.FramePeriodTicks - Stopwatch.Frequency / 480.0) < 2;
                    pv.TargetFrameRate = 75;
                    bool fpsBad = pv.TargetFrameRate == 240;
                    pv.TargetFrameRateChanged -= onFps;
                    Check("beatmap preview: target frame rate accepts 60/120/144/180/240/480 and falls back to 240",
                          fps60 && fps120 && fps144 && fps180 && fps480 && fpsBad && fpsEvents == 6,
                          "60=" + fps60 + " 120=" + fps120 + " 144=" + fps144 + " 180=" + fps180 +
                          " 480=" + fps480 + " bad=" + fpsBad + " events=" + fpsEvents);
                    // GlobalSettings 事件接线（A 的 T56）：改全局值 → 控件跟随
                    int oldFps = GlobalSettings.TargetFrameRate;
                    try
                    {
                        GlobalSettings.TargetFrameRate = 120;
                        bool hooked = pv.TargetFrameRate == 120;
                        GlobalSettings.TargetFrameRate = 240;
                        Check("beatmap preview: GlobalSettings.TargetFrameRate event drives control (T58)",
                              hooked && pv.TargetFrameRate == 240, "hooked=" + hooked);
                    }
                    finally { GlobalSettings.TargetFrameRate = oldFps; }
                    // 帧率只影响刷新/定时器，不改内部时钟推进语义
                    BeatmapPreview clkPv = new BeatmapPreview();
                    clkPv.Size = new Size(820, 620);
                    clkPv.LoadBeatmapText(
                        "osu file format v14\r\n[General]\r\nMode: 3\r\n[TimingPoints]\r\n" +
                        "0,500,4,0,0,100,1,0\r\n[HitObjects]\r\n64,192,1000,1,0,0:0:0:0:\r\n" +
                        "192,192,2000,1,0,0:0:0:0:\r\n");
                    clkPv.Play();
                    clkPv.TargetFrameRate = 60;
                    int tA = clkPv.TimeAtJudgeLine;
                    clkPv.AdvancePlayback(100);
                    bool clock60 = Math.Abs(clkPv.TimeAtJudgeLine - (tA + 100)) <= 1;
                    clkPv.TargetFrameRate = 240;
                    int tB = clkPv.TimeAtJudgeLine;
                    clkPv.AdvancePlayback(100);
                    bool clock240 = Math.Abs(clkPv.TimeAtJudgeLine - (tB + 100)) <= 1;
                    clkPv.Pause();
                    clkPv.Dispose();
                    Check("beatmap preview: target frame rate does not alter clock advance (T58)",
                          clock60 && clock240, "60=" + clock60 + " 240=" + clock240);
                    // 定时器间隔跟随目标帧率（播放中改也即时生效）
                    BeatmapPreview fr = new BeatmapPreview();
                    fr.Size = new Size(820, 620);
                    fr.LoadBeatmapText(
                        "osu file format v14\r\n[General]\r\nMode: 3\r\n[TimingPoints]\r\n" +
                        "0,500,4,0,0,100,1,0\r\n[HitObjects]\r\n64,192,1000,1,0,0:0:0:0:\r\n");
                    fr.TargetFrameRate = 60;
                    fr.Play();
                    int iv60 = fr.ClockIntervalMs;
                    bool hiRes60 = fr.HiResTickActive;
                    fr.TargetFrameRate = 240;
                    int iv240 = fr.ClockIntervalMs;
                    bool hiRes240 = fr.HiResTickActive &&
                                    Math.Abs(fr.FramePeriodTicks - Stopwatch.Frequency / 240.0) < 2;
                    fr.Pause();
                    fr.Dispose();
                    bool ivOk = hiRes60 && hiRes240 &&
                                iv60 >= 1 && iv60 <= 15 && iv240 >= 1 && iv240 <= 15;
                    Check("beatmap preview: clock timer interval follows target frame rate (T58/T74)",
                          ivOk, "iv60=" + iv60 + " iv240=" + iv240 + " hires=" + hiRes60 + "/" + hiRes240);
                    pv.TargetFrameRate = 240;
                }

                // ---- T58：右上角横向控件（缩放 −/+、细分横向滑条）-----------
                pv.SpecialSubdivisions = true;
                pv.BeatDivisor = 16;
                pv.RecalcLayout();
                Rectangle tr = pv.SliderTrackRect;
                Rectangle kn = pv.SliderKnobRect;
                Rectangle tb = pv.ToolbarRect;
                Rectangle hd = pv.HeaderRect;
                Rectangle stage58 = pv.StageRect;
                bool rightOk = Math.Abs(kn.Right - tr.Right) <= 1 && pv.DivisorAtX(tr.Right - 1) == 16;
                pv.BeatDivisor = 1;
                pv.RecalcLayout();
                Rectangle firstBeat = pv.SliderKnobRect;
                pv.BeatDivisor = 0;
                pv.RecalcLayout();
                kn = pv.SliderKnobRect;
                bool leftOk = Math.Abs(kn.Left - tr.Left) <= 1 && pv.DivisorAtX(tr.Left) == 0 &&
                              firstBeat.Left > kn.Left && pv.DivisorAtX(firstBeat.Left + firstBeat.Width / 2) == 1;
                bool horizontal = tr.Width >= tr.Height * 4;
                bool topRight = tb.Top >= hd.Top && tb.Bottom <= hd.Bottom &&
                                tb.Right <= hd.Right && tb.Left >= hd.Left &&
                                tb.Bottom <= stage58.Top + 1 && tb.Width > Ui.S(80);
                bool buttonsIn = tb.Contains(pv.TimeModeRect) && tb.Contains(pv.DistanceModeRect) &&
                                 tb.Contains(pv.ZoomInButtonRect) && tb.Contains(pv.ZoomOutButtonRect) &&
                                 pv.TimeModeRect.Width > 0 && pv.DistanceModeRect.Width > 0 &&
                                 pv.TimeModeRect.Right <= pv.DistanceModeRect.Left &&
                                 pv.DistanceModeRect.Right <= pv.ZoomOutButtonRect.Left &&
                                 pv.ZoomOutButtonRect.Right <= pv.ZoomInButtonRect.Left &&
                                 pv.ZoomInButtonRect.Right <= tr.Left;
                Check("beatmap preview: toolbar orders display mode, zoom, and the measure-to-1/16 slider",
                      rightOk && leftOk && horizontal && topRight && buttonsIn,
                      "right=" + rightOk + " left=" + leftOk + " horizontal=" + horizontal +
                      " topRight=" + topRight + " buttons=" + buttonsIn +
                      " toolbar=" + tb + " header=" + hd + " track=" + tr + " knob=" + kn);
                // 窄窗口/高 DPI 自适应：控件仍完整位于顶栏、滑条有可用宽度、不压轨道
                BeatmapPreview narrow = new BeatmapPreview();
                narrow.Size = new Size(620, 480);
                narrow.LoadBeatmapText(
                    "osu file format v14\r\n[General]\r\nMode: 3\r\n[TimingPoints]\r\n" +
                    "0,500,4,0,0,100,1,0\r\n[HitObjects]\r\n64,192,1000,1,0,0:0:0:0:\r\n");
                narrow.RecalcLayout();
                Rectangle ntb = narrow.ToolbarRect;
                Rectangle nhd = narrow.HeaderRect;
                Rectangle ntr = narrow.SliderTrackRect;
                bool narrowOk = ntb.Width > Ui.S(80) && ntb.Left >= nhd.Left && ntb.Right <= nhd.Right &&
                                ntb.Bottom <= narrow.StageRect.Top + 1 &&
                                ntr.Width >= Ui.S(24) && ntr.Width > ntr.Height &&
                                ntb.Contains(narrow.ZoomInButtonRect) &&
                                ntb.Contains(narrow.ZoomOutButtonRect);
                narrow.Dispose();
                Check("beatmap preview: narrow/DPI toolbar adapts without clipping (T58)",
                      narrowOk, "toolbar=" + ntb + " header=" + nhd + " track=" + ntr);
                Size originalPreviewSize = pv.Size;
                pv.Width = pv.PreviewLayoutPixel(1200);
                pv.RecalcLayout();
                Check("beatmap preview: wide subdivision track uses 180 design pixels",
                      pv.SliderTrackRect.Width == pv.PreviewLayoutPixel(180), pv.SliderTrackRect.ToString());
                pv.Size = originalPreviewSize;
                pv.SpecialSubdivisions = false;
                pv.BeatDivisor = 4;
                pv.RecalcLayout();

                // ---- T33：Capture/Apply 谱面级状态 + 默认值 -------------------
                BeatmapPreviewState defState = BeatmapPreview.DefaultState();
                Check("beatmap preview: default state is 0ms / 1.0x / 1/4 / 2000ms (T33)",
                      defState.PositionMs == 0 && Math.Abs(defState.PlaybackSpeed - 1.0) < 1e-9 &&
                      defState.BeatDivisor == 4 && Math.Abs(defState.ZoomSpanMs - 2000) < 1e-9,
                      defState.PositionMs + "/" + defState.PlaybackSpeed + "/" +
                      defState.BeatDivisor + "/" + defState.ZoomSpanMs);
                if (hasSample)
                {
                    pv.SpecialSubdivisions = true;
                    pv.BeatDivisor = 7;
                    pv.PlaybackSpeed = 0.5;
                    pv.PreviewSpanMs = 5000;
                    pv.ScrollToTime(1234);
                    BeatmapPreviewState cap = pv.CaptureState();
                    double wantSpan = BeatmapZoom.SpanOfLevel(BeatmapZoom.LevelOfSpan(5000));
                    bool capOk = cap.PositionMs == 1234 && Math.Abs(cap.PlaybackSpeed - 0.5) < 1e-9 &&
                                 cap.BeatDivisor == 7 && Math.Abs(cap.ZoomSpanMs - wantSpan) < 1e-9;
                    pv.ApplyState(null);
                    bool defApplied = pv.TimeAtJudgeLine == 0 &&
                                      Math.Abs(pv.PlaybackSpeed - 1.0) < 1e-9 &&
                                      pv.BeatDivisor == 4 && Math.Abs(pv.PreviewSpanMs - 2000) < 1e-9 &&
                                      !pv.IsPlaying;
                    pv.ApplyState(cap);
                    bool restored = pv.TimeAtJudgeLine == 1234 &&
                                    Math.Abs(pv.PlaybackSpeed - 0.5) < 1e-9 &&
                                    pv.BeatDivisor == 7 && Math.Abs(pv.PreviewSpanMs - wantSpan) < 1e-9 &&
                                    !pv.IsPlaying;
                    Check("beatmap preview: Capture/Apply round-trips map-level state (T33)",
                          capOk && defApplied && restored,
                          "cap=" + cap.PositionMs + "/" + cap.PlaybackSpeed + "/" + cap.BeatDivisor +
                          "/" + cap.ZoomSpanMs + " def=" + defApplied + " restored=" + restored);
                    pv.SpecialSubdivisions = false;
                    pv.BeatDivisor = 4;
                    pv.PreviewSpanMs = 2000;
                    pv.PlaybackSpeed = 1.0;
                }

                // ---- T33：全局设置“特殊节拍细分”事件接线 ---------------------
                try
                {
                    pv.SpecialSubdivisions = false;
                    pv.BeatDivisor = 4;
                    GlobalSettings.SpecialBeatDivision = true;
                    bool hookedOn = pv.SpecialSubdivisions;
                    pv.BeatDivisor = 16;
                    bool special16On = pv.BeatDivisor == 16;
                    pv.BeatDivisor = 7;
                    GlobalSettings.SpecialBeatDivision = false;
                    bool hookedOff = !pv.SpecialSubdivisions && pv.BeatDivisor == 6;
                    Check("beatmap preview: GlobalSettings.SpecialBeatDivision event drives preview (T33/T38)",
                          hookedOn && special16On && hookedOff,
                          "on=" + hookedOn + " 16=" + special16On + " off=" + hookedOff);
                }
                finally
                {
                    GlobalSettings.SpecialBeatDivision = false;
                    pv.SpecialSubdivisions = false;
                    pv.BeatDivisor = 4;
                }

                // ---- P3 空状态：只在轨道中央一处提示（T2/T11 的约定保持）------
                BeatmapPreview emptyPv = new BeatmapPreview();
                emptyPv.Size = new Size(820, 620);
                emptyPv.RecalcLayout();
                Check("beatmap preview: empty state keeps only the stage hint",
                      !emptyPv.HasBeatmap && BeatmapPreview.EmptyHint.Length > 0 &&
                      emptyPv.CurrentTimeLabel == "00:00.000",
                      "hint='" + BeatmapPreview.EmptyHint + "' time=" + emptyPv.CurrentTimeLabel);
                emptyPv.Dispose();

                // ---- T26：节拍线配色 / 判定线样式 / 时间格式 / 空格键 ----
                Check("beatmap preview: subdivision colors map 1/2,1/3,1/4,1/6,1/8,others (T26)",
                      BeatmapPreview.ColorForGridLine(2, 0) == Color.FromArgb(189, 189, 189) &&
                      BeatmapPreview.ColorForGridLine(1, 1) == Color.FromArgb(189, 189, 189) &&
                      BeatmapPreview.ColorForGridLine(0, 2) == Color.FromArgb(255, 165, 0) &&
                      BeatmapPreview.ColorForGridLine(0, 3) == Color.FromArgb(155, 0, 155) &&
                      BeatmapPreview.ColorForGridLine(0, 4) == Color.FromArgb(39, 99, 198) &&
                      BeatmapPreview.ColorForGridLine(0, 6) == Color.FromArgb(112, 50, 112) &&
                      BeatmapPreview.ColorForGridLine(0, 8) == Color.FromArgb(198, 198, 0) &&
                      BeatmapPreview.ColorForGridLine(0, 0) == Color.FromArgb(124, 124, 124),
                      null);
                Check("beatmap preview: subdivision denominator reduction (T26)",
                      BeatmapPreview.SubdivisionDenominator(1, 2) == 2 &&
                      BeatmapPreview.SubdivisionDenominator(1, 3) == 3 &&
                      BeatmapPreview.SubdivisionDenominator(1, 4) == 4 &&
                      BeatmapPreview.SubdivisionDenominator(2, 4) == 2 &&
                      BeatmapPreview.SubdivisionDenominator(1, 6) == 6 &&
                      BeatmapPreview.SubdivisionDenominator(2, 6) == 3 &&
                      BeatmapPreview.SubdivisionDenominator(3, 6) == 2 &&
                      BeatmapPreview.SubdivisionDenominator(1, 8) == 8 &&
                      BeatmapPreview.SubdivisionDenominator(2, 8) == 4 &&
                      BeatmapPreview.SubdivisionDenominator(4, 8) == 2 &&
                      BeatmapPreview.SubdivisionDenominator(1, 12) == 0 &&
                      BeatmapPreview.SubdivisionDenominator(5, 16) == 0,
                      null);
                Check("beatmap preview: measure line is visibly thicker than normal lines (T26)",
                      BeatmapPreview.GridLineWidth(true) > BeatmapPreview.GridLineWidth(false),
                      "measure=" + BeatmapPreview.GridLineWidth(true) +
                      " normal=" + BeatmapPreview.GridLineWidth(false));
                pv.RecalcLayout();
                Check("beatmap preview: judge line is yellow-green with note-height/4 width (T26)",
                      BeatmapPreview.JudgeLineColor == Color.FromArgb(173, 255, 47) &&
                      Math.Abs(pv.JudgeLineWidth - Math.Max(1f, pv.NoteHeightPx() * 0.25f)) < 0.01f,
                      "color=" + BeatmapPreview.JudgeLineColor + " width=" + pv.JudgeLineWidth +
                      " noteH=" + pv.NoteHeightPx());

                // 时间格式：默认 clock（00:12.000），切换后纯毫秒（12000）；事件供 A 写全局设置
                int timeFormatEvents = 0;
                EventHandler onTimeFormat = delegate { timeFormatEvents++; };
                pv.TimeDisplayModeChanged += onTimeFormat;
                pv.ScrollToTime(12000);
                bool clockFormat = pv.CurrentTimeLabel == "00:12.000" && !pv.TimeDisplayRaw;
                pv.ToggleTimeDisplay();
                bool rawFormat = pv.CurrentTimeLabel == "12000" && pv.TimeDisplayRaw;
                pv.ToggleTimeDisplay();
                bool backFormat = pv.CurrentTimeLabel == "00:12.000" && !pv.TimeDisplayRaw;
                pv.TimeDisplayModeChanged -= onTimeFormat;
                Check("beatmap preview: click toggles time format clock <-> milliseconds (T26)",
                      clockFormat && rawFormat && backFormat && timeFormatEvents == 2,
                      "clock=" + clockFormat + " raw=" + rawFormat + " back=" + backFormat +
                      " events=" + timeFormatEvents);
                pv.TimeDisplayRaw = true;
                Check("beatmap preview: TimeDisplayRaw setter is honored (T26)",
                      pv.CurrentTimeLabel == "12000", pv.CurrentTimeLabel);
                pv.TimeDisplayRaw = false;

                // 单击时间区域切换格式（真实鼠标路径：OnMouseDown 命中 HotTime）
                pv.RecalcLayout();
                Rectangle timeClickRect = pv.TimeTextRect;
                bool beforeClick = pv.TimeDisplayRaw;
                MethodInfo clickDown = typeof(BeatmapPreview).GetMethod("OnMouseDown",
                    BindingFlags.NonPublic | BindingFlags.Instance);
                clickDown.Invoke(pv, new object[] { new MouseEventArgs(MouseButtons.Left, 1,
                    timeClickRect.Left + 4, timeClickRect.Top + timeClickRect.Height / 2, 0) });
                bool afterClick = pv.TimeDisplayRaw;
                clickDown.Invoke(pv, new object[] { new MouseEventArgs(MouseButtons.Left, 1,
                    timeClickRect.Left + 4, timeClickRect.Top + timeClickRect.Height / 2, 0) });
                bool restoredClick = pv.TimeDisplayRaw == beforeClick;
                Check("beatmap preview: clicking the time area toggles the format (T26)",
                      afterClick != beforeClick && restoredClick,
                      "before=" + beforeClick + " afterClick=" + afterClick +
                      " restored=" + restoredClick);

                // 空格键：切换播放/暂停；长按自动重复被抑制；空谱面返回 false 不拦截
                if (hasSample)
                {
                    BeatmapPreview sp = new BeatmapPreview();
                    sp.Size = new Size(820, 620);
                    sp.LoadBeatmap(osu);
                    sp.RecalcLayout();
                    bool firstSpace = sp.HandleSpaceKey();
                    bool playingAfter = sp.IsPlaying;
                    bool repeatSpace = true;
                    for (int repeat = 0; repeat < 8; repeat++)
                        repeatSpace &= sp.HandleSpaceKeyDown(true) && sp.IsPlaying;
                    bool stillPlaying = sp.IsPlaying;
                    bool secondSpace = sp.HandleSpaceKey();      // 新按下立即暂停，不依赖松开消息。
                    bool pausedAfter = !sp.IsPlaying;
                    for (int repeat = 0; repeat < 8; repeat++)
                        repeatSpace &= sp.HandleSpaceKeyDown(true) && !sp.IsPlaying;
                    bool rapidPresses = sp.HandleSpaceKey() && sp.IsPlaying && sp.HandleSpaceKey() && !sp.IsPlaying;
                    sp.Dispose();
                    BeatmapPreview spEmpty = new BeatmapPreview();
                    bool emptyHandled = spEmpty.HandleSpaceKey();
                    spEmpty.Dispose();
                    Check("beatmap preview: space toggles play/pause, auto-repeat suppressed, empty not handled (T26)",
                          firstSpace && playingAfter && repeatSpace && stillPlaying &&
                          secondSpace && pausedAfter && rapidPresses && !emptyHandled,
                          "first=" + firstSpace + " playing=" + playingAfter + " repeat=" + repeatSpace +
                          " stillPlaying=" + stillPlaying + " second=" + secondSpace +
                          " paused=" + pausedAfter + " rapid=" + rapidPresses + " empty=" + emptyHandled);
                }

                // ---- T32：note 底边对齐/判定线顶边对齐（像素数学）-----------
                if (hasSample)
                {
                    double tAlign = pv.FirstTimeMs + 500;
                    float subW = pv.SubdivisionLineWidthPx;
                    float noteH = pv.NoteDrawHeight;
                    float lineY = pv.YOf(tAlign);
                    float noteBottom = pv.NoteBottomY(tAlign);
                    bool bottomAligned = Math.Abs((lineY - subW * 0.5f) - noteBottom) <= 0.05f;
                    bool heightPlus = Math.Abs(noteH - (pv.NoteHeightPx() + 2f * subW)) <= 1e-3f;
                    bool aboveLine = pv.NoteTopY(tAlign) < noteBottom - 1f;
                    Check("beatmap preview: note bottom edge sits above subdivision line, height +2*line width (T32)",
                          bottomAligned && heightPlus && aboveLine,
                          "lineY=" + lineY + " bottom=" + noteBottom + " subW=" + subW +
                          " noteH=" + noteH + " baseH=" + pv.NoteHeightPx());
                    bool judgeTopAligned = Math.Abs((pv.JudgeLineTop - pv.JudgeY) - subW * 0.5f) <= 0.05f;
                    bool judgeThicker = Math.Abs(pv.JudgeLineThickness - (pv.JudgeLineWidth + subW)) <= 1e-3f;
                    Check("beatmap preview: judge line top edge below its time line, +1*line width thick (T32)",
                          judgeTopAligned && judgeThicker,
                          "judgeY=" + pv.JudgeY + " top=" + pv.JudgeLineTop + " thick=" +
                          pv.JudgeLineThickness + " old=" + pv.JudgeLineWidth + " subW=" + subW);
                }

                // ---- T32：首 note 前 = 音频原点 0:00.000，播放正常推进不瞬移 ----
                {
                    string fnText =
                        "osu file format v14\r\n[General]\r\nMode: 3\r\n" +
                        "[TimingPoints]\r\n0,500,4,0,0,100,1,0\r\n" +
                        "[HitObjects]\r\n64,192,2000,1,0,0:0:0:0:\r\n192,192,2500,1,0,0:0:0:0:\r\n";
                    BeatmapPreview fn = new BeatmapPreview();
                    fn.Size = new Size(820, 620);
                    bool fnLoaded = fn.LoadBeatmapText(fnText);
                    fn.RecalcLayout();
                    bool zeroStart = fn.TimeAtJudgeLine == 0;
                    bool leftZero = fn.PlayheadX == fn.TimelineRect.Left;
                    fn.Play();
                    fn.AdvancePlayback(300);
                    int fnT = fn.TimeAtJudgeLine;
                    bool advBeforeFirst = fnT > 0 && fnT < fn.FirstTimeMs;
                    fn.Pause();
                    fn.Dispose();
                    Check("beatmap preview: origin is 0:00.000 and playback advances before first note (T32)",
                          fnLoaded && zeroStart && leftZero && advBeforeFirst,
                          "loaded=" + fnLoaded + " start=" + zeroStart + " left=" + leftZero +
                          " t=" + fnT + " first=" + 2000);
                }

                // ---- T38：时间轴末尾=max(最后 note/LN 尾, 音频结束) / 滚轮边界 / 面尾三角 ----
                {
                    string t38Chart = AudioSamplePath("Kors K - Dot", "kors k - Dot (datoujia) [!].osu");
                    if (t38Chart != null)
                    {
                        BeatmapPreview ap = new BeatmapPreview();
                        ap.Size = new Size(820, 620);
                        bool apOk = ap.LoadBeatmap(t38Chart);
                        long audioEnd = (long)Math.Floor(ap.AudioDurationMs);
                        long wantEnd = Math.Max((long)ap.LastTimeMs, audioEnd);
                        Check("beatmap preview: timeline end = max(last note/LN tail, audio end) (T38)",
                              apOk && ap.AudioDurationMs > 0 && ap.TimelineEndMs == wantEnd,
                              "ok=" + apOk + " last=" + ap.LastTimeMs + " audio=" +
                              Math.Round(ap.AudioDurationMs) + " end=" + ap.TimelineEndMs);
                        ap.RecalcLayout();
                        ap.ScrollToTime(ap.TimelineEndMs);
                        Check("beatmap preview: playhead reaches the right end at timeline end (T38)",
                              ap.TimeAtJudgeLine == ap.TimelineEndMs &&
                              ap.PlayheadX == ap.TimelineRect.Right,
                              "t=" + ap.TimeAtJudgeLine + " end=" + ap.TimelineEndMs +
                              " x=" + ap.PlayheadX + " right=" + ap.TimelineRect.Right);
                        ap.Dispose();
                    }
                }
                {
                    // 无音频合成谱面：末尾=最后 note/LN 尾；滚轮严格限制 [0, end]
                    string tlText =
                        "osu file format v14\r\n[General]\r\nMode: 3\r\n" +
                        "[TimingPoints]\r\n0,500,4,0,0,100,1,0\r\n" +
                        "[HitObjects]\r\n64,192,600,1,0,0:0:0:0:\r\n192,192,1200,1,0,0:0:0:0:\r\n" +
                        "256,192,2400,1,0,0:0:0:0:\r\n320,192,4200,128,0,5200:0:0:0:0:\r\n";
                    BeatmapPreview tl = new BeatmapPreview();
                    tl.Size = new Size(820, 620);
                    bool tlLoaded = tl.LoadBeatmapText(tlText);
                    tl.RecalcLayout();
                    int end = tl.TimelineEndMs;
                    tl.ScrollToTime(0);
                    tl.WheelScroll(120, false);          // 向上滚：不得 < 0
                    int loWheel = tl.TimeAtJudgeLine;
                    tl.ScrollToTime(0);
                    tl.WheelScroll(120, true);           // Shift×4 也不得 < 0
                    int loShift = tl.TimeAtJudgeLine;
                    tl.ScrollToTime(9999999);
                    tl.WheelScroll(-120, false);          // 向下滚：不得 > 末尾
                    int hiWheel = tl.TimeAtJudgeLine;
                    tl.ScrollToTime(9999999);
                    tl.WheelScroll(-240, true);          // Shift×4/多格也不得越界
                    int hiShift = tl.TimeAtJudgeLine;
                    Check("beatmap preview: wheel clamps to [0, timeline end] incl Shift/multi (T38)",
                          tlLoaded && tl.AudioDurationMs == 0 && end == tl.LastTimeMs && end == 5200 &&
                          loWheel == 0 && loShift == 0 && hiWheel == end && hiShift == end,
                          "loaded=" + tlLoaded + " end=" + end + " lo=" + loWheel + "/" + loShift +
                          " hi=" + hiWheel + "/" + hiShift);
                    tl.ScrollToTime(end - 100);
                    tl.Play();
                    tl.AdvancePlayback(1000);
                    Check("beatmap preview: internal-clock playback auto-stops at timeline end (T38)",
                          !tl.IsPlaying && tl.TimeAtJudgeLine == end,
                          "playing=" + tl.IsPlaying + " t=" + tl.TimeAtJudgeLine + " end=" + end);
                    tl.Dispose();
                }
                {
                    // 面尾（LN 尾）等腰三角形：底/高不变、尖朝更晚时间
                    PointF[] tri = BeatmapPreview.LnTailTriangle(10f, 100f, 20f, 12f);
                    float baseW = Math.Abs(tri[1].X - tri[0].X);
                    float h = Math.Abs(tri[0].Y - tri[2].Y);
                    bool isosceles = Math.Abs(Math.Abs(tri[2].X - tri[0].X) - Math.Abs(tri[1].X - tri[2].X)) < 1e-3f;
                    Check("beatmap preview: LN tail cap is an isosceles triangle keeping base/height (T38)",
                          tri.Length == 3 && Math.Abs(baseW - 20f) < 1e-3f && Math.Abs(h - 12f) < 1e-3f &&
                          isosceles && tri[2].Y < tri[0].Y && tri[2].Y < tri[1].Y,
                          "base=" + baseW + " h=" + h + " iso=" + isosceles);
                }

                // ---- T47：时间口径=内部 double、最终 floor（不四舍五入，对齐 osu）----
                {
                    string t47a =
                        "osu file format v14\r\n[General]\r\nMode: 3\r\n" +
                        "[TimingPoints]\r\n0,333.333333333,4,0,0,100,1,0\r\n" +
                        "[HitObjects]\r\n64,192,1000,1,0,0:0:0:0:\r\n";
                    string t47b =
                        "osu file format v14\r\n[General]\r\nMode: 3\r\n" +
                        "[TimingPoints]\r\n0.001,333.333333333,4,0,0,100,1,0\r\n" +
                        "[HitObjects]\r\n64,192,1000,1,0,0:0:0:0:\r\n";
                    BeatmapPreview t47 = new BeatmapPreview();
                    t47.Size = new Size(820, 620);
                    t47.LoadBeatmapText(t47a);
                    t47.RecalcLayout();
                    List<int> a = new List<int>();
                    foreach (BeatmapPreview.GridLine g in t47.BuildGridLines(0, 1500, 1))
                        if (g.Kind == 1 || g.Kind == 2) a.Add((int)Math.Round(g.Time));
                    bool aOk = a.Count >= 5 && a[0] == 0 && a[1] == 333 && a[2] == 666 &&
                               a[3] == 999 && a[4] == 1333;
                    t47.LoadBeatmapText(t47b);
                    t47.RecalcLayout();
                    List<int> b = new List<int>();
                    foreach (BeatmapPreview.GridLine g in t47.BuildGridLines(0, 1500, 1))
                        if (g.Kind == 1 || g.Kind == 2) b.Add((int)Math.Round(g.Time));
                    bool bOk = b.Count >= 5 && b[0] == 0 && b[1] == 333 && b[2] == 666 &&
                               b[3] == 1000 && b[4] == 1333;
                    t47.ScrollToTime(1000.9);
                    bool floorSeek = t47.TimeAtJudgeLine == 1000;
                    t47.ScrollToTime(999.9999);
                    bool floorSeek2 = t47.TimeAtJudgeLine == 999;
                    Check("beatmap preview: osu time convention floors final results (T47)",
                          aOk && bOk && floorSeek && floorSeek2,
                          "a=" + string.Join(",", a.ToArray()) + " b=" + string.Join(",", b.ToArray()) +
                          " floor1000=" + floorSeek + " floor999=" + floorSeek2);
                    t47.Dispose();
                }

                // ---- T41：BPM/多红线格线（小数 offset 不得丢点；段相位按红线重置）----
                {
                    string bpmText =
                        "osu file format v14\r\n[General]\r\nMode: 3\r\n" +
                        "[TimingPoints]\r\n" +
                        "1057.35064057271,612.244897959184,4,2,1,40,1,0\r\n" +
                        "3000,500,4,2,1,40,1,0\r\n" +
                        "[HitObjects]\r\n64,192,1057,1,0,0:0:0:0:\r\n" +
                        "192,192,3000,1,0,0:0:0:0:\r\n256,192,4000,1,0,0:0:0:0:\r\n";
                    OsuChart bc = OsuChart.Parse(bpmText);
                    BeatmapPreview bp = new BeatmapPreview();
                    bp.Size = new Size(820, 620);
                    bp.LoadBeatmapText(bpmText);
                    bp.RecalcLayout();
                    bool fracKept = bc.UninheritedPoints.Count == 2 &&
                                    bc.UninheritedPoints[0].Time == 1057 &&
                                    bc.UninheritedPoints[0].Meter == 4;
                    List<BeatmapPreview.GridLine> g1 = bp.BuildGridLines(1000, 1250, 4);
                    bool measureAt1057 = false, subAt1210 = false;
                    foreach (BeatmapPreview.GridLine g in g1)
                    {
                        if (g.Kind == 2 && Math.Abs(g.Time - 1057) <= 0.6) measureAt1057 = true;
                        if (g.Kind == 0 && Math.Abs(g.Time - (1057 + 612.244897959184 / 4)) <= 0.5 &&
                            g.Denom == 4) subAt1210 = true;
                    }
                    List<BeatmapPreview.GridLine> g2 = bp.BuildGridLines(1600, 1700, 4);
                    bool beatAt1669 = false;
                    foreach (BeatmapPreview.GridLine g in g2)
                        if (g.Kind == 1 && Math.Abs(g.Time - (1057 + 612.244897959184)) <= 0.6) beatAt1669 = true;
                    List<BeatmapPreview.GridLine> g3 = bp.BuildGridLines(3450, 3550, 4);
                    bool beatAt3500 = false;
                    foreach (BeatmapPreview.GridLine g in g3)
                        if (g.Kind == 1 && Math.Abs(g.Time - 3500) <= 0.6) beatAt3500 = true;
                    List<BeatmapPreview.GridLine> g4 = bp.BuildGridLines(4900, 5100, 4);
                    bool measureAt5000 = false;
                    foreach (BeatmapPreview.GridLine g in g4)
                        if (g.Kind == 2 && Math.Abs(g.Time - 5000) <= 0.8) measureAt5000 = true;
                    bool boundaryAt3000 = false;
                    foreach (BeatmapPreview.GridLine g in bp.BuildGridLines(2900, 3100, 4))
                        if (g.Kind == 2 && Math.Abs(g.Time - 3000) <= 0.6) boundaryAt3000 = true;
                    Check("beatmap preview: fractional timing offset kept and grid phase correct (T41)",
                          fracKept && measureAt1057 && subAt1210 && beatAt1669 &&
                          boundaryAt3000 && beatAt3500 && measureAt5000,
                          "frac=" + fracKept + " m1057=" + measureAt1057 + " sub=" + subAt1210 +
                          " beat=" + beatAt1669 + " b3000=" + boundaryAt3000 +
                          " beat3500=" + beatAt3500 + " m5000=" + measureAt5000);
                    bp.Dispose();
                }
                {
                    string taishi = AudioSamplePath("Taishi - A Man Who Existed in Parallel",
                        "Taishi - A Man Who Existed In Parallel (datoujia) [Sword].osu");
                    if (taishi != null)
                    {
                        OsuChart tc = OsuChart.Load(taishi);
                        BeatmapPreview tv = new BeatmapPreview();
                        tv.Size = new Size(820, 620);
                        tv.LoadBeatmap(taishi);
                        tv.RecalcLayout();
                        bool firstRed = tc.UninheritedPoints.Count > 0 &&
                                        tc.UninheritedPoints[0].Time == 1057;
                        bool m1057 = false, beat1669 = false;
                        foreach (BeatmapPreview.GridLine g in tv.BuildGridLines(1050, 1070, 4))
                            if (g.Kind == 2 && Math.Abs(g.Time - 1057) <= 0.6) m1057 = true;
                        foreach (BeatmapPreview.GridLine g in tv.BuildGridLines(1660, 1680, 4))
                            if (g.Kind == 1 && Math.Abs(g.Time - 1669.24) <= 0.8) beat1669 = true;
                        Check("beatmap preview: Taishi multi-BPM chart 1057ms is a measure line (T41)",
                              firstRed && m1057 && beat1669,
                              "firstRed=" + firstRed + " m1057=" + m1057 + " beat1669=" + beat1669);
                        tv.Dispose();
                    }
                }

                // ---- T41：预览效果 4 组可见性/不透明度 API ----
                {
                    BeatmapPreview lp = new BeatmapPreview();
                    lp.Size = new Size(820, 620);
                    lp.LoadBeatmapText(
                        "osu file format v14\r\n[General]\r\nMode: 3\r\n" +
                        "[TimingPoints]\r\n0,500,4,0,0,100,1,0\r\n[HitObjects]\r\n" +
                        "64,192,1000,1,0,0:0:0:0:\r\n192,192,1500,128,0,3000:0:0:0:0:\r\n");
                    lp.RecalcLayout();
                    lp.ScrollToTime(1200);
                    bool defs = lp.NotesAndHeadsVisible && Math.Abs(lp.NotesAndHeadsOpacity - 1.0) < 1e-9 &&
                                lp.HoldBodiesVisible && Math.Abs(lp.HoldBodiesOpacity - 1.0) < 1e-9 &&
                                lp.HoldTailsVisible && Math.Abs(lp.HoldTailsOpacity - 1.0) < 1e-9 &&
                                lp.BeatGridVisible && Math.Abs(lp.BeatGridOpacity - 1.0) < 1e-9;
                    int ev = 0;
                    EventHandler onLayers = delegate { ev++; };
                    lp.PreviewLayersChanged += onLayers;
                    lp.NotesAndHeadsOpacity = 2.0;
                    bool layerClampHi = Math.Abs(lp.NotesAndHeadsOpacity - 1.0) < 1e-9;
                    lp.NotesAndHeadsOpacity = -1;
                    bool layerClampLo = Math.Abs(lp.NotesAndHeadsOpacity - 0.0) < 1e-9;
                    lp.NotesAndHeadsOpacity = 0.5;
                    lp.BeatGridVisible = false;
                    lp.HoldBodiesVisible = false;
                    lp.HoldTailsVisible = false;
                    lp.PreviewLayersChanged -= onLayers;
                    bool alphaOk = BeatmapPreview.WithLayerOpacity(Color.FromArgb(200, 1, 2, 3), 0.5).A == 100 &&
                                   BeatmapPreview.WithLayerOpacity(Color.FromArgb(150, 1, 2, 3), 1.0).A == 150;
                    Check("beatmap preview: preview layers default true/1.0, opacity clamps, event fires (T41)",
                          defs && layerClampHi && layerClampLo && alphaOk && ev >= 4,
                          "defs=" + defs + " hi=" + layerClampHi + " lo=" + layerClampLo +
                          " alpha=" + alphaOk + " ev=" + ev);
                    lp.Dispose();
                }

                // ---- T63：note和面头隐藏 → 面身/面尾强制不渲染（含裁剪 LN）；恢复后按原开关/透明度 ----
                {
                    BeatmapPreview dep = new BeatmapPreview();
                    dep.Size = new Size(820, 620);
                    dep.LoadBeatmapText(
                        "osu file format v14\r\n[General]\r\nMode: 3\r\n[TimingPoints]\r\n" +
                        "0,500,4,0,0,100,1,0\r\n[HitObjects]\r\n" +
                        "64,192,1000,1,0,0:0:0:0:\r\n192,192,1500,128,0,3000:0:0:0:0:\r\n" +
                        "320,192,4200,128,0,5200:0:0:0:0:\r\n");
                    dep.RecalcLayout();
                    dep.BeatGridVisible = false;
                    dep.HoldBodiesVisible = true;
                    dep.HoldTailsVisible = true;
                    dep.HoldBodiesOpacity = 1.0;
                    dep.ScrollToTime(1900);   // LN 1500–3000 部分在视口内（被裁剪）
                    Rectangle da = dep.StageRect;
                    int whiteDefault, bodyDefault;
                    using (Bitmap db = new Bitmap(dep.Width, dep.Height))
                    {
                        dep.DrawToBitmap(db, new Rectangle(0, 0, dep.Width, dep.Height));
                        whiteDefault = CountNearColor(db, Color.White, 2, da);
                        bodyDefault = CountNearColor(db, Color.FromArgb(162, 164, 167), 10, da);
                    }
                    dep.NotesAndHeadsVisible = false;
                    bool propsKept = !dep.NotesAndHeadsVisible && dep.HoldBodiesVisible && dep.HoldTailsVisible &&
                                     Math.Abs(dep.HoldBodiesOpacity - 1.0) < 1e-9;
                    int whiteHidden, bodyHidden;
                    using (Bitmap hb = new Bitmap(dep.Width, dep.Height))
                    {
                        dep.DrawToBitmap(hb, new Rectangle(0, 0, dep.Width, dep.Height));
                        whiteHidden = CountNearColor(hb, Color.White, 2, da);
                        bodyHidden = CountNearColor(hb, Color.FromArgb(162, 164, 167), 10, da);
                    }
                    dep.NotesAndHeadsVisible = true;
                    dep.HoldBodiesVisible = true;
                    dep.HoldTailsVisible = false;
                    dep.HoldBodiesOpacity = 0.4;
                    bool propsRestored = dep.NotesAndHeadsVisible && dep.HoldBodiesVisible && !dep.HoldTailsVisible &&
                                         Math.Abs(dep.HoldBodiesOpacity - 0.4) < 1e-9;
                    int whiteRestore, bodyRestore;
                    using (Bitmap rb = new Bitmap(dep.Width, dep.Height))
                    {
                        dep.DrawToBitmap(rb, new Rectangle(0, 0, dep.Width, dep.Height));
                        whiteRestore = CountNearColor(rb, Color.White, 2, da);
                        bodyRestore = CountNearColor(rb, Color.FromArgb(81, 83, 86), 12, da);
                    }
                    dep.Dispose();
                    Check("beatmap preview: hiding notes/heads suppresses LN bodies/tails incl clipped (T63)",
                          whiteDefault > 0 && bodyDefault > 0 && propsKept &&
                          whiteHidden == 0 && bodyHidden == 0,
                          "white=" + whiteDefault + "/" + whiteHidden + " body=" + bodyDefault + "/" +
                          bodyHidden + " propsKept=" + propsKept);
                    Check("beatmap preview: restoring notes/heads renders bodies/tails by saved flags/opacity (T63)",
                          whiteRestore > 0 && bodyRestore > 0 && propsRestored,
                          "whiteRestore=" + whiteRestore + " bodyRestore=" + bodyRestore +
                          " propsRestored=" + propsRestored);
                }

                // ---- T67：P0 静态层缓存/局部失效/遥测（像素一致性、缓存复用、失效、无变化不重绘）----
                {
                    BeatmapPreview cachePv = new BeatmapPreview();
                    cachePv.Size = new Size(820, 620);
                    cachePv.LoadBeatmapText(
                        "osu file format v14\r\n[General]\r\nMode: 3\r\n[TimingPoints]\r\n" +
                        "0,500,4,0,0,100,1,0\r\n[HitObjects]\r\n" +
                        "64,192,1000,1,0,0:0:0:0:\r\n192,192,1500,128,0,3000:0:0:0:0:\r\n" +
                        "320,192,3200,128,0,4200:0:0:0:0:\r\n");
                    cachePv.RecalcLayout();
                    cachePv.PreviewSpanMs = 2000;
                    cachePv.ScrollToTime(2200);
                    Rectangle cstage = cachePv.StageRect;
                    Rectangle ignoreTime = cachePv.TimeTextRect;
                    ignoreTime.Inflate(2, 2);
                    using (Bitmap first = new Bitmap(cachePv.Width, cachePv.Height))
                    {
                        cachePv.DrawToBitmap(first, new Rectangle(0, 0, cachePv.Width, cachePv.Height));
                        int b0 = cachePv.StaticCacheBuildCount;
                        using (Bitmap reference = new Bitmap(cachePv.Width, cachePv.Height))
                        {
                            using (Graphics rg = Graphics.FromImage(reference)) cachePv.RenderReference(rg);
                            int diff = CountPixelDiff(first, reference, 4, ignoreTime);
                            using (Bitmap again1 = new Bitmap(cachePv.Width, cachePv.Height))
                            using (Bitmap again2 = new Bitmap(cachePv.Width, cachePv.Height))
                            {
                                cachePv.DrawToBitmap(again1, new Rectangle(0, 0, cachePv.Width, cachePv.Height));
                                int b1 = cachePv.StaticCacheBuildCount;
                                long d1 = cachePv.DynamicPaintCount;
                                cachePv.DrawToBitmap(again2, new Rectangle(0, 0, cachePv.Width, cachePv.Height));
                                int b2 = cachePv.StaticCacheBuildCount;
                                long d2 = cachePv.DynamicPaintCount;
                                // T71 起：整控件重绘必须重画动态层（否则缓存 blit 会擦掉 notes）；缓存仍复用。
                                bool reuse = b1 == b0 && b2 == b0 && d2 >= d1;
                                bool telemetry = cachePv.PaintTelemetryCount > 0 &&
                                                 cachePv.PaintTelemetryAverageMs > 0 &&
                                                 cachePv.PaintTelemetryAverageMs < 30 &&
                                                 cachePv.StaticCacheBuildLastMs > 0;
                                Check("beatmap preview: static UI cache reuses and matches reference pixels (T67)",
                                      diff == 0 && reuse && telemetry,
                                      "diff=" + diff + " builds=" + b0 + "/" + b1 + "/" + b2 +
                                      " dyn=" + d1 + "/" + d2 + " (full-repaint must redraw dynamic) avg=" +
                                      Math.Round(cachePv.PaintTelemetryAverageMs, 2) + "ms " +
                                      (diff == 0 ? "" : PixelDiffDetail(first, reference, 4, ignoreTime)));

                                // 动态层变化（格线开关）不应重建静态缓存：像素变、缓存不重建
                                int bGrid = cachePv.StaticCacheBuildCount;
                                cachePv.BeatGridVisible = false;
                                using (Bitmap noGrid = new Bitmap(cachePv.Width, cachePv.Height))
                                {
                                    cachePv.DrawToBitmap(noGrid, new Rectangle(0, 0, cachePv.Width, cachePv.Height));
                                    int diffGrid;
                                    using (Bitmap refGrid = new Bitmap(cachePv.Width, cachePv.Height))
                                    {
                                        using (Graphics rg2 = Graphics.FromImage(refGrid)) cachePv.RenderReference(rg2);
                                        diffGrid = CountPixelDiff(noGrid, refGrid, 4, ignoreTime);
                                    }
                                    int gridBuilds = cachePv.StaticCacheBuildCount - bGrid;
                                    bool gridDynamicOnly = gridBuilds == 0 && diffGrid == 0 &&
                                        CountPixelDiff(first, noGrid, 4, ignoreTime) > 0;
                                    // 隐藏 Note 区会改变静态布局，随后重复绘制应复用新缓存。
                                    int bHide = cachePv.StaticCacheBuildCount;
                                    cachePv.NotesAndHeadsVisible = false;
                                    using (Bitmap hidden = new Bitmap(cachePv.Width, cachePv.Height))
                                    {
                                        cachePv.DrawToBitmap(hidden, new Rectangle(0, 0, cachePv.Width, cachePv.Height));
                                        int whiteHidden = CountNearColor(hidden, Color.White, 2, cstage);
                                        int hideBuilds = cachePv.StaticCacheBuildCount - bHide;
                                        cachePv.DrawToBitmap(hidden, new Rectangle(0, 0, cachePv.Width, cachePv.Height));
                                        bool hideReuses = cachePv.StaticCacheBuildCount == bHide + hideBuilds;
                                        Check("beatmap preview: grid toggle reuses static cache and hiding the Note region rebuilds it once",
                                              gridDynamicOnly && cachePv.StageRect.Width == 0 && whiteHidden == 0 &&
                                              hideBuilds == 1 && hideReuses,
                                              "gridBuild=" + gridBuilds + " gridDiff=" + diffGrid +
                                              " hideBuild=" + hideBuilds + " hideReuses=" + hideReuses +
                                              " whiteHidden=" + whiteHidden);
                                        cachePv.NotesAndHeadsVisible = true;
                                    }
                                }

                                // 静态状态变化（细分）与尺寸变化必须使缓存重建
                                int bDiv = cachePv.StaticCacheBuildCount;
                                cachePv.BeatDivisor = 8;
                                using (Bitmap divBmp = new Bitmap(cachePv.Width, cachePv.Height))
                                    cachePv.DrawToBitmap(divBmp, new Rectangle(0, 0, cachePv.Width, cachePv.Height));
                                int bDiv2 = cachePv.StaticCacheBuildCount;
                                cachePv.Size = new Size(760, 580);
                                cachePv.RecalcLayout();
                                using (Bitmap resizeBmp = new Bitmap(cachePv.Width, cachePv.Height))
                                    cachePv.DrawToBitmap(resizeBmp, new Rectangle(0, 0, cachePv.Width, cachePv.Height));
                                int bResize = cachePv.StaticCacheBuildCount;
                                Check("beatmap preview: static cache rebuilds on divisor/size change (T67)",
                                      bDiv2 > bDiv && bResize > bDiv2,
                                      "div=" + bDiv + "/" + bDiv2 + " resize=" + bResize);
                            }
                        }
                    }
                    cachePv.Dispose();
                }

                // Playback performance: opaque static copy keeps pixels, clipping and ownership.
                CheckStaticSurfaceCopy();

                // ---- T68：同 metadata/同 note 数/同时间/同 keys 的谱面切换/刷新重载必须立即正确显示 ----
                {
                    string meta = "osu file format v14\r\n[General]\r\nMode: 3\r\n[Metadata]\r\n" +
                                  "Title:SameTitle\r\nVersion:SameVersion\r\n[TimingPoints]\r\n" +
                                  "0,500,4,0,0,100,1,0\r\n[HitObjects]\r\n";
                    string chartA = meta + "64,192,1000,1,0,0:0:0:0:\r\n192,192,1500,1,0,0:0:0:0:\r\n";
                    string chartB = meta + "320,192,1000,1,0,0:0:0:0:\r\n448,192,1500,1,0,0:0:0:0:\r\n";
                    BeatmapPreview sw = new BeatmapPreview();
                    sw.Size = new Size(820, 620);
                    sw.LoadBeatmapText(chartA);
                    sw.RecalcLayout();
                    Rectangle swStage = sw.StageRect;
                    using (Bitmap imgA = new Bitmap(sw.Width, sw.Height))
                    {
                        sw.DrawToBitmap(imgA, new Rectangle(0, 0, sw.Width, sw.Height));
                        int whiteA = CountNearColor(imgA, Color.White, 2, swStage);
                        int buildA = sw.StaticCacheBuildCount;
                        long dynA = sw.DynamicPaintCount;
                        sw.LoadBeatmapText(chartB);   // 同 metadata/同 note 数/同时间/keys，仅列不同
                        sw.RecalcLayout();
                        using (Bitmap imgB = new Bitmap(sw.Width, sw.Height))
                        {
                            sw.DrawToBitmap(imgB, new Rectangle(0, 0, sw.Width, sw.Height));
                            int whiteB = CountNearColor(imgB, Color.White, 2, swStage);
                            int buildB = sw.StaticCacheBuildCount;
                            long dynB = sw.DynamicPaintCount;
                            int diffAB = CountPixelDiff(imgA, imgB, 0, new Rectangle(0, 0, 0, 0));
                            // 再重载同一内容（模拟“刷新”同文件）也必须重画动态层
                            sw.LoadBeatmapText(chartA);
                            sw.RecalcLayout();
                            using (Bitmap imgA2 = new Bitmap(sw.Width, sw.Height))
                            {
                                sw.DrawToBitmap(imgA2, new Rectangle(0, 0, sw.Width, sw.Height));
                                int whiteA2 = CountNearColor(imgA2, Color.White, 2, swStage);
                                long dynA2 = sw.DynamicPaintCount;
                                int buildA2 = sw.StaticCacheBuildCount;
                                Check("beatmap preview: chart switch/reload invalidates caches immediately (T68)",
                                      whiteA > 0 && whiteB > 0 && whiteA2 > 0 &&
                                      buildB > buildA && dynB > dynA && diffAB > 0 &&
                                      buildA2 > buildB && dynA2 > dynB,
                                      "white=" + whiteA + "/" + whiteB + "/" + whiteA2 +
                                      " build=" + buildA + "/" + buildB + "/" + buildA2 +
                                      " dyn=" + dynA + "/" + dynB + "/" + dynA2 + " diffAB=" + diffAB);
                            }
                        }
                    }
                    sw.Dispose();
                }

                // ---- T71：暂停 / 暂停+鼠标移出后预览元素必须立即显示（缓存重绘边界）----
                {
                    BeatmapPreview pausePv = new BeatmapPreview();
                    pausePv.Size = new Size(820, 620);
                    pausePv.LoadBeatmapText(
                        "osu file format v14\r\n[General]\r\nMode: 3\r\n[TimingPoints]\r\n" +
                        "0,500,4,0,0,100,1,0\r\n[HitObjects]\r\n" +
                        "64,192,1000,1,0,0:0:0:0:\r\n192,192,1500,128,0,3000:0:0:0:0:\r\n" +
                        "320,192,3200,1,0,0:0:0:0:\r\n");
                    pausePv.RecalcLayout();
                    pausePv.PreviewSpanMs = 2000;
                    pausePv.ScrollToTime(1200);
                    Rectangle pStage = pausePv.StageRect;
                    pausePv.Play();
                    for (int i = 0; i < 8; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(10); }
                    pausePv.Pause();
                    int whitePaused;
                    using (Bitmap b = new Bitmap(pausePv.Width, pausePv.Height))
                    {
                        pausePv.DrawToBitmap(b, new Rectangle(0, 0, pausePv.Width, pausePv.Height));
                        whitePaused = CountNearColor(b, Color.White, 2, pStage);
                    }
                    // 纯重绘（动态签名未变）也不能把动态层擦掉：旧实现此处会白像素=0
                    pausePv.Invalidate();
                    int whiteRepaint;
                    using (Bitmap b = new Bitmap(pausePv.Width, pausePv.Height))
                    {
                        pausePv.DrawToBitmap(b, new Rectangle(0, 0, pausePv.Width, pausePv.Height));
                        whiteRepaint = CountNearColor(b, Color.White, 2, pStage);
                    }
                    // 模拟鼠标移出预览区（OnMouseLeave）
                    System.Reflection.MethodInfo leave = typeof(BeatmapPreview).GetMethod(
                        "OnMouseLeave", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                    leave.Invoke(pausePv, new object[] { EventArgs.Empty });
                    int whiteLeave;
                    using (Bitmap b = new Bitmap(pausePv.Width, pausePv.Height))
                    {
                        pausePv.DrawToBitmap(b, new Rectangle(0, 0, pausePv.Width, pausePv.Height));
                        whiteLeave = CountNearColor(b, Color.White, 2, pStage);
                    }
                    // 遮挡/缩放后恢复也必须立即显示
                    pausePv.Size = new Size(860, 640);
                    pausePv.RecalcLayout();
                    int whiteResize;
                    using (Bitmap b = new Bitmap(pausePv.Width, pausePv.Height))
                    {
                        pausePv.DrawToBitmap(b, new Rectangle(0, 0, pausePv.Width, pausePv.Height));
                        whiteResize = CountNearColor(b, Color.White, 2, pausePv.StageRect);
                    }
                    pausePv.Dispose();
                    Check("beatmap preview: pause/mouse-leave/repaint keep dynamic elements visible (T71)",
                          whitePaused > 0 && whiteRepaint > 0 && whiteLeave > 0 && whiteResize > 0,
                          "paused=" + whitePaused + " repaint=" + whiteRepaint +
                          " leave=" + whiteLeave + " resize=" + whiteResize);
                }

                // ---- T78/T81：UI 高优先级交互期间预览限频（约60fps）而非完全停掉，结束后恢复 ----
                {
                    BeatmapPreview uib = new BeatmapPreview();
                    uib.Size = new Size(820, 620);
                    uib.LoadBeatmapText(
                        "osu file format v14\r\n[General]\r\nMode: 3\r\n[TimingPoints]\r\n" +
                        "0,500,4,0,0,100,1,0\r\n[HitObjects]\r\n64,192,1000,1,0,0:0:0:0:\r\n" +
                        "192,192,2000,128,0,3000:0:0:0:0:\r\n");
                    uib.RecalcLayout();
                    uib.PreviewSpanMs = 2000;
                    uib.ScrollToTime(1200);
                    uib.Play();
                    bool busyDetected = false, clockAdvanced = false, limited = false, afterGap = false;
                    int whitePaused = 0;
                    bool resumed = false;
                    int rateClamp = 0;
                    BeatmapPreview.SetUiActivityBusyProviderForTest(delegate { return true; });
                    try
                    {
                        busyDetected = uib.UiActivityBusyNow;
                        int judge0 = uib.TimeAtJudgeLine;
                        int paint0 = uib.FramePaintCount;
                        // Busy 下连续 30ms 内只允许约 60fps 的少量重绘（不是 0，也不是每 tick 都画）
                        for (int i = 0; i < 30; i++) uib.AdvancePlayback(1);
                        int busyPaints = uib.FramePaintCount - paint0;
                        clockAdvanced = Math.Abs(uib.TimeAtJudgeLine - (judge0 + 30)) <= 1;
                        limited = busyPaints <= 3 && clockAdvanced;
                        System.Threading.Thread.Sleep(25);
                        int paintBeforeGap = uib.FramePaintCount;
                        uib.AdvancePlayback(20);
                        afterGap = uib.FramePaintCount > paintBeforeGap;
                        // 暂停必须立即恢复绘制（不受 Busy 影响）
                        uib.Pause();
                        using (Bitmap b = new Bitmap(uib.Width, uib.Height))
                        {
                            uib.DrawToBitmap(b, new Rectangle(0, 0, uib.Width, uib.Height));
                            whitePaused = CountNearColor(b, Color.White, 2, uib.StageRect);
                        }
                        uib.BusyPreviewFrameRate = 10;   // 下限 30
                        rateClamp = uib.BusyPreviewFrameRate;
                        uib.BusyPreviewFrameRate = 120;  // 上限 60
                        rateClamp += uib.BusyPreviewFrameRate;
                        BeatmapPreview.SetUiActivityBusyProviderForTest(null);
                        uib.Play();
                        int paint1 = uib.FramePaintCount;
                        uib.AdvancePlayback(50);
                        resumed = uib.FramePaintCount > paint1;
                        uib.Pause();
                    }
                    finally { BeatmapPreview.SetUiActivityBusyProviderForTest(null); }
                    uib.Dispose();
                    Check("beatmap preview: UI busy keeps preview animating at ~60fps and resumes (T78/T81)",
                          busyDetected && limited && afterGap && whitePaused > 0 && resumed && rateClamp == 90,
                          "busy=" + busyDetected + " limited=" + limited + " afterGap=" + afterGap +
                          " pausedWhite=" + whitePaused + " resumed=" + resumed + " rateClamp=" + rateClamp);
                }

                // ---- T97：note 区几何 + 变速预览区 + 红线 BPM 折线图 ----
                {
                    string chart4 =
                        "osu file format v14\r\n[General]\r\nMode: 3\r\n" +
                        "[Metadata]\r\nTitle:TempoTest\r\nVersion:4K\r\n" +
                        "[Difficulty]\r\nCircleSize:4\r\n" +
                        "[TimingPoints]\r\n0,500,4,0,0,100,1,0\r\n1000,400,4,0,0,100,1,0\r\n" +
                        "[HitObjects]\r\n64,192,3000,1,0,0:0:0:0:\r\n192,192,4000,1,0,0:0:0:0:\r\n";
                    string chart7 = chart4.Replace("CircleSize:4", "CircleSize:7").Replace("Version:4K", "Version:7K");
                    BeatmapPreview t4 = new BeatmapPreview();
                    t4.Size = new Size(1000, 700);
                    t4.LoadBeatmapText(chart4);
                    t4.RecalcLayout();
                    Rectangle s4 = t4.StageRect;
                    // UI renewal: both renderers share the 720-high design space.
                    // Keep the production rounding order, then compare actual rectangles.
                    float stageScale = t4.ClientSize.Height / 720f;
                    int designLane = (int)Math.Round(Math.Round(s4.Height / (double)stageScale * 0.155) * 0.8);
                    int expectLane = (int)Math.Round(designLane * stageScale);
                    int gap = (int)Math.Round(Math.Round(designLane * 0.5) * stageScale);
                    int progressW = (int)Math.Round(Math.Round(designLane * 0.6) * stageScale);
                    bool geo4 = t4.DefaultLaneWidth == expectLane &&
                                Math.Abs(s4.Width - 4 * expectLane) <= 1 &&
                                Math.Abs(t4.TempoRect.Width - 2 * expectLane) <= 1 &&
                                Math.Abs(t4.RedColumnRect.Width - expectLane) <= 1 &&
                                Math.Abs(t4.GreenColumnRect.Width - expectLane) <= 1 &&
                                t4.RedColumnRect.Right == t4.GreenColumnRect.Left &&
                                Math.Abs(t4.ProgressRect.Width - progressW) <= 1 &&
                                Math.Abs((t4.TempoRect.Left - t4.ProgressRect.Right) - gap) <= 1 &&
                                Math.Abs((s4.Left - t4.TempoRect.Right) - gap) <= 1;
                    float expectNoteH = Math.Min(18f * stageScale, Math.Max(7f * stageScale, expectLane * 0.16f)) * 1.2f;
                    BeatmapPreview t7 = new BeatmapPreview();
                    t7.Size = new Size(1000, 700);
                    t7.LoadBeatmapText(chart7);
                    t7.RecalcLayout();
                    bool geo7 = Math.Abs(t7.StageRect.Width - s4.Width) <= 1 &&
                                Math.Abs(t7.NoteHeightPx() - expectNoteH) <= 0.02f;
                    double lane7 = t7.StageRect.Width / 7.0;
                    t4.PreviewSpanMs = 2000;
                    t4.ScrollToTime(500);
                    t4.BeatGridVisible = false;
                    t4.RecalcLayout();
                    t4.SetBaseBpm(120);
                    Rectangle rc = t4.RedColumnRect;
                    int x0 = t4.TempoXForBpm(0);
                    int xBase = t4.TempoXForBpm(120);
                    int x2Base = t4.TempoXForBpm(240);
                    int center = rc.Left + rc.Width / 2;
                    bool mapLinear = Math.Abs(x0 - rc.Right) <= 1 && Math.Abs(xBase - center) <= 1 &&
                                     Math.Abs(x2Base - rc.Left) <= 1 &&
                                     Math.Abs(t4.MaxRedBpm - 150) < 1e-9;
                    string chartLog =
                        "osu file format v14\r\n[General]\r\nMode: 3\r\n" +
                        "[Metadata]\r\nTitle:LogTest\r\nVersion:4K\r\n" +
                        "[Difficulty]\r\nCircleSize:4\r\n" +
                        "[TimingPoints]\r\n0,600,4,0,0,100,1,0\r\n1000,200,4,0,0,100,1,0\r\n" +
                        "[HitObjects]\r\n64,192,3000,1,0,0:0:0:0:\r\n";
                    BeatmapPreview tl = new BeatmapPreview();
                    tl.Size = new Size(1000, 700);
                    tl.LoadBeatmapText(chartLog);
                    tl.RecalcLayout();
                    tl.SetBaseBpm(0);   // 自动=最长红线区间 BPM（C 的 ComputeDefaultBaseBpm）
                    bool autoBase = Math.Abs(tl.BaseBpm - 300) < 1e-9;
                    tl.SetBaseBpm(100);
                    Rectangle rl = tl.RedColumnRect;
                    RaiseMouse(tl, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, rl.Left + rl.Width / 2, rl.Top + 3, 0));
                    int midBpm = (int)Math.Round(Math.Sqrt(100.0 * 300.0));
                    int xMax = tl.TempoXForBpm(300);
                    int xMid = tl.TempoXForBpm(midBpm);
                    int c = rl.Left + rl.Width / 2;
                    bool mapLog = autoBase && Math.Abs(xMax - rl.Left) <= 1 &&
                                  Math.Abs(xMid - c) <= 2 &&
                                  Math.Abs(tl.TempoXForBpm(100) - rl.Right) <= 1;
                    int fillPixels = 0, greenFill = 0, fillLeft = 0, fillRight = 0;
                    using (Bitmap bmp = new Bitmap(t4.Width, t4.Height))
                    {
                        t4.DrawToBitmap(bmp, new Rectangle(0, 0, t4.Width, t4.Height));
                        fillPixels = CountNearColor(bmp, Color.FromArgb(58, 30, 37), 6, t4.RedColumnRect);
                        Rectangle rcL = new Rectangle(t4.RedColumnRect.Left, t4.RedColumnRect.Top,
                            t4.RedColumnRect.Width / 2, t4.RedColumnRect.Height);
                        Rectangle rcR = new Rectangle(t4.RedColumnRect.Left + t4.RedColumnRect.Width / 2,
                            t4.RedColumnRect.Top, t4.RedColumnRect.Width - t4.RedColumnRect.Width / 2,
                            t4.RedColumnRect.Height);
                        fillLeft = CountNearColor(bmp, Color.FromArgb(58, 30, 37), 6, rcL);
                        fillRight = CountNearColor(bmp, Color.FromArgb(58, 30, 37), 6, rcR);
                        Rectangle greenBody = Rectangle.Inflate(t4.GreenColumnRect, -2, -2);
                        int header = Ui.S(32);
                        greenBody.Y += header;
                        greenBody.Height -= header;
                        greenFill = CountNearColor(bmp, Color.FromArgb(58, 30, 37), 2, greenBody);
                    }
                    bool colors = BeatmapPreview.TempoRedColor.ToArgb() == Color.FromArgb(180, 20, 20).ToArgb() &&
                                  BeatmapPreview.TempoGreenColor.ToArgb() == Color.FromArgb(155, 254, 1).ToArgb() &&
                                  fillPixels > 0 && fillLeft > 0 && fillRight > 0 && greenFill == 0;
                    int builds0 = t4.StaticCacheBuildCount;
                    long dyn0 = t4.DynamicPaintCount;
                    t4.SetBaseBpm(180);
                    using (Bitmap b = new Bitmap(t4.Width, t4.Height))
                        t4.DrawToBitmap(b, new Rectangle(0, 0, t4.Width, t4.Height));
                    bool cacheBase = t4.StaticCacheBuildCount == builds0 && t4.DynamicPaintCount > dyn0;
                    int builds1 = t4.StaticCacheBuildCount;
                    t4.LoadBeatmapText(chart7);
                    t4.RecalcLayout();
                    using (Bitmap b = new Bitmap(t4.Width, t4.Height))
                        t4.DrawToBitmap(b, new Rectangle(0, 0, t4.Width, t4.Height));
                    bool cacheChart = t4.StaticCacheBuildCount > builds1;
                    t4.Dispose(); t7.Dispose(); tl.Dispose();
                    Check("beatmap preview: T97 note lanes fixed 4K-width geometry / no gaps",
                          geo4 && geo7, "geo4=" + geo4 + " geo7=" + geo7 +
                          " lane=" + expectLane + "/" + t4.DefaultLaneWidth + " stage4=" + s4 +
                          " tempo=" + t4.TempoRect + " prog=" + t4.ProgressRect +
                          " red=" + t4.RedColumnRect + " green=" + t4.GreenColumnRect +
                          " gap=" + gap + " pw=" + progressW +
                          " stage7=" + t7.StageRect + " lane7=" + lane7);
                    Check("beatmap preview: T97 red-line BPM mapping linear/log + colors/fill/opacity",
                          mapLinear && mapLog && colors,
                          "linear=" + mapLinear + " log=" + mapLog + " colors=" + colors +
                          " fill=" + fillPixels + "(" + fillLeft + "/" + fillRight + ") greenFill=" + greenFill +
                          " x0=" + x0 + " base=" + xBase + " c=" + center + " 2base=" + x2Base);
                    Check("beatmap preview: T97 base BPM change redraws dynamic without static rebuild (T67)",
                          cacheBase && cacheChart, "base=" + cacheBase + " chart=" + cacheChart);
                }

                // 全谱轨显示原谱 BPM 折线和最终输出 SV，可在两者交点混色。
                {
                    string chart101 =
                        "osu file format v14\r\n[General]\r\nMode: 3\r\n" +
                        "[Metadata]\r\nTitle:ProgressTest\r\nVersion:4K\r\n" +
                        "[Difficulty]\r\nCircleSize:4\r\n" +
                        "[TimingPoints]\r\n0,500,4,0,0,100,1,0\r\n1000,400,4,0,0,100,1,0\r\n" +
                        "500,-100,4,0,0,100,0,0\r\n1500,-50,4,0,0,100,0,0\r\n" +
                        "[HitObjects]\r\n64,192,3000,1,0,0:0:0:0:\r\n192,192,4000,1,0,0:0:0:0:\r\n";
                    BeatmapPreview t = new BeatmapPreview();
                    t.Size = new Size(1000, 700);
                    t.LoadBeatmapText(chart101);
                    t.RecalcLayout();
                    t.PreviewSpanMs = 2000;
                    t.ScrollToTime(500);
                    t.SetBaseBpm(120);
                    t.BeatGridVisible = false;
                    Doc overviewProject = new Doc();
                    BeatmapDoc overviewTarget = new BeatmapDoc("Overview");
                    overviewProject.Beatmaps.Add(overviewTarget);
                    t.SetSvFinalCompositeForHost(overviewProject, overviewTarget);
                    int redLeft = 0, greenOnly = 0, overlap = 0;
                    int connPixels = 0;
                    using (Bitmap bmp = new Bitmap(t.Width, t.Height))
                    {
                        t.DrawToBitmap(bmp, new Rectangle(0, 0, t.Width, t.Height));
                        Rectangle rc = t.RedColumnRect;
                        foreach (OsuTimingPoint tp in t.Chart.UninheritedPoints)
                        {
                            float y = t.YOf(tp.TimeExact);
                            if (y < rc.Top || y > rc.Bottom) continue;
                            int x = t.TempoXForBpm(tp.Bpm);
                            if (x >= rc.Right) continue;
                            connPixels += CountNearColor(bmp, Color.FromArgb(180, 20, 20), 10,
                                new Rectangle(x, (int)y - 1, rc.Right - x, 3));
                        }
                        Rectangle pr = t.ProgressRect;
                        redLeft = CountNearColor(bmp, Color.FromArgb(147, 23, 25), 12, pr);
                        // T122：进度视口框白色25%填充位于红/绿线之下；green 放宽以覆盖合成色，
                        // mix 必须保持紧容差（D/T124：18 才能区分“真重叠”与白底红线合成色）
                        greenOnly = CountNearColor(bmp, Color.FromArgb(122, 206, 10), 35, pr);
                        overlap = CountNearColor(bmp, Color.FromArgb(168, 60, 18), 18, pr);
                    }
                    // 同一张原谱隐藏 osu SV 参与后应只剩红线；无红线的输出仍画绿线。
                    int mixNoGreen = 0, greenNoRed = 0, mixNoRed = 0;
                    string chart101NoRed = chart101.Replace(
                        "0,500,4,0,0,100,1,0\r\n1000,400,4,0,0,100,1,0\r\n", "");
                    overviewTarget.SvBaseVisible = false;
                    t.SetSvFinalCompositeForHost(overviewProject, overviewTarget);
                    int redWithoutOutput, greenWithoutOutput;
                    using (Bitmap noOutput = new Bitmap(t.Width, t.Height))
                    {
                        t.DrawToBitmap(noOutput, t.ClientRectangle);
                        redWithoutOutput = CountNearColor(noOutput, Color.FromArgb(147, 23, 25), 12, t.ProgressRect);
                        greenWithoutOutput = CountNearColor(noOutput, Color.FromArgb(122, 206, 10), 35, t.ProgressRect);
                        mixNoGreen = CountNearColor(noOutput, Color.FromArgb(168, 60, 18), 18, t.ProgressRect);
                    }
                    overviewTarget.SvBaseVisible = true;
                    using (BeatmapPreview tnr = new BeatmapPreview())
                    {
                        tnr.Size = new Size(1000, 700);
                        tnr.LoadBeatmapText(chart101NoRed);
                        tnr.RecalcLayout();
                        tnr.PreviewSpanMs = 2000;
                        tnr.ScrollToTime(500);
                        tnr.SetBaseBpm(120);
                        tnr.BeatGridVisible = false;
                        tnr.SetSvFinalCompositeForHost(overviewProject, overviewTarget);
                        using (Bitmap nr = new Bitmap(tnr.Width, tnr.Height))
                        {
                            tnr.DrawToBitmap(nr, new Rectangle(0, 0, tnr.Width, tnr.Height));
                            greenNoRed = CountNearColor(nr, Color.FromArgb(122, 206, 10), 35, tnr.ProgressRect);
                            mixNoRed = CountNearColor(nr, Color.FromArgb(168, 60, 18), 18, tnr.ProgressRect);
                        }
                    }
                    bool outputGated = redWithoutOutput > 0 && greenWithoutOutput == 0 && mixNoGreen == 0;
                    t.Dispose();
                    Check("beatmap preview: BPM connectors and overview ink use original BPM and final output SV",
                          connPixels > 0 && redLeft > 0 && greenOnly > 0 && overlap > 0 &&
                          outputGated && greenNoRed > 0 && mixNoRed == 0,
                          "conn=" + connPixels + " overview R/G/mix=" + redLeft + "/" + greenOnly + "/" +
                          overlap + " output hidden R/G/mix=" + redWithoutOutput + "/" + greenWithoutOutput +
                          "/" + mixNoGreen + " no BPM G/mix=" + greenNoRed + "/" + mixNoRed);
                }

                // ---- T122：note 线图层 + 进度区可拖动视口框 ----
                {
                    string chart122 =
                        "osu file format v14\r\n[General]\r\nMode: 3\r\n" +
                        "[Metadata]\r\nTitle:T122Test\r\nVersion:4K\r\n" +
                        "[Difficulty]\r\nCircleSize:4\r\n" +
                        "[TimingPoints]\r\n0,500,4,0,0,100,1,0\r\n1000,400,4,0,0,100,1,0\r\n" +
                        "0,-100,4,0,0,100,0,0\r\n1000,-100,4,0,0,100,0,0\r\n" +
                        "[HitObjects]\r\n64,192,1000,1,0,0:0:0:0:\r\n" +
                        "192,192,2000,1,0,0:0:0:0:\r\n256,192,2000,1,0,0:0:0:0:\r\n" +
                        "64,192,3000,1,0,0:0:0:0:\r\n192,192,3000,1,0,0:0:0:0:\r\n" +
                        "256,192,3000,1,0,0:0:0:0:\r\n320,192,3000,1,0,0:0:0:0:\r\n" +
                        "64,192,4000,128,0,6000:0:0:0:0:\r\n";
                    BeatmapPreview q = new BeatmapPreview();
                    q.Size = new Size(1000, 700);
                    q.LoadBeatmapText(chart122);
                    q.RecalcLayout();
                    q.PreviewSpanMs = 4000;
                    q.ScrollToTime(3000);
                    bool defaultOff = !q.NoteLinesVisible;
                    List<BeatmapPreview.NoteLineInfo> lines = q.NoteLinesForTest();
                    bool countOk = lines.Count == 4 &&
                                   q.NoteLineCountAtForTest(1000) == 1 &&
                                   q.NoteLineCountAtForTest(2000) == 2 &&
                                   q.NoteLineCountAtForTest(3000) == 4 &&
                                   q.NoteLineCountAtForTest(4000) == 1 &&
                                   q.NoteLineCountAtForTest(6000) == 0;   // LN 面尾不算
                    bool colorOk = BeatmapPreview.NoteLineColor.ToArgb() == Color.FromArgb(0, 255, 204).ToArgb() &&
                                   BeatmapPreview.NoteLineDrawColor.A == 200;
                    bool widthOk = Math.Abs(BeatmapPreview.NoteLineWidthForPresses(1) - Math.Max(1f, Ui.S(1))) < 1e-3f &&
                                   Math.Abs(BeatmapPreview.NoteLineWidthForPresses(2) - Math.Max(1f, Ui.S(2))) < 1e-3f &&
                                   Math.Abs(BeatmapPreview.NoteLineWidthForPresses(4) - Math.Max(1f, Ui.S(4))) < 1e-3f &&
                                   Math.Abs(BeatmapPreview.NoteLineWidthForPresses(99) - Math.Max(1f, Ui.S(16))) < 1e-3f;
                    int builds0 = q.StaticCacheBuildCount;
                    long dyn0 = q.DynamicPaintCount;
                    q.BeatGridVisible = false;   // 只画 note 线，便于像素计数
                    using (Bitmap baseline = new Bitmap(q.Width, q.Height))
                        q.DrawToBitmap(baseline, new Rectangle(0, 0, q.Width, q.Height));
                    builds0 = q.StaticCacheBuildCount;
                    dyn0 = q.DynamicPaintCount;
                    q.NoteLinesVisible = true;
                    int cyanOn, cyanProgress, cyanOff;
                    using (Bitmap b = new Bitmap(q.Width, q.Height))
                    {
                        q.DrawToBitmap(b, new Rectangle(0, 0, q.Width, q.Height));
                        cyanOn = CountNearColor(b, Color.FromArgb(6, 207, 169), 80, q.StageRect);
                        cyanProgress = CountNearColor(b, Color.FromArgb(6, 207, 169), 80, q.ProgressRect);
                    }
                    bool toggleDyn = q.StaticCacheBuildCount == builds0 && q.DynamicPaintCount > dyn0;
                    q.NoteLinesVisible = false;
                    using (Bitmap b = new Bitmap(q.Width, q.Height))
                    {
                        q.DrawToBitmap(b, new Rectangle(0, 0, q.Width, q.Height));
                        cyanOff = CountNearColor(b, Color.FromArgb(6, 207, 169), 80, q.StageRect);
                    }
                    bool noteLinesOk = defaultOff && countOk && colorOk && widthOk &&
                                        cyanOn > 0 && cyanOff == 0 && cyanProgress == 0 && toggleDyn;
                    Check("beatmap preview: T122 note lines toggle/press widths/LN head/no tail/colors",
                          noteLinesOk,
                          "off=" + defaultOff + " n=" + lines.Count + " counts=" +
                          q.NoteLineCountAtForTest(1000) + "/" + q.NoteLineCountAtForTest(2000) + "/" +
                          q.NoteLineCountAtForTest(3000) + "/" + q.NoteLineCountAtForTest(4000) + "/" +
                          q.NoteLineCountAtForTest(6000) + " color=" + colorOk + " width=" + widthOk +
                          " on/off/prog=" + cyanOn + "/" + cyanOff + "/" + cyanProgress +
                          " dyn=" + toggleDyn);

                    // 进度区视口框：边界=当前 note 区可见窗口映射；宽度=进度区宽
                    q.PreviewSpanMs = 4000;
                    q.ScrollToTime(3000);
                    q.RecalcLayout();
                    Rectangle progRect = q.ProgressRect;
                    Rectangle vr = q.ProgressViewportRect;
                    double visA = Math.Max(0, Math.Min(q.TimeAtY(q.StageRect.Top), q.TimeAtY(q.StageRect.Bottom)));
                    double visB = Math.Min(q.TimelineEndMs, Math.Max(q.TimeAtY(q.StageRect.Top), q.TimeAtY(q.StageRect.Bottom)));
                    int expectTop = (int)Math.Round(q.ProgressYForTest(visB));
                    int expectBottom = (int)Math.Round(q.ProgressYForTest(visA));
                    if (expectTop > expectBottom) { int tmp = expectTop; expectTop = expectBottom; expectBottom = tmp; }
                    bool mapOk = vr.Width == progRect.Width &&
                                 Math.Abs(vr.Top - expectTop) <= 1 &&
                                 Math.Abs(vr.Bottom - expectBottom) <= 1;
                    int centerY = vr.Top + Math.Max(1, vr.Height / 2);
                    double beforeJudge = q.JudgeTimeExact;
                    int staticBeforeDrag = q.StaticCacheBuildCount;
                    long dynBeforeDrag = q.DynamicPaintCount;
                    q.ProgressDragBegin(centerY);
                    bool dragging = q.IsDragging;
                    q.ProgressDragMove(centerY + 2);   // 向下拖 = 更早（滚动语义）
                    double afterJudge = q.JudgeTimeExact;
                    q.ProgressDragEnd(centerY + 2);
                    int fillPixels = 0, borderPixels = 0;
                    using (Bitmap pbmp = new Bitmap(q.Width, q.Height))
                    {
                        q.DrawToBitmap(pbmp, new Rectangle(0, 0, q.Width, q.Height));
                        fillPixels = CountNearColor(pbmp, Color.FromArgb(85, 89, 95), 12, q.ProgressRect);
                        borderPixels = CountNearColor(pbmp, Color.FromArgb(189, 189, 189), 6, q.ProgressRect);
                    }
                    bool cacheDrag = q.StaticCacheBuildCount == staticBeforeDrag && q.DynamicPaintCount > dynBeforeDrag;
                    bool dragOk = dragging && !q.IsDragging && afterJudge < beforeJudge - 1e-9 &&
                                  fillPixels > 0 && borderPixels > 0 && cacheDrag;
                    Check("beatmap preview: T122 progress viewport rect mapping + drag scroll sync",
                          mapOk && dragOk,
                          "rect=" + vr + " prog=" + progRect + " expect=" + expectTop + "/" + expectBottom +
                          " judge=" + beforeJudge + "->" + afterJudge + " drag=" + dragging +
                          " fill/border=" + fillPixels + "/" + borderPixels +
                          " map=" + mapOk + " dragOk=" + dragOk + " cache=" + cacheDrag);

                    string chart122_7 = chart122.Replace("CircleSize:4", "CircleSize:7").Replace("Version:4K", "Version:7K");
                    BeatmapPreview q7 = new BeatmapPreview();
                    q7.Size = new Size(1000, 700);
                    q7.LoadBeatmapText(chart122_7);
                    q7.RecalcLayout();
                    q7.PreviewSpanMs = 4000;
                    q7.ScrollToTime(3000);
                    q7.NoteLinesVisible = true;
                    bool sevenOk = q7.NoteLinesForTest().Count == 4 &&
                                   q7.NoteLineCountAtForTest(3000) == 4 &&
                                   q7.ProgressViewportRect.Width == q7.ProgressRect.Width;
                    Check("beatmap preview: T122 note lines/progress rect 7K geometry", sevenOk,
                          "n=" + q7.NoteLinesForTest().Count + " vp=" + q7.ProgressViewportRect +
                          " prog=" + q7.ProgressRect);
                    q.Dispose(); q7.Dispose();
                }

                // ---- T130：note 线不透明度 + 面尾线（LN 尾点断虚线/父门控） ----
                {
                    string chart130 =
                        "osu file format v14\r\n[General]\r\nMode: 3\r\n" +
                        "[Metadata]\r\nTitle:T130Test\r\nVersion:4K\r\n" +
                        "[Difficulty]\r\nCircleSize:4\r\n" +
                        "[TimingPoints]\r\n0,500,4,0,0,100,1,0\r\n1000,400,4,0,0,100,1,0\r\n" +
                        "[HitObjects]\r\n" +
                        "64,192,500,128,0,2000:0:0:0:0:\r\n" +
                        "192,192,500,128,0,3000:0:0:0:0:\r\n256,192,1500,128,0,3000:0:0:0:0:\r\n" +
                        "64,192,1000,128,0,5000:0:0:0:0:\r\n192,192,1000,128,0,5000:0:0:0:0:\r\n" +
                        "256,192,1500,128,0,5000:0:0:0:0:\r\n320,192,2000,128,0,5000:0:0:0:0:\r\n";
                    BeatmapPreview r = new BeatmapPreview();
                    r.Size = new Size(1000, 700);
                    r.LoadBeatmapText(chart130);
                    r.RecalcLayout();
                    r.PreviewSpanMs = 6000;
                    r.ScrollToTime(2000);
                    r.BeatGridVisible = false;   // 避免格线叠加影响 alpha 像素断言
                    r.NoteLinesVisible = true;
                    r.NoteLinesOpacity = 1.0;
                    bool apiDefault = !r.NoteTailLinesVisible && Math.Abs(r.NoteTailLinesOpacity - 1.0) < 1e-9 &&
                                      Math.Abs(r.NoteLinesOpacity - 1.0) < 1e-9;
                    bool tailIndexOk = r.NoteTailLineCountAtForTest(2000) == 1 &&
                                       r.NoteTailLineCountAtForTest(3000) == 2 &&
                                       r.NoteTailLineCountAtForTest(5000) == 4 &&
                                       r.NoteTailLineCountAtForTest(1000) == 0;   // LN 头不计
                    int solidCount, tailCount, tailWhenParentOff, opacity50Count, opacity0Count;
                    using (Bitmap b = new Bitmap(r.Width, r.Height))
                    {
                        r.DrawToBitmap(b, new Rectangle(0, 0, r.Width, r.Height));
                        solidCount = CountNearColor(b, Color.FromArgb(6, 207, 169), 60,
                            new Rectangle(r.TempoRect.Left, (int)r.YOf(1000) - 1, r.TempoRect.Width, 3));
                    }
                    int cacheBuilds0 = r.StaticCacheBuildCount;
                    long cacheDyn0 = r.DynamicPaintCount;
                    r.NoteTailLinesVisible = true;   // parent note line on -> tail visible
                    using (Bitmap b = new Bitmap(r.Width, r.Height))
                    {
                        r.DrawToBitmap(b, new Rectangle(0, 0, r.Width, r.Height));
                        tailCount = CountNearColor(b, Color.FromArgb(6, 207, 169), 60,
                            new Rectangle(r.TempoRect.Left, (int)r.YOf(5000) - 1, r.TempoRect.Width, 3));
                    }
                    r.NoteLinesVisible = false;      // 父门控：tail 状态保留但不渲染
                    using (Bitmap b = new Bitmap(r.Width, r.Height))
                    {
                        r.DrawToBitmap(b, new Rectangle(0, 0, r.Width, r.Height));
                        tailWhenParentOff = CountNearColor(b, Color.FromArgb(6, 207, 169), 60,
                            new Rectangle(r.TempoRect.Left, (int)r.YOf(5000) - 1, r.TempoRect.Width, 3));
                    }
                    bool tailStateKept = r.NoteTailLinesVisible;
                    r.NoteLinesVisible = true;
                    r.NoteLinesOpacity = 0.5;
                    using (Bitmap b = new Bitmap(r.Width, r.Height))
                    {
                        r.DrawToBitmap(b, new Rectangle(0, 0, r.Width, r.Height));
                        opacity50Count = CountNearColor(b, Color.FromArgb(17, 120, 105), 35,
                            new Rectangle(r.TempoRect.Left, (int)r.YOf(1000) - 1, r.TempoRect.Width, 3));
                    }
                    r.NoteLinesOpacity = 0;
                    using (Bitmap b = new Bitmap(r.Width, r.Height))
                    {
                        r.DrawToBitmap(b, new Rectangle(0, 0, r.Width, r.Height));
                        opacity0Count = CountNearColor(b, Color.FromArgb(6, 207, 169), 60,
                            new Rectangle(r.TempoRect.Left, (int)r.YOf(1000) - 1, r.TempoRect.Width, 3));
                    }
                    r.NoteLinesOpacity = 1.0;
                    bool opacityOk = opacity50Count > 0 && opacity0Count == 0;
                    bool cacheOk = r.StaticCacheBuildCount == cacheBuilds0 && r.DynamicPaintCount > cacheDyn0;
                    bool dashOk = BeatmapPreview.NoteTailLineDashStyle == DashStyle.Dot &&
                                  BeatmapPreview.NoteTailLineColor.ToArgb() == Color.FromArgb(0, 255, 204).ToArgb();
                    bool gateOk = tailCount > 0 && tailWhenParentOff == 0 && tailStateKept;
                    Check("beatmap preview: T130 note lines opacity + tail lines dot/gate/count",
                          apiDefault && tailIndexOk && gateOk && opacityOk && dashOk && cacheOk,
                          "api=" + apiDefault + " tails=" + r.NoteTailLineCountAtForTest(2000) + "/" +
                          r.NoteTailLineCountAtForTest(3000) + "/" + r.NoteTailLineCountAtForTest(5000) +
                          " solid/tail/off=" + solidCount + "/" + tailCount + "/" + tailWhenParentOff +
                          " opacity50/0=" + opacity50Count + "/" + opacity0Count +
                          " gate=" + gateOk + " dash=" + dashOk +
                          " cache=" + cacheOk);
                    r.Dispose();
                }

                // ---- T136：面身/面尾作为 note和面头 的子项，父关不渲染但状态保留 ----
                {
                    BeatmapPreview t136 = new BeatmapPreview();
                    t136.Size = new Size(820, 620);
                    t136.LoadBeatmapText(
                        "osu file format v14\r\n[General]\r\nMode: 3\r\n[TimingPoints]\r\n" +
                        "0,500,4,0,0,100,1,0\r\n[HitObjects]\r\n" +
                        "64,192,1000,128,0,2000:0:0:0:0:\r\n");
                    t136.RecalcLayout();
                    t136.BeatGridVisible = false;
                    t136.ScrollToTime(1500);
                    Rectangle s136 = t136.StageRect;
                    int laneCenter = s136.Left + s136.Width / (2 * t136.Keys);
                    int tailY = (int)(t136.NoteBottomY(2000) - t136.NoteDrawHeight / 2f);
                    Rectangle tailRegion = new Rectangle(laneCenter - 3, tailY - 2, 7, 5);
                    Rectangle bodyRegion = new Rectangle(laneCenter - 3, (int)t136.YOf(1700) - 2, 7, 5);
                    Color bodyColor = Color.FromArgb(162, 164, 167);
                    t136.HoldBodiesVisible = false;
                    t136.HoldBodiesOpacity = 0.63;
                    t136.HoldTailsVisible = true;
                    int tailOnlyTail, tailOnlyBody;
                    using (Bitmap b = new Bitmap(t136.Width, t136.Height))
                    {
                        t136.DrawToBitmap(b, new Rectangle(0, 0, t136.Width, t136.Height));
                        tailOnlyTail = CountNearColor(b, Color.White, 2, tailRegion);
                        tailOnlyBody = CountNearColor(b, bodyColor, 12, bodyRegion);
                    }
                    t136.NotesAndHeadsVisible = false;
                    bool stateKept = !t136.NotesAndHeadsVisible && !t136.HoldBodiesVisible && t136.HoldTailsVisible &&
                                     t136.HoldBodiesOpacity == 0.63 && t136.HoldTailsOpacity == 1.0;
                    int parentOffTail, parentOffBody;
                    using (Bitmap b = new Bitmap(t136.Width, t136.Height))
                    {
                        t136.DrawToBitmap(b, new Rectangle(0, 0, t136.Width, t136.Height));
                        parentOffTail = CountNearColor(b, Color.White, 2, tailRegion);
                        parentOffBody = CountNearColor(b, bodyColor, 12, bodyRegion);
                    }
                    t136.NotesAndHeadsVisible = true;
                    int parentBackTail, parentBackBody;
                    using (Bitmap b = new Bitmap(t136.Width, t136.Height))
                    {
                        t136.DrawToBitmap(b, new Rectangle(0, 0, t136.Width, t136.Height));
                        parentBackTail = CountNearColor(b, Color.White, 2, tailRegion);
                        parentBackBody = CountNearColor(b, bodyColor, 12, bodyRegion);
                    }
                    t136.HoldBodiesVisible = true;
                    t136.HoldBodiesOpacity = 1.0;
                    t136.HoldTailsVisible = false;
                    int bodyOnlyBody, bodyOnlyTail;
                    using (Bitmap b = new Bitmap(t136.Width, t136.Height))
                    {
                        t136.DrawToBitmap(b, new Rectangle(0, 0, t136.Width, t136.Height));
                        bodyOnlyBody = CountNearColor(b, bodyColor, 12, bodyRegion);
                        bodyOnlyTail = CountNearColor(b, Color.White, 2, tailRegion);
                    }
                    t136.HoldTailsVisible = true;
                    int bothBody, bothTail;
                    using (Bitmap b = new Bitmap(t136.Width, t136.Height))
                    {
                        t136.DrawToBitmap(b, new Rectangle(0, 0, t136.Width, t136.Height));
                        bothBody = CountNearColor(b, bodyColor, 12, bodyRegion);
                        bothTail = CountNearColor(b, Color.White, 2, tailRegion);
                    }
                    bool gateOk = tailOnlyTail > 0 && tailOnlyBody == 0 &&
                                  parentOffTail == 0 && parentOffBody == 0 && stateKept &&
                                  parentBackTail > 0 && parentBackBody == 0 &&
                                  bodyOnlyBody > 0 && bodyOnlyTail == 0 &&
                                  bothBody > 0 && bothTail > 0;
                    t136.Dispose();
                    Check("beatmap preview: T136 body/tail are gated by note+heads parent, state preserved",
                          gateOk,
                          "tailOnly=" + tailOnlyTail + "/" + tailOnlyBody +
                          " parentOff=" + parentOffTail + "/" + parentOffBody + " kept=" + stateKept +
                          " parentBack=" + parentBackTail + "/" + parentBackBody +
                          " bodyOnly=" + bodyOnlyBody + "/" + bodyOnlyTail +
                          " both=" + bothBody + "/" + bothTail);
                }

                // ---- T25：音量百分比夹紧 + 播放中实时改倍速（内部时钟路径）----
                pv.VolumePercent = 150;
                bool volHi = pv.VolumePercent == 100;
                pv.VolumePercent = -5;
                bool volLo = pv.VolumePercent == 0;
                pv.VolumePercent = 50;
                Check("beatmap preview: volume percent clamps to 0..100 (T25)",
                      volHi && volLo && pv.VolumePercent == 50,
                      "hi=" + volHi + " lo=" + volLo + " now=" + pv.VolumePercent);
                pv.VolumePercent = 100;
                if (hasSample)
                {
                    pv.ScrollToTime(pv.FirstTimeMs + 1000);
                    pv.PlaybackSpeed = 1.0;
                    pv.Play();
                    pv.AdvancePlayback(1000);
                    int tAt1x = pv.TimeAtJudgeLine;
                    pv.PlaybackSpeed = 0.5;      // 播放中即时改倍速（内部时钟）
                    pv.AdvancePlayback(1000);
                    int tAt05 = pv.TimeAtJudgeLine;
                    pv.Pause();
                    pv.PlaybackSpeed = 1.0;
                    Check("beatmap preview: changing speed while playing applies immediately (T25)",
                          Math.Abs(tAt1x - (pv.FirstTimeMs + 1000 + 1000)) <= 2 &&
                          Math.Abs(tAt05 - (tAt1x + 500)) <= 2,
                          "1x=" + tAt1x + " then05=" + tAt05);
                }

                // ---- T17：音频引擎（mp3 解码 / WSOLA 保音高 / 重采样自然变调 / 控件接线）----
                RunAudioChecks();
            }
            catch (Exception ex)
            {
                Check("beatmap preview: no unexpected exception", false, ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                if (pv != null) pv.Dispose();
            }
        }

        // ==================================================================
        // 58.b T17 音频引擎：mp3 解码 / WSOLA 保音高 / 重采样自然变调 / 控件接线
        // ==================================================================
        static void RunAudioChecks()
        {
            const int Rate = 44100;
            const double Freq = 440.0;
            SineSource sine = new SineSource(Rate, 2, 3.0, Freq);

            // ---- WSOLA（保持音高）：0.5x 输出频率仍 ≈ 440Hz，媒体时钟 1s 输出 = 0.5s 媒体 ----
            sine.SeekToFrame(0);
            WsolaStretcher ws = new WsolaStretcher(sine, 0.5, 0);
            float[] buf = new float[Rate * 2];
            ws.Read(buf, 0, Rate);
            double wsFreq = EstimateFrequency(buf, Rate, 2);
            double wsPos = ws.PositionMs;
            ws.Dispose();
            Check("audio: WSOLA at 0.5x keeps the pitch (~440Hz)",
                  Math.Abs(wsFreq - Freq) < Freq * 0.08, "freq=" + Math.Round(wsFreq, 1));
            Check("audio: WSOLA clock is media-based (1s output @0.5x = 0.5s media)",
                  Math.Abs(wsPos - 500) < 80, "pos=" + Math.Round(wsPos, 1));

            // ---- 重采样（不保持音高）：0.5x → 频率 ≈ 220Hz ----
            sine.SeekToFrame(0);
            ResampleStretcher rs = new ResampleStretcher(sine, 0.5, 0);
            rs.Read(buf, 0, Rate);
            double rsFreq = EstimateFrequency(buf, Rate, 2);
            double rsPos = rs.PositionMs;
            rs.Dispose();
            Check("audio: resampler at 0.5x drops the pitch (~220Hz, natural slowdown)",
                  Math.Abs(rsFreq - Freq / 2) < (Freq / 2) * 0.08, "freq=" + Math.Round(rsFreq, 1));
            Check("audio: resampler clock is media-based too",
                  Math.Abs(rsPos - 500) < 80, "pos=" + Math.Round(rsPos, 1));

            // ---- 1x WSOLA 与输入基本一致 ----
            sine.SeekToFrame(0);
            WsolaStretcher ws1 = new WsolaStretcher(sine, 1.0, 0);
            ws1.Read(buf, 0, Rate);
            double f1 = EstimateFrequency(buf, Rate, 2);
            ws1.Dispose();
            Check("audio: WSOLA at 1.0x is pitch transparent",
                  Math.Abs(f1 - Freq) < Freq * 0.08, "freq=" + Math.Round(f1, 1));

            // ---- MMTIME 标准布局（winmm: 12 字节；传错大小会导致时钟不可靠）----
            Check("audio: MMTIME uses the standard 12-byte layout",
                  WaveOutSink.MmTimeSize == 12, "size=" + WaveOutSink.MmTimeSize);

            // ---- 未知总长（TotalFrames=-1）：EOF 后必须收尾，不能无限输出 ----
            UnknownLengthSource unknown = new UnknownLengthSource(new SineSource(Rate, 2, 1.0, Freq));
            WsolaStretcher wsU = new WsolaStretcher(unknown, 1.0, 0);
            float[] drain = new float[4096 * 2];
            int guard = 0, gotU = 0;
            while (guard < 200)
            {
                int n = wsU.Read(drain, 0, 4096);
                guard++;
                if (n <= 0) break;
                gotU += n / 2;
            }
            bool wsExhausted = wsU.IsExhausted;
            wsU.Dispose();
            unknown.Dispose();
            Check("audio: unknown-length source stops after EOF (no infinite silence)",
                  guard < 200 && gotU > 0 && wsExhausted,
                  "frames=" + gotU + " loops=" + guard + " exhausted=" + wsExhausted);

            // ---- 坏路径 / 坏 mp3：必须返回 false 且 LastError 可读 ----
            BeatmapAudio badAudio = new BeatmapAudio();
            bool badLoad = badAudio.Load(Path.Combine(Path.GetTempPath(), "sp_no_such_audio.mp3"));
            string badErr = badAudio.LastError;
            badAudio.Dispose();
            string fakeMp3 = Path.Combine(Path.GetTempPath(), "sp_broken_audio.mp3");
            try { File.WriteAllBytes(fakeMp3, new byte[256]); } catch { }
            BeatmapAudio fakeAudio = new BeatmapAudio();
            bool fakeLoad = fakeAudio.Load(fakeMp3);
            string fakeErr = fakeAudio.LastError;
            fakeAudio.Dispose();
            try { File.Delete(fakeMp3); } catch { }
            Check("audio: missing / broken mp3 reports a readable LastError",
                  !badLoad && badErr.Length > 0 && !fakeLoad && fakeErr.Length > 0,
                  "missing='" + badErr + "' broken='" + fakeErr + "'");

            // ---- 真实 mp3 解码（验证夹具 audio，找不到 SKIP）----
            string mp3 = AudioSamplePath("Kors K - Dot", "audio.mp3");
            if (mp3 != null)
            {
                Mp3PcmSource src = new Mp3PcmSource(mp3);
                Check("audio: mp3 decoder reports rate/channels",
                      src.SampleRate >= 22050 && src.SampleRate <= 48000 &&
                      src.Channels >= 1 && src.Channels <= 2,
                      "rate=" + src.SampleRate + " ch=" + src.Channels);
                // 从 60s 处取 1s 解码，避免前奏静音导致误判
                src.SeekToFrame(60L * src.SampleRate);
                float[] pcm = new float[src.SampleRate * src.Channels];
                int got = 0;
                int total = 0;
                while (total < pcm.Length)
                {
                    int n = src.Read(pcm, total, pcm.Length - total);
                    if (n <= 0) break;
                    total += n;
                    got = total;
                }
                double maxAbs = 0, rms = 0;
                for (int i = 0; i < got; i++)
                {
                    double a = Math.Abs(pcm[i]);
                    if (a > maxAbs) maxAbs = a;
                    rms += pcm[i] * pcm[i];
                }
                rms = got > 0 ? Math.Sqrt(rms / got) : 0;
                Check("audio: mp3 decodes real non-silent samples",
                      got > src.SampleRate && maxAbs > 0.05 && rms > 0.005 &&
                      src.TotalFrames > src.SampleRate * 10,
                      "got=" + got + " rms=" + Math.Round(rms, 4) + " max=" + Math.Round(maxAbs, 3) +
                      " frames=" + src.TotalFrames);
                src.Dispose();

                BeatmapAudio engine = new BeatmapAudio();
                bool loaded = engine.Load(mp3);
                Check("audio: BeatmapAudio loads the mp3 (rate/duration known)",
                      loaded && engine.HasAudio && engine.SampleRate > 0 &&
                      engine.DurationMs > 10000,
                      engine.LastError + " dur=" + Math.Round(engine.DurationMs));
                engine.Dispose();

                // T25：音量百分比 → waveOut 音量映射与夹紧（实时应用由 waveOutSetVolume 承担）
                BeatmapAudio volEngine = new BeatmapAudio();
                volEngine.Load(mp3);
                volEngine.VolumePercent = 50;
                bool vol50 = volEngine.VolumePercent == 50 &&
                             Math.Abs(volEngine.DesiredWaveVolume - 0xFFFF * 50 / 100) <= 1;
                volEngine.VolumePercent = 150;
                bool volHi = volEngine.VolumePercent == 100;
                volEngine.VolumePercent = -5;
                bool volLo = volEngine.VolumePercent == 0;
                volEngine.Dispose();
                Check("audio: volume percent maps/clamps for waveOut (T25)",
                      vol50 && volHi && volLo,
                      "50=" + vol50 + " hi=" + volHi + " lo=" + volLo);

                // NLayer 任意样本位置 seek 稳健性：先连续解码热身再丢弃，避免 bit reservoir 缺前帧
                Mp3PcmSource seekSrc = new Mp3PcmSource(mp3);
                float[] skim = new float[Math.Max(4096, seekSrc.SampleRate * seekSrc.Channels / 10)];
                seekSrc.SeekToFrame(seekSrc.SampleRate * 5L);
                seekSrc.Read(skim, 0, skim.Length);          // 先正常解码一段
                long[] seekTargets = new long[] {
                    (long)(1.5 * seekSrc.SampleRate),
                    (long)(16.109 * seekSrc.SampleRate),
                    seekSrc.SampleRate * 30L,
                    seekSrc.SampleRate * 60L
                };
                bool seekOk = true;
                string seekDetail = "";
                for (int i = 0; i < seekTargets.Length; i++)
                {
                    seekSrc.SeekToFrame(seekTargets[i]);
                    int n = seekSrc.Read(skim, 0, skim.Length);
                    double mx = 0;
                    for (int j = 0; j < n; j++)
                    {
                        double a = Math.Abs(skim[j]);
                        if (a > mx) mx = a;
                    }
                    if (n <= 0 || mx <= 0.002)
                    {
                        seekOk = false;
                        seekDetail = "i=" + i + " target=" + seekTargets[i] + " n=" + n +
                                     " max=" + Math.Round(mx, 4);
                        break;
                    }
                }
                seekSrc.Dispose();
                Check("audio: mp3 seek to arbitrary positions keeps decoding (reservoir warm-up)",
                      seekOk, seekDetail);

                // 重复 Load/Dispose：解码器/文件句柄必须能释放（20 次后句柄数不显著增长）
                int handlesBefore = Process.GetCurrentProcess().HandleCount;
                for (int i = 0; i < 20; i++)
                {
                    BeatmapAudio loopAudio = new BeatmapAudio();
                    loopAudio.Load(mp3);
                    loopAudio.Dispose();
                }
                int handlesAfter = Process.GetCurrentProcess().HandleCount;
                Check("audio: repeated load/dispose releases decoders (handle count stable)",
                      handlesAfter - handlesBefore < 100,
                      "before=" + handlesBefore + " after=" + handlesAfter);
            }
            else Console.WriteLine("SKIP  audio: osu文件示例 mp3 not found");

            // ---- 真实 ogg 解码（NVorbis v0.8.4，Ms-PL；找不到 SKIP）----
            string ogg = AudioSamplePath("1615491 Camellia - Glitch Nerds (Evening's Extended Mix)", "audio.ogg");
            string oggOsu = null;
            if (ogg != null)
            {
                string oggDir = Path.GetDirectoryName(ogg);
                string[] oggOsuFiles = Directory.GetFiles(oggDir, "*.osu");
                if (oggOsuFiles.Length > 0) oggOsu = oggOsuFiles[0];

                OggPcmSource osrc = new OggPcmSource(ogg);
                Check("audio: ogg decoder reports rate/channels (NVorbis)",
                      osrc.SampleRate >= 22050 && osrc.SampleRate <= 48000 &&
                      osrc.Channels >= 1 && osrc.Channels <= 2,
                      "rate=" + osrc.SampleRate + " ch=" + osrc.Channels);
                osrc.SeekToFrame(60L * osrc.SampleRate);
                float[] opcm = new float[osrc.SampleRate * osrc.Channels];
                int ogot = 0;
                while (ogot < opcm.Length)
                {
                    int n = osrc.Read(opcm, ogot, opcm.Length - ogot);
                    if (n <= 0) break;
                    ogot += n;
                }
                double omax = 0;
                for (int i = 0; i < ogot; i++)
                {
                    double a = Math.Abs(opcm[i]);
                    if (a > omax) omax = a;
                }
                Check("audio: ogg decodes real non-silent samples",
                      ogot > osrc.SampleRate && omax > 0.05 && osrc.TotalFrames > osrc.SampleRate * 10,
                      "got=" + ogot + " max=" + Math.Round(omax, 3) + " frames=" + osrc.TotalFrames);
                osrc.Dispose();

                BeatmapAudio oengine = new BeatmapAudio();
                bool oloaded = oengine.Load(ogg);
                Check("audio: BeatmapAudio loads the ogg (rate/duration known)",
                      oloaded && oengine.HasAudio && oengine.SampleRate > 0 &&
                      oengine.DurationMs > 10000,
                      oengine.LastError + " dur=" + Math.Round(oengine.DurationMs));
                oengine.Dispose();

                if (oggOsu != null)
                {
                    BeatmapPreview pvOgg = new BeatmapPreview();
                    pvOgg.Size = new Size(820, 620);
                    bool okOgg = pvOgg.LoadBeatmap(oggOsu);
                    Check("audio: ogg chart load resolves AudioPath (decode lazy)",
                          okOgg && pvOgg.HasAudio &&
                          pvOgg.AudioPath.EndsWith("audio.ogg", StringComparison.OrdinalIgnoreCase),
                          "audio='" + pvOgg.AudioPath + "'");
                    pvOgg.Dispose();
                }
            }
            else Console.WriteLine("SKIP  audio: osu文件示例 ogg not found");

            // ---- 控件接线：读 .osu 的 AudioFilename 并解析出 AudioPath ----
            string osuPath = AudioSamplePath("Kors K - Dot", "kors k - Dot (datoujia) [!].osu");
            if (osuPath != null)
            {
                BeatmapPreview pvAudio = new BeatmapPreview();
                pvAudio.Size = new Size(820, 620);
                bool ok = pvAudio.LoadBeatmap(osuPath);
                Check("audio: chart load resolves the audio path (decode is lazy)",
                      ok && pvAudio.HasAudio &&
                      pvAudio.AudioPath.IndexOf("audio.mp3", StringComparison.OrdinalIgnoreCase) >= 0,
                      "audio='" + pvAudio.AudioPath + "'");
                pvAudio.Dispose();
            }
            else Console.WriteLine("SKIP  audio: osu文件示例 chart not found");

            // ---- 无音频谱面：HasAudio=false（播放走内部时钟兜底）+ 可见降级提示 ----
            BeatmapPreview pvNo = new BeatmapPreview();
            pvNo.LoadBeatmapText(
                "osu file format v14\r\n[General]\r\nMode: 3\r\n[Difficulty]\r\nCircleSize:4\r\n" +
                "[TimingPoints]\r\n1000,500,4,0,0,100,1,0\r\n[HitObjects]\r\n" +
                "64,192,1000,1,0,0:0:0:0:\r\n192,192,2000,1,0,0:0:0:0:\r\n");
            Check("audio: chart without audio falls back silently (no AudioPath)",
                  pvNo.HasBeatmap && !pvNo.HasAudio &&
                  pvNo.AudioStatusText.IndexOf("无音频", StringComparison.Ordinal) >= 0,
                  "path='" + pvNo.AudioPath + "' status='" + pvNo.AudioStatusText + "'");
            pvNo.Dispose();

            // ---- AudioFilename 指向不存在的文件：给明确降级提示（T20 #4）----
            BeatmapPreview pvMissing = new BeatmapPreview();
            pvMissing.LoadBeatmapText(
                "osu file format v14\r\n[General]\r\nMode: 3\r\nAudioFilename: missing_audio.mp3\r\n" +
                "[Difficulty]\r\nCircleSize:4\r\n[TimingPoints]\r\n1000,500,4,0,0,100,1,0\r\n" +
                "[HitObjects]\r\n64,192,1000,1,0,0:0:0:0:\r\n192,192,2000,1,0,0:0:0:0:\r\n");
            Check("audio: missing audio file is surfaced in AudioStatusText",
                  pvMissing.HasBeatmap && !pvMissing.HasAudio &&
                  pvMissing.AudioStatusText.IndexOf("音频缺失", StringComparison.Ordinal) >= 0,
                  "status='" + pvMissing.AudioStatusText + "'");
            pvMissing.Dispose();

            // ---- 切谱：旧音频引擎必须被释放（懒加载标记重置）----
            if (osuPath != null && mp3 != null)
            {
                BeatmapPreview pvSwitch = new BeatmapPreview();
                pvSwitch.Size = new Size(820, 620);
                pvSwitch.LoadBeatmap(osuPath);
                BeatmapAudio inject = new BeatmapAudio();
                inject.Load(mp3);
                pvSwitch.AudioForTest = inject;
                bool loadedBefore = pvSwitch.AudioEngineLoaded;
                pvSwitch.LoadBeatmapText(
                    "osu file format v14\r\n[General]\r\nMode: 3\r\n[Difficulty]\r\nCircleSize:4\r\n" +
                    "[TimingPoints]\r\n1000,500,4,0,0,100,1,0\r\n[HitObjects]\r\n" +
                    "64,192,1000,1,0,0:0:0:0:\r\n192,192,2000,1,0,0:0:0:0:\r\n");
                Check("audio: switching chart releases the previous audio engine",
                      loadedBefore && !pvSwitch.AudioEngineLoaded &&
                      pvSwitch.AudioStatusText.IndexOf("无音频", StringComparison.Ordinal) >= 0,
                      "before=" + loadedBefore + " after=" + pvSwitch.AudioEngineLoaded);
                pvSwitch.Dispose();
            }

            // ---- 真机播放（静音）仅在 SP_AUDIO_TEST=1 时跑：验证 waveOut 音频时钟 ----
            // 说明：waveOut 打开/预热有几百 ms 不确定延迟，且 0.2x 时媒体时钟只有墙钟的 1/5，
            // 所以这里“多等 + 重试窗口”而不是卡死一个点；范围放宽避免 T19 复验随机红。
            if (Environment.GetEnvironmentVariable("SP_AUDIO_TEST") == "1" &&
                mp3 != null && WaveOutSink.DeviceAvailable)
            {
                BeatmapAudio live = new BeatmapAudio();
                live.Muted = true;
                live.Load(mp3);

                bool p1 = live.Play(0, 1.0, true);
                double pos1x = 0;
                string log1 = "";
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    System.Threading.Thread.Sleep(attempt == 0 ? 1500 : 700);
                    pos1x = live.PositionMs;
                    log1 += Math.Round(pos1x) + " ";
                    if (pos1x > 800 && pos1x < 2600) break;
                }
                live.Stop();

                bool p2 = live.Play(0, 0.2, true);
                double pos02 = 0;
                string log2 = "";
                for (int attempt = 0; attempt < 4; attempt++)
                {
                    System.Threading.Thread.Sleep(attempt == 0 ? 2500 : 900);
                    pos02 = live.PositionMs;
                    log2 += Math.Round(pos02) + " ";
                    if (pos02 > 150 && pos02 < 1000) break;
                }
                live.Stop();
                live.Dispose();
                Console.WriteLine("  [audio-clock] 1x pos sequence: " + log1 + " | 0.2x pos sequence: " + log2);

                Check("audio: real waveOut clock @1.0x advances like wall clock (no 2x stereo error)",
                      p1 && pos1x > 800 && pos1x < 2600, "pos=" + Math.Round(pos1x) + " seq=" + log1);
                Check("audio: real waveOut clock @0.2x advances at ~1/5 speed",
                      p2 && pos02 > 150 && pos02 < 1000, "pos=" + Math.Round(pos02) + " seq=" + log2);

                // OGG（NVorbis）也走一遍真实 waveOut 时钟
                if (ogg != null)
                {
                    BeatmapAudio oggLive = new BeatmapAudio();
                    oggLive.Muted = true;
                    if (oggLive.Load(ogg))
                    {
                        bool po = oggLive.Play(0, 1.0, true);
                        double opos = 0;
                        for (int attempt = 0; attempt < 3; attempt++)
                        {
                            System.Threading.Thread.Sleep(attempt == 0 ? 1500 : 700);
                            opos = oggLive.PositionMs;
                            if (opos > 800 && opos < 2600) break;
                        }
                        oggLive.Stop();
                        oggLive.Dispose();
                        Check("audio: real ogg playback clock @1.0x advances like wall clock (NVorbis)",
                              po && opos > 800 && opos < 2600, "pos=" + Math.Round(opos));
                    }
                    else
                    {
                        string oerr = oggLive.LastError;
                        oggLive.Dispose();
                        Check("audio: real ogg playback clock @1.0x advances like wall clock (NVorbis)",
                              false, oerr);
                    }
                }

                // T21：播放中滚轮 seek → 音频从新位置继续（控件级，静音真机）
                if (osuPath != null && mp3 != null)
                {
                    BeatmapPreview pvSync = new BeatmapPreview();
                    pvSync.Size = new Size(820, 620);
                    if (pvSync.LoadBeatmap(osuPath))
                    {
                        BeatmapAudio inj = new BeatmapAudio();
                        inj.Muted = true;
                        inj.Load(mp3);
                        pvSync.AudioForTest = inj;
                        pvSync.Play();
                        for (int i = 0; i < 25; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
                        int before = pvSync.TimeAtJudgeLine;
                        pvSync.WheelScroll(-120, false);
                        int snapped = pvSync.TimeAtJudgeLine;
                        for (int i = 0; i < 20; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
                        double audioPos = inj.PositionMs;
                        bool playing = pvSync.IsPlaying;
                        bool clockRunning = pvSync.ClockRunning;
                        int judgeAfter = pvSync.TimeAtJudgeLine;
                        pvSync.Pause();
                        pvSync.Dispose();
                        inj.Dispose();
                        Check("audio: wheel seek while playing moves the audio clock to the snapped time (T21)",
                              playing && clockRunning && snapped != before &&
                              audioPos >= snapped - 100 && audioPos <= snapped + 1500 &&
                              judgeAfter >= snapped - 50,
                              "before=" + before + " snapped=" + snapped + " audio=" + Math.Round(audioPos) +
                              " judgeAfter=" + judgeAfter + " playing=" + playing + " clock=" + clockRunning);
                    }
                    else pvSync.Dispose();
                }

                // T25：暂停→恢复延迟（保留设备/缓冲）与播放中真机热切倍速
                if (mp3 != null)
                {
                    BeatmapAudio t25 = new BeatmapAudio();
                    t25.Muted = true;
                    t25.Load(mp3);
                    t25.Play(0, 1.0, true);
                    System.Threading.Thread.Sleep(400);
                    t25.Pause();
                    double pausedPos = t25.PositionMs;
                    System.Threading.Thread.Sleep(150);
                    double stillPos = t25.PositionMs;
                    Stopwatch resumeWatch = Stopwatch.StartNew();
                    t25.Resume();
                    bool resumed = false;
                    while (resumeWatch.ElapsedMilliseconds < 300)
                    {
                        if (t25.PositionMs > pausedPos + 5) { resumed = true; break; }
                        System.Threading.Thread.Sleep(1);
                    }
                    double resumeLatency = resumeWatch.Elapsed.TotalMilliseconds;
                    Check("audio: pause->resume keeps the device and starts advancing fast (T25)",
                          resumed && Math.Abs(stillPos - pausedPos) <= 1 && resumeLatency < 120,
                          "paused=" + Math.Round(pausedPos) + " still=" + Math.Round(stillPos) +
                          " latency=" + Math.Round(resumeLatency, 1) + "ms");

                    // 控件级 Pause→Play：走同一“保留设备/缓冲”的恢复路径
                    if (osuPath != null)
                    {
                        BeatmapPreview pvPause = new BeatmapPreview();
                        pvPause.Size = new Size(820, 620);
                        pvPause.LoadBeatmap(osuPath);
                        BeatmapAudio injPause = new BeatmapAudio();
                        injPause.Muted = true;
                        injPause.Load(mp3);
                        pvPause.AudioForTest = injPause;
                        pvPause.Play();
                        for (int i = 0; i < 25; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
                        pvPause.Pause();
                        System.Threading.Thread.Sleep(120);
                        double ctlBase = injPause.PositionMs;
                        Stopwatch ctlWatch = Stopwatch.StartNew();
                        pvPause.Play();
                        bool ctlResumed = false;
                        while (ctlWatch.ElapsedMilliseconds < 300)
                        {
                            if (injPause.PositionMs > ctlBase + 5) { ctlResumed = true; break; }
                            Application.DoEvents();
                            System.Threading.Thread.Sleep(1);
                        }
                        double ctlLatency = ctlWatch.Elapsed.TotalMilliseconds;
                        bool stillPlayingCtl = pvPause.IsPlaying;
                        pvPause.Pause();
                        pvPause.AudioForTest = null;
                        injPause.Dispose();
                        pvPause.Dispose();
                        Check("audio: control pause->play resumes from the kept stream quickly (T25)",
                              ctlResumed && stillPlayingCtl && ctlLatency < 150,
                              "resumed=" + ctlResumed + " latency=" + Math.Round(ctlLatency, 1) +
                              "ms playing=" + stillPlayingCtl);
                    }

                    // P3-a：暂停保留流状态下 ScrollToTime 后 Play 必须重建到新位置，而不是恢复旧暂停流
                    if (osuPath != null)
                    {
                        BeatmapPreview pvSeek = new BeatmapPreview();
                        pvSeek.Size = new Size(820, 620);
                        pvSeek.LoadBeatmap(osuPath);
                        BeatmapAudio injSeek = new BeatmapAudio();
                        injSeek.Muted = true;
                        injSeek.Load(mp3);
                        pvSeek.AudioForTest = injSeek;
                        pvSeek.Play();
                        for (int i = 0; i < 20; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
                        pvSeek.Pause();                                  // 保留暂停流
                        int seekTarget = Math.Min(pvSeek.LastTimeMs - 500, pvSeek.TimeAtJudgeLine + 2500);
                        pvSeek.ScrollToTime(seekTarget);                 // P3-a 路径：应丢弃暂停流
                        int judgeTarget = pvSeek.TimeAtJudgeLine;
                        pvSeek.Play();
                        for (int i = 0; i < 15; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
                        double seekPos = injSeek.PositionMs;
                        bool seekPlaying = pvSeek.IsPlaying;
                        pvSeek.Pause();
                        pvSeek.AudioForTest = null;
                        injSeek.Dispose();
                        pvSeek.Dispose();
                        Check("audio: scroll while paused does not resume the old kept stream (P3-a/T25)",
                              seekPlaying && seekPos > judgeTarget - 500 && seekPos < judgeTarget + 2000,
                              "target=" + judgeTarget + " audioPos=" + Math.Round(seekPos) +
                              " playing=" + seekPlaying);
                    }

                    // 播放中真机热切倍速：1.0x → 0.5x，媒体时钟应按 0.5 倍推进（无卡死/无异常）
                    t25.Stop();
                    t25.Play(0, 1.0, true);
                    System.Threading.Thread.Sleep(400);
                    double sp0 = t25.PositionMs;
                    bool speedOk = t25.ChangeSpeed(0.5, true);
                    System.Threading.Thread.Sleep(700);
                    double sp1 = t25.PositionMs;
                    bool speedOk2 = t25.ChangeSpeed(1.0, true);
                    System.Threading.Thread.Sleep(300);
                    bool stillPlaying = t25.IsPlaying;
                    string serr = t25.LastError;
                    t25.Stop();
                    t25.Dispose();
                    double adv = sp1 - sp0;
                    Check("audio: live speed change while playing keeps the clock continuous (T25)",
                          speedOk && speedOk2 && stillPlaying && serr.Length == 0 &&
                          adv > 220 && adv < 520,
                          "ok=" + speedOk + "/" + speedOk2 + " adv(700ms)=" + Math.Round(adv) +
                          " playing=" + stillPlaying + " err=" + serr);
                }

                // T29b：用户新复现路径“暂停中滚轮/seek 后再播放”不得重开设备（决定性句柄证据）
                if (mp3 != null && osuPath != null)
                {
                    BeatmapPreview pvSeekPlay = new BeatmapPreview();
                    pvSeekPlay.Size = new Size(820, 620);
                    pvSeekPlay.LoadBeatmap(osuPath);
                    BeatmapAudio injSeek = new BeatmapAudio();
                    injSeek.Muted = true;
                    injSeek.Load(mp3);
                    pvSeekPlay.AudioForTest = injSeek;
                    pvSeekPlay.Play();
                    for (int i = 0; i < 10; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
                    int open0 = injSeek.DeviceOpenCount;
                    IntPtr h0 = injSeek.OutputHandle;
                    int pausedJudge = pvSeekPlay.TimeAtJudgeLine;
                    pvSeekPlay.Pause();          // 静音保活流继续跑
                    for (int i = 0; i < 5; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
                    int openPaused = injSeek.DeviceOpenCount;
                    IntPtr hPaused = injSeek.OutputHandle;
                    int seekTarget = Math.Min(pvSeekPlay.LastTimeMs - 1000, pausedJudge + 3000);
                    pvSeekPlay.ScrollToTime(seekTarget);   // 暂停中滚轮/时间轴 seek
                    int openSeek = injSeek.DeviceOpenCount;
                    IntPtr hSeek = injSeek.OutputHandle;
                    pvSeekPlay.Play();                     // 恢复
                    for (int i = 0; i < 10; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
                    int openResume = injSeek.DeviceOpenCount;
                    IntPtr hResume = injSeek.OutputHandle;
                    double resumePos = injSeek.PositionMs;
                    bool resumePlaying = pvSeekPlay.IsPlaying;
                    pvSeekPlay.Pause();
                    pvSeekPlay.AudioForTest = null;
                    injSeek.Dispose();
                    pvSeekPlay.Dispose();
                    Check("audio: pause->seek->play keeps the same waveOut device (T29b)",
                          open0 > 0 && openPaused == open0 && openSeek == open0 && openResume == open0 &&
                          h0 != IntPtr.Zero && hPaused == h0 && hSeek == h0 && hResume == h0 &&
                          resumePlaying && Math.Abs(resumePos - seekTarget) < 1500,
                          "opens=" + open0 + "/" + openPaused + "/" + openSeek + "/" + openResume +
                          " handle=" + h0 + "->" + hResume + " pos=" + Math.Round(resumePos) +
                          " target=" + seekTarget + " playing=" + resumePlaying);
                }

                // T29b：播放中滚轮 seek 也不得重开设备（当前活跃设备上换 renderer）
                if (mp3 != null && osuPath != null)
                {
                    BeatmapPreview pvWheel = new BeatmapPreview();
                    pvWheel.Size = new Size(820, 620);
                    pvWheel.LoadBeatmap(osuPath);
                    BeatmapAudio injWheel = new BeatmapAudio();
                    injWheel.Muted = true;
                    injWheel.Load(mp3);
                    pvWheel.AudioForTest = injWheel;
                    pvWheel.Play();
                    for (int i = 0; i < 10; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
                    int wOpen0 = injWheel.DeviceOpenCount;
                    IntPtr wH0 = injWheel.OutputHandle;
                    pvWheel.WheelScroll(-120, false);
                    for (int i = 0; i < 10; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
                    int wOpen1 = injWheel.DeviceOpenCount;
                    IntPtr wH1 = injWheel.OutputHandle;
                    bool wPlaying = pvWheel.IsPlaying;
                    pvWheel.Pause();
                    pvWheel.AudioForTest = null;
                    injWheel.Dispose();
                    pvWheel.Dispose();
                    Check("audio: wheel seek while playing keeps the same waveOut device (T29b)",
                          wOpen0 > 0 && wOpen1 == wOpen0 && wH0 != IntPtr.Zero && wH1 == wH0 && wPlaying,
                          "opens=" + wOpen0 + "/" + wOpen1 + " handle=" + wH0 + "->" + wH1 +
                          " playing=" + wPlaying);
                }

                // T48：长谱（Taishi 20min）播放中连续快速滚轮 → 不静音/不卡顿/不跳尾（设备门控）
                if (WaveOutSink.DeviceAvailable)
                {
                    string longChart = AudioSamplePath("Taishi - A Man Who Existed in Parallel",
                        "Taishi - A Man Who Existed In Parallel (datoujia) [Sword].osu");
                    if (longChart != null)
                    {
                        BeatmapPreview pvT48 = new BeatmapPreview();
                        pvT48.Size = new Size(820, 620);
                        bool t48Loaded = pvT48.LoadBeatmap(longChart);
                        pvT48.VolumePercent = 0;   // 静音（设备门控测试不发声）
                        pvT48.RecalcLayout();
                        pvT48.ScrollToTime(pvT48.FirstTimeMs + 60000);
                        pvT48.Play();
                        for (int i = 0; i < 15; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(15); }
                        BeatmapAudio t48Eng = pvT48.AudioForTest;
                        bool t48Ok = t48Eng != null && pvT48.IsPlaying && t48Eng.DeviceOpenCount > 0;
                        int t48Opens = t48Eng == null ? 0 : t48Eng.DeviceOpenCount;
                        for (int burst = 0; burst < 5 && t48Ok; burst++)
                        {
                            for (int i = 0; i < 40; i++)
                                pvT48.WheelScroll((i % 2 == 0) ? -120 : 120, (i % 8) == 0);
                            for (int k = 0; k < 2; k++) { Application.DoEvents(); System.Threading.Thread.Sleep(10); }
                            t48Eng = pvT48.AudioForTest;
                            if (!pvT48.IsPlaying || t48Eng == null || t48Eng.IsDrained ||
                                t48Eng.DeviceOpenCount != t48Opens ||
                                pvT48.TimeAtJudgeLine >= pvT48.TimelineEndMs - 1)
                            {
                                t48Ok = false;
                                Console.WriteLine("[T48] burst=" + burst + " playing=" + pvT48.IsPlaying +
                                                  " judge=" + pvT48.TimeAtJudgeLine +
                                                  " end=" + pvT48.TimelineEndMs +
                                                  " drained=" + (t48Eng != null && t48Eng.IsDrained) +
                                                  " opens=" + (t48Eng == null ? -1 : t48Eng.DeviceOpenCount) +
                                                  " err='" + pvT48.LastError + "'");
                            }
                        }
                        double t48PosA = t48Eng == null ? 0 : t48Eng.PositionMs;
                        for (int i = 0; i < 6; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
                        double t48PosB = t48Eng == null ? 0 : t48Eng.PositionMs;
                        bool t48Advances = t48PosB > t48PosA + 20;
                        int t48Judge = pvT48.TimeAtJudgeLine;
                        bool t48NoJump = t48Judge < pvT48.TimelineEndMs - 1000;
                        pvT48.Pause();
                        pvT48.Dispose();
                        Check("audio: long-chart rapid wheel seek stays audible/in sync without jumping to end (T48)",
                              t48Loaded && t48Ok && t48Advances && t48NoJump,
                              "loaded=" + t48Loaded + " ok=" + t48Ok + " adv=" + t48Advances +
                              " posA=" + Math.Round(t48PosA) + " posB=" + Math.Round(t48PosB) +
                              " judge=" + t48Judge + " end=" + pvT48.TimelineEndMs);
                    }
                }

                // G/T55：MP3 播放中向后滚轮 seek 不得杀死解码/泵线程
                // （NLayer 向后 seek 读缓冲损坏回归：上游 issue #7/#38；回退版必现“永久静音”）
                if (WaveOutSink.DeviceAvailable)
                {
                    string mp3ChartG = AudioSamplePath("Taishi - A Man Who Existed in Parallel",
                        "Taishi - A Man Who Existed In Parallel (datoujia) [Sword].osu");
                    if (mp3ChartG != null)
                    {
                        BeatmapPreview pvG = new BeatmapPreview();
                        pvG.Size = new Size(820, 620);
                        bool gLoaded = pvG.LoadBeatmap(mp3ChartG);
                        pvG.VolumePercent = 0;      // 静音：设备门控测试不发声
                        pvG.RecalcLayout();
                        pvG.ScrollToTime(pvG.FirstTimeMs + 60000);
                        pvG.Play();
                        for (int i = 0; i < 20; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(15); }
                        BeatmapAudio gEng = pvG.AudioForTest;
                        bool gOk = gLoaded && gEng != null && pvG.IsPlaying;
                        int gFaultBase = gEng == null ? -1 : gEng.OutputFaultCount;   // 静态累计，测“0 增量”
                        int gRecBase = gEng == null ? -1 : gEng.DecodeRecoveryTotal;  // MP3 解码恢复次数，应为 0 增量
                        // 用户节奏：向后滚轮 3 次 × 每次 7 格；每格之间留 >30ms，让 T48 pending seek 真正逐次应用
                        for (int g = 0; g < 3 && gOk; g++)
                        {
                            for (int n = 0; n < 7; n++)
                            {
                                pvG.WheelScroll(120, false);   // Delta>0 = 更早（向后）
                                for (int k = 0; k < 4; k++) { Application.DoEvents(); System.Threading.Thread.Sleep(10); }
                            }
                            for (int k = 0; k < 4; k++) { Application.DoEvents(); System.Threading.Thread.Sleep(15); }
                        }
                        // 先等最后一次 pending seek 应用完毕（此后不再换基准），再测音频时钟是否继续推进
                        for (int i = 0; i < 10; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
                        double gPosA = gEng == null ? 0 : gEng.PositionMs;
                        for (int i = 0; i < 12; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
                        double gPosB = gEng == null ? 0 : gEng.PositionMs;
                        bool gFaulted = gEng != null && gEng.OutputFaulted;
                        bool gFaultDelta = gEng != null && gEng.OutputFaultCount != gFaultBase;
                        bool gRecDelta = gEng != null && gEng.DecodeRecoveryTotal != gRecBase;
                        string gErr = gEng == null ? "<null>" : gEng.OutputError;
                        bool gAdv = gPosB > gPosA + 80;     // 音频时钟仍在推进（泵线程活着）
                        bool gPlaying = pvG.IsPlaying && (gEng == null || !gEng.IsDrained);
                        int gJudge = pvG.TimeAtJudgeLine;
                        int gEnd = pvG.TimelineEndMs;
                        bool gNoEnd = gJudge < gEnd - 1000;
                        pvG.Pause();
                        pvG.Dispose();
                        Check("audio: backward wheel seek keeps mp3 decoder/pump alive (G/T55)",
                              gLoaded && gOk && !gFaulted && !gFaultDelta && !gRecDelta && gErr.Length == 0 && gAdv && gPlaying && gNoEnd,
                              "loaded=" + gLoaded + " ok=" + gOk + " faulted=" + gFaulted +
                              " faults=" + gFaultBase + "->" + (gEng == null ? -1 : gEng.OutputFaultCount) +
                              " recov=" + gRecBase + "->" + (gEng == null ? -1 : gEng.DecodeRecoveryTotal) +
                              " err='" + gErr + "' adv=" + gAdv + " posA=" + Math.Round(gPosA) +
                              " posB=" + Math.Round(gPosB) + " playing=" + gPlaying +
                              " judge=" + gJudge + " end=" + gEnd);
                    }
                }

                // T29：真实可闻首帧延迟回归（WASAPI loopback + 440Hz 测试音，30% 音量短音）
                // 独立 opt-in：只有 SP_AUDIO_LOOPBACK_TEST=1 时才实际发声，routine 设备门控保持静音。
                if (Environment.GetEnvironmentVariable("SP_AUDIO_LOOPBACK_TEST") == "1" &&
                    WaveOutSink.DeviceAvailable && WasapiLoopback.IsAvailable)
                {
                    double onset = -1;
                    for (int attempt = 0; attempt < 3; attempt++)
                    {
                        BeatmapAudio tone = new BeatmapAudio();
                        tone.LoadSourceForTest(new TestToneSource(48000, 2), 600000);
                        tone.VolumePercent = 30;
                        tone.Play(0, 1.0, true);
                        System.Threading.Thread.Sleep(400);
                        tone.Pause();
                        System.Threading.Thread.Sleep(500);
                        onset = WasapiLoopback.MeasureFirstSound(delegate { tone.Resume(); }, 3000);
                        tone.Stop();
                        tone.Dispose();
                        if (onset >= 0 && onset < 500) break;
                    }
                    WasapiLoopback.Stop();
                    Check("audio: pause->resume real audible onset < 500ms (WASAPI loopback, T29; up to 3 audible attempts)",
                          onset >= 0 && onset < 500, "onset=" + Math.Round(onset, 1) + "ms");
                }
            }

        }

        /// <summary>T67：统计两张同尺寸位图“结构性”不同像素数（单通道差 >tol 才算；抗锯齿微差允许；
        /// ignore 区域（如 ClearType 时间文本）不参与比较）。</summary>
        static int CountPixelDiff(Bitmap a, Bitmap b, int tol, Rectangle ignore)
        {
            int w = Math.Min(a.Width, b.Width);
            int h = Math.Min(a.Height, b.Height);
            int diff = 0;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    if (ignore.Contains(x, y)) continue;
                    Color pa = a.GetPixel(x, y), pb = b.GetPixel(x, y);
                    if (Math.Abs(pa.R - pb.R) > tol || Math.Abs(pa.G - pb.G) > tol ||
                        Math.Abs(pa.B - pb.B) > tol) diff++;
                }
            return diff;
        }

        /// <summary>T67：像素差异诊断（位置/首几个点颜色，容差 tol；ignore 区域跳过）。</summary>
        static string PixelDiffDetail(Bitmap a, Bitmap b, int tol, Rectangle ignore)
        {
            int w = Math.Min(a.Width, b.Width);
            int h = Math.Min(a.Height, b.Height);
            int diff = 0, minX = w, minY = h, maxX = -1, maxY = -1;
            string first = "";
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    if (ignore.Contains(x, y)) continue;
                    Color pa = a.GetPixel(x, y), pb = b.GetPixel(x, y);
                    if (Math.Abs(pa.R - pb.R) <= tol && Math.Abs(pa.G - pb.G) <= tol &&
                        Math.Abs(pa.B - pb.B) <= tol) continue;
                    diff++;
                    if (x < minX) minX = x; if (x > maxX) maxX = x;
                    if (y < minY) minY = y; if (y > maxY) maxY = y;
                    if (first.Length < 120) first += "[" + x + "," + y + " " + pa + " vs " + pb + "]";
                }
            return "diff=" + diff + " bbox=" + minX + "," + minY + ".." + maxX + "," + maxY + " " + first;
        }

        /// <summary>T63：统计区域内与目标颜色接近的像素数（像素断言用）。</summary>
        static int CountNearColor(Bitmap bmp, Color want, int tol, Rectangle area)
        {
            Rectangle r = Rectangle.Intersect(new Rectangle(0, 0, bmp.Width, bmp.Height), area);
            int count = 0;
            for (int y = r.Top; y < r.Bottom; y++)
            {
                for (int x = r.Left; x < r.Right; x++)
                {
                    Color p = bmp.GetPixel(x, y);
                    if (Math.Abs(p.R - want.R) <= tol && Math.Abs(p.G - want.G) <= tol &&
                        Math.Abs(p.B - want.B) <= tol)
                        count++;
                }
            }
            return count;
        }

        /// <summary>验证夹具 audio\&lt;dir&gt;\&lt;file&gt; 的绝对路径；找不到返回 null。</summary>
        static string AudioSamplePath(string dir, string file)
        {
            string path = Path.GetFullPath(Path.Combine(FixtureRoot, "audio", dir, file));
            return File.Exists(path) ? path : null;
        }

        /// <summary>用“中段过零率”估算单声道频率（验证音高是否保持，不要求高精度）。</summary>
        static double EstimateFrequency(float[] interleaved, int rate, int channels)
        {
            int frames = interleaved.Length / channels;
            int a = frames / 4;
            int n = frames / 2;
            int crossings = 0;
            int prev = 0;
            for (int i = a; i < a + n && i < frames; i++)
            {
                int sign = interleaved[i * channels] >= 0 ? 1 : -1;
                if (prev != 0 && sign != prev) crossings++;
                prev = sign;
            }
            if (n < 2) return 0;
            return crossings * rate / (2.0 * n);
        }

        /// <summary>测试用合成正弦 PCM 源（立体声，指定时长/频率）。</summary>
        sealed class SineSource : IPcmSource
        {
            readonly int _rate, _channels;
            readonly long _totalFrames;
            readonly double _freq;
            long _frame;

            public SineSource(int rate, int channels, double seconds, double freq)
            {
                _rate = rate;
                _channels = channels;
                _freq = freq;
                _totalFrames = (long)(seconds * rate);
            }

            public int SampleRate { get { return _rate; } }
            public int Channels { get { return _channels; } }
            public long TotalFrames { get { return _totalFrames; } }

            public int Read(float[] buffer, int offset, int count)
            {
                int frames = count / _channels;
                long left = _totalFrames - _frame;
                if (left <= 0) return 0;
                if (frames > left) frames = (int)left;
                for (int i = 0; i < frames; i++)
                {
                    float v = (float)(0.5 * Math.Sin(2.0 * Math.PI * _freq * (_frame + i) / _rate));
                    for (int ch = 0; ch < _channels; ch++)
                        buffer[offset + i * _channels + ch] = v;
                }
                _frame += frames;
                return frames * _channels;
            }

            public void SeekToFrame(long frame) { _frame = frame < 0 ? 0 : frame; }
            public void Dispose() { }
        }

        /// <summary>测试用：无限 440Hz 正弦源（立体声，幅度 0.5），用于 WASAPI loopback 真实出声测量。</summary>
        sealed class TestToneSource : IPcmSource
        {
            readonly int _rate, _channels;
            long _frame;
            public TestToneSource(int rate, int channels) { _rate = rate; _channels = channels; }
            public int SampleRate { get { return _rate; } }
            public int Channels { get { return _channels; } }
            public long TotalFrames { get { return -1; } }
            public int Read(float[] buffer, int offset, int count)
            {
                int frames = count / _channels;
                for (int i = 0; i < frames; i++)
                {
                    float v = (float)(0.5 * Math.Sin(2.0 * Math.PI * 440.0 * (_frame + i) / _rate));
                    for (int c = 0; c < _channels; c++) buffer[offset + i * _channels + c] = v;
                }
                _frame += frames;
                return frames * _channels;
            }
            public void SeekToFrame(long frame) { _frame = frame < 0 ? 0 : frame; }
            public void Dispose() { }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetGuiResources")]
        static extern uint StaticSurfaceGdiCount(IntPtr process, uint flags);

        static void CheckStaticSurfaceCopy()
        {
            const string chart = "osu file format v14\r\n[General]\r\nMode:3\r\n[TimingPoints]\r\n0,500,4,0,0,100,1,0\r\n[HitObjects]\r\n64,192,1000,1,0,0:0:0:0:\r\n";
            BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            Type type = typeof(BeatmapPreview);
            MethodInfo release = type.GetMethod("ReleaseStaticSurface", flags);
            MethodInfo build = type.GetMethod("BuildStaticSurface", flags);
            MethodInfo copy = type.GetMethod("TryCopyStaticSurface", flags);
            FieldInfo dc = type.GetField("_staticSurfaceDc", flags);
            FieldInfo bitmap = type.GetField("_staticSurfaceBitmap", flags);
            FieldInfo previous = type.GetField("_staticSurfacePrevious", flags);
            using (BeatmapPreview control = new BeatmapPreview())
            {
                control.Size = new Size(820, 620);
                control.LoadBeatmapText(chart);
                control.ScrollToTime(750);
                using (Bitmap native = new Bitmap(820, 620))
                using (Bitmap managed = new Bitmap(820, 620))
                {
                    control.DrawToBitmap(native, control.ClientRectangle);
                    bool created = (IntPtr)dc.GetValue(control) != IntPtr.Zero &&
                        (IntPtr)bitmap.GetValue(control) != IntPtr.Zero;
                    release.Invoke(control, null);
                    bool cleared = (IntPtr)dc.GetValue(control) == IntPtr.Zero &&
                        (IntPtr)bitmap.GetValue(control) == IntPtr.Zero &&
                        (IntPtr)previous.GetValue(control) == IntPtr.Zero;
                    control.DrawToBitmap(managed, control.ClientRectangle);
                    int diff = CountPixelDiff(native, managed, 0, Rectangle.Empty);
                    Check("static surface: native/managed fallback exact pixels and release", created && cleared && diff == 0,
                        "created=" + created + " cleared=" + cleared + " diff=" + diff);
                    build.Invoke(control, null);
                }
                Bitmap source = (Bitmap)type.GetField("_staticCache", flags).GetValue(control);
                using (Bitmap actual = new Bitmap(820, 620))
                using (Bitmap expectedImage = new Bitmap(820, 620))
                using (Graphics graphics = Graphics.FromImage(actual))
                using (Region clip = new Region(new Rectangle(37, 53, 111, 87)))
                {
                    clip.Union(new Rectangle(201, 173, 87, 61));
                    graphics.Clear(Color.Magenta);
                    graphics.SetClip(clip, CombineMode.Replace);
                    bool copied = (bool)copy.Invoke(control, new object[] { graphics, new Rectangle(17, 31, 400, 300) });
                    using (Graphics reference = Graphics.FromImage(expectedImage))
                    {
                        reference.Clear(Color.Magenta);
                        reference.SetClip(clip, CombineMode.Replace);
                        reference.DrawImageUnscaled(source, 0, 0);
                    }
                    int diff = 0;
                    string firstDiff = "";
                    for (int y = 0; y < actual.Height; y++)
                    for (int x = 0; x < actual.Width; x++)
                    {
                        Color expected = expectedImage.GetPixel(x, y);
                        if (actual.GetPixel(x, y).ToArgb() != expected.ToArgb())
                        {
                            if (diff < 8) firstDiff += " " + x + "," + y + ":" + actual.GetPixel(x, y) + "/" + expected;
                            diff++;
                        }
                    }
                    Check("static surface: nonzero origin and disjoint Graphics clip preserved", copied && diff == 0,
                        "copied=" + copied + " diff=" + diff + firstDiff);
                    graphics.TranslateTransform(3, 4);
                    bool transformed = (bool)copy.Invoke(control, new object[] { graphics, control.ClientRectangle });
                    Check("static surface: transformed graphics uses managed fallback", !transformed, "native=" + transformed);
                }
                control.Size = new Size(760, 580);
                using (Bitmap resized = new Bitmap(760, 580)) control.DrawToBitmap(resized, control.ClientRectangle);
                bool rebuilt = (IntPtr)dc.GetValue(control) != IntPtr.Zero;
                control.LoadBeatmapText(chart.Replace("1000,1", "1200,1"));
                bool chartCleared = (IntPtr)dc.GetValue(control) == IntPtr.Zero;
                using (Bitmap reloaded = new Bitmap(760, 580)) control.DrawToBitmap(reloaded, control.ClientRectangle);
                Check("static surface: resize rebuild and chart reload invalidation", rebuilt && chartCleared &&
                    (IntPtr)dc.GetValue(control) != IntPtr.Zero, "resize=" + rebuilt + " chartClear=" + chartCleared);
            }
            using (Process self = Process.GetCurrentProcess())
            {
                uint before = StaticSurfaceGdiCount(self.Handle, 0);
                for (int i = 0; i < 40; i++)
                using (BeatmapPreview control = new BeatmapPreview())
                {
                    control.Size = new Size(320 + i % 3, 260);
                    control.LoadBeatmapText(chart);
                    using (Bitmap image = new Bitmap(control.Width, control.Height)) control.DrawToBitmap(image, control.ClientRectangle);
                }
                uint after = StaticSurfaceGdiCount(self.Handle, 0);
                Check("static surface: 40 create/paint/dispose cycles do not leak GDI objects", after <= before + 2,
                    "before=" + before + " after=" + after);
            }
        }

        /// <summary>测试用：总长未知（TotalFrames=-1）的 PCM 源包装，验证 EOF 收尾逻辑。</summary>
        sealed class UnknownLengthSource : IPcmSource
        {
            readonly IPcmSource _inner;

            public UnknownLengthSource(IPcmSource inner) { _inner = inner; }

            public int SampleRate { get { return _inner.SampleRate; } }
            public int Channels { get { return _inner.Channels; } }
            public long TotalFrames { get { return -1; } }
            public int Read(float[] buffer, int offset, int count) { return _inner.Read(buffer, offset, count); }
            public void SeekToFrame(long frame) { _inner.SeekToFrame(frame); }
            public void Dispose() { _inner.Dispose(); }
        }
    }
}
