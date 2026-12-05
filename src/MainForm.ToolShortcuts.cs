using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace StutterPro
{
    partial class MainForm
    {
        const int ToolKeyDown = 0x0100;
        const int ToolSystemKeyDown = 0x0104;
        bool _requestingToolShortcut;
        readonly Func<Form, bool> _toolShortcutForeground;

        // The production constructor leaves the native active-form policy in
        // place. An isolated test window can supply only this one boundary when
        // its desktop is not the Windows input desktop.
        internal MainForm(Func<Form, bool> toolShortcutForeground) : this()
        {
            if (toolShortcutForeground == null) throw new ArgumentNullException("toolShortcutForeground");
            _toolShortcutForeground = toolShortcutForeground;
        }

        bool IsToolShortcutForeground()
        { return _toolShortcutForeground == null ? IsEditorWindow(Form.ActiveForm) : _toolShortcutForeground(this); }

        [DllImport("user32.dll", EntryPoint = "GetFocus")]
        static extern IntPtr ToolShortcutFocus();
        [DllImport("user32.dll", EntryPoint = "GetCapture")]
        static extern IntPtr ToolShortcutCapture();
        [DllImport("user32.dll", EntryPoint = "IsWindowEnabled")]
        static extern bool ToolShortcutWindowEnabled(IntPtr window);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetClassNameW")]
        static extern int ToolShortcutClassName(IntPtr window, StringBuilder name, int capacity);
        [DllImport("user32.dll", EntryPoint = "IsWindowVisible")]
        static extern bool ToolShortcutWindowVisible(IntPtr window);
        [DllImport("kernel32.dll", EntryPoint = "GetCurrentThreadId")]
        static extern uint ToolShortcutThread();
        delegate bool ToolShortcutWindowVisitor(IntPtr window, IntPtr parameter);
        [DllImport("user32.dll", EntryPoint = "EnumThreadWindows")]
        static extern bool ToolShortcutWindows(uint thread, ToolShortcutWindowVisitor visitor, IntPtr parameter);

        bool TryRouteToolShortcut(ref Message message, Keys keyData)
        {
            if (message.Msg != ToolKeyDown && message.Msg != ToolSystemKeyDown) return false;
            MappingToolMode mode;
            if (!GlobalSettings.TryGetToolForShortcut(keyData, out mode)) return false;
            if (!CanRouteToolShortcut()) return false;
            // A held key must not reselect a tool or become a fresh action after a
            // modal, input field or drag ends. The next physical press can act.
            if (BeatmapPreview.IsAutoRepeatedKeyDown(message)) return true;
            _requestingToolShortcut = true;
            try { return _mappingTools.RequestMode(mode); }
            finally { _requestingToolShortcut = false; }
        }

        bool CanRouteToolShortcut()
        {
            if (_requestingToolShortcut || _view != EditorView.Beatmap || _mappingTools == null
                || !_mappingTools.Enabled || !_mappingTools.Visible || _beatmapPreview == null) return false;
            Form host = (Form)_beatmapWindow ?? this;
            if (IsDisposed || !host.Visible || !host.Enabled || !ToolShortcutWindowEnabled(host.Handle) || host.WindowState == FormWindowState.Minimized
                || !IsToolShortcutForeground() || !(ContainsFocus || (_beatmapWindow != null && _beatmapWindow.ContainsFocus))
                || HasMappingEditor || InlineNameEditor.Active != null) return false;
            // Keys.Modifiers carries Ctrl/Alt/Shift but has no Windows-key bit.
            if (ToolShortcutKeys.WindowsKeyPressed) return false;
            if (ToolShortcutCapture() != IntPtr.Zero || _beatmapPreview.ToolShortcutInteractionActive) return false;
            if (_grid != null && (_grid.IsInlineEditing || _grid.IsCurrentCellInEditMode)) return false;
            if (ToolShortcutInputFocused() || AnyTopMenuOpen() || ToolShortcutMenuOpen()) return false;
            return true;
        }

        bool ToolShortcutInputFocused()
        {
            IntPtr focusedWindow = ToolShortcutFocus();
            if (focusedWindow == IntPtr.Zero) return true;
            Control focused = Control.FromChildHandle(focusedWindow);
            if (focused == null || !IsEditorWindow(focused.FindForm())) return true;
            for (Control control = focused; control != null; control = control.Parent)
                if (control is TextBoxBase || control is ComboBox || control is UpDownBase
                    || control is DataGridView || control is ToolStrip) return true;

            // Native child edits (for example TreeView label editing) can map to
            // the managed TreeView rather than TextBoxBase. Inspect the real focus
            // HWND so IME/text input remains with that editor.
            return IsNativeTextEditor(focusedWindow);
        }

        static bool IsNativeTextEditor(IntPtr focusedWindow)
        {
            var name = new StringBuilder(64);
            ToolShortcutClassName(focusedWindow, name, name.Capacity);
            string nativeClass = name.ToString();
            return nativeClass.Equals("Edit", StringComparison.OrdinalIgnoreCase)
                || nativeClass.IndexOf("RichEdit", StringComparison.OrdinalIgnoreCase) >= 0
                || nativeClass.Equals("ComboBox", StringComparison.OrdinalIgnoreCase)
                || nativeClass.Equals("ComboLBox", StringComparison.OrdinalIgnoreCase);
        }

        bool ToolShortcutMenuOpen()
        {
            bool open = false;
            // Menus are separate thread windows, not necessarily descendants of
            // this form. This is a read-only query, never a keyboard hook/filter.
            ToolShortcutWindows(ToolShortcutThread(), delegate(IntPtr window, IntPtr parameter)
            {
                if (!ToolShortcutWindowVisible(window)) return true;
                if (Control.FromHandle(window) is ToolStripDropDown) { open = true; return false; }
                var name = new StringBuilder(64);
                ToolShortcutClassName(window, name, name.Capacity);
                if (name.ToString() == "#32768") { open = true; return false; }
                return true;
            }, IntPtr.Zero);
            return open;
        }

        protected override bool ProcessKeyPreview(ref Message message)
        {
            // IsInputKey can bypass ProcessCmdKey. Form.KeyPreview reaches this
            // before a child KeyDown, with the original repeat bit still intact.
            Keys keyData = (Keys)message.WParam.ToInt32() | ModifierKeys;
            if (message.Msg == ToolSystemKeyDown) keyData |= Keys.Alt;
            if (TryRouteToolShortcut(ref message, keyData)) return true;
            return base.ProcessKeyPreview(ref message);
        }
    }
}
