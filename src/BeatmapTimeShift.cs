using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace StutterPro
{
    internal static partial class OsuBeatmapExport
    {
        // Replace only time fields. Same-time point order, note samples, comments and line endings survive.
        internal static string ShiftChartTimes(OsuChart chart, decimal delta, BeatmapEditParts parts)
        {
            var lines = ReadLines(chart.SourceText);
            if ((parts & BeatmapEditParts.Timing) != 0)
            {
                foreach (var point in chart.TimingPoints)
                {
                    RawLine line = lines[point.SourceLineIndex];
                    int comma = line.Text.IndexOf(',');
                    decimal time;
                    if (comma < 0 || !decimal.TryParse(line.Text.Substring(0, comma), NumberStyles.Float,
                        CultureInfo.InvariantCulture, out time))
                        throw new InvalidDataException(L.T("时间点的原始 Offset 无法平移。", "Cannot shift the original offset of a timing point."));
                    decimal shifted = time + delta;
                    if (shifted < int.MinValue || shifted >= (decimal)int.MaxValue + 1)
                        throw new InvalidDataException(L.T("平移后的时间点超出可表示范围。", "The shifted timing point is outside the supported range."));
                    line.Text = shifted.ToString("G29", CultureInfo.InvariantCulture) + line.Text.Substring(comma);
                }
            }
            if ((parts & BeatmapEditParts.Notes) != 0)
            {
                if (decimal.Truncate(delta) != delta) throw new InvalidDataException(L.T("平移 Note 需要整数毫秒。", "Notes can only be shifted by whole milliseconds."));
                foreach (var note in chart.HitObjects)
                {
                    decimal start = note.Time + delta, end = note.EndTime + delta;
                    if (start < 0 || end > int.MaxValue) throw new InvalidDataException(L.T("平移后的 Note 时间超出范围。", "A shifted note is outside the supported range."));
                    var value = new NoteEditValue { Original = note, Lane = note.Column, Hold = note.IsHold,
                        Start = (int)start, End = (int)end };
                    var line = lines[note.SourceLineIndex];
                    if (!NoteChartEdit.TryRewrite(line.Text, value, chart.Keys, out line.Text))
                        throw new InvalidDataException(L.T("无法保留原谱的 Note 采样字段。", "Could not preserve the original hitsample fields."));
                }
            }
            var result = new StringBuilder(chart.SourceText.Length);
            foreach (var line in lines) result.Append(line.Text).Append(line.Ending);
            return result.ToString();
        }
    }

    partial class MainForm
    {
        internal bool TryShiftBeatmap(OsuChart expected, decimal offset, bool timing, bool notes, out string error)
        {
            error = "";
            if (!timing && !notes) { error = L.T("请至少勾选一项。", "Select at least one item to shift."); return false; }
            BeatmapDoc page = CurrentBeatmapDoc();
            if (expected == null || page == null || _beatmapPreview == null || !ReferenceEquals(expected, _beatmapPreview.Chart)
                || page.SvUnsupported || HasMappingEditor)
            { error = L.T("当前谱面不可编辑。", "The current beatmap cannot be edited."); return false; }
            if (offset == 0) return true;
            BeatmapEditParts parts = BeatmapEditParts.None;
            if (timing && expected.TimingPoints.Count != 0) parts |= BeatmapEditParts.Timing;
            if (notes && expected.HitObjects.Count != 0) parts |= BeatmapEditParts.Notes;
            try
            {
                string text = parts == BeatmapEditParts.None ? expected.SourceText : OsuBeatmapExport.ShiftChartTimes(expected, offset, parts);
                BeatmapDoc mapping = null;
                if (timing && (page.SvFilters.Count > 0 || page.SvLayers.Exists(layer => layer.Bars.Count > 0 || layer.Batches.Count > 0)))
                {
                    var candidate = page.Clone(page.Name);
                    ShiftMappingTimes(candidate, (double)offset);
                    if (!BeatmapEditCommit.TryCommitForEdit(Current, page, candidate, out mapping, out error)) return false;
                    parts |= BeatmapEditParts.Mapping;
                }
                return CommitChartParts(expected, text, parts, mapping, L.T("已整体平移", "Selection shifted"), out error);
            }
            catch (OverflowException) { error = L.T("平移后的时间超出可表示范围。", "The shifted time is outside the supported range."); return false; }
            catch (InvalidDataException ex) { error = ex.Message; return false; }
        }

        static void ShiftMappingTimes(BeatmapDoc page, double delta)
        {
            foreach (var layer in page.SvLayers)
            {
                foreach (var bar in layer.Bars) ShiftBarTimes(bar, delta);
                foreach (var batch in layer.Batches)
                {
                    batch.StartMs = ShiftMappingTime(batch.StartMs, delta, 0);
                    batch.EndMs = ShiftMappingTime(batch.EndMs, delta, 0);
                    foreach (var member in batch.Members) ShiftBarTimes(member, delta);
                }
            }
            for (int i = 0; i < page.SvFilters.Count; i++)
            {
                var filter = page.SvFilters[i];
                page.SvFilters[i] = new SvFilterData(filter.Id, ShiftMappingTime(filter.StartMs, delta, int.MinValue),
                    ShiftMappingTime(filter.EndMs, delta, int.MinValue), filter.Settings);
            }
        }

        static void ShiftBarTimes(SvBarData bar, double delta)
        {
            bar.StartMs = ShiftMappingTime(bar.StartMs, delta, 0);
            bar.EndMs = ShiftMappingTime(bar.EndMs, delta, 0);
        }

        static double ShiftMappingTime(double time, double delta, int minimum)
        {
            double shifted = time + delta;
            if (!(shifted >= minimum && shifted <= int.MaxValue))
                throw new InvalidDataException(minimum == 0 ? L.T("平移后的映射条超出时间范围（从 0 ms 起）。", "Shifted mappings cannot start before 0 ms or exceed the supported range.") : L.T("平移后的滤镜超出时间范围。", "A shifted filter is outside the supported time range."));
            return shifted;
        }
    }
}
