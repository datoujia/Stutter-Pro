using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace StutterPro
{
    // Keep the original row to preserve extension fields and exact numeric spellings.
    sealed class RedLineEdit
    {
        internal readonly OsuTimingPoint Source;
        internal double Offset, BeatLength;
        internal int Meter, SampleSet, SampleIndex, Volume, Effects;
        internal double Bpm { get { return 60000 / BeatLength; } }

        internal string DisplayBpm { get { return Bpm.ToString("G10", CultureInfo.InvariantCulture); } }

        internal RedLineEdit(OsuTimingPoint source, double at)
        {
            Source = source;
            Offset = source == null ? at : source.TimeExact;
            BeatLength = source == null ? 500 : source.BeatLength;
            Meter = source == null ? 4 : source.Meter;
            SampleSet = source == null ? 0 : source.SampleSet;
            SampleIndex = source == null ? 0 : source.SampleIndex;
            Volume = source == null ? 100 : source.Volume;
            Effects = source == null ? 0 : source.Effects;
        }

        internal bool Unchanged
        {
            get { return Source != null && Source.TimeExact == Offset && Source.BeatLength == BeatLength
                    && Source.Meter == Meter && Source.SampleSet == SampleSet && Source.SampleIndex == SampleIndex && Source.Volume == Volume
                    && Source.Effects == Effects; }
        }

        internal static string Number(double value) { return value.ToString("R", CultureInfo.InvariantCulture); }

        internal bool TrySet(string bpmText, string offsetText, string meterText, int sample,
            string volumeText, bool kiai, bool barline, out string error)
        {
            double bpm, offset;
            int meter, volume;
            var culture = CultureInfo.InvariantCulture;
            if (!double.TryParse(bpmText, NumberStyles.Float, culture, out bpm) || !(bpm > 0)
                || double.IsInfinity(bpm) || double.IsInfinity(60000 / bpm))
            { error = L.T("请输入有效的正数 BPM", "Enter a valid positive BPM."); return false; }
            if (!double.TryParse(offsetText, NumberStyles.Float, culture, out offset)
                || !(offset >= int.MinValue && offset < (double)int.MaxValue + 1))
            { error = L.T("请输入有效的毫秒偏移", "Enter a valid offset in milliseconds."); return false; }
            if (!int.TryParse(meterText, NumberStyles.Integer, culture, out meter) || meter < 1)
            { error = L.T("每小节拍数须为正整数", "Beats per measure must be a positive integer."); return false; }
            if (!int.TryParse(volumeText, NumberStyles.Integer, culture, out volume) || volume < 0 || volume > 100)
            { error = L.T("音量须为 0 到 100 的整数", "Volume must be a whole number from 0 to 100."); return false; }
            if ((sample < 0 || sample > 3) && (Source == null || sample != Source.SampleSet))
            { error = L.T("请选择样本组", "Select a sample set."); return false; }
            if (bpmText.Trim() != DisplayBpm && bpm != Bpm) BeatLength = 60000 / bpm;
            Offset = offset;
            Meter = meter;
            Volume = volume;
            SampleSet = sample;
            Effects = (Effects & ~9) | (kiai ? 1 : 0) | (barline ? 0 : 8);
            error = "";
            return true;
        }

        internal string ToRow(string original)
        {
            if (Unchanged) return original;
            string[] fields = original == null ? new string[8] : original.Split(',');
            int count = fields.Length;
            if (count < 8) Array.Resize(ref fields, 8);
            if (Source == null || Offset != Source.TimeExact) fields[0] = Number(Offset);
            if (Source == null || BeatLength != Source.BeatLength) fields[1] = Number(BeatLength);
            if (Source == null || count <= 2 || Meter != Source.Meter) fields[2] = Number(Meter);
            if (Source == null || count <= 3 || SampleSet != Source.SampleSet) fields[3] = Number(SampleSet);
            if (Source == null || count <= 4 || SampleIndex != Source.SampleIndex) fields[4] = Number(SampleIndex);
            if (Source == null || count <= 5 || Volume != Source.Volume) fields[5] = Number(Volume);
            if (Source == null || count <= 6) fields[6] = "1";
            if (Source == null || count <= 7 || Effects != Source.Effects) fields[7] = Number(Effects);
            return string.Join(",", fields);
        }

        internal string[] TimingCells()
        {
            return FormatTimingCells(Offset, Bpm, true, Meter, SampleSet, SampleIndex, Volume, Effects);
        }

        internal static string[] FormatTimingCells(double offset, double speed, bool red, int meter,
            int sampleSet, int sampleIndex, int volume, int effects)
        {
            long millis = OsuChart.TruncateTime(offset);
            long abs = Math.Abs(millis);
            string time = (millis < 0 ? "-" : "") + (abs / 60000).ToString("00", CultureInfo.InvariantCulture)
                + ":" + (abs / 1000 % 60).ToString("00", CultureInfo.InvariantCulture)
                + ":" + (abs % 1000).ToString("000", CultureInfo.InvariantCulture);
            string group = sampleSet == 0 ? "Default" : sampleSet == 1 ? "N" : sampleSet == 2 ? "S"
                : sampleSet == 3 ? "D" : Number(sampleSet);
            string index = sampleIndex == 0 ? "D" : "C" + Number(sampleIndex);
            return new[] { time, speed.ToString("0.000", CultureInfo.InvariantCulture) + (red ? "" : "×"),
                Number(meter) + "/4", group + ":" + index, Number(volume) + "%", (effects & 1) == 0 ? "" : "☆" };
        }

    }

    internal static partial class OsuBeatmapExport
    {
        internal static string EditRedLines(OsuChart chart, IList<RedLineEdit> reds)
        {
            bool structureChanged = reds.Count != chart.UninheritedPoints.Count;
            bool changed = structureChanged;
            foreach (RedLineEdit red in reds)
            {
                structureChanged |= red.Source == null || red.Offset != red.Source.TimeExact;
                changed |= !red.Unchanged;
            }
            if (!changed) return chart.SourceText;
            var lines = ReadLines(chart.SourceText);
            if (structureChanged) RebuildRedLineRows(chart, reds, lines);
            else
            {
                // Keep interleaved greens, comments and original line endings in place for field edits.
                foreach (RedLineEdit red in reds)
                {
                    if (red.Unchanged) continue;
                    RawLine line = lines[red.Source.SourceLineIndex];
                    line.Text = red.ToRow(line.Text);
                }
            }
            var result = new StringBuilder(chart.SourceText.Length);
            foreach (RawLine line in lines) result.Append(line.Text).Append(line.Ending);
            return result.ToString();
        }

        static void RebuildRedLineRows(OsuChart chart, IList<RedLineEdit> reds, List<RawLine> lines)
        {
            var indices = new List<int>();
            var rows = new List<TimingRow>();
            foreach (OsuTimingPoint point in chart.TimingPoints)
            {
                indices.Add(point.SourceLineIndex);
                if (!point.Uninherited) rows.Add(new TimingRow(point.TimeExact, false,
                    point.SourceLineIndex, lines[point.SourceLineIndex].Text));
            }
            int order = lines.Count;
            foreach (RedLineEdit red in reds)
            {
                int index = red.Source == null ? -1 : red.Source.SourceLineIndex;
                rows.Add(new TimingRow(red.Offset, true, index < 0 ? order++ : index,
                    red.ToRow(index < 0 ? null : lines[index].Text)));
            }
            WriteTimingRows(lines, indices, rows, PreferredNewline(lines));
        }
    }
}
