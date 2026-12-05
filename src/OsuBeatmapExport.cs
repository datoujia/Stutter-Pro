using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace StutterPro
{
    internal static partial class OsuBeatmapExport
    {
        internal static bool TryBuild(OsuChart chart, CompositeResult result, string difficulty,
            out string text, out SvGreenLineExportResult green, out string error)
        {
            text = null;
            green = null;
            error = "";
            if (chart == null || string.IsNullOrEmpty(chart.SourceText))
            { error = L.T("当前谱面缺少完整文本", "The complete beatmap text is unavailable"); return false; }
            if (difficulty != null && !IsValidDifficulty(difficulty))
            { error = L.T("新难度名称不能为空或包含控制字符", "Enter a difficulty name without control characters."); return false; }

            if (!TryBuildGreenLines(chart, result, out green, out error)) return false;

            List<RawLine> lines = ReadLines(chart.SourceText);
            string newline = PreferredNewline(lines);
            SortHitObjects(lines, chart.HitObjects);
            if (!ReplaceTimingPoints(lines, chart.TimingPoints, green.Lines, newline, out error)) return false;
            if (difficulty != null) SetDifficultyMetadata(lines, difficulty, newline);

            StringBuilder output = new StringBuilder(chart.SourceText.Length);
            foreach (RawLine line in lines) output.Append(line.Text).Append(line.Ending);
            text = output.ToString();
            return true;
        }

        internal static bool TryBuildTimingPreview(OsuChart chart, CompositeResult result,
            out List<TimingRow> rows, out string error)
        {
            rows = null;
            SvGreenLineExportResult green;
            if (!TryBuildGreenLines(chart, result, out green, out error)) return false;
            var output = new List<TimingRow>(chart.UninheritedPoints.Count + green.Lines.Count);
            foreach (OsuTimingPoint point in chart.UninheritedPoints)
                output.Add(new TimingRow(point));
            if (!TryAppendGreenTimingRows(green.Lines, output, out error)) return false;
            SortTimingRows(output);
            rows = output;
            return true;
        }

        internal static bool TryBuildGreenLines(OsuChart chart, CompositeResult result,
            out SvGreenLineExportResult green, out string error)
        {
            // 滤镜结果已携带每条绿线的字段；无滤镜时文件导出继续使用红线字段。
            OsuChart metadata = chart;
            if (result == null || !result.IsFiltered)
            {
                metadata = new OsuChart();
                metadata.TimingPoints.AddRange(chart.UninheritedPoints);
            }
            var options = new SvGreenLineExportOptions(SvGreenLineQuantization.ThreeDecimalHalfUp,
                SvGreenLineConflictPolicy.LastWinsWarn, true, SvGreenLineAnchorPolicy.ExactAnchor);
            return SvGreenLineExport.TryBuild(result, metadata, options, out green, out error);
        }

        internal static bool IsValidDifficulty(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            foreach (char ch in name)
                if (char.IsControl(ch)) return false;
            return true;
        }

        internal static string DifficultyFileName(OsuChart chart, string difficulty)
        {
            string name = chart.Artist + " - " + chart.Title + " (" + chart.Creator + ") [" + difficulty + "]";
            char[] invalid = Path.GetInvalidFileNameChars();
            var fileName = new StringBuilder(name.Length + 4);
            foreach (char ch in name) fileName.Append(Array.IndexOf(invalid, ch) >= 0 ? '_' : ch);
            return fileName.Append(".osu").ToString();
        }

        // The release uses the Framework file APIs. Leave room for the same-directory temp file.
        internal static bool FitsExportPath(string folder, string name)
        {
            if (string.IsNullOrEmpty(folder) || string.IsNullOrEmpty(name) || name.Length > 255) return false;
            int prefix = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar).Length + 1;
            return prefix + Math.Max(name.Length, 12) < 260;
        }

        internal static void WriteAtomic(string path, string text, bool overwrite, out string backup)
        {
            backup = null;
            string full = Path.GetFullPath(path);
            string directory = Path.GetDirectoryName(full);
            string temp = Path.Combine(directory, Path.ChangeExtension(Path.GetRandomFileName(), ".tmp"));
            bool tempCreated = false;
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    tempCreated = true;
                    byte[] bytes = new UTF8Encoding(false).GetBytes(text);
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
                if (!overwrite)
                {
                    File.Move(temp, full);
                    tempCreated = false;
                    return;
                }

                FileAttributes attrs = File.GetAttributes(full);
                if ((attrs & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.ReadOnly)) != 0)
                    throw new IOException(L.T("原谱面是目录、重解析点或只读文件", "The source is a directory, reparse point or read-only file"));
                string oldName = Path.GetFileName(full) + "." + Guid.NewGuid().ToString("N").Substring(0, 12) + ".bak";
                if (!FitsExportPath(directory, oldName)) oldName = Path.ChangeExtension(Path.GetRandomFileName(), ".bak");
                string oldPath = Path.Combine(directory, oldName);
                if (File.Exists(oldPath)) throw new IOException(L.T("备份文件已存在，请重试。", "A backup with this name already exists. Please try again."));
                try { File.Replace(temp, full, oldPath); }
                catch (IOException ex)
                {
                    // ReplaceFile 某些失败状态会先把目标移到备份。仅在目标不存在时复位。
                    if (!File.Exists(full) && File.Exists(oldPath))
                    {
                        try { File.Move(oldPath, full); }
                        catch (IOException restore)
                        { throw new IOException(L.T("覆盖失败，原谱内容保留在 ", "Overwrite failed. The original beatmap is at ") + oldPath + L.T("，恢复失败：", ". Recovery failed: ") + restore.Message, ex); }
                        catch (UnauthorizedAccessException restore)
                        { throw new IOException(L.T("覆盖失败，原谱内容保留在 ", "Overwrite failed. The original beatmap is at ") + oldPath + L.T("，恢复失败：", ". Recovery failed: ") + restore.Message, ex); }
                    }
                    throw;
                }
                tempCreated = false;
                backup = oldPath;
            }
            finally
            {
                if (tempCreated)
                {
                    try { File.Delete(temp); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }

        static void SortHitObjects(List<RawLine> lines, List<OsuHitObject> objects)
        {
            var ordered = new List<OsuHitObject>(objects);
            ordered.Sort(delegate(OsuHitObject a, OsuHitObject b)
            {
                int time = a.Time.CompareTo(b.Time);
                return time != 0 ? time : a.SourceLineIndex.CompareTo(b.SourceLineIndex);
            });
            var indices = new List<int>(ordered.Count);
            var contents = new List<string>(ordered.Count);
            foreach (OsuHitObject note in ordered)
            {
                int i = note.SourceLineIndex;
                if (i < 0 || i >= lines.Count) continue;
                indices.Add(i);
                contents.Add(lines[i].Text);
            }
            indices.Sort();
            for (int i = 0; i < indices.Count; i++) lines[indices[i]].Text = contents[i];
        }

        static bool ReplaceTimingPoints(List<RawLine> lines, List<OsuTimingPoint> original, IList<string> greens,
            string newline, out string error)
        {
            var originalRows = new List<int>(original.Count);
            var output = new List<TimingRow>(greens.Count);
            foreach (OsuTimingPoint point in original)
            {
                int index = point.SourceLineIndex;
                if (index < 0 || index >= lines.Count) continue;
                originalRows.Add(index);
                if (point.Uninherited) output.Add(new TimingRow(point));
            }
            if (!TryAppendGreenTimingRows(greens, output, out error)) return false;
            WriteTimingRows(lines, originalRows, output, newline);
            return true;
        }

        static bool TryAppendGreenTimingRows(IList<string> greens, List<TimingRow> rows, out string error)
        {
            error = "";
            for (int i = 0; i < greens.Count; i++)
            {
                string line = greens[i];
                int comma = line.IndexOf(',');
                double time;
                if (comma <= 0 || !double.TryParse(line.Substring(0, comma), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out time) || double.IsNaN(time) || double.IsInfinity(time))
                { error = L.T("生成绿线的时间无法写入谱面", "A generated green line has an invalid offset"); return false; }
                rows.Add(new TimingRow(time, false, i, line));
            }
            return true;
        }

        static void SortTimingRows(List<TimingRow> rows)
        {
            rows.Sort(delegate(TimingRow a, TimingRow b)
            {
                int time = a.Time.CompareTo(b.Time);
                if (time != 0) return time;
                if (a.Red != b.Red) return a.Red ? -1 : 1;
                return a.Order.CompareTo(b.Order);
            });
        }

        static void WriteTimingRows(List<RawLine> lines, List<int> originalRows, List<TimingRow> output, string newline)
        {
            SortTimingRows(output);
            var added = new List<RawLine>(output.Count);
            foreach (TimingRow row in output)
                added.Add(new RawLine(row.Original == null ? row.Text : lines[row.Order].Text, newline));
            int header = FindSection(lines, "TimingPoints");
            if (originalRows.Count == 0 && output.Count == 0) return;
            originalRows.Sort();
            int insert = originalRows.Count > 0 ? originalRows[0] : header + 1;
            if (header < 0)
            {
                insert = FindSection(lines, "HitObjects");
                if (insert < 0) insert = lines.Count;
                InsertLine(lines, insert++, "[TimingPoints]", newline);
            }
            // 一次扫描移除可解析的原时间点，保留段内的注释、空行和其它文本。
            int write = 0, next = 0;
            for (int read = 0; read < lines.Count; read++)
            {
                if (next < originalRows.Count && read == originalRows[next]) { next++; continue; }
                lines[write++] = lines[read];
            }
            lines.RemoveRange(write, lines.Count - write);
            if (output.Count > 0)
            {
                if (insert > 0 && lines[insert - 1].Ending.Length == 0) lines[insert - 1].Ending = newline;
                lines.InsertRange(insert, added);
            }
        }

        static void SetDifficultyMetadata(List<RawLine> lines, string difficulty, string newline)
        {
            int header = FindSection(lines, "Metadata");
            if (header < 0)
            {
                header = FindSection(lines, "Difficulty");
                if (header < 0) header = lines.Count;
                InsertLine(lines, header, "[Metadata]", newline);
            }
            bool version = false, id = false;
            int insert = header + 1;
            for (int i = header; i < lines.Count;)
            {
                if (!string.Equals(SectionName(lines[i].Text), "Metadata", StringComparison.OrdinalIgnoreCase))
                { i++; continue; }
                for (++i; i < lines.Count && SectionName(lines[i].Text) == null; i++)
                {
                    string line = lines[i].Text;
                    int colon = line.IndexOf(':');
                    if (colon < 0) continue;
                    string key = line.Substring(0, colon).Trim();
                    if (key.Equals("Version", StringComparison.OrdinalIgnoreCase))
                    { lines[i].Text = "Version:" + difficulty; version = true; }
                    else if (key.Equals("BeatmapID", StringComparison.OrdinalIgnoreCase))
                    { lines[i].Text = "BeatmapID:0"; id = true; }
                }
                insert = i;
            }
            if (!version) InsertLine(lines, insert++, "Version:" + difficulty, newline);
            if (!id) InsertLine(lines, insert, "BeatmapID:0", newline);
        }

        static int FindSection(List<RawLine> lines, string section)
        {
            for (int i = 0; i < lines.Count; i++)
                if (string.Equals(SectionName(lines[i].Text), section, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        static string SectionName(string text)
        {
            string trimmed = text.Trim();
            return trimmed.Length >= 2 && trimmed[0] == '[' && trimmed[trimmed.Length - 1] == ']'
                ? trimmed.Substring(1, trimmed.Length - 2).Trim() : null;
        }

        static void InsertLine(List<RawLine> lines, int index, string text, string newline)
        {
            if (index > 0 && lines[index - 1].Ending.Length == 0) lines[index - 1].Ending = newline;
            lines.Insert(index, new RawLine(text, newline));
        }

        static List<RawLine> ReadLines(string text)
        {
            var lines = new List<RawLine>();
            for (int start = 0; start < text.Length;)
            {
                int end = start;
                while (end < text.Length && text[end] != '\r' && text[end] != '\n') end++;
                int next = end;
                if (next < text.Length)
                {
                    next++;
                    if (text[end] == '\r' && next < text.Length && text[next] == '\n') next++;
                }
                lines.Add(new RawLine(text.Substring(start, end - start), text.Substring(end, next - end)));
                start = next;
            }
            return lines;
        }

        static string PreferredNewline(List<RawLine> lines)
        {
            foreach (RawLine line in lines)
                if (line.Ending.Length > 0) return line.Ending;
            return "\r\n";
        }

        sealed class RawLine
        {
            public string Text;
            public string Ending;
            public RawLine(string text, string ending) { Text = text; Ending = ending; }
        }

        internal struct TimingRow
        {
            public readonly double Time;
            public readonly bool Red;
            public readonly int Order;
            public readonly string Text;
            public readonly OsuTimingPoint Original;
            public TimingRow(double time, bool red, int order, string text)
            { Time = time; Red = red; Order = order; Text = text; Original = null; }
            public TimingRow(OsuTimingPoint point)
                : this(point.TimeExact, true, point.SourceLineIndex, null)
            { Original = point; }
        }
    }
}
