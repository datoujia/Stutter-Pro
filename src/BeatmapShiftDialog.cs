using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace StutterPro
{
    partial class MainForm
    {
        Button _previewTimingButton, _shiftBeatmapButton;
        Button[] _tempoActions;

        int LayoutTempoActions(int left, int top, int width, int height)
        {
            int gap = Ui.S(3);
            for (int first = 0; first < _tempoActions.Length; )
            {
                int end = first, used = 0;
                while (end < _tempoActions.Length)
                {
                    Button b = _tempoActions[end];
                    int needed = TextRenderer.MeasureText(b.Text, b.Font).Width + Ui.S(8);
                    if (end > first && used + gap + needed > width) break;
                    used += (end == first ? 0 : gap) + needed;
                    end++;
                }
                int position = left, extra = Math.Max(0, width - used) / (end - first);
                for (int i = first; i < end; i++)
                {
                    Button b = _tempoActions[i];
                    int w = i == end - 1 ? left + width - position : TextRenderer.MeasureText(b.Text, b.Font).Width + Ui.S(8) + extra;
                    b.SetBounds(position, top, Math.Max(1, w), height);
                    position += w + gap;
                }
                first = end;
                top += height + gap;
            }
            return top;
        }

        void OpenBeatmapShift()
        {
            OsuChart chart = _beatmapPreview == null ? null : _beatmapPreview.Chart;
            if (chart == null || HasMappingEditor) return;
            using (var dialog = new BeatmapShiftDialog(delegate(decimal offset, bool timing, bool notes)
            {
                string error;
                return TryShiftBeatmap(chart, offset, timing, notes, out error) ? null : error;
            }))
                dialog.ShowDialog(_shiftBeatmapButton.FindForm() ?? this);
        }
    }

    sealed class BeatmapShiftDialog : Form
    {
        internal BeatmapShiftDialog(Func<decimal, bool, bool, string> apply)
        {
            Text = L.T("整体平移", "Shift Beatmap");
            AutoScaleMode = AutoScaleMode.None;
            Font = Ui.UiFont;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = MinimizeBox = ShowInTaskbar = false;
            int width = L.IsEnglish ? 448 : 342;
            ClientSize = new Size(Ui.S(width), Ui.S(180));
            var caption = new Label { Text = L.T("平移时间 (ms)", "Offset (ms)"), Bounds = new Rectangle(12, 14, 100, 22), TextAlign = ContentAlignment.MiddleLeft };
            var offset = new TextBox { AccessibleName = L.T("平移时间（毫秒）", "Offset in milliseconds"), Text = "0", TabIndex = 0,
                TextAlign = HorizontalAlignment.Right, Bounds = new Rectangle(116, 14, 112, 22), ImeMode = ImeMode.Disable };
            var timing = new CheckBox { Text = L.T("timing（红绿线、映射和滤镜）", "Timing (red and green lines, mappings, and filters)"), Checked = true,
                Bounds = new Rectangle(12, 46, width - 110, 26), TabIndex = 1 };
            var notes = new CheckBox { Text = L.T("note", "Notes"), Checked = true, Bounds = new Rectangle(width - 94, 46, 82, 26), TabIndex = 2 };
            var hint = new Label { Text = L.T("正值后移，负值前移。Note 使用整数毫秒。", "Positive offsets move later. Negative offsets move earlier. Notes use whole milliseconds."),
                Bounds = new Rectangle(12, 80, width - 24, 49), TextAlign = ContentAlignment.TopLeft };
            var ok = new Button { Text = L.T("确定", "OK"), Bounds = new Rectangle(width - 174, 140, 78, 28), TabIndex = 3 };
            var cancel = new Button { Text = L.T("取消", "Cancel"), Bounds = new Rectangle(width - 90, 140, 78, 28), TabIndex = 4, DialogResult = DialogResult.Cancel };
            Controls.AddRange(new Control[] { caption, offset, timing, notes, hint, ok, cancel });
            AcceptButton = ok;
            CancelButton = cancel;
            Ui.Apply(this);
            InputStyle.Apply(offset);
            Shown += delegate { offset.Focus(); offset.SelectAll(); };
            ok.Click += delegate
            {
                decimal value;
                string error = decimal.TryParse(offset.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                    ? apply(value, timing.Checked, notes.Checked) : L.T("请输入有效的毫秒数。", "Enter a valid offset in milliseconds.");
                if (error == null) DialogResult = DialogResult.OK;
                else { hint.ForeColor = Ui.Warn; hint.Text = error; }
            };
        }
    }
}
