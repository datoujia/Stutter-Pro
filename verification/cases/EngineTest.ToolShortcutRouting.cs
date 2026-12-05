using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        const BindingFlags TkrPrivate = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        [DllImport("user32.dll", EntryPoint = "PostMessageW")]
        static extern bool TkrPost(IntPtr window, int message, IntPtr key, IntPtr data);
        [DllImport("user32.dll", EntryPoint = "SendMessageW")]
        static extern IntPtr TkrSend(IntPtr window, int message, IntPtr key, IntPtr data);
        [DllImport("user32.dll", EntryPoint = "SetActiveWindow")]
        static extern IntPtr TkrActivate(IntPtr window);
        [DllImport("user32.dll", EntryPoint = "IsWindowEnabled")]
        static extern bool TkrWindowEnabled(IntPtr window);
        [DllImport("user32.dll", EntryPoint = "GetFocus")]
        static extern IntPtr TkrFocusWindow();
        [DllImport("user32.dll", EntryPoint = "GetKeyboardState")]
        static extern bool TkrReadKeyboard([Out] byte[] state);
        [DllImport("user32.dll", EntryPoint = "SetKeyboardState")]
        static extern bool TkrWriteKeyboard(byte[] state);

        sealed class TkrInputControl : Control
        {
            internal int KeyDowns;
            protected override bool ProcessCmdKey(ref Message message, Keys key) { return false; }
            protected override bool IsInputKey(Keys key) { return true; }
            protected override void OnKeyDown(KeyEventArgs e) { KeyDowns++; base.OnKeyDown(e); }
        }

        static object TkrField(object value, string name)
        { return value.GetType().GetField(name, TkrPrivate).GetValue(value); }
        static object TkrCall(object value, string name, params object[] args)
        { return value.GetType().GetMethod(name, TkrPrivate).Invoke(value, args); }

        static void TkrKey(Control target, Keys key, bool repeat)
        {
            long flags = 1 | (repeat ? 0x40000000L : 0);
            Check("tool keys posted native keydown", TkrPost(target.Handle, 0x100, new IntPtr((int)key), new IntPtr(flags)), "target=" + target.GetType().Name);
            Application.DoEvents();
            if (!target.IsDisposed) TkrPost(target.Handle, 0x101, new IntPtr((int)key), new IntPtr(unchecked((int)0xc0000001)));
            Application.DoEvents();
        }

        static void TestToolShortcutRouting()
        {
            Console.WriteLine("---- 98. Tool shortcut real-message routing ----");
            var modes = (MappingToolMode[])Enum.GetValues(typeof(MappingToolMode));
            var before = new Dictionary<MappingToolMode, Keys>();
            foreach (MappingToolMode mode in modes) before[mode] = GlobalSettings.ToolShortcutFor(mode);
            string oldGpu = Environment.GetEnvironmentVariable("SP_GPU_PREVIEW_PROBE");
            try
            {
                Environment.SetEnvironmentVariable("SP_GPU_PREVIEW_PROBE", "0");
                string error;
                foreach (MappingToolMode mode in modes) GlobalSettings.TrySetToolShortcut(mode, Keys.None, out error);
                for (int i = 0; i < modes.Length; i++)
                    Check("tool keys fixture binding " + modes[i], GlobalSettings.TrySetToolShortcut(modes[i], Keys.D1 + i, out error), error);
                using (var inactive = new MainForm())
                {
                    Message key = Message.Create(inactive.Handle, 0x100, new IntPtr((int)Keys.D2), new IntPtr(1));
                    Check("tool keys production foreground policy rejects inactive window",
                        !(bool)TkrCall(inactive, "IsToolShortcutForeground")
                        && !(bool)TkrCall(inactive, "TryRouteToolShortcut", key, Keys.D2), "");
                }
                using (var form = new MainForm(delegate { return true; }))
                {
                    form.StartPosition = FormStartPosition.Manual;
                    form.Location = new Point(-20000, -20000);
                    form.ShowInTaskbar = false;
                    form.Show(); form.SwitchView(MainForm.EditorView.Beatmap);
                    string chart = Path.GetFullPath(SampleChartPath);
                    Check("tool keys load production chart", form.LoadBeatmapFile(chart), chart);
                    var preview = (BeatmapPreview)TkrField(form, "_beatmapPreview");
                    var toolbar = (MappingToolBar)TkrField(form, "_mappingTools");
                    int requests = 0;
                    toolbar.ModeRequested += delegate { requests++; };
                    TkrActivate(form.Handle); preview.Focus(); Application.DoEvents();
                    Check("tool keys real native focus with isolated foreground policy", preview.ContainsFocus
                        && (bool)TkrCall(form, "IsToolShortcutForeground"), "nativeFocus=" + preview.ContainsFocus);
                    form.SvTrackProject.Dirty = false;
                    TkrKey(preview, Keys.D2, false);
                    Check("tool keys preview command switches normally", form.MappingTool == SvMappingTool.Ordinary
                        && requests == 1 && form.SvTrackProject.Dirty, "requests=" + requests);
                    TkrKey(preview, Keys.D5, true);
                    Check("tool keys held key cannot switch tools", form.MappingTool == SvMappingTool.Ordinary && requests == 1, "");
                    TkrKey(preview, Keys.D5, false);
                    Check("tool keys fresh press updates current page", form.MappingTool == SvMappingTool.Note
                        && form.SvTrackCurrentBeatmap.EditorTool == SvMappingTool.Note && requests == 2, "");
                    Message modified = Message.Create(preview.Handle, 0x100, new IntPtr((int)Keys.D2), new IntPtr(1));
                    Check("tool keys modifiers are not stripped", !(bool)TkrCall(form, "TryRouteToolShortcut", modified, Keys.Shift | Keys.D2)
                        && !(bool)TkrCall(form, "TryRouteToolShortcut", modified, Keys.Control | Keys.D2) && requests == 2, "");
                    var keyboard = new byte[256];
                    Check("tool keys reads isolated thread keyboard state", TkrReadKeyboard(keyboard), "");
                    try
                    {
                        foreach (Keys windows in new[] { Keys.LWin, Keys.RWin })
                        {
                            byte[] held = (byte[])keyboard.Clone(); held[(int)windows] = 0x80;
                            bool written = TkrWriteKeyboard(held);
                            Check("tool keys preserves Windows chord " + windows, written
                                && !(bool)TkrCall(form, "TryRouteToolShortcut", modified, Keys.D2) && requests == 2, "");
                        }
                    }
                    finally { TkrWriteKeyboard(keyboard); }

                    using (var input = new TkrInputControl { Size = new Size(30, 30), Location = new Point(1, 1) })
                    {
                        form.Controls.Add(input); input.BringToFront(); input.Focus();
                        TkrKey(input, Keys.D2, false);
                        Check("tool keys IsInputKey route uses KeyPreview once", form.MappingTool == SvMappingTool.Ordinary
                            && requests == 3 && input.KeyDowns == 0, "requests=" + requests + " childKeys=" + input.KeyDowns);
                    }
                    preview.Focus();
                    bool batch = toolbar.BatchEnabled;
                    bool composite = toolbar.CompositeEnabled;
                    toolbar.BatchEnabled = false;
                    toolbar.CompositeEnabled = false;
                    TkrKey(preview, Keys.D3, false);
                    Check("tool keys disabled mode respects toolbar gate", form.MappingTool == SvMappingTool.Ordinary && requests == 3, "");
                    TkrKey(preview, Keys.D4, false);
                    Check("tool keys disabled composite respects toolbar gate", form.MappingTool == SvMappingTool.Ordinary && requests == 3, "");
                    toolbar.BatchEnabled = batch;
                    toolbar.CompositeEnabled = composite;

                    using (var container = new Panel { Size = new Size(220, 180), Location = new Point(5, 5) })
                    using (var group = new GroupBox { Dock = DockStyle.Fill })
                    using (var text = new TextBox { Text = "", Location = new Point(5, 20) })
                    using (var combo = new ComboBox { Location = new Point(5, 60), DropDownStyle = ComboBoxStyle.DropDown })
                    using (var number = new NumericUpDown { Location = new Point(5, 100) })
                    {
                        form.Controls.Add(container); container.Controls.Add(group);
                        group.Controls.Add(text); group.Controls.Add(combo); group.Controls.Add(number); container.BringToFront();
                        text.Focus(); TkrKey(text, Keys.D5, false);
                        Check("tool keys nested text keeps typed character", requests == 3 && text.Text == "5", "text=" + text.Text);
                        text.ReadOnly = true; text.Focus(); TkrKey(text, Keys.D5, false);
                        Check("tool keys readonly text stays input focus", requests == 3 && text.Text == "5", "");
                        combo.Focus(); TkrKey(combo, Keys.D5, false);
                        Check("tool keys editable combo keeps native input", requests == 3 && combo.Text.IndexOf('5') >= 0, "combo=" + combo.Text);
                        number.Focus(); TkrKey(number, Keys.D5, false);
                        Check("tool keys numeric spinner does not switch", requests == 3, "");
                    }
                    using (var tree = new TreeView { LabelEdit = true, Size = new Size(200, 100), Location = new Point(3, 3) })
                    {
                        form.Controls.Add(tree); tree.BringToFront();
                        TreeNode node = tree.Nodes.Add("native label"); tree.SelectedNode = node;
                        tree.Focus(); node.BeginEdit(); Application.DoEvents();
                        IntPtr edit = TkrFocusWindow();
                        TkrPost(edit, 0x100, new IntPtr((int)Keys.D5), new IntPtr(1)); Application.DoEvents();
                        TkrPost(edit, 0x101, new IntPtr((int)Keys.D5), new IntPtr(unchecked((int)0xc0000001))); Application.DoEvents();
                        Check("tool keys native TreeView child Edit keeps label editing", node.IsEditing && requests == 3, "focus=" + edit);
                        node.EndEdit(true);
                    }
                    var bpm = (TextBox)TkrField(form, "_baseBpmBox");
                    string bpmBefore = bpm.Text;
                    bpm.Focus(); TkrKey(bpm, Keys.D5, false);
                    Check("tool keys production BPM editor keeps input", requests == 3 && bpm.ContainsFocus, "");
                    bpm.Text = bpmBefore;
                    preview.Focus(); Application.DoEvents();
                    preview.SetAverageSpeedEffect(true, 1);
                    string speedSettings = preview.SerializeAverageSpeedSettings();
                    TkrCall(preview, "BeginAverageSpeedEdit", 0);
                    var speedEditor = (TextBox)TkrField(preview, "_averageSpeedEditor");
                    TkrKey(speedEditor, Keys.D5, false);
                    Check("tool keys preview numeric editor retains input", requests == 3 && speedEditor.ContainsFocus && speedEditor.Text == "5", "");
                    TkrKey(speedEditor, Keys.Escape, false);
                    Check("tool keys preview edit Escape retains prior values", requests == 3 && !speedEditor.Visible
                        && preview.SerializeAverageSpeedSettings() == speedSettings, "");
                    preview.Focus();

                    int tab = form.SvTrackProject.ActiveBeatmapTab;
                    TkrCall(form, "RenameBeatmapTab", tab);
                    InlineNameEditor rename = InlineNameEditor.Active;
                    Check("tool keys production rename started", rename != null && rename.ContainsFocus, "");
                    if (rename != null)
                    {
                        TkrKey(rename, Keys.D5, false);
                        Check("tool keys inline rename keeps its character", requests == 3 && InlineNameEditor.Active == rename && rename.Text == "5", rename.Text);
                        TkrKey(rename, Keys.Escape, false);
                    }
                    preview.Focus();

                    using (ContextMenuStrip menu = Ui.CreateContextMenu())
                    {
                        menu.Items.Add("tool routing menu");
                        menu.Show(preview, new Point(10, 10)); Application.DoEvents();
                        Message command = Message.Create(preview.Handle, 0x100, new IntPtr((int)Keys.D5), new IntPtr(1));
                        bool handled = (bool)TkrCall(form, "TryRouteToolShortcut", command, Keys.D5);
                        Check("tool keys context menu blocks direct route", menu.Visible && !handled && requests == 3
                            && (bool)TkrCall(form, "ToolShortcutMenuOpen"), "");
                        TkrKey(preview, Keys.D5, false);
                        Check("tool keys menu message does not change tool", requests == 3, "");
                        menu.Close();
                    }
                    preview.Focus();
                    using (var modal = new Form { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-21000, -21000) })
                    using (var timer = new System.Windows.Forms.Timer { Interval = 30 })
                    {
                        bool checkedModal = false;
                        timer.Tick += delegate
                        {
                            timer.Stop();
                            try
                            {
                                Message command = Message.Create(preview.Handle, 0x100, new IntPtr((int)Keys.D5), new IntPtr(1));
                                bool handled = (bool)TkrCall(form, "TryRouteToolShortcut", command, Keys.D5);
                                checkedModal = !TkrWindowEnabled(form.Handle) && !handled && requests == 3;
                            }
                            finally { modal.Close(); }
                        };
                        timer.Start(); modal.ShowDialog(form);
                        Check("tool keys owned modal blocks main window", checkedModal, "");
                    }
                    form.Activate(); preview.Focus();

                    Rectangle speed = preview.SpeedTrackRect;
                    Point pointer = new Point(speed.Left + speed.Width / 2, speed.Top);
                    IntPtr coordinates = new IntPtr((pointer.Y << 16) | (pointer.X & 0xffff));
                    TkrSend(preview.Handle, 0x201, new IntPtr(1), coordinates);
                    Check("tool keys production speed drag captured", preview.IsDragging && preview.Capture, "");
                    TkrKey(preview, Keys.D5, false);
                    Check("tool keys active drag cannot change tool", requests == 3, "");
                    TkrSend(preview.Handle, 0x202, IntPtr.Zero, coordinates);
                    TkrKey(preview, Keys.D5, false);
                    Check("tool keys fresh key works after release", form.MappingTool == SvMappingTool.Note && requests == 4 && !preview.IsDragging, "");
                    TkrKey(preview, Keys.Space, false);
                    bool playing = preview.IsPlaying;
                    TkrKey(preview, Keys.Space, true);
                    Check("tool keys existing Space and repeat still play", playing && preview.IsPlaying && requests == 4, "");
                    TkrKey(preview, Keys.Space, false);
                    Check("tool keys Space pauses normally", !preview.IsPlaying && requests == 4, "");
                    Message undo = Message.Create(preview.Handle, 0x100, new IntPtr((int)Keys.Z), new IntPtr(1));
                    object[] undoArgs = { undo, Keys.Control | Keys.Z };
                    Check("tool keys existing Ctrl+Z remains handled", (bool)typeof(MainForm).GetMethod("ProcessCmdKey", TkrPrivate).Invoke(form, undoArgs)
                        && requests == 4, "");

                    TkrCall(form, "NewBeatmapTab"); preview.Focus();
                    Check("tool keys new page starts with pointer", form.MappingTool == SvMappingTool.SelectEdit, "");
                    TkrKey(preview, Keys.D8, false);
                    Check("tool keys layout shortcut uses normal preview state", form.MappingTool == SvMappingTool.LayoutAdjustment && preview.LayoutAdjustmentActive, "");
                    string secondId = form.SvTrackProject.BeatmapTabs[form.SvTrackProject.ActiveBeatmapTab].BeatmapId;
                    TkrCall(form, "SwitchBeatmapTab", tab); preview.Focus();
                    Check("tool keys page restores its stored tool", form.MappingTool == SvMappingTool.Note && !preview.LayoutAdjustmentActive, "");
                    string firstId = form.SvTrackProject.BeatmapTabs[form.SvTrackProject.ActiveBeatmapTab].BeatmapId;
                    string savedPath = Path.Combine(Path.GetTempPath(), "tool-shortcut-pages.svproj");
                    form.SvTrackProject.Path = savedPath;
                    Check("tool keys normal project save succeeds", (bool)TkrCall(form, "SaveDoc", false), "");
                    Doc saved = ProjectFile.Load(savedPath);
                    Check("tool keys requests persist per page through save", saved.FindBeatmapById(firstId).EditorTool == SvMappingTool.Note
                        && saved.FindBeatmapById(secondId).EditorTool == SvMappingTool.LayoutAdjustment, "");
                    form.SwitchView(MainForm.EditorView.Pattern);
                    Message outside = Message.Create(form.Handle, 0x100, new IntPtr((int)Keys.D2), new IntPtr(1));
                    int count = requests;
                    Check("tool keys pattern page blocks route", !(bool)TkrCall(form, "TryRouteToolShortcut", outside, Keys.D2) && requests == count, "");
                }
            }
            finally
            {
                string error;
                foreach (MappingToolMode mode in modes) GlobalSettings.TrySetToolShortcut(mode, Keys.None, out error);
                foreach (MappingToolMode mode in modes) GlobalSettings.TrySetToolShortcut(mode, before[mode], out error);
                Environment.SetEnvironmentVariable("SP_GPU_PREVIEW_PROBE", oldGpu);
            }
        }
    }
}
