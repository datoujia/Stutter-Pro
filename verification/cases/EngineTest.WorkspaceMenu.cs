using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        // Model a native button gesture without moving the shared desktop pointer.
        // Supply its known HWND to the same close policy that the live entry calls
        // with WindowFromPoint(GetMessagePos), then use WinForms' real modal filter.
        static bool WorkspaceMenuMouseClick(Button button, bool doubleClick)
        {
            const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            var form = (MainForm)button.FindForm();
            var menu = (ContextMenuStrip)typeof(MainForm).GetField("_workspaceMenu", hidden).GetValue(form);
            MethodInfo policy = typeof(MainForm).GetMethod("KeepWorkspaceMenuForButtonClick", hidden);
            ToolStripDropDownClosingEventHandler knownTarget = delegate(object sender, ToolStripDropDownClosingEventArgs e)
            { if (policy != null) policy.Invoke(form, new object[] { e, button.Handle, MouseButtons.Left }); };
            if (menu != null) menu.Closing += knownTarget;
            Message down = Message.Create(button.Handle, doubleClick ? 0x0203 : 0x0201,
                new IntPtr(1), new IntPtr(0x00040004));
            bool consumed;
            try { consumed = Application.FilterMessage(ref down); }
            finally { if (menu != null) menu.Closing -= knownTarget; }
            Message up = Message.Create(button.Handle, 0x0202, IntPtr.Zero, new IntPtr(0x00040004));
            bool upConsumed = Application.FilterMessage(ref up);
            if (!consumed && !upConsumed) button.PerformClick();
            return consumed;
        }

        static void TestWorkspaceMenuLifecycle()
        {
            const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            WorkspaceLayout previous = GlobalSettings.Workspace;
            bool previousSourcePlot = GlobalSettings.ShowMappingSourcePlot;
            MainForm form = null;
            ContextMenuStrip ownedMenu = null;
            try
            {
                form = new MainForm();
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-20000, -20000);
                form.Show(); Application.DoEvents();
                var button = (Button)typeof(MainForm).GetField("_layoutMenuButton", hidden).GetValue(form);
                var menuField = typeof(MainForm).GetField("_workspaceMenu", hidden);
                string initial = GlobalSettings.Workspace.Encode();
                int closed = 0; bool aliveInsideClosed = true;
                foreach (MainForm.EditorView view in new[] { MainForm.EditorView.Pattern, MainForm.EditorView.Beatmap })
                {
                    form.SwitchView(view); button.PerformClick();
                    var menu = (ContextMenuStrip)menuField.GetValue(form);
                    if (ownedMenu == null)
                    {
                        ownedMenu = menu;
                        menu.Closed += delegate { closed++; aliveInsideClosed &= !menu.IsDisposed; };
                    }
                    int available = 0;
                    foreach (ToolStripItem item in menu.Items) if (item.Available) available++;
                    Check("workspace menu: correct entries " + view,
                        menu.Visible && available == (view == MainForm.EditorView.Beatmap ? 9 : 1), "available=" + available);
                    Check("workspace menu: one owner across views " + view, menu == ownedMenu, "");
                    typeof(ToolStripDropDown).GetMethod("ProcessDialogKey", hidden).Invoke(menu, new object[] { Keys.Escape });
                    Check("workspace menu: native Escape closes without disposing " + view,
                        !menu.Visible && !menu.IsDisposed && !form.IsDisposed, "");
                    WorkspaceMenuMouseClick(button, false);
                    bool closeGestureConsumed = WorkspaceMenuMouseClick(button, false);
                    Check("workspace menu: second native mouse gesture closes without reopening " + view,
                        !closeGestureConsumed && !menu.Visible && !menu.IsDisposed, "consumed=" + closeGestureConsumed + " visible=" + menu.Visible);
                    bool nextGestureConsumed = WorkspaceMenuMouseClick(button, false);
                    Check("workspace menu: next immediate mouse gesture opens " + view,
                        !nextGestureConsumed && menu.Visible, "consumed=" + nextGestureConsumed);
                    bool doubleGestureConsumed = WorkspaceMenuMouseClick(button, true);
                    Check("workspace menu: double-click down also closes exactly once " + view,
                        !doubleGestureConsumed && !menu.Visible, "consumed=" + doubleGestureConsumed);
                    button.PerformClick();
                    Message outside = Message.Create(form.Handle, 0x0201, new IntPtr(1), new IntPtr(0x00040004));
                    Application.FilterMessage(ref outside);
                    Check("workspace menu: modal mouse filter closes without disposing " + view,
                        !menu.Visible && !menu.IsDisposed, "");
                    bool stable = true;
                    for (int i = 0; i < 24; i++)
                    {
                        stable &= !WorkspaceMenuMouseClick(button, false) && menu.Visible && ReferenceEquals(menu, menuField.GetValue(form));
                        stable &= !WorkspaceMenuMouseClick(button, false) && !menu.Visible && !menu.IsDisposed;
                        stable &= !WorkspaceMenuMouseClick(button, false) && menu.Visible;
                        Application.FilterMessage(ref outside);
                        stable &= !menu.Visible && !menu.IsDisposed;
                        // Keyboard/accessibility Click after an outside close is independent.
                        button.PerformClick();
                        stable &= menu.Visible;
                        button.PerformClick();
                        stable &= !menu.Visible;
                    }
                    Check("workspace menu: immediate native toggle, outside close and keyboard open " + view, stable, "24 cycles, no delay");
                }
                MethodInfo closePolicy = typeof(MainForm).GetMethod("KeepWorkspaceMenuForButtonClick", hidden);
                var ownLeft = new ToolStripDropDownClosingEventArgs(ToolStripDropDownCloseReason.AppClicked);
                var ownRight = new ToolStripDropDownClosingEventArgs(ToolStripDropDownCloseReason.AppClicked);
                var otherLeft = new ToolStripDropDownClosingEventArgs(ToolStripDropDownCloseReason.AppClicked);
                var keyboard = new ToolStripDropDownClosingEventArgs(ToolStripDropDownCloseReason.Keyboard);
                closePolicy.Invoke(form, new object[] { ownLeft, button.Handle, MouseButtons.Left });
                closePolicy.Invoke(form, new object[] { ownRight, button.Handle, MouseButtons.Right });
                closePolicy.Invoke(form, new object[] { otherLeft, form.Handle, MouseButtons.Left });
                closePolicy.Invoke(form, new object[] { keyboard, button.Handle, MouseButtons.Left });
                Check("workspace menu: close policy matches only own left button gesture", ownLeft.Cancel && !ownRight.Cancel && !otherLeft.Cancel && !keyboard.Cancel, "");
                Check("workspace menu: Closed callback retains native handle lifetime", aliveInsideClosed && closed >= 100, "closed=" + closed);
                Check("workspace menu: dismiss/open leaves layout unchanged", GlobalSettings.Workspace.Encode() == initial, "");

                form.SwitchView(MainForm.EditorView.Beatmap);
                GlobalSettings.Workspace.Mode = WorkspaceDock.Sides;
                button.PerformClick(); ownedMenu.Items[2].PerformClick(); ownedMenu.Close(ToolStripDropDownCloseReason.ItemClicked);
                Check("workspace menu: dock command still executes", GlobalSettings.Workspace.Mode == WorkspaceDock.Hybrid, "");
                button.PerformClick();
                Check("workspace menu: current mode is refreshed on reopen", ((ToolStripMenuItem)ownedMenu.Items[2]).Checked, "");
                bool previousControls = GlobalSettings.Workspace.HideControls[2];
                ownedMenu.Items[4].PerformClick(); ownedMenu.Close(ToolStripDropDownCloseReason.ItemClicked);
                bool controls = GlobalSettings.Workspace.HideControls[2];
                button.PerformClick();
                Check("workspace menu: controls command toggles and check refreshes", controls != previousControls && ((ToolStripMenuItem)ownedMenu.Items[4]).Checked == !controls, "");
                bool previousManager = GlobalSettings.Workspace.HideManager[2];
                ownedMenu.Items[5].PerformClick(); ownedMenu.Close(ToolStripDropDownCloseReason.ItemClicked);
                bool manager = GlobalSettings.Workspace.HideManager[2];
                button.PerformClick();
                Check("workspace menu: manager command toggles and check refreshes", manager != previousManager && ((ToolStripMenuItem)ownedMenu.Items[5]).Checked == !manager, "");
                var plotCommand = (ToolStripMenuItem)ownedMenu.Items["mappingSourcePlot"];
                var mappingPanel = (MappingManagerPanel)Field(form, "_mappingManager", hidden);
                Check("workspace menu: mapping source plot is enabled by default", plotCommand.Checked && mappingPanel.ShowSourcePlot, "");
                plotCommand.PerformClick(); ownedMenu.Close(ToolStripDropDownCloseReason.ItemClicked);
                GlobalSettings.Load(); button.PerformClick();
                Check("workspace menu: mapping plot setting round trips and removes the plot", !GlobalSettings.ShowMappingSourcePlot &&
                    !plotCommand.Checked && !mappingPanel.ShowSourcePlot, "");
                plotCommand.PerformClick(); ownedMenu.Close(ToolStripDropDownCloseReason.ItemClicked);
                GlobalSettings.Load(); button.PerformClick();
                Check("workspace menu: restoring the mapping plot round trips", GlobalSettings.ShowMappingSourcePlot &&
                    plotCommand.Checked && mappingPanel.ShowSourcePlot, "");
                for (int i = 0; i < 3; i++)
                {
                    ownedMenu.Items[i].PerformClick(); ownedMenu.Close(ToolStripDropDownCloseReason.ItemClicked);
                    button.PerformClick();
                    bool checkedWhenDocked = plotCommand.Checked;
                    plotCommand.PerformClick(); ownedMenu.Close(ToolStripDropDownCloseReason.ItemClicked);
                    bool removed = !mappingPanel.ShowSourcePlot && mappingPanel.PlotBounds.IsEmpty;
                    button.PerformClick();
                    bool uncheckedWhenHidden = !plotCommand.Checked;
                    plotCommand.PerformClick(); ownedMenu.Close(ToolStripDropDownCloseReason.ItemClicked);
                    button.PerformClick();
                    Check("workspace menu: mapping plot toggles in " + (WorkspaceDock)i,
                        GlobalSettings.Workspace.Index == i && checkedWhenDocked && removed && uncheckedWhenHidden &&
                        plotCommand.Checked && !mappingPanel.PlotBounds.IsEmpty, "");
                }
                GlobalSettings.Workspace.Side[2] = 2222; GlobalSettings.Workspace.Tray[2] = 3333;
                GlobalSettings.Workspace.Manager[2] = 4444;
                ownedMenu.Items[ownedMenu.Items.Count - 1].PerformClick(); ownedMenu.Close(ToolStripDropDownCloseReason.ItemClicked);
                var defaults = new WorkspaceLayout();
                Check("workspace menu: beatmap reset keeps current mode and resets its dimensions",
                    GlobalSettings.Workspace.Mode == WorkspaceDock.Hybrid && GlobalSettings.Workspace.Side[2] == defaults.Side[2] &&
                    GlobalSettings.Workspace.Tray[2] == defaults.Tray[2] && GlobalSettings.Workspace.Manager[2] == defaults.Manager[2] &&
                    !GlobalSettings.Workspace.HideControls[2] && !GlobalSettings.Workspace.HideManager[2], "");
                form.SwitchView(MainForm.EditorView.Pattern);
                GlobalSettings.Workspace.PatternWidth = 6000; GlobalSettings.Workspace.NoteHeight = 240;
                button.PerformClick(); ownedMenu.Items[ownedMenu.Items.Count - 1].PerformClick(); ownedMenu.Close(ToolStripDropDownCloseReason.ItemClicked);
                Check("workspace menu: pattern reset still executes", GlobalSettings.Workspace.PatternWidth == defaults.PatternWidth &&
                    GlobalSettings.Workspace.NoteHeight == defaults.NoteHeight, "");
                string persisted = GlobalSettings.Workspace.Encode(); GlobalSettings.Load();
                Check("workspace menu: commands persist unchanged workspace format", GlobalSettings.Workspace.Encode() == persisted, "");
                button.PerformClick();
                foreach (Doc project in (List<Doc>)typeof(MainForm).GetField("_docs", hidden).GetValue(form)) project.Dirty = false;
                form.Close(); Application.DoEvents();
                Check("workspace menu: closing owner releases an open menu", form.IsDisposed && ownedMenu.IsDisposed && menuField.GetValue(form) == null, "");
                using (var unopened = new MainForm())
                {
                    unopened.Dispose();
                    Check("workspace menu: disposing before first open needs no menu", unopened.IsDisposed && menuField.GetValue(unopened) == null, "");
                }
            }
            catch (Exception ex) { Check("workspace menu: lifecycle completes without exception", false, ex.ToString()); }
            finally
            {
                if (form != null) form.Dispose();
                GlobalSettings.ShowMappingSourcePlot = previousSourcePlot;
                GlobalSettings.Workspace = previous;
            }
        }
    }
}
