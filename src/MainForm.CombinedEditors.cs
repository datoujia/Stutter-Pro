using System;
using System.Drawing;
using System.Windows.Forms;

namespace StutterPro
{
    partial class MainForm
    {
        bool _combinedEditors;
        TableLayoutPanel _combinedViewport;
        Size? _ordinaryMinimumSize;

        internal int PatternEditorMinimumWidth
        {
            get
            {
                int ordinary = _grid.Columns.GetColumnsWidth(DataGridViewElementStates.Visible)
                    - _grid.Columns[PatternGrid.TimeColumn].Width + _grid.PreferredTimeColumnWidth;
                int mapped = _mapGrid.Columns.GetColumnsWidth(DataGridViewElementStates.Visible);
                return Math.Max(ordinary, mapped) + SystemInformation.VerticalScrollBarWidth + 2
                    + _grid.Left + Ui.S(12) + _patternCard.Margin.Horizontal + _leftPanel.Padding.Horizontal;
            }
        }

        int ChartWorkspaceWidth
        {
            get { return _beatmapBody.ClientSize.Width - (_combinedEditors ? PatternEditorMinimumWidth + Ui.S(6) : 0); }
        }

        void UpdateCombinedMinimumSize()
        {
            if (!_combinedEditors || InProjectNavigation)
            {
                if (_ordinaryMinimumSize.HasValue) MinimumSize = _ordinaryMinimumSize.Value;
                _ordinaryMinimumSize = null;
                return;
            }
            if (!_ordinaryMinimumSize.HasValue) _ordinaryMinimumSize = MinimumSize;
            Size ordinary = _ordinaryMinimumSize.Value;
            var required = new Size(ordinary.Width + PatternEditorMinimumWidth + Ui.S(6), ordinary.Height);
            if (MinimumSize == required) return;
            Rectangle work = Screen.FromControl(this).WorkingArea;
            MinimumSize = required;
            if (WindowState == FormWindowState.Normal && Right > work.Right && Width <= work.Width)
                Left = work.Right - Width;
        }

        void SetCombinedEditors(bool enabled)
        {
            if (_combinedEditors == enabled || HasMappingEditor || InProjectNavigation) return;
            if (enabled)
            {
                SwitchView(EditorView.Beatmap);
                if (_view != EditorView.Beatmap) return;
                if (_patternWindow != null) _patternWindow.Close();
                if (_beatmapWindow != null) _beatmapWindow.Close();
                SwitchView(EditorView.Beatmap);
                if (_view != EditorView.Beatmap) return;
                if (_combinedViewport == null) BuildCombinedArea();
            }

            _combinedEditors = enabled;
            ApplyMappingSourcePlotVisibility();
            _movingEditor = true;
            var target = enabled ? _combinedViewport : _charts;
            target.SuspendLayout();
            try
            {
                target.Controls.Add(_leftPanel, 0, 0);
                target.Controls.Add(_chartSplit, 0, 1);
                target.Controls.Add(_cycle, 0, 2);
                target.SetColumnSpan(_chartSplit, enabled ? 1 : 3);
                _combinedViewport.Visible = enabled;
                SyncCombinedChartSplit(_chartRatio);
            }
            finally
            {
                target.ResumeLayout(true);
                _movingEditor = false;
            }
            if (enabled)
            {
                // Whichever source is highlighted in the shared tree must also be the editable sheet.
                int selected = MappingPatternIndex(MappingPatternPrefix + PatternSelectedSourceId);
                if (selected >= 0) SwitchSheet(selected);
                else if (Current.Sheets.Count > 0) SetMappingSource(Current.Current.Id, "");
            }
            ApplyView();
        }

        void BuildCombinedArea()
        {
            _combinedViewport = new TableLayoutPanel { ColumnCount = 1, RowCount = 3, BackColor = Ui.Bg, Visible = false,
                Margin = Padding.Empty, Padding = Padding.Empty };
            _combinedViewport.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            _combinedViewport.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            _combinedViewport.RowStyles.Add(new RowStyle(SizeType.Absolute, _charts.RowStyles[1].Height));
            _combinedViewport.RowStyles.Add(new RowStyle(SizeType.Percent, 50));

            // The active editor determines shortcuts and undo while both sets of controls are visible.
            foreach (Control child in _beatmapBody.Controls)
                if (child != _workspaceCanvas) child.Enter += CombinedBeatmapEntered;
            _beatmapTabs.Enter += CombinedBeatmapEntered;
            _combinedViewport.Enter += delegate
            {
                if (_combinedEditors && !_movingEditor) SwitchView(EditorView.Pattern);
            };
            _beatmapBody.Controls.Add(_combinedViewport);
        }

        void CombinedBeatmapEntered(object sender, EventArgs e)
        {
            if (_combinedEditors && !_movingEditor) SwitchView(EditorView.Beatmap);
        }

        void SyncCombinedChartSplit(float ratio)
        {
            if (_combinedViewport == null) return;
            _combinedViewport.RowStyles[0].Height = ratio * 100f;
            _combinedViewport.RowStyles[2].Height = (1f - ratio) * 100f;
        }

        int PlaceCombinedPatternArea(int width, int height)
        {
            if (!_combinedEditors || _combinedViewport == null) return width;
            int editor = PatternEditorMinimumWidth;
            _combinedViewport.SetBounds(width - editor, 0, editor, height);
            return Math.Max(1, width - editor - Ui.S(6));
        }

        bool ActivatePatternForTreeNavigation()
        {
            if (HasMappingEditor || InProjectNavigation) return false;
            if (_combinedEditors) SetCombinedEditors(false);
            Form target = _patternWindow == null ? (Form)this : _patternWindow;
            if (target.WindowState == FormWindowState.Minimized) target.WindowState = FormWindowState.Normal;
            target.Activate();
            SwitchView(EditorView.Pattern);
            if (_view != EditorView.Pattern) return false;
            if (_grid.CanFocus) _grid.Focus();
            return true;
        }
    }
}
