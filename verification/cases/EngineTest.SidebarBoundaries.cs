using System;
using System.Drawing;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        static void WaitSidebarAnimation(SidebarHost side)
        {
            for (int i = 0; i < 100 && side.AnimRunning; i++)
            {
                Application.DoEvents();
                Thread.Sleep(5);
            }
        }

        static void DragSidebarBoundary(SidebarChild pane, int offset)
        {
            pane.BeginResize();
            pane.ResizeBy(offset);
            pane.EndResize();
        }

        static bool SidebarTiled(SidebarHost side)
        {
            int top = 0;
            foreach (var child in side.Items)
            {
                if (child.Top != top || child.Left != 0 || child.Width != side.ClientSize.Width) return false;
                top = child.Bottom + Ui.S(2);
            }
            return top - Ui.S(2) == side.ClientSize.Height;
        }

        static void CheckSidebarBoundaryCases(MainForm form, SidebarHost side)
        {
            string original = form.SerializeChartSidebarLayoutOnly();
            var parent = (Panel)side.Parent;
            var file = side.Find("file");
            var effects = side.Find("effects");
            var tempo = side.Find("tempo");
            try
            {
                Check("sidebar: viewport and content share bounds without outer scrollbars",
                    !parent.AutoScroll && !parent.HorizontalScroll.Visible && !parent.VerticalScroll.Visible
                    && parent.ClientRectangle == side.Bounds && SidebarTiled(side), side.Bounds.ToString());

                // A queued move can arrive after the physical pointer already
                // reached its destination. Both events carry their own position.
                var grip = (Control)typeof(SidebarChild).GetField("_grip", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(file);
                Point start = new Point(grip.Width / 2, grip.Height / 2);
                int initialBoundary = file.Bottom;
                int shift = Ui.S(16);
                const BindingFlags events = BindingFlags.Instance | BindingFlags.NonPublic;
                typeof(Control).GetMethod("OnMouseDown", events).Invoke(grip, new object[] { new MouseEventArgs(MouseButtons.Left, 1, start.X, start.Y, 0) });
                typeof(Control).GetMethod("OnMouseMove", events).Invoke(grip, new object[] { new MouseEventArgs(MouseButtons.Left, 0, start.X, start.Y + shift, 0) });
                typeof(Control).GetMethod("OnMouseUp", events).Invoke(grip, new object[] { new MouseEventArgs(MouseButtons.Left, 1, start.X, start.Y, 0) });
                Check("sidebar: queued mouse events move and release the actual divider",
                    Math.Abs(file.Bottom - initialBoundary - shift) <= 1 && !file.IsResizing && !grip.Capture
                    && SidebarTiled(side), file.Bounds.ToString());

                form.ApplyChartSidebarSettings("A1;order=file,effects,tempo;h=8192,8192,8192;c=0,0,0");
                WaitSidebarAnimation(side);
                int fixedTop = tempo.Top;
                DragSidebarBoundary(file, side.Height);
                Check("sidebar: first boundary clamps its neighbor and keeps third fixed",
                    effects.Height == Ui.S(48) && tempo.Top == fixedTop && SidebarTiled(side), effects.Bounds.ToString());
                string saved = form.SerializeChartSidebarLayoutOnly();
                int split = file.Bottom;
                form.ApplyChartSidebarSettings("A1;order=file,effects,tempo;h=180,465,96");
                form.ApplyChartSidebarSettings(saved);
                WaitSidebarAnimation(side);
                Check("sidebar: extreme saved weights round-trip after dragging",
                    Math.Abs(file.Bottom - split) <= 1 && tempo.Top == fixedTop && SidebarTiled(side), saved);

                effects.ToggleCollapsed();
                WaitSidebarAnimation(side);
                int header = effects.Height, fileHeight = file.Height, tempoHeight = tempo.Height;
                DragSidebarBoundary(file, -Ui.S(18));
                Check("sidebar: boundary redistributes across a collapsed header",
                    effects.Height == header && header == Ui.S(SidebarChild.DesignHeaderHeight)
                    && Math.Abs(file.Height - fileHeight + Ui.S(18)) <= 1
                    && Math.Abs(tempo.Height - tempoHeight - Ui.S(18)) <= 1 && SidebarTiled(side), effects.Bounds.ToString());

                tempo.ToggleCollapsed();
                WaitSidebarAnimation(side);
                file.ToggleCollapsed();
                Check("sidebar: remaining expanded area always fills the left dock",
                    !file.Collapsed && side.ExpandedCount == 1 && SidebarTiled(side), file.Bounds.ToString());
                form.ApplyChartSidebarSettings("A1;order=tempo,effects,file;h=48,48,48;c=1,1,1");
                WaitSidebarAnimation(side);
                Check("sidebar: old fully collapsed settings reopen first in saved order",
                    !tempo.Collapsed && side.ExpandedCount == 1 && SidebarTiled(side), tempo.Bounds.ToString());
                form.ApplyChartSidebarSettings("A1;order=tempo,file,effects;h=48,48,48;c=0,0,0");
                WaitSidebarAnimation(side);
                int untouched = tempo.Height;
                int initial = file.Height;
                DragSidebarBoundary(file, Ui.S(20));
                Check("sidebar: equal minimum preferences and reordered second boundary",
                    tempo.Height == untouched && Math.Abs(file.Height - initial - Ui.S(20)) <= 1
                    && SidebarTiled(side), file.Bounds.ToString());
            }
            finally
            {
                form.ApplyChartSidebarSettings(original);
                WaitSidebarAnimation(side);
            }
        }
    }
}
