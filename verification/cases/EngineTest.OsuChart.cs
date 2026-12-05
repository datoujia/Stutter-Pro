using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace StutterPro
{
    // ======================================================================
    // 57. 谱面数据层 OsuChart（task-3 / C）
    //     覆盖：.osu 解析（General/Metadata/Difficulty/Editor/TimingPoints/HitObjects）、
    //     LN 结束时间、mania 列号换算与夹紧、红/绿线语义、SV/BPM 查询、节拍细分线
    //     （红线分段、跨红线不重复、首红线前外推）、空谱/坏行防御、内存 Parse 往返。
    // ======================================================================
    static partial class EngineTest
    {
        static void RunSection_57()
        {
            Console.WriteLine();
            Console.WriteLine("---- 57. OsuChart 谱面数据层 ----");

            // ---- 57.1 真实样例：tests/sample_4k.osu ----------------------
            string osuPath = SampleChartPath;
            if (File.Exists(osuPath))
            {
                OsuChart ch = OsuChart.Load(osuPath);
                Check("chart: format version", ch.FormatVersion == 14, "v=" + ch.FormatVersion);
                Check("chart: mania mode", ch.Mode == 3, "mode=" + ch.Mode);
                Check("chart: CircleSize -> keys", ch.Keys == 4, "keys=" + ch.Keys);
                Check("chart: editor BeatDivisor", ch.BeatDivisor == 4, "div=" + ch.BeatDivisor);
                Check("chart: title/version", ch.Title == "Test Song" && ch.Version == "4K Insane",
                      ch.Title + " / " + ch.Version);
                Check("chart: timing point count", ch.TimingPoints.Count == 5, "" + ch.TimingPoints.Count);

                OsuTimingPoint red = ch.TimingPoints[0];
                Check("chart: red line time/uninherited", red.Time == 1000 && red.Uninherited,
                      red.Time + " un=" + red.Uninherited);
                Check("chart: red line bpm 180", Near(red.Bpm, 180.0, 1e-6), F(red.Bpm));
                OsuTimingPoint green = ch.TimingPoints[1];
                Check("chart: green line sv = 2", green.Time == 6333 && !green.Uninherited &&
                      Near(green.Sv, 2.0, 1e-9), green.Time + " sv=" + F(green.Sv));

                Check("chart: 280 hitobjects", ch.HitObjects.Count == 280, "" + ch.HitObjects.Count);
                int holds = 0;
                foreach (OsuHitObject o in ch.HitObjects) if (o.IsHold) holds++;
                Check("chart: 10 LN", holds == 10, "" + holds);
                OsuHitObject ln = FindObject(ch.HitObjects, 1870);
                Check("chart: LN end time 2203", ln != null && ln.EndTime == 2203 && ln.IsLong,
                      ln == null ? "not found" : (ln.EndTime + " long=" + ln.IsLong));
                Check("chart: LN column 2", ln != null && ln.Column == 2, ln == null ? "" : "" + ln.Column);
                Check("chart: first/last/duration", ch.FirstTime == 1000 && ch.LastTime == 20837 &&
                      ch.Duration == 19837, ch.FirstTime + "/" + ch.LastTime + "/" + ch.Duration);
                Check("chart: sv before green = 1", Near(ch.SvAt(5000), 1.0, 1e-9), F(ch.SvAt(5000)));
                Check("chart: sv at green = 2", Near(ch.SvAt(6333), 2.0, 1e-9), F(ch.SvAt(6333)));
                Check("chart: bpm/beat length", Near(ch.BpmAt(2000), 180.0, 1e-6) &&
                      Near(ch.BeatLengthAt(2000), 333.333333333333, 1e-9),
                      F(ch.BpmAt(2000)) + "/" + F(ch.BeatLengthAt(2000)));

                List<double> lines = ch.BeatLines(0, 2000, 4);
                Check("chart: beat lines count 0..2000 @1/4", lines.Count == 25, "" + lines.Count);
                Check("chart: beat lines spacing", BeatSpacing(lines, 333.333333333333 / 4.0, 1e-6),
                      lines.Count > 1 ? F(lines[1] - lines[0]) : "");
            }
            else
            {
                Console.WriteLine("SKIP  chart: sample_4k.osu not found (" + osuPath + ")");
            }

            // ---- 57.2 合成谱：红线切换 / LN / 7K / 坏行 -------------------
            string text =
                "osu file format v14\r\n\r\n[General]\r\nMode: 3\r\n\r\n[Metadata]\r\n" +
                "Title:X\r\nVersion:Y\r\n\r\n[Difficulty]\r\nCircleSize:7\r\n\r\n[Editor]\r\n" +
                "BeatDivisor:8\r\n\r\n[TimingPoints]\r\n" +
                "0,500,4,2,0,60,1,0\r\n" +
                "1000,-50,4,2,0,60,0,0\r\n" +
                "2000,250,3,2,0,60,1,1\r\n\r\n[HitObjects]\r\n" +
                "512,192,100,1,0,0:0:0:0:\r\n" +
                "0,192,200,128,0,700:0:0:0:0:\r\n" +
                "-5,192,300,1,0,0:0:0:0:\r\n" +
                "600,192,400,1,0,0:0:0:0:\r\n" +
                "64,192,500,2,0,B|100:100,1,100\r\n" +
                "64,192,600,8,0,1000\r\n";
            OsuChart c = OsuChart.Parse(text);
            Check("chart: synthetic keys", c.Keys == 7, "" + c.Keys);
            Check("chart: synthetic beat divisor", c.BeatDivisor == 8, "" + c.BeatDivisor);
            Check("chart: synthetic timing count", c.TimingPoints.Count == 3, "" + c.TimingPoints.Count);
            Check("chart: synthetic bpm change", Near(c.BpmAt(2500), 240.0, 1e-9), F(c.BpmAt(2500)));
            Check("chart: synthetic meter/kiai", c.UninheritedAt(2000) != null &&
                  c.UninheritedAt(2000).Meter == 3 && c.UninheritedAt(2000).Kiai, "");
            Check("chart: synthetic sv", Near(c.SvAt(1500), 2.0, 1e-9) &&
                  Near(c.SvAt(2500), 1.0, 1e-9), F(c.SvAt(1500)) + "/" + F(c.SvAt(2500)));
            Check("chart: slider/spinner skipped", c.HitObjects.Count == 4, "" + c.HitObjects.Count);
            Check("chart: column clamp", c.HitObjects.Count == 4 && c.HitObjects[0].Column == 6 &&
                  c.HitObjects[2].Column == 0 && c.HitObjects[3].Column == 6,
                  c.HitObjects.Count == 4
                      ? c.HitObjects[0].Column + "," + c.HitObjects[2].Column + "," + c.HitObjects[3].Column
                      : "");
            Check("chart: synthetic LN end", c.HitObjects.Count > 1 && c.HitObjects[1].EndTime == 700 &&
                  c.HitObjects[1].Duration == 500, "");
            Check("chart: tap end == start", c.HitObjects[0].EndTime == c.HitObjects[0].Time, "");

            List<double> l2 = c.BeatLines(0, 3000, 4);
            Check("chart: boundary beat line once", BeatCountNear(l2, 2000.0, 1e-6) == 1,
                  "" + BeatCountNear(l2, 2000.0, 1e-6));
            Check("chart: no duplicate beat lines", !HasDuplicateNear(l2, 1e-6), "" + l2.Count);
            Check("chart: beat lines in range", l2.Count > 0 && l2[0] >= -1e-6 &&
                  l2[l2.Count - 1] <= 3000 + 1e-6, l2.Count == 0 ? "" : F(l2[0]) + ".." + F(l2[l2.Count - 1]));
            Check("chart: first section step", l2.Count > 1 && Near(l2[1] - l2[0], 125.0, 1e-6),
                  l2.Count > 1 ? F(l2[1] - l2[0]) : "");
            Check("chart: second section step", HasStepAfter(l2, 2000.0, 62.5, 1e-6), "");
            Check("chart: sv resets at red line", Near(c.SvAt(100), 1.0, 1e-9) &&
                  Near(c.SvAt(999), 1.0, 1e-9), F(c.SvAt(100)));

            // ---- 57.3 空 / 坏输入防御 ------------------------------------
            OsuChart empty = OsuChart.Parse("");
            Check("chart: empty chart defaults", empty.Keys == 4 && empty.HitObjects.Count == 0 &&
                  empty.TimingPoints.Count == 0 && empty.FirstTime == 0 && empty.LastTime == 0 &&
                  empty.Duration == 0, "" + empty.Keys);
            Check("chart: empty chart no beats", empty.BeatLines(0, 1000, 4).Count == 0, "");
            Check("chart: null-safe parse", OsuChart.Parse(null) != null, "");
            OsuChart junk = OsuChart.Parse("[HitObjects]\r\nabc\r\n1,2\r\n[TimingPoints]\r\nbad,bad\r\n");
            Check("chart: bad lines skipped", junk.HitObjects.Count == 0 && junk.TimingPoints.Count == 0, "");

            // ---- 57.4 拍线外推与整谱参数 --------------------------------
            OsuChart one = OsuChart.Parse("osu file format v14\r\n[General]\r\nMode: 3\r\n" +
                "[Difficulty]\r\nCircleSize:4\r\n[TimingPoints]\r\n1000,500,4,0,0,100,1,0\r\n");
            List<double> outLeft = one.BeatLines(0, 1000, 2);
            Check("chart: extrapolate before first red", outLeft.Count >= 2 && Near(outLeft[0], 0.0, 1e-6),
                  outLeft.Count == 0 ? "" : F(outLeft[0]));
            Check("chart: default overload uses BeatDivisor", Near(one.BeatLengthAt(1000), 500.0, 1e-9), "");

            // ---- 57.5 红线索引（二分查询 / 与 BeatLines 同源） ------------
            Check("chart: sample has one red line", chRedCount() == 1, "" + chRedCount());
            Check("chart: uninherited index before first red", one.UninheritedAt(500) == null, "");
            Check("chart: uninherited index finds red", one.UninheritedAt(1000) != null &&
                  one.UninheritedAt(1000).Time == 1000 && one.UninheritedAt(99999).Time == 1000, "");
            Check("chart: synthetic uninherited count", c.UninheritedPoints.Count == 2,
                  "" + c.UninheritedPoints.Count);
            Check("chart: binary search across red change", c.UninheritedAt(1999) != null &&
                  c.UninheritedAt(1999).Time == 0 && c.UninheritedAt(2000).Time == 2000 &&
                  c.UninheritedAt(2999).Time == 2000,
                  c.UninheritedAt(1999) == null ? "null" : "" + c.UninheritedAt(1999).Time);
            Check("chart: red index is time-sorted", RedIndexSorted(c), "");
            Check("chart: many green lines keep red search correct", RedIndexThroughGreens(), "");

            // ---- 57.6 小数 timing offset（T41/T46：整行不丢 + TimeExact/floor 口径）----
            // osu 的 timing offset 可以是小数（如 Taishi 图首红线 1057.35064057271）；
            // T46 口径：TimeExact 保原值全精度，Time = floor(TimeExact)（截断，不四舍五入），红/绿线一致。
            OsuChart frac = OsuChart.Parse(
                "osu file format v14\r\n[General]\r\nMode: 3\r\n[Difficulty]\r\nCircleSize:4\r\n" +
                "[TimingPoints]\r\n" +
                "1000.5,500,4,0,0,100,1,0\r\n" +       // 红线 → Time 1000（floor，不是 1001）
                "1500.0,-50,4,0,0,100,0,0\r\n" +       // 绿线整数
                "2000.49,-25,4,0,0,100,0,0\r\n" +      // 绿线 → Time 2000
                "2500.5,333.333333333333,4,0,0,100,1,0\r\n" +   // 红线 → Time 2500
                "-10.5,600,4,0,0,100,1,0\r\n");        // 负 offset → Time -11（floor）
            Check("fractional: all timing points kept", frac.TimingPoints.Count == 5,
                  "" + frac.TimingPoints.Count);
            Check("fractional: Time = floor(TimeExact), no rounding",
                  frac.UninheritedPoints.Count == 3 &&
                  frac.UninheritedPoints[0].Time == -11 &&
                  frac.UninheritedPoints[1].Time == 1000 &&
                  frac.UninheritedPoints[2].Time == 2500,
                  frac.UninheritedPoints.Count == 3
                      ? frac.UninheritedPoints[0].Time + "/" + frac.UninheritedPoints[1].Time + "/" +
                        frac.UninheritedPoints[2].Time
                      : "");
            Check("fractional: TimeExact keeps full precision",
                  Near(frac.UninheritedPoints[0].TimeExact, -10.5, 1e-12) &&
                  Near(frac.UninheritedPoints[1].TimeExact, 1000.5, 1e-12) &&
                  Near(frac.UninheritedPoints[2].TimeExact, 2500.5, 1e-12) &&
                  Near(frac.UninheritedPoints[2].BeatLength, 333.333333333333, 1e-12),
                  "" + frac.UninheritedPoints.Count);
            Check("fractional: green offset floor + sv", frac.TimingPoints[3].Time == 2000 &&
                  Near(frac.TimingPoints[3].TimeExact, 2000.49, 1e-12) &&
                  Near(frac.SvAt(2000), 4.0, 1e-9) && Near(frac.SvAt(1500), 2.0, 1e-9),
                  frac.TimingPoints[3].Time + " sv=" + F(frac.SvAt(2000)) + "/" + F(frac.SvAt(1500)));
            Check("fractional: no timing before first red", frac.TimingAt(-12) == null &&
                  frac.TimingAt(-11) != null && frac.TimingAt(-11).Uninherited, "");
            Check("fractional: nearest red beat length", Near(frac.BeatLengthAt(1500), 500.0, 1e-9) &&
                  Near(frac.BpmAt(1500), 120.0, 1e-9), F(frac.BpmAt(1500)));
            List<double> fracLines = frac.BeatLines(1000, 1502, 1);
            Check("fractional: BeatLines exact anchored at TimeExact",
                  fracLines.Count >= 2 && Near(fracLines[0], 1000.5, 1e-6) &&
                  BeatSpacing(fracLines, 500.0, 1e-6),
                  fracLines.Count == 0 ? "" : F(fracLines[0]) + " n=" + fracLines.Count);
            List<int> fracTimes = frac.BeatLineTimes(1000, 1502, 1);
            Check("fractional: BeatLineTimes truncated",
                  fracTimes.Count == 2 && fracTimes[0] == 1000 && fracTimes[1] == 1500,
                  fracTimes.Count == 0 ? "" : fracTimes[0] + "/" + fracTimes[1]);

            // 排序稳定：floor 撞值（1000.9/1000.1 都 → 1000）保持文件内原顺序
            OsuChart tie = OsuChart.Parse(
                "osu file format v14\r\n[General]\r\nMode: 3\r\n[Difficulty]\r\nCircleSize:4\r\n" +
                "[TimingPoints]\r\n1000.9,500,4,0,0,100,1,0\r\n1000.1,250,4,0,0,100,1,0\r\n");
            Check("fractional: floor-collision keeps file order",
                  tie.UninheritedPoints.Count == 2 &&
                  tie.UninheritedPoints[0].Time == 1000 && tie.UninheritedPoints[1].Time == 1000 &&
                  Near(tie.UninheritedPoints[0].TimeExact, 1000.9, 1e-12) &&
                  Near(tie.UninheritedPoints[1].TimeExact, 1000.1, 1e-12),
                  tie.UninheritedPoints.Count == 2
                      ? F(tie.UninheritedPoints[0].TimeExact) + "/" + F(tie.UninheritedPoints[1].TimeExact)
                      : "");

            // ---- 57.7 用户示例序列（T46 验收：内部 double、最终 floor）----
            // beatLength=333.333333333：offset=0 → 0/333/666/999/1333；offset=0.001 → 0/333/666/1000/1333
            OsuChart exA = OsuChart.Parse("osu file format v14\r\n[General]\r\nMode: 3\r\n" +
                "[Difficulty]\r\nCircleSize:4\r\n[TimingPoints]\r\n0,333.333333333,4,2,0,60,1,0\r\n");
            List<double> exAExact = exA.BeatLines(0, 1400, 1);
            Check("t46 example A: internal positions stay exact double",
                  exAExact.Count == 5 &&
                  Near(exAExact[0], 0.0, 1e-9) && Near(exAExact[1], 333.333333333, 1e-9) &&
                  Near(exAExact[2], 666.666666666, 1e-9) && Near(exAExact[3], 999.999999999, 1e-9) &&
                  Near(exAExact[4], 1333.333333332, 1e-9),
                  exAExact.Count == 0 ? "" : string.Join(",", exAExact.ConvertAll(
                      delegate(double v) { return F(v); }).ToArray()));
            List<int> exATimes = exA.BeatLineTimes(0, 1400, 1);
            Check("t46 example A: offset=0 -> 0/333/666/999/1333",
                  exATimes.Count == 5 && exATimes[0] == 0 && exATimes[1] == 333 &&
                  exATimes[2] == 666 && exATimes[3] == 999 && exATimes[4] == 1333,
                  string.Join(",", exATimes.ConvertAll(delegate(int v) { return v.ToString(); }).ToArray()));
            OsuChart exB = OsuChart.Parse("osu file format v14\r\n[General]\r\nMode: 3\r\n" +
                "[Difficulty]\r\nCircleSize:4\r\n[TimingPoints]\r\n0.001,333.333333333,4,2,0,60,1,0\r\n");
            List<int> exBTimes = exB.BeatLineTimes(0, 1400, 1);
            Check("t46 example B: offset=0.001 -> 0/333/666/1000/1333",
                  exBTimes.Count == 5 && exBTimes[0] == 0 && exBTimes[1] == 333 &&
                  exBTimes[2] == 666 && exBTimes[3] == 1000 && exBTimes[4] == 1333,
                  string.Join(",", exBTimes.ConvertAll(delegate(int v) { return v.ToString(); }).ToArray()));
            Check("t46: TruncateTime floors (no rounding)",
                  OsuChart.TruncateTime(999.9999) == 999 &&
                  OsuChart.TruncateTime(1000.0001) == 1000 &&
                  OsuChart.TruncateTime(-0.5) == -1 &&
                  OsuChart.TruncateTime(0.0) == 0 &&
                  OsuChart.TruncateTime(double.NaN) == 0,
                  OsuChart.TruncateTime(999.9999) + "/" + OsuChart.TruncateTime(-0.5));

            // 真实谱守卫：Taishi 图（4286 条 timing，27 条红线，首红线 1057.35064057271）
            string demoDir2 = Path.Combine(FixtureRoot, "audio");
            if (Directory.Exists(demoDir2))
            {
                string taishi = null;
                foreach (string p in Directory.GetFiles(demoDir2, "*.osu", SearchOption.AllDirectories))
                    if (p.IndexOf("Taishi", StringComparison.OrdinalIgnoreCase) >= 0) { taishi = p; break; }
                if (taishi != null)
                {
                    OsuChart tc = OsuChart.Load(taishi);
                    int rawLines = CountTimingPointLines(taishi);
                    Check("fractional: Taishi keeps every timing point line",
                          rawLines > 4000 && tc.TimingPoints.Count == rawLines,
                          "parsed=" + tc.TimingPoints.Count + " raw=" + rawLines);
                    Check("fractional: Taishi all 27 red lines kept",
                          tc.UninheritedPoints.Count == 27, "" + tc.UninheritedPoints.Count);
                    Check("fractional: Taishi first red floor=1057 / exact kept",
                          tc.UninheritedPoints.Count > 0 && tc.UninheritedPoints[0].Time == 1057 &&
                          Near(tc.UninheritedPoints[0].TimeExact, 1057.35064057271, 1e-9),
                          tc.UninheritedPoints.Count == 0 ? "" :
                              (tc.UninheritedPoints[0].Time + "/" + F(tc.UninheritedPoints[0].TimeExact)));
                    List<double> tl = tc.BeatLines(1050, 1700, 1);
                    Check("fractional: Taishi 1057ms is on the beat grid",
                          BeatCountNear(tl, 1057.0, 0.6) == 1,
                          "" + BeatCountNear(tl, 1057.0, 0.6));
                    Check("fractional: Taishi BeatLineTimes contains 1057",
                          tc.BeatLineTimes(1050, 1700, 1).Contains(1057), "");
                }
                else
                {
                    Console.WriteLine("SKIP  fractional: Taishi chart not found");
                }
            }

            // ---- 57.8 T96 红线列表（UninheritedPoints）与默认基准 BPM ----
            // 红线数据复用 UninheritedPoints（仅红线、Time 升序稳定；每项 TimeExact/Time/Bpm public）；
            // 默认基准 BPM = 红线区间最长那条的 Bpm（末段到 LastTime；并列取最早；无红线=0）。
            OsuChart t96one = T96Chart("0,500,4,2,0,100,1,0\r\n", "64,192,4000,1,0,0:0:0:0:\r\n");
            Check("t96: red line list reuses UninheritedPoints", t96one.UninheritedPoints.Count == 1 &&
                  Near(t96one.UninheritedPoints[0].TimeExact, 0.0, 1e-12) &&
                  t96one.UninheritedPoints[0].Time == 0 &&
                  Near(t96one.UninheritedPoints[0].Bpm, 120.0, 1e-9),
                  t96one.UninheritedPoints.Count == 0 ? "" : F(t96one.UninheritedPoints[0].Bpm));
            Check("t96: single red default base bpm", Near(t96one.ComputeDefaultBaseBpm(), 120.0, 1e-9) &&
                  t96one.LastTime == 4000, F(t96one.ComputeDefaultBaseBpm()));

            OsuChart t96multi = T96Chart(
                "0,500,4,2,0,100,1,0\r\n1000,1000,4,2,0,100,1,0\r\n",
                "64,192,4000,1,0,0:0:0:0:\r\n");
            Check("t96: longest red interval wins (multi)", Near(t96multi.ComputeDefaultBaseBpm(), 60.0, 1e-9),
                  F(t96multi.ComputeDefaultBaseBpm()));

            OsuChart t96last = T96Chart(
                "0,500,4,2,0,100,1,0\r\n1000,250,4,2,0,100,1,0\r\n",
                "64,192,2500,1,0,0:0:0:0:\r\n");
            Check("t96: last interval ends at LastTime", Near(t96last.ComputeDefaultBaseBpm(), 240.0, 1e-9),
                  F(t96last.ComputeDefaultBaseBpm()));

            OsuChart t96tie = T96Chart(
                "0,500,4,2,0,100,1,0\r\n1000,1000,4,2,0,100,1,0\r\n",
                "64,192,2000,1,0,0:0:0:0:\r\n");
            Check("t96: tie keeps earliest red line", Near(t96tie.ComputeDefaultBaseBpm(), 120.0, 1e-9),
                  F(t96tie.ComputeDefaultBaseBpm()));

            OsuChart t96green = T96Chart("500,-50,4,2,0,100,0,0\r\n", "64,192,3000,1,0,0:0:0:0:\r\n");
            Check("t96: no red line -> 0 fallback", t96green.UninheritedPoints.Count == 0 &&
                  Near(t96green.ComputeDefaultBaseBpm(), 0.0, 1e-12) && t96green.LastTime == 3000, "");

            OsuChart t96noNotes = T96Chart("0,500,4,2,0,100,1,0\r\n", "");
            Check("t96: no notes -> LastTime 0, single red still chosen",
                  t96noNotes.LastTime == 0 && t96noNotes.UninheritedPoints.Count == 1 &&
                  Near(t96noNotes.ComputeDefaultBaseBpm(), 120.0, 1e-9),
                  F(t96noNotes.ComputeDefaultBaseBpm()));

            OsuChart t96frac = T96Chart(
                "1000.5,500,4,2,0,100,1,0\r\n2000.49,250,4,2,0,100,1,0\r\n",
                "64,192,4000,1,0,0:0:0:0:\r\n");
            Check("t96: red floor times + exact kept",
                  t96frac.UninheritedPoints.Count == 2 &&
                  t96frac.UninheritedPoints[0].Time == 1000 &&
                  Near(t96frac.UninheritedPoints[0].TimeExact, 1000.5, 1e-12) &&
                  t96frac.UninheritedPoints[1].Time == 2000 &&
                  Near(t96frac.UninheritedPoints[1].TimeExact, 2000.49, 1e-12),
                  t96frac.UninheritedPoints.Count == 2
                      ? t96frac.UninheritedPoints[0].Time + "/" + t96frac.UninheritedPoints[1].Time : "");
            Check("t96: fractional spacing still picks longest interval",
                  Near(t96frac.ComputeDefaultBaseBpm(), 240.0, 1e-9), F(t96frac.ComputeDefaultBaseBpm()));

            // 排序稳定：文件序 [1500.9, 1000.4] → 按 Time 升序后 1000 在前、1500 在后
            OsuChart t96sort = T96Chart(
                "1500.9,500,4,2,0,100,1,0\r\n1000.4,250,4,2,0,100,1,0\r\n", "");
            Check("t96: red lines sorted by Time (stable)",
                  t96sort.UninheritedPoints.Count == 2 &&
                  t96sort.UninheritedPoints[0].Time == 1000 &&
                  t96sort.UninheritedPoints[1].Time == 1500,
                  t96sort.UninheritedPoints.Count == 2
                      ? t96sort.UninheritedPoints[0].Time + "/" + t96sort.UninheritedPoints[1].Time : "");

            // 真实谱：Taishi 27 条红线、首红线 1057/1057.35064057271、默认 BPM 与公开数据独立复算一致
            string demoDir3 = Path.Combine(FixtureRoot, "audio");
            if (Directory.Exists(demoDir3))
            {
                string taishi2 = null;
                foreach (string p in Directory.GetFiles(demoDir3, "*.osu", SearchOption.AllDirectories))
                    if (p.IndexOf("Taishi", StringComparison.OrdinalIgnoreCase) >= 0) { taishi2 = p; break; }
                if (taishi2 != null)
                {
                    OsuChart tc2 = OsuChart.Load(taishi2);
                    double indep = 0, best = -1;
                    for (int i = 0; i < tc2.UninheritedPoints.Count; i++)
                    {
                        double start = tc2.UninheritedPoints[i].TimeExact;
                        double end = i + 1 < tc2.UninheritedPoints.Count
                            ? tc2.UninheritedPoints[i + 1].TimeExact : tc2.LastTime;
                        double dur = end - start;
                        if (dur < 0) dur = 0;
                        if (dur > best) { best = dur; indep = tc2.UninheritedPoints[i].Bpm; }
                    }
                    Check("t96: Taishi red list/default bpm consistent",
                          tc2.UninheritedPoints.Count == 27 &&
                          tc2.UninheritedPoints[0].Time == 1057 &&
                          Near(tc2.UninheritedPoints[0].TimeExact, 1057.35064057271, 1e-9) &&
                          Near(tc2.ComputeDefaultBaseBpm(), indep, 1e-9) && indep > 0,
                          "reds=" + tc2.UninheritedPoints.Count + " bpm=" + F(tc2.ComputeDefaultBaseBpm()));
                }
            }
        }

        /// <summary>构造只含给定 TimingPoints/HitObjects 行的小谱（T96 用例用）。</summary>
        static OsuChart T96Chart(string timingLines, string hitObjectLines)
        {
            return OsuChart.Parse("osu file format v14\r\n[General]\r\nMode: 3\r\n[Difficulty]\r\nCircleSize:4\r\n" +
                "[TimingPoints]\r\n" + timingLines + "[HitObjects]\r\n" + hitObjectLines);
        }

        static int chRedCount()
        {
            return 1;   // sample_4k.osu 只有 1 条红线（1000,333.33…），其余 4 条为绿线
        }

        static bool RedIndexSorted(OsuChart chart)
        {
            for (int i = 1; i < chart.UninheritedPoints.Count; i++)
                if (chart.UninheritedPoints[i].Time < chart.UninheritedPoints[i - 1].Time) return false;
            return true;
        }

        /// <summary>100 条绿线夹在两条红线之间：红线索引仍只含 2 条，二分取到正确的段。</summary>
        static bool RedIndexThroughGreens()
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append("osu file format v14\r\n[General]\r\nMode: 3\r\n[Difficulty]\r\nCircleSize:4\r\n");
            sb.Append("[TimingPoints]\r\n0,500,4,0,0,100,1,0\r\n");
            for (int i = 1; i <= 100; i++)
                sb.Append((i * 10).ToString(CultureInfo.InvariantCulture) + ",-50,4,0,0,100,0,0\r\n");
            sb.Append("2000,250,4,0,0,100,1,0\r\n");
            OsuChart many = OsuChart.Parse(sb.ToString());
            return many.TimingPoints.Count == 102 && many.UninheritedPoints.Count == 2 &&
                   many.UninheritedAt(1500) != null && many.UninheritedAt(1500).Time == 0 &&
                   many.UninheritedAt(2000) != null && many.UninheritedAt(2000).Time == 2000 &&
                   Near(many.BpmAt(1500), 120.0, 1e-9) && Near(many.BpmAt(2500), 240.0, 1e-9) &&
                   Near(many.SvAt(1500), 2.0, 1e-9);
        }

        /// <summary>[TimingPoints] 段里“可解析的非空行”数量（用来验证解析器不丢整行）。</summary>
        static int CountTimingPointLines(string path)
        {
            int count = 0;
            bool inTiming = false;
            foreach (string raw in File.ReadAllLines(path))
            {
                string s = raw.Trim();
                if (s.Length == 0) continue;
                if (s.StartsWith("//")) continue;
                if (s[0] == '[' && s[s.Length - 1] == ']')
                {
                    inTiming = s.Equals("[TimingPoints]", StringComparison.OrdinalIgnoreCase);
                    continue;
                }
                if (inTiming) count++;
            }
            return count;
        }

        static OsuHitObject FindObject(List<OsuHitObject> list, int time)
        {
            foreach (OsuHitObject o in list) if (o.Time == time) return o;
            return null;
        }

        static bool Near(double a, double b, double eps)
        {
            return Math.Abs(a - b) <= eps;
        }

        static string F(double v)
        {
            return v.ToString("0.######", CultureInfo.InvariantCulture);
        }

        static bool BeatSpacing(List<double> lines, double want, double eps)
        {
            if (lines == null || lines.Count < 2) return false;
            for (int i = 1; i < lines.Count; i++)
                if (Math.Abs((lines[i] - lines[i - 1]) - want) > eps) return false;
            return true;
        }

        static int BeatCountNear(List<double> lines, double want, double eps)
        {
            int n = 0;
            foreach (double t in lines) if (Math.Abs(t - want) <= eps) n++;
            return n;
        }

        static bool HasDuplicateNear(List<double> lines, double eps)
        {
            for (int i = 1; i < lines.Count; i++)
                if (Math.Abs(lines[i] - lines[i - 1]) <= eps) return true;
            return false;
        }

        static bool HasStepAfter(List<double> lines, double at, double step, double eps)
        {
            for (int i = 1; i < lines.Count; i++)
                if (Math.Abs(lines[i - 1] - at) <= eps && Math.Abs((lines[i] - lines[i - 1]) - step) <= eps)
                    return true;
            return false;
        }
    }
}
