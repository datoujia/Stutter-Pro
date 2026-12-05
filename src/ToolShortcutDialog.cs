using System;
using System.Drawing;
using System.Windows.Forms;

namespace StutterPro
{
    /// <summary>Records a pending tool key; only an explicit save changes global settings.</summary>
    internal sealed class ToolShortcutDialog : Form
    {
        sealed class KeyRecorder : Control
        {
            internal Action<Keys> KeyRecorded;
            internal Action CancelRequested;
            internal string ValueText = L.T("等待按键…", "Waiting for a key…");

            internal KeyRecorder()
            {
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                    | ControlStyles.Selectable, true);
                TabStop = true;
                Font = Ui.UiFont;
                ImeMode = ImeMode.Disable;
                AccessibleName = L.T("下一键录入", "Press a key");
                AccessibleRole = AccessibleRole.HotkeyField;
                BackColor = Ui.FieldBg;
                ForeColor = Ui.Text;
            }

            void Record(Keys key)
            {
                if (key == Keys.Escape) { if (CancelRequested != null) CancelRequested(); return; }
                if (KeyRecorded != null) KeyRecorded(key);
            }

            protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
            {
                if (keyData == Keys.Tab || keyData == (Keys.Shift | Keys.Tab)) return base.ProcessCmdKey(ref msg, keyData);
                Record(keyData);
                return true;
            }

            protected override bool IsInputKey(Keys keyData) { return (keyData & Keys.KeyCode) != Keys.Tab; }

            protected override void OnKeyDown(KeyEventArgs e)
            {
                Record(e.KeyData);
                e.Handled = true;
                e.SuppressKeyPress = true;
            }

            protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Focus(); }
            protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
            protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.Clear(Ui.FieldBg);
                using (var pen = new Pen(Focused ? Ui.Accent : Ui.Border))
                    e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
                TextRenderer.DrawText(e.Graphics, L.T("下一键录入", "Press a key"), Ui.UiFont,
                    new Rectangle(Ui.S(10), Ui.S(5), Width - Ui.S(20), Ui.S(20)), Ui.Subtle,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(e.Graphics, ValueText, Ui.UiFont,
                    new Rectangle(Ui.S(10), Ui.S(25), Width - Ui.S(20), Height - Ui.S(29)), Ui.Text,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            }
        }

        readonly MappingToolMode _mode;
        readonly Label _current;
        readonly Label _status;
        readonly KeyRecorder _recorder;
        readonly Button _save;
        readonly Button _clear;
        Keys _pending;
        bool _hasPending;

        internal ToolShortcutDialog(MappingToolMode mode)
        {
            _mode = mode;
            Text = L.T("设置工具快捷键", "Set Tool Shortcut");
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedToolWindow;
            ShowInTaskbar = false;
            MaximizeBox = false;
            MinimizeBox = false;
            Font = Ui.UiFont;
            BackColor = Ui.PanelBg;
            ClientSize = new Size(Ui.S(356), Ui.S(266));

            var target = MakeLabel(L.T("目标工具：", "Tool: ") + ToolShortcutKeys.ToolName(mode), 16, 14, 324, 24);
            target.ForeColor = Ui.Text;
            _current = MakeLabel(CurrentKeyText(), 16, 42, 324, 22);
            _recorder = new KeyRecorder { Bounds = new Rectangle(16, 72, 324, 58), TabIndex = 0 };
            _recorder.KeyRecorded = RecordKey;
            _recorder.CancelRequested = delegate { DialogResult = DialogResult.Cancel; };
            Controls.Add(_recorder);
            MakeLabel(L.T("字母、数字、符号；Shift + 数字/符号。\r\nEnter 保存，Esc 取消。", "Letters, numbers, symbols, or Shift + number/symbol.\r\nEnter saves. Esc cancels."), 16, 138, 324, 36);
            _status = MakeLabel("", 16, 180, 324, 34);

            _clear = MakeButton(L.T("清除", "Clear"), 16, 225, 66, 28, 1);
            _clear.Enabled = GlobalSettings.ToolShortcutFor(mode) != Keys.None;
            _clear.Click += delegate { SetPendingClear(); };
            var cancel = MakeButton(L.T("取消", "Cancel"), 166, 225, 78, 28, 2);
            cancel.DialogResult = DialogResult.Cancel;
            _save = MakeButton(L.T("保存", "Save"), 262, 225, 78, 28, 3);
            _save.Enabled = false;
            _save.Click += delegate { SavePending(); };
            AcceptButton = _save;
            CancelButton = cancel;
            Ui.Apply(this);
            _save.BackColor = Ui.SelectedBg;
            _save.ForeColor = Ui.Accent;
            _save.FlatAppearance.BorderColor = Ui.AccentBorder;
            Shown += delegate { _recorder.Focus(); };
            InputLanguageChanged += delegate
            {
                _current.Text = CurrentKeyText();
                if (ToolShortcutKeys.IsAllowed(_pending)) _recorder.ValueText = ToolShortcutKeys.Display(_pending);
                _recorder.Invalidate();
            };
        }

