using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Windows.Forms;

namespace StutterPro
{
    internal interface INoteClipboard
    {
        bool TryWrite(string text, string payload, out string error);
        bool TryRead(out string text, out string payload, out string error);
    }

    sealed class SystemNoteClipboard : INoteClipboard
    {
        internal static readonly INoteClipboard Instance = new SystemNoteClipboard();
        const string Format = "StutterPro.NoteObjects.v1";

        public bool TryWrite(string text, string payload, out string error)
        {
            error = "";
            try
            {
                var data = new DataObject();
                data.SetData(DataFormats.UnicodeText, text);
                data.SetData(Format, payload);
                Clipboard.SetDataObject(data, true);
                ClipFormats.RaiseChanged();
                return true;
            }
            catch (Exception ex) { error = L.T("无法复制 Note：", "Could not copy notes: ") + ex.Message; return false; }
        }

        public bool TryRead(out string text, out string payload, out string error)
        {
            text = payload = error = "";
            try
            {
                IDataObject data = Clipboard.GetDataObject();
                if (data == null) { error = L.T("剪贴板中没有 Note", "No notes in the clipboard."); return false; }
                text = data.GetData(DataFormats.UnicodeText) as string ?? "";
                payload = data.GetData(Format, false) as string ?? "";
                return true;
            }
            catch (Exception ex) { error = L.T("无法读取 Note：", "Could not read notes: ") + ex.Message; return false; }
        }
    }

    static class NoteClipboardCodec
    {
        const string PayloadHeader = "StutterPro.NoteObjects/1|";

        internal static bool TryEncode(OsuChart chart, HashSet<OsuHitObject> selected,
            out string text, out string payload, out string error)
        {
            text = payload = error = "";
            if (chart == null || chart.SourceText == null || selected.Count == 0)
            { error = L.T("请先选中 Note", "Select notes first."); return false; }
            string[] lines = SourceLines(chart.SourceText);
            var notes = new List<OsuHitObject>();
            foreach (OsuHitObject note in chart.HitObjects) if (selected.Contains(note)) notes.Add(note);
            if (notes.Count != selected.Count) { error = L.T("选中的 Note 已变化", "The note selection has changed."); return false; }
            int first = Math.Max(0, notes[0].Time);
            var plain = new StringBuilder();
            plain.Append((first / 60000).ToString("00", CultureInfo.InvariantCulture)).Append(':')
                .Append((first / 1000 % 60).ToString("00", CultureInfo.InvariantCulture)).Append(':')
                .Append((first % 1000).ToString("000", CultureInfo.InvariantCulture)).Append(" (");
            var full = new StringBuilder(PayloadHeader).Append(chart.Keys.ToString(CultureInfo.InvariantCulture));
            foreach (OsuHitObject note in notes)
            {
                if (note.SourceLineIndex < 0 || note.SourceLineIndex >= lines.Length)
                { error = L.T("无法读取原 Note 字段", "Could not read the original note fields."); return false; }
                if (note != notes[0]) plain.Append(',');
                plain.Append(note.Time.ToString(CultureInfo.InvariantCulture)).Append('|').Append(note.Column.ToString(CultureInfo.InvariantCulture));
                full.Append('\n').Append(lines[note.SourceLineIndex]);
            }
            text = plain.Append(')').ToString();
            payload = full.ToString();
            return true;
        }

        internal static bool TryDecode(string text, string payload, int targetKeys, int position,
            out List<NoteEditValue> additions, out string error)
        {
            additions = new List<NoteEditValue>();
            error = "";
            if (!string.IsNullOrEmpty(payload))
            {
                string[] rows = SourceLines(payload);
                int keys;
                if (rows.Length < 2 || !rows[0].StartsWith(PayloadHeader, StringComparison.Ordinal)
                    || !int.TryParse(rows[0].Substring(PayloadHeader.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out keys)
                    || keys < 1 || keys > 18)
                { error = L.T("Note 剪贴板数据无效", "The note data in the clipboard is invalid."); return false; }
                string source = "osu file format v14\n[General]\nMode:3\n[Difficulty]\nCircleSize:"
                    + keys.ToString(CultureInfo.InvariantCulture) + "\n[HitObjects]\n" + string.Join("\n", rows, 1, rows.Length - 1);
                OsuChart parsed = OsuChart.Parse(source, "");
                if (parsed.HitObjects.Count != rows.Length - 1)
                { error = L.T("Note 剪贴板数据不完整", "The note data in the clipboard is incomplete."); return false; }
                string[] raw = SourceLines(source);
                foreach (OsuHitObject note in parsed.HitObjects)
                    additions.Add(new NoteEditValue { Template = note, RawLine = raw[note.SourceLineIndex], SourceKeys = keys,
                        Lane = note.Column, Start = note.Time, End = note.EndTime, Hold = note.IsLong, SelectAdded = true });
            }
            else
            {
                string body = (text ?? "").Trim();
                int open = body.IndexOf('('), close = body.LastIndexOf(')');
                if (open >= 0 && close > open) body = body.Substring(open + 1, close - open - 1);
                string[] tokens = body.Split(new[] { ',', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (string token in tokens)
                {
                    string[] pair = token.Trim().Split('|');
                    int time, lane;
                    if (pair.Length != 2 || !int.TryParse(pair[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out time)
                        || !int.TryParse(pair[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out lane))
                    { error = L.T("剪贴板不是 osu! Note 时间戳文本", "The clipboard does not contain osu! note timestamp text."); return false; }
                    additions.Add(new NoteEditValue { Lane = lane, Start = time, End = time, SelectAdded = true });
                }
            }
            if (additions.Count == 0) { error = L.T("剪贴板中没有 Note", "No notes in the clipboard."); return false; }
            int earliest = int.MaxValue;
            foreach (NoteEditValue note in additions) earliest = Math.Min(earliest, note.Start);
            long shift = (long)position - earliest;
            for (int i = 0; i < additions.Count; i++)
            {
                NoteEditValue note = additions[i];
                long start = note.Start + shift, end = note.End + shift;
                if (note.Lane < 0 || note.Lane >= targetKeys || start < 0 || end < start || end > int.MaxValue)
                { error = L.T("粘贴后的 Note 超出当前轨道或时间范围", "The pasted notes fall outside the available columns or time range."); return false; }
                note.Start = (int)start;
                note.End = (int)end;
                additions[i] = note;
            }
            return true;
        }

        static string[] SourceLines(string text) { return text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'); }
    }

    partial class BeatmapPreview
    {
        internal INoteClipboard NoteClipboard = SystemNoteClipboard.Instance;

        internal bool TryCopySelectedNotes(out string error)
        {
            error = "";
            if (!NoteInputAvailable() || _noteCapture) { error = L.T("请先完成当前编辑", "Finish the current edit first."); return false; }
            string text, payload;
            return NoteClipboardCodec.TryEncode(_chart, _noteSelection, out text, out payload, out error)
                && NoteClipboard.TryWrite(text, payload, out error);
        }

        internal bool TryPasteNotes(out string error)
        {
            error = "";
            if (!NoteInputAvailable() || _noteCapture) { error = L.T("请先完成当前编辑", "Finish the current edit first."); return false; }
            string text, payload;
            OsuChart expected = _chart;
            List<NoteEditValue> additions;
            if (!NoteClipboard.TryRead(out text, out payload, out error)
                || !NoteClipboardCodec.TryDecode(text, payload, _keys, OsuChart.TruncateTime(_judgeTime), out additions, out error)) return false;
            return TryCommitNoteChanges(expected, additions, new HashSet<OsuHitObject>(), out error);
        }
    }
}
