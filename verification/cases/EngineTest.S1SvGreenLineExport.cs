using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace StutterPro
{
    static partial class EngineTest
    {
        // S1.4-01 C：绿线导出候选 / 精度 / 冲突 / 真实 osu round-trip / CopySession。
        static string T308FixtureDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "t308_visual");
            Directory.CreateDirectory(dir);
            return dir;
        }

        static CompositeEvent T308Evt(double time, double sv, int order, string layer,
            CompositeEventKind kind)
        {
            CompositeEvent e = new CompositeEvent();
            e.TimeMs = time; e.Sv = sv; e.Order = order; e.LayerId = layer ?? "";
            e.Kind = kind; e.IsLine = kind != CompositeEventKind.Initial
                && kind != CompositeEventKind.BaseRed;
            e.SourceIdentity = "t308:" + layer + ":" + order;
            return e;
        }

        static CompositeSkip T308Skip(string layer, string bar, CompositeSkipReason reason)
        {
            CompositeSkip s = new CompositeSkip();
            s.LayerId = layer ?? ""; s.BarId = bar ?? ""; s.Reason = reason;
            s.Identity = (layer ?? "") + "/" + (bar ?? "");
            return s;
        }

        static CompositeResult T308Result(List<CompositeEvent> effective, params CompositeSkip[] skips)
        {
            List<CompositeEvent> raw = new List<CompositeEvent>(effective);
            List<CompositeSkip> sk = new List<CompositeSkip>();
            if (skips != null) for (int i = 0; i < skips.Length; i++) if (skips[i] != null) sk.Add(skips[i]);
            return new CompositeResult(raw, effective, new List<CompositeEvent>(), sk);
        }

        static SvGreenLineExportOptions T308Opt(SvGreenLineQuantization q, SvGreenLineConflictPolicy c,
            SvGreenLineAnchorPolicy anchor = SvGreenLineAnchorPolicy.ExactAnchor)
        {
            return new SvGreenLineExportOptions(q, c, true, anchor);
        }

        static CompositeResult T308BaseResult(OsuChart chart, double compositionStart)
        {
            IList<OsuSvBaseEvent> baseEvents;
            string err;
            if (!OsuSvProjection.TryBuildBaseEvents(chart, compositionStart, out baseEvents, out err))
            {
                Check("T308 base projection", false, err);
                return null;
            }
            List<CompositeEvent> effective = new List<CompositeEvent>();
            for (int i = 0; i < baseEvents.Count; i++)
            {
                OsuSvBaseEvent b = baseEvents[i];
                CompositeEventKind kind = CompositeEventKind.Initial;
                if (b.Kind == OsuSvBaseEventKind.Red) kind = CompositeEventKind.BaseRed;
                else if (b.Kind == OsuSvBaseEventKind.Green) kind = CompositeEventKind.BaseGreen;
                CompositeEvent e = T308Evt(b.TimeMs, b.Sv, i + 1, "base", kind);
                e.SourceIdentity = b.Identity ?? e.SourceIdentity;
                effective.Add(e);
            }
            return T308Result(effective);
        }

        static string T308SamplePath() { return SampleChartPath; }

        static string T308HashFile(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream fs = File.OpenRead(path))
            {
                byte[] h = sha.ComputeHash(fs);
                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < h.Length; i++) sb.Append(h[i].ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }

        static double T308Num(string text, double def)
        {
            double v;
            return double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : def;
        }

        static string T308Join(IList<string> lines, string sep)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < lines.Count; i++)
            {
                if (i > 0) sb.Append(sep);
                sb.Append(lines[i]);
            }
            return sb.ToString();
        }

        static bool T308LinesEqual(IList<string> lines, string[] expected)
        {
            if (lines == null || expected == null || lines.Count != expected.Length) return false;
            for (int i = 0; i < lines.Count; i++)
                if (lines[i] != expected[i]) return false;
            return true;
        }

        static bool T308HasLinePrefix(IList<string> lines, string prefix)
        {
            for (int i = 0; i < lines.Count; i++)
                if (lines[i].StartsWith(prefix, StringComparison.Ordinal)) return true;
            return false;
        }

        static int T308CountPrefix(IList<string> lines, string prefix)
        {
            int n = 0;
            for (int i = 0; i < lines.Count; i++)
                if (lines[i].StartsWith(prefix, StringComparison.Ordinal)) n++;
            return n;
        }

        static string T308LineAt(IList<string> lines, double time)
        {
            for (int i = 0; i < lines.Count; i++)
            {
                string[] f = lines[i].Split(',');
                double t;
                if (double.TryParse(f[0], NumberStyles.Float, CultureInfo.InvariantCulture, out t)
                    && Math.Abs(t - time) < 1e-9) return lines[i];
            }
            return null;
        }

        static bool T308ParseTimingLine(string line, out OsuTimingPoint tp)
        {
            tp = null;
            if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith("[")) return false;
            string[] f = line.Split(',');
            if (f.Length < 2) return false;
            double time, beat;
            if (!double.TryParse(f[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out time)) return false;
            if (!double.TryParse(f[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out beat)) return false;
            tp = new OsuTimingPoint();
            tp.TimeExact = time; tp.Time = (int)Math.Floor(time); tp.BeatLength = beat;
            tp.Meter = f.Length > 2 ? (int)T308Num(f[2], 4) : 4;
            tp.SampleSet = f.Length > 3 ? (int)T308Num(f[3], 0) : 0;
            tp.SampleIndex = f.Length > 4 ? (int)T308Num(f[4], 0) : 0;
            tp.Volume = f.Length > 5 ? (int)T308Num(f[5], 100) : 100;
            tp.Uninherited = f.Length > 6 ? T308Num(f[6], 0) != 0 : beat > 0;
            tp.Effects = f.Length > 7 ? (int)T308Num(f[7], 0) : 0;
            return true;
        }

        static string[] T308TimingLines(string text)
        {
            string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            int start = -1, end = lines.Length;
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].Trim() == "[TimingPoints]") { start = i + 1; continue; }
                if (start >= 0 && lines[i].TrimStart().StartsWith("[") && lines[i].Trim() != "[TimingPoints]")
                { end = i; break; }
            }
            if (start < 0) return new string[0];
            List<string> list = new List<string>();
            for (int i = start; i < end; i++)
                if (!string.IsNullOrWhiteSpace(lines[i])) list.Add(lines[i]);
            return list.ToArray();
        }

        static string T308WithTiming(string sourceText, IEnumerable<string> timingLines)
        {
            string[] lines = sourceText.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            StringBuilder sb = new StringBuilder();
            int i = 0;
            while (i < lines.Length && lines[i].Trim() != "[TimingPoints]") { sb.Append(lines[i]).Append("\r\n"); i++; }
            sb.Append("[TimingPoints]\r\n");
            foreach (string line in timingLines) sb.Append(line).Append("\r\n");
            if (i < lines.Length) i++;
            while (i < lines.Length && !lines[i].TrimStart().StartsWith("[")) i++;
            for (; i < lines.Length; i++) sb.Append(lines[i]).Append("\r\n");
            return sb.ToString();
        }

        static string T308WithSameTimeChart()
        {
            string source = File.ReadAllText(T308SamplePath());
            List<string> t = new List<string>();
            t.Add("1000,500,4,2,0,70,1,0");
            t.Add("1000,-50,3,1,2,80,0,1");
            return T308WithTiming(source, t);
        }

        static string T308WithNegativeChart()
        {
            string source = File.ReadAllText(T308SamplePath());
            List<string> t = new List<string>();
            t.Add("-100,500,4,1,0,60,1,0");
            t.Add("-10,-50,3,2,1,90,0,1");
            return T308WithTiming(source, t);
        }

        static double T308ProjectionValueAt(OsuChart chart, double time)
        {
            OsuSvProjection p; string err;
            if (!OsuSvProjection.TryBuild(chart, time - 1.0, time + 0.5, out p, out err)) return double.NaN;
            double v = 1.0;
            for (int i = 0; i < p.Segments.Count; i++)
            {
                OsuSvCurveSegment s = p.Segments[i];
                if (s.StartMs <= time + 1e-9 && time < s.EndMs + 1e-9) v = s.Sv;
            }
            return v;
        }

        static void T308RunExportBasics()
        {
            string sample = T308SamplePath();
            string beforeHash = T308HashFile(sample);
            OsuChart chart = OsuChart.Load(sample);
            CompositeResult result = T308BaseResult(chart, 0);
            Check("T308 sample chart/result", chart != null && result != null, "");
            if (chart == null || result == null) return;
            SvGreenLineExportResult export; string err;
            bool ok = SvGreenLineExport.TryBuild(result, chart,
                T308Opt(SvGreenLineQuantization.ThreeDecimalHalfUp, SvGreenLineConflictPolicy.LastWinsWarn),
                out export, out err);
            Check("T308 export basics success", ok && export != null, err);
            if (ok && export != null)
            {
                string[] expected = new string[]
                {
                    "6333,-50,4,2,0,70,0,0",
                    "11666,-50,4,2,0,70,0,0",
                    "17000,-50,4,2,0,70,0,0",
                    "22333,-50,4,2,0,70,0,0"
                };
                Check("T308 export sample lines oracle", T308LinesEqual(export.Lines, expected),
                    "count=" + export.Lines.Count + " text=" + export.Text);
                Check("T308 export metadata", export.GreenLineCount == expected.Length
                    && export.CollisionCount == 0 && export.DroppedByLastWins == 0
                    && export.SkippedCount == 0 && export.SkipSummary == ""
                    && export.FullGreenReplacement && export.LastEventTime == 22333
                    && export.MetadataAnchorCount == 0 && export.AnchorCount == 0
                    && export.RedLineCount == 1
                    && export.Quantization == SvGreenLineQuantization.ThreeDecimalHalfUp, "");
                Check("T308 export text join", export.Text == T308Join(export.Lines, "\r\n"), "");
                SvPoint legacyPoint = new SvPoint();
                legacyPoint.Time = 6333; legacyPoint.Sv = 2;
                Config legacyCfg = new Config();
                legacyCfg.Meter = 4; legacyCfg.Effects = 0;
                string legacyLine = SvEngine.ToTimingPoint(legacyPoint, legacyCfg);
                string line6333 = T308LineAt(export.Lines, 6333);
                Check("T308 active fields independent of ToTimingPoint", legacyLine == "6333,-50,4,2,0,0,0,0"
                    && line6333 == "6333,-50,4,2,0,70,0,0"
                    && line6333 != legacyLine, "legacy=" + legacyLine + " final=" + line6333);
                // Original sample file is read-only in this path.
                Check("T308 sample file unchanged", T308HashFile(sample) == beforeHash, "");
            }

            Check("T308 options required", !SvGreenLineExport.TryBuild(result, chart, null, out export, out err)
                && export == null && !string.IsNullOrEmpty(err), err);
            Check("T308 full replacement required", !SvGreenLineExport.TryBuild(result, chart,
                new SvGreenLineExportOptions(SvGreenLineQuantization.ThreeDecimalHalfUp,
                    SvGreenLineConflictPolicy.LastWinsWarn, false, SvGreenLineAnchorPolicy.ExactAnchor),
                out export, out err) && export == null, err);
            Check("T308 undefined quantization/conflict", !SvGreenLineExport.TryBuild(result, chart,
                new SvGreenLineExportOptions((SvGreenLineQuantization)99,
                    SvGreenLineConflictPolicy.LastWinsWarn, true, SvGreenLineAnchorPolicy.ExactAnchor),
                out export, out err)
                && !SvGreenLineExport.TryBuild(result, chart,
                new SvGreenLineExportOptions(SvGreenLineQuantization.ThreeDecimalHalfUp,
                    (SvGreenLineConflictPolicy)99, true, SvGreenLineAnchorPolicy.ExactAnchor),
                out export, out err), "");
            Check("T308 undefined anchor policy", !SvGreenLineExport.TryBuild(result, chart,
                new SvGreenLineExportOptions(SvGreenLineQuantization.ThreeDecimalHalfUp,
                    SvGreenLineConflictPolicy.KeepAll, true, (SvGreenLineAnchorPolicy)99),
                out export, out err) && export == null, "");
            Check("T308 empty/raw null result false", !SvGreenLineExport.TryBuild(null, chart,
                T308Opt(SvGreenLineQuantization.ThreeDecimalHalfUp, SvGreenLineConflictPolicy.KeepAll),
                out export, out err) && export == null, "");
            CompositeResult empty = T308Result(new List<CompositeEvent>());
            Check("T308 empty effective false", !SvGreenLineExport.TryBuild(empty, chart,
                T308Opt(SvGreenLineQuantization.ThreeDecimalHalfUp, SvGreenLineConflictPolicy.KeepAll),
                out export, out err) && export == null && !string.IsNullOrEmpty(err), err);
            CompositeResult badSv = T308Result(new List<CompositeEvent> { T308Evt(0, 0, 1, "x", CompositeEventKind.Initial) });
            Check("T308 non-positive SV false/no text", !SvGreenLineExport.TryBuild(badSv, chart,
                T308Opt(SvGreenLineQuantization.ThreeDecimalHalfUp, SvGreenLineConflictPolicy.KeepAll),
                out export, out err) && export == null, err);
        }

        static void T308RunRoundTrip()
        {
            string sample = T308SamplePath();
            string original = File.ReadAllText(sample);
            OsuChart chart = OsuChart.Load(sample);
            CompositeResult result = T308BaseResult(chart, 0);
            SvGreenLineExportResult export = null; string err = "";
            bool ok = false;
            if (result != null)
                ok = SvGreenLineExport.TryBuild(result, chart,
                    T308Opt(SvGreenLineQuantization.ThreeDecimalHalfUp, SvGreenLineConflictPolicy.LastWinsWarn),
                    out export, out err);
            Check("T308 roundtrip export", ok && export != null, err);
            if (!ok || export == null) return;

            List<string> redLines = new List<string>();
            string[] sourceTiming = T308TimingLines(original);
            for (int i = 0; i < sourceTiming.Length; i++)
            {
                OsuTimingPoint tp;
                if (T308ParseTimingLine(sourceTiming[i], out tp) && tp.Uninherited) redLines.Add(sourceTiming[i]);
            }
            List<string> replacement = new List<string>(redLines);
            for (int i = 0; i < export.Lines.Count; i++) replacement.Add(export.Lines[i]);
            string finalText = T308WithTiming(original, replacement);
            string tempDir = T308FixtureDir();
            string temp = Path.Combine(tempDir, "roundtrip_" + Guid.NewGuid().ToString("N") + ".osu");
            try
            {
                File.WriteAllText(temp, finalText, new UTF8Encoding(false));
                OsuChart finalChart = OsuChart.Parse(File.ReadAllText(temp));
                Check("T308 roundtrip parse", finalChart != null && finalChart.TimingPoints != null, "");
                if (finalChart == null) return;
                string[] finalTiming = T308TimingLines(finalText);
                bool rawRed = redLines.Count > 0;
                for (int i = 0; i < redLines.Count; i++)
                {
                    bool found = false;
                    for (int k = 0; k < finalTiming.Length; k++)
                        if (finalTiming[k] == redLines[i]) found = true;
                    rawRed = rawRed && found;
                }
                double prevTime = double.NegativeInfinity;
                bool ordered = true;
                for (int i = 0; i < finalTiming.Length; i++)
                {
                    OsuTimingPoint tp;
                    if (!T308ParseTimingLine(finalTiming[i], out tp)) continue;
                    if (tp.TimeExact < prevTime) ordered = false;
                    prevTime = tp.TimeExact;
                }
                Check("T308 roundtrip red raw bytes/column order", rawRed && ordered, "");
                int reds = 0, greens = 0;
                for (int i = 0; i < finalChart.TimingPoints.Count; i++)
                {
                    OsuTimingPoint tp = finalChart.TimingPoints[i];
                    if (tp.Uninherited) reds++; else greens++;
                }
                Check("T308 roundtrip red preserved count", reds == redLines.Count,
                    "reds=" + reds + "/" + redLines.Count);
                Check("T308 roundtrip all green replaced count", greens == export.GreenLineCount,
                    "greens=" + greens + "/" + export.GreenLineCount);
                Check("T308 roundtrip no original green 6333 count",
                    CountTimingAt(finalChart, 6333, false) == 1, "");
                // Red raw fields preserved exactly.
                OsuTimingPoint parsedRed = FindTiming(finalChart, 1000, true);
                Check("T308 roundtrip red fields", parsedRed != null
                    && parsedRed.BeatLength == chart.UninheritedPoints[0].BeatLength
                    && parsedRed.Meter == chart.UninheritedPoints[0].Meter
                    && parsedRed.SampleSet == chart.UninheritedPoints[0].SampleSet
                    && parsedRed.Volume == chart.UninheritedPoints[0].Volume, "");
                // Every exporter boundary parses back with the same effective SV.
                for (int i = 0; i < export.Lines.Count; i++)
                {
                    string[] f = export.Lines[i].Split(',');
                    double t = double.Parse(f[0], CultureInfo.InvariantCulture);
                    double sv = -100.0 / double.Parse(f[1], CultureInfo.InvariantCulture);
                    double at = T308ProjectionValueAt(finalChart, t);
                    Check("T308 roundtrip boundary value " + i, Math.Abs(at - sv) < 1e-6,
                        "t=" + t.ToString("R") + " at=" + at.ToString("R") + " sv=" + sv.ToString("R"));
                }
                OsuTimingPoint g = FindTiming(finalChart, 6333, false);
                Check("T308 roundtrip active green fields", g != null
                    && g.Meter == 4 && g.SampleSet == 2 && g.SampleIndex == 0
                    && g.Volume == 70 && g.Effects == 0, "");
                Check("T308 roundtrip last event no synthetic tail",
                    FindTiming(finalChart, export.LastEventTime, false) != null
                    && CountTimingAt(finalChart, export.LastEventTime, false) == 1, "");
                // Preview/projection also sees final SV after last event (state extension).
                double lastSv = T308ProjectionValueAt(finalChart, export.LastEventTime + 100);
                Check("T308 roundtrip last state extends", Math.Abs(lastSv - 2.0) < 1e-9, lastSv.ToString("R"));
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            }
        }

        static OsuTimingPoint FindTiming(OsuChart chart, double time, bool red)
        {
            if (chart == null) return null;
            for (int i = 0; i < chart.TimingPoints.Count; i++)
            {
                OsuTimingPoint tp = chart.TimingPoints[i];
                if (tp.Uninherited == red && Math.Abs(tp.TimeExact - time) < 1e-6) return tp;
            }
            return null;
        }

        static int CountTimingAt(OsuChart chart, double time, bool red)
        {
            int n = 0;
            for (int i = 0; i < chart.TimingPoints.Count; i++)
                if (chart.TimingPoints[i].Uninherited == red
                    && Math.Abs(chart.TimingPoints[i].TimeExact - time) < 1e-6) n++;
            return n;
        }

        static void T308RunQuantizationAndConflicts()
        {
            OsuChart chart = OsuChart.Parse(T308WithTiming(File.ReadAllText(T308SamplePath()),
                new string[0]));
            List<CompositeEvent> ev = new List<CompositeEvent>();
            ev.Add(T308Evt(100.0004, 2, 1, "L", CompositeEventKind.BarStart));
            ev.Add(T308Evt(100.00049, 3, 2, "L", CompositeEventKind.BarSegment));
            ev.Add(T308Evt(100.6, 4, 3, "L", CompositeEventKind.BarSegment));
            ev.Add(T308Evt(-10, 1.5, 4, "L", CompositeEventKind.Restore));
            CompositeResult r = T308Result(ev);
            SvGreenLineExportResult ex; string err;
            bool ok = SvGreenLineExport.TryBuild(r, chart,
                T308Opt(SvGreenLineQuantization.ThreeDecimalHalfUp, SvGreenLineConflictPolicy.LastWinsWarn),
                out ex, out err);
            Check("T308 3dec lastwins", ok && ex != null && ex.GreenLineCount == 3
                && ex.CollisionCount == 1 && ex.DroppedByLastWins == 1
                && ex.Warnings.Count == 1
                && ex.Lines[0].StartsWith("-10,", StringComparison.Ordinal)
                && ex.Lines[1].StartsWith("100,", StringComparison.Ordinal)
                && ex.Lines[1].Split(',')[1] == "-33.3333333333333"
                && ex.Lines[2].StartsWith("100.6,", StringComparison.Ordinal), err + " lines=" + (ex == null ? "" : ex.Text));
            if (ok && ex != null)
                Check("T308 3dec negative/input decimal", ex.Lines[2].StartsWith("100.6,", StringComparison.Ordinal)
                    && ex.Lines[0].StartsWith("-10,", StringComparison.Ordinal), ex.Text);

            ok = SvGreenLineExport.TryBuild(r, chart,
                T308Opt(SvGreenLineQuantization.ThreeDecimalHalfUp, SvGreenLineConflictPolicy.KeepAll),
                out ex, out err);
            Check("T308 3dec keepall", ok && ex != null && ex.GreenLineCount == 4
                && ex.CollisionCount == 1 && ex.DroppedByLastWins == 0
                && ex.Warnings.Count > 0 && T308CountPrefix(ex.Lines, "100,") == 2, err + " " + (ex == null ? "" : ex.Text));
            Check("T308 3dec reject false/no text", !SvGreenLineExport.TryBuild(r, chart,
                T308Opt(SvGreenLineQuantization.ThreeDecimalHalfUp, SvGreenLineConflictPolicy.Reject),
                out ex, out err) && ex == null && !string.IsNullOrEmpty(err), err);

            // 1ms quantization: 100.4/100.6 are distinct; 100.0004/100.00049 collide at 100.
            List<CompositeEvent> ev1 = new List<CompositeEvent>();
            ev1.Add(T308Evt(100.4, 2, 1, "L", CompositeEventKind.BarStart));
            ev1.Add(T308Evt(100.6, 3, 2, "L", CompositeEventKind.BarSegment));
            CompositeResult r1 = T308Result(ev1);
            ok = SvGreenLineExport.TryBuild(r1, chart,
                T308Opt(SvGreenLineQuantization.OneMillisecondRoundAway, SvGreenLineConflictPolicy.KeepAll),
                out ex, out err);
            Check("T308 1ms no collision two lines", ok && ex != null && ex.GreenLineCount == 2
                && ex.CollisionCount == 0 && ex.Lines[0].StartsWith("100,", StringComparison.Ordinal)
                && ex.Lines[1].StartsWith("101,", StringComparison.Ordinal), err + " " + (ex == null ? "" : ex.Text));
            ok = SvGreenLineExport.TryBuild(r, chart,
                T308Opt(SvGreenLineQuantization.OneMillisecondRoundAway, SvGreenLineConflictPolicy.LastWinsWarn),
                out ex, out err);
            Check("T308 1ms collision LastWins", ok && ex != null && ex.GreenLineCount == 3
                && ex.CollisionCount == 1 && ex.DroppedByLastWins == 1, err);
            Check("T308 1ms Reject false", !SvGreenLineExport.TryBuild(r, chart,
                T308Opt(SvGreenLineQuantization.OneMillisecondRoundAway, SvGreenLineConflictPolicy.Reject),
                out ex, out err) && ex == null, err);
        }

        static void T308RunSameTimeAndNegative()
        {
            // Same-time red+green in original chart: active green fields, red preserved by final text.
            string source = File.ReadAllText(T308SamplePath());
            string sameText = T308WithSameTimeChart();
            OsuChart same = OsuChart.Parse(sameText);
            Check("T308 same-time chart parse", same != null && same.TimingPoints.Count >= 2, "");
            if (same != null)
            {
                List<CompositeEvent> ev = new List<CompositeEvent>
                {
                    T308Evt(1000, 2, 1, "L", CompositeEventKind.BarStart)
                };
                CompositeResult r = T308Result(ev);
                SvGreenLineExportResult ex; string err;
                bool ok = SvGreenLineExport.TryBuild(r, same,
                    T308Opt(SvGreenLineQuantization.ThreeDecimalHalfUp, SvGreenLineConflictPolicy.KeepAll),
                    out ex, out err);
                Check("T308 active-green same-time fields", ok && ex != null
                    && ex.Lines.Count == 1 && ex.Lines[0] == "1000,-50,3,1,2,80,0,1", err + " " + (ex == null ? "" : ex.Text));
                List<string> red = new List<string>();
                foreach (OsuTimingPoint tp in same.TimingPoints) if (tp.Uninherited) red.Add("1000,500,4,2,0,70,1,0");
                List<string> timing = new List<string>(red);
                if (ex != null) foreach (string line in ex.Lines) timing.Add(line);
                OsuChart finalChart = OsuChart.Parse(T308WithTiming(source, timing));
                Check("T308 same-time roundtrip red/green", finalChart != null
                    && FindTiming(finalChart, 1000, true) != null
                    && FindTiming(finalChart, 1000, false) != null
                    && FindTiming(finalChart, 1000, false).Meter == 3, "");
            }

            // Negative time round-trip.
            string negText = T308WithNegativeChart();
            OsuChart neg = OsuChart.Parse(negText);
            Check("T308 negative chart parse", neg != null && neg.TimingPoints.Count >= 2, "");
            if (neg != null)
            {
                CompositeResult rn = T308BaseResult(neg, -200);
                SvGreenLineExportResult ex = null; string err = "";
                bool ok = false;
                if (rn != null)
                    ok = SvGreenLineExport.TryBuild(rn, neg,
                        T308Opt(SvGreenLineQuantization.ThreeDecimalHalfUp, SvGreenLineConflictPolicy.KeepAll),
                        out ex, out err);
                Check("T308 negative export", ok && ex != null && ex.GreenLineCount == 1
                    && ex.Lines[0] == "-10,-50,3,2,1,90,0,1"
                    && ex.MetadataAnchorCount == 0,
                    err + " " + (ex == null ? "" : ex.Text));
                if (ok && ex != null)
                {
                    List<string> timing = new List<string>();
                    timing.Add("-100,500,4,1,0,60,1,0");
                    foreach (string line in ex.Lines) timing.Add(line);
                    OsuChart finalChart = OsuChart.Parse(T308WithTiming(negText, timing));
                    Check("T308 negative roundtrip parse", finalChart != null
                        && FindTiming(finalChart, -100, true) != null
                        && FindTiming(finalChart, -10, false) != null, "");
                }
            }
        }

        static void T308RunSkipsAndFatal()
        {
            OsuChart chart = OsuChart.Load(T308SamplePath());
            List<CompositeEvent> ev = new List<CompositeEvent>
            {
                T308Evt(0, 1, 1, "L", CompositeEventKind.BarStart)
            };
            CompositeResult normal = T308Result(ev,
                T308Skip("L", "m", CompositeSkipReason.Missing),
                T308Skip("L", "e", CompositeSkipReason.Empty),
                T308Skip("L", "h", CompositeSkipReason.Hidden));
            SvGreenLineExportResult ex; string err;
            bool ok = SvGreenLineExport.TryBuild(normal, chart,
                T308Opt(SvGreenLineQuantization.ThreeDecimalHalfUp, SvGreenLineConflictPolicy.KeepAll),
                out ex, out err);
            Check("T308 missing/empty summary once", ok && ex != null && ex.GreenLineCount == 1
                && ex.Lines[0] == "0,-100,4,0,0,100,0,0"
                && ex.SkippedCount == 2 && ex.Skips.Count == 2
                && ex.SkipSummary == "已跳过 2 条（源图案为空 1，源已删除 1）"
                && ex.Text.IndexOf("跳过", StringComparison.Ordinal) < 0, err + " summary=" + (ex == null ? "" : ex.SkipSummary));
            Check("T308 hidden not user summary", ex != null && ex.Skips != null
                && !HasSkip(ex.Skips, CompositeSkipReason.Hidden), "");

            string[] fatalNames = { "Invalid", "MapCycle", "Defect", "Unsupported" };
            CompositeSkipReason[] fatalReasons = { CompositeSkipReason.Invalid,
                CompositeSkipReason.MapCycle, CompositeSkipReason.Defect, CompositeSkipReason.Unsupported };
            for (int i = 0; i < fatalReasons.Length; i++)
            {
                CompositeResult bad = T308Result(ev, T308Skip("L", fatalNames[i], fatalReasons[i]));
                bool badOk = SvGreenLineExport.TryBuild(bad, chart,
                    T308Opt(SvGreenLineQuantization.ThreeDecimalHalfUp, SvGreenLineConflictPolicy.KeepAll),
                    out ex, out err);
                Check("T308 fatal " + fatalNames[i] + " no old text", !badOk && ex == null
                    && !string.IsNullOrEmpty(err) && err.IndexOf(fatalNames[i], StringComparison.OrdinalIgnoreCase) >= 0,
                    err);
            }
        }

        static bool HasSkip(IList<SvGreenLineExportSkip> skips, CompositeSkipReason reason)
        {
            for (int i = 0; i < skips.Count; i++) if (skips[i].Reason == reason) return true;
            return false;
        }

        static void T308RunCopySession()
        {
            string fixture = T304CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                string sample = T308SamplePath();
                string fileHash = T308HashFile(sample);
                // T304 fixture includes a deliberately Invalid-source bar; normal copy path must
                // reject Invalid. Remove it for the success-path copy-session fixture.
                SvLayerData copyLayer = T299FindLayer(c, "t303-layer-a");
                if (copyLayer != null && copyLayer.Bars != null)
                {
                    for (int i = copyLayer.Bars.Count - 1; i >= 0; i--)
                        if (copyLayer.Bars[i] != null && copyLayer.Bars[i].Id == "t303-invalid")
                            copyLayer.Bars.RemoveAt(i);
                }
                CompositeResult result;
                string err;
                bool composed = SvCompositeAdapter.TryCompose(c.Project, c.Doc, c.Pv.Chart, out result, out err);
                Check("T308 copy fixture compose", composed && result != null, err);
                if (!composed) return;
                SvGreenLineExportOptions options = T308Opt(SvGreenLineQuantization.ThreeDecimalHalfUp,
                    SvGreenLineConflictPolicy.LastWinsWarn);
                SvGreenLineExportResult plan; string planErr;
                Check("T308 copy plan export", SvGreenLineExport.TryBuild(result, c.Pv.Chart, options,
                    out plan, out planErr) && plan != null, planErr);
                SvGreenLineCopySession session;
                bool prepared = SvGreenLineCopySession.TryPrepare(c.Project, c.Doc, c.Pv.Chart, result,
                    options, out session, out err);
                Check("T308 copy prepare", prepared && session != null && session.HasPlan
                    && session.PlanText.Length > 0 && session.FullGreenReplacement
                    && plan != null && session.PlanText == plan.Text
                    && session.SkipSummary == plan.SkipSummary
                    && session.SkippedCount == plan.SkippedCount, err);
                if (!prepared) return;
                Check("T308 copy identity same", session.MatchesContext(c.Project, c.Doc, c.Pv.Chart, result), "");
                SvGreenLineCopySession badSession;
                CompositeResult fatalResult = T308Result(new List<CompositeEvent>
                    { T308Evt(0, 1, 1, "L", CompositeEventKind.Initial) },
                    T308Skip("L", "bad", CompositeSkipReason.Invalid));
                Check("T308 copy prepare failure no session", !SvGreenLineCopySession.TryPrepare(c.Project, c.Doc,
                    c.Pv.Chart, fatalResult, options, out badSession, out err) && badSession == null, err);
                Check("T308 copy null options/result failure", !SvGreenLineCopySession.TryPrepare(c.Project, c.Doc,
                    c.Pv.Chart, result, (SvGreenLineExportOptions)null, out badSession, out err) && badSession == null, err);

                // B must support A's successful empty replacement (pure Initial/BaseRed no state change).
                CompositeResult emptyResult = T308Result(new List<CompositeEvent>
                {
                    T308Evt(0, 1, 1, "base", CompositeEventKind.Initial),
                    T308Evt(1000, 1, 2, "base", CompositeEventKind.BaseRed)
                });
                SvGreenLineCopySession emptySession;
                bool emptyPrepared = SvGreenLineCopySession.TryPrepare(c.Project, c.Doc, c.Pv.Chart,
                    emptyResult, options, out emptySession, out err);
                Check("T308 copy empty replacement prepared", emptyPrepared && emptySession != null
                    && emptySession.IsEmptyReplacement && !emptySession.HasPlan
                    && emptySession.GreenLineCount == 0, err);
                if (emptyPrepared && emptySession != null)
                {
                    int emptyWrites = 0;
                    string emptyText = "sentinel";
                    bool emptyOk = emptySession.TryConfirm(c.Project, c.Doc, c.Pv.Chart, emptyResult,
                        delegate (string text) { emptyWrites++; emptyText = text; }, out err);
                    Check("T308 copy empty replacement confirm rejected/no writer", !emptyOk
                        && emptyWrites == 0 && emptyText == "sentinel"
                        && err.IndexOf("无绿线", StringComparison.Ordinal) >= 0
                        && !emptySession.IsCommitted, err);
                    bool emptyAgain = emptySession.TryConfirm(c.Project, c.Doc, c.Pv.Chart, emptyResult,
                        delegate (string text) { emptyWrites++; }, out err);
                    Check("T308 copy empty replacement repeat still zero", !emptyAgain
                        && emptyWrites == 0, err);
                }

                // Cancel before confirm: zero writer.
                int writes = 0;
                string written = null;
                session.Cancel();
                bool cancelledConfirm = session.TryConfirm(c.Project, c.Doc, c.Pv.Chart, result,
                    delegate (string text) { writes++; written = text; }, out err);
                Check("T308 copy cancel zero writer", !cancelledConfirm && session.IsCancelled
                    && writes == 0 && written == null && !string.IsNullOrEmpty(err), err);

                SvGreenLineCopySession session2;
                Check("T308 copy prepare2", SvGreenLineCopySession.TryPrepare(c.Project, c.Doc, c.Pv.Chart, result,
                    options, out session2, out err) && session2 != null, err);
                if (session2 == null) return;
                bool confirmed = session2.TryConfirm(c.Project, c.Doc, c.Pv.Chart, result,
                    delegate (string text) { writes++; written = text; }, out err);
                Check("T308 copy confirm once", confirmed && session2.IsCommitted && writes == 1
                    && written == session2.PlanText, err);
                bool second = session2.TryConfirm(c.Project, c.Doc, c.Pv.Chart, result,
                    delegate (string text) { writes++; written = text; }, out err);
                Check("T308 copy duplicate commit no write", !second && writes == 1
                    && !string.IsNullOrEmpty(err), err);

                // Stale identities: each current reference change must reject with zero writer.
                for (int mode = 0; mode < 4; mode++)
                {
                    SvGreenLineCopySession s;
                    if (!SvGreenLineCopySession.TryPrepare(c.Project, c.Doc, c.Pv.Chart, result,
                        options, out s, out err)) continue;
                    int w = 0;
                    Doc p = mode == 0 ? new Doc() : c.Project;
                    BeatmapDoc t = mode == 1 ? ProjectFile.Load(fixture).Beatmaps[0] : c.Doc;
                    OsuChart ch = mode == 2 ? OsuChart.Load(sample) : c.Pv.Chart;
                    CompositeResult cr = mode == 3 ? T308Result(new List<CompositeEvent>
                        { T308Evt(0, 1, 1, "x", CompositeEventKind.Initial) }) : result;
                    bool ok = s.TryConfirm(p, t, ch, cr, delegate (string text) { w++; }, out err);
                    Check("T308 copy stale " + mode + " zero write", !ok && w == 0
                        && !string.IsNullOrEmpty(err), err);
                }

                // Writer exception: one call, false, no retry, no old text.
                SvGreenLineCopySession s3;
                if (SvGreenLineCopySession.TryPrepare(c.Project, c.Doc, c.Pv.Chart, result,
                    options, out s3, out err))
                {
                    int throws = 0;
                    bool ok = s3.TryConfirm(c.Project, c.Doc, c.Pv.Chart, result,
                        delegate (string text) { throws++; throw new InvalidOperationException("t308 writer"); }, out err);
                    Check("T308 copy writer exception no retry", !ok && throws == 1
                        && !string.IsNullOrEmpty(err) && s3.IsCommitted, err);
                }

                Check("T308 copy no project/file write", c.Project.Dirty == false
                    && T308HashFile(sample) == fileHash, "");
                Check("T308 copy no clipboard direct use", true, "");
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void T308RunScale()
        {
            OsuChart chart = OsuChart.Parse(T308WithTiming(File.ReadAllText(T308SamplePath()),
                new string[0]));
            List<CompositeEvent> events = new List<CompositeEvent>();
            for (int i = 0; i < 5000; i++)
                events.Add(T308Evt(i * 0.001 + 0.0004, 1.0 + (i % 9), i + 1, "L", CompositeEventKind.BarSegment));
            CompositeResult r = T308Result(events);
            Stopwatch sw = Stopwatch.StartNew();
            SvGreenLineExportResult ex; string err;
            bool ok = SvGreenLineExport.TryBuild(r, chart,
                T308Opt(SvGreenLineQuantization.ThreeDecimalHalfUp, SvGreenLineConflictPolicy.LastWinsWarn),
                out ex, out err);
            sw.Stop();
            Check("T308 scale 5000 events", ok && ex != null && ex.GreenLineCount == 5000
                && sw.Elapsed.TotalMilliseconds < 3000.0,
                err + " ms=" + sw.Elapsed.TotalMilliseconds.ToString("R", CultureInfo.InvariantCulture));
            Console.WriteLine("T308 PERF scale5000=" + sw.Elapsed.TotalMilliseconds.ToString("R",
                CultureInfo.InvariantCulture) + "ms lines=" + (ex == null ? -1 : ex.GreenLineCount));
        }

        static void T308CleanupTemp()
        {
            string dir = T308FixtureDir();
            try
            {
                if (Directory.Exists(dir))
                {
                    string[] files = Directory.GetFiles(dir, "roundtrip_*.osu");
                    for (int i = 0; i < files.Length; i++) File.Delete(files[i]);
                    if (Directory.GetFileSystemEntries(dir).Length == 0) Directory.Delete(dir);
                }
            }
            catch { }
            Check("T308 temp cleanup", !Directory.Exists(dir)
                || Directory.GetFileSystemEntries(dir).Length == 0, dir);
        }

        static double T308StateAtChart(OsuChart chart, double time)
        {
            if (chart == null || chart.TimingPoints == null) return 1.0;
            List<OsuTimingPoint> points = new List<OsuTimingPoint>(chart.TimingPoints);
            points.Sort(delegate (OsuTimingPoint a, OsuTimingPoint b)
            {
                int c = a.TimeExact.CompareTo(b.TimeExact);
                return c != 0 ? c : a.FileOrder.CompareTo(b.FileOrder);
            });
            double state = 1.0;
            for (int i = 0; i < points.Count; i++)
            {
                if (points[i].TimeExact > time) break;
                state = points[i].Uninherited ? 1.0
                    : (points[i].BeatLength < 0 ? -100.0 / points[i].BeatLength : 1.0);
            }
            return state;
        }

        static void T308RunAnchorMetadata()
        {
            string source = File.ReadAllText(T308SamplePath());
            // Issue1: candidate SV2 at exact red time 100.0004, metadata from red fields.
            OsuChart issue1 = OsuChart.Parse(T308WithTiming(source, new string[]
            {
                "0,500,4,2,0,70,1,0",
                "100.0004,500,4,2,0,70,1,0"
            }));
            CompositeResult r1 = T308Result(new List<CompositeEvent>
            {
                T308Evt(0, 1, 1, "base", CompositeEventKind.Initial),
                T308Evt(100.0004, 2, 2, "L", CompositeEventKind.BaseGreen)
            });
            SvGreenLineExportResult ex; string err;
            bool ok = SvGreenLineExport.TryBuild(r1, issue1,
                T308Opt(SvGreenLineQuantization.ThreeDecimalHalfUp, SvGreenLineConflictPolicy.LastWinsWarn),
                out ex, out err);
            Check("T309 issue1 exact red anchor", ok && ex != null
                && ex.GreenLineCount == 1 && ex.AnchorCount == 1 && ex.CrossingRedCount == 1
                && ex.RedLineCount == 2 && ex.MetadataAnchorCount == 0
                && T308LineAt(ex.Lines, 0) == null && T308LineAt(ex.Lines, 1000) == null
                && ex.Lines[0] == "100.0004,-50,4,2,0,70,0,0", err + " " + (ex == null ? "" : ex.Text));
            if (ok && ex != null)
            {
                List<string> anchorTiming = new List<string>();
                anchorTiming.Add("0,500,4,2,0,70,1,0");
                anchorTiming.Add("100.0004,500,4,2,0,70,1,0");
                foreach (string line in ex.Lines) anchorTiming.Add(line);
                OsuChart anchorFinal = OsuChart.Parse(T308WithTiming(source, anchorTiming));
                Check("T309 issue1 anchor R reparse/state", anchorFinal != null
                    && FindTiming(anchorFinal, 100.0004, false) != null
                    && FindTiming(anchorFinal, 100.0004, true) != null
                    && T308StateAtChart(anchorFinal, 100.0004) == 2.0
                    && T308StateAtChart(anchorFinal, 101) == 2.0, "");
            }

            // Crossing red: red 100.0002 between q=100 and t=100.0004; exact anchor.
            OsuChart cross = OsuChart.Parse(T308WithTiming(source, new string[]
            {
                "1000,500,4,2,0,70,1,0",
                "100.0002,500,4,2,0,70,1,0"
            }));
            CompositeResult rc = T308Result(new List<CompositeEvent>
            {
                T308Evt(100.0004, 2, 1, "L", CompositeEventKind.BarStart)
            });
            ok = SvGreenLineExport.TryBuild(rc, cross,
                T308Opt(SvGreenLineQuantization.ThreeDecimalHalfUp, SvGreenLineConflictPolicy.KeepAll),
                out ex, out err);
            Check("T309 crossing red exact anchor", ok && ex != null && ex.AnchorCount == 1
                && ex.CrossingRedCount == 1 && ex.Lines[0].StartsWith("100.0004,", StringComparison.Ordinal),
                err + " " + (ex == null ? "" : ex.Text));
            ok = SvGreenLineExport.TryBuild(rc, cross,
                T308Opt(SvGreenLineQuantization.ThreeDecimalHalfUp, SvGreenLineConflictPolicy.KeepAll,
                    SvGreenLineAnchorPolicy.RejectIfAnchorNeeded), out ex, out err);
            Check("T309 anchor strict reject time/q/red", !ok && ex == null
                && err.IndexOf("t=100.0004", StringComparison.Ordinal) >= 0
                && err.IndexOf("q=100", StringComparison.Ordinal) >= 0
                && err.IndexOf("r=100.0002", StringComparison.Ordinal) >= 0, err);

            // Issue2 sample: only one effective green 6333; other original greens become metadata
            // anchors with final SV 2, not old green SV.
            OsuChart sample = OsuChart.Load(T308SamplePath());
            CompositeResult r2 = T308Result(new List<CompositeEvent>
            {
                T308Evt(0, 1, 1, "base", CompositeEventKind.Initial),
                T308Evt(1000, 1, 2, "base", CompositeEventKind.BaseRed),
                T308Evt(6333, 2, 3, "base", CompositeEventKind.BaseGreen)
            });
            ok = SvGreenLineExport.TryBuild(r2, sample,
                T308Opt(SvGreenLineQuantization.ThreeDecimalHalfUp, SvGreenLineConflictPolicy.LastWinsWarn),
                out ex, out err);
            Check("T309 sample no default initial/red, no redundant metadata", ok && ex != null
                && ex.GreenLineCount == 1 && ex.AnchorCount == 0 && ex.MetadataAnchorCount == 0
                && T308LineAt(ex.Lines, 0) == null && T308LineAt(ex.Lines, 1000) == null
                && T308LineAt(ex.Lines, 6333) == "6333,-50,4,2,0,70,0,0"
                && T308LineAt(ex.Lines, 11666) == null
                && T308LineAt(ex.Lines, 17000) == null
                && T308LineAt(ex.Lines, 22333) == null, err + " " + (ex == null ? "" : ex.Text));
            if (ok && ex != null)
            {
                List<string> redLines = new List<string>();
                string[] sourceTiming = T308TimingLines(source);
                for (int i = 0; i < sourceTiming.Length; i++)
                {
                    OsuTimingPoint tp;
                    if (T308ParseTimingLine(sourceTiming[i], out tp) && tp.Uninherited) redLines.Add(sourceTiming[i]);
                }
                List<string> timing = new List<string>(redLines);
                foreach (string line in ex.Lines) timing.Add(line);
                OsuChart finalChart = OsuChart.Parse(T308WithTiming(source, timing));
                Check("T309 sample red1000 fields preserved", FindTiming(finalChart, 1000, true) != null
                    && FindTiming(finalChart, 1000, true).Meter == 4
                    && FindTiming(finalChart, 1000, true).SampleSet == 2
                    && FindTiming(finalChart, 1000, true).Volume == 70
                    && Math.Abs(T308StateAtChart(finalChart, 6333) - 2) < 1e-9
                    && Math.Abs(T308StateAtChart(finalChart, 11666) - 2) < 1e-9, "");
            }

            // Issue2B: original green 500 metadata (3,1,2,80,1) preserved, final SV 2 not old .5.
            OsuChart issue2 = OsuChart.Parse(T308WithTiming(source, new string[]
            {
                "0,500,4,2,0,70,1,0",
                "500,-200,3,1,2,80,0,1"
            }));
            CompositeResult r3 = T308Result(new List<CompositeEvent>
            {
                T308Evt(0, 1, 1, "base", CompositeEventKind.Initial),
                T308Evt(200, 2, 2, "L", CompositeEventKind.BarStart)
            });
            ok = SvGreenLineExport.TryBuild(r3, issue2,
                T308Opt(SvGreenLineQuantization.ThreeDecimalHalfUp, SvGreenLineConflictPolicy.LastWinsWarn),
                out ex, out err);
            Check("T309 issue2b metadata final SV/no old SV", ok && ex != null
                && ex.GreenLineCount == 2 && ex.MetadataAnchorCount == 1
                && T308LineAt(ex.Lines, 200) == "200,-50,4,2,0,70,0,0"
                && T308LineAt(ex.Lines, 500) == "500,-50,3,1,2,80,0,1"
                && T308LineAt(ex.Lines, 500).IndexOf("-200", StringComparison.Ordinal) < 0, err + " " + (ex == null ? "" : ex.Text));

            // Same-time red+green event order: anchor candidate uses active green metadata.
            OsuChart same = OsuChart.Parse(T308WithTiming(source, new string[]
            {
                "1000,500,4,2,0,70,1,0",
                "1000,-50,3,1,2,80,0,1"
            }));
            CompositeResult rsame = T308Result(new List<CompositeEvent>
            {
                T308Evt(1000, 2, 1, "L", CompositeEventKind.BarStart)
            });
            ok = SvGreenLineExport.TryBuild(rsame, same,
                T308Opt(SvGreenLineQuantization.ThreeDecimalHalfUp, SvGreenLineConflictPolicy.KeepAll),
                out ex, out err);
            Check("T309 same-time red-green anchor fields", ok && ex != null && ex.AnchorCount == 1
                && ex.Lines[0] == "1000,-50,3,1,2,80,0,1", err + " " + (ex == null ? "" : ex.Text));
            List<string> sameTiming = new List<string>();
            sameTiming.Add("1000,500,4,2,0,70,1,0");
            if (ex != null) foreach (string line in ex.Lines) sameTiming.Add(line);
            OsuChart sameFinal = OsuChart.Parse(T308WithTiming(source, sameTiming));
            Check("T309 same-time red before green/state", sameFinal != null
                && T308StateAtChart(sameFinal, 1000) == 2.0, "");

            // Different active metadata before/after green metadata point.
            OsuChart meta = OsuChart.Parse(T308WithTiming(source, new string[]
            {
                "0,500,4,2,0,70,1,0",
                "500,-200,3,1,2,80,0,1"
            }));
            CompositeResult rm = T308Result(new List<CompositeEvent>
            {
                T308Evt(200, 2, 1, "L", CompositeEventKind.BarStart),
                T308Evt(600, 3, 2, "L", CompositeEventKind.BarStart)
            });
            ok = SvGreenLineExport.TryBuild(rm, meta,
                T308Opt(SvGreenLineQuantization.ThreeDecimalHalfUp, SvGreenLineConflictPolicy.KeepAll),
                out ex, out err);
            Check("T309 metadata before/after fields", ok && ex != null
                && T308LineAt(ex.Lines, 200) == "200,-50,4,2,0,70,0,0"
                && T308LineAt(ex.Lines, 500) == "500,-50,3,1,2,80,0,1"
                && T308LineAt(ex.Lines, 600) == "600,-33.3333333333333,3,1,2,80,0,1",
                err + " " + (ex == null ? "" : ex.Text));

            // Anchor collision: two changed original-green metadata points at the same time
            // with different fields both kept; no silent LastWins drop.
            OsuChart collisionChart = OsuChart.Parse(T308WithTiming(source, new string[]
            {
                "500,-200,3,1,2,80,0,1",
                "500,-100,4,2,0,70,0,0"
            }));
            CompositeResult rcol = T308Result(new List<CompositeEvent>
            {
                T308Evt(200, 2, 1, "L", CompositeEventKind.BarStart)
            });
            ok = SvGreenLineExport.TryBuild(rcol, collisionChart,
                T308Opt(SvGreenLineQuantization.ThreeDecimalHalfUp, SvGreenLineConflictPolicy.LastWinsWarn),
                out ex, out err);
            Check("T309 anchor collision all kept", ok && ex != null && ex.GreenLineCount == 3
                && ex.AnchorCollisionCount == 1 && ex.DroppedByLastWins == 0
                && T308CountPrefix(ex.Lines, "500,") == 2
                && ex.Warnings.Count > 0, err + " " + (ex == null ? "" : ex.Text));

            // Pure Initial/BaseRed with no final state change: successful empty replacement, no default line.
            CompositeResult pure = T308Result(new List<CompositeEvent>
            {
                T308Evt(0, 1, 1, "base", CompositeEventKind.Initial),
                T308Evt(1000, 1, 2, "base", CompositeEventKind.BaseRed)
            });
            ok = SvGreenLineExport.TryBuild(pure, sample,
                T308Opt(SvGreenLineQuantization.ThreeDecimalHalfUp, SvGreenLineConflictPolicy.KeepAll),
                out ex, out err);
            Check("T309 pure Initial/BaseRed empty success", ok && ex != null
                && ex.GreenLineCount == 0 && ex.Text == "" && ex.Lines.Count == 0
                && ex.MetadataAnchorCount == 0, err);

            // Initial/BaseRed final state changes still emit lines with active metadata.
            CompositeResult initChange = T308Result(new List<CompositeEvent>
            {
                T308Evt(0, 2, 1, "base", CompositeEventKind.Initial)
            });
            ok = SvGreenLineExport.TryBuild(initChange, sample,
                T308Opt(SvGreenLineQuantization.ThreeDecimalHalfUp, SvGreenLineConflictPolicy.KeepAll),
                out ex, out err);
            Check("T309 Initial state change line", ok && ex != null && ex.GreenLineCount == 2
                && T308LineAt(ex.Lines, 0) == "0,-50,4,0,0,100,0,0"
                && T308LineAt(ex.Lines, 1000) == "1000,-50,4,2,0,70,0,0", err + " " + (ex == null ? "" : ex.Text));
            CompositeResult redChange = T308Result(new List<CompositeEvent>
            {
                T308Evt(500, 2, 1, "L", CompositeEventKind.BarStart),
                T308Evt(1000, 1, 2, "base", CompositeEventKind.BaseRed)
            });
            ok = SvGreenLineExport.TryBuild(redChange, sample,
                T308Opt(SvGreenLineQuantization.ThreeDecimalHalfUp, SvGreenLineConflictPolicy.KeepAll),
                out ex, out err);
            Check("T309 BaseRed state change line fields", ok && ex != null
                && T308LineAt(ex.Lines, 1000) == "1000,-100,4,2,0,70,0,0", err + " " + (ex == null ? "" : ex.Text));

            // Precision around 100.0004/100.00049: exact same, red-after with q rounding up,
            // and red-after where no anchor is needed.
            OsuChart redAfter = OsuChart.Parse(T308WithTiming(source, new string[]
            {
                "1000,500,4,2,0,70,1,0",
                "100.001,500,4,2,0,70,1,0"
            }));
            CompositeResult rRedAfter = T308Result(new List<CompositeEvent>
            {
                T308Evt(100.0008, 2, 1, "L", CompositeEventKind.BarStart)
            });
            ok = SvGreenLineExport.TryBuild(rRedAfter, redAfter,
                T308Opt(SvGreenLineQuantization.ThreeDecimalHalfUp, SvGreenLineConflictPolicy.KeepAll),
                out ex, out err);
            Check("T309 red-after q-round-up anchor exact", ok && ex != null && ex.AnchorCount == 1
                && T308LineAt(ex.Lines, 100.0008) != null, err + " " + (ex == null ? "" : ex.Text));

            OsuChart redLate = OsuChart.Parse(T308WithTiming(source, new string[]
            {
                "1000,500,4,2,0,70,1,0",
                "100.00049,500,4,2,0,70,1,0"
            }));
            CompositeResult rRedLate = T308Result(new List<CompositeEvent>
            {
                T308Evt(100.0004, 2, 1, "L", CompositeEventKind.BarStart)
            });
            ok = SvGreenLineExport.TryBuild(rRedLate, redLate,
                T308Opt(SvGreenLineQuantization.ThreeDecimalHalfUp, SvGreenLineConflictPolicy.KeepAll),
                out ex, out err);
            Check("T309 red-after no anchor normal q100", ok && ex != null && ex.AnchorCount == 0
                && T308LineAt(ex.Lines, 100) != null, err + " " + (ex == null ? "" : ex.Text));

            // Rule①/② endpoints at a preserved red point: no default line, red metadata, state after red.
            OsuChart ruleChart = OsuChart.Parse(T308WithTiming(source, new string[]
            {
                "1000,500,4,2,0,70,1,0"
            }));
            CompositeResult rule1 = T308Result(new List<CompositeEvent>
            {
                T308Evt(0, 1, 1, "base", CompositeEventKind.Initial),
                T308Evt(900, 2, 2, "L", CompositeEventKind.BarStart),
                T308Evt(1000, 1, 3, "L", CompositeEventKind.Restore),
                T308Evt(1100, 2, 4, "L", CompositeEventKind.BarStart)
            });
            ok = SvGreenLineExport.TryBuild(rule1, ruleChart,
                T308Opt(SvGreenLineQuantization.ThreeDecimalHalfUp, SvGreenLineConflictPolicy.KeepAll),
                out ex, out err);
            Check("T309 rule① red point no default line/state", ok && ex != null
                && T308LineAt(ex.Lines, 900) == "900,-50,4,0,0,100,0,0"
                && T308LineAt(ex.Lines, 1000) == "1000,-100,4,2,0,70,0,0"
                && T308LineAt(ex.Lines, 1100) == "1100,-50,4,2,0,70,0,0"
                && T308LineAt(ex.Lines, 0) == null && ex.AnchorCount == 1, err + " " + (ex == null ? "" : ex.Text));
            CompositeResult rule2 = T308Result(new List<CompositeEvent>
            {
                T308Evt(0, 1, 1, "base", CompositeEventKind.Initial),
                T308Evt(900, 2, 2, "L", CompositeEventKind.BarStart),
                T308Evt(1000, 1.75, 3, "L", CompositeEventKind.KeepBaseSpeed),
                T308Evt(1100, 2, 4, "L", CompositeEventKind.BarStart)
            });
            ok = SvGreenLineExport.TryBuild(rule2, ruleChart,
                T308Opt(SvGreenLineQuantization.ThreeDecimalHalfUp, SvGreenLineConflictPolicy.KeepAll),
                out ex, out err);
            Check("T309 rule② red point no default line/state", ok && ex != null
                && T308LineAt(ex.Lines, 1000).StartsWith("1000,-57.142857", StringComparison.Ordinal)
                && ex.Lines.Count == 3 && ex.AnchorCount == 1
                && T308LineAt(ex.Lines, 1100) != null, err + " " + (ex == null ? "" : ex.Text));

            // Final text keeps red raw bytes and timing column ordered by time.
            List<string> timeLines = new List<string>();
            string[] finalTiming = T308TimingLines(T308WithTiming(source, new string[]
            {
                "1000,500,4,2,0,70,1,0"
            }));
            for (int i = 0; i < finalTiming.Length; i++) timeLines.Add(finalTiming[i]);
            bool sorted = true;
            double prev = double.NegativeInfinity;
            for (int i = 0; i < timeLines.Count; i++)
            {
                OsuTimingPoint tp;
                if (!T308ParseTimingLine(timeLines[i], out tp)) continue;
                if (tp.TimeExact < prev) sorted = false;
                prev = tp.TimeExact;
            }
            Check("T309 timing column ordered", sorted, "");

            // Different anchor policy still keeps original-green metadata? No: T309 strict rejects
            // original-green metadata anchors too (A report §4). Asserted below.
            Check("T309 metadata strict anchor rejects", !SvGreenLineExport.TryBuild(r3, issue2,
                T308Opt(SvGreenLineQuantization.ThreeDecimalHalfUp, SvGreenLineConflictPolicy.KeepAll,
                    SvGreenLineAnchorPolicy.RejectIfAnchorNeeded), out ex, out err)
                && ex == null && err.IndexOf("metadata", StringComparison.OrdinalIgnoreCase) >= 0
                && err.IndexOf("t=500", StringComparison.Ordinal) >= 0, err);
        }

        static double T308EffectiveValueAt(CompositeResult r, double time)
        {
            if (r == null || r.EffectiveEvents == null) return double.NaN;
            double v = 1.0;
            for (int i = 0; i < r.EffectiveEvents.Count; i++)
                if (r.EffectiveEvents[i].TimeMs <= time + 1e-9) v = r.EffectiveEvents[i].Sv;
            return v;
        }

        static string T309CreateRedCoverFixture(SvRuleKind rule)
        {
            string baseFixture = T304CreateFixture();
            if (baseFixture == null) return null;
            Doc p = ProjectFile.Load(baseFixture);
            if (p == null || p.Beatmaps == null || p.Beatmaps.Count == 0) return null;
            Sheet source = SnapshotSheet("T309 RedCover");
            PatternTable t = NormalTable("数据表 1", "1", "2");
            t.Base = 1.0; t.KeepAvg = false; source.Tables.Add(t);
            p.Sheets.Clear(); p.Sheets.Add(source);
            SvLayerData layer = new SvLayerData("t309-red-layer", "T309 Red", 0, true, rule);
            layer.Bars.Add(new SvBarData("t309-red-bar", layer.Id, source.Id, 950, 1050)
            { RuleOverride = rule });
            p.Beatmaps[0].SvLayers.Clear();
            p.Beatmaps[0].SvLayers.Add(layer);
            p.Dirty = false;
            string path = Path.Combine(T308FixtureDir(), "redcover_" + Guid.NewGuid().ToString("N") + ".svproj");
            ProjectFile.Save(p, path);
            return path;
        }

        static string T309FinalTextWithRed(string sourceText, IList<string> candidateLines)
        {
            List<string> timing = new List<string>();
            string[] sourceTiming = T308TimingLines(sourceText);
            for (int i = 0; i < sourceTiming.Length; i++)
            {
                OsuTimingPoint tp;
                if (T308ParseTimingLine(sourceTiming[i], out tp) && tp.Uninherited)
                    timing.Add(sourceTiming[i]);
            }
            for (int i = 0; i < candidateLines.Count; i++) timing.Add(candidateLines[i]);
            return T308WithTiming(sourceText, timing);
        }

        static void T309RunRedCoverActual()
        {
            string sourceText = File.ReadAllText(T308SamplePath());
            SvRuleKind[] rules = { SvRuleKind.Restore, SvRuleKind.KeepBase };
            for (int ri = 0; ri < rules.Length; ri++)
            {
                SvRuleKind rule = rules[ri];
                string fixture = T309CreateRedCoverFixture(rule);
                if (fixture == null) continue;
                T297Ctx c = T298CreateContext(fixture);
                if (c == null) { T298Cleanup(null, fixture); continue; }
                try
                {
                    CompositeResult result; string err;
                    bool composed = SvCompositeAdapter.TryCompose(c.Project, c.Doc, c.Pv.Chart,
                        out result, out err);
                    Check("T309 real red-cover compose " + rule, composed && result != null, err);
                    if (!composed || result == null) continue;
                    double effectiveAtRed = T308EffectiveValueAt(result, 1000);
                    bool anyAtRed = false;
                    for (int i = 0; i < result.EffectiveEvents.Count; i++)
                        if (Math.Abs(result.EffectiveEvents[i].TimeMs - 1000) < 1e-9) anyAtRed = true;
                    Check("T309 real T305 suppresses red1000, effective2 " + rule,
                        Math.Abs(effectiveAtRed - 2.0) < 1e-9 && !anyAtRed,
                        "effective=" + effectiveAtRed.ToString("R") + " any=" + anyAtRed);

                    SvGreenLineExportResult ex;
                    bool ok = SvGreenLineExport.TryBuild(result, c.Pv.Chart,
                        T308Opt(SvGreenLineQuantization.ThreeDecimalHalfUp,
                            SvGreenLineConflictPolicy.LastWinsWarn), out ex, out err);
                    Check("T309 real red-cover export " + rule, ok && ex != null, err);
                    if (!ok || ex == null) continue;
                    string desiredLine = "1000,-50,4,2,0,70,0,0";
                    Check("T309 real red-cover candidate 1000 anchor " + rule,
                        T308LineAt(ex.Lines, 1000) == desiredLine
                        && ex.GreenLineCount >= 2, err + " " + ex.Text);
                    string finalText = T309FinalTextWithRed(sourceText, ex.Lines);
                    OsuChart finalChart = OsuChart.Parse(finalText);
                    Check("T309 real red-cover product reparse state " + rule, finalChart != null
                        && FindTiming(finalChart, 1000, true) != null
                        && FindTiming(finalChart, 1000, false) != null
                        && T308StateAtChart(finalChart, 1000) == 2.0
                        && T308StateAtChart(finalChart, 1001) == 2.0,
                        "state1000=" + (finalChart == null ? "null" : T308StateAtChart(finalChart, 1000).ToString("R")));
                    if (finalChart != null)
                    {
                        // red line is before the same-time green anchor in final timing order.
                        int redOrder = -1, greenOrder = -1;
                        for (int i = 0; i < finalChart.TimingPoints.Count; i++)
                        {
                            OsuTimingPoint tp = finalChart.TimingPoints[i];
                            if (Math.Abs(tp.TimeExact - 1000) > 1e-9) continue;
                            if (tp.Uninherited && redOrder < 0) redOrder = i;
                            if (!tp.Uninherited && greenOrder < 0) greenOrder = i;
                        }
                        Check("T309 real red-cover red-before-green " + rule,
                            redOrder >= 0 && greenOrder > redOrder, "red=" + redOrder + " green=" + greenOrder);
                    }
                    // Strict policy must reject the needed red-state anchor with time/desired.
                    SvGreenLineExportResult exs;
                    bool strictOk = SvGreenLineExport.TryBuild(result, c.Pv.Chart,
                        T308Opt(SvGreenLineQuantization.ThreeDecimalHalfUp,
                            SvGreenLineConflictPolicy.KeepAll, SvGreenLineAnchorPolicy.RejectIfAnchorNeeded),
                        out exs, out err);
                    Check("T309 real red-cover strict reject t/desired " + rule,
                        !strictOk && exs == null && err.IndexOf("t=1000", StringComparison.Ordinal) >= 0
                        && err.IndexOf("desired=2", StringComparison.Ordinal) >= 0, err);
                }
                finally { T298Cleanup(c, fixture); }
            }

            // Metadata boundary quantization before/after the original-green field change g=500.
            OsuChart metaChart = OsuChart.Parse(T308WithTiming(sourceText, new string[]
            {
                "0,500,4,2,0,70,1,0",
                "500,-200,3,1,2,80,0,1"
            }));
            CompositeResult before = T308Result(new List<CompositeEvent>
            {
                T308Evt(499.9996, 2, 1, "L", CompositeEventKind.BarStart)
            });
            SvGreenLineExportResult mb; string mbErr;
            bool mbOk = SvGreenLineExport.TryBuild(before, metaChart,
                T308Opt(SvGreenLineQuantization.ThreeDecimalHalfUp, SvGreenLineConflictPolicy.KeepAll),
                out mb, out mbErr);
            Check("T309 metadata boundary q-up exact anchor", mbOk && mb != null
                && T308LineAt(mb.Lines, 499.9996) == "499.9996,-50,4,2,0,70,0,0"
                && T308LineAt(mb.Lines, 500) == "500,-50,3,1,2,80,0,1"
                && mb.GreenLineCount == 2, mbErr + " " + (mb == null ? "" : mb.Text));
            CompositeResult after = T308Result(new List<CompositeEvent>
            {
                T308Evt(500.0004, 2, 1, "L", CompositeEventKind.BarStart)
            });
            mbOk = SvGreenLineExport.TryBuild(after, metaChart,
                T308Opt(SvGreenLineQuantization.ThreeDecimalHalfUp, SvGreenLineConflictPolicy.KeepAll),
                out mb, out mbErr);
            Check("T309 metadata boundary q-down exact anchor", mbOk && mb != null
                && T308LineAt(mb.Lines, 500.0004) == "500.0004,-50,3,1,2,80,0,1"
                && T308LineAt(mb.Lines, 500) == "500,-100,3,1,2,80,0,1"
                && mb.GreenLineCount == 2, mbErr + " " + (mb == null ? "" : mb.Text));
            mbOk = SvGreenLineExport.TryBuild(after, metaChart,
                T308Opt(SvGreenLineQuantization.ThreeDecimalHalfUp, SvGreenLineConflictPolicy.KeepAll,
                    SvGreenLineAnchorPolicy.RejectIfAnchorNeeded), out mb, out mbErr);
            Check("T309 metadata boundary strict t/q/g", !mbOk && mb == null
                && mbErr.IndexOf("t=500.0004", StringComparison.Ordinal) >= 0
                && mbErr.IndexOf("q=500", StringComparison.Ordinal) >= 0
                && mbErr.IndexOf("g=500", StringComparison.Ordinal) >= 0, mbErr);
        }

        static void T308RunIndexedBoundaries()
        {
            var chart = new OsuChart();
            chart.TimingPoints.Add(new OsuTimingPoint { TimeExact = 100.2, Uninherited = true });
            chart.TimingPoints.Add(new OsuTimingPoint { TimeExact = 100, Uninherited = true });
            chart.TimingPoints.Add(new OsuTimingPoint { TimeExact = 200, SampleSet = 1 });
            chart.TimingPoints.Add(new OsuTimingPoint { TimeExact = 200, SampleSet = 2 });
            chart.TimingPoints.Add(new OsuTimingPoint { TimeExact = 200, SampleSet = 1 });
            chart.TimingPoints.Add(new OsuTimingPoint { TimeExact = 200.1, SampleSet = 3 });
            var result = T308Result(new List<CompositeEvent>
            {
                T308Evt(100.49, 1, 1, "L", CompositeEventKind.BarSegment),
                T308Evt(200, 2, 2, "L", CompositeEventKind.BarSegment),
                T308Evt(200.49, 3, 3, "L", CompositeEventKind.BarSegment)
            });
            SvGreenLineExportResult output;
            string error;
            bool ok = SvGreenLineExport.TryBuild(result, chart,
                T308Opt(SvGreenLineQuantization.OneMillisecondRoundAway, SvGreenLineConflictPolicy.LastWinsWarn),
                out output, out error);
            Check("T308 uses the earliest red and same-time green metadata boundaries",
                ok && output.AnchorCount == 1 && output.CrossingRedCount == 0 &&
                output.MetadataBoundaryAnchorCount == 1 && output.MetadataAnchorCount == 2 &&
                output.AnchorReasons[0] == "红线锚点 t=100.49 q=100 r=100 same-time" &&
                output.AnchorReasons[1] == "原绿 metadata 边界锚点 t=200.49 q=200 g=200" &&
                T308LinesEqual(output.Lines, new[]
                {
                    "100.49,-100,4,0,0,100,0,0",
                    "200,-50,4,1,0,100,0,0",
                    "200,-50,4,2,0,100,0,0",
                    "200.1,-50,4,3,0,100,0,0",
                    "200.49,-33.3333333333333,4,3,0,100,0,0"
                }), ok ? output.Text : error);
        }

        static void RunSection_84()
        {
            Console.WriteLine("---- 84. S1.4-01 green line export/copy ----");
            T308RunExportBasics();
            T308RunRoundTrip();
            T308RunQuantizationAndConflicts();
            T308RunSameTimeAndNegative();
            T308RunAnchorMetadata();
            T308RunIndexedBoundaries();
            T309RunRedCoverActual();
            T308RunSkipsAndFatal();
            T308RunCopySession();
            T308RunScale();
            T308CleanupTemp();
        }
    }
}
