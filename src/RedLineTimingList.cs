using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace StutterPro
{
    sealed class RedLineTimingList : ListView
    {
        internal RedLineTimingList(bool preview = false)
        {
            View = View.Details;
            FullRowSelect = true;
            MultiSelect = false;
            HideSelection = false;
            OwnerDraw = true;
            DoubleBuffered = true;
            HeaderStyle = ColumnHeaderStyle.Nonclickable;
            BorderStyle = BorderStyle.FixedSingle;
            AccessibleName = L.T("Timing 列表", "Timing Points");
            string[] titles = { "Offset", preview ? "BPM / SV" : "BPM", "Meter", "Sample", "Vol.", "Ki" };
            int[] widths = { 113, preview ? 82 : 72, 52, 88, 49, 35 };
            for (int i = 0; i < titles.Length; i++) Columns.Add(titles[i], Ui.S(widths[i]));
            DrawColumnHeader += delegate(object sender, DrawListViewColumnHeaderEventArgs e)
            {
                using (var fill = new SolidBrush(Ui.PanelBg)) e.Graphics.FillRectangle(fill, e.Bounds);
                var bounds = e.Bounds;
                bounds.Inflate(-Ui.S(4), 0);
                DrawText(e.Graphics, e.Header.Text, bounds, Ui.Subtle);
            };
            DrawSubItem += PaintCell;
            SizeChanged += delegate { FitHeader(); };
        }

        internal void LoadPreviewRows(IList<OsuBeatmapExport.TimingRow> rows)
        {
            VirtualMode = true;
            ShowItemToolTips = true;
            RetrieveVirtualItem += delegate(object sender, RetrieveVirtualItemEventArgs e)
            {
                var row = rows[e.ItemIndex];
                OsuTimingPoint point = row.Original ?? OsuChart.ParseTimingPoint(row.Text);
                double speed = row.Red ? 60000 / point.BeatLength : point.Sv;
                var cells = RedLineEdit.FormatTimingCells(row.Time, speed, row.Red, point.Meter, point.SampleSet,
                    point.SampleIndex, point.Volume, point.Effects);
                e.Item = new ListViewItem(cells) { Tag = point, ToolTipText = RedLineEdit.Number(row.Time) + " ms" };
            };
            VirtualListSize = rows.Count;
        }

        internal void FitHeader()
        {
            if (!IsHandleCreated || Columns.Count == 0 || ClientSize.Width <= 0) return;
            // For the last column, LVSCW_AUTOSIZE_USEHEADER fills the native client area,
            // taking the vertical scrollbar into account.
            Columns[Columns.Count - 1].Width = -2;
        }

        void DrawText(Graphics graphics, string text, Rectangle bounds, Color color)
        {
            TextRenderer.DrawText(graphics, text, Font, bounds, color,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine
                | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        }

        void PaintCell(object sender, DrawListViewSubItemEventArgs e)
        {
            var bounds = e.Bounds;
            Color back = e.Item.Selected ? Ui.SelectedBg : e.ItemIndex % 2 == 0 ? Ui.FieldBg : Ui.CardBg;
            using (var fill = new SolidBrush(back)) e.Graphics.FillRectangle(fill, bounds);
            int inset = Ui.S(4);
            if (e.ColumnIndex == 0)
            {
                int diameter = Ui.S(7);
                var state = e.Graphics.Save();
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                var point = e.Item.Tag as OsuTimingPoint;
                using (var dot = new SolidBrush(point != null && !point.Uninherited ? Ui.Good : Color.FromArgb(237, 83, 87)))
                    e.Graphics.FillEllipse(dot, bounds.Left + inset, bounds.Top + (bounds.Height - diameter) / 2, diameter, diameter);
                e.Graphics.Restore(state);
                inset += diameter + Ui.S(4);
            }
            bounds.X += inset;
            bounds.Width = Math.Max(0, bounds.Width - inset - Ui.S(2));
            DrawText(e.Graphics, e.SubItem.Text, bounds, Ui.Text);
        }

        internal void UpdatePoint(RedLineEdit row)
        {
            foreach (ListViewItem item in Items)
            {
                if (!ReferenceEquals(item.Tag, row)) continue;
                var cells = row.TimingCells();
                for (int i = 0; i < cells.Length; i++) item.SubItems[i].Text = cells[i];
                return;
            }
        }

        internal void SelectPoint(RedLineEdit point)
        {
            foreach (ListViewItem item in Items)
                if (ReferenceEquals(item.Tag, point))
                {
                    item.Selected = item.Focused = true;
                    item.EnsureVisible();
                    break;
                }
        }

        internal void LoadRows(IEnumerable<RedLineEdit> rows, RedLineEdit selected)
        {
            BeginUpdate();
            try
            {
                Items.Clear();
                Items.AddRange(rows.OrderBy(row => row.Offset)
                    .Select(row => new ListViewItem(row.TimingCells()) { Tag = row }).ToArray());
            }
            finally { EndUpdate(); }
            SelectPoint(selected);
            FitHeader();
        }
    }
}
