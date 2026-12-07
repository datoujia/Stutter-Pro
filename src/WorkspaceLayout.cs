using System;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace StutterPro
{
    internal enum WorkspaceDock { Sides, Bottom, Hybrid }

    // Ratios are in ten-thousandths of the available client area. A small
    // window may clamp the displayed size without overwriting the preference.
    internal sealed class WorkspaceLayout
    {
        public WorkspaceDock Mode;
        public int PatternWidth = 4350, NoteHeight = 150;
        public readonly int[] Side = { 1300, 1300, 1300 };
        public readonly int[] Manager = { 2000, 2000, 2000 };
        public readonly int[] Tray = { 2500, 2500, 2500 };
        public readonly bool[] HideControls = new bool[3];
        public int Index { get { return (int)Mode; } }
        public static int Clamp(int value, int low, int high)
        {
            return Math.Max(0, Math.Min(Math.Max(low, value), high));
        }
        public string Encode()
        {
            var values = new int[18];
            values[0] = Index; values[1] = PatternWidth; values[2] = NoteHeight;
            for (int i = 0; i < 3; i++)
            {
                int n = 3 + i * 5;
                values[n] = Side[i]; values[n+1] = Manager[i]; values[n+2] = Tray[i];
                values[n+4] = HideControls[i] ? 1 : 0;
            }
            return "1:" + string.Join(",", values.Select(v => v.ToString(CultureInfo.InvariantCulture)).ToArray());
        }
        public static WorkspaceLayout Decode(string raw)
        {
            var result = new WorkspaceLayout();
            if (raw == null || !raw.StartsWith("1:", StringComparison.Ordinal)) return result;
            var parts = raw.Substring(2).Split(',');
            var v = new int[18];
            if (parts.Length != v.Length) return result;
            for (int i = 0; i < v.Length; i++)
                if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out v[i])) return result;
            result.Mode = (WorkspaceDock)Clamp(v[0], 0, 2);
            result.PatternWidth = Clamp(v[1], 1500, 8200); result.NoteHeight = Clamp(v[2], 96, 360);
            for (int i = 0; i < 3; i++)
            {
                int n = 3 + i * 5;
                result.Side[i] = Clamp(v[n], 400, 6000);
                result.Manager[i] = Clamp(v[n+1], 400, 6000);
                result.Tray[i] = Clamp(v[n+2], 700, 7000);
                result.HideControls[i] = v[n+4] == 1;
            }
            if (result.Mode == WorkspaceDock.Hybrid)
            {
                // The old hybrid preset already put controls below the preview.
                result.Mode = WorkspaceDock.Bottom;
                result.Manager[1] = result.Manager[2];
                result.Tray[1] = result.Tray[2];
                result.HideControls[1] = result.HideControls[2];
            }
            return result;
        }
    }

    internal sealed class WorkspaceGrip : Control
    {
        readonly bool _vertical;
        readonly Func<int> _current;
        readonly Action<int> _resize;
        readonly Action _save;
        bool _drag, _hot;
        int _start, _initial;

        public WorkspaceGrip(string name, bool vertical, Func<int> current, Action<int> resize, Action save)
        {
            AccessibleName = name; AccessibleRole = AccessibleRole.Grip;
            _vertical = vertical; _current = current; _resize = resize; _save = save;
            SetStyle(ControlStyles.UserPaint | ControlStyles.Selectable | ControlStyles.DoubleBuffer, true);
            TabStop = true; Cursor = vertical ? Cursors.VSplit : Cursors.HSplit;
            Margin = Padding.Empty; BackColor = Ui.Bg;
        }
        int Pointer { get { return _vertical ? MousePosition.X : MousePosition.Y; } }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            Focus(); _initial = _current(); _start = Pointer; _drag = true; Capture = true;
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_drag) _resize(_initial + Pointer - _start);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!_drag || e.Button != MouseButtons.Left) return;
            _drag = false; Capture = false; _save(); Invalidate();
        }
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (_drag && !Capture) { _drag = false; _resize(_initial); Invalidate(); }
        }
        protected override bool IsInputKey(Keys key)
        {
            Keys k = key & Keys.KeyCode;
            return k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down || base.IsInputKey(key);
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (_drag && e.KeyCode == Keys.Escape) { Capture = false; e.Handled = true; }
            int direction = e.KeyCode == (_vertical ? Keys.Left : Keys.Up) ? -1 :
                e.KeyCode == (_vertical ? Keys.Right : Keys.Down) ? 1 : 0;
            if (direction != 0) { _resize(_current() + direction * Ui.S(e.Shift ? 1 : 8)); _save(); e.Handled = true; }
            base.OnKeyDown(e);
        }
        protected override void OnEnter(EventArgs e) { base.OnEnter(e); Invalidate(); }
        protected override void OnLeave(EventArgs e) { base.OnLeave(e); Invalidate(); }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hot = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hot = false; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var p = new Pen(_hot || Focused || _drag ? Ui.Accent : Ui.Border))
            {
                if (_vertical) e.Graphics.DrawLine(p, Width/2, 0, Width/2, Height);
                else e.Graphics.DrawLine(p, 0, Height/2, Width, Height/2);
            }
        }
    }
}
