using System;
using System.Collections.Generic;
using System.Linq;

namespace StutterPro
{
    internal static class BeatmapChangeSummary
    {
        sealed class Row
        {
            internal string Kind, Text;
            internal int Lane;
            internal double Time;
        }

        static IEnumerable<Row> Rows(OsuChart chart, bool notes)
        {
            string[] lines = chart.SourceText.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            if (notes)
                foreach (var note in chart.HitObjects)
                    yield return new Row { Kind = note.IsHold ? "LN" : "Note", Time = note.Time, Lane = note.Column,
                        Text = lines[note.SourceLineIndex].Trim() };
            else
                foreach (var point in chart.TimingPoints)
                    yield return new Row { Kind = point.Uninherited ? L.T("红线", "Red lines") : L.T("绿线", "Green lines"), Time = point.TimeExact,
                        Text = lines[point.SourceLineIndex].Trim() };
        }

        internal static string Describe(OsuChart before, OsuChart after, bool notes)
        {
            var beforeRows = Rows(before, notes).ToList();
            var afterRows = Rows(after, notes).ToList();
            var result = new List<string>();
            foreach (string kind in notes ? new[] { "Note", "LN" } : new[] { L.T("红线", "Red lines"), L.T("绿线", "Green lines") })
            {
                // Files have no stable object IDs. Compare exact rows first, then pair the
                // remaining rows at the same start/lane. Moving an object is a removal + addition.
                var old = beforeRows.Where(r => r.Kind == kind).ToLookup(r => Tuple.Create(r.Time, r.Lane), r => r.Text);
                var next = afterRows.Where(r => r.Kind == kind).ToLookup(r => Tuple.Create(r.Time, r.Lane), r => r.Text);
                int added = 0, removed = 0, changed = 0;
                foreach (var key in old.Select(g => g.Key).Union(next.Select(g => g.Key)))
                {
                    var a = old[key]; var b = next[key];
                    if (a.SequenceEqual(b)) continue;
                    var counts = new Dictionary<string, int>(StringComparer.Ordinal);
                    foreach (string row in a) { int n; counts.TryGetValue(row, out n); counts[row] = n+1; }
                    int unmatched = 0;
                    foreach (string row in b)
                    {
                        int n;
                        if (counts.TryGetValue(row, out n) && n > 0) counts[row] = n-1;
                        else unmatched++;
                    }
                    int missing = counts.Values.Sum(), edits = Math.Min(missing, unmatched);
                    changed += edits;
                    removed += missing-edits;
                    added += unmatched-edits;
                }
                result.Add(kind + L.T("　新增 ", "   Added: ") + added + L.T("　移除 ", "   Removed: ") + removed + L.T("　修改 ", "   Changed: ") + changed);
            }
            if (!notes)
            {
                var sameTime = afterRows.ToLookup(r => r.Time, r => r.Text);
                int reordered = beforeRows.GroupBy(r => r.Time, r => r.Text).Count(g =>
                {
                    if (g.Count() < 2) return false;
                    var other = sameTime[g.Key];
                    return g.Count() == other.Count() && !g.SequenceEqual(other) &&
                        g.OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(other.OrderBy(x => x, StringComparer.Ordinal));
                });
                if (reordered > 0) result.Add(L.T("同刻记录换序　", "Reordered at the same offset: ") + reordered + L.T(" 处", " location(s)"));
            }
            result.Add(notes ? L.T("移动起点或换轨计为一次移除和一次新增。", "Moving a note to a new time or column counts as one removal and one addition.") : L.T("移动 Offset 计为一次移除和一次新增。", "Moving a timing point to a new offset counts as one removal and one addition."));
            return string.Join("\n", result);
        }
    }
}
