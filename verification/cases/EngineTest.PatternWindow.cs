using System;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
        static extern int PatternWindowStyle(IntPtr hwnd, int index);
        [DllImport("user32.dll", EntryPoint = "SendMessage")]
        static extern IntPtr PatternWindowMessage(IntPtr hwnd, int message, IntPtr wparam, IntPtr lparam);

        static void TestPatternWindowLayout()
        {
            const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            float previousScale = Ui.Scale;
            WorkspaceLayout previous = GlobalSettings.Workspace;
            try
            {
                // Geometry budgets at the supported scales, not screenshots of
                // simulated DPI. Assertions run before any extra layout/message pump.
                foreach (float scale in new[] { 1f, 1.25f, 1.5f, 1.75f })
                {
                    Ui.Scale = scale;
                    using (var form = new MainForm())
                    {
                        GlobalSettings.Workspace = new WorkspaceLayout();
                        form.StartPosition = FormStartPosition.Manual;
                        form.Location = new Point(-20000, -20000);
                        form.Show(); Application.DoEvents();
                        var charts = (TableLayoutPanel)typeof(MainForm).GetField("_charts", hidden).GetValue(form);
                        var right = (TableLayoutPanel)typeof(MainForm).GetField("_noteOutputPanel", hidden).GetValue(form);
                        var manager = (MappingManagerPanel)typeof(MainForm).GetField("_patternManager", hidden).GetValue(form);
                        string tag = "pattern window " + scale.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        Size restored = form.ClientSize;
                        for (int cycle = 0; cycle < 3; cycle++)
                        {
                            form.ClientSize = new Size(Ui.S(2000), Ui.S(1040));
                            CheckPatternWindowGeometry(tag + " enlarge first " + cycle, charts, right);
                            Check(tag + " expanded manager width scales once " + cycle,
                                manager.Width == MappingManagerPanel.RecommendedWidth && manager.Left == charts.Right,
                                "manager=" + manager.Bounds + " editor=" + charts.Bounds);
                            form.ClientSize = restored;
                            CheckPatternWindowGeometry(tag + " restore first " + cycle, charts, right);
                        }
                        GlobalSettings.Workspace.PatternWidth = 8200;
                        GlobalSettings.Workspace.NoteHeight = 360;
                        form.ClientSize = new Size(Ui.S(1090), Ui.S(690));
                        CheckPatternWindowGeometry(tag + " narrow first", charts, right);
                        Check(tag + " narrow manager stays accessible beside the editor",
                            manager.Width == MappingManagerPanel.MinimumExpandedWidth && manager.Left == charts.Right && !manager.ShowSourcePlot,
                            "manager=" + manager.Bounds + " editor=" + charts.Bounds);
                        Check(tag + " clamps retain saved preferences", GlobalSettings.Workspace.PatternWidth == 8200 &&
                            GlobalSettings.Workspace.NoteHeight == 360, GlobalSettings.Workspace.Encode());
                        Check(tag + " NOTE/output stay inside their column",
                            right.GetControlFromPosition(0, 0).Bottom <= right.ClientSize.Height &&
                            right.GetControlFromPosition(0, 2).Bottom <= right.ClientSize.Height &&
                            right.GetControlFromPosition(0, 2).Height >= Ui.S(80), "right=" + right.ClientSize +
                            " note=" + right.GetControlFromPosition(0, 0).Bounds + " output=" + right.GetControlFromPosition(0, 2).Bounds);

                        GlobalSettings.Workspace.PatternWidth = 4350;
                        GlobalSettings.Workspace.NoteHeight = 150;
                        form.ClientSize = restored;

                        var output = (TextBox)typeof(MainForm).GetField("_output", hidden).GetValue(form);
                        Check(tag + " output keeps the shared font and read-only semantics",
                            ReferenceEquals(output.Font, InputStyle.BoxFont) && output.ReadOnly && !output.TabStop && !output.WordWrap,
                            "font=" + output.Font + " readonly=" + output.ReadOnly);
                        foreach (string text in new[] { "", "0,-100,4,2,1,100,0,0", new string('9', 500) + "\r\nshort" })
                        {
                            output.Text = text;
                            int style = PatternWindowStyle(output.Handle, -16);
                            Check(tag + " output has permanent V and no H bar length=" + text.Length,
                                output.ScrollBars == ScrollBars.Vertical && (style & 0x00200000) != 0 && (style & 0x00100000) == 0,
                                "style=" + style.ToString("X"));
                        }
                        output.Select(0, 0); output.ScrollToCaret();
                        PatternWindowMessage(output.Handle, 0x0100, new IntPtr((int)Keys.End), IntPtr.Zero);
                        PatternWindowMessage(output.Handle, 0x0101, new IntPtr((int)Keys.End), IntPtr.Zero);
                        Point end = output.GetPositionFromCharIndex(499);
                        Check(tag + " long line End remains reachable without H bar",
                            output.SelectionStart == 500 && end.X >= 0 && end.X < output.ClientSize.Width,
                            "caret=" + output.SelectionStart + " end=" + end + " client=" + output.ClientSize);
                        PatternWindowMessage(output.Handle, 0x0100, new IntPtr((int)Keys.Home), IntPtr.Zero);
                        PatternWindowMessage(output.Handle, 0x0101, new IntPtr((int)Keys.Home), IntPtr.Zero);
                        Point start = output.GetPositionFromCharIndex(0);
                        Check(tag + " long line Home restores the beginning",
                            output.SelectionStart == 0 && start.X >= 0 && start.X < output.ClientSize.Width,
                            "caret=" + output.SelectionStart + " start=" + start);
                    }
                }
                using (var splitter = new ChartSplitter { Size = new Size(Ui.S(400), Ui.S(12)) })
                using (var image = new Bitmap(splitter.Width, splitter.Height))
                {
                    splitter.DrawToBitmap(image, splitter.ClientRectangle);
                    int x = splitter.Width / 2, y = splitter.Height / 2, gap = Math.Max(2, Ui.S(4));
                    Check("pattern divider: continuous line without central handle",
                        image.GetPixel(x, y - gap).ToArgb() == Ui.Bg.ToArgb() &&
                        image.GetPixel(x, y + gap).ToArgb() == Ui.Bg.ToArgb() &&
                        image.GetPixel(x, y).ToArgb() == Ui.Border.ToArgb() && splitter.Cursor == Cursors.SizeNS,
                        "size=" + splitter.Size);
                    float moved = 0;
                    splitter.RatioChanged += delegate(float value) { moved = value; };
                    splitter.Nudge(0.1f);
                    Check("pattern divider: dragging contract remains active", Math.Abs(moved - splitter.Ratio) < 1e-6 && moved > 0.5f,
                        "ratio=" + moved);
                }
            }
            catch (Exception ex) { Check("pattern window layout", false, ex.ToString()); }
            finally { Ui.Scale = previousScale; GlobalSettings.Workspace = previous; }
        }

        static void CheckPatternWindowGeometry(string tag, TableLayoutPanel charts, TableLayoutPanel right)
        {
            int available = charts.ClientSize.Width - charts.Padding.Horizontal;
            int divider = (int)Math.Ceiling(charts.ColumnStyles[1].Width);
            var main = (MainForm)charts.FindForm();
            const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            var grid = (DataGridView)Field(main, "_grid", hidden);
            var mapped = (DataGridView)Field(main, "_mapGrid", hidden);
            int expected = Math.Max(main.PatternEditorMinimumWidth,
                Math.Min(available * GlobalSettings.Workspace.PatternWidth / 10000, available - divider - Ui.S(300)));
            int[] widths = charts.GetColumnWidths();
            Check(tag + ": current column grid and right region agree",
                (int)charts.ColumnStyles[0].Width == expected && widths[0] == expected &&
                right.Left == charts.Padding.Left + expected + widths[1] && right.Right <= charts.ClientSize.Width - charts.Padding.Right &&
                right.Width >= Math.Min(Ui.S(300), available - divider - main.PatternEditorMinimumWidth),
                "available=" + available + " expected=" + expected + " style=" + charts.ColumnStyles[0].Width +
                " grid=" + string.Join(",", widths) + " right=" + right.Bounds);
            Check(tag + ": both tables fit in the pattern column at its current width",
                AllGridColumnsFit(grid) && AllGridColumnsFit(mapped),
                "left=" + widths[0] + " ordinary=" + grid.ClientSize.Width + " mapping=" + mapped.ClientSize.Width);
        }
    }
}
