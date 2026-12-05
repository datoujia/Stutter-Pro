using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace StutterPro
{
    internal struct NoteEditValue
    {
        internal OsuHitObject Original;
        internal OsuHitObject Template;
        internal string RawLine;
        internal int SourceKeys;
        internal int Lane, Start, End;
        internal bool Hold, Remove, SelectAdded;
    }

    internal static class NoteChartEdit
    {
        struct SourceLine
        {
            internal string Content, Ending;
        }

        struct Occupied
        {
            internal int Lane, Start, End;
            internal bool Changed;
        }

        internal static bool TryApply(OsuChart chart, IList<NoteEditValue> edits, HashSet<OsuHitObject> selected,
            out string text, out HashSet<int> newSelection, out string error)
        {
            text = null;
            newSelection = new HashSet<int>();
            error = "";
            if (chart == null || chart.Mode != 3 || chart.SourceText == null || edits.Count == 0)
            { error = L.T("当前谱面没有可编辑的 Note 数据", "This beatmap has no editable notes"); return false; }

            var changes = new Dictionary<OsuHitObject, NoteEditValue>();
            var additions = new List<NoteEditValue>();
            foreach (NoteEditValue edit in edits)
            {
                if (!edit.Remove && (edit.Lane < 0 || edit.Lane >= chart.Keys || edit.Start < 0
                    || (edit.Hold ? edit.End <= edit.Start : edit.End != edit.Start)))
                { error = L.T("Note 的轨道或时间无效，LN 结束时间须晚于开始时间", "Invalid note column or time. An LN must end after its head."); return false; }
                if (edit.Original == null) additions.Add(edit);
                else if (changes.ContainsKey(edit.Original)) { error = L.T("Note 编辑目标重复", "Duplicate note edit target"); return false; }
                else changes.Add(edit.Original, edit);
            }

            var byLine = new Dictionary<int, NoteEditValue>();
            var selectionLines = new HashSet<int>();
            var occupied = new List<Occupied>(chart.HitObjects.Count + additions.Count);
            foreach (OsuHitObject note in chart.HitObjects)
            {
                if (selected.Contains(note)) selectionLines.Add(note.SourceLineIndex);
                NoteEditValue edit;
                if (changes.TryGetValue(note, out edit))
                {
                    byLine.Add(note.SourceLineIndex, edit);
                    if (!edit.Remove) AddOccupied(occupied, edit);
                }
                else occupied.Add(new Occupied { Lane = note.Column, Start = note.Time, End = note.EndTime });
            }
            if (byLine.Count != changes.Count || byLine.ContainsKey(-1))
            { error = L.T("Note 编辑目标已变化", "The target note has changed"); return false; }
            foreach (NoteEditValue edit in additions) AddOccupied(occupied, edit);
            if (!ValidateOccupancy(occupied)) { error = L.T("同一轨道的 Note 或 LN 时间重叠", "Overlapping notes or LNs in the same column"); return false; }

            List<SourceLine> lines = SplitLines(chart.SourceText);
            string newline = "\r\n";
            foreach (SourceLine line in lines)
                if (line.Ending.Length != 0) { newline = line.Ending; break; }
            int insertion = HitObjectsEnd(lines);
            int nextIndex = 0;
            var builder = new StringBuilder(chart.SourceText.Length + additions.Count * 32);
            for (int i = 0; i <= lines.Count; i++)
            {
                if (additions.Count > 0 && (i == insertion || (i == lines.Count && insertion < 0)))
                {
                    if (builder.Length > 0 && builder[builder.Length - 1] != '\n' && builder[builder.Length - 1] != '\r')
                        builder.Append(newline);
                    if (insertion < 0) { builder.Append("[HitObjects]").Append(newline); nextIndex++; }
                    foreach (NoteEditValue edit in additions)
                    {
                        string added = NewLine(edit, chart.Keys);
                        if (edit.Template != null && !TryRewrite(edit.RawLine, edit, chart.Keys, out added))
                        { error = L.T("无法保全粘贴 Note 的采样字段", "Could not preserve the pasted note's hitsamples"); return false; }
                        if (edit.SelectAdded) newSelection.Add(nextIndex);
                        builder.Append(added).Append(newline);
                        nextIndex++;
                    }
                }
                if (i == lines.Count) break;
                SourceLine line = lines[i];
                NoteEditValue change;
                if (byLine.TryGetValue(i, out change))
                {
                    if (change.Remove) continue;
                    string replaced;
                    if (!TryRewrite(line.Content, change, chart.Keys, out replaced))
                    { error = L.T("无法保全原 Note 的采样字段", "Could not preserve the original note's hitsamples"); return false; }
                    line.Content = replaced;
                }
                if (selectionLines.Contains(i)) newSelection.Add(nextIndex);
                builder.Append(line.Content).Append(line.Ending);
                nextIndex++;
            }
            text = builder.ToString();
            return true;
        }

        static void AddOccupied(List<Occupied> occupied, NoteEditValue edit)
        {
            occupied.Add(new Occupied { Lane = edit.Lane, Start = edit.Start, End = edit.End, Changed = true });
        }

        static bool ValidateOccupancy(List<Occupied> intervals)
        {
            intervals.Sort(delegate(Occupied a, Occupied b)
            {
                int lane = a.Lane.CompareTo(b.Lane);
                return lane != 0 ? lane : a.Start.CompareTo(b.Start);
            });
            int currentLane = -1;
            long maxEnd = long.MinValue, changedEnd = long.MinValue;
            foreach (Occupied item in intervals)
            {
                if (item.Lane != currentLane)
                {
                    currentLane = item.Lane;
                    maxEnd = changedEnd = long.MinValue;
                }
                if ((item.Changed ? maxEnd : changedEnd) >= item.Start) return false;
                maxEnd = Math.Max(maxEnd, item.End);
                if (item.Changed) changedEnd = Math.Max(changedEnd, item.End);
            }
            return true;
        }

        static List<SourceLine> SplitLines(string text)
        {
            var lines = new List<SourceLine>();
            for (int start = 0; start < text.Length; )
            {
                int end = start;
                while (end < text.Length && text[end] != '\n' && text[end] != '\r') end++;
                int next = end;
                if (next < text.Length)
                {
                    next++;
                    if (text[end] == '\r' && next < text.Length && text[next] == '\n') next++;
                }
                lines.Add(new SourceLine { Content = text.Substring(start, end - start), Ending = text.Substring(end, next - end) });
                start = next;
            }
            return lines;
        }

        static int HitObjectsEnd(List<SourceLine> lines)
        {
            bool found = false;
            for (int i = 0; i < lines.Count; i++)
            {
                string text = lines[i].Content.Trim();
                if (text.Length < 2 || text[0] != '[' || text[text.Length - 1] != ']') continue;
                if (found) return i;
                found = string.Equals(text.Substring(1, text.Length - 2).Trim(), "HitObjects", StringComparison.OrdinalIgnoreCase);
            }
            return found ? lines.Count : -1;
        }

        internal static bool TryRewrite(string line, NoteEditValue edit, int keys, out string changed)
        {
            changed = line;
            if (line == null) return false;
            OsuHitObject original = edit.Original ?? edit.Template;
            string[] fields = line.Split(',');
            if (fields.Length < 5 || (edit.Hold && fields.Length < 6)) return false;
            if (edit.Lane != original.Column || (edit.Template != null && edit.SourceKeys != keys)) fields[0] = NumberLike(fields[0], LaneX(edit.Lane, keys));
            if (edit.Start != original.Time) fields[2] = NumberLike(fields[2], edit.Start);
            if (edit.Hold && edit.End != original.EndTime)
            {
                int separator = fields[5].IndexOf(':');
                fields[5] = separator < 0 ? NumberLike(fields[5], edit.End)
                    : NumberLike(fields[5].Substring(0, separator), edit.End) + fields[5].Substring(separator);
            }
            changed = string.Join(",", fields);
            return true;
        }

        static string NumberLike(string field, int value)
        {
            int left = 0, right = field.Length;
            while (left < right && char.IsWhiteSpace(field[left])) left++;
            while (right > left && char.IsWhiteSpace(field[right - 1])) right--;
            return field.Substring(0, left) + value.ToString(CultureInfo.InvariantCulture) + field.Substring(right);
        }

        static int LaneX(int lane, int keys) { return (2 * lane + 1) * 512 / (2 * keys); }

        static string NewLine(NoteEditValue edit, int keys)
        {
            string prefix = LaneX(edit.Lane, keys).ToString(CultureInfo.InvariantCulture) + ",192,"
                + edit.Start.ToString(CultureInfo.InvariantCulture);
            return edit.Hold ? prefix + ",128,0," + edit.End.ToString(CultureInfo.InvariantCulture) + ":0:0:0:0:"
                : prefix + ",1,0,0:0:0:0:";
        }
    }
}