        Label MakeLabel(string text, int x, int y, int width, int height)
        {
            var label = new Label { Text = text, UseMnemonic = false, Bounds = new Rectangle(x, y, width, height),
                Font = Ui.UiFont, ForeColor = Ui.Subtle, BackColor = Color.Transparent };
            Controls.Add(label);
            return label;
        }

        Button MakeButton(string text, int x, int y, int width, int height, int tab)
        {
            var button = new Button { Text = text, Bounds = new Rectangle(x, y, width, height), TabIndex = tab,
                Font = Ui.UiFont, FlatStyle = FlatStyle.Flat, BackColor = Ui.ButtonBg, ForeColor = Ui.Text,
                UseVisualStyleBackColor = false };
            button.FlatAppearance.BorderColor = Ui.Border;
            Controls.Add(button);
            return button;
        }

        string CurrentKeyText()
        {
            string key = ToolShortcutKeys.Display(GlobalSettings.ToolShortcutFor(_mode));
            return L.T("当前快捷键：", "Current shortcut: ") + (key.Length == 0 ? L.T("未设置", "None") : key);
        }

        internal void RecordKey(Keys key)
        {
            if (ToolShortcutKeys.WindowsKeyPressed) return;
            if (key == Keys.Enter && _hasPending) { SavePending(); return; }
            Keys code = key & Keys.KeyCode;
            if (code == Keys.ShiftKey || code == Keys.LShiftKey || code == Keys.RShiftKey) return;
            _hasPending = false;
            _save.Enabled = false;
            _pending = key;
            if (!ToolShortcutKeys.IsAllowed(key))
            {
                _recorder.ValueText = L.T("此键不可用", "Key unavailable");
                _status.ForeColor = Ui.Warn;
                _status.Text = L.T("请使用字母、数字或常用符号；\r\nShift 仅搭配顶排数字或符号。", "Use a letter, number, or symbol.\r\nShift works with top-row numbers and symbols.");
                _recorder.Invalidate();
                return;
            }
            _recorder.ValueText = ToolShortcutKeys.Display(key);
            _recorder.Invalidate();
            MappingToolMode occupied;
            if (GlobalSettings.TryGetToolForShortcut(key, out occupied) && occupied != _mode)
            {
                _status.ForeColor = Ui.Warn;
                _status.Text = L.T("已被「", "Already assigned to “") + ToolShortcutKeys.ToolName(occupied) + L.T("」占用，请换一个键。", "”. Choose another key.");
                return;
            }
            _hasPending = true;
            _save.Enabled = true;
            _status.ForeColor = Ui.Subtle;
            _status.Text = "";
        }

        internal void SetPendingClear()
        {
            _pending = Keys.None;
            _hasPending = true;
            _save.Enabled = true;
            _recorder.ValueText = L.T("清除绑定", "Clear shortcut");
            _status.ForeColor = Ui.Subtle;
            _status.Text = L.T("点击保存后，清除该工具当前的快捷键。", "Save to clear this tool’s shortcut.");
            _recorder.Invalidate();
        }

        internal bool SavePending()
        {
            if (!_hasPending) return false;
            string error;
            if (!GlobalSettings.TrySetToolShortcut(_mode, _pending, out error))
            {
                _status.ForeColor = Ui.Warn;
                _status.Text = error;
                _current.Text = CurrentKeyText();
                return false;
            }
            DialogResult = DialogResult.OK;
            return true;
        }

        internal DialogResult ShowNear(Form owner, Rectangle target)
        {
            StartPosition = FormStartPosition.Manual;
            Rectangle screen = Screen.FromRectangle(target).WorkingArea;
            int x = target.Left - Width - Ui.S(6);
            if (x < screen.Left) x = target.Right + Ui.S(6);
            Location = new Point(Math.Max(screen.Left, Math.Min(screen.Right - Width, x)),
                Math.Max(screen.Top, Math.Min(screen.Bottom - Height, target.Top)));
            return owner == null ? ShowDialog() : ShowDialog(owner);
        }
    }
}
