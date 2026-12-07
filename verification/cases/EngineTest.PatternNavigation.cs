using System;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        // Exercise a source well below the visible range, with both editor windows open.
        // A shared tree control or an active-sheet-as-mapping-source shortcut breaks this flow.
        static void RunSection_109()
        {
            TestFixedCombinedLayout(false);
            TestFixedCombinedLayout(true);
            const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            string fixture = T310CreateFixture("ordinary");
            T297Ctx c = fixture == null ? null : T310Context(fixture, T310ChartRed());
            if (c == null) { Check("large pattern catalog fixture", false, ""); return; }
            try
            {
                while (c.Project.Sheets.Count < 120)
                    c.Project.Sheets.Add(new Sheet("Pattern " + c.Project.Sheets.Count));
                typeof(MainForm).GetMethod("ApplyUi", hidden).Invoke(c.Mf, null);
                var chart = (MappingManagerPanel)Field(c.Mf, "_mappingManager", hidden);
                var editor = (MappingManagerPanel)Field(c.Mf, "_patternManager", hidden);
                Action<MappingManagerPanel,string,int> click = delegate(MappingManagerPanel panel, string key, int clicks)
                {
                    panel.RevealRow(key);
                    Point p = MappingRowPoint(panel, key);
                    panel.PressRow(p, clicks, Keys.None);
                    RaiseMouse(panel, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, clicks, p.X, p.Y, 0));
                };
                var detach = typeof(MainForm).GetMethod("DetachEditor", hidden);
                detach.Invoke(c.Mf, new object[] { MainForm.EditorView.Pattern });
                detach.Invoke(c.Mf, new object[] { MainForm.EditorView.Beatmap });
                var patternWindow = (Form)Field(c.Mf, "_patternWindow", hidden);
                var chartWindow = (Form)Field(c.Mf, "_beatmapWindow", hidden);
                Sheet last = c.Project.Sheets[119], middle = c.Project.Sheets[68];
                string lastKey = "pattern:" + last.Id, middleKey = "pattern:" + middle.Id;
                click(chart, middleKey, 1);
                click(editor, lastKey, 1);
                Check("120 patterns: detached editor selects its last row without replacing the chart source",
                    c.Project.Current == last && c.Mf.PatternSelectedSourceId == middle.Id &&
                    editor.FindForm() == patternWindow && chart.FindForm() == chartWindow && !editor.ShowSourcePlot, "");
                editor.RevealRow("ordinary");
                Point header = MappingRowPoint(editor, "ordinary", true);
                editor.PressRow(header, 1, Keys.None);
                RaiseMouse(editor, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, header.X, header.Y, 0));
                Check("120 patterns: collapsing the pattern tree leaves the chart tree expanded",
                    MappingRowPoint(editor, lastKey) == Point.Empty && MappingRowPoint(chart, middleKey) != Point.Empty, "");
                click(chart, middleKey, 2);
                Check("120 patterns: double-clicking the chart source navigates to that pattern",
                    c.Project.Current == middle && c.Mf.PatternSelectedSourceId == middle.Id && patternWindow.Visible, "");
                click(editor, lastKey, 2);
                Check("120 patterns: double-clicking in the detached pattern editor selects the source in the chart window",
                    c.Project.Current == last && c.Mf.PatternSelectedSourceId == last.Id &&
                    (MainForm.EditorView)Field(c.Mf, "_view", hidden) == MainForm.EditorView.Beatmap &&
                    MappingRowPoint(chart, lastKey) != Point.Empty, "");
                patternWindow.Close();
                chartWindow.Close();
                c.Mf.SwitchView(MainForm.EditorView.Beatmap);
                click(chart, lastKey, 1);
                typeof(MainForm).GetMethod("SetCombinedEditors", hidden).Invoke(c.Mf, new object[] { true });
                Check("combined: opening the pattern half uses the already selected mapping source",
                    c.Project.Current == last && c.Mf.PatternSelectedSourceId == last.Id, "");
                click(chart, middleKey, 1);
                Check("combined: a single click changes the editable pattern in place",
                    c.Project.Current == middle && (bool)Field(c.Mf, "_combinedEditors", hidden), "");
                click(chart, lastKey, 2);
                Check("combined: a double click opens the full pattern page",
                    c.Project.Current == last && editor.Visible && !(bool)Field(c.Mf, "_combinedEditors", hidden), "");
            }
            finally { T298Cleanup(c, fixture); }
        }

        // Exercise real WinForms maximize/restore without changing the user's monitor.
        // Reserve 40 pixels of a 1920 x 1080 display for the taskbar at 100% scale.
        static void TestFixedCombinedLayout(bool english)
        {
            const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            float previousScale = Ui.Scale;
            WorkspaceLayout previousLayout = GlobalSettings.Workspace;
            bool previousLanguage = GlobalSettings.English;
            bool previousPlot = GlobalSettings.ShowMappingSourcePlot;
            try
            {
                Ui.Scale = 1f;
                GlobalSettings.English = english;
                bool plotPreference = !english;
                GlobalSettings.ShowMappingSourcePlot = plotPreference;
                using (var main = new MainForm(false, false))
                {
                    GlobalSettings.Workspace = new WorkspaceLayout();
                    main.StartPosition = FormStartPosition.Manual;
                    main.Location = new Point(20, 20);
                    typeof(Form).GetProperty("MaximizedBounds", hidden).SetValue(main, new Rectangle(0, 0, 1920, 1040), null);
                    main.Show();
                    Application.DoEvents();
                    main.SwitchView(MainForm.EditorView.Beatmap);
                    Check("1080p: load a four-key chart with the default user SV layer",
                        main.LoadBeatmapFile(SampleChartPath), SampleChartPath);
                    var pattern = (Button)Field(main, "_viewPatternBtn", hidden);
                    var beatmap = (Button)Field(main, "_viewBeatmapBtn", hidden);
                    var layout = (Button)Field(main, "_layoutMenuButton", hidden);
                    var chartTree = (MappingManagerPanel)Field(main, "_mappingManager", hidden);
                    var both = pattern.ContextMenuStrip.Items["showBothEditors"];
                    var formMinimum = main.MinimumSize;
                    var grid = (DataGridView)Field(main, "_grid", hidden);
                    var mappingGrid = (DataGridView)Field(main, "_mapGrid", hidden);
                    var left = (Control)Field(main, "_leftPanel", hidden);
                    var body = (Control)Field(main, "_beatmapBody", hidden);
                    var canvas = (Control)Field(main, "_workspaceCanvas", hidden);
                    var manager = (Control)Field(main, "_mappingPane", hidden);
                    var preview = (BeatmapPreview)Field(main, "_beatmapPreview", hidden);
                    main.Width = formMinimum.Width;
                    both.PerformClick();
                    Application.DoEvents();
                    grid.Focus();
                    Check("combined: both view buttons stay highlighted while the grid owns editing commands",
                        grid.ContainsFocus && (MainForm.EditorView)Field(main, "_view", hidden) == MainForm.EditorView.Pattern &&
                        pattern.BackColor == Ui.SelectedBg && beatmap.BackColor == Ui.SelectedBg, "");
                    layout.PerformClick();
                    var menu = (ContextMenuStrip)Field(main, "_workspaceMenu", hidden);
                    var plotItem = (ToolStripMenuItem)menu.Items["mappingSourcePlot"];
                    Check("combined: the layout menu shows the suppressed chart plot without changing the preference",
                        plotItem.Available && !plotItem.Enabled && !plotItem.Checked && !chartTree.ShowSourcePlot &&
                        GlobalSettings.ShowMappingSourcePlot == plotPreference && ((Control)Field(main, "_cycle", hidden)).Visible, "");
                    menu.Close();
                    preview.Focus();
                    Check("combined: focus returns to beatmap commands with both view buttons highlighted",
                        preview.ContainsFocus && (MainForm.EditorView)Field(main, "_view", hidden) == MainForm.EditorView.Beatmap &&
                        pattern.BackColor == Ui.SelectedBg && beatmap.BackColor == Ui.SelectedBg, "");
                    int fixedWidth = left.Width;
                    var combinedMinimum = main.MinimumSize;
                    // Attempting to drag the border past the minimum must clamp the window itself.
                    main.Width = formMinimum.Width;
                    Check("combined: the minimum grows by the fixed editor width and keeps the beatmap width",
                        main.Width == combinedMinimum.Width && main.Width >= formMinimum.Width + fixedWidth &&
                        manager.Right >= formMinimum.Width - (main.Width - main.ClientSize.Width) - Ui.S(24),
                        "regular minimum=" + formMinimum + " combined=" + combinedMinimum + " tree right=" + manager.Right);
                    main.WindowState = FormWindowState.Maximized;
                    Application.DoEvents();
                    foreach (WorkspaceDock dock in new[] { WorkspaceDock.Sides, WorkspaceDock.Bottom })
                    {
                        typeof(MainForm).GetMethod("SwitchDock", hidden).Invoke(main, new object[] { dock });
                        var detail = "window=" + main.Bounds + " client=" + main.ClientSize + " table side=" + left.Width +
                            " grid=" + grid.ClientSize.Width + " canvas=" + canvas.Bounds + " tree=" + manager.Bounds;
                        var geometry = preview.BuildPatternGeometrySnapshot();
                        Console.WriteLine("1080p 100% " + (english ? "English " : "Chinese ") + dock + " " + detail +
                            " preview=" + preview.Width + " preview minimum=" + preview.MinimumPatternHostWidth +
                            " SV viewport=" + preview.PatternBoundsForHost);
                        Check("1080p 100% " + dock + ": maximized fixed editor and beatmap controls all fit",
                            main.WindowState == FormWindowState.Maximized && main.Width <= 1920 && main.Width >= 1900 &&
                            main.Height <= 1080 && fixedWidth == left.Width && manager.Visible && canvas.Visible &&
                            canvas.Right <= manager.Left && preview.Width >= preview.MinimumPatternHostWidth && preview.PatternBoundsForHost.Width > 0 &&
                            FullBoundsInside(body, left) && FullBoundsInside(body, manager) &&
                            FullBoundsInside(body, canvas) && FullBoundsInside(body, (Control)Field(main, "_cycle", hidden)),
                            detail);
                        Check("1080p 100% " + dock + ": all data and mapping columns fit and the outer areas never pan",
                            AllGridColumnsFit(grid) && AllGridColumnsFit(mappingGrid) &&
                            NoWholePaneScroll(left, body) && NoWholePaneScroll(canvas, body), detail);
                        Check("1080p 100% " + dock + ": the default osu and user SV tracks are both visible",
                            preview.HostTrackCountForTest == 2 && geometry.PatternContentWidth > 0 &&
                            geometry.PatternViewportWidth >= geometry.PatternContentWidth,
                            "tracks=" + preview.HostTrackCountForTest + " content=" + geometry.PatternContentWidth +
                            " viewport=" + geometry.PatternViewportWidth);
                    }
                    main.WindowState = FormWindowState.Normal;
                    Application.DoEvents();
                    Check("combined: restore keeps the fixed table width", left.Width == fixedWidth, left.Size.ToString());
                    // Users can resize editable grid columns. The outer width follows the widest table.
                    var wideGrid = english ? mappingGrid : grid;
                    var column = wideGrid.Columns[1];
                    int previousWidth = column.Width;
                    column.Width += 96;
                    Application.DoEvents();
                    Check("combined: widening a data column keeps the whole table visible",
                        left.Width > fixedWidth && main.MinimumSize.Width > combinedMinimum.Width &&
                        AllGridColumnsFit(wideGrid), left.Width + "/" + fixedWidth);
                    column.Width = previousWidth;
                    Application.DoEvents();
                    Check("combined: restoring the column releases its extra width", left.Width == fixedWidth &&
                        main.MinimumSize == combinedMinimum, main.MinimumSize.ToString());
                    both.PerformClick();
                    Check("combined: exiting restores the original window minimum", main.MinimumSize == formMinimum,
                        main.MinimumSize.ToString());
                    layout.PerformClick();
                    Check("beatmap: exiting Show Both restores the original plot preference, menu and active button",
                        plotItem.Enabled && plotItem.Checked == plotPreference && chartTree.ShowSourcePlot == plotPreference &&
                        GlobalSettings.ShowMappingSourcePlot == plotPreference && pattern.BackColor == Ui.ButtonBg &&
                        beatmap.BackColor == Ui.SelectedBg, "");
                    menu.Close();
                    pattern.PerformClick();
                    typeof(MainForm).GetMethod("DetachEditor", hidden).Invoke(main, new object[] { MainForm.EditorView.Pattern });
                    var detached = left.FindForm();
                    try
                    {
                        detached.Width = 1;
                        Application.DoEvents();
                        Check("detached pattern: all table columns remain inside the window at its smallest width",
                            detached != main && AllGridColumnsFit(grid) && AllGridColumnsFit(mappingGrid) &&
                            FullBoundsInside(detached, left), detached.Width + "/" + left.Width);
                    }
                    finally { if (detached != main) detached.Close(); }
                }
            }
            finally
            {
                GlobalSettings.Workspace = previousLayout;
                GlobalSettings.English = previousLanguage;
                GlobalSettings.ShowMappingSourcePlot = previousPlot;
                Ui.Scale = previousScale;
            }
        }

        static bool AllGridColumnsFit(DataGridView grid)
        {
            // Include the vertical scrollbar used on long tables, even with the empty initial project.
            return grid.Columns.GetColumnsWidth(DataGridViewElementStates.Visible) + SystemInformation.VerticalScrollBarWidth
                <= grid.ClientSize.Width;
        }

        static bool FullBoundsInside(Control parent, Control child)
        {
            return parent.RectangleToScreen(parent.ClientRectangle).Contains(child.RectangleToScreen(child.ClientRectangle));
        }

        static bool NoWholePaneScroll(Control child, Control parent)
        {
            for (var current = child; current != null; current = current.Parent)
            {
                var pane = current as ScrollableControl;
                if (pane != null && (pane.HorizontalScroll.Visible || pane.VerticalScroll.Visible)) return false;
                if (current == parent) return true;
            }
            return false;
        }
    }
}
