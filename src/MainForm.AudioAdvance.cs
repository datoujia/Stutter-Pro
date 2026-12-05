using System;
using System.Drawing;
using System.Windows.Forms;

namespace StutterPro
{
    partial class MainForm
    {
        void ShowAudioAdvance()
        {
            using (var form = new Form { Text = L.T("音频延迟补偿", "Audio Offset"), ClientSize = new Size(Ui.S(366), Ui.S(142)),
                FormBorderStyle = FormBorderStyle.FixedDialog, AutoScaleMode = AutoScaleMode.None,
                StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false, MinimizeBox = false, MaximizeBox = false })
            {
                var hint = new Label { Text = L.T("声音偏晚时增大数值，偏早时减小。0 ms 关闭补偿。", "Audio late? Increase the offset. Audio early? Decrease it. Use 0 ms for no correction."),
                    Bounds = new Rectangle(16, 8, 338, 40), Font = Ui.UiFont };
                var label = new Label { Text = L.T("补偿量（ms）", "Offset (ms)"), Bounds = new Rectangle(16, 55, 112, 24) };
                var frame = new Panel { Bounds = new Rectangle(135, 50, 120, 28) };
                var number = new NumericUpDown { Minimum = -1000, Maximum = 1000, Value = GlobalSettings.AudioAdvanceMs,
                    AccessibleName = L.T("音频延迟补偿（毫秒）", "Audio offset (milliseconds)"), TextAlign = HorizontalAlignment.Center };
                frame.Controls.Add(number);
                var save = new Button { Text = L.T("保存", "Save"), Bounds = new Rectangle(267, 99, 80, 28), DialogResult = DialogResult.OK };
                var cancel = new Button { Text = L.T("取消", "Cancel"), Bounds = new Rectangle(178, 99, 80, 28), DialogResult = DialogResult.Cancel };
                form.Controls.AddRange(new Control[] { hint, label, frame, cancel, save });
                form.AcceptButton = save;
                form.CancelButton = cancel;
                Ui.Apply(form);
                InputStyle.ApplySpinner(number, frame);
                if (form.ShowDialog(this) != DialogResult.OK) return;
                GlobalSettings.AudioAdvanceMs = (int)number.Value;
                if (_beatmapPreview != null) _beatmapPreview.RefreshAudioCompensation();
            }
        }
    }

    partial class BeatmapPreview
    {
        internal void RefreshAudioCompensation()
        {
            if (_audioActive && _audio != null && _playing) _audio.Seek(_audio.PositionMs);
        }
    }
}
