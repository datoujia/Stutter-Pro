using System;
using System.Drawing;
using System.Windows.Forms;

namespace StutterPro
{
    /// <summary>A short-lived text field over the name being edited. It never owns document data.</summary>
    internal sealed class InlineNameEditor : TextBox, IMessageFilter
    {
        static InlineNameEditor _active;
        readonly Control _host;
        readonly Func<Rectangle> _locate;
        readonly Func<string, bool> _commit;
        readonly Timer _watch = new Timer { Interval = 80 };
        readonly Rectangle _sourceBounds;
        bool _ending;
        bool _composing;

        internal static InlineNameEditor Active { get { return _active; } }

        internal static InlineNameEditor Begin(Control host, Func<Rectangle> locate, string initial,
            string label, Func<string, bool> commit)
        {
            if (_active != null) _active.End(false, false);
            if (host == null || host.IsDisposed || locate == null || commit == null) return null;
            Rectangle bounds = locate();
            if (bounds.Width < Ui.S(20) || bounds.Height <= 0) return null;
            var editor = new InlineNameEditor(host, locate, bounds, initial, label, commit);
            _active = editor;
            host.Controls.Add(editor);
            Application.AddMessageFilter(editor);
            editor.BringToFront();
            editor.Focus();
            editor.SelectAll();
            editor._watch.Start();
            return editor;
        }

        internal static void Cancel(Control host)
        {
            if (_active != null && ReferenceEquals(_active._host, host)) _active.End(false, false);
        }

        InlineNameEditor(Control host, Func<Rectangle> locate, Rectangle sourceBounds, string initial,
            string label, Func<string, bool> commit)
        {
            _host = host;
            _locate = locate;
            _commit = commit;
            _sourceBounds = sourceBounds;
            AccessibleName = label;
            ImeMode = ImeMode.NoControl;
            InputStyle.Apply(this);
            TextAlign = HorizontalAlignment.Left;
            Text = initial ?? "";
            int height = Math.Min(InputStyle.BoxHeight, host.ClientSize.Height);
            int top = Math.Max(0, Math.Min(host.ClientSize.Height - height,
                sourceBounds.Top + (sourceBounds.Height - height) / 2));
            Bounds = new Rectangle(sourceBounds.Left, top, sourceBounds.Width, height);
            LostFocus += delegate { End(true, false); };
            _watch.Tick += delegate
            {
                if (_host.IsDisposed || !_host.Visible || _locate() != _sourceBounds) End(false, false);
            };
        }

        internal void Accept() { End(true, true); }
        internal void Cancel() { End(false, false); }

        public bool PreFilterMessage(ref Message message)
        {
            bool mouseDown = message.Msg == 0x0201 || message.Msg == 0x0204 || message.Msg == 0x0207;
            bool wheel = message.Msg == 0x020A || message.Msg == 0x020E;
            if (!mouseDown && !wheel) return false;
            Control target = Control.FromChildHandle(message.HWnd);
            if (target == null || target == this || Contains(target) || target.FindForm() != _host.FindForm()) return false;
            // Complete before the target's click handler; never steal its click or focus it back.
            End(!wheel && !(target is ScrollBar), false);
            return false;
        }

        void End(bool commit, bool keepInvalid)
        {
            if (_ending || IsDisposed) return;
            _ending = true;
            _watch.Stop();
            // Detach before a commit: its refresh can rebuild this host or start another editor.
            if (ReferenceEquals(_active, this)) _active = null;
            bool validContext = !_host.IsDisposed && _locate() == _sourceBounds;
            bool accepted = !commit || !validContext || _commit((Text ?? "").Trim());
            if (!accepted && keepInvalid && !IsDisposed && !_host.IsDisposed)
            {
                _active = this;
                _ending = false;
                SelectAll();
                _watch.Start();
                return;
            }
            Dispose();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (!_composing && keyData == Keys.Enter) { Accept(); return true; }
            if (!_composing && keyData == Keys.Escape) { Cancel(); return true; }
            if (keyData == (Keys.Control | Keys.A)) { SelectAll(); return true; }
            if (keyData == (Keys.Control | Keys.Z)) { if (CanUndo) Undo(); return true; }
            Keys key = keyData & Keys.KeyCode;
            bool textCommand = key == Keys.Left || key == Keys.Right || key == Keys.Up || key == Keys.Down
                || key == Keys.Home || key == Keys.End || key == Keys.Back || key == Keys.Delete;
            if (textCommand || (keyData & (Keys.Control | Keys.Alt)) == 0
                || keyData == (Keys.Control | Keys.C) || keyData == (Keys.Control | Keys.X)
                || keyData == (Keys.Control | Keys.V)) return false;
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x010D) _composing = true; // WM_IME_STARTCOMPOSITION
            if (m.Msg == 0x010E) _composing = false; // WM_IME_ENDCOMPOSITION
            base.WndProc(ref m);
        }

        protected override void Dispose(bool disposing)
        {
            _ending = true;
            if (ReferenceEquals(_active, this)) _active = null;
            if (disposing)
            {
                Application.RemoveMessageFilter(this);
                _watch.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
