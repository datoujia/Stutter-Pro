using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace StutterPro
{
    partial class MainForm
    {
        void PreviewFinalTiming()
        {
            BeatmapDoc target = CurrentBeatmapDoc();
            var chart = _beatmapPreview == null ? null : _beatmapPreview.Chart;
            if (target == null || chart == null || HasMappingEditor) return;
            if (string.IsNullOrEmpty(chart.SourceText)
                || (!string.IsNullOrEmpty(target.ChartText) && target.ChartText != chart.SourceText))
            {
                SetPatternEditStatus(L.T("无法预览 Timing：当前谱面快照尚未同步", "Could not preview timing because the current beatmap is out of sync."), true);
                return;
            }

            List<OsuBeatmapExport.TimingRow> rows;
            try
            {
                CompositeResult result;
                string error;
                if (!SvCompositeAdapter.TryCompose(Current, target, chart, out result, out error)
                    || !OsuBeatmapExport.TryBuildTimingPreview(chart, result, out rows, out error))
                {
                    SetPatternEditStatus(L.T("无法预览 Timing：", "Could not preview timing: ") + error, true);
                    return;
                }
            }
            catch (Exception ex)
            {
                SetPatternEditStatus(L.T("无法预览 Timing：", "Could not preview timing: ") + ex.Message, true);
                return;
            }

            Form owner = _tempoChild == null ? this : _tempoChild.FindForm() ?? this;
            using (var preview = new TimingPreviewForm(rows)) preview.ShowDialog(owner);
        }
    }

    sealed class TimingPreviewForm : Form
    {
        readonly RedLineTimingList _list = new RedLineTimingList(true);

        internal TimingPreviewForm(IList<OsuBeatmapExport.TimingRow> rows)
        {
            Text = L.T("预览Timing列表", "Timing Points Preview");
            AutoScaleMode = AutoScaleMode.None;
            Font = Ui.UiFont;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = MaximizeBox = MinimizeBox = false;
            ClientSize = new Size(Ui.S(474), Ui.S(392));

            _list.SetBounds(16, 16, 442, 320);
            Controls.Add(_list);
            var close = new Button { Text = L.T("关闭", "Close"), DialogResult = DialogResult.OK };
            close.SetBounds(380, 348, 78, 28);
            Controls.Add(close);
            AcceptButton = CancelButton = close;
            Ui.Apply(this);
            _list.LoadPreviewRows(rows);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            _list.FitHeader();
        }
    }
}
