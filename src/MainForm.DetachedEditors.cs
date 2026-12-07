using System;
using System.Drawing;
using System.Windows.Forms;

namespace StutterPro
{
    partial class MainForm
    {
        DetachedEditor _patternWindow, _beatmapWindow;
        bool _movingEditor;

        DetachedEditor WindowFor(EditorView view)
        {
            return view == EditorView.Pattern ? _patternWindow : _beatmapWindow;
        }

        bool IsEditorWindow(Form form)
        {
            return form != null && (form == this || form == _patternWindow || form == _beatmapWindow);
        }

        Control FocusedEditorControl
        {
            get
            {
                var window = WindowFor(_view);
                return window != null && window.ContainsFocus ? window.ActiveControl : ActiveControl;
            }
        }

        void AttachEditorMenu(Button button, EditorView view)
        {
            var menu = Ui.CreateContextMenu();
            var action = menu.Items.Add(L.T("独立窗口", "Detach Window"));
            var simultaneous = new ToolStripMenuItem(L.T("同时显示", "Show Both")) { Name = "showBothEditors" };
            menu.Items.Add(simultaneous);
            simultaneous.Click += delegate { SetCombinedEditors(!_combinedEditors); };
            menu.Opening += delegate
            {
                simultaneous.Checked = _combinedEditors;
                action.Text = WindowFor(view) == null ? L.T("独立窗口", "Detach Window") : L.T("恢复到主窗口", "Dock in Main Window");
            };
            action.Click += delegate
            {
                var window = WindowFor(view);
                if (window == null) DetachEditor(view); else window.Close();
            };
            button.ContextMenuStrip = menu;
            button.Disposed += delegate { menu.Dispose(); };
        }

        void ShowEditor(EditorView view)
        {
            if (_combinedEditors) SetCombinedEditors(false);
            var window = WindowFor(view);
            if (window != null)
            {
                if (window.WindowState == FormWindowState.Minimized) window.WindowState = FormWindowState.Normal;
                window.Activate();
            }
            SwitchView(view);
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            if (_movingEditor || HasMappingEditor || WindowFor(_view) == null) return;
            var other = _view == EditorView.Pattern ? EditorView.Beatmap : EditorView.Pattern;
            if (WindowFor(other) == null) SwitchView(other);
        }

        void DetachEditor(EditorView view)
        {
            if (WindowFor(view) != null || HasMappingEditor) return;
            if (_combinedEditors) SetCombinedEditors(false);
            SwitchView(view);
            if (_view != view) return;
            var window = new DetachedEditor(this, view);
            EnablePackageDrop(window);
            bool pattern = view == EditorView.Pattern;
            _movingEditor = true;
            try
            {
                if (pattern) _patternWindow = window; else _beatmapWindow = window;
                window.Body.Controls.Add(pattern ? (Control)_patternHost : _beatmapHost, 0, 0);
                if (!pattern) window.Body.Controls.Add(_beatmapTabs, 0, 1);
                ApplyView();
                window.Show();
            }
            finally { _movingEditor = false; }
        }

        void RestoreEditor(DetachedEditor window, EditorView view)
        {
            if (WindowFor(view) != window || IsDisposed || Disposing) return;
            bool pattern = view == EditorView.Pattern;
            _movingEditor = true;
            try
            {
                if (pattern) _patternWindow = null; else _beatmapWindow = null;
                _rootPanel.Controls.Add(pattern ? (Control)_patternHost : _beatmapHost, 0, 2);
                if (!pattern) _rootPanel.Controls.Add(_beatmapTabs, 0, 3);
                if (_view != view) SwitchView(view); else ApplyView();
            }
            finally { _movingEditor = false; }
        }

        sealed class DetachedEditor : Form
        {
            readonly MainForm owner;
            readonly EditorView view;
            internal readonly TableLayoutPanel Body;

            internal DetachedEditor(MainForm owner, EditorView view)
            {
                this.owner = owner;
                this.view = view;
                Text = (view == EditorView.Pattern ? L.T("图案", "Pattern") : L.T("谱面", "Beatmap")) + " · Stutter Pro";
                Icon = owner.Icon;
                KeyPreview = true;
                BackColor = Ui.Bg;
                StartPosition = FormStartPosition.Manual;
                MinimumSize = new Size(Ui.S(560), Ui.S(360));
                UpdatePatternMinimumWidth();
                ClientSize = new Size(Math.Min(owner.ClientSize.Width, Ui.S(1180)), Math.Min(owner.ClientSize.Height, Ui.S(800)));
                var screen = Screen.FromControl(owner).WorkingArea;
                Location = new Point(Math.Max(screen.Left, Math.Min(screen.Right - Width, owner.Left + (owner.Width - Width) / 2)),
                    Math.Max(screen.Top, Math.Min(screen.Bottom - Height, owner.Top + (owner.Height - Height) / 2)));
                Body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
                Body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                Body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                Body.RowStyles.Add(new RowStyle(SizeType.Absolute, view == EditorView.Pattern ? 0 : Ui.S(28)));
                Body.RowStyles.Add(new RowStyle(SizeType.Absolute, Ui.S(31)));
                var restore = new Button { Text = L.T("恢复到主窗口 (F12)", "Dock in Main Window (F12)"), AutoSize = true, Anchor = AnchorStyles.Right,
                    Font = Ui.UiFont, FlatStyle = FlatStyle.Flat, ForeColor = Ui.Text, BackColor = Ui.CardBg };
                restore.Click += delegate { Close(); };
                Body.Controls.Add(restore, 0, 2);
                Controls.Add(Body);
            }

            internal void UpdatePatternMinimumWidth()
            {
                if (view != EditorView.Pattern) return;
                MinimumSize = new Size(owner.FullPatternEditorMinimumWidth + Width - ClientSize.Width,
                    MinimumSize.Height);
            }

            protected override void OnActivated(EventArgs e)
            {
                base.OnActivated(e);
                if (!owner._movingEditor && !owner.HasMappingEditor) owner.SwitchView(view);
            }

            protected override bool ProcessCmdKey(ref Message msg, Keys key)
            {
                if (key == Keys.F12) { Close(); return true; }
                if (key == (Keys.Control | Keys.S)) { if (!owner.HasMappingEditor) owner.SaveDoc(false); return true; }
                if (key == (Keys.Control | Keys.Enter) && view == EditorView.Pattern) { owner.CopyOutput(); return true; }
                return owner.ProcessCmdKey(ref msg, key) || base.ProcessCmdKey(ref msg, key);
            }

            protected override bool ProcessDialogKey(Keys key)
            {
                if (view == EditorView.Pattern && (key == Keys.Enter || key == Keys.Escape)
                    && (owner._grid.IsInlineEditing || ActiveControl == owner._base || ActiveControl == owner._offset))
                    return owner.ProcessDialogKey(key);
                return base.ProcessDialogKey(key);
            }

            protected override bool ProcessKeyPreview(ref Message message)
            {
                var key = (Keys)message.WParam.ToInt32() | ModifierKeys;
                return owner.TryRouteToolShortcut(ref message, key) || base.ProcessKeyPreview(ref message);
            }

            protected override void OnFormClosing(FormClosingEventArgs e)
            {
                base.OnFormClosing(e);
                if (owner.HasMappingEditor && e.CloseReason == CloseReason.UserClosing) e.Cancel = true;
                if (!e.Cancel) owner.RestoreEditor(this, view);
            }
        }
    }
}
