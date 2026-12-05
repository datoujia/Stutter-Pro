using System;
using System.Drawing;
using System.Windows.Forms;

namespace StutterPro
{
    partial class MainForm
    {
        Label _averageSpeedStyleLabel;
        Button _averageSpeedLineButton, _averageSpeedColumnsButton;
        CheckBox _averageSpeedTailsCheck;

        void BuildAverageSpeedStyleRows()
        {
            _averageSpeedStyleLabel = TempoLabel(L.T("平均速度偏差样式", "Speed Deviation Style"), false);
            _averageSpeedLineButton = SidebarButton(L.T("折线图", "Line"));
            _averageSpeedColumnsButton = SidebarButton(L.T("柱形图", "Bars"));
            _averageSpeedLineButton.Click += delegate { _beatmapPreview.SelectAverageSpeedColumns(false); };
            _averageSpeedColumnsButton.Click += delegate { _beatmapPreview.SelectAverageSpeedColumns(true); };
            _tempoChild.AddRow(_averageSpeedStyleLabel);
            _tempoChild.AddRow(_averageSpeedLineButton);
            _tempoChild.AddRow(_averageSpeedColumnsButton);
            _averageSpeedTailsCheck = PreviewEffectCheck(L.T("平均速度偏差计入面尾", "Include LN tails"), true);
            _averageSpeedTailsCheck.CheckedChanged += delegate
            {
                _beatmapPreview.SelectAverageSpeedTails(_averageSpeedTailsCheck.Checked);
            };
            _tempoChild.AddRow(_averageSpeedTailsCheck);
        }

        int LayoutAverageSpeedStyleRows(int x, int top, int width)
        {
            if (_averageSpeedStyleLabel == null) return top;
            int labelHeight = Ui.S(18);
            int buttonHeight = Ui.S(22);
            int half = width / 2;
            _averageSpeedStyleLabel.SetBounds(x, top, width, labelHeight);
            _averageSpeedLineButton.SetBounds(x, top + labelHeight, half, buttonHeight);
            _averageSpeedColumnsButton.SetBounds(x + half, top + labelHeight, width - half, buttonHeight);
            int tailTop = top + labelHeight + buttonHeight + Ui.S(4);
            _averageSpeedTailsCheck.SetBounds(x, tailTop, width, Ui.S(22));
            return tailTop + Ui.S(26);
        }

        void SyncAverageSpeedStyleButtons()
        {
            if (_averageSpeedLineButton == null || _beatmapPreview == null) return;
            bool hasChart = _beatmapPreview.HasBeatmap;
            bool columns = _beatmapPreview.AverageSpeedColumns;
            _averageSpeedLineButton.Enabled = _averageSpeedColumnsButton.Enabled = hasChart;
            _averageSpeedTailsCheck.Enabled = hasChart;
            _averageSpeedTailsCheck.Checked = _beatmapPreview.AverageSpeedTails;
            _averageSpeedLineButton.BackColor = hasChart && !columns ? Ui.SelectedBg : Ui.CardBg;
            _averageSpeedColumnsButton.BackColor = hasChart && columns ? Ui.SelectedBg : Ui.CardBg;
            _averageSpeedLineButton.AccessibleDescription = !columns ? L.T("当前样式", "Current style") : L.T("切换样式", "Switch style");
            _averageSpeedColumnsButton.AccessibleDescription = columns ? L.T("当前样式", "Current style") : L.T("切换样式", "Switch style");
        }
    }
}
